// Build-time helper: makes the icon and runs headless physics checks. Not part of Whip.exe.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace WhipApp
{
    static class Dev
    {
        public static void Go(string[] a)
        {
            if (a[0] == "icon") MakeIcon(a[1]);
            else if (a[0] == "scan") Scan();
            else if (a[0] == "reach") Reach();
            else if (a[0] == "lash") { double e; ShotDir = a[1]; int n = Clicks(new WhipSim.Lash(), 200, 11, out e); Console.WriteLine("lash: {0}/200 clicks cracked, avg tip {1:0}, avg {2:0.00}s after the click, in front of the hand {3}", n, e, When / Math.Max(1, n), Ahead); Pickup(); }
            else Sim(a[1]);
        }

        static Bitmap IconArt(int size)
        {
            Bitmap b = new Bitmap(256, 256, PixelFormat.Format32bppArgb);
            float s = size <= 32 ? 2.3f : 1.9f;
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int N = WhipSim.N, H = WhipSim.H;
                double[] X = new double[N], Y = new double[N];
                double hx = 122, hy = 128;
                for (int i = 0; i <= H; i++) { X[i] = 32 + (hx - 32) * i / H; Y[i] = 224 + (hy - 224) * i / H; }
                double ang = Math.Atan2(hy - 224, hx - 32), x = hx, y = hy;
                for (int i = H + 1; i < N; i++)
                {
                    double t = (i - H) / (double)(N - 1 - H);
                    ang += 0.02 + 0.24 * Math.Min(1, t * 3.2);
                    double L = 13.2 - 8.6 * t;
                    x += Math.Cos(ang) * L; y += Math.Sin(ang) * L; X[i] = x; Y[i] = y;
                }
                for (int i = 0; i < N; i++) { X[i] = 4 + X[i] * 0.87; Y[i] = 236 - (256 - Y[i]) * 0.87; }
                Art.Whip(g, X, Y, s * 0.87f, false);
            }
            if (size == 256) return b;
            Bitmap o = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(o))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(b, new Rectangle(0, 0, size, size));
            }
            return o;
        }

        static void MakeIcon(string path)
        {
            int[] sizes = { 256, 64, 48, 32, 24, 16 };
            List<byte[]> img = new List<byte[]>();
            foreach (int z in sizes)
                using (Bitmap b = IconArt(z)) using (MemoryStream m = new MemoryStream())
                {
                    b.Save(m, ImageFormat.Png); img.Add(m.ToArray());
                    if (z == 256) b.Save(path + ".png", ImageFormat.Png);
                }
            using (BinaryWriter w = new BinaryWriter(File.Create(path)))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int off = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    w.Write((byte)(sizes[i] % 256)); w.Write((byte)(sizes[i] % 256)); w.Write((short)0);
                    w.Write((short)1); w.Write((short)32); w.Write(img[i].Length); w.Write(off); off += img[i].Length;
                }
                foreach (byte[] d in img) w.Write(d);
            }
        }

        static WhipSim New()
        {
            WhipSim q = new WhipSim(1) { Left = 0, Right = 1920 };
            q.Floor = delegate { return q.Held ? 1080 : 1032; };
            q.Drop(830, -420);
            return q;
        }

        static double Stretch(WhipSim q)
        {
            double m = 0;
            for (int i = 0; i < WhipSim.N - 1; i++)
            {
                double L = i < WhipSim.H ? 17 : 14.5;
                m = Math.Max(m, Math.Sqrt(Math.Pow(q.X[i + 1] - q.X[i], 2) + Math.Pow(q.Y[i + 1] - q.Y[i], 2)) / L);
            }
            return m;
        }

        static void Sim(string dir)
        {
            const double dt = 1 / 60.0;
            WhipSim q = New();
            int settled = -1; double worst = 0;
            for (int f = 0; f < 60 * 25; f++)
            {
                q.Step(dt, 0, 0); worst = Math.Max(worst, Stretch(q));
                if (settled < 0 && q.Settled) settled = f;
                if (f == 25 || f == 45 || f == 60 || f == 600) Shot(q, Path.Combine(dir, "drop" + f + ".png"));
            }
            Console.WriteLine("drop: settles at {0:0.0}s, max stretch {1:0.00}, rest speed {2:0.0}", settled * dt, worst, q.MaxSpeed());

            Throws();
            Run(dir, "idle", delegate(double t) { return new PointF(900, 500); });
            Run(dir, "slow", delegate(double t) { return new PointF(900 + 250 * (float)Math.Sin(t * 2.2), 500); });
            Run(dir, "medium", delegate(double t) { return new PointF(900 + 220 * (float)Math.Sin(t * 5), 500); });
            Run(dir, "fast", delegate(double t) { return new PointF(900 + 260 * (float)Math.Sin(t * 10), 500); });
            Run(dir, "flick", delegate(double t)
            {
                double p = t % 1.5;   // slow wind-up left, sharp throw right, stop
                double x = p < 0.7 ? -300 * Smooth(p / 0.7) : p < 0.86 ? -300 + 600 * Smooth((p - 0.7) / 0.16) : 300 - 300 * Smooth((p - 0.86) / 0.64);
                return new PointF((float)(900 + x), 500);
            });
            Run(dir, "chop", delegate(double t)
            {
                double p = t % 1.5;
                double y = p < 0.7 ? -250 * Smooth(p / 0.7) : p < 0.85 ? -250 + 450 * Smooth((p - 0.7) / 0.15) : 200 - 200 * Smooth((p - 0.85) / 0.65);
                return new PointF((float)(900 + y * 0.6), (float)(500 + y));
            });
        }

        // Click repeatedly at random spots while the mouse drifts; count the clicks that crack.
        static int Clicks(WhipSim.Lash L, int n, int seed, out double avg)
        {
            Random r = new Random(seed); WhipSim q = New(); q.L = L; avg = 0;
            for (int f = 0; f < 150; f++) q.Step(1 / 60.0, 0, 0);
            double x = 900, y = 500; int hits = 0;
            q.TakeInHand(x, y);
            for (int f = 0; f < 60; f++) q.Step(1 / 60.0, x, y);
            for (int k = 0; k < n; k++)
            {
                double nx = 100 + r.Next(1720), ny = 120 + r.Next(850); int gap = 45 + r.Next(50);
                int d = x > 1400 ? -1 : x < 520 ? 1 : r.Next(2) * 2 - 1;
                q.Strike(d, 0);
                double top = 0;
                for (int f = 0; f < gap; f++)
                {
                    double m = Smooth((f - 35) / (double)(gap - 35));
                    q.Step(1 / 60.0, x + (nx - x) * m, y + (ny - y) * m);
                    if (f >= 42 || !q.CanCrack) continue;
                    if (top <= WhipGame.CrackSpeed && q.TipSpeed > WhipGame.CrackSpeed)
                    {
                        When += f / 60.0; if ((q.X[WhipSim.N - 1] - x) * d > 0) Ahead++;
                        if (ShotDir != null && k < 3) Shot(q, Path.Combine(ShotDir, "lash" + k + ".png"));
                    }
                    top = Math.Max(top, q.TipSpeed);
                }
                x = nx; y = ny; avg += top / n; if (top > WhipGame.CrackSpeed) hits++;
            }
            return hits;
        }

        static double When; static int Ahead; static string ShotDir;

        static void Pickup()
        {
            int hit = 0; Random r = new Random(5);
            for (int k = 0; k < 40; k++)
            {
                WhipSim q = New();
                for (int f = 0; f < 230 + k; f++) q.Step(1 / 60.0, 0, 0);
                int p = r.Next(WhipSim.N); double x = q.X[p], y = q.Y[p], top = 0;
                q.TakeInHand(x, y); q.Strike(k % 2 * 2 - 1, 0.18);
                for (int f = 0; f < 60; f++) { q.Step(1 / 60.0, x, y); if (q.CanCrack) top = Math.Max(top, q.TipSpeed); }
                if (top > WhipGame.CrackSpeed) hit++;
            }
            Console.WriteLine("first click on a whip lying on the taskbar: {0}/40 cracked", hit);
        }

        static void Reach()
        {
            foreach (double re in new[] { 350.0, 450, 550, 650 })
                foreach (double fy in new[] { 40.0, 130 }) foreach (double fx in new[] { 240.0, 340 }) foreach (double by in new[] { -100.0, -200 })
                {
                    double e; int h = Clicks(new WhipSim.Lash { Reach = re, FwdX = fx, FwdY = fy, BackY = by }, 60, 11, out e);
                    Console.WriteLine("reach {0} fwd {1},{2} backY {3}: {4}/60 tip {5:0}", re, fx, fy, by, h, e);
                }
        }

        static void Scan()
        {
            List<WhipSim.Lash> all = new List<WhipSim.Lash>();
            foreach (double bx in new[] { 130.0, 200, 270 }) foreach (double by in new[] { -150.0, -60 })
            foreach (double fx in new[] { 160.0, 250, 340 }) foreach (double fy in new[] { -30.0, 60 })
            foreach (double w in new[] { 0.16, 0.22 }) foreach (double th in new[] { 0.09, 0.13 })
                all.Add(new WhipSim.Lash { BackX = bx, BackY = by, FwdX = fx, FwdY = fy, WindT = w, ThrowT = th });
            string[] res = new string[all.Count];
            System.Threading.Tasks.Parallel.For(0, all.Count, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Math.Min(4, Environment.ProcessorCount / 2)) }, delegate(int i)
            {
                double e; WhipSim.Lash l = all[i]; int h = Clicks(l, 24, 3, out e);
                res[i] = string.Format("{0:00}/24 tip {1:00000}  back {2},{3} fwd {4},{5} wind {6} throw {7}", h, e, l.BackX, l.BackY, l.FwdX, l.FwdY, l.WindT, l.ThrowT);
            });
            Array.Sort(res); Array.Reverse(res);
            for (int i = 0; i < 12; i++) Console.WriteLine(res[i]);
        }

        // Throw it around at random, let go, and make sure it always comes to rest on the floor.
        static void Throws()
        {
            Random r = new Random(3); double worst = 0, sum = 0; int never = 0, bad = 0; const int trials = 200;
            for (int k = 0; k < trials; k++)
            {
                WhipSim q = New();
                for (int f = 0; f < 200; f++) q.Step(1 / 60.0, 0, 0);
                int p = k % 3 == 0 ? r.Next(WhipSim.N) : 2;
                q.Grab(q.X[p], q.Y[p]);
                double x = q.X[p], y = q.Y[p], sp = 2 + r.NextDouble() * 9, ax = 100 + r.Next(700), ay = 100 + r.Next(300);
                for (int f = 0; f < 60 + r.Next(60); f++)
                {
                    double m = Smooth(f / 30.0), t = f / 60.0;
                    q.Step((1 + r.NextDouble()) / 90.0, x + (960 + ax * Math.Sin(sp * t) - x) * m, y + (500 + ay * Math.Cos(sp * 0.7 * t) - y) * m);
                }
                q.Release();
                double el = 0;
                while (!q.Settled && el < 20) { double d = (1 + r.NextDouble() * 0.4) / 72.0; q.Step(d, 0, 0); el += d; }
                if (!q.Settled) never++;
                for (int i = 0; i < WhipSim.N; i++)
                    if (!(q.X[i] >= 0 && q.X[i] <= 1920 && q.Y[i] <= 1034 && q.Y[i] > 700)) { bad++; break; }
                worst = Math.Max(worst, el); sum += el;
            }
            Console.WriteLine("throws: {0} trials, never settled {1}, out of place {2}, avg {3:0.0}s, worst {4:0.0}s", trials, never, bad, sum / trials, worst);
        }

        static double Smooth(double t) { t = Math.Max(0, Math.Min(1, t)); return t * t * (3 - 2 * t); }

        static void Run(string dir, string name, Func<double, PointF> hand)
        {
            WhipSim q = New();
            for (int f = 0; f < 300; f++) q.Step(1 / 60.0, 0, 0);
            q.Grab(q.X[2], q.Y[2]);
            double gx = q.X[2], gy = q.Y[2], max = 0, st = 0, cool = 0; int cracks = 0, shot = 0;
            for (int f = 0; f < 60 * 8; f++)
            {
                double t = f / 60.0, k = Smooth(t / 0.6);
                PointF h = hand(t);
                q.Step(1 / 60.0, gx + (h.X - gx) * k, gy + (h.Y - gy) * k);
                if (t < 1.5) continue;
                cool -= 1 / 60.0; st = Math.Max(st, Stretch(q));
                max = Math.Max(max, q.TipSpeed);
                bool c = q.TipSpeed > WhipGame.CrackSpeed && cool <= 0;
                if (c) { cracks++; cool = 0.3; }
                if ((c && shot == 0) || (f == 470 && shot == 0)) { shot++; Shot(q, Path.Combine(dir, name + ".png")); }
            }
            Console.WriteLine("{0,-7} max tip {1,6:0} px/s  cracks {2,2}  stretch {3:0.00}", name, max, cracks, st);
        }

        static void Shot(WhipSim q, string path)
        {
            using (Bitmap b = new Bitmap(1920, 1080)) using (Graphics g = Graphics.FromImage(b))
            {
                g.Clear(Color.SteelBlue); g.FillRectangle(Brushes.Black, 0, 1032, 1920, 48);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Art.Whip(g, q.X, q.Y, 1, true);
                Effects e = new Effects(1); e.Crack(q.X[49], q.Y[49], q.TipVX, q.TipVY, 0.7); e.Step(0.05);
                if (q.Held) e.Draw(g);
                b.Save(path, ImageFormat.Png);
            }
        }
    }
}


