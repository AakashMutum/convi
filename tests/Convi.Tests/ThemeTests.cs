using Convi.Core;

namespace Convi.Tests;

public class PaletteTests
{
    public static TheoryData<string, bool> AllPresets()
    {
        var data = new TheoryData<string, bool>();
        foreach (var p in Palettes.Presets)
        {
            data.Add(p.Id, false);
            data.Add(p.Id, true);
        }
        return data;
    }

    private static void AssertReadable(IReadOnlyDictionary<string, Rgb> p, string context)
    {
        foreach (var bg in new[] { "Bg", "Surface", "SurfaceAlt" })
        {
            Assert.True(p["Text"].Contrast(p[bg]) >= 7, $"{context}: Text on {bg} is {p["Text"].Contrast(p[bg]):F1}:1");
            Assert.True(p["TextSecondary"].Contrast(p[bg]) >= 4.5, $"{context}: TextSecondary on {bg} is {p["TextSecondary"].Contrast(p[bg]):F1}:1");
            Assert.True(p["AccentStrong"].Contrast(p[bg]) >= 4.5, $"{context}: AccentStrong on {bg} is {p["AccentStrong"].Contrast(p[bg]):F1}:1");
        }
        Assert.True(p["ButtonText"].Contrast(p["ButtonFill"]) >= 4.5, $"{context}: button text");
        Assert.True(p["ButtonText"].Contrast(p["ButtonFillHover"]) >= 4.5, $"{context}: button text on hover");
        Assert.True(p["WheelCenterText"].Contrast(p["WheelCenter"]) >= 4.5, $"{context}: wheel centre text");
    }

    [Theory]
    [MemberData(nameof(AllPresets))]
    public void Every_preset_meets_WCAG_AA_in_both_modes(string id, bool dark) =>
        AssertReadable(Palettes.Build(Palettes.Preset(id), dark), $"{id} {(dark ? "dark" : "light")}");

    [Fact]
    public void Any_accent_from_Windows_or_a_wallpaper_stays_readable()
    {
        // Every hue, at extremes of saturation and brightness, including pure yellow and near-black.
        for (var h = 0; h < 360; h += 15)
        foreach (var s in new[] { 0.0, 0.5, 1.0 })
        foreach (var v in new[] { 0.1, 0.5, 1.0 })
        {
            var seed = PaletteSeed.FromAccent("t", "t", Rgb.FromHsv(h, s, v));
            AssertReadable(Palettes.Build(seed, false), $"h{h} s{s} v{v} light");
            AssertReadable(Palettes.Build(seed, true), $"h{h} s{s} v{v} dark");
        }
    }

    [Fact]
    public void Default_is_teal_and_chiffon()
    {
        var teal = Palettes.Preset(Palettes.DefaultId);
        Assert.Equal(Rgb.Parse("#3D8D7A"), teal.Accent);
        Assert.Equal(Rgb.Parse("#FFFACD"), teal.LightBg);
        Assert.Equal(teal, Palettes.Preset("no-such-palette"));
    }

    [Fact]
    public void Contrast_matches_WCAG_reference_values()
    {
        Assert.Equal(21, Rgb.Black.Contrast(Rgb.White), 2);
        Assert.Equal(1, Rgb.White.Contrast(Rgb.White), 2);
        Assert.Equal(4.54, Rgb.Parse("#767676").Contrast(Rgb.White), 2);
    }

    private static uint[] Picture(params (uint Color, int Count)[] parts) =>
        parts.SelectMany(p => Enumerable.Repeat(p.Color, p.Count)).ToArray();

    [Fact]
    public void Dominant_colour_prefers_colour_over_a_bigger_grey_area()
    {
        // 70% grey road, 30% blue sky: the accent should be blue.
        var c = Palettes.Dominant(Picture((0xFF808080, 7000), (0xFF2A6FD6, 3000)), Rgb.Black);
        var (h, _, _) = c.Hsv;
        Assert.InRange(h, 200, 230);
    }

    [Fact]
    public void Dominant_colour_falls_back_for_a_grey_picture()
    {
        var fallback = Rgb.Parse("#3D8D7A");
        Assert.Equal(fallback, Palettes.Dominant(Picture((0xFF202020, 5000), (0xFFE0E0E0, 5000)), fallback));
    }
}

public class SettingsRangeTests
{
    [Fact]
    public void Out_of_range_values_are_brought_back()
    {
        var s = new Settings { WheelRadius = 9999, MotionMs = -5, Quality = 7, MaxParallel = 500, Palette = "nope" }.Normalized();
        Assert.Equal(Settings.MaxWheelRadius, s.WheelRadius);
        Assert.Equal(Settings.MinMotionMs, s.MotionMs);
        Assert.Equal(40, s.Quality);
        Assert.Equal(32, s.MaxParallel);
        Assert.Equal(Palettes.DefaultId, s.Palette);
        Assert.Equal(Settings.DefaultWheelRadius, new Settings { WheelRadius = double.NaN }.Normalized().WheelRadius);
    }

    [Fact]
    public void Defaults_match_the_documented_ones()
    {
        var s = new Settings();
        Assert.Equal(150, s.WheelRadius);
        Assert.Equal(160, s.MotionMs);
        Assert.Equal("teal", s.Palette);
        Assert.True(s.WheelEnabled);
        Assert.False(s.ShiftDragEnabled);
        Assert.True(s.Glass);
    }

    [Theory]
    [InlineData("accent")]
    [InlineData("wallpaper")]
    [InlineData("plum")]
    public void Known_palettes_are_kept(string id) => Assert.Equal(id, new Settings { Palette = id }.Normalized().Palette);
}

/// <summary>House style for everything in the repository: no em dashes.</summary>
public class RepoStyleTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "convi.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("convi.sln not found");
    }

    [Fact]
    public void No_em_dashes_anywhere()
    {
        var root = Root();
        string[] skip = ["\\bin\\", "\\obj\\", "\\.git\\", "\\.tmp\\", "\\.dotnet\\", "\\.tools\\", "\\.nuget\\", "\\publish\\"];
        string[] kinds = [".cs", ".xaml", ".md", ".yml", ".ps1", ".c", ".iss", ".xml", ".csproj", ".cff", ".json", ".def"];
        var hits = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(f => kinds.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .Where(f => !skip.Any(s => f.Contains(s, StringComparison.OrdinalIgnoreCase)))
            .Where(f => File.ReadAllText(f).Contains((char)0x2014))
            .Select(f => Path.GetRelativePath(root, f))
            .ToList();
        Assert.True(hits.Count == 0, "Em dashes in: " + string.Join(", ", hits));
    }
}
