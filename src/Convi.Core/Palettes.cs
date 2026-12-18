namespace Convi.Core;

/// <summary>An sRGB colour with alpha. Plain math only, so palettes can be unit-tested without WPF.</summary>
public readonly record struct Rgb(byte R, byte G, byte B, byte A = 255)
{
    public static Rgb Parse(string hex)
    {
        var h = hex.TrimStart('#');
        return h.Length switch
        {
            6 => new(Convert.ToByte(h[..2], 16), Convert.ToByte(h[2..4], 16), Convert.ToByte(h[4..6], 16)),
            8 => new(Convert.ToByte(h[2..4], 16), Convert.ToByte(h[4..6], 16), Convert.ToByte(h[6..8], 16), Convert.ToByte(h[..2], 16)),
            _ => throw new FormatException($"Not a colour: {hex}"),
        };
    }

    public override string ToString() => A == 255 ? $"#{R:X2}{G:X2}{B:X2}" : $"#{A:X2}{R:X2}{G:X2}{B:X2}";

    public Rgb WithAlpha(double alpha) => this with { A = (byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255) };

    /// <summary>Linear blend towards <paramref name="other"/>: 0 keeps this colour, 1 gives the other.</summary>
    public Rgb Mix(Rgb other, double t)
    {
        static byte L(byte a, byte b, double t) => (byte)Math.Round(a + (b - a) * Math.Clamp(t, 0, 1));
        return new(L(R, other.R, t), L(G, other.G, t), L(B, other.B, t));
    }

    /// <summary>WCAG relative luminance.</summary>
    public double Luminance
    {
        get
        {
            static double C(byte v)
            {
                var s = v / 255.0;
                return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * C(R) + 0.7152 * C(G) + 0.0722 * C(B);
        }
    }

    /// <summary>WCAG contrast ratio, 1 to 21.</summary>
    public double Contrast(Rgb other)
    {
        var a = Luminance + 0.05;
        var b = other.Luminance + 0.05;
        return a > b ? a / b : b / a;
    }

    public (double H, double S, double V) Hsv
    {
        get
        {
            double r = R / 255.0, g = G / 255.0, b = B / 255.0;
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            var d = max - min;
            var h = d == 0 ? 0 : max == r ? 60 * (((g - b) / d) % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
            if (h < 0) h += 360;
            return (h, max == 0 ? 0 : d / max, max);
        }
    }

    public static Rgb FromHsv(double h, double s, double v)
    {
        h = ((h % 360) + 360) % 360;
        var c = v * s;
        var x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        var m = v - c;
        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return new((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }

    public static readonly Rgb White = new(255, 255, 255);
    public static readonly Rgb Black = new(0, 0, 0);
}

/// <summary>A named colour scheme: an accent and the paper it sits on in light and dark mode.</summary>
public sealed record PaletteSeed(string Id, string Name, Rgb Accent, Rgb LightBg, Rgb DarkBg)
{
    /// <summary>Seed for any accent colour (Windows accent, wallpaper): backgrounds are tinted with the accent.</summary>
    public static PaletteSeed FromAccent(string id, string name, Rgb accent)
    {
        var (h, s, _) = accent.Hsv;
        // Very grey accents give grey paper; strong ones a light wash of their hue.
        var light = Rgb.FromHsv(h, Math.Min(0.16, s * 0.22), 0.985);
        var dark = Rgb.FromHsv(h, Math.Min(0.35, s * 0.45), 0.12);
        return new(id, name, accent, light, dark);
    }
}

/// <summary>Builds every brush colour the app uses from a seed, with readable contrast guaranteed.</summary>
public static class Palettes
{
    public const string DefaultId = "teal";
    public const string WindowsAccentId = "accent";
    public const string WallpaperId = "wallpaper";

    public static readonly IReadOnlyList<PaletteSeed> Presets =
    [
        new("teal", "Teal and chiffon", Rgb.Parse("#3D8D7A"), Rgb.Parse("#FFFACD"), Rgb.Parse("#14201C")),
        new("ocean", "Ocean", Rgb.Parse("#2F6FB5"), Rgb.Parse("#EEF5FC"), Rgb.Parse("#0F1722")),
        new("plum", "Plum", Rgb.Parse("#7A4E9C"), Rgb.Parse("#F7F0FB"), Rgb.Parse("#1A1420")),
        new("ember", "Ember", Rgb.Parse("#C2562E"), Rgb.Parse("#FFF4EC"), Rgb.Parse("#21150F")),
        new("forest", "Forest", Rgb.Parse("#4C7A34"), Rgb.Parse("#F3F7EC"), Rgb.Parse("#141B11")),
        new("rose", "Rose", Rgb.Parse("#B8476A"), Rgb.Parse("#FFF1F4"), Rgb.Parse("#22141A")),
        new("graphite", "Graphite", Rgb.Parse("#4A5560"), Rgb.Parse("#F4F5F6"), Rgb.Parse("#15171A")),
    ];

    public static PaletteSeed Preset(string? id) => Presets.FirstOrDefault(p => p.Id == id) ?? Presets[0];

    public static bool IsDynamic(string? id) => id is WindowsAccentId or WallpaperId;

    /// <summary>Darkens (light mode) or lightens (dark mode) <paramref name="c"/> until it reaches <paramref name="ratio"/> against every background.</summary>
    public static Rgb Readable(Rgb c, double ratio, bool dark, params Rgb[] backgrounds)
    {
        var towards = dark ? Rgb.White : Rgb.Black;
        for (var i = 0; i <= 40; i++)
        {
            var candidate = c.Mix(towards, i / 40.0);
            if (backgrounds.All(b => candidate.Contrast(b) >= ratio)) return candidate;
        }
        return towards;
    }

    /// <summary>Every brush key in the app, as colours.</summary>
    public static IReadOnlyDictionary<string, Rgb> Build(PaletteSeed seed, bool dark)
    {
        var accent = seed.Accent;
        var p = new Dictionary<string, Rgb>();
        if (!dark)
        {
            var bg = seed.LightBg;
            var surface = bg.Mix(Rgb.White, 0.6);
            var surfaceAlt = bg.Mix(accent, 0.07).Mix(Rgb.Black, 0.02);
            var text = Readable(accent.Mix(Rgb.Black, 0.82), 12, false, bg, surface);
            var strong = Readable(accent, 4.6, false, bg, surface, surfaceAlt);
            var buttonText = bg.Contrast(strong) >= 4.6 ? bg : Rgb.White;
            p["Bg"] = bg;
            p["Surface"] = surface;
            p["SurfaceAlt"] = surfaceAlt;
            p["Border"] = bg.Mix(accent, 0.12).Mix(Rgb.Black, 0.08);
            p["Accent"] = accent;
            p["AccentStrong"] = strong;
            p["AccentSoft"] = bg.Mix(accent, 0.16);
            p["ButtonFill"] = strong;
            p["ButtonFillHover"] = Readable(strong.Mix(accent, 0.5), 4.6, false, buttonText);
            p["ButtonText"] = buttonText;
            p["Text"] = text;
            p["TextSecondary"] = Readable(text.Mix(bg, 0.42), 4.6, false, bg, surface, surfaceAlt);
            p["Danger"] = Rgb.Parse("#B3261E");
            p["Hover"] = strong.WithAlpha(0.07);
            p["WheelSlice"] = surface.WithAlpha(0.9);
            p["WheelCenter"] = strong;
            p["WheelCenterText"] = buttonText;
            p["Shadow"] = Rgb.Black.WithAlpha(0.2);
        }
        else
        {
            var bg = seed.DarkBg;
            var surface = bg.Mix(Rgb.White, 0.045).Mix(accent, 0.03);
            var surfaceAlt = bg.Mix(Rgb.White, 0.09).Mix(accent, 0.05);
            var text = Readable(seed.LightBg.Mix(Rgb.White, 0.3), 12, true, bg, surface);
            var bright = Readable(accent, 4.6, true, bg, surface, surfaceAlt);
            p["Bg"] = bg;
            p["Surface"] = surface;
            p["SurfaceAlt"] = surfaceAlt;
            p["Border"] = bg.Mix(Rgb.White, 0.16).Mix(accent, 0.08);
            p["Accent"] = bright;
            p["AccentStrong"] = bright;
            p["AccentSoft"] = bg.Mix(accent, 0.28);
            p["ButtonFill"] = bright;
            p["ButtonFillHover"] = bright.Mix(Rgb.White, 0.14);
            p["ButtonText"] = Readable(bg, 4.6, false, bright, bright.Mix(Rgb.White, 0.14));
            p["Text"] = text;
            p["TextSecondary"] = Readable(text.Mix(bg, 0.35), 4.6, true, bg, surface, surfaceAlt);
            p["Danger"] = Rgb.Parse("#F2B8B5");
            p["Hover"] = bright.WithAlpha(0.09);
            p["WheelSlice"] = surface.WithAlpha(0.9);
            var center = accent.Contrast(text) >= 4.6 ? accent : Readable(accent, 4.6, false, text);
            p["WheelCenter"] = center;
            p["WheelCenterText"] = text.Contrast(center) >= 4.6 ? text : Rgb.White;
            p["Shadow"] = Rgb.Black.WithAlpha(0.4);
        }
        return p;
    }

    /// <summary>
    /// The most characteristic colour of a picture: hue buckets weighted by saturation and
    /// brightness, so a blue sky beats a large grey road. Pixels are 0xAARRGGBB.
    /// </summary>
    public static Rgb Dominant(ReadOnlySpan<uint> pixels, Rgb fallback)
    {
        const int Buckets = 36;
        Span<double> weight = stackalloc double[Buckets];
        Span<double> r = stackalloc double[Buckets];
        Span<double> g = stackalloc double[Buckets];
        Span<double> b = stackalloc double[Buckets];
        foreach (var px in pixels)
        {
            var c = new Rgb((byte)(px >> 16), (byte)(px >> 8), (byte)px);
            var (h, s, v) = c.Hsv;
            if (s < 0.18 || v < 0.18) continue;
            var w = s * s * v;
            var i = (int)(h / 360 * Buckets) % Buckets;
            weight[i] += w;
            r[i] += c.R * w;
            g[i] += c.G * w;
            b[i] += c.B * w;
        }
        var best = -1;
        var bestWeight = 0.0;
        for (var i = 0; i < Buckets; i++)
        {
            // Neighbouring buckets count a little, so a hue split across two buckets still wins.
            var w = weight[i] + 0.5 * (weight[(i + 1) % Buckets] + weight[(i + Buckets - 1) % Buckets]);
            if (w > bestWeight) { bestWeight = w; best = i; }
        }
        if (best < 0 || weight[best] <= 0 || bestWeight < pixels.Length * 0.01) return fallback;
        var avg = new Rgb((byte)(r[best] / weight[best]), (byte)(g[best] / weight[best]), (byte)(b[best] / weight[best]));
        // Keep it usable as an accent: not washed out, not too dark.
        var (hh, ss, vv) = avg.Hsv;
        return Rgb.FromHsv(hh, Math.Clamp(ss, 0.35, 0.85), Math.Clamp(vv, 0.45, 0.8));
    }
}
