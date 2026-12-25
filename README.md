# Whip.exe

A physics-simulated leather whip that lives on your Windows desktop. It drops in from the top of the screen and lands on your taskbar. Pick it up, swing it, and if the tip moves fast enough, it cracks, with sparks, a slash mark and sound.

It is a single small `.exe` with no installer and no dependencies beyond the .NET Framework.

## Controls

| Action | What happens |
| --- | --- |
| **Click** the whip | Picks it up and lashes |
| **Click** while holding it | Lashes again, in the direction the mouse last moved |
| **Right-click** while holding it | Lets go |
| **Drag** any part of the whip | Swings it by hand; release to throw it |
| **Right-click** the whip when it's not in your hand | Opens the menu |
| **Left-click** the tray icon | Drops the whip in again from the top |
| **Right-click** the tray icon | Opens the menu |

Running `Whip.exe` while it is already open also drops the whip in again, rather than starting a second copy.

If a lash would run into the edge of the screen, it goes the other way.

### Menu

The menu is in Persian:

| Item | Meaning |
| --- | --- |
| دوباره بنداز | Drop again |
| بی‌صدا | Mute |
| خروج | Exit |

## Build

You need 64-bit Windows 10 or 11 with .NET Framework 4.x. The build uses the C# compiler that comes with it, so Visual Studio and the .NET SDK are not required.

```powershell
git clone https://github.com/BenyVK/Whip.exe.git
cd Whip.exe
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Then run it:

```powershell
.\out\Whip.exe
```

## How it works

- **Physics:** the whip is a chain of 50 points with a rigid handle and a rope that gets lighter and more flexible towards the tip. That taper is what lets a flick of the wrist build up into a crack.
- **Crack:** it triggers when the tip passes 8,500 px/s (at 100% display scaling). Faster cracks are bigger and louder.
- **Sound:** the crack is synthesized in code at startup, so there are no audio files.
- **Desktop:** the whip is drawn on a transparent, always-on-top window. When you're not holding it, clicks beside the whip go through to whatever is underneath. While you're holding it, clicks go to the whip. Playing with it doesn't take focus away from the window you're working in.
- **Monitors:** it can move across multiple monitors and rests on the taskbar of whichever one it is over.
- **Idle:** once the whip has settled, the app stops simulating and drawing until something happens.

## Project structure

| File | Purpose |
| --- | --- |
| `Whip.cs` | The whole app: physics, drawing, effects, sound and windows |
| `Dev.cs` | Build-time helper that draws the icon and runs physics checks; not included in `Whip.exe` |
| `app.manifest` | Runs without admin rights and enables per-monitor DPI awareness |
| `build.ps1` | Builds everything into `out\` |

## Physics checks

The build also produces `out\WhipDev.exe`, which tests the simulation without opening a window:

```powershell
mkdir out\shots
.\out\WhipDev.exe sim out\shots
.\out\WhipDev.exe lash out\shots
```

- `sim` drops, swings and throws the whip, and checks that it always comes to rest.
- `lash` counts how many simulated clicks produce a crack.

Both print their results and save screenshots to the folder you give them. `scan` and `reach` take no arguments and compare different settings for the automatic lash.
