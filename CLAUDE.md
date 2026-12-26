# Squagle

Notes app for engineering students: Windows only, WinUI 3 + Win2D, .NET 10, SQLite notebooks (`.sqn`).

## Rules
- Logic goes in `src/Squagle.Core` (plain .NET, tested on Linux). `src/Squagle` only draws and wires input.
- New code goes in a new partial file (`InkSurface.X.cs`, `MainWindow.X.cs`). Touch the big ones only for a one-line hook.
- Find things with `grep -n`, then read that part. Don't read whole folders or `docs/TESTING*.md`.
- Every feature: works by pen and keyboard, undoes cleanly, has tests, screen-reader names
  (`AutomationProperties.Name`), and an off switch if it moves or sends anything. Older notebooks still open.
- Never animate ink or block the pen. Nothing is recognised while the pen moves. Works offline.
- UI words are short and plain. Messages about mistakes say "Worth another look", never "wrong".
- Colours come from the theme fields in `MainWindow.xaml.cs`. Orange means active or selected only.
- Never delete or overwrite a user's notebook: copy, check, then rename.

## Check, cheapest first
1. `dotnet test tests/Squagle.Core.Tests --filter <YourTests>`
2. `tools/linux-check.sh` compiles the app on Linux (add `-p:Store=true` for the Store build)
3. One push for Windows CI. Each push costs two Windows jobs, so batch fixes.
Device checks go in a short list at the end of `docs/TESTING.md`.

## Map
- Core: `Calc` (calculator, units, plots), `Ink` (strokes, blocks, codec), `Formulas` (LaTeX layout),
  `Recognition` (handwriting to LaTeX), `Precision` (snaps, shape fitting), `Storage` (notebooks, backups,
  settings, `NotebookPaths`, `NotebookMove`), `Study` (flashcards, streak, `StepChecker`: which lines follow, `StudyRecord`: study.db, `ProblemFinder`: lines and problems on a page, `WorkingCheck`: the marks), `Export`, `Pdf`,
  `Connector` (what Claude can read: `NoteReader`, `PageText`, `ConnectorList`).
  `Table` (study table: `TableRoom` people and sync, `TableMessages` the format, `TableRelay` sealing, `SharedPage`, `WatchedPage`, `AnswerBoxes`, `SessionGoal`; address in `TableConfig`).
- App: `Controls/InkSurface.*` (canvas), `Rendering/BlockRenderer.cs`, `MainWindow.*` (panels, one file each).
- `web/table`: the study table in a browser (plain TypeScript, `npm test`, `npm run e2e`). It reads the same messages: change `TableMessages.cs`, `src/messages.ts` and
  `tests/table-samples` together (`WRITE_SAMPLES=1` on both tests).
- `src/Squagle.Connector`: the program inside the Claude bundle, only wiring. `tools/make-connector.py` packs it, `tools/check-connector.py` asks it questions.
- A new block kind = enum + record + encode + decode in `Ink/Blocks.cs`, and a case in `Connector/PageText.cs`; older apps can't read it, so only in a new minor version.
- An extra table without a schema bump: copy `EnsureInkIndex` in `Storage/NotebookStore.Ink.cs`.

## Builds
`.github/workflows/build.yml`: push = tests, x64 + ARM64, Setup.exe, and a release from `main`. Run it by hand with
`store` ticked for the unsigned Store packages (`-p:Store=true`, constant `STORE`, no Velopack, formula model inside).
