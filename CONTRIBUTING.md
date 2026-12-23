# Contributing to convi

Thanks for taking a look. convi is maintained by Aakash Singh Mutum. Issues and pull requests are welcome.

Please follow the [code of conduct](CODE_OF_CONDUCT.md). Security issues: see [SECURITY.md](SECURITY.md).

## Set up and run the tests

Needs Windows 10 or 11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
git clone https://github.com/AakashMutum/convi.git
cd convi
dotnet test convi.sln                    # every test; the video and audio ones need FFmpeg (below)
dotnet run --project src/Convi.App       # the app, with the tray icon and the wheel
```

For the video and audio tests, point `CONVI_FFMPEG` at an `ffmpeg.exe` (CI uses the LGPL build from BtbN):

```powershell
$env:CONVI_FFMPEG = "C:\tools\ffmpeg\bin\ffmpeg.exe"
dotnet test convi.sln
```

To try the update card against your own release answer, set `CONVI_UPDATE_FEED` to a URL that returns JSON shaped like GitHub's latest release before starting convi.

What the suite contains:

* `tests/Convi.Tests/EngineTests.cs`: real image, PDF, Markdown and zip conversions on generated files, through the worker process, including never-overwrite and atomic-write checks.
* `tests/Convi.Tests/MediaEngineTests.cs`: real video and audio conversions through FFmpeg, checked with ffprobe.
* `tests/Convi.Tests/ThemeTests.cs`: every colour scheme meets WCAG AA contrast in light and dark, so does any accent Windows or a wallpaper can produce (216 generated colours), settings are clamped to their ranges, and no file in the repository contains an em dash.
* `tests/Convi.Tests/UpdateTests.cs`: reading GitHub's release answer, when to offer an update, and downloading the installer from a local stand-in for GitHub with the checksum check, including a tampered file.
* `tests/Convi.Tests/PdfToolTests.cs`: merging a mix of PDFs, images and Markdown in a chosen order with rotation, page previews, compress, protect and unlock, watermark, page numbers and saving pictures, on generated PDFs; which PDF tools are offered for which files.
* `tests/Convi.Tests/CoreTests.cs`: formats, targets, output naming, settings and the worker protocol.

## The right-click menu

`native/ConviMenu` is a small C DLL (an `IExplorerCommand`) and `installer/explorer-menu` the package that registers it. It is built with MSVC and the Windows SDK, which the GitHub runners have:

```powershell
./native/ConviMenu/build.ps1 -Out menu                                  # ConviMenu.dll and ConviMenu.msix
powershell -File native/ConviMenu/Test-ConviMenu.ps1 -Dll menu\ConviMenu.dll
```

The test loads the DLL the way Explorer does and checks the title, the icon, that the entry hides when switched off or for folders, and the exact command line it starts `convi.exe` with. CI also registers the package and removes it again.

## Screenshots and benchmarks

Never edit the pictures by hand. They are drawn by the app from its own windows after real conversions:

```powershell
dotnet build src/Convi.App -c Release
src\Convi.App\bin\Release\net10.0-windows10.0.19041.0\convi.exe --render-docs docs/screenshots   # banner, screenshots and the wheel animation
src\Convi.App\bin\Release\net10.0-windows10.0.19041.0\convi.exe --bench docs/BENCHMARKS.md
```

## Code style

* Nullable reference types are on, and the build has no warnings: keep it that way.
* Match the surrounding code: short methods, few comments, comments that say why.
* Colours come from `src/Convi.Core/Palettes.cs`; never put a colour in XAML. Add a scheme by adding a `PaletteSeed`; the tests check its contrast.
* No em dashes anywhere in the repository. `ThemeTests.cs` fails if one appears.
* Every number in the README must come from a test, a benchmark run or CI.

## Pull requests

Keep them small and focused, describe what changed and how you tested it, and make sure `dotnet test` passes. The pull request template lists the checks.
