<p align="right"><b>English</b> · <a href="README.tr.md">Türkçe</a></p>

<p align="center"><img src="src/Wurge.App/Assets/icon-source.png" width="112" alt="Wurge logo"></p>
<h1 align="center">Wurge</h1>
<p align="center">Finds the caches and junk files that pile up on Windows and moves them to the Recycle Bin.<br>
The Windows version of <a href="https://github.com/jithin-sabu/purge-app">Purge</a>: the same interface, an engine written from scratch for Windows and an AI scan that needs no key.</p>

<p align="center"><img src="docs/en/overview.png" width="820" alt="Overview: what is filling the disk and what can be cleaned"></p>

*The app speaks Turkish and English.*

## What it does

| Section | Content |
|---|---|
| Overview | What is filling the disk, one-click safe cleaning, a read-only disk map |
| App Caches | Browser, app and graphics card caches, logs, crash dumps, temporary files older than a week |
| Dev Tools | npm, pip, Gradle, NuGet, Cargo… caches, and folders like `node_modules` in projects untouched for a long time |
| Large Files | Large files, identical copies, downloaded AI models |
| App Uninstaller | Apps (with their own uninstallers), leftovers from deleted apps, command-line tools |
| AI Scan | Interprets folders the rules don't recognize, using [opencode](https://opencode.ai) on your computer |

| | |
|---|---|
| ![List of app caches](docs/en/app-caches.png) | ![Disk map](docs/en/disk-map.png) |
| **App Caches.** Every row says what it is and what happens when it is removed. | **Disk map.** See at a glance what takes up the rest of the space. |
| ![Cleaning confirmation](docs/en/confirm.png) | ![Cleaning finished](docs/en/done.png) |
| **Confirmation.** You see how much will be moved before anything happens. | **Result.** The space that was moved. |

<details><summary>Light theme</summary>

![Overview, light theme](docs/en/overview-light.png)

</details>

Screenshots use sample data.

## Safety

- By default, cleaning goes to the Recycle Bin. An item that doesn't fit is not deleted; it stays where it is. Wurge never empties the bin.
- **Delete permanently** runs only if you choose it and confirm a second time. It passes the same safety checks and can't be undone. Scheduled cleaning never deletes permanently.
- A scan looks at the places that can be cleaned safely first; large files and the disk map come last. The current step and folder are shown at the bottom.
- The uninstaller lists all disks together. At the top it suggests older versions when a newer year is also installed, and apps that Windows records say haven't been opened for six months.
- Identical copies of photos, videos, documents and archives over 5 MB are found too; none of them is deleted on its own.
- If you have more than one disk, you can pick one in Overview. App caches live on the Windows disk; on other disks Wurge looks for large files, old project folders and installed apps.
- Every path is checked again right before it is moved. Windows, Program Files, linked folders and password, history and settings folders are refused.
- One-click and scheduled cleaning take only items marked **Safe to Clean**.
- Exception: command-line tools are removed by their own package manager, and apps by their own uninstaller. These don't go to the bin.

## AI scan

![AI Scan: opencode output and suggestions](docs/en/ai-scan.png)

It appears in the menu by itself when opencode is on the computer. Wurge runs `opencode run` in the background with one of opencode's free models; it doesn't ask for or store a key. You can also choose your own model defined in opencode.

- **What is sent:** the path, size and age of up to 60 app folders. Wurge removes your user name from these paths; file names and contents are not sent. opencode adds its own system note to every request, which includes its own folder paths and therefore your Windows user name. Wurge asks for permission on first use.
- **What it can do:** all of the agent's tools are turned off. It only labels the folders Wurge picked, and the results are always **Check First**.
- The free models have usage limits. When the limit is reached, Wurge tells you when it can be tried again.

## Command line

```powershell
wurge-cli scan            # caches, developer files, large files and leftovers
wurge-cli scan --ai       # the same, with the AI scan
wurge-cli ai              # AI scan only
wurge-cli clean --safe    # lists safe items and moves them to the bin once you confirm
wurge-cli models          # models in opencode
```

## Build

You need the .NET 10 SDK.

```powershell
dotnet test tests/Wurge.Tests
```

```powershell
./publish.ps1
```

Output goes to the `dist` folder. Running it needs Windows 10 2004 or later and the WebView2 Runtime (included in Windows 11).

The interface is plain HTML/CSS/JS in `src/Wurge.App/ui`, with no build step. Open the folder with a local web server and it works with sample data.

## License and credits

MIT. The design, most of the text and the brand icons come from [Jithin Sabu's Purge](https://github.com/jithin-sabu/purge-app) (MIT, see [LICENSE](LICENSE)); the logo is adapted from its logo. Wurge has no official connection to Purge.
Fonts: Onest and Nunito (SIL OFL). Icons: Lucide (ISC). Interface: Preact and htm. Product logos are trademarks of their owners.
