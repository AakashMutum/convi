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
    public bool WheelEnabled { get; set; } = true;
    public bool HotkeyEnabled { get; set; } = true;
    public bool ShowToast { get; set; } = true;
    public bool UseGpu { get; set; } = true;
    public int Quality { get; set; } = 85;
    public bool KeepMetadata { get; set; }
    /// <summary>0 means pick from the CPU count.</summary>
    public int MaxParallel { get; set; }
    public bool MinimizeToTray { get; set; } = true;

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
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Json) ?? new Settings();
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
