<#
.SYNOPSIS
  Builds the right-click menu: ConviMenu.dll (x64, MSVC) and ConviMenu.msix
  (the sparse package that registers it), into the given folder.
  Needs Visual Studio Build Tools with the C++ workload and the Windows SDK,
  both on the GitHub windows runners.
#>
param([Parameter(Mandatory = $true)][string]$Out)

$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$root = Resolve-Path (Join-Path $here '..\..')
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path

# MSVC x64 environment
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vs) { throw 'MSVC x64 tools not found' }
$obj = Join-Path $env:RUNNER_TEMP 'convimenu-obj'
if (-not $env:RUNNER_TEMP) { $obj = Join-Path ([IO.Path]::GetTempPath()) 'convimenu-obj' }
New-Item -ItemType Directory -Force $obj | Out-Null
$cl = "cl /nologo /O2 /W3 /GS /guard:cf /MT /LD /Fo`"$obj\\`" `"$here\ConviMenu.c`" /link /DEF:`"$here\ConviMenu.def`" /OUT:`"$Out\ConviMenu.dll`" /guard:cf /DYNAMICBASE /NXCOMPAT ole32.lib shell32.lib shlwapi.lib advapi32.lib user32.lib"
cmd /c "`"$vs\VC\Auxiliary\Build\vcvars64.bat`" >nul && $cl"
if ($LASTEXITCODE -ne 0) { throw 'ConviMenu.dll did not build' }
Remove-Item "$Out\ConviMenu.lib", "$Out\ConviMenu.exp" -ErrorAction SilentlyContinue

# Sparse package: the manifest and a logo, nothing else.
$sdk = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\makeappx.exe" | Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1
if (-not $sdk) { throw 'makeappx.exe not found' }
$stage = Join-Path $obj 'package'
Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force "$stage\Assets" | Out-Null
Copy-Item "$root\installer\explorer-menu\AppxManifest.xml" $stage
Copy-Item "$root\src\Convi.App\Assets\convi.png" "$stage\Assets\Logo.png"
& $sdk.FullName pack /o /nv /d $stage /p "$Out\ConviMenu.msix" | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'ConviMenu.msix did not pack' }
Get-Item "$Out\ConviMenu.dll", "$Out\ConviMenu.msix" | Format-Table Name, Length | Out-Host
