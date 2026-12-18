using Microsoft.Win32;

namespace Convi.App.Services;

/// <summary>
/// Per-user Windows integration. Everything lives under HKEY_CURRENT_USER,
/// so no admin rights are needed and turning a switch off removes it fully.
/// </summary>
public static class ShellIntegration
{
    private const string VerbKey = @"Software\Classes\*\shell\convi";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static string ExePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "convi.exe");

    // ---------- right-click menu ----------

    public static bool IsContextMenuInstalled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(VerbKey + @"\command");
        return key?.GetValue(null) is string cmd && cmd.Contains(ExePath, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Adds "Convert with convi" to the right-click menu of every file. On
    /// Windows 11 it appears under "Show more options". With several files
    /// selected Explorer starts one process per file; the single-instance pipe
    /// gathers them into one wheel.
    /// </summary>
    public static void InstallContextMenu()
    {
        using var key = Registry.CurrentUser.CreateSubKey(VerbKey);
        key.SetValue("MUIVerb", "Convert with convi");
        key.SetValue("Icon", $"\"{ExePath}\",0");
        key.SetValue("MultiSelectModel", "Player");
        using var cmd = key.CreateSubKey("command");
        cmd.SetValue(null, $"\"{ExePath}\" --wheel \"%1\"");
    }

    public static void RemoveContextMenu() => Registry.CurrentUser.DeleteSubKeyTree(VerbKey, throwOnMissingSubKey: false);

    // ---------- start with Windows ----------

    public static bool IsStartupEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue("convi") is string v && v.Contains(ExePath, StringComparison.OrdinalIgnoreCase);
    }

    public static void SetStartup(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) key.SetValue("convi", $"\"{ExePath}\" --tray");
        else key.DeleteValue("convi", throwOnMissingValue: false);
    }
}
