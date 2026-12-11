# Ink prototype: device test

Goal: decide whether native WinUI ink is good enough to build Squagle on. Takes about 20 minutes.
Run it on the HP OmniBook with the HP Tilt Pen 2.0.

## Before you start (once)

1. **Pen buttons at their defaults.** If the HP pen app (HP Pen Control or myHP) is installed, open it
   and set the two buttons back to their defaults (right-click and eraser). Squagle needs to receive
   the raw button signals; if HP remaps them to shortcuts, Squagle never sees them.
2. **Charge the pen.**
3. Use the **Release** build for the latency numbers: the downloaded build is already Release; in Visual
   Studio pick **Release** and start with **Ctrl+F5**.
4. Close other heavy apps. Plug in the charger (battery saver slows the GPU).

The test panel sits bottom left (F12 shows or hides it). Keep it open; it records numbers for each
mode separately, so one session covers the whole test.

## 1. Laptop mode, UI effects on (the default)

- [ ] **Write a few lines quickly** in your normal handwriting, then some fast circles. Does the ink keep
      up with the pen tip? Any gaps, wobble or delay compared with OneNote?
- [ ] **Pressure:** press lightly then hard in one stroke. Does the line get thicker smoothly?
- [ ] **Pen never moves the page:** drag the pen fast across the page, start strokes near the edges,
      and hold the pen still on the page for 2 seconds. The page should never scroll, and no
      right-click ring or ripple should appear.
- [ ] **No typing panel:** tap and write everywhere, including the top bar. Nothing should pop up.
- [ ] **Palm:** rest your hand on the screen as you normally do while writing a paragraph. No stray
      marks and no page movement. ("palm contacts ignored" in the panel should go up.)
- [ ] **Fingers:** one finger pans; two fingers pinch-zoom. Tap two fingers to undo, three to redo.
      The zoom percentage appears bottom right while zooming, then fades.
- [ ] **Lower button, held while writing:** should erase strokes while held, and go back to the pen
      when you let go.
- [ ] **Upper button, held while writing:** should draw an orange dashed lasso. Let go of the pen and
      the strokes inside get an orange box. Drag inside the box with the pen to move them. Ctrl+Z
      puts them back.
- [ ] **Upper button, tapped while hovering** (pen just above the screen): the tool wheel should open
      at the pen tip. Pick a tool with the pen. Tap outside the wheel to close it.
- [ ] **Which button is which:** hover and press each button on its own. The panel's "Signals" line and
      the "Recent" list show which signal Windows reports ("barrel" or "eraser"). On the HP Tilt Pen 2.0
      the lower button sends "eraser" and the upper sends "barrel". If the buttons feel swapped, tick
      **Swap pen buttons** and say so in your report.
- [ ] **Busy page:** click **Add 2,000 strokes**, then write over them. Still smooth?
- [ ] Untick **Present on every pen report**, write fast circles, and tick it again. Which felt better?
- [ ] Untick **Prediction**, write fast circles, and tick it again. Did prediction help, or did the line
      overshoot at corners?

## 2. Laptop mode, UI effects off

- [ ] Untick **UI effects** in the panel (the title strip loses its Mica tint, the tool wheel becomes
      solid). Repeat the fast writing and fast circles. Any difference you can feel?
- [ ] Also try Windows' own effects: **Settings > Accessibility > Visual effects**, turn off
      **Transparency effects** and **Animation effects**, write again, then turn them back on.

## 3. Tablet mode, effects on and off

- [ ] Fold the OmniBook into tablet mode. The panel's "Mode" line should switch to "tablet" within a
      second, and the top bar gets slightly taller with bigger buttons.
- [ ] Press F11 or the full-screen button for full screen (press again to leave).
- [ ] With the tablet flat on a desk, repeat section 1's writing, palm, fingers and pen button checks.
- [ ] Tick **UI effects** off and on again and repeat the fast writing.

## Report back

1. Click **Copy report** in the panel and paste it into the project chat. It includes the latency
   numbers for every mode you tried.
2. Answer in a sentence each:
   - Compared with OneNote on this laptop, is the ink: faster, the same, or slower?
   - Did the pen ever move the page, or did anything pop up?
   - Did your palm ever leave a mark or move the page?
   - Do the pen buttons work as described? Which signal is the lower button, which is the upper?
   - Did the tool wheel open reliably on a tap of the upper button?
   - Anything that felt wrong or annoying, even small.
3. A short phone video of fast writing (pen tip and ink in view) is the best evidence for latency if
   anything feels laggy.

## Known limits of this prototype

- Nothing is saved. Closing the app clears the page.
- The eraser removes whole strokes (the pixel eraser comes later).
- Shapes, text, LaTeX, paper templates, snap, ruler, insert, plot and calculator are placeholders.
- Two-finger rotate isn't in yet (pinch zoom and pan are).
