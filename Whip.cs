// Whip - a physics whip that lives on your desktop.
// Build: see build.ps1 (C# 5 compiler that ships with Windows).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("Whip")]
[assembly: System.Reflection.AssemblyProduct("Whip")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]

namespace WhipApp
{
    // ------------------------------------------------------------------ physics
    class WhipSim
    {
        public const int N = 50;      // points
        public const int H = 6;       // points 0..H form the rigid handle
        public const int Substeps = 14;
        const int Iterations = 6;

        public readonly double S;     // DPI scale
        public readonly double[] X = new double[N], Y = new double[N];
        public readonly double[] VX = new double[N], VY = new double[N];
        readonly double[] px = new double[N], py = new double[N], w = new double[N];
        readonly double[] len = new double[N - 1];
        readonly bool[] contact = new bool[N];

        public double Left, Right;                 // walls
        public Func<double, double, double> Floor; // floor height at (x, y)

        public bool Held;
        public int HeldPoint;          // -1 = held by the handle
        double angle, angVel, grip;    // handle pose while held
        double mx, my, mvx, mvy;       // smoothed hand state
        public double TipSpeed, TipVX, TipVY;

        public WhipSim(double scale)
        {
            S = scale;
            for (int i = 0; i < N - 1; i++) len[i] = (i < H ? 17 : 14.5) * S;
        }

        bool calm;   // nearly at rest: damp hard so it lies down

        double BaseW(int i)
        {
            if (i <= H) return 0.25;
            double t = (i - H) / (double)(N - 1 - H);
            return 0.5 + 4.5 * t * t;  // light tip: this is what makes a whip crack
        }

        public void Drop(double x, double y)
        {
            Release();
            double a = -0.5, cx = x, cy = y;
            for (int i = 0; i < N; i++)
            {
                X[i] = cx; Y[i] = cy;
                VX[i] = 60 * S; VY[i] = 0;
                if (i < N - 1)
                {
                    if (i >= H) a += 0.20;    // loosely coiled
                    cx += Math.Cos(a) * len[i]; cy += Math.Sin(a) * len[i];
                }
            }
        }

        public int Nearest(double x, double y, out double dist)
        {
            int best = 0; dist = double.MaxValue;
            for (int i = 0; i < N; i++)
            {
                double d = Math.Sqrt((X[i] - x) * (X[i] - x) + (Y[i] - y) * (Y[i] - y));
                if (i <= H) d *= 0.6;          // prefer the handle
                if (d < dist) { dist = d; best = i; }
            }
            return best;
        }

        public void Grab(double x, double y)
        {
            double d;
            int k = Nearest(x, y, out d);
            Held = true; mx = baseX = x; my = baseY = y; mvx = mvy = 0; lagX = lagY = offX = offY = 0; Striking = false;
            if (k <= H + 1)
            {
                HeldPoint = -1;
                angle = Math.Atan2(Y[H] - Y[0], X[H] - X[0]);
                angVel = 0;
                grip = Math.Max(0, Math.Min(H * len[0], (x - X[0]) * Math.Cos(angle) + (y - Y[0]) * Math.Sin(angle)));
            }
            else HeldPoint = k;
        }

        public void Release() { Held = false; Striking = false; }

        // Pick the whip up by its handle; it glides from where it lies to the hand at (x, y).
        public void TakeInHand(double x, double y)
        {
            Held = true; HeldPoint = -1;
            angle = Math.Atan2(Y[H] - Y[0], X[H] - X[0]); angVel = 0;
            grip = 1.6 * len[0];
            mx = X[0] + Math.Cos(angle) * grip; my = Y[0] + Math.Sin(angle) * grip;
            mvx = mvy = 0;
            baseX = x; baseY = y; lagX = mx - x; lagY = my - y;
        }

        // ---- automatic lash: wind up behind, throw forward, come back to the hand
        public class Lash { public double BackX = 180, BackY = -200, FwdX = 340, FwdY = 40, WindT = 0.20, ThrowT = 0.11, BackT = 0.30, Reach = 420; }
        public Lash L = new Lash();
        public bool Striking;
        // A lash lands in front of the hand: ignore the backswing and the tip still trailing behind.
        public bool CanCrack { get { return !Striking || (strikeT > L.WindT && (X[N - 1] - baseX) * dir > L.Reach * S); } }
        double baseX, baseY, lagX, lagY, strikeT, fromX, fromY, offX, offY;
        int dir = 1, queued;

        public void Strike(int direction, double delay)
        {
            if (Striking && strikeT < L.WindT + L.ThrowT + 0.06) { queued = direction; return; }
            Striking = true; queued = 0; dir = direction; strikeT = -delay; fromX = offX; fromY = offY;
        }

        static double Ease(double t) { t = Math.Max(0, Math.Min(1, t)); return t * t * (3 - 2 * t); }

        void MoveHand(double h)
        {
            double k = Math.Exp(-h * 16); lagX *= k; lagY *= k;
            if (!Striking) { offX *= k; offY *= k; return; }
            strikeT += h;
            double bx = -dir * L.BackX * S, by = L.BackY * S, fx = dir * L.FwdX * S, fy = L.FwdY * S, t = strikeT;
            if (t <= 0) return;
            if (t < L.WindT) { double e = Ease(t / L.WindT); offX = fromX + (bx - fromX) * e; offY = fromY + (by - fromY) * e; return; }
            t -= L.WindT;
            if (t < L.ThrowT) { double e = Ease(t / L.ThrowT); offX = bx + (fx - bx) * e; offY = by + (fy - by) * e; return; }
            t -= L.ThrowT;
            double r = 1 - Ease((t - 0.05) / L.BackT); offX = fx * r; offY = fy * r;
            if (queued != 0 && t > 0.06) { Striking = false; Strike(queued, 0); }
            else if (t > L.BackT + 0.05) Striking = false;
        }

        // Settled = nothing has drifted more than a couple of pixels for 3/4 second.
        // (Speed alone is no good: a rope at rest keeps trembling by fractions of a pixel.)
        readonly double[] rx = new double[N], ry = new double[N];
        double restTime;
        public bool Settled { get { return !Held && restTime > 0.75; } }
        public void Wake() { restTime = 0; }

        void TrackRest(double dt)
        {
            double lim = 2.5 * S;
            bool moved = Held;
            for (int i = 0; i < N && !moved; i++) moved = Math.Abs(X[i] - rx[i]) > lim || Math.Abs(Y[i] - ry[i]) > lim;
            if (!moved) { restTime += dt; return; }
            restTime = 0;
            Array.Copy(X, rx, N); Array.Copy(Y, ry, N);
        }

        public double MaxSpeed()
        {
            double m = 0;
            for (int i = 0; i < N; i++) m = Math.Max(m, Math.Abs(VX[i]) + Math.Abs(VY[i]));
            return m;
        }

        // Advance one frame; the hand travels linearly from its last position to (hx, hy).
        public void Step(double dt, double hx, double hy)
        {
            double h = dt / Substeps, sx = baseX, sy = baseY;
            baseX = hx; baseY = hy;
            TipSpeed = 0;
            calm = !Held && MaxSpeed() < 150 * S;
            for (int s = 1; s <= Substeps; s++)
            {
                double f = s / (double)Substeps;
                MoveHand(h);
                Sub(h, sx + (hx - sx) * f + lagX + offX, sy + (hy - sy) * f + lagY + offY);
                double ts = Math.Sqrt(VX[N - 1] * VX[N - 1] + VY[N - 1] * VY[N - 1]);
                if (ts > TipSpeed) { TipSpeed = ts; TipVX = VX[N - 1]; TipVY = VY[N - 1]; }
            }
            TrackRest(dt);
        }

        void Sub(double h, double hx, double hy)
        {
            for (int i = 0; i < N; i++)
            {
                w[i] = BaseW(i); contact[i] = false;
                VY[i] += 2700 * S * h;
                double drag = 1 - (Held ? 0.55 : calm ? 7 : 0.35) * h;
                VX[i] *= drag; VY[i] *= drag;
                px[i] = X[i]; py[i] = Y[i];
                X[i] += VX[i] * h; Y[i] += VY[i] * h;
            }

            if (Held)
            {
                double k = 1 - Math.Exp(-h * 45);
                mvx += ((hx - mx) / h - mvx) * k; mvy += ((hy - my) / h - mvy) * k;
                mx = hx; my = hy;
                if (HeldPoint < 0) PoseHandle(h);
                else { w[HeldPoint] = 0; X[HeldPoint] = mx; Y[HeldPoint] = my; }
            }

            double r = 4 * S;
            int anchor = Held ? (HeldPoint < 0 ? H : HeldPoint) : -1;
            for (int it = 0; it < Iterations; it++)
            {
                for (int i = 0; i < N - 1; i++) Dist(i, i + 1, len[i], 1);
                Dist(0, H, H * len[0], 1);
                for (int i = 1; i < H; i++) { Dist(0, i, i * len[0], 1); Dist(i, H, (H - i) * len[0], 1); }
                // bending resistance: stiff near the handle, limp at the tip
                for (int i = H - 1; i < N - 2; i++)
                {
                    double t = (i - H + 1) / (double)(N - 2 - H);
                    double min = (len[i] + len[i + 1]) * (0.97 - 0.22 * t);
                    double dx = X[i + 2] - X[i], dy = Y[i + 2] - Y[i];
                    if (dx * dx + dy * dy < min * min) Dist(i, i + 2, min, 0.35 * (1 - t) * (1 - t) + 0.03);
                }
                if (anchor >= 0) Reach(anchor);
                for (int i = 0; i < N; i++)
                {
                    if (w[i] == 0) continue;
                    double fl = Floor(X[i], py[i]) - r;
                    if (Y[i] > fl)
                    {
                        // ease out of deep penetration instead of popping
                        double lim = py[i] - 900 * S * h;
                        Y[i] = lim > fl ? lim : fl;
                        contact[i] = true;
                    }
                    if (X[i] < Left + r) X[i] = Left + r;
                    else if (X[i] > Right - r) X[i] = Right - r;
                }
            }

            double cap = 16000 * S;
            for (int i = 0; i < N; i++)
            {
                double ovy = VY[i];
                VX[i] = (X[i] - px[i]) / h; VY[i] = (Y[i] - py[i]) / h;
                if (contact[i] && w[i] > 0)
                {
                    VX[i] *= Math.Max(0, 1 - 14 * h);
                    if (Math.Abs(VX[i]) < 6 * S) VX[i] = 0;
                    VY[i] = ovy > 260 * S ? -0.18 * ovy : Math.Max(-60 * S, Math.Min(0, VY[i]));
                }
                double v = Math.Sqrt(VX[i] * VX[i] + VY[i] * VY[i]);
                if (v > cap) { VX[i] *= cap / v; VY[i] *= cap / v; }
            }
        }

        // Handle leans into the hand's motion and springs back upright: a wrist flick.
        void PoseHandle(double h)
        {
            double tx = mvx / S, ty = mvy / S - 1100;
            double target = Math.Atan2(ty, tx);
            double diff = Math.IEEERemainder(target - angle, 2 * Math.PI);
            angVel += (diff * 900 - angVel * 48) * h;
            angle += angVel * h;
            double g = 1.6 * len[0];
            grip += (g - grip) * (1 - Math.Exp(-h * 14));
            double c = Math.Cos(angle), s = Math.Sin(angle);
            for (int i = 0; i <= H; i++)
            {
                w[i] = 0;
                X[i] = mx + c * (i * len[0] - grip);
                Y[i] = my + s * (i * len[0] - grip);
            }
        }

        void Dist(int a, int b, double rest, double k)
        {
            double ws = w[a] + w[b];
            if (ws == 0) return;
            double dx = X[b] - X[a], dy = Y[b] - Y[a];
            double d = Math.Sqrt(dx * dx + dy * dy);
            if (d < 1e-6) return;
            double c = k * (d - rest) / (d * ws);
            X[a] += dx * c * w[a]; Y[a] += dy * c * w[a];
            X[b] -= dx * c * w[b]; Y[b] -= dy * c * w[b];
        }

        // No point may be further from the hand than the rope between them allows.
        void Reach(int k)
        {
            double L = 0;
            for (int i = k + 1; i < N; i++) { L += len[i - 1]; Clamp(k, i, L * 1.01); }
            L = 0;
            for (int i = k - 1; i >= 0; i--) { L += len[i]; Clamp(k, i, L * 1.01); }
        }

        void Clamp(int k, int i, double max)
        {
            double dx = X[i] - X[k], dy = Y[i] - Y[k];
            double d = dx * dx + dy * dy;
            if (d <= max * max) return;
            d = max / Math.Sqrt(d);
            X[i] = X[k] + dx * d; Y[i] = Y[k] + dy * d;
        }
    }

    // ------------------------------------------------------------------ drawing
    static class Art
    {
        struct Node { public float X, Y, W; }

        static float Cr(double a, double b, double c, double d, double t)
        {
            return (float)(0.5 * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t * t * t));
        }

        static Pen RoundPen(Color c, float w)
        {
            Pen p = new Pen(c, w);
            p.StartCap = p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
            return p;
        }

        static void Stroke(Graphics g, List<Node> n, Color c, float extra, float mul, float ox, float oy)
        {
            using (Pen p = RoundPen(c, 1))
                for (int i = n.Count - 2; i >= 0; i--)
                {
                    p.Width = Math.Max(0.6f, (n[i].W + n[i + 1].W) * 0.5f * mul + extra);
                    g.DrawLine(p, n[i].X + ox, n[i].Y + oy, n[i + 1].X + ox, n[i + 1].Y + oy);
                }
        }

        public static void Whip(Graphics g, double[] X, double[] Y, float s, bool halo)
        {
            int N = X.Length, H = WhipSim.H;
            List<Node> rope = new List<Node>();
            const int sub = 3;
            for (int i = H; i < N - 1; i++)
                for (int k = 0; k < sub; k++)
                {
                    double t = k / (double)sub;
                    int a = Math.Max(i - 1, 0), d = Math.Min(i + 2, N - 1);
                    float u = (float)((i - H + t) / (N - 1 - H));
                    rope.Add(new Node
                    {
                        X = Cr(X[a], X[i], X[i + 1], X[d], t),
                        Y = Cr(Y[a], Y[i], Y[i + 1], Y[d], t),
                        W = s * (10.5f - 8.3f * (float)Math.Pow(u, 0.8))
                    });
                }
            rope.Add(new Node { X = (float)X[N - 1], Y = (float)Y[N - 1], W = 2.2f * s });

            PointF h0 = new PointF((float)X[0], (float)Y[0]), h1 = new PointF((float)X[H], (float)Y[H]);

            if (halo)
            {
                // practically invisible, but makes the thin rope easy to grab
                Color inv = Color.FromArgb(2, 0, 0, 0);
                using (Pen p = RoundPen(inv, 20 * s))
                using (GraphicsPath gp = new GraphicsPath())
                {
                    PointF[] pts = new PointF[rope.Count];
                    for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(rope[i].X, rope[i].Y);
                    gp.AddLines(pts);
                    g.DrawPath(p, gp);
                    p.Width = 34 * s;
                    g.DrawLine(p, h0, h1);
                }
            }

            // cracker (the frayed bit on the end)
            int last = rope.Count - 1;
            float ex = rope[last].X - rope[last - 3].X, ey = rope[last].Y - rope[last - 3].Y;
            float el = Math.Max(0.01f, (float)Math.Sqrt(ex * ex + ey * ey)); ex /= el; ey /= el;
            using (Pen p = RoundPen(Color.FromArgb(255, 205, 60, 45), 1.5f * s))
                for (int k = -1; k <= 1; k++)
                    g.DrawLine(p, rope[last].X, rope[last].Y,
                        rope[last].X + (ex * 11 - ey * k * 4.5f) * s, rope[last].Y + (ey * 11 + ex * k * 4.5f) * s);

            // braided leather
            Stroke(g, rope, Color.FromArgb(255, 34, 17, 8), 2.6f * s, 1, 0, 0);
            Stroke(g, rope, Color.FromArgb(255, 122, 66, 30), 0, 1, 0, 0);
            Stroke(g, rope, Color.FromArgb(130, 205, 135, 78), 0, 0.32f, -0.7f * s, -1.3f * s);
            using (Pen dark = RoundPen(Color.FromArgb(215, 48, 23, 10), 1.35f * s))
                for (int i = 1; i < rope.Count - 1; i++)
                {
                    float dx = rope[i + 1].X - rope[i - 1].X, dy = rope[i + 1].Y - rope[i - 1].Y;
                    float l = (float)Math.Sqrt(dx * dx + dy * dy);
                    if (l < 0.01f || rope[i].W < 3.2f * s) continue;
                    dx /= l; dy /= l;
                    float hw = rope[i].W * 0.5f, sl = (i & 1) == 0 ? hw * 0.75f : -hw * 0.75f;
                    g.DrawLine(dark, rope[i].X - dy * hw - dx * sl, rope[i].Y + dx * hw - dy * sl,
                                     rope[i].X + dy * hw + dx * sl, rope[i].Y - dx * hw + dy * sl);
                }

            Handle(g, h0, h1, s);
        }

        static void Handle(Graphics g, PointF a, PointF b, float s)
        {
            float dx = b.X - a.X, dy = b.Y - a.Y, L = (float)Math.Sqrt(dx * dx + dy * dy);
            if (L < 1) return;
            GraphicsState st = g.Save();
            g.TranslateTransform(a.X, a.Y);
            g.RotateTransform((float)(Math.Atan2(dy, dx) * 180 / Math.PI));
            float w = 8.5f * s;
            RectangleF body = new RectangleF(0, -w, L, w * 2);
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddBezier(0, -w * 0.95f, L * 0.3f, -w * 1.15f, L * 0.7f, -w * 0.85f, L + 3 * s, -w * 0.72f);
                p.AddLine(L + 3 * s, w * 0.72f, L + 3 * s, w * 0.72f);
                p.AddBezier(L + 3 * s, w * 0.72f, L * 0.7f, w * 0.85f, L * 0.3f, w * 1.15f, 0, w * 0.95f);
                p.CloseFigure();
                using (LinearGradientBrush br = new LinearGradientBrush(new RectangleF(-1, -w * 1.2f, L + 6 * s, w * 2.4f),
                    Color.FromArgb(255, 98, 52, 26), Color.FromArgb(255, 36, 17, 8), 90f))
                    g.FillPath(br, p);
                Region old = g.Clip;
                g.SetClip(p, CombineMode.Intersect);
                using (Pen d = new Pen(Color.FromArgb(200, 24, 11, 5), 1.7f * s))
                using (Pen l = new Pen(Color.FromArgb(120, 196, 128, 76), 1.1f * s))
                    for (float x = -w; x < L + w; x += 6.5f * s)
                    {
                        g.DrawLine(d, x, -w * 1.3f, x + w, w * 1.3f);
                        g.DrawLine(l, x + 1.8f * s, -w * 1.3f, x + 1.8f * s + w, w * 1.3f);
                    }
                g.Clip = old;
                using (Pen o = new Pen(Color.FromArgb(255, 22, 10, 4), 1.6f * s)) g.DrawPath(o, p);
            }
            Band(g, L - 5 * s, w * 1.05f, 9 * s, s);
            Band(g, 3 * s, w * 1.18f, 7 * s, s);
            // pommel
            RectangleF pr = new RectangleF(-13 * s, -w * 1.15f, w * 2.1f, w * 2.3f);
            using (LinearGradientBrush br = new LinearGradientBrush(RectangleF.Inflate(pr, 1, 1),
                Color.FromArgb(255, 250, 214, 120), Color.FromArgb(255, 138, 90, 24), 90f))
                g.FillEllipse(br, pr);
            using (Pen o = new Pen(Color.FromArgb(255, 70, 42, 8), 1.4f * s)) g.DrawEllipse(o, pr);
            g.Restore(st);
        }

        static void Band(Graphics g, float x, float w, float t, float s)
        {
            RectangleF r = new RectangleF(x, -w, t, w * 2);
            using (LinearGradientBrush br = new LinearGradientBrush(RectangleF.Inflate(r, 1, 1),
                Color.FromArgb(255, 252, 218, 128), Color.FromArgb(255, 134, 86, 22), 90f))
                g.FillRectangle(br, r);
            using (Pen o = new Pen(Color.FromArgb(255, 70, 42, 8), 1.1f * s)) g.DrawRectangle(o, r.X, r.Y, r.Width, r.Height);
        }
    }

    // ------------------------------------------------------------------ effects
    class Effects
    {
        class Mark { public PointF P; public PointF[] Shape; public double Age; public float Dx, Dy; }
        class Spark { public double X, Y, VX, VY, Age, Life; }
        readonly List<Mark> marks = new List<Mark>();
        readonly List<Spark> sparks = new List<Spark>();
        readonly Random rnd = new Random();
        readonly float s;
        const double MarkLife = 3.5;

        public Effects(float scale) { s = scale; }
        public bool Active { get { return marks.Count > 0 || sparks.Count > 0; } }

        public void Crack(double x, double y, double vx, double vy, double power)
        {
            double v = Math.Max(1, Math.Sqrt(vx * vx + vy * vy));
            double dx = vx / v, dy = vy / v;
            double half = (55 + 45 * power + rnd.Next(20)) * s, wid = (4 + 3 * power) * s;
            const int n = 9;
            PointF[] sh = new PointF[n * 2];
            double bend = (rnd.NextDouble() - 0.5) * 26 * s;
            for (int i = 0; i < n; i++)
            {
                double t = i / (double)(n - 1) * 2 - 1;
                double hw = wid * (1 - t * t) * (0.7 + 0.5 * rnd.NextDouble());
                double cx = x + dx * half * t - dy * bend * (1 - t * t), cy = y + dy * half * t + dx * bend * (1 - t * t);
                sh[i] = new PointF((float)(cx - dy * hw), (float)(cy + dx * hw));
                sh[2 * n - 1 - i] = new PointF((float)(cx + dy * hw), (float)(cy - dx * hw));
            }
            marks.Add(new Mark { P = new PointF((float)x, (float)y), Shape = sh, Dx = (float)dx, Dy = (float)dy });
            if (marks.Count > 14) marks.RemoveAt(0);
            int k = 10 + (int)(12 * power);
            for (int i = 0; i < k; i++)
            {
                double a = Math.Atan2(dy, dx) + (rnd.NextDouble() - 0.5) * 2.6, sp = (200 + rnd.NextDouble() * 900) * s;
                sparks.Add(new Spark { X = x, Y = y, VX = Math.Cos(a) * sp, VY = Math.Sin(a) * sp, Life = 0.25 + rnd.NextDouble() * 0.4 });
            }
        }

        public void Step(double dt)
        {
            for (int i = marks.Count - 1; i >= 0; i--) if ((marks[i].Age += dt) > MarkLife) marks.RemoveAt(i);
            for (int i = sparks.Count - 1; i >= 0; i--)
            {
                Spark p = sparks[i];
                p.VY += 1800 * s * dt; p.X += p.VX * dt; p.Y += p.VY * dt;
                if ((p.Age += dt) > p.Life) sparks.RemoveAt(i);
            }
        }

        public RectangleF Bounds()
        {
            float l = float.MaxValue, t = float.MaxValue, r = float.MinValue, b = float.MinValue, m = 190 * s;
            foreach (Mark k in marks)
            {
                l = Math.Min(l, k.P.X - m); r = Math.Max(r, k.P.X + m);
                t = Math.Min(t, k.P.Y - m); b = Math.Max(b, k.P.Y + m);
            }
            foreach (Spark p in sparks)
            {
                float q = 40 * s, x = (float)p.X, y = (float)p.Y;
                l = Math.Min(l, x - q); r = Math.Max(r, x + q); t = Math.Min(t, y - q); b = Math.Max(b, y + q);
            }
            return RectangleF.FromLTRB(l, t, r, b);
        }

        public void Draw(Graphics g)
        {
            foreach (Mark m in marks)
            {
                double fade = m.Age < 1.2 ? 1 : 1 - (m.Age - 1.2) / (MarkLife - 1.2);
                double hot = Math.Max(0, 1 - m.Age / 0.5);
                using (GraphicsPath p = new GraphicsPath())
                {
                    p.AddClosedCurve(m.Shape, 0.3f);
                    using (Pen glow = new Pen(Color.FromArgb((int)(70 * fade), 255, 70, 30), 9 * s)) { glow.LineJoin = LineJoin.Round; g.DrawPath(glow, p); }
                    using (Pen edge = new Pen(Color.FromArgb((int)(210 * fade), 190, 24, 18), 3 * s)) { edge.LineJoin = LineJoin.Round; g.DrawPath(edge, p); }
                    Color core = Color.FromArgb((int)(245 * fade), (int)(60 + 195 * hot), (int)(6 + 230 * hot), (int)(6 + 170 * hot));
                    using (SolidBrush b = new SolidBrush(core)) g.FillPath(b, p);
                }
                if (m.Age < 0.28)
                {
                    float q = (float)(m.Age / 0.28), rad = (14 + 130 * (float)Math.Sqrt(q)) * s;
                    using (Pen ring = new Pen(Color.FromArgb((int)(190 * (1 - q)), 255, 244, 214), (1 + 6 * (1 - q)) * s))
                        g.DrawEllipse(ring, m.P.X - rad, m.P.Y - rad, rad * 2, rad * 2);
                }
            }
            using (Pen p = new Pen(Color.White, 2.2f * s))
            {
                p.StartCap = p.EndCap = LineCap.Round;
                foreach (Spark k in sparks)
                {
                    double q = 1 - k.Age / k.Life;
                    p.Color = Color.FromArgb((int)(255 * Math.Max(0, q)), 255, (int)(120 + 120 * q), (int)(40 + 120 * q));
                    g.DrawLine(p, (float)k.X, (float)k.Y, (float)(k.X - k.VX * 0.018), (float)(k.Y - k.VY * 0.018));
                }
            }
        }
    }

    // ------------------------------------------------------------------ sound
    class CrackSound
    {
        const int Rate = 44100;
        readonly SoundPlayer[] soft = new SoundPlayer[3], loud = new SoundPlayer[3];
        readonly Random rnd = new Random(7);

        public CrackSound()
        {
            for (int i = 0; i < 3; i++)
            {
                double[] w = Synth(0.9 + 0.13 * i);
                soft[i] = Player(w, 0.35); loud[i] = Player(w, 0.85);
            }
        }

        public void Play(double power) { (power > 0.4 ? loud : soft)[rnd.Next(3)].Play(); }

        double[] Synth(double pitch)
        {
            int n = (int)(Rate * 0.55), pre = (int)(Rate * 0.012);
            double[] o = new double[n];
            double hp = 0, lp = 0, body = 0;
            for (int i = 0; i < n; i++)
            {
                double t = (i - pre) / (double)Rate, white = rnd.NextDouble() * 2 - 1;
                hp += 0.45 * (white - hp);           // split noise into bright and dark halves
                lp += 0.10 * (white - lp);
                body += 0.03 * (white - body);
                if (t < 0) { o[i] = (white - hp) * 0.05 * (i / (double)pre); continue; }
                double snap = (white - hp) * 1.5 * Math.Exp(-t * 330 / pitch);
                double shock = Math.Sin(2 * Math.PI * 1500 * pitch * t * Math.Exp(-t * 35)) * 0.9 * Math.Exp(-t * 170);
                double thump = lp * 2.4 * Math.Exp(-t * 60);
                double tail = (lp * 0.35 + body * 1.2) * 0.35 * Math.Exp(-t * 11);
                o[i] = snap + shock + thump + tail;
            }
            // a couple of early reflections
            int[] d = { (int)(0.031 * Rate), (int)(0.067 * Rate), (int)(0.113 * Rate) };
            double[] a = { 0.30, 0.18, 0.10 };
            for (int k = 0; k < 3; k++) for (int i = n - 1; i >= d[k]; i--) o[i] += o[i - d[k]] * a[k];
            double max = 0; foreach (double v in o) max = Math.Max(max, Math.Abs(v));
            for (int i = 0; i < n; i++) o[i] = Math.Tanh(o[i] / max * 2.2) * Math.Min(1, (n - i) / 2000.0);
            return o;
        }

        static SoundPlayer Player(double[] w, double vol)
        {
            MemoryStream ms = new MemoryStream();
            BinaryWriter b = new BinaryWriter(ms);
            int bytes = w.Length * 2;
            b.Write(new[] { 'R', 'I', 'F', 'F' }); b.Write(36 + bytes);
            b.Write("WAVEfmt ".ToCharArray()); b.Write(16); b.Write((short)1); b.Write((short)1);
            b.Write(Rate); b.Write(Rate * 2); b.Write((short)2); b.Write((short)16);
            b.Write("data".ToCharArray()); b.Write(bytes);
            foreach (double v in w) b.Write((short)(v * vol * 32000));
            b.Flush(); ms.Position = 0;
            SoundPlayer p = new SoundPlayer(ms); p.Load();
            return p;
        }
    }

    // ------------------------------------------------------------------ windows
    // Per-pixel-alpha window: fully transparent pixels let clicks through to whatever is below.
    class Layer : Form
    {
        readonly bool passive;
        IntPtr memDc, dib, oldObj; Bitmap bmp; Graphics gfx; int capW, capH;

        public Layer(bool clickThrough)
        {
            passive = clickThrough;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
            Text = "Whip"; Bounds = new Rectangle(-32000, -32000, 1, 1);
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams c = base.CreateParams;
                c.ExStyle |= 0x80000 | 0x8 | 0x80 | 0x08000000;   // LAYERED TOPMOST TOOLWINDOW NOACTIVATE
                if (passive) c.ExStyle |= 0x20;                   // TRANSPARENT
                return c;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; }  // MOUSEACTIVATE -> don't steal focus
            base.WndProc(ref m);
        }

        void Ensure(int wd, int ht)
        {
            if (wd <= capW && ht <= capH) return;
            capW = (Math.Max(wd, capW) + 255) & ~255; capH = (Math.Max(ht, capH) + 255) & ~255;
            FreeSurface();
            memDc = Native.CreateCompatibleDC(IntPtr.Zero);
            Native.BITMAPINFO bi = new Native.BITMAPINFO();
            bi.biSize = 40; bi.biWidth = capW; bi.biHeight = -capH; bi.biPlanes = 1; bi.biBitCount = 32;
            IntPtr bits;
            dib = Native.CreateDIBSection(memDc, ref bi, 0, out bits, IntPtr.Zero, 0);
            oldObj = Native.SelectObject(memDc, dib);
            bmp = new Bitmap(capW, capH, capW * 4, PixelFormat.Format32bppPArgb, bits);
            gfx = Graphics.FromImage(bmp);
        }

        void FreeSurface()
        {
            if (gfx != null) { gfx.Dispose(); gfx = null; }
            if (bmp != null) { bmp.Dispose(); bmp = null; }
            if (memDc != IntPtr.Zero)
            {
                Native.SelectObject(memDc, oldObj); Native.DeleteObject(dib); Native.DeleteDC(memDc);
                memDc = IntPtr.Zero;
            }
        }

        public void Present(Rectangle r, Action<Graphics> draw)
        {
            if (r.Width < 1 || r.Height < 1) r = new Rectangle(r.X, r.Y, 1, 1);
            Ensure(r.Width, r.Height);
            gfx.ResetTransform();
            gfx.SetClip(new Rectangle(0, 0, r.Width, r.Height));
            gfx.Clear(Color.Transparent);
            gfx.SmoothingMode = SmoothingMode.AntiAlias;
            gfx.PixelOffsetMode = PixelOffsetMode.HighQuality;
            gfx.TranslateTransform(-r.X, -r.Y);
            draw(gfx);
            gfx.Flush(FlushIntention.Sync);
            Native.POINT dst = new Native.POINT { X = r.X, Y = r.Y }, src = new Native.POINT();
            Native.SIZE sz = new Native.SIZE { W = r.Width, H = r.Height };
            Native.BLEND bl = new Native.BLEND { SourceConstantAlpha = 255, AlphaFormat = 1 };
            Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref dst, ref sz, memDc, ref src, 0, ref bl, 2);
        }

        public void Raise() { Native.SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10); }

        protected override void Dispose(bool d) { if (d) FreeSurface(); base.Dispose(d); }
    }

    static class Native
    {
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int W, H; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct BLEND { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFO
        {
            public int biSize, biWidth, biHeight; public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPels, biYPels, biClrUsed, biClrImportant, colors;
        }
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref POINT p, ref SIZE s, IntPtr src, ref POINT sp, int key, ref BLEND b, int flags);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int ht, uint f);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern uint MsgWaitForMultipleObjectsEx(uint n, IntPtr h, uint ms, uint mask, uint flags);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr h);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr h);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr h, IntPtr o);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO bi, uint usage, out IntPtr bits, IntPtr sec, uint off);
        [DllImport("dwmapi.dll")] public static extern int DwmFlush();
    }

    // ------------------------------------------------------------------ app
    class WhipGame
    {
        public const double CrackSpeed = 8500;   // tip speed (px/s at 100% DPI) that breaks the "sound barrier"
        readonly float s;
        readonly WhipSim sim; readonly Effects fx;
        readonly Layer whipWin = new Layer(false), fxWin = new Layer(true);
        readonly CrackSound sound = new CrackSound();
        readonly EventWaitHandle dropSignal;
        Rectangle[] full, work;
        bool quit, muted, fxShown;
        double cooldown, lastX;
        bool inHand, ateRight; int facing = 1; Point downAt; int downTime;

        public WhipGame(EventWaitHandle signal)
        {
            dropSignal = signal;
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) s = Math.Max(1f, g.DpiX / 96f);
            sim = new WhipSim(s); fx = new Effects(s);
            sim.Floor = FloorAt;
            ReadScreens();
        }

        void ReadScreens()
        {
            Screen[] a = Screen.AllScreens;
            Rectangle[] f = new Rectangle[a.Length], k = new Rectangle[a.Length];
            for (int i = 0; i < a.Length; i++) { f[i] = a[i].Bounds; k[i] = a[i].WorkingArea; }
            bool changed = full == null || full.Length != f.Length;
            for (int i = 0; !changed && i < f.Length; i++) changed = full[i] != f[i] || work[i] != k[i];
            if (!changed) return;
            full = f; work = k; sim.Wake();
            Rectangle v = SystemInformation.VirtualScreen;
            sim.Left = v.Left; sim.Right = v.Right;
        }

        // The whip rests on the taskbar of whichever monitor is under it.
        double FloorAt(double x, double y)
        {
            int best = -1;
            for (int i = 0; i < full.Length; i++)
            {
                if (x < full[i].Left || x >= full[i].Right) continue;
                if (best < 0) { best = i; continue; }
                bool inside = y <= full[i].Bottom, bestInside = y <= full[best].Bottom;
                if (inside && (!bestInside || full[i].Bottom < full[best].Bottom)) best = i;
                else if (!inside && !bestInside && full[i].Bottom > full[best].Bottom) best = i;
            }
            if (best < 0) best = 0;
            return sim.Held ? full[best].Bottom : work[best].Bottom;
        }

        void Drop()
        {
            Rectangle p = Screen.PrimaryScreen.WorkingArea;
            sim.Drop(p.Left + p.Width * 0.5 - 130 * s, p.Top - 420 * s);
            inHand = false;
            sim.Wake();
        }

        void Lash(double delay)
        {
            // lash the way the mouse last moved, unless that would hit the edge of the screen
            double x = Cursor.Position.X, room = facing > 0 ? sim.Right - x : x - sim.Left;
            if (room < 700 * s && sim.Right - sim.Left > 1400 * s) facing = -facing;
            sim.Strike(facing, delay);
        }

        ContextMenuStrip BuildMenu()
        {
            ContextMenuStrip m = new ContextMenuStrip();
            m.RightToLeft = RightToLeft.Yes;
            m.Items.Add("دوباره بنداز", null, delegate { Drop(); });
            ToolStripMenuItem mute = new ToolStripMenuItem("بی‌صدا") { CheckOnClick = true };
            mute.CheckedChanged += delegate { muted = mute.Checked; };
            m.Items.Add(mute);
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("خروج", null, delegate { quit = true; });
            return m;
        }

        public void Run()
        {
            ContextMenuStrip menu = BuildMenu();
            NotifyIcon tray = new NotifyIcon { Text = "Whip", ContextMenuStrip = menu, Visible = true };
            try { tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { tray.Icon = SystemIcons.Application; }
            tray.MouseClick += delegate(object o, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Drop(); };

            whipWin.Cursor = Cursors.Hand;
            whipWin.MouseDown += delegate(object o, MouseEventArgs e)
            {
                Point c = Cursor.Position;
                if (e.Button == MouseButtons.Left)
                {
                    if (inHand) { Lash(0); return; }
                    sim.Grab(c.X, c.Y); downAt = c; downTime = Environment.TickCount;
                }
                else if (e.Button == MouseButtons.Right && inHand) { inHand = false; sim.Release(); ateRight = true; }
            };
            whipWin.MouseUp += delegate(object o, MouseEventArgs e)
            {
                Point c = Cursor.Position;
                if (e.Button == MouseButtons.Left)
                {
                    if (inHand) return;
                    // a click (not a drag) picks the whip up and lashes; after that every click lashes
                    bool click = Environment.TickCount - downTime < 300 && Math.Abs(c.X - downAt.X) + Math.Abs(c.Y - downAt.Y) < 10 * s;
                    if (click) { sim.TakeInHand(c.X, c.Y); inHand = true; Lash(0.18); }
                    else sim.Release();
                }
                else if (e.Button == MouseButtons.Right && ateRight) ateRight = false;
                else if (e.Button == MouseButtons.Right) { Native.SetForegroundWindow(whipWin.Handle); menu.Show(Cursor.Position); }
            };
            whipWin.FormClosing += delegate { quit = true; };
            fxWin.Show(); whipWin.Show();
            Drop();

            Stopwatch sw = Stopwatch.StartNew();
            double last = 0, lastCheck = 0;
            while (!quit)
            {
                Application.DoEvents();
                if (quit) break;
                if (dropSignal.WaitOne(0)) Drop();
                double now = sw.Elapsed.TotalSeconds;
                if (now - lastCheck > 1) { lastCheck = now; ReadScreens(); whipWin.Raise(); }

                if (sim.Settled && !fx.Active && !fxShown)   // settled: use no CPU until something happens
                {
                    Native.MsgWaitForMultipleObjectsEx(0, IntPtr.Zero, 200, 0x4FF, 4);
                    last = sw.Elapsed.TotalSeconds;
                    continue;
                }

                double dt = Math.Min(now - last, 1 / 30.0);
                if (dt < 0.002) { Thread.Sleep(1); continue; }
                last = now;
                Frame(dt);
                if (Native.DwmFlush() != 0) Thread.Sleep(10);
            }
            tray.Visible = false; tray.Dispose();
            whipWin.Dispose(); fxWin.Dispose();
        }

        void Frame(double dt)
        {
            if (sim.Held && !inHand && (Control.MouseButtons & MouseButtons.Left) == 0) sim.Release();
            Point c = Cursor.Position;
            if (Math.Abs(c.X - lastX) > 250 * s * dt) facing = c.X > lastX ? 1 : -1;
            lastX = c.X;
            sim.Step(dt, c.X, c.Y);

            cooldown -= dt;
            double ts = sim.TipSpeed / s;
            if (ts > CrackSpeed && cooldown <= 0 && sim.CanCrack)
            {
                double power = Math.Min(1, (ts - CrackSpeed) / 5000);
                fx.Crack(sim.X[WhipSim.N - 1], sim.Y[WhipSim.N - 1], sim.TipVX, sim.TipVY, power);
                if (!muted) sound.Play(power);
                cooldown = sim.Striking ? 0.4 : 0.3;
            }
            fx.Step(dt);

            whipWin.Present(Clip(WhipBounds()), delegate(Graphics g)
            {
                if (inHand)   // invisible disc under the cursor so clicks reach the whip, not the desktop
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(2, 0, 0, 0))) g.FillEllipse(b, c.X - 90 * s, c.Y - 90 * s, 180 * s, 180 * s);
                Art.Whip(g, sim.X, sim.Y, s, true);
            });
            if (fx.Active) { fxWin.Present(Clip(fx.Bounds()), fx.Draw); fxShown = true; }
            else if (fxShown) { fxWin.Present(new Rectangle(0, 0, 1, 1), delegate { }); fxShown = false; }
        }

        RectangleF WhipBounds()
        {
            double l = double.MaxValue, t = double.MaxValue, r = double.MinValue, b = double.MinValue;
            for (int i = 0; i < WhipSim.N; i++)
            {
                l = Math.Min(l, sim.X[i]); r = Math.Max(r, sim.X[i]);
                t = Math.Min(t, sim.Y[i]); b = Math.Max(b, sim.Y[i]);
            }
            if (inHand)
            {
                Point c = Cursor.Position; float q = 70 * s;
                l = Math.Min(l, c.X - q); r = Math.Max(r, c.X + q); t = Math.Min(t, c.Y - q); b = Math.Max(b, c.Y + q);
            }
            return RectangleF.FromLTRB((float)l - 24 * s, (float)t - 24 * s, (float)r + 24 * s, (float)b + 24 * s);
        }

        static Rectangle Clip(RectangleF r)
        {
            Rectangle v = SystemInformation.VirtualScreen, q = Rectangle.Intersect(Rectangle.Ceiling(r), v);
            return q.Width < 1 || q.Height < 1 ? new Rectangle(v.X, v.Y, 1, 1) : q;
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
#if DEV
            Dev.Go(args);
#else
            bool first;
            using (EventWaitHandle sig = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\WhipDesktopToy", out first))
            {
                if (!first) { sig.Set(); return; }   // already running: just drop the whip again
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                new WhipGame(sig).Run();
            }
#endif
        }
    }
}

