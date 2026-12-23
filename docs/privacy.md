# Privacy

Your notes stay on your PC. Squagle has no account, no ads and no usage tracking, and it works offline.

## Where your notes are

- Notebooks are files in a folder on your PC. Settings, Help and about shows which one.
- Backups and test reports go to Documents\Squagle. If OneDrive syncs your Documents folder, it uploads those
  copies. You can choose another backup folder in Settings.
- Handwriting is read on your PC: words by Windows, formulas by a model that runs inside Squagle.

## What can leave your PC

- Math model download: the first time you convert a formula, Squagle asks, then downloads the model from
  huggingface.co. That site sees your internet address. None of your notes are sent. The Microsoft Store version
  has the model inside and downloads nothing.
- Updates: the version from GitHub asks github.com for a newer release when it starts. GitHub sees your internet
  address, and your access token if you saved one. Turn it off in Settings, Backups and updates. The Microsoft Store
  updates its own version.
- Send report: only when you press it. You see the whole text first, then copy it or open it in your own email app.
  Email goes to zaxvlad10@gmail.com, from your own address.
  It holds the Squagle and Windows versions, the kind of processor, and the kinds of recent errors with the time and the
  place in Squagle's code. It holds nothing from your pages, no file names and not your name.
- Python code blocks: code you run can do whatever you wrote, including use the internet.

## Not in this version

Study tables, the study feed, the Claude connector and Ask Claude are planned. Each will be off until you turn it on,
and this page will say what it sends before it ships.

## Removing everything

Uninstall Squagle, then delete your notebooks folder, Documents\Squagle, and the Squagle folder in %LOCALAPPDATA%.
