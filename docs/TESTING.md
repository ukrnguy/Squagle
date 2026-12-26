# Test reports: nothing to paste

Squagle saves its test report to **Documents\Squagle\Test reports** on its own (30 s after start, every
2 minutes, and when it closes; `latest.txt` is always the newest). The test panel no longer opens at start
(F12 shows it). After a test, just tell Claude which items passed or failed; Claude reads the reports from that
folder on your PC.

# v0.17: device test

Each part adds its items here as it merges.

1. **Settings page (part 0)**: Ctrl , (or the gear at the top left). Settings fills the window with categories
   on the left. Tap each category. Type "hold" in Search settings: Hold time shows under Pen and gestures.
   Change Hold time: it saves at once (no Save button). Esc clears the search, Esc again closes. In the command
   palette (Ctrl K) type "backup": the Settings section offers Backups and updates and opens the page there.
2. **Menus (part 0)**: the top left reads Home, Undo, Redo | Paper, File, Insert, Settings. File has import,
   export, archives and backups; Insert has text, LaTeX, graph, calculation, code, periodic table and symbols.
   Ctrl K with nothing typed lists every command under File, Insert, Draw, Precision and View.
3. **Shaky shapes (part A)**: draw a wobbly circle and hold: it snaps to a circle centred where you meant, not
   pulled toward the wobbly side. Same for an ellipse. Start a line with a little hook, or flick at the end, and
   hold: a straight line, no hook.
4. **Lines and arcs (part A)**: in one stroke, draw a slot (two straight sides, round ends) and hold: one clean
   outline with true half circles. Then a rectangle with rounded corners, then an L with a rounded corner (open).
   Draw a normal rectangle quickly, pausing slightly at each corner: still a sharp rectangle.
5. **Record samples (part A)**: Settings > Recognition > Record shape samples. A fresh page opens with a card
   asking for one shape at a time (33 in all, about 3 minutes). Draw each and lift; the card moves on by itself.
   Stop at any time. Documents\Squagle\Test reports\Samples\shape.jsonl holds them; tell Claude when it's done
   so the next changes are scored on your own strokes.
6. **Writing doesn't snap (part B)**: write a sentence slowly, pausing mid-word with the pen down. Nothing snaps.
   Then draw a big rectangle and hold: it still snaps.
7. **Firm press (part B)**: Settings > Pen and gestures > Firm press to snap > Calibrate, then press firmly three
   times on the page. A notice says the threshold. Draw a rough circle and press hard at the end without
   pausing: it snaps at once. Normal writing pressure never snaps.
8. **Construction lines (part B)**: draw a line very lightly and hold: it snaps thin, faint and dashed. Ctrl P:
   it is missing from the preview until you tick Include construction lines. Inspector > Kind switches it.
9. **Tilt to shade (part B)**: tilt the pen flat and shade: a wide translucent stroke, no snap. Shade inside a
   snapped rectangle or circle: the shape fills with hatching instead, and one Undo removes the hatch.
10. **Hover preview and upper button (part B)**: hover near a rectangle's corner, edge middle or a circle's centre
   with the pen tool: a small orange square, triangle or circle marks the snap point. Select a shape, hover and
   tap the upper button: the Inspector's first control gets focus. Select handwriting and tap it: the convert menu
   opens. With nothing selected: the tool wheel.
11. **Palm rejection (part C)**: write a paragraph with your hand resting on the screen: the page never moves.
   Right after a stroke, touch below-right of it with a finger: ignored. Touch on the left: pans. Settings >
   Palm rejection > Calibrate (1 minute), write as usual, tap with a finger a few times with the pen away: a
   notice gives the learned palm size. The test report's "Palm contacts ignored" line now says why for each.
12. **Math accuracy (part D)**: write a two-line derivation (for example y = 2x + 1 and below it y' = 2), select
   both lines and convert to LaTeX: one block with both lines aligned. Convert a formula, then fix one symbol
   in it (double-tap the block). Do the same fix on another formula: the third time that misreading appears it
   is fixed for you (Settings > Recognition > Forget remembered fixes clears them).
13. **Math samples and the newer model (part D)**: Settings > Recognition > Record math samples, write the 15
   formulas (tap Next after each). Then Math model > Compare formula models: it downloads MFR 1.5 (about
   120 MB), reads your formulas with both, keeps the clearly better one and deletes the other. The notice says
   the scores; tell Claude which won.
14. **Units (part E)**: in a calculation block type `F = 12 kN`, `A = 300 mm^2`, `F / A`: 40 MPa. `6 m / 2 s` gives
   3 m/s. `2 m + 3 s` shows an error. `F -> lbf` shows the force in lbf.
15. **Across blocks (part E)**: a second calculation block lower on the same page can use F and A. Change F in
   the first block: the second updates.
16. **Plot a written equation (part E)**: write y = x^2 - 1 by hand, select it, Convert > Handwriting to plot: a
   LaTeX block with a plot under it. Select any formula block: the selection bar has a Plot button.
17. **Handwriting search (part F)**: write a few words on a page ("shear force diagram"), wait half a minute,
   then Ctrl K and type "shear": the page shows up under handwriting. Click it: the page opens and the word
   glows yellow for a few seconds. Older pages get read in the background too (one every 15 s); the test report
   logs each page read. Settings > Recognition > Find handwriting in search turns it off.

# v0.16: device test

About 10 minutes. Done when:

1. **Crosshair**: write a few words. No crosshair appears between letters or right after lifting the pen. Hold
   the pen still above the page for a moment: a thin crosshair shows, with no tag; X and Y are in the status bar.
   Turn on MEAS (D) or take out the ruler: the crosshair shows at once while hovering. Settings > Pen gestures >
   Crosshair: try Always and Off.
2. **Still owed from v0.13: hold to resize.** Draw a line, hold still until it snaps, then keep the pen down and
   move it: the line follows. Same for a circle and a rectangle. This was never confirmed on the HP pen.
3. **Rough axes**: draw a horizontal line and hold until it snaps; within 10 s draw a vertical line through its
   middle and hold. Both turn into a four-quadrant graph. Undo: the two lines come back. Draw an L (vertical,
   then horizontal from its bottom): a first-quadrant graph.
4. **Inside a group**: group a few shapes. Tap the group, then tap one shape in it: only that shape is selected
   with its handles, and a dashed yellow frame shows the group. Drag a handle, change its dash or width. Tap the
   empty paper, then the group again: it is still one group with the edited shape in it.
5. **Export preview**: Ctrl P. The sheet shows as it will print. Turn White paper off and on, and Paper pattern:
   the preview redraws. Save PDF... then picks a file.
6. **Shelves**: Home (Ctrl H) > New shelf "Fall 2026". Drag a notebook cover onto it (or the cover's menu >
   Move to shelf). It moves; File Explorer shows Documents\Squagle\Notebooks\Fall 2026 with the .sqn inside.
   Fold the shelf (▾), change its colour, rename it, then remove it: the notebook is back under Not on a shelf.
   Pin a notebook: it shows under Pinned at the top. Moving the notebook you have open keeps you on that page.
7. **Drag to reorder**: Ctrl L. Drag a page onto another page: it moves below it. Drag a section onto another
   section: they swap places.
8. **Names**: New page (Ctrl T). Write a heading on the first line, then start a second line: within a few
   seconds the tab and title bar show the heading as the page name. A page you leave with unreadable ink gets
   "Notes, Dec 19". Tap the page name in the title bar: rename it. On Home, tap a notebook's title or a section
   heading to rename it.
9. **Home search**: type part of a page title or a word from a text box: matching pages show as thumbnails.
10. **Periodic table**: Ctrl E (or the ruler button > Periodic table). Tap Fe: the card shows 55.845 g/mol,
    [Ar] 3d⁶ 4s², EN 1.83, ox. +3, +2. Colour by electronegativity: the table shades dark to yellow. Tap
    Halogen in the legend: the other elements fade. Type CuSO4·5H2O in Molar mass: 249.685 g/mol with each
    element's share. Insert on page: a text box lands in the middle of the page. Keep writing on the right while
    the table is open.
11. **Crash trail**: if Squagle ever closes by itself, %LOCALAPPDATA%\Squagle\crash.log now names what it was
    doing (the next start copies the trail in). Tell Claude and it can read it.

# Engineering look v2 (v0.15 part A): device test

About 3 minutes. Done when:

1. **Quieter orange**: the active tool is a solid orange tile (RAL 2010, darker than before) with a black icon.
   Yellow, blue, green and red in the app chrome are calmer too. Your pen colours are unchanged.
2. **Status bar**: X, Y and L sit in small dark wells with labels. GRID/SNAP/ORTHO/MEAS light as yellow keys
   with black text and a dot; off keys are plain.
3. **Inspector**: select a shape. Sections read 01 GEOMETRY, 02 STYLE, 03 CONSTRAINTS on a slightly lighter band
   with a line running to the edge. A locked value's box shows diagonal hatching.
4. **Sheets**: the page rail shows S-01, S-02; the current sheet number is an orange tile.
5. **Rulers**: thin rulers on the top and left canvas edges, numbers in mm every 5 squares, an orange mark
   following the pen. Zoom in and out: ticks stay readable.
6. **Crosshair**: changed in v0.16 (see above).
7. **Selection**: orange square grips at the corners, and yellow W and H dimension lines above and left of the
   selection that update while you drag a corner.

# Groups, merge, mirror (v0.15 part E): device test

1. **Group**: lasso a few shapes and some ink. The chip shows Group first; tap it (or Ctrl G). Tap any one part
   later: the whole group selects, moves, turns and scales as one. Undo ungroups in one step.
2. **Ungroup**: select the group: the chip shows Ungroup first (or Ctrl Shift G). Parts select one by one again.
3. **Copy a group**: Ctrl D or copy/paste a group: the copy is its own group (moving it doesn't take the original).
4. **Merge**: draw a rectangle and a circle overlapping it, lasso both. Chip Merge offers Union, Subtract,
   Intersect. Subtract with the circle inside the rectangle leaves a hole (fill shows it). An orange trace runs
   round the outline once, a note gives the area, and the Inspector shows 04 SECTION: area and centroid in mm.
   Undo brings both shapes back.
5. **Mirror**: select a shape (or a group), tap Mirror, then tap a drawn line: a mirrored copy appears on the
   other side of it. Tap empty paper instead: the copy is mirrored across a vertical line there.
6. **Save**: close and reopen: groups and merged outlines (with holes) come back. Notebooks from v0.14 still
   open (the file format moves to version 5 on first open).

# True curves (v0.15 part D): device test

1. **Snap**: insert a four-quadrant graph (Graph button). Inside it, draw a rough straight line, a parabola, an
   S-shaped cubic, a rising exponential and a wave, holding the pen still at the end of each. Each snaps to a
   smooth curve of the right family (the Inspector title says which). The same strokes drawn off the graph snap
   as ordinary shapes, as before.
2. **Grade**: select a curve: three handles (start, middle-right, end). Drag the middle one up and down: the curve
   bends through the pen while its start stays put. Drag an end handle: the span grows or shrinks.
3. **Inspector**: 02 STYLE (colour, width, line), 05 CURVE: Family (Line, x², x³, eˣ, sin) refits the curve,
   the equation in yellow (3 significant figures, units = graph ticks) and the grade value.
4. **Tangent**: chip Tangent, then tap a point on the curve: a short tangent line appears there.
5. **Area**: chip Area, tap two limits: the region down to the x axis is hatched and a note shows its area.
6. **Move and save**: drag the curve elsewhere, then drag its grade handle: it edits in place (no jump). Undo,
   close and reopen: curves come back identical. PDF export draws them smooth.

# Vector graphs (v0.15 part C): device test

1. **Insert**: tap Graph on the top bar. The menu offers four-quadrant axes, first quadrant, 3D and Plot. Each
   axes option drops a graph in the middle of the view, in your pen colour, already selected.
   The shape menu's Graphs group places the same three.
2. **Constant width**: drag an arrow tip outward to about three times its length. The line stays the same
   thickness; ticks keep their spacing (more ticks appear, they don't stretch). The arm never changes
   direction and never goes shorter than one square.
3. **Move**: drag the origin handle: the whole graph moves.
4. **Chip**: with a graph selected the chip shows Ticks and Grid (not Dash/Fill/Arrows). Ticks cycles 5, 10,
   20 mm; Grid draws faint lines over the area the arms reach (not on 3D).
5. **Inspector**: 01 GRAPH has Ticks and Grid choices, 02 STYLE colour and width.
6. **Undo and save**: undo/redo each change; close and reopen: graphs come back identical. Export a PDF:
   axes, ticks, grid and heads appear (the x/y/z labels don't, in this version).

# Style and drawing frame (v0.15 part B): device test

1. **Chip**: select a line or open curve: the chip shows Dash and Arrows. Tap Dash: solid, dashed, dotted,
   centre line in turn (a short note names each). Tap Arrows: none, end, both. Select a closed shape: Fill
   cycles none, shade, hatch.
2. **Inspector 02 Style** has the same choices (Arrows: None, Start, End, Both on open shapes).
3. **Pen opacity**: right-click or long-press a pen, set Opacity to 40%, Save. Write over other ink: it shows
   through, and one stroke crossing itself doesn't get darker where it overlaps.
4. **Eyedropper**: in the same pen editor tap "Pick a colour from the page", then tap a stroke: the pen takes
   that colour.
5. **Drawing frame**: Paper > Layout > Drawing frame. The sheet gets a border (wider on the left), zones A to F
   down the sides and 1 to 8 along the top and bottom in drafting lettering, and centring marks.
6. **PDF**: export a page with a dashed arrow and a hatched shape: both look the same in the PDF, still sharp
   when zoomed in.

# CAD shell (v0.14 part A): device test

Goal: the new shell looks the same every time, every region has one job, and every new command has a pen
route. About 5 minutes, at your normal 150% scaling. Done when:

1. **First-run tour**: the first start after the update shows a 3-step card (hold to snap, status bar keys,
   command palette). Skip ends it; it doesn't come back on the next start. Settings > Help > Show the tour,
   or "tour" in the command palette, replays it.
2. **Flat graphite**: no wallpaper tint anywhere (Mica and acrylic are gone). Bars are warm dark grey, the page
   is one step lighter, dividers are thin 1 px lines that stay crisp.
3. **Title bar**: logo, then *Notebook / Section / Page* with the page name bright, and a small dot after it
   that is green when saved and turns yellow for a moment while saving. The streak sits on the right.
4. **Tool bar**: left: Home, Undo, Redo | Paper, Insert, Export. Centre: "Search or run a command" with a
   Ctrl K key cap. Right, from the corner inward: Pen 1, 2, 3 | highlighter, eraser, lasso | shapes, graph,
   text, LaTeX, ruler. The active tool has a 2 px orange bar under it and an orange icon, with no filled box.
5. **Command palette**: tap the command field with the pen, press Ctrl K, or tap the upper pen button and then
   the magnifier in the wheel's centre. Type "ortho", "protractor", "plot", "settings" or a page title:
   commands come first with their shortcut, then pages. Tapping a command runs it; Enter runs the first.
6. **Status bar** (bottom, 28 px): left "1 sq = 5 mm". Centre: X and Y in mm under the pen tip as you hover;
   while drawing a shape that snapped, L with the length and angle. Right: GRID SNAP ORTHO MEAS (MATH greyed
   for now), lit yellow when on; tap each with the pen. G, S, F8 and D toggle them too. ORTHO on: rotating a
   selection always lands on 15° steps. The zoom % on the right resets the view when tapped.
7. **Page rail**: sheets numbered 01, 02, 03 in a monospace font with a thin notebook-colour tick; open, each
   row also has a small thumbnail and the title. Collapsed it is 48 px with just the numbers.
8. **Selection chip**: lasso some ink: one row of icons (convert, duplicate, colour, thickness, delete, more)
   floats above and left of the selection, never over the rotate handle. More has Copy, Cut, Select all.
9. **Inspector**: select a shape: a 264 px panel slides in from the right edge without moving the page. Small
   caps titles (SIZE, STYLE, CONSTRAINTS), grey labels, values right-aligned in a monospace font. Change a value
   and press Enter, or use − and +. Start writing: the selection clears and the panel slides away.
10. **Numbers font**: digits in the status bar, rail and Inspector use JetBrains Mono (a slashed zero, a 1 with
    a flag). If they look like Consolas instead, copy the test panel report (F12) and send it.

# Sharp ink, pen paste, written numbers (v0.14 part B): device test

About 5 minutes. Done when:

1. **Smooth fast strokes**: write quickly (a fast "s", "e" and a circle), then zoom to 400% and 800%. Curves
   are round, with no straight pieces or corners. A highlighter swipe is smooth too, and so is a PDF export.
   If any stroke still looks soft or blocky, open the test panel (F12) and copy the "Sharp" line with the report:
   it shows the tile zoom and DPI against the view's, and should say "exact" when you stop zooming.
2. **Pen paste**: press Win+Shift+S (or Insert > Snip screen) and snip something. Back in Squagle, a
   "Paste picture" chip with a thumbnail appears at the top centre for 8 seconds. Tap it with the pen, then tap
   on the page: the picture lands there. Copying the same picture again doesn't bring the chip back; Esc cancels.
3. **Paper for this page, section or notebook**: Paper > Apply changes to > This section, then pick a pattern
   or a template (Cornell). The open page changes at once and so do the other pages in the section; a notice
   says how many. "This page" (the default) changes only the open page. On an infinite-canvas page, a template
   now shows at the origin, the size of one sheet.
4. **Written numbers**: select a line, then tap its Length field in the Inspector with the pen. A small ink box
   opens; the on-screen keyboard does not. Write 25: after a moment it shows "25"; tap the tick and the line is
   25 mm long. Try "3 cm", "-15" in the angle field, and "L/2" (half the current length). A misread shows in red
   with what it saw. With the mouse, clicking the field still lets you type.

# History, file safety, performance (v0.14 part C): device test

About 5 minutes. Done when:

1. **Copy before the update**: after installing this version, Documents\Squagle\Backups\Before updates has a
   folder named like "2026-12-13 before 0.14.120" with all your notebooks. It happens once per new version.
2. **History**: write a few words, draw a shape, erase something, move something. Long-press Undo (or right-click
   it, or "history" in the command palette, or Ctrl Shift H): the steps are listed newest first by name
   (Ink, Snap to shape, Erase, Move). Tap an older step: the page goes back to just after it, and Ctrl Y brings
   the rest back.
3. **Page snapshots**: keep working on a page for 10+ minutes, close Squagle, reopen it. The History panel shows
   "Page as it was" rows (one per 5 minutes, last hour). Tapping one returns the page to that time.
4. **Restore**: Settings > Backups > Restore this copy (tap twice to confirm), then restart Squagle. Your
   notebooks are back as they were before the update, and a notice says the replaced files are in
   Backups\Replaced. (Try it on purpose only if you're happy to lose today's changes; they stay in Replaced.)
5. **Performance budget**: open the test panel (F12) on an empty page, tap "Heavy test page" (300 shapes,
   10 graphs, 2,000 strokes), paste 5 pictures. Panning with two fingers stays smooth (the panel's Rate line
   should show about 60 frames/s), and tapping a shape opens the Inspector without a visible delay.

Earlier checklists: [v0.13](TESTING-v0.13.md), [polish](TESTING-polish.md), [flashcards](TESTING-study.md),
[symbols](TESTING-symbols.md), [code](TESTING-code.md), [calculations and plots](TESTING-calc.md),
[handwriting](TESTING-handwriting.md), [smart shapes v0.6](TESTING-shapes.md), [M5 export](TESTING-M5-export.md),
[M4 library](TESTING-M4-library.md), [M3 blocks](TESTING-M3-blocks.md), [M2 precision](TESTING-M2-precision.md),
[M1 canvas](TESTING-M1-canvas.md), [M0 ink](TESTING-M0-ink.md).

## Get the build

Squagle updates itself from the newest release (restart it once the update is downloaded), or install
**Squagle-Setup-x64** from the newest green **Build** run.

## Notebook home: device test

Only when Documents is in OneDrive. Do it after the first start of this version.

1. A notice says notebooks now live in `C:\Users\<you>\Squagle\Notebooks`. The same tabs, shelves and pages open.
2. `%LOCALAPPDATA%\Squagle` holds `Notebooks-moved`, and Backups\Before updates holds a copy from today.
3. Close and start Squagle again: no notice, and a line written before closing is still there.
4. Settings > Help and about shows the new folder, and Open notebooks folder opens it.

## First run and Send report: device test

1. On a PC (or Windows account) that never had Squagle: it opens on "Beam with a centre load" in a notebook called
   Example, with an empty My notebook in the next tab. Hold the pen on the 12 in the sums and slide: the answers and the plot follow.
2. Home, hold or right-click the Example cover, Delete the example. It is in the Recycle Bin, and it doesn't come
   back after a restart. Your own notebooks have no such menu line.
3. Settings, Help and about: Privacy and Licences open and scroll, with no internet needed.
4. Send report shows the text first. Check that your name, folders and notebook names are not in it, then Copy it.
5. Open email starts a message to the support address; Ctrl+V pastes the report. Nothing is sent until you send it.

## Drag a number: device test

Make a calculation `P = 6 kN`, `L = 4 m`, `M = P L`, and under it a plot `y = P (L - x)` with `x = 0 .. L`.

1. Hold the pen on the 6: a scale opens under it. Slide right quickly (whole steps), then slowly (tenths). M and the
   plot follow without lag; the old answer is struck through and the old curve is dashed.
2. Lift: Keep and Put back appear. Put back restores everything. Slide again, tap Keep, then Undo once: 6 is back.
3. Slide again and write somewhere else on the page: the number is kept and the pen writes at once.
4. Hold a number without sliding, and hold beside the numbers: the block is selected, as before.
5. The same in a formula block `P = 6`, and with the mouse.
6. Keyboard: N, arrows, Shift+arrows, Tab, Enter, Esc. With Narrator on, the number and answers are read.
7. Settings > Pen and gestures: "Guess first" shows "?" until you lift; "Drag a number" off makes a hold select again.
8. Zoom out to 40% and slide: Keep and Put back are still easy to hit.

## Moving scenes and motion: device test

1. Insert > Moving scene shows three pictures. Pick the beam: it lands on the grid, drawn like the sheet.
2. Hold the 10 of `P = 10 kN` and slide: the beam bends more, the old bend stays dashed, RA, RB and M max follow. Hold the
   load arrow itself: the same number slides. Keep, then Undo once.
3. Cantilever and mass on a spring: the same. Hold the hanging mass and slide.
4. Tap a scene with the Text tool, delete the E and I lines, Ctrl+Enter: "needs E and I", and the beam still draws. Write
   `E = 70 GPa` and `I = 8.33e-6 m^4` in a calculation above it: the scene picks them up.
5. Keyboard: Ctrl+K, "cantilever", Enter, then N, Tab to the load, arrows, Enter. With Narrator on, the answers are read.
6. Draw a rough circle and hold: the shape settles. Place `P = 6 kN`, `L = 4 m`, `M = P L`: the answers count up and a green
   line closes under M. Start writing at once: nothing lags and nothing moves.
7. Settings > Window: Motion off (or animation effects off in Windows) and all of that appears at once. Quiet tick on:
   a soft tick on a snap and on a final answer.
8. Close and reopen the notebook, and export the page as PDF: the scenes are there.

## 3D graphs: device test

1. Insert > 3D graph of z = f(x, y), Ctrl+Enter: a saddle lands on the grid. Or write `z = x^2 - y^2`, convert it to a formula
   and press Plot: it goes 3D by itself. `y = x^2` still makes a flat plot.
2. Tap the graph with the pen: orange frame, a cube and - + cells. Drag: it turns with no lag and gets finer when you lift.
3. Tap F, T and S on the cube, then + and -. Tap outside: it falls asleep, no dot is left, and one Undo brings the old view back.
4. Tap it, then start writing beside it: the first stroke is ink.
5. Write `a = 2` in a calculation and `z = a x y` in a graph below it. Hold the 2 and slide: the surface follows.
6. `z = sqrt(9 - x^2 - y^2)` leaves the outside empty, and `z = 1/(x^2 + y^2)` is cut at the top, not squashed flat.
7. Keyboard: 3, arrows, Shift+arrows, F, T, S, + and -, Enter or Esc. With Narrator on, each view is read.
8. Settings > Pen and gestures > Turn 3D graphs off: a tap draws a dot, and 3 still works.
9. Close and reopen the notebook, and export the page as PDF: the graphs are there, seen from where you left them.

## 3D vectors and solids: device test

1. Insert > 3D vectors, Ctrl+Enter: two white arrows, an orange sum and a table of sizes and angles land on the grid.
2. Tap it: small orange squares sit on the two tips. Drag one: it moves along one axis at a time, a dashed line shows which, and
   the table follows. Drag anywhere else and the picture turns. Tap outside, then Undo once: the old numbers and view are back.
3. Edit it to `r = (2, 1, 0) m`, `F = 3i + 4j + 5k kN at r`, `M = r x F`: M is yellow with square corners at its start.
4. Insert > 3D solid. Try `box 2 1 1`, `cone r=1 h=2`, `sphere r=1`, `tube R=1 r=0.8 h=2` too. Turn each: hidden edges stay
   dashed and the size labels stay level. Volume, surface and centroid are listed.
5. Write `a = 2 m` in a calculation and `cylinder r=a h=3 m` below it. Hold the 2 and slide: the cylinder follows.
6. Write `F = 3i + 4`: the picture says "Worth another look" and why.
7. Keyboard: 3, Tab to a tip, X, Y, Z (Shift for shorter), arrows, Enter or Esc. With Narrator on, the sizes are read.
8. Close and reopen the notebook, and export the page as PDF: the pictures are there.

## v0.18: device test

Do these four lists above, in this order: Drag a number, Moving scenes and motion, 3D graphs, 3D vectors and solids.

## Claude connector (v0.19): device test

Needs Claude for Windows. Installing works on any plan as far as we know; note it here if the free plan refuses.

1. Settings > Claude: it is off. Turn it on, tick one notebook, press Install in Claude. Claude opens an install window with
   the Squagle icon; press Install. If a Windows warning appears instead, write down its words.
2. In a new Claude chat ask "What is on my beam page?" with your own page name. It finds and reads the page.
3. Ask about a notebook you did not tick: Claude says it isn't shared.
4. Untick the notebook and ask again in the same chat: not shared, with no restart. Turn the switch off: nothing is shared.
5. In Claude, + > Squagle > "Give me a hint, not the answer": one hint, and no finished solution.
6. Write in the notebook while Claude reads it: no lag and nothing lost. Move it to another shelf, ask again: it still works.
7. By keyboard only: Tab through Settings > Claude, Space ticks a notebook. Narrator reads each name and its state.

## Study table: device test

Needs two PCs with Squagle (or one PC and a friend). The Table button shows once the relay address is in `TableConfig.cs`.

1. Table button (or Ctrl+Shift+T) > read the rules > type a name > Start a table. Copy the link and join on the other PC.
2. Share this page: an orange edge and "Nobody is looking yet." On the other PC tap the tile: the page opens, and new
   writing arrives within about two seconds. The edge now names who is looking.
3. Draw a box round an answer: the other PC shows a hatched cell. Tap "Covered. Show it" beside the box: the answer appears.
4. Write fast for a minute while someone looks: the ink must feel the same as alone.
5. Open another page: sharing stops and "Share this one too?" appears. Undo, a formula, a photo and a PDF page all show up.
6. Turn Wi-Fi off for 20 seconds: "Table is paused", notes keep working. Turn it on: the page catches up by itself.
7. A sixth person is told the table is full. Mute hides someone only for you. Only the starter can take someone off.
8. By keyboard only, with Narrator: start, share, look at a friend's page (arrows, + and -), Esc, leave.

### Marker and what you finished (after the list above)

1. Look at a friend's page and circle something with the pen: it shows on both PCs in your colour and is gone after 30
   seconds. A finger still moves the page, and two fingers zoom. The Marker button lets the mouse and a finger draw too.
2. On the marked page press "Keep Maya's marks": they become ink in one go, and one undo takes them away.
3. Two people mark at once while the owner writes fast: the ink must feel the same as alone.
4. In a friend's menu hide their marker. In Settings > Study table turn all markers off. Neither tells anyone.
5. Box an answer on a page you share: within a few seconds "1 done" is under your name on the other PC. Tap it: the page's
   name, never the answer. Erase the box: it goes away. Answers boxed before you joined don't count.
6. Turn "Show what I finish" off: it is gone on the other PC at once. A friend in the browser can press "I finished one".
7. By keyboard only, with Narrator: M puts a ring in the middle of a friend's page, Ctrl K > Keep friends' marks, open a friend's "done".

### Web page for iPad and Mac (after the two lists above)

Needs GitHub Pages switched on (Settings > Pages > Source: GitHub Actions) and an iPad or Mac.

1. Copy the table's link in Squagle and open it on the iPad: the codes are filled in. Type a name, Join: the shared page opens.
2. Write in Squagle: the ink arrives on the iPad within about two seconds, and formulas and drawings look the same.
3. Apple Pencil marks at once, one finger moves the page, two fingers zoom. Marker lets a finger draw. No page scroll or zoom
   of Safari itself, and no text selection.
4. Lock the iPad for a minute and unlock it: it comes back to the table by itself.
5. A sixth person, a wrong second code, Mute, Report and Leave all say what they do. Try it on a phone, upright.
6. With VoiceOver: join, look at a friend's page, count a problem, leave.

## Checkmarks: device test

1. Write a problem line by line (2x + 1 = 5, 2x = 4, x = 2, then x = 3) and press the Check button or F7. First time it asks to
   download the formula reader. Expect nothing beside line 1, two ticks, then a flag. Note the seconds a line in the test panel's log.
2. Tap the flag: the note lies on the grid and says why. Try "Misread, fix it" (pick a reading or type it) and "Not a mistake".
3. Correct the flagged line and press Check: it gets a tick. Undo: the mark goes at once, and your ink is never touched.
4. In the panel pick "After each line": pause two seconds after starting a new line, and the line above gets its mark. Write
   while it reads: no lag at all. Then "When I box the answer": nothing until you draw a box, which turns green when all lines hold.
5. Two columns, fractions, a sketch with labels, and plain notes: marks stay in the margin, and notes get none.
6. By keyboard only, with Narrator: F7, Shift+F7, arrows, Enter, Delete, Esc.
7. Settings > Recognition > Record working samples: twice through is about 50 lines; the notice says how many were marked and how
   many marks were off. The aim over 200 lines: at most 2 in 100 off, at least 60 in 100 marked. Then send steps.jsonl.

## Tidy-up (build 10): device test

1. Settings > Claude: tick "Also my study record". After a Squagle update press Install in Claude again.
2. Check a page with a slip in it, then in Claude pick "Quiz me on my mistakes": one question about that kind of step, with new
   numbers, and it waits for you.
3. Tap a flag > Not a mistake. Ask Claude for your flagged steps again: that one is gone.
4. A notebook's menu in the library and the + menu: "formula sheet" is there, flashcards are not.

## Before the testers: device test

One sitting with the real pen, about 15 minutes. This list comes before every older one. Install the newest release first.

1. Write half a page with your hand resting on the screen. The ink keeps up, and the page never moves or marks itself.
2. Draw a rough line, circle and rectangle, holding still at the end of each. Each snaps, and moving while still holding sizes it.
3. The lower pen button erases and the upper one selects. Undo five times, then redo five times.
4. Zoom in and out and pan quickly. The ink ends up sharp, with no flashing, missing squares or leftovers.
5. Fold to a tablet, then turn the screen upright. Every button in the top bar shows, and nothing in the bottom bar overlaps.
6. Check my math: write five lines of real homework with one slip on purpose, then press F7. Right lines get no flag. Note how long it takes.
7. Ctrl+P: save the page as a PDF and open it. It has no empty page at the end.
8. Open Squagle again while it is running: the same window comes to the front.
9. Let the PC sleep and wake it, then write. The page is still drawn.
10. Close Squagle right after a last word and start it again: the word is there, and Undo still works.
