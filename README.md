<p align="center">
  <img src="docs/logo.png" alt="convi logo" width="96">
</p>

# convi: convert files right where they are

**Drag files in Explorer, tap Shift, drop on a format. convi converts images, PDFs, Office files, video and audio on your own PC, in a separate worker process, without uploads and without touching the original.**

Version 0.1.0, last updated 2026-12-19. Windows 10 and 11, 64-bit.

### [Download convi for Windows](https://github.com/AakashMutum/convi/releases/latest/download/convi-setup.exe)

1. Run `convi-setup.exe`. It installs for your account only: no admin password and no restart.
2. If Windows shows "Windows protected your PC", click **More info**, then **Run anyway**. The installer is not code-signed yet.
3. convi opens. From then on it waits in the tray: drag a file in Explorer and tap Shift.

Everything is included (the .NET runtime and FFmpeg), so there is nothing else to install. Prefer no installer? Get the [portable ZIP](https://github.com/AakashMutum/convi/releases/latest/download/convi-portable.zip), unzip it anywhere and run `convi.exe`. Uninstall from Settings > Apps like any other app. Checksums are in `SHA256SUMS.txt` on the [releases page](https://github.com/AakashMutum/convi/releases/latest).

![convi main window with three photos selected and the activity list](docs/screenshots/main-light.png)

| Strongest evidence | Result | Source |
|---|---|---|
| 12 photos (12 MP JPEG) to AVIF | **2.53 s** for all 12, 41.7 MB to 1.7 MB | [`docs/BENCHMARKS.md`](docs/BENCHMARKS.md) |
| 12 photos (12 MP JPEG) to WebP | **2.90 s** for all 12, 41.7 MB to 4.3 MB | [`docs/BENCHMARKS.md`](docs/BENCHMARKS.md) |
| Wheel open, pre-warmed, to first rendered frame | median **14.8 ms**, max 43.2 ms over 30 opens | [`docs/BENCHMARKS.md`](docs/BENCHMARKS.md) |
| Worker process start to ready | median 103 ms (one worker is started at launch, so a click never waits for it) | [`docs/BENCHMARKS.md`](docs/BENCHMARKS.md) |
| Automated tests | 59 of 59 pass in [CI](https://github.com/AakashMutum/convi/actions/workflows/ci.yml): real conversions on generated files, including 11 video and audio conversions through FFmpeg (MP4, WebM, MKV, GIF, MP3, M4A, Opus, FLAC, mute, under 10 MB), never-overwrite and atomic-write checks, settings, the worker protocol | [`tests/`](tests/), [CI workflow](.github/workflows/ci.yml) |

Measured on an Intel Core 5 120U laptop (12 logical cores, 15 GB RAM). The test photos are generated, so sizes differ from camera photos.

> More: [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md) (how it works, with diagrams), [`docs/BENCHMARKS.md`](docs/BENCHMARKS.md), [Verified and not covered](#verified-and-not-covered), [`CHANGELOG.md`](CHANGELOG.md).

## Four ways in

| Way | How | Best for |
|---|---|---|
| **Drag and tap Shift** | Start dragging files anywhere in Explorer, tap Shift, drop on a slice of the wheel at the cursor. Tap Shift again for Tools, then Actions | Converting without opening anything |
| **Ctrl+Alt+Space** | Select files in Explorer and press the hotkey; the wheel opens at the cursor. Click a slice or press 1 to 8 | Keyboard users |
| **Right-click menu** | "Convert with convi" on any file (on Windows 11 under "Show more options"). Several selected files open one wheel | People who live in the context menu |
| **The window** | Drop files or folders on the window, pick a format from the chips, watch the activity list | Big batches and checking results |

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

## What it converts

| From | To | Engine |
|---|---|---|
| JPG, PNG, WebP, AVIF, HEIC, TIFF, BMP, GIF, ICO, SVG | PNG, JPG, WebP, AVIF, PDF, ICO (16 to 256 px), GIF, TIFF, BMP | libvips; Windows Imaging Component for BMP, ICO and HEIC input |
| PDF | PNG or JPG per page, TXT | PDFium, PdfPig |
| Word, Excel, PowerPoint (DOCX, DOC, ODT, RTF, XLSX, XLS, ODS, PPTX, PPT, ODP) | PDF | Microsoft Office if installed, otherwise LibreOffice |
| Markdown, HTML, TXT | HTML, PDF | Markdig, the Edge engine built into Windows |
| MP4, MKV, WebM, MOV, AVI, WMV, FLV, TS | MP4 (H.264), MP4 (HEVC), WebM (AV1 or VP9), MKV, MOV, GIF, and MP3, M4A, WAV, FLAC, Opus, OGG audio | FFmpeg (LGPL build) |
| MP3, M4A, WAV, FLAC, OGG, Opus, WMA | MP3, M4A, WAV, FLAC, Opus, OGG | FFmpeg |

**Tools:** compress images under 1 MB or 500 KB, resize to 50% or to fit 1920 px, rotate, strip EXIF and GPS data, all images into one PDF, merge, split and rotate PDFs, compress video under 25 MB or 10 MB, scale video to 720p, mute video, normalize audio loudness.

**Actions:** copy paths, copy names, zip everything together.

Only targets that fit every selected file appear, and converting a file to the format it already has is hidden.

## Why it is fast

* **libvips for images.** Streaming and multi-threaded, so a 12 MP photo never needs a full copy in memory per step. The other converters in this space use ImageMagick.
* **GPU video encoding, chosen automatically.** On first use convi test-encodes a few frames with NVIDIA NVENC, Intel Quick Sync and AMD AMF and remembers which ones really work (being listed by FFmpeg is not enough). Software encoders (SVT-AV1, VP9, Media Foundation) are the fallback.
* **Stream copy when possible.** MP4 to MKV or MOV first tries copying the streams without re-encoding, which takes seconds, and only transcodes if the container refuses.
* **Parallel worker pool.** Up to six files at once by default (half the logical cores), each in its own worker, with libvips threads split between them.
* **Nothing waits at start.** The wheel window and one worker are created when convi starts, so the first drag opens a ready wheel.

## Safe by design

* **The source file is never changed.** Results go next to it (or to a folder you choose) with a new name: `photo.webp`, then `photo (2).webp`. Nothing is ever overwritten.
* **Atomic writes.** Engines write to a hidden temp file in the same folder; it is renamed into place only when complete, so a crash never leaves a half-written result.
* **A bad file cannot take convi down.** Conversions run in `convi-worker.exe` processes inside a Windows Job Object with a memory cap. If a damaged file crashes a worker, that one job fails with a clear message, the worker restarts, and the wheel and window keep working. Quitting convi kills every worker and FFmpeg process with it.
* **Offline.** No uploads, no account, no telemetry. The only network use is the optional FFmpeg download in builds that do not include it.
* **No admin rights.** Install, right-click menu and start-up entries all live under your user account and are removed on uninstall.

## Command line

```powershell
convi convert --to webp "D:\photos\*.jpg"
convi convert --to tool.compress-1mb --out D:\small scan1.jpg scan2.jpg
convi convert --to mp3 talk.mp4
convi convert --list photo.heic
```

`--to` takes a format (`webp`, `pdf`, `mp4`) or a target id from `--list`. Other options: `--out <folder>`, `--quality <40-100>`, `--no-gpu`. Exit code 0 means every file converted. The command line uses the same worker processes as the app.

## Settings

![Settings: theme, ways to convert, output folder, quality, metadata, GPU and parallel jobs](docs/screenshots/settings.png)

Settings are stored in `%APPDATA%\convi\settings.json`. A broken file falls back to the defaults instead of stopping the app.

## Colors

| Token | Light | Dark | Used for |
|---|---|---|---|
| Accent | `#3D8D7A` Teal Green | `#5FB3A0` | Focus rings, progress, icons |
| Accent text and primary buttons | `#2E6B5C` | `#5FB3A0` | Small teal text (5.87:1 on chiffon), the action that will happen |
| Background | `#FFFACD` Lemon Chiffon | `#14201C` | Window and wheel base |
| Text | `#17231F` | `#FFFACD` | Body text |

Plain `#3D8D7A` on `#FFFACD` is 3.74:1, enough for icons and large text but not small text, so small teal text uses `#2E6B5C`. The theme follows Windows by default and can be fixed to Light or Dark.

![convi in dark mode](docs/screenshots/main-dark.png)

## Architecture

The app (`convi.exe`, WPF) owns the tray icon, the drag watcher, the wheel, the window and the job list. Conversions run in `convi-worker.exe` processes that talk to the app over stdin and stdout, one JSON message per line. Full diagrams and the reasoning behind each choice: [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md).

```mermaid
flowchart LR
    Explorer[Explorer drag] -->|SysDragImage shown| Watch[Drag watcher]
    Watch -->|Shift tapped| Wheel[Wheel window]
    Hotkey[Ctrl+Alt+Space] --> Wheel
    Menu[Right-click menu] -->|named pipe| Wheel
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

Developer commands: `convi --render-docs docs/screenshots` renders the screenshots in this README from the app's own windows after running real conversions on generated photos; `convi --bench report.md` produces [`docs/BENCHMARKS.md`](docs/BENCHMARKS.md).

## Project structure

```
src/
  Convi.Core/      formats, targets, output naming, settings, worker protocol (no Windows dependencies)
  Convi.Engines/   image (libvips), PDF, document (Office, Edge, Markdig), media (FFmpeg) and zip engines
  Convi.Worker/    convi-worker.exe: runs jobs from stdin, reports progress on stdout
  Convi.App/       convi.exe: tray, drag watcher, wheel, window, toast, settings, command line
tests/
  Convi.Tests/     xUnit tests with real conversions on generated files
installer/         Inno Setup script for the per-user installer
docs/              architecture, benchmarks, screenshots
.github/workflows/ CI on every push, release on every vX.Y.Z tag
```

## Releases

Tag `vX.Y.Z` on `main` and push the tag. The [release workflow](.github/workflows/release.yml) runs the tests, publishes a self-contained ReadyToRun build with the LGPL FFmpeg in `engines\`, smoke-tests one conversion with the published `convi.exe`, then attaches `convi-setup.exe`, `convi-portable.zip` and `SHA256SUMS.txt` to a GitHub release whose notes are the matching section of [`CHANGELOG.md`](CHANGELOG.md).

## Verified and not covered

**Verified on the author's PC (Windows 11 build 26300).** The 48 tests that need no FFmpeg; every image, PDF, Markdown and zip conversion in the benchmark through the real worker pool; the command line for WebP, ICO and images-to-PDF; Markdown to PDF through Edge; the screenshots, which the app renders from its own windows after real conversions.

**Verified in CI.** Build and all 59 tests on GitHub's `windows-latest` runner, including the video and audio conversions with the LGPL FFmpeg build and no GPU.

**Not covered yet.**

* **The drag-and-Shift gesture and the hotkey were not exercised by an automated test.** They rely on Windows showing a `SysDragImage` window during a shell drag (true for Explorer drags; some apps draw their own drag image and will not open the wheel) and on the Explorer automation interface for the selection.
* GPU encoders: the NVENC, Quick Sync and AMF argument sets are unit-tested for selection, but no conversion has been run on a machine with each GPU.
* Office to PDF was not run in a test: it depends on Microsoft Office or LibreOffice being installed. Without either, convi says so instead of converting.
* HEIC input needs the HEIF and HEVC Video Extensions from the Microsoft Store; without them convi reports that and converts nothing.
* JPEG XL output is hidden: the bundled libvips build cannot write it.
* The right-click menu is the classic menu, so on Windows 11 it is under "Show more options".
* The installer and the release ZIP are not code-signed yet, so Windows SmartScreen may warn on first run.

## Credits

The gesture comes from Tangerine for Mac. Ideas, not code, were taken from [Filee](https://github.com/KnifeLemon/Filee) (on-demand engines, parallel queue), [OrbitDrop](https://github.com/i3sam/OrbitDrop) (SysDragImage detection, native drop target, undo) and [Open-Tangerine](https://github.com/sintaxerrorpvtltd/Open-Tangerine) (a separate worker process). Third-party components and their licences: [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md).

## Author

Aakash Singh Mutum ([@AakashMutum](https://github.com/AakashMutum)), VIT Chennai.

## License

MIT. See [LICENSE](LICENSE).
