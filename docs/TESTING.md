# M5 export, backups, settings and installer: device test

Goal: check that your notes can get out of Squagle (PDF, PNG, .squagle), that backups happen on their own,
and that the installer and updates work. About 20 minutes. The milestone is done when:

1. **An exported PDF opens in another app, with sharp ink** (ink is vectors; zoom in on it in Edge).
2. **Backups appear without you doing anything**: one folder per day (14 kept) and per week (8 kept).
3. **Setup.exe installs Squagle, and a newer release updates it** without touching your notes.

Earlier checklists: [M4 library](TESTING-M4-library.md), [M3 blocks](TESTING-M3-blocks.md),
[M2 precision](TESTING-M2-precision.md), [M1 canvas](TESTING-M1-canvas.md), [M0 ink](TESTING-M0-ink.md).

## Get the build

From the newest green **Build** run, download **Squagle-Setup-x64** (the installer) and, if you like,
**Squagle-x64** (the same app as a zip). Unzip the Setup artifact and run **SquagleApp-win-x64-Setup.exe**
(the exact name may differ). SmartScreen will warn because it's unsigned: **More info > Run anyway**.
It installs to `%LOCALAPPDATA%\SquagleApp`, adds Squagle to the Start menu, and opens it. Your notebooks
are not inside the install folder, so uninstalling never deletes them.

## 1. Export (finish check 1)

- [ ] The new **export** button (arrow out of a tray, top left next to Insert) > **Export page as PDF**, or
      **Ctrl+P**. Pick a place. Open the PDF in Edge: one PDF page per sheet, light paper and dark ink
      (white ink turns black, coloured ink keeps its colour). Zoom to 400% in Edge: ink stays sharp.
- [ ] Export a page with text, a formula and a picture: all there.
- [ ] Export an imported PDF you wrote on: you get the original pages back with your notes on them.
- [ ] Infinite canvas page: everything on it comes out as one big page.
- [ ] **Export this sheet as PNG**: the sheet in the middle of the view, at twice screen detail.
- [ ] Settings > Export: untick **Print colours** and export again: it looks like the screen (dark).

## 2. .squagle files

- [ ] **Save this notebook as a .squagle file**, then **Open a .squagle file** and pick it: a copy appears
      in the library as "<name> (imported)" and opens in a new tab. Nothing of yours is overwritten.
- [ ] **Save all notebooks as a .squagle file**: one file with everything, for moving to another PC.

## 3. Backups (finish check 2)

- [ ] About 20 seconds after Squagle starts, `Documents\Squagle\Backups\Daily\<today>` and
      `...\Weekly\<this week>` hold a copy of every notebook. **Open the backups folder** in the export menu.
- [ ] Open a backup copy's folder tomorrow: a new day folder appears; older than 14 days get removed.
- [ ] **Back up now** refreshes today's copies.

## 4. Settings (Ctrl+,)

- [ ] Change the default paper for new notebooks and sections (for example dots), make a new section: it
      uses dots. Ctrl+T still copies the page you're on.
- [ ] Days and weeks to keep, backup folder, UI effects, test panel at start: change, Save, restart, still set.
- [ ] `%LOCALAPPDATA%\Squagle\settings.json` holds them in plain words (the update token is encrypted).

## 5. Installer and updates (finish check 3)

- [ ] Start menu > Squagle opens your notebooks as before.
- [ ] Updates: once this is merged, every build of `main` is published under the repository's
      **Releases**. While the repository is private, Squagle needs a read-only GitHub token to see them:
      github.com > Settings > Developer settings > Fine-grained tokens > Generate, repository access
      "Only select repositories: Squagle", permission **Contents: Read-only**. Paste it in Settings >
      Updates and press **Check now**. When a newer build exists it downloads and asks to restart.
- [ ] Settings > Apps > Installed apps > Squagle > Uninstall: the app goes, `Documents\Squagle` stays.

## 6. Report

Open the test panel (F12), press **Copy report** and paste it to me with your answers.
