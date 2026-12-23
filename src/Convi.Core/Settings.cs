using System.Text.Json;

namespace Convi.Core;

public enum ThemeChoice
{
    System,
    Light,
    Dark,
}

/// <summary>User settings, stored as JSON in %APPDATA%\convi\settings.json.</summary>
public sealed class Settings
{
    public int SchemaVersion { get; set; } = 1;
    public ThemeChoice Theme { get; set; } = ThemeChoice.System;
    /// <summary>Empty means "next to the original file".</summary>
    public string OutputFolder { get; set; } = "";
    /// <summary>Colour scheme: a preset id, "accent" (Windows accent colour) or "wallpaper".</summary>
    public string Palette { get; set; } = Palettes.DefaultId;
    /// <summary>Translucent window backgrounds (Mica on Windows 11).</summary>
    public bool Glass { get; set; } = true;

    // Ways to open the wheel. Each one can be switched on or off on its own.
    /// <summary>Start dragging files, then tap Shift.</summary>
    public bool WheelEnabled { get; set; } = true;
    /// <summary>Hold Shift, then start dragging files: the wheel opens as soon as the drag starts.</summary>
    public bool ShiftDragEnabled { get; set; }
    /// <summary>Ctrl+Alt+Space for the files selected in Explorer.</summary>
    public bool HotkeyEnabled { get; set; } = true;

    /// <summary>Outer radius of the wheel in pixels at 100% scaling.</summary>
    public double WheelRadius { get; set; } = DefaultWheelRadius;
    /// <summary>How long the wheel and hover animations take, in milliseconds. 0 means instant.</summary>
    public int MotionMs { get; set; } = DefaultMotionMs;

    public const double MinWheelRadius = 110, MaxWheelRadius = 220, DefaultWheelRadius = 150;
    public const int MinMotionMs = 0, MaxMotionMs = 400, DefaultMotionMs = 160;
    public bool ShowToast { get; set; } = true;
    public bool UseGpu { get; set; } = true;
    public int Quality { get; set; } = 85;
    public bool KeepMetadata { get; set; }
    /// <summary>0 means pick from the CPU count.</summary>
    public int MaxParallel { get; set; }
    public bool MinimizeToTray { get; set; } = true;

    /// <summary>A version the user dismissed in the update card; it is not offered again.</summary>
    public string? DismissedUpdate { get; set; }
    /// <summary>After "Remind me later", the earliest time to offer an update again.</summary>
    public DateTimeOffset? RemindUpdateAfter { get; set; }

    public static string Folder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "convi");

    public static string FilePath => Path.Combine(Folder, "settings.json");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static Settings Load(string? path = null)
    {
        path ??= FilePath;
        try
        {
            if (File.Exists(path))
                return (JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Json) ?? new Settings()).Normalized();
        }
        catch (JsonException)
        {
            // A broken file falls back to defaults instead of stopping the app.
        }
        return new Settings();
    }

    public void Save(string? path = null)
    {
        path ??= FilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Brings hand-edited or out-of-range values back into range.</summary>
    public Settings Normalized()
    {
        WheelRadius = double.IsFinite(WheelRadius) ? Math.Clamp(WheelRadius, MinWheelRadius, MaxWheelRadius) : DefaultWheelRadius;
        MotionMs = Math.Clamp(MotionMs, MinMotionMs, MaxMotionMs);
        Quality = Math.Clamp(Quality, 40, 100);
        MaxParallel = Math.Clamp(MaxParallel, 0, 32);
        if (!Palettes.IsDynamic(Palette) && Palettes.Presets.All(p => p.Id != Palette)) Palette = Palettes.DefaultId;
        return this;
    }

    public int EffectiveParallel =>
        MaxParallel > 0 ? MaxParallel : Math.Clamp(Environment.ProcessorCount / 2, 2, 6);

    public JobOptions ToJobOptions(string? ffmpegPath) => new()
    {
        Quality = Quality,
        UseGpu = UseGpu,
        KeepMetadata = KeepMetadata,
        FfmpegPath = ffmpegPath,
    };
}
