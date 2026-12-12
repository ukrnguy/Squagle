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

Earlier checklists: [v0.13](TESTING-v0.13.md), [polish](TESTING-polish.md), [flashcards](TESTING-study.md),
[symbols](TESTING-symbols.md), [code](TESTING-code.md), [calculations and plots](TESTING-calc.md),
[handwriting](TESTING-handwriting.md), [smart shapes v0.6](TESTING-shapes.md), [M5 export](TESTING-M5-export.md),
[M4 library](TESTING-M4-library.md), [M3 blocks](TESTING-M3-blocks.md), [M2 precision](TESTING-M2-precision.md),
[M1 canvas](TESTING-M1-canvas.md), [M0 ink](TESTING-M0-ink.md).

## Get the build

Squagle updates itself from the newest release (restart it once the update is downloaded), or install
**Squagle-Setup-x64** from the newest green **Build** run.
