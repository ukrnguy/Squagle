# Formula sheets and flashcards: device test

Goal: turn a notebook's formulas and definitions into a one-page review sheet and a short daily
flashcard session. About 10 minutes. The feature is done when:

1. **Make a formula sheet** collects every formula in a notebook onto a new printable page, grouped by page.
2. **Study flashcards** quizzes you on formulas and on `term :: meaning` or `Q:`/`A:` lines from your notes.
3. **Progress is kept**: cards you know come back later (1, 3, 7, 14, 30 days), cards you miss come back soon.

Earlier checklists: [symbols](TESTING-symbols.md), [code](TESTING-code.md), [calculations and plots](TESTING-calc.md),
[handwriting](TESTING-handwriting.md), [smart shapes](TESTING-shapes.md), [M5 export](TESTING-M5-export.md),
[M4 library](TESTING-M4-library.md), [M3 blocks](TESTING-M3-blocks.md), [M2 precision](TESTING-M2-precision.md),
[M1 canvas](TESTING-M1-canvas.md), [M0 ink](TESTING-M0-ink.md).

## Get the build

Squagle updates itself from the newest release (restart it once the update is downloaded), or install
**Squagle-Setup-x64** from the newest green **Build** run.

## Set up

- [ ] In one notebook, on two or three pages, add a few formulas (Insert > Formula, or convert handwriting
      to LaTeX), for example `F = m a`, `\sigma = \frac{M y}{I}` and `\delta = \frac{P L^3}{3 E I}`.
- [ ] In a text block, write a couple of definitions: `Modulus of elasticity :: slope of the stress-strain line`,
      and a `Q: What is a moment?` line followed by `A: A force times its perpendicular distance`.

## 1. Formula sheet (finish check 1)

Open the library, right-click (or press and hold) the notebook, then **Make a formula sheet**.

- [ ] A new page "Formula sheet" opens in a new tab, in the notebook's first section.
- [ ] Each source page has an orange heading, with its formulas underneath, in reading order.
- [ ] A formula used on two pages appears once.
- [ ] Long sheets flow onto the next Letter page; File > Export PDF prints it cleanly.
- [ ] The formulas are normal blocks: move, resize or delete them; double-tap to edit.

## 2. Flashcards (finish check 2)

Same menu, **Study flashcards**.

- [ ] A formula card shows its left side, like `F = ?`, and the page it came from. **Show answer** shows the full formula.
- [ ] Definition cards show the term or question; the answer shows the meaning.
- [ ] **Got it** moves on; **Again** puts the card back later in the same session.
- [ ] A session has at most 20 cards and ends with a short summary.

## 3. Progress (finish check 3)

- [ ] Run **Study flashcards** again right away: cards you got right are not asked again today.
- [ ] Close and reopen Squagle: progress is kept (it lives in `%LOCALAPPDATA%\Squagle\flashcards.json`).
- [ ] Add a new formula: it shows up as a new card next time.

## Report

Tell me which boxes failed and what you saw. A screenshot helps for layout problems.
