# Benchmarks

The tables below are the unedited output of one run of `convi --bench report.md` on the release build. The command generates its own test files, runs each conversion through the same worker pool the app uses, and writes the tables. Run it to measure your own PC.

Measured 2026-12-19 with `convi --bench`, convi 0.1.0.

Machine: Intel(R) Core(TM) 5 120U, 12 logical cores, 15 GB RAM, Windows build 26300. libvips 8.18.8, 6 worker processes.

| What | Result |
|---|---|
| Worker process start to ready, 5 starts | median 103 ms, max 110 ms |
| Wheel open (pre-warmed) to first rendered frame, 30 opens with 12 files | median 14.8 ms, max 43.2 ms |

| Conversion (through the worker pool) | Files | Wall time | Size before | Size after |
|---|---|---|---|---|
| 12 MP JPEG to WebP | 12 | 2.66 s | 41.7 MB | 4.3 MB |
| 12 MP JPEG to AVIF | 12 | 2.43 s | 41.7 MB | 1.7 MB |
| 12 MP JPEG to PNG | 12 | 2.54 s | 41.7 MB | 314 MB |
| 12 MP JPEG, each under 1 MB | 12 | 4.11 s | 41.7 MB | 10.4 MB |
| 12 MP JPEG, fit inside 1920 px | 12 | 0.45 s | 41.7 MB | 753 KB |
| 12 MP JPEG into one PDF | 12 | 1.68 s | 41.7 MB | 41.7 MB |
| 1440p PNG screenshot to JPG | 4 | 0.18 s | 25.8 MB | 576 KB |
| Zip 12 photos | 12 | 0.08 s | 41.7 MB | 41.7 MB |

The test photos are generated (gradients plus noise, 4000 x 3000, JPEG quality 92), so sizes differ from camera photos. Each row is one run on a warm worker pool.

## What these numbers measure

* **Worker start**: from starting `convi-worker.exe` until it writes its ready line. The app starts one worker at launch, so the first conversion does not wait for this.
* **Wheel open**: from the call that opens the pre-warmed wheel until WPF has laid it out and rendered a frame on the UI thread. It does not include the time the display takes to show that frame.
* **Conversions**: wall time from the click to the last job finishing, with results written to disk next to the sources.

## Not measured here

* Video and audio. FFmpeg was not installed on the PC that produced these numbers; the media path is tested in CI with the LGPL FFmpeg build (see the CI workflow), on GitHub's Windows runner without a GPU.
* GPU encoding speed (NVENC, Quick Sync, AMF).
* Office to PDF, which depends on the installed Office or LibreOffice.
