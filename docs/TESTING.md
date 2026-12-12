# Code blocks and Python: device test

Goal: check that code reads well on the page and that Python code runs right there, with its output and
plots added under it. About 10 minutes. The feature is done when:

1. **Code blocks** show Python, MATLAB and C with colours and line numbers.
2. **Run** works a Python block with the Python on your PC and shows the output under the code.
3. **matplotlib figures** from a run appear as pictures under the block.

Earlier checklists: [calculations and plots](TESTING-calc.md), [handwriting](TESTING-handwriting.md),
[smart shapes](TESTING-shapes.md), [M5 export](TESTING-M5-export.md), [M4 library](TESTING-M4-library.md),
[M3 blocks](TESTING-M3-blocks.md), [M2 precision](TESTING-M2-precision.md), [M1 canvas](TESTING-M1-canvas.md),
[M0 ink](TESTING-M0-ink.md).

## Before you start

Python needs to be installed for **Run** (code blocks themselves work without it). If `py --version` in a
terminal says nothing, install Python from python.org and tick **Add python.exe to PATH**. For plots, run
`py -m pip install numpy matplotlib` once.

## 1. Code blocks (finish check 1)

**Insert > Code (Python, MATLAB, C)**. Pick the language above the box; **Tab** indents;
**Ctrl+Enter** places it; **Esc** cancels.

- [ ] Paste some Python, some MATLAB (`x = linspace(0, 1); y = x.^2;`) and some C. Keywords are orange,
      strings green, numbers yellow, comments grey, and lines are numbered.
- [ ] MATLAB's transpose `A'` isn't coloured as a string.
- [ ] Tap the block with the Text tool (or **Edit**) to change it.

## 2. Run Python (finish check 2)

Lasso a Python block: **Run** appears on the selection bar.

- [ ] `print(2 + 2)` shows 4 under the code.
- [ ] An error (`print(y)`) shows the Python error in red, pointing at the right line.
- [ ] `while True: pass` stops after a minute and says so.
- [ ] Changing the code clears the old output until you run it again.
- [ ] **Ctrl+Z** takes the output back off.

## 3. Plots from Python (finish check 3)

- [ ] Run:
      ```python
      import numpy as np
      import matplotlib.pyplot as plt
      x = np.linspace(0, 2 * np.pi, 200)
      plt.plot(x, np.sin(x))
      plt.title("sin x")
      ```
      The figure is added as a picture under the block, and can be moved and resized like any picture.

## Report back

Paste **Copy report** (it shows which Python was used and how long runs took), plus anything that failed.
