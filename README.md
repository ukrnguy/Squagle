# Squagle

A pen-first notebook for engineering coursework, for Windows. The rule that drives everything:
**the pen writes, fingers move the page, and nothing happens that you didn't ask for.**

Built so far:

- **M0, pen and ink prototype** (done): ink smoother than OneNote on the HP OmniBook, the pen never pans,
  no pop-ups, palm rejection, pen buttons and the tool wheel.
- **M1, canvas engine** (done): your notes are saved as you write, reopen where you left off with
  undo history intact, stacked Letter or A4 sheets or an infinite canvas, paper templates, two-finger
  rotate, and a tile cache so busy pages pan and zoom at 60 fps.
- **M2, editing and precision** (done): hold-to-snap shapes with grid and 15° snapping, lasso
  move, resize, rotate and recolour with alignment guides, copy, cut, paste and duplicate, a pixel eraser,
  and a ruler and protractor that pen strokes follow.
- **M3, text, LaTeX and pictures** (done): typed text boxes, LaTeX formulas with a live preview,
  pictures from files, the camera, the clipboard or drag and drop.
- **M4, notebooks, tabs, PDF and search** (done): several notebooks with sections and pages, page
  tabs on the left rail, more paper patterns and page layouts, PDF and slide import to write on, and
  search over titles, tags, typed text, formulas and PDF text.
- **M5, export, backups, settings and installer** (done): PDF export with vector ink and print
  colours, PNG export, .squagle archives, automatic daily and weekly backups, a settings screen, and
  Setup.exe with updates from GitHub releases.
- **Smart shapes** (done): reliable hold-to-snap for lines, arrows, polygons, circles, ellipses and
  arcs; size the shape while the pen is still down; new shapes bind to corners, midpoints, centres, edges,
  tangents and parallel or perpendicular lines; handles and line thickness to edit finished shapes.
- **Handwriting to text and LaTeX** (done): lasso handwriting, then Convert. Text uses the Windows
  handwriting recogniser; formulas use the free Pix2Text MFR model on ONNX Runtime, on the device
  (downloaded once, about 118 MB). Ctrl+Z brings the ink back.
- **Calculations and plots** (done): Insert > Calculation works lines like `delta = P L^3 / (3 E I)`
  with names, functions and degrees; Insert > Plot graphs y = f(x) curves with ranges, legend and gaps at poles.
- **Code blocks and Python** (done): Insert > Code shows Python, MATLAB and C with colours and line
  numbers. Run (selection bar) works a Python block with the Python on the PC; output appears under the code
  and matplotlib figures are added as pictures.
- **Engineering symbols** (done): Insert > free-body diagram and circuit symbols (supports, springs,
  dampers, masses, pulleys, moments, resistors, capacitors, sources…). Lines snap to their connection
  points and follow when a symbol is moved, turned or resized.
- **Formula sheets and flashcards** (done): from the library's notebook menu, Make a formula sheet
  gathers every formula onto a printable page, and Study flashcards quizzes formulas and `term :: meaning` or
  `Q:`/`A:` lines with spaced repetition.
- **v0.16**: the crosshair only shows for precise work; rough axes become a graph; edit one part inside a group;
  PDF export preview; shelves on Home with drag and drop, self-naming pages, tap-to-rename and Home search; a
  periodic table with molar mass (Ctrl E).
- **Icon, streak and motion**: the feather-and-squiggle app icon, a quiet "Day N" writing
  streak in the title strip (one rest day a week), and fade-and-lift motion for notices and the selection bar.

## What it does

| You do | What happens |
| --- | --- |
| Write with the pen tip | Ink, with pressure. The pen never pans the page and never opens a typing or handwriting panel. |
| Hold the **lower** pen button while writing | Eraser (whole strokes), only while held |
| Hold the **upper** pen button while writing | Lasso select, only while held. Then drag the selection with the pen to move it. |
| Tap the **upper** button while hovering | Tool wheel at the pen tip. Same tools, same order as the top-right ribbon. |
| One finger | Pan |
| Two fingers | Pinch zoom and pan; a deliberate twist rotates the page, and it snaps straight when close |
| Two-finger tap / three-finger tap | Undo / redo |
| Rest your palm while writing | Ignored. Touches are ignored while the pen is near the screen, and big contacts are treated as palms. |
| Hold the pen still at the end of a stroke | The stroke snaps to a clean line, circle, ellipse, rectangle, triangle, arc or polyline; with Snap on, corners land on grid crossings |
| Lasso, then drag a corner / the round handle | Resize / rotate the selection (15° steps); drag inside to move, with alignment guides |
| Tap the active eraser | Eraser options: whole strokes or only what it touches, and size |
| Ruler button (or R) | A ruler or protractor; one finger moves it, two turn it; pen strokes along an edge follow it |
| Text tool (T), then tap or drag | A typed text box; tap a box again to edit it. Only this tool (and pasting text) makes text boxes. |
| LaTeX tool (M), then tap | A formula box with a live preview on the page; Enter places it |
| File > Import, Ctrl+V or drag and drop | Pictures from a file, the camera or the clipboard; pasted text becomes a text block |
| Paper button (top left) | Pages or infinite canvas; paper pattern (engineering, square 5 mm or 1/4 in, graph with axes, lined college or wide, dots, isometric, semi-log, log-log, polar, blank); page layout (Cornell, problem set, lab report, lecture notes, weekly planner); Letter or A4 |
| Tab rail (left) | One tab per open page, grouped by notebook with its colour as a thin spine. Tap to switch; hover shows the close button; the yellow dot means changes are being saved. The arrow button narrows the rail to thumbnails. |
| Library button (top of the rail, or Ctrl+L) | Notebooks, sections and pages: new, rename, reorder, move, tags, colour, delete. Tap a page to open it here; Ctrl+tap or "Open in new tab" opens a new tab. |
| Search box (or Ctrl+K) | Searches every notebook: page titles, #tags, typed text, LaTeX and the text of imported PDFs. Tap a result to jump to it. |
| File button (next to Paper) | Import a PDF, picture or screenshot; export the page as PDF (ink stays vector; light paper and dark ink for printing) or the current sheet as PNG; save or open .squagle files; back up now |
| Insert button | Text, LaTeX, graph, calculation, code, periodic table, shapes and engineering symbols |
| Gear button, or Ctrl+, | Settings: a full page with categories (Pen and gestures, Palm rejection, Recognition, Notebooks and paper, Export, Backups and updates, Window, Help and about) and a search box. Changes save at once. |
| File > Import a PDF, or drop a PDF on the page | The PDF becomes a new page after this one, one sheet per PDF page, ready to write on. Slides: save them as PDF first. |
| Mouse | Left button draws (for testing), right or middle drag pans, wheel scrolls, Ctrl + wheel zooms |

Keyboard: `Ctrl+Z` undo, `Ctrl+Y` redo, `P` white pen, `H` highlighter, `E` eraser, `V` lasso,
`G` show or hide the paper pattern, `S` snap to grid, `R` ruler, `Ctrl+C`/`Ctrl+X`/`Ctrl+V` copy, cut,
paste, `Ctrl+D` duplicate, `Ctrl+A` select all, `Delete` delete selection, `Esc` close wheel / clear selection,
`Ctrl+0` straighten and fit the page, `Ctrl+K` or `Ctrl+F` search, `Ctrl+T` new page, `Ctrl+W` close tab,
`Ctrl+Tab` / `Ctrl+Shift+Tab` next / previous tab, `Ctrl+L` library, `Ctrl+P` export PDF, `Ctrl+,` settings, `F11` full screen, `F12` show or hide the test panel.

## Where your notes are

Each notebook is one file in `Documents\Squagle\Notebooks`, for example `My notebook.sqn` (a SQLite
database). New notebooks made in the library appear there too; the open tabs are remembered in
`%LOCALAPPDATA%\Squagle\session.json`. If your
Documents folder is synced by OneDrive, the live file goes to `%LOCALAPPDATA%\Squagle\Notebooks` instead,
because sync tools can corrupt a database that is open. Every change is written within about a quarter of
a second, on a background thread, so a crash loses at most the last moment of ink. The undo history is
saved with the ink (up to 2,000 steps per page).

**Backups**: about 20 seconds after start and then every hour, any notebook without a copy for today is
copied to `Documents\Squagle\Backups\Daily\<date>` and `...\Weekly\<year-week>`. The newest 14 days and 8
weeks are kept (change it in Settings). **Settings** are in `%LOCALAPPDATA%\Squagle\settings.json`.

The **test panel** (bottom left) shows what the pen reports live, draw time, pan and zoom frame times,
tile cache use, save timing and start-up time. **Copy report** puts a summary on the clipboard to paste
back into the project.

## Run it

### Option A: download the ready-made build

**Installer**: from the newest green **Build** run download **Squagle-Setup-x64**, unzip, run the Setup
exe (SmartScreen: **More info > Run anyway**; it's unsigned). It installs per user (no admin), adds a Start
menu entry and can update itself from the repository's Releases (see Settings > Backups and updates).

**Zip, no install**:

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

See [docs/TESTING.md](docs/TESTING.md) for the current milestone's step-by-step test and what to report back.

## Code layout

| Path | What's in it |
| --- | --- |
| `src/Squagle/Controls/InkSurface.cs` | The writing surface: pen, touch and mouse routing, palm rejection, pen buttons, pan, zoom and rotate, composing paper and ink |
| `src/Squagle/Rendering/` | Win2D drawing of strokes (`InkRenderer`), paper and sheets (`PaperRenderer`), the ink tile cache (`TileCache`) |
| `src/Squagle.Core/Ink/` | Strokes, the page document in stacking order, undo and redo, hit testing (no Windows dependencies) |
| `src/Squagle.Core/Precision/` | Shape recogniser, grid and angle snapping, alignment guides, the pixel eraser's cutting |
| `src/Squagle/Controls/InkSurface.Editing.cs` | Selection handles, clipboard, hold-to-snap, pixel eraser, ruler and protractor |
| `src/Squagle/Controls/InkSurface.Blocks.cs` | Text and LaTeX editing boxes, pictures, paste and drag and drop |
| `src/Squagle/Rendering/BlockRenderer.cs` | Draws text, formulas (as outlines) and pictures |
| `src/Squagle.Core/Ink/Blocks.cs` | Text, formula and picture content; blocks keep three corner points so they move, resize and rotate like ink |
| `src/Squagle.Core/Formulas/MathLayout.cs` | LaTeX layout with CSharpMath, recorded as outlines (tested on Linux too) |
| `src/Squagle.Core/Pages/` | Page modes, paper patterns and sheet sizes |
| `src/Squagle.Core/Storage/` | The notebook file: schema, migrations, packed stroke points, autosave and the saved undo history |
| `tests/Squagle.Core.Tests/` | Unit tests for the model, undo, page geometry and the file (round trip, force quit, purge, load time) |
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
- **Tile cache:** finished ink is pre-drawn into 256-DIP tiles at the current zoom and rotation. Panning
  copies tiles; pinch-zoom and rotate stretch them, and once your fingers lift a sharp set is drawn a few
  tiles per frame with the stretched set shown underneath. A new stroke is drawn straight onto the tiles
  it touches, so writing never redraws the page.
- The **Build** GitHub workflow runs the unit tests, compiles x64 and ARM64 on Windows for every push,
  starts the app, kills it, checks that it reopens its notebook, and uploads the ready-to-run folders.
