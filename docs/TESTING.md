# M2 editing and precision: device test

Goal: check selection editing, shapes and precision tools on the HP OmniBook. Takes about 25 minutes.
The milestone is done when:

1. **Shapes are recognised correctly 9 times in 10** on your own sketches.
2. **Snapped points land exactly on the grid.**
3. **Every action undoes.**

Earlier checklists: [M1 canvas](TESTING-M1-canvas.md), [M0 ink](TESTING-M0-ink.md).

## Get the build

Download **Squagle-x64** from the newest green **Build** run (README, Option A), unzip it to a new folder,
run **Squagle.exe**. It opens your existing notebook.

## 1. Hold to snap shapes (finish checks 1 and 2)

Draw each shape the way you normally would, and at the end **keep the pen on the screen, still, for about
half a second**. It turns into a clean shape. Lift the pen to keep it.

- [ ] Draw 10 of each and count how many come out right: **line, circle, ellipse, rectangle, triangle,
      arc** (part of a circle), and an open **zig-zag or angle** (polyline). Write the counts down.
- [ ] After a **line** snaps, keep the pen down and move it: the end follows the pen, landing on grid
      crossings.
- [ ] With **Snap** on (the magnet button, yellow underline; **S** toggles it), zoom in: corners of
      rectangles, triangles and line ends sit **exactly** on grid crossings, and circle centres too.
- [ ] Turn **Snap** off and draw lines: they still straighten to 0, 15, 30, 45... degrees when you're close.
- [ ] Write normally for a few lines without pausing: nothing turns into a shape. If it does while you
      write, tell me which letters (you can turn it off in the test panel: "Hold the pen still...").
- [ ] **Ctrl+Z** once after a snap brings back your hand-drawn stroke; a second Ctrl+Z removes it.

## 2. Lasso editing

Hold the upper pen button and circle some strokes (or pick the lasso tool).

- [ ] **Move:** drag inside the box. Near other ink or the sheet edges, yellow dashed **guides** appear and
      the selection clicks into line with them.
- [ ] **Resize:** drag a corner square. It scales from the opposite corner; line widths scale too.
- [ ] **Rotate:** drag the round handle above the box. The angle shows in the middle and clicks to 15° steps.
- [ ] The **selection bar** above the box: **Copy**, **Cut**, **Duplicate**, **Colour** (six colours),
      **Delete**. Also Ctrl+C, Ctrl+X, Ctrl+V, Ctrl+D, Delete, and Ctrl+A to select everything.
- [ ] Paste with the original on screen: the copy lands just beside it. Scroll away and paste: it lands
      in the middle of the screen.
- [ ] Undo each of these, one at a time.

## 3. Eraser

- [ ] Pick the eraser, then **tap it again**: options appear. Choose **Only what it touches**.
- [ ] Rub across the middle of a long stroke: it splits into two pieces, cut where the ring went.
- [ ] Hold the **lower pen button** while writing: it uses the same eraser mode.
- [ ] Try sizes Small, Medium, Large. Undo a pixel-erase sweep: the stroke comes back whole.

## 4. Ruler and protractor

- [ ] Tap the **ruler** button (or press **R**). A ruler appears in the middle.
- [ ] **One finger** on the ruler moves it; **two fingers** turn it (clicks onto 15° steps; the angle is
      printed in the middle). Fingers elsewhere still move the page.
- [ ] Start a pen stroke along either long edge: the line follows the edge exactly, and the length in mm
      shows above the pen. You can keep one hand on the ruler while drawing.
- [ ] Ruler button > **Protractor**: draw along the curved edge to get an exact arc with its angle shown;
      the flat edge works like a ruler.
- [ ] Ticks match the paper: 10 mm on the ruler = 2 big grid squares.

## 5. Every action undoes (finish check 3)

- [ ] Do one of each: write, snap a shape, pixel-erase, stroke-erase, move, resize, rotate, recolour,
      duplicate, paste, delete. Then press **Ctrl+Z** repeatedly: each step reverses in order. **Ctrl+Y**
      redoes them. Close and reopen Squagle in the middle: undo still works.

## Report back

1. **Copy report** from the test panel, paste it into the project chat.
2. Your shape counts out of 10 for each kind.
3. A sentence each: anything that snapped when it shouldn't have; whether the handles are easy to hit with
   the pen; whether the ruler stays put while you draw along it.

## Known limits in M2

- Selections resize uniformly (no stretching one side yet).
- Copy and paste work inside Squagle only, not with other apps yet.
- Shapes are drawn as clean ink; editing a circle's radius directly comes later (lasso resize works now).
