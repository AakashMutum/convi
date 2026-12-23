<p align="center">
  <img src="docs/screenshots/banner.png" alt="convi: drag a file, tap Shift, drop it on a format" width="100%">
</p>

<p align="center">
  <a href="https://github.com/AakashMutum/convi/actions/workflows/ci.yml"><img src="https://img.shields.io/github/actions/workflow/status/AakashMutum/convi/ci.yml?branch=main&label=CI" alt="CI status"></a>
  <a href="https://github.com/AakashMutum/convi/releases/latest"><img src="https://img.shields.io/github/v/release/AakashMutum/convi?label=release&color=3D8D7A" alt="Latest release"></a>
  <a href="https://github.com/AakashMutum/convi/releases"><img src="https://img.shields.io/github/downloads/AakashMutum/convi/total?color=3D8D7A" alt="Downloads"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4" alt="Windows 10 and 11">
  <img src="https://img.shields.io/badge/.NET-10-512BD4" alt=".NET 10">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-green.svg" alt="MIT license"></a>
</p>

<p align="center">
  <a href="https://github.com/AakashMutum/convi/releases/latest/download/convi-setup.exe"><b>Download for Windows</b></a>
  &nbsp;·&nbsp; <a href="#four-ways-in">How it works</a>
  &nbsp;·&nbsp; <a href="#make-it-yours">Themes</a>
  &nbsp;·&nbsp; <a href="docs/ARCHITECTURE.md">Architecture</a>
  &nbsp;·&nbsp; <a href="CHANGELOG.md">Changelog</a>
</p>

# convi: convert files right where they are

**Drag files in Explorer, tap Shift, drop on a format. convi converts images, PDFs, Office files, video and audio on your own PC, in a separate worker process, without uploads and without touching the original.**

<p align="center">
  <img src="docs/screenshots/wheel.gif" alt="The wheel opens, the pointer moves over PNG and WebP, Shift switches to Tools and then Actions" width="360">
</p>

Version 0.5.0, last updated 2026-12-23. Windows 10 and 11, 64-bit.

### [Download convi for Windows](https://github.com/AakashMutum/convi/releases/latest/download/convi-setup.exe)

1. Run `convi-setup.exe`. It installs for your account only, with no restart.
2. If Windows shows "Windows protected your PC", click **More info**, then **Run anyway**. The installer is not code-signed yet.
3. Leave **Add "Convert with convi" to the right-click menu** ticked and say Yes when Windows asks once for permission. The entry then sits at the top of the right-click menu, next to Open and Copy.
4. convi opens. From then on it waits in the tray: drag a file in Explorer and tap Shift.

Everything is included (the .NET runtime and FFmpeg), so there is nothing else to install. After that, convi updates itself (see [Updates](#updates)). Prefer no installer? Get the [portable ZIP](https://github.com/AakashMutum/convi/releases/latest/download/convi-portable.zip), unzip it anywhere and run `convi.exe`. Uninstall from Settings > Apps like any other app. Checksums are in `SHA256SUMS.txt` on the [releases page](https://github.com/AakashMutum/convi/releases/latest).

| Strongest evidence | Result | Source |
|---|---|---|
| 12 photos (12 MP JPEG) to AVIF | **2.42 s** for all 12, 41.7 MB to 1.7 MB | [`docs/BENCHMARKS.md`](docs/BENCHMARKS.md) |
| 12 photos (12 MP JPEG) to WebP | **3.12 s** for all 12, 41.7 MB to 4.3 MB | [`docs/BENCHMARKS.md`](docs/BENCHMARKS.md) |
| Wheel open, pre-warmed, to first rendered frame | median **15.4 ms**, under one frame at 60 Hz | [`docs/BENCHMARKS.md`](docs/BENCHMARKS.md) |
| Every colour scheme, light and dark, and 216 generated accent colours | body text at least **7:1**, every other label at least **4.5:1** (WCAG AA) | [`ThemeTests.cs`](tests/Convi.Tests/ThemeTests.cs) |
| Right-click entry | built, loaded the way Explorer loads it, checked for title, icon, on and off, files only and the exact command it runs, then registered and removed, in [CI](https://github.com/AakashMutum/convi/actions/workflows/ci.yml) | [`Test-ConviMenu.ps1`](native/ConviMenu/Test-ConviMenu.ps1) |
| Merge screen, end to end | a Markdown file, a photo and a 3-page PDF dropped together, merged from the screen into **one 5-page PDF** | `convi --render-docs`, [`DocsRenderer.cs`](src/Convi.App/Services/DocsRenderer.cs) |
| PDF tools | merge in any order with rotation, compress (photo PDFs to **under 60%** of their size, never bigger), AES-256 password, unlock, watermark, page numbers, save pictures: each checked on real files | [`PdfToolTests.cs`](tests/Convi.Tests/PdfToolTests.cs) |
| PDF to Word, Excel and PowerPoint | headings, paragraphs, a ruled table cell for cell, real numbers in Excel and one editable slide per page, read back with the Open XML SDK; samples opened in Word, Excel and PowerPoint | [`PdfOfficeTests.cs`](tests/Convi.Tests/PdfOfficeTests.cs) |
| Updates inside convi | a test copy installed at 0.4.9 and updated to 0.5.0 by the silent installer the way convi runs it, with a convi process still running: files replaced, the process closed, the step that opens convi again run, the right-click entry left alone. The download is checked against the release's SHA256SUMS.txt, and a file that does not match is deleted | [`UpdateTests.cs`](tests/Convi.Tests/UpdateTests.cs), [`convi.iss`](installer/convi.iss) |
| Automated tests | **119 of 119** pass, with real conversions on generated files, including 13 video and audio conversions through FFmpeg in CI | [`tests/`](tests/), [CI workflow](.github/workflows/ci.yml) |

Conversion and wheel timings: the v0.2.0 release build on an Intel Core 5 120U laptop (12 logical cores, 15 GB RAM). The test photos are generated, so sizes differ from camera photos.

## Four ways in

Switch each one on or off in Settings, and mix them however you like.

| Way | How | Best for |
|---|---|---|
| **Drag, then tap Shift** | Start dragging files anywhere in Explorer, tap Shift, drop on a slice of the wheel at the cursor. Tap Shift again for Tools, then Actions | Converting without opening anything |
| **Hold Shift, then drag** | Hold Shift while you pick files up; the wheel opens as soon as the drag starts. Off by default, because Shift-drag is also how Windows moves files between drives | One fluid motion |
| **Ctrl+Alt+Space** | Select files in Explorer and press the hotkey; the wheel opens at the cursor. Click a slice or press 1 to 8 | Keyboard users |
| **Right-click menu** | "Convert with convi" at the top of the menu on Windows 11, for one file or many | People who live in the context menu |

Or open the window: drop files or folders on it, pick a format from the chips, and watch the activity list.

<table>
  <tr>
    <td><img src="docs/screenshots/wheel-light.png" alt="The convert wheel in light mode, WebP highlighted" width="320"></td>
    <td><img src="docs/screenshots/wheel-tools-dark.png" alt="The tools wheel in dark mode, under 1 MB highlighted" width="320"></td>
  </tr>
  <tr>
    <td align="center">Convert wheel, light</td>
    <td align="center">Tools wheel after tapping Shift, dark</td>
  </tr>
</table>

After each batch a small card shows the size before and after, with Open, Show in folder and Undo. Undo sends the new files to the Recycle Bin; the originals were never changed, so that is a full undo.

![Result card: Done, 3 files, 11 MB to 2.8 MB, 74% smaller, with Open folder, Show in folder and Undo](docs/screenshots/toast-dark.png)

## Merge and organize PDFs

Select PDFs, photos, Word, Excel, PowerPoint or Markdown files in any mix and pick **Merge**. A screen opens with a preview of every file. Drag the cards into the order you want, rotate or remove them, add more files or sort A to Z, name the result, and press **Merge into one PDF**. Office and Markdown files are turned into PDF on the way, so a report, its spreadsheet and a few scanned receipts become one document.

Switch to **Pages** to work page by page across all the files: move single pages, rotate a sideways scan, drop a blank page, or select some pages (click, Ctrl+A) and **Save selected pages** as their own PDF. Picking **Organize** on one PDF opens the same screen on its pages.

<table>
  <tr>
    <td><img src="docs/screenshots/merge-files.png" alt="Merge screen, Files view: project notes.md, beach sunset.jpg and scans.pdf as numbered cards" width="420"></td>
    <td><img src="docs/screenshots/merge-pages.png" alt="Merge screen, Pages view: five page cards, two selected" width="420"></td>
  </tr>
  <tr>
    <td align="center">Files: drag whole files into order</td>
    <td align="center">Pages: every page, two selected</td>
  </tr>
</table>

The other PDF tools sit with the image and video tools, on the wheel, in the window and on the command line:

| Tool | What it does |
|---|---|
| Compress | Re-encodes the pictures inside a PDF as JPEG, at most 2000 px on the long side. Text and drawings are untouched. The original is kept if the result would not be smaller |
| Split | One PDF per page |
| Rotate | Every page a quarter turn |
| Protect | Asks for a password twice and encrypts with AES-256. convi does not store it |
| Unlock | Asks for the password and saves a copy that opens without one |
| Watermark | Stamps your text (CONFIDENTIAL by default) softly across every page |
| Numbers | Page numbers, "1 / 12", at the bottom of every page |
| Images | Saves the photos inside a PDF as JPG or PNG files, without re-encoding JPEGs |

Everything happens on your PC in convi's worker processes. No file is uploaded anywhere.

<p align="center">
  <img src="docs/screenshots/prompt-protect.png" alt="Protect with a password: password typed twice" width="380">
</p>

## PDF to Word, Excel and PowerPoint

Pick **Word**, **Excel** or **PowerPoint** on a PDF to get a file you can edit. It all happens on your PC, and Office does not need to be installed.

| To | What you get |
|---|---|
| Word | Headings, paragraphs joined back together, lists, tables and pictures, in reading order, also for text set in columns |
| Excel | Every table on its own sheet, with numbers, currency and percentages as real numbers you can add up. Tables without lines are found from how the text lines up |
| PowerPoint | One slide per page. Text sits in editable boxes where it was, pictures are separate, and lines and shapes stay as the background |

Scanned pages are read with the text recognition built into Windows (OCR), in the languages installed on your PC, and photos in the scan are kept as pictures.

PDFs do not store paragraphs or tables, only where each letter goes, so some files cannot come out exactly the same. convi checks the file first and only warns when it has a reason: scanned pages, text in columns, many pictures, tables without lines, or nothing that looks like a table for Excel.

<p align="center">
  <img src="docs/screenshots/pdf-warning.png" alt="Word may not come out exactly like the PDF: text is set in columns" width="420">
</p>

## Make it yours

Seven colour schemes, plus two that follow your desktop: **Windows accent** takes the accent colour from Windows settings, and **Wallpaper** picks the most characteristic colour of your wallpaper. Both update by themselves when you change them in Windows. The convi logo in the window, on the result card, in the taskbar and in the tray takes the colours of the scheme too. Light, Dark or System mode applies to all of them, and on Windows 11 the window can let your wallpaper softly tint it (Mica), while cards stay nearly solid so text keeps its contrast.

![Four colour schemes: Ocean light, Plum dark, Ember light, Forest dark](docs/screenshots/themes.png)

Everything in Settings applies the moment you change it, with no Save button. Each colour tile shows its light and its dark side, so you can compare before picking. The wheel has its own size (110 to 220, default 150) and animation speed (instant to relaxed), a **Try the wheel** button to feel the change straight away, and **Back to default**. Buttons, chips, toggles and rows ease in on hover instead of snapping.

<p align="center">
  <img src="docs/screenshots/settings.png" alt="Settings: mode, colour schemes, glass, wheel size and animation, ways to open the wheel, output and speed" width="420">
</p>

Settings are stored in `%APPDATA%\convi\settings.json`. A broken or hand-edited file is brought back into range instead of stopping the app.

## What it converts

| From | To | Engine |
|---|---|---|
| JPG, PNG, WebP, AVIF, HEIC, TIFF, BMP, GIF, ICO, SVG | PNG, JPG, WebP, AVIF, PDF, ICO (16 to 256 px), GIF, TIFF, BMP | libvips; Windows Imaging Component for BMP, ICO and HEIC input |
| PDF | PNG or JPG per page, TXT | PDFium, PdfPig |
| PDF | Word (DOCX), Excel (XLSX), PowerPoint (PPTX) | PdfPig, Open XML SDK, Windows OCR for scans |
| Word, Excel, PowerPoint (DOCX, DOC, ODT, RTF, XLSX, XLS, ODS, PPTX, PPT, ODP) | PDF | Microsoft Office if installed, otherwise LibreOffice |
| Markdown, HTML, TXT | HTML, PDF | Markdig, the Edge engine built into Windows |
| MP4, MKV, WebM, MOV, AVI, WMV, FLV, TS | MP4 (H.264), MP4 (HEVC), WebM (AV1 or VP9), MKV, MOV, GIF, and MP3, M4A, WAV, FLAC, Opus, OGG audio | FFmpeg (LGPL build) |
| MP3, M4A, WAV, FLAC, OGG, Opus, WMA | MP3, M4A, WAV, FLAC, Opus, OGG | FFmpeg |

**Tools:** compress images under 1 MB or 500 KB, resize to 50% or to fit 1920 px, rotate, strip EXIF and GPS data, merge any mix of PDFs, images and documents into one PDF, the PDF tools above, compress video under 25 MB or 10 MB, scale video to 720p, mute video, normalize audio loudness.

**Actions:** copy paths, copy names, zip everything together.

Only targets that fit every selected file appear, and converting a file to the format it already has is hidden.

## Why it is fast

* **libvips for images.** Streaming and multi-threaded, so a 12 MP photo never needs a full copy in memory per step. The other converters in this space use ImageMagick.
* **GPU video encoding, chosen automatically.** On first use convi test-encodes a few frames with NVIDIA NVENC, Intel Quick Sync and AMD AMF and remembers which ones really work (being listed by FFmpeg is not enough). Software encoders (SVT-AV1, VP9, Media Foundation) are the fallback.
* **Stream copy when possible.** MP4 to MKV or MOV first tries copying the streams without re-encoding, which takes seconds, and only transcodes if the container refuses.
* **Parallel worker pool.** Up to six files at once by default (half the logical cores), each in its own worker, with libvips threads split between them.
* **Nothing waits at start.** The wheel window and one worker are created when convi starts, so the first drag opens a ready wheel.

## Updates

convi looks for a new version on GitHub a little after it starts and then every six hours. When there is one, a card above the taskbar shows the version and what changed, with three choices:

* **Install** downloads the installer, checks it against the release's `SHA256SUMS.txt`, updates convi without any setup windows and opens it again. Your settings and the right-click entry stay as they are.
* **Remind me later** asks again the next day.
* **Dismiss** skips that version. The next one is offered as usual.

<p align="center">
  <img src="docs/screenshots/update.png" alt="convi 0.5.0 is available: what changed, then Install, Remind me later and Dismiss" width="400">
</p>

The portable ZIP has no installer, so its card opens the release page instead.

## Safe by design

* **The source file is never changed.** Results go next to it (or to a folder you choose) with a new name: `photo.webp`, then `photo (2).webp`. Nothing is ever overwritten.
* **Atomic writes.** Engines write to a hidden temp file in the same folder; it is renamed into place only when complete, so a crash never leaves a half-written result.
* **A bad file cannot take convi down.** Conversions run in `convi-worker.exe` processes inside a Windows Job Object with a memory cap. If a damaged file crashes a worker, that one job fails with a clear message, the worker restarts, and the wheel and window keep working. Quitting convi kills every worker and FFmpeg process with it.
* **Offline.** No uploads, no account, no telemetry. The only network use is the update check (one request to GitHub's release API, no data about you or your files) and the optional FFmpeg download in builds that do not include it.
* **Per-user install.** The app and its start-up entry live under your user account. The top-level right-click entry is the one thing Windows asks permission for, once (see [SECURITY.md](SECURITY.md)). Uninstall removes everything.

## Command line

```powershell
convi convert --to webp "D:\photos\*.jpg"
convi convert --to tool.compress-1mb --out D:\small scan1.jpg scan2.jpg
convi convert --to mp3 talk.mp4
convi convert --list photo.heic
convi convert --to tool.merge --name "trip" notes.md receipt.jpg tickets.pdf
convi convert --to tool.pdf-protect --password "correct horse" contract.pdf
convi convert --to pdf.docx statement.pdf
```

`--to` takes a format (`webp`, `pdf`, `mp4`) or a target id from `--list`. Other options: `--out <folder>`, `--quality <40-100>`, `--no-gpu`, and for the PDF tools `--password`, `--text` (watermark) and `--name` (merged file). On the command line, files are merged in the order given. Exit code 0 means every file converted. The command line uses the same worker processes as the app.

## Architecture

The app (`convi.exe`, WPF) owns the tray icon, the drag watcher, the wheel, the window and the job list. Conversions run in `convi-worker.exe` processes that talk to the app over stdin and stdout, one JSON message per line. Full diagrams and the reasoning behind each choice: [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md).

```mermaid
flowchart LR
    Explorer[Explorer drag] -->|SysDragImage shown| Watch[Drag watcher]
    Watch -->|Shift tapped| Wheel[Wheel window]
    Hotkey[Ctrl+Alt+Space] --> Wheel
    Menu[Right-click menu, ConviMenu.dll] -->|convi.exe --wheel, named pipe| Wheel
    Window[Main window] --> Jobs
    Wheel -->|drop on slice| Jobs[Job manager]
    Jobs --> Pool[Worker pool in a Job Object]
    Pool --> W1[convi-worker]
    Pool --> W2[convi-worker]
    W1 --> Engines[libvips, PDFium, PDFsharp, PdfPig, Office, Edge, FFmpeg]
    W2 --> Engines
    Engines -->|temp file, then atomic rename| Disk[(Result next to the source)]
    Jobs --> Toast[Result card: size, Open, Undo]
```

## Build from source

Needs the .NET 10 SDK on Windows.

```powershell
git clone https://github.com/AakashMutum/convi.git
cd convi
dotnet test convi.sln
dotnet run --project src/Convi.App
```

For video and audio in a source build, click **Get FFmpeg** in the window footer (downloads the LGPL build into `%LOCALAPPDATA%\convi\engines`), or put `ffmpeg.exe` on `PATH`. Release builds include it.

Developer commands: `convi --render-docs docs/screenshots` draws the banner, every screenshot and the wheel animation in this README from the app's own windows, after running real conversions on generated photos; `convi --bench report.md` produces [`docs/BENCHMARKS.md`](docs/BENCHMARKS.md). More in [CONTRIBUTING.md](CONTRIBUTING.md).

## Project structure

```
src/
  Convi.Core/      formats, targets, output naming, settings, worker protocol (no Windows dependencies)
  Convi.Engines/   image (libvips), PDF, document (Office, Edge, Markdig), media (FFmpeg) and zip engines
  Convi.Worker/    convi-worker.exe: runs jobs from stdin, reports progress on stdout
  Convi.App/       convi.exe: tray, drag watcher, wheel, window, toast, settings, command line
tests/
  Convi.Tests/     xUnit tests with real conversions on generated files
native/ConviMenu/  ConviMenu.dll: the Windows 11 right-click entry (C, IExplorerCommand)
installer/         Inno Setup script, and the package that registers the right-click entry
docs/              architecture, benchmarks, screenshots
.github/workflows/ CI on every push, release on every vX.Y.Z tag
```

## Releases

Tag `vX.Y.Z` on `main` and push the tag. The [release workflow](.github/workflows/release.yml) runs the tests, publishes a self-contained ReadyToRun build with the LGPL FFmpeg in `engines\`, builds and tests the right-click menu DLL and its package, smoke-tests one conversion with the published `convi.exe`, then attaches `convi-setup.exe`, `convi-portable.zip` and `SHA256SUMS.txt` to a GitHub release whose notes are the matching section of [`CHANGELOG.md`](CHANGELOG.md).

## Credits

The gesture comes from Tangerine for Mac. Ideas, not code, were taken from [Filee](https://github.com/KnifeLemon/Filee) (on-demand engines, parallel queue, the packaged right-click entry and the default wheel size), [OrbitDrop](https://github.com/i3sam/OrbitDrop) (SysDragImage detection, native drop target, undo) and [Open-Tangerine](https://github.com/sintaxerrorpvtltd/Open-Tangerine) (a separate worker process). Third-party components and their licences: [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md).

## Contributing

Issues and pull requests are welcome: see [CONTRIBUTING.md](CONTRIBUTING.md), the [code of conduct](CODE_OF_CONDUCT.md) and [SECURITY.md](SECURITY.md).

## Author

Aakash Singh Mutum ([@AakashMutum](https://github.com/AakashMutum)), VIT Chennai.

## License

MIT. See [LICENSE](LICENSE).
