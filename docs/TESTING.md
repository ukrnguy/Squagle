# Engineering symbols and sticky connectors: device test

Goal: draw free-body diagrams and circuits quickly from ready-made symbols, with lines that stay attached
when you move things. About 10 minutes. The feature is done when:

1. **Symbols** for supports, springs, dampers, masses, pulleys, moments and circuit parts can be added,
   moved, turned and resized.
2. **Lines and arrows snap to a symbol's connection points** ("connected" shows when they do).
3. **Connected lines follow** when you move, turn or resize the symbol, and one Ctrl+Z puts it all back.

Earlier checklists: [code](TESTING-code.md), [calculations and plots](TESTING-calc.md),
[handwriting](TESTING-handwriting.md), [smart shapes](TESTING-shapes.md), [M5 export](TESTING-M5-export.md),
[M4 library](TESTING-M4-library.md), [M3 blocks](TESTING-M3-blocks.md), [M2 precision](TESTING-M2-precision.md),
[M1 canvas](TESTING-M1-canvas.md), [M0 ink](TESTING-M0-ink.md).

## Get the build

Squagle updates itself from the newest release (restart it once the update is downloaded), or install
**Squagle-Setup-x64** from the newest green **Build** run.

## 1. Symbols (finish check 1)

**Insert > Free-body diagram symbols** or **Insert > Circuit symbols**, then pick one. It appears in the middle
of the view, selected, in your pen colour.

- [ ] Add a pin support, a roller, a fixed wall, a spring, a damper, a mass, a pulley and a moment.
- [ ] Add a resistor, capacitor, inductor, battery, voltage source, diode, switch and ground.
- [ ] Drag to move; use the selection's corner and rotate handles to resize and turn. Lines stay crisp.
- [ ] Recolour and delete work like any other block.

## 2. Connecting (finish check 2)

- [ ] Draw a line from a resistor's end and hold to snap: the end jumps onto the terminal and "connected"
      shows. Connect a resistor, a capacitor and a battery into a loop.
- [ ] Draw a beam (a line) and put a pin support under one end and a roller under the other: the beam's ends
      connect to the supports' pins.
- [ ] Spring between a wall and a mass: lines from the wall and the mass connect to the spring's ends.

## 3. Lines follow (finish check 3)

- [ ] Lasso just the mass and drag it: the connected lines stretch to follow it when you let go.
- [ ] Turn and resize a resistor in a loop: its wires stay on its terminals.
- [ ] **Ctrl+Z** once: the symbol and its wires go back together.
- [ ] Moving a line that's selected along with the symbol keeps both moving together as before.

## Report back

Paste **Copy report**, plus any symbol you'd like added (and what it's for).
