# Squagle

A pen-first notebook for engineering coursework, for Windows. The rule that drives everything:
**the pen writes, fingers move the page, and nothing happens that you didn't ask for.**

This repository currently holds **milestone 1: the pen and ink prototype**. It exists to answer one
question on the real device (HP OmniBook 2-in-1 with the HP Tilt Pen 2.0): does writing feel at least
as good as OneNote, with none of OneNote's pen problems? If yes, we keep building natively on WinUI 3.

## What the prototype does

| You do | What happens |
| --- | --- |
| Write with the pen tip | Ink, with pressure. The pen never pans the page and never opens a typing or handwriting panel. |
| Hold the **lower** pen button while writing | Eraser (whole strokes), only while held |
| Hold the **upper** pen button while writing | Lasso select, only while held. Then drag the selection with the pen to move it. |
| Tap the **upper** button while hovering | Tool wheel at the pen tip. Same tools, same order as the top-right ribbon. |
| One finger | Pan |
| Two fingers | Pinch zoom and pan |
| Two-finger tap / three-finger tap | Undo / redo |
| Rest your palm while writing | Ignored. Touches are ignored while the pen is near the screen, and big contacts are treated as palms. |
| Mouse | Left button draws (for testing), right or middle drag pans, wheel scrolls, Ctrl + wheel zooms |

Keyboard: `Ctrl+Z` undo, `Ctrl+Y` redo, `P` white pen, `H` highlighter, `E` eraser, `V` lasso,
`G` grid, `Delete` delete selection, `Esc` close wheel / clear selection, `Ctrl+0` reset zoom,
`F11` full screen, `F12` show or hide the test panel.

The top bar follows the approved design: page tools on the left (free hand), title and search in the
centre, writing tools on the right (pen hand), favourite pens nearest the corner. Tools that belong to
later milestones are shown dimmed so the layout can be judged, but they do nothing yet.

The **test panel** (bottom left) shows what the pen reports live (pressure, tilt, which button signal is
on), the measured input-to-screen time, palm contacts ignored, and whether Windows says the laptop is in
laptop or tablet mode. **Copy report** puts a summary on the clipboard to paste back into the project.

## Run it

### Option A: download the ready-made build (no installs)

1. Open the repository's **Actions** tab on GitHub, click the newest green **Build** run.
2. Under **Artifacts**, download **Squagle-x64** (Intel or AMD laptops, which includes the HP OmniBook
   2-in-1 models) or **Squagle-ARM64** (Snapdragon laptops). If you're not sure, open
   **Settings > System > About** and look at "System type": "x64-based processor" means x64.
3. Unzip it anywhere, open the folder and double-click **Squagle.exe**. If Windows SmartScreen warns
   about an unknown app, click **More info > Run anyway** (it's unsigned because it's your own build).

### Option B: build it yourself in Visual Studio

You only need to do steps 1 to 3 once.

1. **Install Visual Studio Community** (free) from <https://visualstudio.microsoft.com/downloads/>.
   Run the installer you downloaded.
2. When the installer shows the **Workloads** tab, tick **WinUI application development**, then click
   **Install** (bottom right). It's several gigabytes, so expect 15 to 45 minutes. Restart if asked.
   - Already have Visual Studio? Open **Visual Studio Installer**, click **Modify** next to your
     Visual Studio, tick **WinUI application development**, click **Modify**.
3. **Get the code.** Easiest: on the repository's GitHub page, click the green **Code** button,
   then **Download ZIP**, and unzip it (for example to `Documents\Squagle`). If you use Git instead:
   `git clone https://github.com/ukrnguy/Squagle.git`
   - To test a pull request before it's merged, switch branches first (the branch dropdown above the
     file list on GitHub), then download the ZIP.
4. Open Visual Studio and choose **Open a project or solution**, then pick **Squagle.sln** in the
   folder from step 3.
5. In the toolbar at the top, make sure the two dropdowns say **Debug** and **x64** (choose **ARM64**
   instead on a Snapdragon laptop). The green play button next to them should say **Squagle**.
6. Press **F5** (or click the green play button). The first build downloads packages and takes a
   few minutes; later builds take seconds. The app opens maximised.
   - If Visual Studio asks to enable **Developer Mode**, click the link it shows and switch it on.
   - For latency testing, use **Release** instead of **Debug** in step 5 and start with
     **Ctrl+F5** (runs without the debugger attached, which is slower).

## Test checklist

See [docs/TESTING.md](docs/TESTING.md) for the step-by-step test and what to report back.

## Code layout

| Path | What's in it |
| --- | --- |
| `src/Squagle/Controls/InkSurface.cs` | The writing surface: pen, touch and mouse routing, palm rejection, pen buttons, pan and zoom, rendering |
| `src/Squagle/Ink/InkModel.cs` | Strokes, the page document, undo and redo operations, hit testing |
| `src/Squagle/Ink/InkRenderer.cs` | Win2D drawing of strokes and the grid |
| `src/Squagle/Ink/InkDiagnostics.cs` | Live pen numbers, latency samples per mode, the copyable report |
| `src/Squagle/MainWindow.xaml(.cs)` | Window, top bar, tool wheel, test panel, laptop and tablet layout, UI effects |
| `src/Squagle/Platform/NativeMethods.cs` | Tablet-mode detection and turning off Windows' pen ripple and press-and-hold ring |

## Technical notes

- C# on .NET 10, WinUI 3 (Windows App SDK 2.7, stable channel), Win2D 1.4. Unpackaged and
  self-contained, so it runs without installing a runtime.
- **Why not the Windows `InkCanvas`?** In the Windows App SDK, `InkCanvas` and `InkPresenter`
  (with custom drying) exist only in the *experimental* channel (2.4 experimental onwards); the stable
  2.7.2 package doesn't contain them. So this build draws ink itself: pen reports (including the
  coalesced in-between points) go straight into a Win2D swap chain that is presented on every pen
  report, without waiting for the next UI frame, plus a short velocity-based prediction. The test panel
  measures input-to-present time so we can decide with numbers. If it doesn't feel good enough, the next
  step is to try the experimental OS `InkCanvas` wet-ink path, then the Tauri fallback in the plan.
- No `ScrollViewer` and no text boxes exist in the writing view, so the pen has nothing to pan and
  Windows has nothing to open a handwriting panel for.
- The **Build** GitHub workflow compiles x64 and ARM64 on Windows for every push and uploads the
  ready-to-run folders.
