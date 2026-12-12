# M3 text, LaTeX and pictures: device test

Goal: check typed text, formulas and pictures on the HP OmniBook. Takes about 20 minutes.
The milestone is done when:

1. **50 formulas render correctly.** The build checks lay out the same 50 formulas automatically
   (`BlockTests.Fifty_formulas_lay_out`); here you check that they also *look* right on screen.
2. **No pen action can create a text box.** Only the Text tool (T) and the LaTeX tool (M) make boxes.

Earlier checklists: [M2 precision](TESTING-M2-precision.md), [M1 canvas](TESTING-M1-canvas.md), [M0 ink](TESTING-M0-ink.md).

## Get the build

Download **Squagle-x64** from the newest green **Build** run (README, Option A), unzip it to a new folder,
run **Squagle.exe**. It opens your existing notebook (it is upgraded to the new format on first open, so
older builds can't open it afterwards).

## 1. The pen never makes a text box (finish check 2)

- [ ] With the pen tool, write, tap, double-tap, press and hold, and write fast near the edges of the page
      for a minute. No text box, keyboard or handwriting panel appears.
- [ ] Do the same with the highlighter, eraser and lasso.
- [ ] Do the same on top of an existing text block (make one in step 2 first): you write ink over it,
      nothing opens.

## 2. Text

- [ ] Pick **Text** (top right, or **T**). Tap on the page: a box opens at the pen, the caret blinks, type.
      Enter makes new lines; lines wrap at the page's right margin.
- [ ] Drag across the page with the Text tool instead of tapping: the box takes the width you dragged.
- [ ] Tap elsewhere (or press **Esc**): the box closes and the text stays. **Ctrl+Z** removes it,
      **Ctrl+Y** brings it back.
- [ ] Tap the text again with the Text tool: you edit it; the change is one undo step.
- [ ] Delete all the text in a box and close it: the block goes away.
- [ ] While a box is open, the single-letter shortcuts (P, E, V...) type letters instead of switching tools.
- [ ] Tap into the box with the pen to move the caret. Does Windows offer its handwriting panel or the
      touch keyboard **inside an open box**? Tell me either way (that one is wanted, but I want to know).
- [ ] Lasso the text: move, resize and rotate it like ink; **Edit** on the selection bar reopens it,
      **Colour** recolours it.
- [ ] Pan, zoom and twist the page while a box is open: the box stays on its text.

## 3. LaTeX (finish check 1)

- [ ] Pick **LaTeX** (**M**), tap the page. A small panel opens under the spot; type `\frac{a}{b}`. The
      formula appears on the page **as you type**; a mistake shows a red message in the panel.
- [ ] **Enter** places it, **Esc** cancels. Tap a formula with the LaTeX or Text tool to edit it.
- [ ] Type these (copy from `tests/Squagle.Core.Tests/BlockTests.cs` if easier) and check each looks right:
      quadratic formula, an integral with limits, a sum, a 2x2 `bmatrix`, a `cases` piecewise function,
      `\vec{F}`, Greek letters, `\sqrt[3]{x}`, `\partial`, `\nabla \times \vec{B}`. Count any that look wrong
      and send me the LaTeX.
- [ ] Zoom to 400%: formulas stay sharp (they are drawn as outlines, not pictures).
- [ ] The formula takes the current pen's colour; **Colour** on the selection bar changes it.

## 4. Pictures

- [ ] **Insert** button (picture icon, top left) > **Picture from a file**: pick one or several. Each
      lands in the middle of the view, selected, ready to move or resize.
- [ ] Copy a screenshot (Win+Shift+S) and press **Ctrl+V** in Squagle: it is pasted as a picture.
- [ ] Copy text in another app and press Ctrl+V: it becomes a text block.
- [ ] Copy ink in Squagle, then Ctrl+V: you get ink again (whatever was copied last wins).
- [ ] Drag a picture from File Explorer onto the page: it lands where you drop it.
- [ ] **Insert > Take a photo**: the camera opens; the photo is added.
- [ ] Write over a picture: the ink is on top. The eraser doesn't erase pictures, text or formulas
      (lasso them and press Delete).
- [ ] Close Squagle, reopen: text, formulas and pictures are all back where they were, and undo still works.

## 5. Report

Open the test panel (F12), press **Copy report** and paste it to me with your answers. The **Add sample
blocks** button there adds one of each block if you want a quick look.
