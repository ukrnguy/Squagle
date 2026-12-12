# Handwriting to text and LaTeX: device test

Goal: check that handwriting turns into typed text and that handwritten formulas turn into LaTeX,
on the device, without breaking what you wrote. About 10 minutes. The feature is done when:

1. **Handwriting to text** reads a few lines of your normal writing with only a word or two wrong.
2. **Handwriting to LaTeX** reads typical course formulas (fractions, powers, subscripts, Greek letters,
   integrals) well enough that fixing it takes less time than typing it.
3. **Ctrl+Z** always brings your handwriting back.

Earlier checklists: [smart shapes](TESTING-shapes.md), [M5 export](TESTING-M5-export.md),
[M4 library](TESTING-M4-library.md), [M3 blocks](TESTING-M3-blocks.md), [M2 precision](TESTING-M2-precision.md),
[M1 canvas](TESTING-M1-canvas.md), [M0 ink](TESTING-M0-ink.md).

## Get the build

Squagle updates itself from the newest release about 20 seconds after it starts; restart it once the
update is downloaded. Or install **Squagle-Setup-x64** from the newest green **Build** run.

## 1. Handwriting to text (finish check 1)

- [ ] Write two or three lines of ordinary notes. Lasso them (upper pen button), then **Convert >
      Handwriting to text**. A text block replaces the ink, about the same size, in the ink's colour.
- [ ] Words are in the right order, line by line.
- [ ] **Ctrl+Z**: your handwriting is back. **Ctrl+Y** redoes it.
- [ ] Tap **Edit** on the text block to fix a word.
- [ ] If it says no words were recognised, check Settings > Time & language > Language & region >
      English > Language options > **Handwriting** is installed, and tell me.

## 2. Handwriting to LaTeX (finish check 2)

The first time, Squagle asks to download the formula reader (about 118 MB, once). Say **Download** and
wait for 100%. After that it works offline.

- [ ] Write and convert each of these, one at a time (lasso, **Convert > Handwriting to LaTeX formula**):
  - [ ] `x^2 + y^2 = r^2`
  - [ ] `\frac{P L^3}{3 E I}`
  - [ ] `\sigma = \frac{M y}{I}`
  - [ ] `\int_0^L w(x)\,dx`
  - [ ] `\sqrt{a^2 + b^2}`
  - [ ] `\sum_{i=1}^{n} F_i = 0`
- [ ] Each becomes a formula block. **Edit** shows the LaTeX so you can fix a symbol.
- [ ] Converting takes a few seconds at most (Copy report shows the time per formula).
- [ ] **Ctrl+Z** brings the handwriting back.

## 3. Nothing else changes (finish check 3)

- [ ] **Convert** only shows when the selection has handwriting in it (not for shapes or blocks alone).
- [ ] Shapes and blocks in the same selection stay as they are.

## Report back

Paste **Copy report**, and for any formula that came out wrong, what you wrote and what it became.
