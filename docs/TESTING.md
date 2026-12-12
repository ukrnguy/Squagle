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
