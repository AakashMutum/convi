namespace Convi.Core;

/// <summary>
/// Picks output names that never overwrite an existing file, and commits
/// finished outputs atomically: engines write to a temp file in the same
/// folder, which is renamed into place only once it is complete.
/// </summary>
public static class OutputPaths
{
    public const string TempSuffix = ".convi-part";

    /// <summary>
    /// "photo.png" if free, otherwise "photo (2).png", "photo (3).png" and so on.
    /// </summary>
    public static string Free(string folder, string baseName, string extension)
    {
        if (!extension.StartsWith('.')) extension = "." + extension;
        var candidate = Path.Combine(folder, baseName + extension);
        for (var n = 2; Exists(candidate); n++)
            candidate = Path.Combine(folder, $"{baseName} ({n}){extension}");
        return candidate;
    }

    /// <summary>Output path for one input converted to <paramref name="extension"/>.</summary>
    /// <summary>A file name typed by a person, made safe: no path, no characters Windows refuses.</summary>
    public static string Clean(string name)
    {
        name = Path.GetFileName(name.Trim());
        if (name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        var bad = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim(' ', '.');
        return clean.Length == 0 ? "merged" : clean;
    }

    public static string ForInput(string input, string extension, string? outputFolder = null, string? suffix = null)
    {
        var folder = string.IsNullOrEmpty(outputFolder) ? Path.GetDirectoryName(Path.GetFullPath(input))! : outputFolder;
        var name = Path.GetFileNameWithoutExtension(input) + (suffix ?? "");
        return Free(folder, name, extension);
    }

    /// <summary>A temp path next to <paramref name="finalPath"/> with the same extension, so engines that pick a format by extension still work.</summary>
    public static string TempFor(string finalPath)
    {
        var dir = Path.GetDirectoryName(finalPath)!;
        var ext = Path.GetExtension(finalPath);
        return Path.Combine(dir, $".{Path.GetFileNameWithoutExtension(finalPath)}.{Guid.NewGuid():N}{TempSuffix}{ext}");
    }

    /// <summary>
    /// Moves a finished temp file to its final name. If the name was taken in
    /// the meantime the next free name is used. Returns the path actually used.
    /// </summary>
    public static string Commit(string tempPath, string desiredPath)
    {
        var folder = Path.GetDirectoryName(desiredPath)!;
        var baseName = Path.GetFileNameWithoutExtension(desiredPath);
        var ext = Path.GetExtension(desiredPath);
        var target = desiredPath;
        for (var attempt = 0; attempt < 50; attempt++)
        {
            try
            {
                File.Move(tempPath, target, overwrite: false);
                return target;
            }
            catch (IOException) when (Exists(target))
            {
                target = Free(folder, baseName, ext);
            }
        }
        throw new IOException($"Could not find a free name for {desiredPath}.");
    }

    public static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* best effort */ }
    }

    private static bool Exists(string p) => File.Exists(p) || Directory.Exists(p);
}
