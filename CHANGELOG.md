# Changelog

All notable changes to convi are listed here. Versions follow [Semantic Versioning](https://semver.org).

## Unreleased

Nothing yet.

## 0.5.0 (2026-12-23)

### Added

* Updates inside convi. A card shows when a new version is out, with what changed, and Install, Remind me later or Dismiss. Install downloads the installer, checks it against the release's checksums, updates convi silently and opens it again.
* Copies installed before 0.5.0 need this one update installed by hand. Later versions arrive in the app.

## 0.4.0 (2026-12-21)

### Added

* PDF to Word: headings, paragraphs, lists, tables and pictures, in reading order, also across columns.
* PDF to Excel: one sheet per table, with numbers, currency and percentages stored as numbers. Tables without lines are found from how the text lines up.
* PDF to PowerPoint: one slide per page, with editable text boxes in place, separate pictures and the drawings as the background.
* Scanned pages are read with Windows text recognition (OCR), and photos inside a scan are kept.
* A check before PDF to Office that warns only when there is a reason: scanned pages, columns, many pictures, tables without lines, or no tables for Excel.

## 0.3.2 (2026-12-21)

### Fixed

* Long videos to GIF failed with "Nothing was written into output file". FFmpeg held every frame in memory while it built the colour palette (6.5 GB for a 10 minute video). The palette is now made in a first pass, so memory stays under 100 MB, the GIF is the same, and it is faster.

## 0.3.1 (2026-12-21)

### Fixed

* MKV to MP4 (and every other video result) keeps the source's frame rate as a steady rate. Variable-frame-rate MKVs from screen recorders and phones used to stay variable, which many players stutter on.
* Players showed the old MKV file name as the video's title, because the source's title tag was copied over. Video results now leave it out.
* Cover pictures inside a video file are never taken as the video.

## 0.3.0 (2026-12-19)

### Added

* Merge screen: drop PDFs, images, Word, Excel, PowerPoint and Markdown files together, see a preview of each, drag them into order, rotate, remove, add or sort A to Z, name the result and merge into one PDF. Office and Markdown files are converted on the way.
* Pages view on the same screen: move, rotate and remove single pages across all files, select pages and save only those. Organize opens it for one PDF.
* PDF tools: compress (re-encodes pictures, keeps the original if nothing is gained), protect with an AES-256 password, unlock, watermark, page numbers and save pictures.
* Command line options `--password`, `--text` and `--name` for the PDF tools.

### Changed

* The convi logo is drawn in the active colour scheme, in the window header, on the result card, as the window icon and in the tray, and changes with the scheme and mode.
* "Images to PDF" and "Merge PDFs" are now one Merge tool that takes any mix of files.

## 0.2.0 (2026-12-19)

### Added

* "Convert with convi" at the top of the Windows 11 right-click menu, through a small menu DLL and a package that Windows asks permission for once. Switching it off later needs no permission. Windows 10 keeps the classic entry.
* Colour schemes: Teal and chiffon (default), Ocean, Plum, Ember, Forest, Rose and Graphite, plus Windows accent and Wallpaper, which follow your desktop and update when it changes. Every scheme meets WCAG AA contrast in light and dark, checked by tests.
* Glass: on Windows 11 the window uses the Mica backdrop, with cards kept nearly solid so text stays readable.
* Wheel size (110 to 220, default 150) and animation speed (instant to relaxed), with Try the wheel and Back to default.
* Hold Shift, then drag: a second way to open the wheel. Every way in (drag then tap Shift, hold Shift then drag, Ctrl+Alt+Space, right-click) can be switched on or off on its own.
* Banner, colour scheme gallery and an animated wheel in the README, all drawn by `convi --render-docs`.
* Code of conduct, contributing guide, security policy, citation file, issue and pull request templates.

### Changed

* Settings apply the moment they change; there is no Save button. Each colour tile shows its light and dark side.
* The wheel opens smaller by default (150 instead of 160, the size Filee uses) and animates open; hovered slices move out and fade in.
* Buttons, chips, toggles and list rows ease in and out on hover.
* A right-click on many files starts convi once with all of them instead of once per file.

### Fixed

* File names in the activity list were dark on dark after switching to a dark theme.

## 0.1.0 (2026-12-19)

First release.

### Added

* Drag files in Explorer, tap Shift, and drop on the wheel at the cursor to convert. Tap Shift again for Tools, then Actions.
* Ctrl+Alt+Space opens the wheel for the files selected in Explorer. "Convert with convi" in the right-click menu (optional).
* Main window with drop zone, format chips and an activity list; result card with size before and after, Open, Show in folder and Undo.
* Images: PNG, JPG, WebP, AVIF, PDF, ICO, GIF, TIFF and BMP output from JPG, PNG, WebP, AVIF, HEIC, TIFF, BMP, GIF, ICO and SVG, using libvips.
* PDF to PNG or JPG per page and to text. Images to one PDF, merge, split and rotate PDFs.
* Word, Excel and PowerPoint to PDF through Microsoft Office or LibreOffice. Markdown to HTML or PDF, HTML and text to PDF through Edge.
* Video and audio conversion with FFmpeg, GPU encoders (NVENC, Quick Sync, AMF) picked by a real test encode, and stream copy when the container allows it.
* Tools: compress images under 1 MB or 500 KB, resize, rotate, strip metadata, compress video under 25 MB or 10 MB, 720p, mute, normalize audio.
* Actions: copy paths, copy names, zip.
* Conversions run in separate worker processes inside a Job Object with a memory cap. Results are written atomically and never overwrite a file.
* `convi convert` command line using the same workers.
* Light and dark themes in Teal Green and Lemon Chiffon, following Windows by default.
* Tray icon, optional start with Windows, single instance.
* One-click download: `convi-setup.exe` (per-user, no admin, one options page) and `convi-portable.zip`, at fixed links under `releases/latest/download/`, built by the release workflow on every `vX.Y.Z` tag.
* README with evidence tables, `docs/ARCHITECTURE.md`, `docs/BENCHMARKS.md` and screenshots in `docs/screenshots/`.
