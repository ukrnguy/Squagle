# Icon, writing streak and motion: device test

Goal: Squagle looks like itself in Windows, gives a quiet nudge to write every day, and its pop-ups move
smoothly without ever touching the ink. About 5 minutes. The feature is done when:

1. **Icon**: the feather-and-squiggle icon shows in the taskbar, Alt+Tab, the Start menu and the installer.
2. **Streak**: the title strip shows "Day N" next to the name, counting the days in a row you have written;
   it turns orange once today counts.
3. **Motion**: notices and the selection bar fade and lift in and out; with UI effects off they just appear.

Earlier checklists: [polish](TESTING-polish.md), [flashcards](TESTING-study.md), [symbols](TESTING-symbols.md), [code](TESTING-code.md),
[calculations and plots](TESTING-calc.md), [handwriting](TESTING-handwriting.md), [smart shapes](TESTING-shapes.md),
[M5 export](TESTING-M5-export.md), [M4 library](TESTING-M4-library.md), [M3 blocks](TESTING-M3-blocks.md),
[M2 precision](TESTING-M2-precision.md), [M1 canvas](TESTING-M1-canvas.md), [M0 ink](TESTING-M0-ink.md).

## Get the build

Squagle updates itself from the newest release (restart it once the update is downloaded), or install
**Squagle-Setup-x64** from the newest green **Build** run.

## 1. Icon (finish check 1)

- [ ] Taskbar and Alt+Tab show the orange feather on black, not the blank default icon.
- [ ] Start menu entry and the Setup.exe file use the same icon (pin it to see it large).
- [ ] At small sizes (16 px in the title strip, taskbar at 100% scaling) the feather is still readable.

## 2. Writing streak (finish check 2)

- [ ] Write anything (ink, a shape, a block): the title strip shows "Day 1" in orange.
      Undo doesn't take the day away, and opening pages without writing doesn't count.
- [ ] Next day, before writing, it shows the count in grey; after your first stroke it turns orange and goes up by one.
- [ ] Skip one day: the streak survives (one rest day a week). Skip two: it starts again at Day 1, and
      "best N" shows beside it.
- [ ] At 3, 7, 14, 30... days a short notice says so. Nothing else interrupts you.
- [ ] Progress is in `%LOCALAPPDATA%\Squagle\streak.json`.

## 3. Motion (finish check 3)

- [ ] Lasso something: the selection bar fades and lifts in (about 0.2 s). Tap away: it fades out.
- [ ] A notice (for example after Convert or Run) slides up and fades away after a few seconds.
- [ ] Writing and panning feel exactly as before: no lag, no animated ink.
- [ ] Test panel > untick UI effects: the bar and notices appear and disappear instantly.

## Report

Tell me which boxes failed and what you saw.
