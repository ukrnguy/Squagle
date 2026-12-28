# Privacy

Your notes stay on your PC. Squagle has no account, no ads and no usage tracking, and it works offline.

## Where your notes are

- Notebooks are files in a folder on your PC. Settings, Help and about shows which one.
- Backups and test reports go to Documents\Squagle. If OneDrive syncs your Documents folder, it uploads those
  copies. You can choose another backup folder in Settings.
- Handwriting is read on your PC: words by Windows, formulas by a model that runs inside Squagle.
- Check my math runs on your PC. The study record (problems you checked and steps worth another look) is study.db beside
  your notebooks. You can stop it or erase it in Settings, Check my math.

## What can leave your PC

- Math model download: the first time you convert a formula or check handwritten steps, Squagle asks, then downloads the model from
  huggingface.co. That site sees your internet address. None of your notes are sent. The Microsoft Store version
  has the model inside and downloads nothing.
- Updates: the version from GitHub asks github.com for a newer release when it starts. GitHub sees your internet
  address, and your access token if you saved one. Turn it off in Settings, Backups and updates. The Microsoft Store
  updates its own version.
- Send report: only when you press it. You see the whole text first, then copy it or open it in your own email app.
  Email goes to zaxvlad10@gmail.com, from your own address.
  It holds the Squagle and Windows versions, the kind of processor, and the kinds of recent errors with the time and the
  place in Squagle's code. It holds nothing from your pages, no file names and not your name.
- Claude connector: off until you turn it on in Settings, Claude, and install it in the Claude app. Then Claude can
  search and read the notebooks you tick, and nothing else. When you ask Claude about your notes, the pages it reads
  (typed text, formulas, sizes of shapes, handwriting as words, and checked lines as formulas) go to Anthropic with your chat, under your own Claude
  account and its privacy settings. If you also tick your study record, Claude can list the steps Squagle flagged in those
  notebooks, for a quiz on them. Steps you called "Not a mistake" or "Misread" are left out. Pictures are not sent. Claude can't change your notes. Untick a notebook or turn it
  off, and Claude can't read it from the next question on; what is already in a chat stays there.
  The list of ticked notebooks is in connector.json, in the Squagle folder of your Windows user folder.
- Python code blocks: code you run can do whatever you wrote, including use the internet.

## Removing everything

Uninstall Squagle, then delete your notebooks folder, Documents\Squagle, the Squagle folder in your Windows user folder,
and the Squagle folder in %LOCALAPPDATA%. If you installed the connector, remove Squagle in Claude too: Settings, Extensions.
