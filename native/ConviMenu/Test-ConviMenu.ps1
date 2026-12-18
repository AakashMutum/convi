<#
.SYNOPSIS
  Checks ConviMenu.dll the way Explorer uses it: creates the command through
  DllGetClassObject, reads its title, icon and state, and invokes it for a
  file. A small stand-in convi.exe records the command line it was started
  with, so the test sees exactly what the real app would get.

  Run it with Windows PowerShell 5.1 (powershell.exe), which can compile the
  stand-in.

.EXAMPLE
  powershell -File native\ConviMenu\Test-ConviMenu.ps1 -Dll build\ConviMenu.dll
#>
param([Parameter(Mandatory = $true)][string]$Dll)

$ErrorActionPreference = 'Stop'
$Dll = (Resolve-Path $Dll).Path
$work = Join-Path ([IO.Path]::GetTempPath()) ("convi-menu-test-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $work | Out-Null
Copy-Item $Dll (Join-Path $work 'ConviMenu.dll')
Add-Type -OutputType ConsoleApplication -OutputAssembly (Join-Path $work 'convi.exe') -TypeDefinition @'
public static class Recorder
{
    public static void Main()
    {
        var folder = System.IO.Path.GetDirectoryName(typeof(Recorder).Assembly.Location);
        System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "started-with.txt"), System.Environment.CommandLine);
    }
}
'@
$sample = Join-Path $work 'holiday photo.jpg'
Set-Content $sample 'x'

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

[ComImport, Guid("a08ce4d0-fa25-44ab-b57c-c7b1c323e0b9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IExplorerCommand
{
    [PreserveSig] int GetTitle(IntPtr items, out IntPtr name);
    [PreserveSig] int GetIcon(IntPtr items, out IntPtr icon);
    [PreserveSig] int GetToolTip(IntPtr items, out IntPtr tip);
    [PreserveSig] int GetCanonicalName(out Guid guid);
    [PreserveSig] int GetState(IntPtr items, bool slowOk, out uint state);
    [PreserveSig] int Invoke(IntPtr items, IntPtr bindContext);
    [PreserveSig] int GetFlags(out uint flags);
    [PreserveSig] int EnumSubCommands(out IntPtr list);
}

[ComImport, Guid("00000001-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IClassFactory
{
    [PreserveSig] int CreateInstance(IntPtr outer, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    [PreserveSig] int LockServer(bool locked);
}

public static class MenuHost
{
    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr LoadLibrary(string path);
    [DllImport("kernel32", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr module, string name);
    [DllImport("shell32", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, IntPtr bindContext, ref Guid iid, out IntPtr item);
    [DllImport("shell32", PreserveSig = false)]
    static extern void SHCreateShellItemArrayFromShellItem(IntPtr item, ref Guid iid, out IntPtr array);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int GetClassObject(ref Guid clsid, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object factory);

    // PowerShell sees COM objects only through IDispatch, so the calls go through these.
    public static string Title(object c, IntPtr items) { IntPtr p; Check(((IExplorerCommand)c).GetTitle(items, out p), "GetTitle"); return Text(p); }
    public static string Icon(object c, IntPtr items) { IntPtr p; Check(((IExplorerCommand)c).GetIcon(items, out p), "GetIcon"); return Text(p); }
    public static uint State(object c, IntPtr items) { uint s; Check(((IExplorerCommand)c).GetState(items, true, out s), "GetState"); return s; }
    public static void Invoke(object c, IntPtr items) { Check(((IExplorerCommand)c).Invoke(items, IntPtr.Zero), "Invoke"); }

    public static object Create(string dll, Guid clsid)
    {
        var module = LoadLibrary(dll);
        if (module == IntPtr.Zero) throw new Exception("LoadLibrary failed: " + Marshal.GetLastWin32Error());
        var proc = GetProcAddress(module, "DllGetClassObject");
        if (proc == IntPtr.Zero) throw new Exception("DllGetClassObject is not exported");
        var get = (GetClassObject)Marshal.GetDelegateForFunctionPointer(proc, typeof(GetClassObject));
        var factoryId = typeof(IClassFactory).GUID;
        object factory;
        Check(get(ref clsid, ref factoryId, out factory), "DllGetClassObject");
        var commandId = typeof(IExplorerCommand).GUID;
        object command;
        Check(((IClassFactory)factory).CreateInstance(IntPtr.Zero, ref commandId, out command), "CreateInstance");
        return command;
    }

    public static IntPtr Items(string path)
    {
        var itemId = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");
        var arrayId = new Guid("b63ea76d-1f85-456f-a19c-48159efa858b");
        IntPtr item, array;
        SHCreateItemFromParsingName(path, IntPtr.Zero, ref itemId, out item);
        SHCreateShellItemArrayFromShellItem(item, ref arrayId, out array);
        Marshal.Release(item);
        return array;
    }

    public static string Text(IntPtr p)
    {
        var s = Marshal.PtrToStringUni(p);
        Marshal.FreeCoTaskMem(p);
        return s;
    }

    public static void Check(int hr, string what)
    {
        if (hr < 0) throw new Exception(what + " failed: 0x" + hr.ToString("X8"));
    }
}
'@

$failures = @()
function Expect($condition, $message) {
    if ($condition) { Write-Host "ok    $message" } else { Write-Host "FAIL  $message"; $script:failures += $message }
}

$key = 'HKCU:\Software\convi'
$before = (Get-ItemProperty $key -Name ExplorerMenu -ErrorAction SilentlyContinue).ExplorerMenu
try {
    $command = [MenuHost]::Create((Join-Path $work 'ConviMenu.dll'), [Guid]'8C3A1E52-5B7D-4E36-9F0A-2D6C4B1E7A93')
    $items = [MenuHost]::Items($sample)

    Expect ([MenuHost]::Title($command, $items) -eq 'Convert with convi') 'title is "Convert with convi"'
    Expect ([MenuHost]::Icon($command, $items) -eq ((Join-Path $work 'convi.exe') + ',0')) 'icon is convi.exe next to the DLL'

    New-Item $key -Force | Out-Null
    Set-ItemProperty $key -Name ExplorerMenu -Value 0 -Type DWord
    Expect ([MenuHost]::State($command, $items) -eq 2) 'hidden while the setting is off'

    Set-ItemProperty $key -Name ExplorerMenu -Value 1 -Type DWord
    Expect ([MenuHost]::State($command, $items) -eq 0) 'shown for a file while the setting is on'
    Expect ([MenuHost]::State($command, [MenuHost]::Items($work)) -eq 2) 'hidden for a folder'

    [MenuHost]::Invoke($command, $items)
    $record = Join-Path $work 'started-with.txt'
    for ($i = 0; $i -lt 50 -and -not (Test-Path $record); $i++) { Start-Sleep -Milliseconds 100 }
    $line = if (Test-Path $record) { Get-Content $record -Raw } else { '' }
    Expect ($line -eq ('"' + (Join-Path $work 'convi.exe') + '" --wheel "' + $sample + '"')) "invoke starts convi.exe --wheel with the file ($line)"
}
finally {
    if ($null -eq $before) { Remove-ItemProperty $key -Name ExplorerMenu -ErrorAction SilentlyContinue }
    else { Set-ItemProperty $key -Name ExplorerMenu -Value $before -Type DWord }
}

if ($failures.Count -gt 0) { throw "$($failures.Count) check(s) failed" }
Write-Host 'ConviMenu.dll works'
