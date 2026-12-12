# M4 notebooks, tabs, PDF and search: device test

Goal: check the library, tabs, new paper, PDF import and search on the HP OmniBook. About 25 minutes.
The milestone is done when:

1. **A 300-page PDF imports in under 10 seconds and scrolls smoothly.**
2. **Search over 1,000 pages answers in under 200 ms.** The build checks time this on a made-up 1,000-page
   notebook (`LibraryTests.Search_over_1000_pages_is_fast`, about 5 ms); here you check it on yours.

Earlier checklists: [M3 blocks](TESTING-M3-blocks.md), [M2 precision](TESTING-M2-precision.md),
[M1 canvas](TESTING-M1-canvas.md), [M0 ink](TESTING-M0-ink.md).

## Get the build

Download **Squagle-x64** from the newest green **Build** run (README, Option A), unzip it to a new folder,
run **Squagle.exe**. Your notebook is upgraded to the new format on first open (older builds can't open
it afterwards). Your old page shows up as the first tab.

## 1. Tabs (left rail)

- [ ] **Ctrl+T** (or **+** at the top of the rail) makes a new page after this one, in a new tab, with
      the same paper. Write a little on each of three pages.
- [ ] Tap tabs to switch. Each page comes back where you left it, with its own undo history.
- [ ] Tab thumbnails show the page after you leave it (and refresh every few seconds while you write).
- [ ] While you write, the yellow dot on the active tab blinks on, then goes off once saved.
- [ ] Hover a tab with the mouse or pen: the close button shows; **Ctrl+W** closes the active tab. The
      last tab can't be closed. **Ctrl+Tab** / **Ctrl+Shift+Tab** cycle.
- [ ] The arrow button narrows the rail to thumbnails and back. In tablet mode it stays narrow.
- [ ] Right-click a tab (or press and hold with a finger): rename, close, close others.
- [ ] Close Squagle and reopen: the same tabs are open, on the same page.

## 2. Library (Ctrl+L, or the books button on the rail)

- [ ] **New notebook**, name it after a course. It gets a muted colour; its tabs show that colour as a
      thin line on the left. Change the colour from its **...** menu.
- [ ] Add a section, add pages, rename them, move them up and down, move a page to another section.
- [ ] Add tags to a page (**...** > **Tags**), for example `midterm ece240`.
- [ ] Tap a page to open it in the current tab; Ctrl+tap opens a new tab.
- [ ] Delete a page and a section (both ask first). Their tabs close.
- [ ] Tap the page title in the top bar to rename the page.

## 3. Paper and page layouts

- [ ] **Paper** button > **Paper pattern**: try each one (engineering, square 5 mm and 1/4 inch, graph with
      axes, lined college and wide, dots, isometric, semi-log, log-log, polar, blank). They line up with
      the sheet and stay sharp when zoomed.
- [ ] **Paper** > **Page layout**: Cornell, problem set, lab report, lecture notes, weekly planner. The
      layout is drawn on every sheet; **G** hides it with the pattern. Tell me which ones need changes.

## 4. PDF and slides (finish check 1)

- [ ] **Insert** > **PDF or slides (as PDF)**, pick a long PDF (a textbook chapter or a 300-page manual if
      you have one). A new tab opens right away with the pages stacked. The notice says how long it took
      (finish check: under 10 s for 300 pages).
- [ ] Scroll the whole PDF with a finger: smooth, pages sharpen as they appear (finish check).
- [ ] Write and highlight on the PDF pages. Zoom in: the page re-renders sharper as you stop.
- [ ] Drag a PDF from File Explorer onto a page: same import. Dropping a .pptx explains how to save
      slides as PDF.
- [ ] Close and reopen: the PDF and your ink are there.

## 5. Search (finish check 2)

- [ ] **Ctrl+K** (or tap **Search notes**). Type part of a word: page titles, tags, typed text, formulas
      (for example `frac`) and PDF text all show up, with the match in orange. The time is shown above
      the results (finish check: under 200 ms).
- [ ] Tap a result: the page opens and the text, formula or PDF page is selected in the middle of the view.
- [ ] Search finds words in a PDF a few seconds after importing it.

## 6. Report

Open the test panel (F12), press **Copy report** and paste it to me with your answers.
