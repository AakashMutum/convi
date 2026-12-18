# Benchmarks

The tables below are the unedited output of one run of `convi --bench report.md` on the release build. The command generates its own test files, runs each conversion through the same worker pool the app uses, and writes the tables. Run it to measure your own PC.

Measured 2026-12-19 with `convi --bench`, convi 0.2.0.

Machine: Intel(R) Core(TM) 5 120U, 12 logical cores, 15 GB RAM, Windows build 26300. libvips 8.18.8, 6 worker processes.

| What | Result |
|---|---|
| Worker process start to ready, 5 starts | median 95 ms, max 390 ms |
| Wheel open (pre-warmed) to first rendered frame, 30 opens with 12 files | median 15.4 ms, max 73.9 ms |

| Conversion (through the worker pool) | Files | Wall time | Size before | Size after |
|---|---|---|---|---|
| 12 MP JPEG to WebP | 12 | 3.12 s | 41.7 MB | 4.3 MB |
| 12 MP JPEG to AVIF | 12 | 2.42 s | 41.7 MB | 1.7 MB |
| 12 MP JPEG to PNG | 12 | 2.59 s | 41.7 MB | 314 MB |
| 12 MP JPEG, each under 1 MB | 12 | 4.28 s | 41.7 MB | 10.4 MB |
| 12 MP JPEG, fit inside 1920 px | 12 | 0.50 s | 41.7 MB | 752 KB |
| 12 MP JPEG into one PDF | 12 | 2.17 s | 41.7 MB | 41.7 MB |
| 1440p PNG screenshot to JPG | 4 | 0.24 s | 25.8 MB | 577 KB |
| Zip 12 photos | 12 | 0.10 s | 41.7 MB | 41.7 MB |

The test photos are generated (gradients plus noise, 4000 x 3000, JPEG quality 92), so sizes differ from camera photos. Each row is one run on a warm worker pool.
