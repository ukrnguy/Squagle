# M1 canvas engine: device test

Goal: check the canvas engine on the HP OmniBook before it closes. Takes about 25 minutes.
The milestone is done when all three finish checks pass:

1. **60 fps pan and zoom with 10,000 strokes** on the page.
2. **Force-quitting mid-lecture loses at most 1 second of ink.**
3. **Reopening shows the last page and position in under 1.5 seconds.**

The test panel (F12) shows the numbers. **Copy report** puts all of them on the clipboard.
The earlier ink checks are in [TESTING-M0-ink.md](TESTING-M0-ink.md); repeat any that feel different.

## Get the build

Download **Squagle-x64** from the newest green **Build** run (see the README, Option A), unzip it to a
new folder, and run **Squagle.exe**. Your notes are saved in `Documents\Squagle\Notebooks\My notebook.sqn`
(or under `%LOCALAPPDATA%\Squagle\Notebooks` if your Documents folder is synced by OneDrive). The file is
separate from the app folder, so a newer build opens the same notebook.

## 1. Paper and page modes

- [ ] The first start shows a **Letter sheet with the dark engineering grid** (5 mm squares, a heavier line
      every 25 mm), centred, with a second empty sheet below it.
- [ ] Write on the first sheet, scroll down with one finger and write on the second. A third empty sheet
      appears below, so there is always a fresh one.
- [ ] Tap the **paper** button (top left, after redo). Try **Lined**, **Dots** and **Blank**, then **A4**,
      then **Infinite canvas** (one endless sheet), then back to **Pages**, **Engineering grid**, **Letter**.
      Each change shows at once and your ink stays where it was.
- [ ] **G** (or the grid button) hides the pattern but keeps the sheets.

## 2. Two-finger rotate

- [ ] Pinch-zoom with two fingers: the page should **not** rotate from a small accidental twist.
- [ ] Twist two fingers deliberately: the page rotates with your fingers. The badge bottom right shows
      zoom and angle.
- [ ] Write on the rotated page. Ink goes exactly under the pen tip.
- [ ] Twist back to roughly straight and lift your fingers: it snaps exactly straight.
- [ ] **Ctrl+0** straightens the page and fits the sheet width, keeping your place.
- [ ] If rotation gets in the way, untick **Rotate the page with a two-finger twist** in the panel and
      tell me.

## 3. Busy page: 60 fps pan and zoom (finish check 1)

- [ ] Press **Add 2,000 strokes** five times (10,000 strokes; the panel's "Page" line shows the count).
- [ ] Pan around with one finger and pinch-zoom in and out for about 20 seconds. It should feel as smooth
      as on an empty page. Right after you lift your fingers the ink may look soft for a moment, then sharpens.
- [ ] Read the panel's **Pan/zoom** line: the 95th percentile ("p95") should be under 16.7 ms
      (that is 60 frames a second).
- [ ] Write over the busy page: still as smooth as before?
- [ ] Erase a few strokes with the lower button, lasso and move some with the upper button. Undo each.

## 4. Autosave and force quit (finish check 2)

- [ ] Write a word, wait **one second**, then press **Force quit** in the panel (it ends Squagle at once,
      like a crash). Open Squagle again: the word is there.
- [ ] Also try ending it from **Task Manager** (right-click Squagle > End task) right after writing.
- [ ] The panel's **Saving** line shows "0 waiting" within a second of each stroke.

## 5. Reopen where you left off (finish check 3)

- [ ] Scroll to the middle of the second sheet, zoom to about 150%, close Squagle normally (X button).
- [ ] Open it again. It should show the same place at the same zoom, and the panel's **Start** line should
      say under 1500 ms. Try it once with the 10,000-stroke page too.

## 6. Undo after a restart

- [ ] Write three strokes, erase one, close Squagle, reopen it.
- [ ] **Ctrl+Z** (or a two-finger tap) brings back the erased stroke, then removes the strokes you wrote,
      one by one. **Ctrl+Y** (three-finger tap) redoes them.
- [ ] **Clear page** in the panel is one undo step too.

## 7. Tablet mode

- [ ] Fold into tablet mode and repeat sections 2 and 3 with the tablet flat on the desk.

## Report back

1. Click **Copy report** and paste it into the project chat. It includes the pan and zoom frame times,
   start-up time, save timing and the notebook path.
2. A sentence each:
   - Does panning and zooming the 10,000-stroke page feel smooth? Any blank patches while panning?
   - Did anything you wrote go missing after Force quit or End task?
   - Did it reopen at the same place? How long did it feel?
   - Does two-finger rotate help, get in the way, or neither?
   - Any paper style you want changed (grid darkness, line spacing, margin line)?

## Known limits in M1

- One notebook with one page. The page list, tabs and more notebooks come in M4.
- The eraser removes whole strokes; the pixel eraser comes in M2, with lasso resize and rotate.
- Paper is dark only. White paper comes with the settings screen (M5).
