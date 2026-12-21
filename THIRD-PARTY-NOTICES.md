# Third-party notices

convi is MIT licensed. It ships or uses the components below, each under its own licence.

| Component | Version | Licence | Used for |
|---|---|---|---|
| [libvips](https://github.com/libvips/libvips) via [NetVips](https://github.com/kleisauke/net-vips) and NetVips.Native | 8.18.8, NetVips 3.2.0 | LGPL-2.1-or-later (libvips and its bundled libraries), MIT (NetVips) | Image decoding, processing and encoding |
| [PDFium](https://pdfium.googlesource.com/pdfium/) via [PDFtoImage](https://github.com/sungaila/PDFtoImage) | PDFtoImage 6.1.0 | BSD-3-Clause and Apache-2.0 (PDFium), MIT (PDFtoImage) | Rendering PDF pages |
| [SkiaSharp](https://github.com/mono/SkiaSharp) | as required by PDFtoImage | MIT (SkiaSharp), BSD-3-Clause (Skia) | Bitmaps for PDF rendering |
| [PDFsharp](https://github.com/empira/PDFsharp) | 6.2.4 | MIT | Writing, merging, splitting and rotating PDFs |
| [PdfPig](https://github.com/UglyToad/PdfPig) | 0.1.16 | Apache-2.0 | PDF text, layout and table extraction |
| [Open XML SDK](https://github.com/dotnet/Open-XML-SDK) (DocumentFormat.OpenXml) | 3.5.1 | MIT | Writing Word, Excel and PowerPoint files |
| [Markdig](https://github.com/xoofx/markdig) | 1.6.0 | BSD-2-Clause | Markdown to HTML |
| [FFmpeg](https://ffmpeg.org) (BtbN `win64-lgpl` build) | bundled in release builds as `engines\ffmpeg.exe` | LGPL-2.1-or-later | Video and audio |
| [.NET](https://github.com/dotnet/runtime) runtime and WPF | 10.0 | MIT | Runtime, bundled in self-contained builds |

## Notes on the LGPL components

* **FFmpeg** is a separate program (`engines\ffmpeg.exe`) that convi starts as a child process. It is the LGPL build, without GPL or non-free parts. Source: <https://github.com/BtbN/FFmpeg-Builds> and <https://ffmpeg.org/download.html>. You can replace `ffmpeg.exe` with your own build.
* **libvips** is loaded as separate DLLs (`libvips-42.dll` and its dependencies). You can replace them with your own build of the same version. Source: <https://github.com/libvips/build-win64-mxe>.

Microsoft Office, LibreOffice and Microsoft Edge are not bundled. convi calls them only if they are already installed.

The full licence text of each component is available at the linked project.
