using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Convi.Core;
using Microsoft.Win32;

namespace Convi.App.Services;

/// <summary>
/// Builds the colour brushes from the chosen palette and light or dark mode,
/// follows Windows (dark mode, accent colour, wallpaper) when asked to, and
/// gives windows the translucent Mica backdrop on Windows 11.
/// </summary>
public static class ThemeService
{
    public static bool IsDark { get; private set; }
    public static bool Glass { get; private set; }
    public static PaletteSeed Seed { get; private set; } = Palettes.Presets[0];

    private static ThemeChoice mode;
    private static string paletteId = Palettes.DefaultId;
    private static Rgb? wallpaperAccent;

    public static event Action? Changed;

    /// <summary>Mica needs Windows 11 22H2 (build 22621) or later.</summary>
    public static bool GlassSupported => Environment.OSVersion.Version.Build >= 22621;

    public static void Apply(ThemeChoice choice, string? palette = null, bool? glass = null)
    {
        mode = choice;
        if (palette is not null)
        {
            if (palette != paletteId) wallpaperAccent = null;
            paletteId = palette;
        }
        if (glass is not null) Glass = glass.Value && GlassSupported;

        IsDark = choice switch
        {
            ThemeChoice.Dark => true,
            ThemeChoice.Light => false,
            _ => SystemPrefersDark(),
        };
        Seed = SeedFor(paletteId);

        var dicts = Application.Current.Resources.MergedDictionaries;
        var resources = Brushes(Seed, IsDark, Glass);
        if (dicts.Count > 0) dicts[0] = resources;
        else dicts.Add(resources);
        Logo = Views.LogoMark.Drawing((Brush)resources["ButtonFill"], (Brush)resources["ButtonText"]);

        foreach (Window w in Application.Current.Windows) StyleTitleBar(w);
        Changed?.Invoke();
    }

    /// <summary>Called when Windows changes theme, accent colour or wallpaper.</summary>
    public static void OnSystemChanged(UserPreferenceCategory category)
    {
        var follows = mode == ThemeChoice.System || Palettes.IsDynamic(paletteId);
        if (!follows) return;
        if (paletteId == Palettes.WallpaperId && category is UserPreferenceCategory.Desktop or UserPreferenceCategory.General)
            wallpaperAccent = null;
        Apply(mode);
    }

    public static PaletteSeed SeedFor(string id) => id switch
    {
        Palettes.WindowsAccentId => PaletteSeed.FromAccent(id, "Windows accent", WindowsAccent()),
        Palettes.WallpaperId => PaletteSeed.FromAccent(id, "Wallpaper", wallpaperAccent ??= WallpaperAccent()),
        _ => Palettes.Preset(id),
    };

    /// <summary>A full set of brushes, also used for the previews in Settings.</summary>
    public static ResourceDictionary Brushes(PaletteSeed seed, bool dark, bool glass)
    {
        var colors = Palettes.Build(seed, dark);
        var dict = new ResourceDictionary();
        foreach (var (key, c) in colors) dict[key] = Frozen(c);
        // Window and card backgrounds let the Mica backdrop show through a little.
        // Cards stay nearly opaque so text keeps its full contrast.
        dict["WindowBg"] = Frozen(glass ? colors["Bg"].WithAlpha(dark ? 0.74 : 0.66) : colors["Bg"]);
        dict["CardBg"] = Frozen(glass ? colors["Surface"].WithAlpha(0.88) : colors["Surface"]);
        // Floating panels (result card, wheel) sit over anything, so they stay almost solid.
        dict["GlassPanel"] = Frozen(glass ? colors["Surface"].WithAlpha(0.92) : colors["Surface"]);
        dict["WheelSlice"] = Frozen(colors["Surface"].WithAlpha(glass ? 0.86 : 0.97));
        dict["GlassEdge"] = Frozen(Rgb.White.WithAlpha(dark ? 0.10 : 0.6));
        dict["ShadowColor"] = Color.FromRgb(0, 0, 0);
        return dict;
    }

    public static Color ToColor(Rgb c) => Color.FromArgb(c.A, c.R, c.G, c.B);

    private static SolidColorBrush Frozen(Rgb c)
    {
        var b = new SolidColorBrush(ToColor(c));
        b.Freeze();
        return b;
    }

    public static bool SystemPrefersDark()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
    }

    /// <summary>The accent colour from Settings, Personalization, Colours.</summary>
    public static Rgb WindowsAccent()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
        // Stored as 0xAABBGGRR.
        if (key?.GetValue("AccentColor") is int abgr)
            return new Rgb((byte)abgr, (byte)(abgr >> 8), (byte)(abgr >> 16));
        return Palettes.Preset(Palettes.DefaultId).Accent;
    }

    /// <summary>The most characteristic colour of the desktop wallpaper, or the accent colour without one.</summary>
    public static Rgb WallpaperAccent()
    {
        var fallback = WindowsAccent();
        try
        {
            var path = WallpaperPath();
            if (path is null) return SolidBackground() ?? fallback;
            var image = new BitmapImage();
            using (var stream = File.OpenRead(path))
            {
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = 64; // a thumbnail is plenty for a colour
                image.StreamSource = stream;
                image.EndInit();
            }
            var bgra = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            var pixels = new uint[bgra.PixelWidth * bgra.PixelHeight];
            bgra.CopyPixels(pixels, bgra.PixelWidth * 4, 0);
            return Palettes.Dominant(pixels, fallback);
        }
        catch (Exception)
        {
            return fallback;
        }
    }

    private static string? WallpaperPath()
    {
        var buffer = new char[520];
        if (Native.SystemParametersInfo(Native.SPI_GETDESKWALLPAPER, (uint)buffer.Length, buffer, 0))
        {
            var path = new string(buffer).TrimEnd('\0');
            if (path.Length > 0 && File.Exists(path)) return path;
        }
        // Slideshows and Spotlight keep the current picture here.
        var transcoded = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft\Windows\Themes\TranscodedWallpaper");
        return File.Exists(transcoded) ? transcoded : null;
    }

    private static Rgb? SolidBackground()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Colors");
        if (key?.GetValue("Background") is string s && s.Split(' ') is [var r, var g, var b]
            && byte.TryParse(r, out var rr) && byte.TryParse(g, out var gg) && byte.TryParse(b, out var bb))
        {
            var c = new Rgb(rr, gg, bb);
            return c.Hsv.S < 0.15 ? null : c;
        }
        return null;
    }

    /// <summary>Dark or light caption; Mica backdrop when glass is on, else a caption tinted like the window.</summary>
    /// <summary>The convi mark in the current colours, used as every window's icon.</summary>
    public static ImageSource? Logo { get; private set; }

    public static void StyleTitleBar(Window window)
    {
        if (Logo is not null && !window.AllowsTransparency) window.Icon = Logo;
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero || window.AllowsTransparency) return;
        var dark = IsDark ? 1 : 0;
        Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

        var source = HwndSource.FromHwnd(hwnd);
        var bg = Palettes.Build(Seed, IsDark)["Bg"];
        if (Glass)
        {
            if (source?.CompositionTarget is { } target) target.BackgroundColor = Colors.Transparent;
            var margins = new Native.Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            Native.DwmExtendFrameIntoClientArea(hwnd, ref margins);
            var caption = unchecked((int)0xFFFFFFFF); // DWMWA_COLOR_DEFAULT
            Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
            var backdrop = Native.DWMSBT_MAINWINDOW;
            Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
        }
        else
        {
            if (GlassSupported)
            {
                var backdrop = Native.DWMSBT_NONE;
                Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
            }
            var margins = new Native.Margins();
            Native.DwmExtendFrameIntoClientArea(hwnd, ref margins);
            if (source?.CompositionTarget is { } target) target.BackgroundColor = ToColor(bg);
            var caption = bg.R | bg.G << 8 | bg.B << 16; // COLORREF is 0x00BBGGRR
            Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
        }
    }
}
