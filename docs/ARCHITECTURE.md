# Architecture

convi is two executables. `convi.exe` is the WPF app: tray icon, drag watcher, hotkey, wheel, main window, result card, settings and the command line. `convi-worker.exe` does the converting. The app never decodes a user file itself, so a damaged or hostile file can only take down a worker.

## Processes

```mermaid
flowchart TB
    subgraph App["convi.exe (WPF, one instance per user)"]
        Tray[Tray icon]
        Drag[DragWatcher: WinEvent hook]
        Hot[Hotkey: RegisterHotKey]
        Pipe[SingleInstance: mutex and named pipe]
        Wheel[WheelWindow]
        Main[MainWindow]
        Jobs[JobManager]
        Pool[WorkerPool]
        Toast[ToastWindow]
    end
    subgraph Job["Windows Job Object: kill on close, memory cap 60% of RAM"]
        W1[convi-worker.exe]
        W2[convi-worker.exe]
        Wn[up to 6 workers]
        FF[ffmpeg.exe children]
    end
    Ctx[Right-click: ConviMenu.dll starts convi.exe --wheel files] -->|named pipe| Pipe
    Drag --> Wheel
    Hot --> Wheel
    Pipe --> Wheel
    Wheel --> Jobs
    Main --> Jobs
    Jobs --> Pool
    Pool <-->|JSON lines on stdin and stdout| W1
    Pool <--> W2
    Pool <--> Wn
    W1 --> FF
    Jobs --> Toast
```

| Project | Target | Holds |
|---|---|---|
| `Convi.Core` | net10.0 | File kinds, the target catalogue, output naming, size text, settings, the worker protocol, the job planner. No Windows APIs, so it is fully unit-tested |
| `Convi.Engines` | net10.0-windows10.0.19041.0 | `ImageEngine` (libvips with a WIC fallback, own BMP and ICO writers), `PdfEngine` (PDFium, PDFsharp, PdfPig; PDF to Word, Excel and PowerPoint through `PdfLayout` and the Open XML SDK, Windows OCR for scans), `DocumentEngine` (Markdig, Edge, Office COM, LibreOffice), `MediaEngine` (FFmpeg), `ActionEngine` (zip) |
| `Convi.Worker` | net10.0-windows10.0.19041.0 | The loop that reads one job, runs it, and writes progress and the result |
| `Convi.App` | net10.0-windows10.0.19041.0 | Everything the user sees, plus the command line |

## PDF to Word, Excel and PowerPoint

A PDF only says where each letter is drawn. `PdfLayout` turns that back into a page model once, and three writers build the Office files from it with the Open XML SDK.

```mermaid
flowchart LR
    PDF[PDF page] --> Words[Words with size, weight, colour]
    PDF --> Paths[Lines and shapes]
    PDF --> Pics[Pictures]
    Scan[Scanned page] -->|Windows OCR at 300 dpi| Words
    Words --> Blocks[Lines and blocks, reading order by cuts]
    Paths --> Ruled[Ruled tables]
    Words --> Unruled[Tables without lines]
    Blocks --> Model[LPage]
    Ruled --> Model
    Unruled --> Model
    Pics --> Model
    Model --> Word[WordWriter]
    Model --> Excel[ExcelWriter]
    Model --> Slides[PowerPointWriter]
```

* Reading order splits the page at the widest empty band, across or down, and repeats in each part, so columns are read top to bottom.
* Ruled tables come from line segments that touch; tables without lines from rows of short pieces of text that start at the same places.
* PowerPoint keeps drawings by stripping text and pictures from a copy of the page's content stream and rendering what is left as the slide background.
* Before converting, `PdfEngine.Check` runs the same reader and returns the reasons the result may differ, which the app shows before it starts.

## Updates

```mermaid
sequenceDiagram
    participant U as Updater (in convi)
    participant G as GitHub releases
    participant S as convi-setup.exe
    U->>G: latest release (20 s after start, then every 6 h)
    G-->>U: version, notes, asset links
    U->>U: newer, not dismissed, not put off? show the card
    U->>G: SHA256SUMS.txt, then convi-setup.exe
    U->>U: hash matches? otherwise delete and stop
    U->>S: /VERYSILENT /update=1
    U->>U: quit
    S->>S: close anything still using convi files, replace them
    S->>S: skip the right-click registration (update only)
    S-->>U: start convi --updated, which shows "updated to x.y.z"
```

The decision and the download live in `Convi.Core.Updates`, which has no Windows code and is tested against a local HTTP server. Only installed copies (with `unins000.exe` next to `convi.exe`) update themselves; the portable ZIP opens the release page.

## Opening the wheel during a drag

Windows shows a small layered window of class `SysDragImage` while Explorer drags files. convi listens for it instead of hooking the mouse, so it costs nothing when no drag is happening.

```mermaid
sequenceDiagram
    participant E as Explorer
    participant D as DragWatcher
    participant W as WheelWindow
    participant J as JobManager
    E->>D: EVENT_OBJECT_SHOW for SysDragImage
    D->>D: Shift already held? (Hold Shift, then drag)
    D->>D: poll Shift every 12 ms while the drag image is visible
    D->>W: Shift tapped, or held at the start: show at cursor (already built, not activated)
    E->>W: DragEnter with the file list (OLE drop target)
    W->>W: build slices for these files, highlight under cursor
    D->>W: Shift tapped again: Convert, then Tools, then Actions
    E->>W: Drop on a slice
    W->>J: Run(target, files)
    W->>W: hide
```

Choices that keep this fast and safe:

* **The wheel is created at start-up** with a placeholder file and rendered once off screen, so the first real open only swaps the slices. Measured open time: median 15.4 ms, max 73.9 ms ([BENCHMARKS.md](BENCHMARKS.md)).
* **The wheel never takes focus during a drag** (`WS_EX_NOACTIVATE`), so Explorer keeps the drag and the drop is a normal OLE drop. Releasing outside the wheel, or Escape, cancels with no side effects.
* **Shift is polled only while the drag image is visible.** No low-level keyboard or mouse hook is installed.
* **Each way in is its own switch.** "Drag, then tap Shift" and "Hold Shift, then drag" are two flags on the same watcher; the watcher stops listening for drag images only when both are off. The hotkey and the right-click entry are switched separately.
* **Size and motion are settings.** `WheelWindow.Configure(radius, motionMs)` rebuilds the slice geometry (inner radius 0.42 of the outer, labels scaled with it) once when the setting changes, never per open. The open animation is a scale from 0.85 with a slight overshoot plus a fade; hover moves the slice out 7 px and fades its fill and label colour over the same duration. At 0 ms everything snaps.
* **Click mode** is the same window, activated, for the hotkey and the right-click menu. Keys 1 to 8 pick a slice, and Shift or Tab switches between Convert, Tools and Actions.

The hotkey reads the current Explorer selection through the `Shell.Application` COM object. The right-click entry starts one `convi.exe --wheel a b c` for the whole selection (very long selections go through a list file, `--wheel-list`); if convi is already running, the new process forwards the files over the named pipe and exits.

## Running a job

```mermaid
flowchart LR
    A[Target and files] --> P[JobPlanner: one job per file, or one job if the target combines files]
    P --> Q[JobManager queue]
    Q --> Pool[WorkerPool: free worker, or start one]
    Pool -->|request JSON line| Wk[Worker]
    Wk --> Eng[Engine for the target]
    Eng -->|writes| T[".name.guid.convi-part.ext in the output folder"]
    T -->|complete| C[Commit: rename to a free name]
    C -->|result JSON line| Q
    Wk -.->|crash| R[Job fails with a message, worker restarts]
    Q --> Card[Result card: before and after size, Undo]
```

* **Output names** come from `OutputPaths.Free`: `photo.webp`, then `photo (2).webp`. Nothing is ever overwritten.
* **Atomic commit.** The temp file lives in the same folder as the result, so the final rename is atomic on NTFS. A failed or cancelled job deletes its temp file.
* **Undo** sends the files of the last batch to the Recycle Bin through the Windows shell. Sources were never touched, so this is a complete undo.
* **Parallelism.** Default pool size is half the logical cores, between 2 and 6. Each worker gets `CONVI_VIPS_THREADS` so libvips threads are split between workers rather than multiplied.
* **libvips caching is off** (`Cache.Max = 0`, `Cache.MaxFiles = 0`), so a worker never keeps a user file open after a job.

## Worker protocol

One JSON object per line, camelCase.

```
app to worker   {"type":"run","job":{"id":"7","targetId":"img.webp","inputs":["D:\\a.jpg"],"outputFolder":"","options":{"quality":85,"useGpu":true,"keepMetadata":false}}}
worker to app   {"type":"progress","jobId":"7","progress":0.4,"ok":false,"outputs":[]}
worker to app   {"type":"done","jobId":"7","progress":0,"ok":true,"outputs":["D:\\a.webp"],"engine":"libvips"}
worker to app   {"type":"done","jobId":"7","progress":0,"ok":false,"outputs":[],"error":"This PDF is password protected"}
```

A worker writes `ready` after it starts, then handles one `run` at a time. `cancel` stops the running job and kills any FFmpeg child; `exit` ends the worker. If a worker dies mid-job, the pool reports that job as failed and starts a fresh worker for the next one.

## Video and audio

```mermaid
flowchart TB
    In[Input file] --> Probe[ffmpeg -i: duration, streams, codecs]
    Probe --> Copy{Same codecs fit the new container?}
    Copy -->|yes| SC[Stream copy, -c copy]
    Copy -->|no| Enc[Pick encoder]
    SC -->|container refuses| Enc
    Enc --> GPU{Working GPU encoder for this codec?}
    GPU -->|NVENC| N[h264_nvenc, hevc_nvenc, av1_nvenc]
    GPU -->|Quick Sync| QS[h264_qsv, hevc_qsv, av1_qsv]
    GPU -->|AMF| AM[h264_amf, hevc_amf, av1_amf]
    GPU -->|none, or GPU off in settings| SW[Media Foundation H.264 and HEVC, SVT-AV1, VP9]
    Size[Size targets: 25 MB, 10 MB] --> BR[bitrate = target size / duration, minus audio and container overhead]
    BR --> Enc
```

`Encoders` tries each GPU encoder once on a few generated frames and caches the answer in `%APPDATA%\convi\encoders.json`. An encoder that FFmpeg lists but the driver rejects is never offered. FFmpeg progress lines (`out_time_us`) become progress on the card.

FFmpeg is found in this order: `engines\ffmpeg.exe` next to `convi.exe` (release builds), `%LOCALAPPDATA%\convi\engines` (the in-app download), then `PATH`.

## Documents

| Input | Route |
|---|---|
| DOCX, DOC, RTF, ODT | Word through COM on an STA thread, `ExportAsFixedFormat`. Without Word: LibreOffice `soffice --headless --convert-to pdf` |
| XLSX, XLS, ODS | Excel through COM, otherwise LibreOffice |
| PPTX, PPT, ODP | PowerPoint through COM, otherwise LibreOffice |
| Markdown | Markdig to HTML with a small print stylesheet, then the HTML route |
| HTML, TXT | Microsoft Edge headless `--print-to-pdf` |

Office is always closed at the end of a job, including after an error, so no hidden `WINWORD.EXE` is left behind.

## Right-click entry

Windows 11 shows only packaged apps in the top level of the right-click menu; a classic `shell\verb` registry entry lands under "Show more options". convi therefore ships two small pieces next to `convi.exe`:

* `ConviMenu.dll` ([`native/ConviMenu`](../native/ConviMenu/ConviMenu.c)), about 200 lines of C. It implements `IExplorerCommand`: the title "Convert with convi", the convi icon, and `Invoke`, which starts `convi.exe --wheel` with the selected paths. `GetState` hides the entry for folders and whenever `HKCU\Software\convi\ExplorerMenu` is 0, so switching it off in Settings needs no permission.
* `ConviMenu.msix` ([`installer/explorer-menu`](../installer/explorer-menu/AppxManifest.xml)), a sparse package: just a manifest and a logo. Its manifest declares the DLL as a COM surrogate server and a `FileExplorerContextMenus` verb for every file type. It is registered with the install folder as its external location, which needs administrator rights once. Its publisher carries the OID Windows reserves for unsigned packages.

```mermaid
sequenceDiagram
    participant U as Settings or installer
    participant P as PowerShell (elevated, once)
    participant X as Explorer
    participant M as ConviMenu.dll
    participant C as convi.exe
    U->>U: ExplorerMenu = 1 in HKCU
    U->>P: Add-AppxPackage ConviMenu.msix -ExternalLocation install folder
    X->>M: right-click on files: GetState
    M-->>X: shown (files, switch on) or hidden
    X->>M: Invoke
    M->>C: convi.exe --wheel "a" "b"
```

Where the package cannot be used (Windows 10, a source build without the DLL, or the permission prompt declined), Settings falls back to the classic `HKCU\Software\Classes\*\shell\convi` entry. `ExplorerMenu.IsRegistered` checks for the package with two kernel32 calls (`PackageFamilyNameFromId`, `GetPackagesByPackageFamily`) instead of starting PowerShell. The uninstaller runs `convi.exe --explorer-menu remove`, which removes the package and both registry entries.

## Shell integration

Start with Windows is `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\convi`. It and the right-click entry are off until the user turns them on in Settings or in the installer, and the uninstaller removes both.

## Merge screen

```mermaid
flowchart LR
    S[Files picked with Merge or Organize] --> St[StudioWindow]
    St -->|internal.pages, one quiet job per file| Wk[Worker]
    Wk -->|Office or Markdown| Pdf[PDF in a scratch folder]
    Wk -->|220 px previews| Th[PNG per page]
    Th --> St
    St -->|order, rotation, removals| Plan["plan: list of (file, page, rotation)"]
    Plan -->|tool.merge with plan and name| Wk2[Worker]
    Wk2 -->|PDFsharp import, one pass| Out[(One PDF next to the first file)]
```

* **The page list is the truth.** The screen keeps a flat list of pages; the Files view only groups neighbouring pages of the same file into one card, so switching views never loses an order or a rotation.
* **Files never open in the app.** Previews and conversions run in workers like every other job, so a damaged PDF can only fail its own card. Preview jobs are not shown in the activity list.
* **One pass.** The worker opens each source once, imports only the pages in the plan, applies rotation through the page's `/Rotate` entry (no re-rendering), and compresses content streams.
* **Scratch.** Previews and converted documents live in `%TEMP%\convi-studio\<id>` and are deleted when the screen closes, or after the merge that still needs them finishes.
* **Passwords** for Protect and Unlock are asked for in the app, sent to the worker inside the job request, and never written to disk or to settings.

## Themes

Colours are computed, not hand-picked per theme. [`Palettes.cs`](../src/Convi.Core/Palettes.cs) turns a seed (an accent and a light and dark background) into every brush the app uses, and pushes each text colour towards black or white until it reaches its contrast target against every background it sits on: 12:1 for body text, 4.6:1 for accent text, secondary text and button labels. The tests check all seven schemes in both modes and 216 generated accents.

* **Windows accent** reads `HKCU\Software\Microsoft\Windows\DWM\AccentColor`.
* **Wallpaper** decodes the wallpaper at 64 px wide and picks the hue with the most saturated, bright pixels, so a blue sky beats a larger grey road. Grey wallpapers fall back to the Windows accent.
* Both are re-read when Windows reports a colour or wallpaper change (debounced 250 ms). The wallpaper colour is cached until then.
* **Glass** is the Windows 11 Mica backdrop (`DWMWA_SYSTEMBACKDROP_TYPE`, build 22621 and later) under a window background at 66% (light) or 74% (dark) opacity. Cards stay at 88% and floating panels at 92%, so text contrast barely moves.

All brushes are frozen, and a theme change swaps one resource dictionary, so every open window updates at once. The logo is a vector (`LogoMark`) filled with the button colours, so it changes with the scheme; window icons and the tray icon are redrawn from the same shapes on every change. Settings applies each change immediately and saves 400 ms after the last one.

## Settings

`%APPDATA%\convi\settings.json`. A missing or broken file means defaults. Fields: mode, colour scheme, glass, wheel size and animation, the two drag triggers, output folder (empty means next to the source), drag wheel on or off, hotkey on or off, result card on or off, GPU, quality, keep metadata, parallel jobs (0 means pick from the CPU count) and minimize to tray. Values outside their range (a hand-edited wheel size of 9999, an unknown scheme) are brought back into range on load. The right-click entry and start with Windows are not stored here: Settings reads and writes the registry directly, so the installer and the app always agree.

## Builds and releases

* `ci.yml` runs on every push to `main` and on pull requests: build, then all tests on `windows-latest`, with the LGPL FFmpeg build downloaded so the media tests run. A second job builds `ConviMenu.dll` with MSVC and `ConviMenu.msix` with `makeappx`, runs `Test-ConviMenu.ps1` against the DLL, then registers the package next to a built `convi.exe` and removes it again.
* `release.yml` runs on a `vX.Y.Z` tag: tests, a self-contained ReadyToRun publish of both executables into one folder, FFmpeg copied into `engines\`, the right-click DLL and package built and tested, a smoke test that converts one image with the published `convi.exe`, then the portable ZIP, the Inno Setup installer and `SHA256SUMS.txt` attached to a GitHub release. The release notes are the matching section of `CHANGELOG.md`.
