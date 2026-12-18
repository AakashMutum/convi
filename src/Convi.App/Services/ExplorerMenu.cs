using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Convi.App.Services;

/// <summary>
/// "Convert with convi" in Explorer's right-click menu.
///
/// Windows 11 shows top-level entries only for packaged apps, so convi ships a
/// sparse package (installer/explorer-menu) whose command is ConviMenu.dll in
/// the install folder. Adding that package needs administrator rights once;
/// after that the entry is switched on and off through a per-user registry
/// value the DLL reads, with no further prompts. Where the package cannot be
/// used (Windows 10, a source build, or the prompt was declined) the classic
/// entry under "Show more options" is used instead.
/// </summary>
public static class ExplorerMenu
{
    public const string PackageName = "convi.ExplorerMenu";
    public const string Publisher = "CN=convi, OID.2.25.311729368913984317654407730594956997722=1";
    public const string PackageFile = "ConviMenu.msix";
    public const string DllFile = "ConviMenu.dll";
    private const string SwitchKey = @"Software\convi";
    private const string SwitchValue = "ExplorerMenu";

    private static string Folder => AppContext.BaseDirectory;

    /// <summary>Windows 11 with the package files next to convi.exe (installed and portable builds).</summary>
    public static bool CanUsePackage =>
        Environment.OSVersion.Version.Build >= 22000
        && RuntimeInformation.OSArchitecture == Architecture.X64
        && File.Exists(Path.Combine(Folder, PackageFile))
        && File.Exists(Path.Combine(Folder, DllFile));

    public static bool IsOn() =>
        (Switch() && IsRegistered()) || ShellIntegration.IsContextMenuInstalled();

    public static string Description()
    {
        if (!CanUsePackage)
            return "Adds \"Convert with convi\" to files in Explorer (under \"Show more options\" on Windows 11).";
        return IsRegistered()
            ? "Shows \"Convert with convi\" at the top of the right-click menu for files."
            : "Shows \"Convert with convi\" at the top of the right-click menu. Windows asks for permission once.";
    }

    /// <summary>Turns the entry on or off. Returns a message for the user when something did not work out.</summary>
    public static async Task<string?> SetAsync(bool on)
    {
        if (!on)
        {
            SetSwitch(false);
            ShellIntegration.RemoveContextMenu();
            return null;
        }

        SetSwitch(true);
        if (!CanUsePackage)
        {
            ShellIntegration.InstallContextMenu();
            return null;
        }
        if (IsRegistered())
        {
            ShellIntegration.RemoveContextMenu();
            return null;
        }

        var error = await RegisterAsync();
        if (error is null && IsRegistered())
        {
            ShellIntegration.RemoveContextMenu();
            return null;
        }
        // Keep a working entry anyway, one click further down.
        ShellIntegration.InstallContextMenu();
        return "Windows did not add the top-level entry" + (error is null ? "." : $" ({error}).")
            + " \"Convert with convi\" is under \"Show more options\" instead. You can try again any time.";
    }

    /// <summary>For the uninstaller: switch off, remove the classic entry and the package.</summary>
    public static async Task RemoveAsync()
    {
        SetSwitch(false);
        ShellIntegration.RemoveContextMenu();
        if (!IsRegistered()) return;
        var script = $"Get-AppxPackage -Name '{PackageName}' | Remove-AppxPackage";
        if (await RunPowerShellAsync(script, elevated: false) != 0 && IsRegistered())
            await RunPowerShellAsync(script, elevated: true);
        Registry.CurrentUser.DeleteSubKeyTree(SwitchKey, throwOnMissingSubKey: false);
    }

    private static async Task<int> RunPowerShellAsync(string script, bool elevated)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            $"-NoLogo -NoProfile -NonInteractive -Command \"{script}\"")
        {
            UseShellExecute = elevated,
            CreateNoWindow = !elevated,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        if (elevated) info.Verb = "runas";
        try
        {
            using var process = Process.Start(info);
            if (process is null) return -1;
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(3));
            return process.ExitCode;
        }
        catch (Exception)
        {
            return -1;
        }
    }

    /// <summary>Asks for administrator rights once and registers the package with this folder as its location.</summary>
    private static async Task<string?> RegisterAsync()
    {
        var package = Path.Combine(Folder, PackageFile);
        var folder = Folder.TrimEnd('\\');
        var errorFile = Path.Combine(Path.GetTempPath(), $"convi-menu-{Guid.NewGuid():N}.txt");
        // Single-quoted PowerShell strings: double any single quote in the paths.
        static string Q(string s) => "'" + s.Replace("'", "''") + "'";
        var script =
            "$ErrorActionPreference = 'Stop'; try { " +
            $"Add-AppxPackage -Path {Q(package)} -ExternalLocation {Q(folder)} -AllowUnsigned -ForceUpdateFromAnyVersion; exit 0 }} " +
            $"catch {{ [IO.File]::WriteAllText({Q(errorFile)}, $_.Exception.Message); exit 1 }}";
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            $"-NoLogo -NoProfile -NonInteractive -Command \"{script}\"")
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        try
        {
            using var process = Process.Start(info);
            if (process is null) return "PowerShell did not start";
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(3));
            if (process.ExitCode == 0) return null;
            return File.Exists(errorFile) ? File.ReadAllText(errorFile).Trim() : $"exit code {process.ExitCode}";
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return "the permission prompt was declined";
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
        finally
        {
            try { File.Delete(errorFile); } catch (IOException) { }
        }
    }

    // ---------- state ----------

    private static bool Switch()
    {
        using var key = Registry.CurrentUser.OpenSubKey(SwitchKey);
        return key?.GetValue(SwitchValue) is int v && v != 0;
    }

    private static void SetSwitch(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(SwitchKey);
        key.SetValue(SwitchValue, on ? 1 : 0, RegistryValueKind.DWord);
    }

    /// <summary>Whether the package is registered for this user. Two kernel32 calls, no PowerShell.</summary>
    public static unsafe bool IsRegistered()
    {
        if (Environment.OSVersion.Version.Build < 22000) return false;
        var family = FamilyName();
        if (family is null) return false;
        uint count = 0, length = 0;
        var rc = GetPackagesByPackageFamily(family, ref count, null, ref length, null);
        return rc == ErrorInsufficientBuffer && count > 0;
    }

    private static unsafe string? FamilyName()
    {
        fixed (char* name = PackageName)
        fixed (char* publisher = Publisher)
        {
            var id = new PackageId { Name = name, Publisher = publisher };
            uint length = 0;
            if (PackageFamilyNameFromId(&id, ref length, null) != ErrorInsufficientBuffer) return null;
            var buffer = new char[length];
            fixed (char* p = buffer)
            {
                if (PackageFamilyNameFromId(&id, ref length, p) != 0) return null;
                return new string(p);
            }
        }
    }

    private const int ErrorInsufficientBuffer = 122;

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct PackageId
    {
        public uint Reserved;
        public uint ProcessorArchitecture;
        public ulong Version;
        public char* Name;
        public char* Publisher;
        public char* ResourceId;
        public char* PublisherId;
    }

    [DllImport("kernel32.dll")]
    private static extern unsafe int PackageFamilyNameFromId(PackageId* id, ref uint length, char* familyName);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern unsafe int GetPackagesByPackageFamily(string family, ref uint count, char** names, ref uint bufferLength, char* buffer);
}
