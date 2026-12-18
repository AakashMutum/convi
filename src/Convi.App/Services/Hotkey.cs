using System.Windows.Interop;

namespace Convi.App.Services;

/// <summary>Ctrl+Alt+Space: open the wheel for the files selected in Explorer.</summary>
public sealed class Hotkey : IDisposable
{
    private const int Id = 0xC0B1;
    private readonly HwndSource source;
    private bool registered;

    public event Action? Pressed;

    public Hotkey()
    {
        source = new HwndSource(new HwndSourceParameters("convi-hotkey") { Width = 0, Height = 0, WindowStyle = 0 });
        source.AddHook(WndProc);
    }

    public bool Register()
    {
        if (registered) return true;
        registered = Native.RegisterHotKey(source.Handle, Id, Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, 0x20 /* VK_SPACE */);
        return registered;
    }

    public void Unregister()
    {
        if (registered) Native.UnregisterHotKey(source.Handle, Id);
        registered = false;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_HOTKEY && wParam.ToInt32() == Id)
        {
            handled = true;
            Pressed?.Invoke();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Unregister();
        source.Dispose();
    }
}

public static class ExplorerSelection
{
    /// <summary>
    /// Paths selected in the Explorer window that is in front, or empty when
    /// the front window is not Explorer.
    /// </summary>
    public static List<string> Get()
    {
        var result = new List<string>();
        var fg = Native.GetAncestor(Native.GetForegroundWindow(), 2 /* GA_ROOT */);
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type is null) return result;
            dynamic shell = Activator.CreateInstance(type)!;
            foreach (dynamic window in shell.Windows())
            {
                try
                {
                    if ((IntPtr)(long)window.HWND != fg) continue;
                    // Windows 11 tabs share one frame; the first tab with a selection wins.
                    foreach (dynamic item in window.Document.SelectedItems())
                    {
                        string path = item.Path;
                        if (File.Exists(path)) result.Add(path);
                    }
                    if (result.Count > 0) break;
                }
                catch
                {
                    // Not a folder view (for example Internet Explorer remnants); skip.
                }
            }
        }
        catch
        {
            // Shell automation unavailable.
        }
        return result;
    }
}
