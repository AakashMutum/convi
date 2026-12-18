using System.Windows;
using System.Windows.Interop;
using Convi.Core;
using Microsoft.Win32;

namespace Convi.App.Services;

/// <summary>Swaps the light and dark palettes and keeps title bars in step.</summary>
public static class ThemeService
{
    public static bool IsDark { get; private set; }

    public static event Action? Changed;

    public static void Apply(ThemeChoice choice)
    {
        IsDark = choice switch
        {
            ThemeChoice.Dark => true,
            ThemeChoice.Light => false,
            _ => SystemPrefersDark(),
        };

        var dicts = Application.Current.Resources.MergedDictionaries;
        var palette = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/convi;component/Themes/{(IsDark ? "Dark" : "Light")}.xaml"),
        };
        if (dicts.Count > 0) dicts[0] = palette;
        else dicts.Add(palette);

        foreach (Window w in Application.Current.Windows) StyleTitleBar(w);
        Changed?.Invoke();
    }

    public static bool SystemPrefersDark()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
    }

    /// <summary>Dark or light caption, tinted with the window background on Windows 11.</summary>
    public static void StyleTitleBar(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        var dark = IsDark ? 1 : 0;
        Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        // COLORREF is 0x00BBGGRR
        var caption = IsDark ? 0x001C2014 : 0x00CDFAFF;
        Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
    }
}
