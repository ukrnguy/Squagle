# Calculations and plots: device test

Goal: check that you can work numbers out and graph functions right on the page. About 10 minutes.
The feature is done when:

1. **A calculation block** works a problem line by line, with names you define, and shows each answer.
2. **A plot block** graphs one or more y = f(x) curves with readable axes.
3. Both can be edited, moved, resized, exported and found by search.

Earlier checklists: [handwriting](TESTING-handwriting.md), [smart shapes](TESTING-shapes.md),
[M5 export](TESTING-M5-export.md), [M4 library](TESTING-M4-library.md), [M3 blocks](TESTING-M3-blocks.md),
[M2 precision](TESTING-M2-precision.md), [M1 canvas](TESTING-M1-canvas.md), [M0 ink](TESTING-M0-ink.md).

## Get the build

Squagle updates itself from the newest release (restart it once the update is downloaded), or install
**Squagle-Setup-x64** from the newest green **Build** run.

## 1. Calculations (finish check 1)

**Insert** (picture button, top left) > **Calculation**. Type one line each; **Ctrl+Enter** places it,
**Esc** cancels.

- [ ] Type:
      ```
      # cantilever, end load
      P = 2000
      L = 1.5
      E = 200e9
      I = 8.33e-6
      delta = P L^3 / (3 E I)
      ```
      Each line shows its answer on the right in yellow; delta is 0.00135054.
- [ ] `2x`, `3(a+b)` and `30 deg` multiply; `sin(30 deg)` is 0.5. Angles are radians otherwise.
- [ ] Functions: `f(x) = P (L - x)` then `f(0.5)` gives 2000.
- [ ] A mistake (`2 q`) shows a red note saying what's wrong, and the other lines still work.
- [ ] Tap the block with the Text or LaTeX tool (or **Edit** on the selection bar) to change it.

## 2. Plots (finish check 2)

**Insert > Plot of y = f(x)**. It starts with a sine wave.

- [ ] Add lines: `y = x^2 / 8 - 1`, `y = cos(2x)`. Each curve gets its own colour and a legend.
- [ ] `x = 0 .. 10` and `y = -2 .. 2` set the ranges; without a y range it fits the curves.
- [ ] `y = tan(x)` shows breaks at the poles, not vertical walls.
- [ ] Names work here too: `k = 3` then `y = sin(k x)`.
- [ ] Lasso the plot and drag a corner: it gets bigger and stays sharp.

## 3. Everything else (finish check 3)

- [ ] Undo and redo work for adding and editing both blocks.
- [ ] Export the page as PDF: both blocks are in it.
- [ ] Search for "delta" or "tan": the page with the block is found.

## Report back

Paste **Copy report**, plus anything that worked out wrong (what you typed and what it showed).
