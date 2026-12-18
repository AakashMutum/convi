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
    Ctx[Right-click: convi.exe --wheel file] -->|named pipe| Pipe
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
| `Convi.Engines` | net10.0-windows | `ImageEngine` (libvips with a WIC fallback, own BMP and ICO writers), `PdfEngine` (PDFium, PDFsharp, PdfPig), `DocumentEngine` (Markdig, Edge, Office COM, LibreOffice), `MediaEngine` (FFmpeg), `ActionEngine` (zip) |
| `Convi.Worker` | net10.0-windows | The loop that reads one job, runs it, and writes progress and the result |
| `Convi.App` | net10.0-windows | Everything the user sees, plus the command line |

## Opening the wheel during a drag

Windows shows a small layered window of class `SysDragImage` while Explorer drags files. convi listens for it instead of hooking the mouse, so it costs nothing when no drag is happening.

```mermaid
sequenceDiagram
    participant E as Explorer
    participant D as DragWatcher
    participant W as WheelWindow
    participant J as JobManager
    E->>D: EVENT_OBJECT_SHOW for SysDragImage
    D->>D: poll Shift every 12 ms while the drag image is visible
    D->>W: Shift tapped: show at cursor (already built, not activated)
    E->>W: DragEnter with the file list (OLE drop target)
    W->>W: build slices for these files, highlight under cursor
    D->>W: Shift tapped again: Convert, then Tools, then Actions
    E->>W: Drop on a slice
    W->>J: Run(target, files)
    W->>W: hide
```

Choices that keep this fast and safe:

* **The wheel is created at start-up** with a placeholder file and rendered once off screen, so the first real open only swaps the slices. Measured open time: median 14.8 ms, max 43.2 ms ([BENCHMARKS.md](BENCHMARKS.md)).
* **The wheel never takes focus during a drag** (`WS_EX_NOACTIVATE`), so Explorer keeps the drag and the drop is a normal OLE drop. Releasing outside the wheel, or Escape, cancels with no side effects.
* **Shift is polled only while the drag image is visible.** No low-level keyboard or mouse hook is installed.
* **Click mode** is the same window, activated, for the hotkey and the right-click menu. Keys 1 to 8 pick a slice, and Shift or Tab switches between Convert, Tools and Actions.

The hotkey reads the current Explorer selection through the `Shell.Application` COM object. The right-click entry starts `convi.exe --wheel` per file; a second instance forwards its files over the named pipe and exits, and the first instance waits 220 ms to gather a multi-file selection into one wheel.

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

## Shell integration

All under `HKCU`, so no admin rights are needed:

* `Software\Classes\*\shell\convi` for the right-click entry.
* `Software\Microsoft\Windows\CurrentVersion\Run\convi` for start with Windows.

Both are off until the user turns them on in Settings or in the installer. The uninstaller removes both.

## Settings

`%APPDATA%\convi\settings.json`. A missing or broken file means defaults. Fields: theme, output folder (empty means next to the source), drag wheel on or off, hotkey on or off, result card on or off, GPU, quality, keep metadata, parallel jobs (0 means pick from the CPU count) and minimize to tray. The right-click entry and start with Windows are not stored here: Settings reads and writes the registry keys directly, so the installer and the app always agree.

## Builds and releases

* `ci.yml` runs on every push to `main` and on pull requests: build, then all tests on `windows-latest`, with the LGPL FFmpeg build downloaded so the media tests run.
* `release.yml` runs on a `vX.Y.Z` tag: tests, a self-contained ReadyToRun publish of both executables into one folder, FFmpeg copied into `engines\`, a smoke test that converts one image with the published `convi.exe`, then the portable ZIP, the Inno Setup installer and `SHA256SUMS.txt` attached to a GitHub release. The release notes are the matching section of `CHANGELOG.md`.
