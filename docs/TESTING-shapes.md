# Smart shapes: device test

Goal: check that sketches turn into clean shapes only when you ask, that you can size them while the pen
is still down, that new shapes lock onto the shapes already there, and that finished shapes stay editable.
About 15 minutes. The milestone is done when:

1. **Hold-to-snap works on the first try** for lines, arrows, triangles, rectangles, squares, pentagons,
   hexagons, circles, ellipses and arcs, even when drawn quickly and sloppily.
2. **Ordinary writing never turns into shapes** (you didn't hold, so nothing changes).
3. **Shapes bind to each other**: ends land on corners, midpoints, centres and edges; lines touch circles
   at a tangent; circles share centres; lines go parallel or perpendicular.

Earlier checklists: [M5 export](TESTING-M5-export.md), [M4 library](TESTING-M4-library.md),
[M3 blocks](TESTING-M3-blocks.md), [M2 precision](TESTING-M2-precision.md), [M1 canvas](TESTING-M1-canvas.md),
[M0 ink](TESTING-M0-ink.md).

## Get the build

Installed with Setup.exe last time? Squagle updates itself from the newest release (it checks about 20
seconds after starting; restart it once the update is downloaded). Otherwise download **Squagle-Setup-x64**
from the newest green **Build** run and install as before.

## 1. Hold to snap (finish check 1)

Draw a shape and, **without lifting the pen, hold still for about half a second**. The sketch becomes a clean
shape. Try each one a few times, fast and messy:

- [ ] Line, and an arrow drawn in one stroke (shaft, then the two barbs).
- [ ] Arrow in two strokes: draw a line and snap it, then draw a small "V" at one end: it joins as a head.
- [ ] Triangle (a near-right one becomes an exact right triangle; a near-equal one becomes equilateral).
- [ ] Rectangle (a near-square one becomes a square), pentagon, hexagon.
- [ ] Circle, ellipse, and an open arc (part of a circle).
- [ ] A shape that is almost level becomes exactly level.

## 2. Adjust while holding

- [ ] After it snaps, keep the pen down and move it: the shape grows, shrinks or turns with the pen. A
      line's end follows the pen; a circle's radius follows; a rectangle's corner follows.
- [ ] A small label above the pen shows the size in millimetres (for example "r 9.3 mm").
- [ ] Lift the pen: the shape stays exactly as shown.

## 3. Your writing stays writing (finish check 2)

- [ ] Write a paragraph of words, numbers ("2", "0", "8", "S") and maths without pausing on the strokes:
      nothing changes.
- [ ] Write normally but rest the pen at the end of a letter by accident: if anything snaps, tell me which
      letter, and undo puts it back (Ctrl+Z).

## 4. Binding to other shapes (finish check 3)

Draw something, then draw a new shape near it and hold. Orange markers show what it locked onto.

- [ ] A line from a rectangle's corner, or from an edge's midpoint ("midpoint").
- [ ] A line that grazes a circle becomes a tangent ("tangent").
- [ ] A circle drawn around another circle's centre shares it ("concentric"); one drawn nearly the same size
      matches it ("same r").
- [ ] A line next to a slanted line turns parallel ("∥") or perpendicular ("⊥").
- [ ] A rectangle drawn against another shares its edge.
- [ ] Binding still works when zoomed in or out (the reach is about 12 screen pixels).

## 5. Edit finished shapes

- [ ] With the lasso button, **tap** a shape: it's selected and yellow handles appear (corners; for a circle,
      rim and centre; for an arc, both ends and the centre).
- [ ] Drag a handle: the shape changes and the new spot binds to other shapes too. Undo restores it.
- [ ] Selection bar > **Thickness**: Fine, Thin, Medium, Thick or Bold changes the line weight.

## 6. Startup time

- [ ] Close and reopen Squagle twice, then **Copy report** and paste it here. The new **Start steps** line
      shows where the start-up time goes, so I can fix the slow start next.

## Report back

Paste the report, plus anything that didn't snap the way you meant (what you drew, and what it became).
