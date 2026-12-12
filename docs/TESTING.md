# Smart shapes core (v0.13 part 1): device test

Goal: snapped shapes are exact and stay exact. Curves are smooth, shapes size while you keep holding, lines stay
attached to what they were drawn onto, and old notebooks open unchanged. About 5 minutes. Done when:

1. **Size while holding**: draw a circle, hold still until it snaps, then keep the pen down and drag 40 px
   outward. The radius follows the pen. Same for a line, arrow, rectangle, ellipse, arc and curve.
   If it doesn't, open Settings > Diagnostics and copy the lines that start with "Sizing snapped shape",
   "Pen contact lost" and "Snapped ... placed after".
2. **Smooth curves**: draw an S, a parabola and a wave, hold each until it snaps. Each becomes one smooth curve,
   with no straight pieces at 800% zoom. A zigzag still snaps to sharp straight pieces.
3. **Smooth circles**: circles, ellipses and arcs look smooth at 800% zoom, and in an exported PDF zoomed in.
4. **Bound lines follow**: draw a rectangle, then a line from one of its corners (it binds to the corner).
   Move the rectangle with the lasso: the line's end follows the corner, the far end stays. Undo puts both back
   in one step. Drag the line's bound end away by more than about 24 px: it lets go. A small slip snaps back.
5. **Joined lines**: draw two lines end to end. Drag the shared end's handle: both lines move with it.
6. **Old notebooks**: open a notebook made with v0.12. Every page looks the same; old shapes can still be
   selected, resized and moved (they become smart shapes when first edited).
7. **Copy and paste** a bound line: the copy is free (not bound to anything).

Earlier checklists: [polish](TESTING-polish.md), [flashcards](TESTING-study.md), [symbols](TESTING-symbols.md),
[code](TESTING-code.md), [calculations and plots](TESTING-calc.md), [handwriting](TESTING-handwriting.md),
[smart shapes v0.6](TESTING-shapes.md), [M5 export](TESTING-M5-export.md), [M4 library](TESTING-M4-library.md),
[M3 blocks](TESTING-M3-blocks.md), [M2 precision](TESTING-M2-precision.md), [M1 canvas](TESTING-M1-canvas.md),
[M0 ink](TESTING-M0-ink.md).

## Get the build

Squagle updates itself from the newest release (restart it once the update is downloaded), or install
**Squagle-Setup-x64** from the newest green **Build** run.

# Gestures (v0.13 part 2): device test

Goal: one hold does the right thing everywhere, scribbling erases without surprises, and nothing turns into
something else unless you tap. About 5 minutes. Done when:

1. **Hold ring**: press and hold the pen. An orange ring fills around the tip after a moment and the hold acts
   at about 0.4 s (Settings > Pen gestures > Hold time changes it, 250 to 700 ms).
2. **Hold to select**: hold on a shape: it's selected with its handles. Hold on a handwritten word: the word and
   the ink right next to it are selected. Hold on a calc or picture block: it's selected.
3. **Hold to insert**: hold on empty paper: a ring of five shapes and "•••" appears. Tap a shape: it's placed
   there, selected. "•••" opens the shapes menu. Tap anywhere else and the ring goes away.
4. **Suggestions**: draw a rough blob that doesn't snap and hold: a ring of likely shapes appears when you lift.
   Tap one: your stroke becomes that shape (one undo brings the ink back). Ignore it: your ink stays.
5. **Second chance**: after a shape snaps, a chip shows two other shapes and "Keep ink" for 3 s.
6. **Scratch-out**: write a word, then scribble quickly back and forth over it. It turns red while you scribble
   and disappears when you lift; neighbouring words and a line underneath stay. "Undo" brings it back.
   Shading on empty paper, slow scribbles, m/w/springs and normal writing never erase.
   Scribbling over more than 25 strokes leaves the scribble and asks "Erase N strokes?".
7. **Loop select**: draw a closed loop around a few words: a "Select" chip appears. Tap it: the loop disappears
   and the words are selected. Ignore it: the loop stays as ink.
8. **Measurements**: press D (or the new left-ribbon button). Drawing and sizing a shape shows "4 sq", "r 2 sq",
   etc. Zoom past 200%: the paper shows faint 5-way subdivisions, sizes show one decimal and shapes snap to
   the fine lines. Past 800%: 25-way, two decimals. Press D again: no labels.

# Context over clutter (v0.13 part 3): device test

Goal: pens, exact shape values, the shape menu and Home work by pen without the keyboard popping up. About
6 minutes. Done when:

1. **Favourite pens**: the ribbon shows 3 pens; the tool wheel (upper pen button) shows all 8 on its outer ring.
   Right-click or long-press a pen: change its colour (12 quick colours or a hex colour), width and pressure.
   Save: the ribbon and wheel swatches update and the pen draws with the new settings. Restart: they're kept.
2. **Gentle pressure**: with the default 15%, pressing hard or soft changes the line width only a little.
   Set a pen to 100%: it varies as much as before v0.13.
3. **Properties chip**: select one shape. A chip beside the selection bar shows "r 12.0 mm" or "L 42.0 mm · 30°".
4. **Properties panel**: tap the chip. Type 12 mm for a circle's radius and press Enter: its printed radius
   (PDF export) is 12 mm. The − and + buttons step 1 mm or 5°. The handwriting panel doesn't pop up by itself.
5. **Locks**: lock the radius, drag the circle's handle: it stays 12 mm. Lock a line's length and drag one end:
   the line swings about the other end at the same length.
6. **Style**: set a rectangle to dashed, then hatched fill. It shows on the page and in an exported PDF.
7. **Constraints**: a line drawn from a rectangle's corner lists "Start joined to another shape's corner".
   Remove it (×): moving the rectangle no longer moves the line.
8. **Shape menu**: open it from the Shapes button, Insert > Shapes, the wheel, or "•••" on the hold ring.
   Search "roller" and press Enter: a roller support is placed. Recent lists it next time. Right-click a tile:
   it's pinned in Favorites. Shift+tap places without closing.
9. **Home**: Ctrl+H or the house button. Continue shows your six latest pages with thumbnails; covers show every
   notebook. Open a cover: its pages by section. Tap a page: it opens and Home closes. Right-click a cover:
   Pin to the top.
