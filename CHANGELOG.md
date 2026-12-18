# Changelog

All notable changes to convi are listed here. Versions follow [Semantic Versioning](https://semver.org).

## Unreleased

Nothing yet.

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
