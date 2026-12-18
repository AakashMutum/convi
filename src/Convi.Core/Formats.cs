namespace Convi.Core;

/// <summary>Broad family a file belongs to. Targets are offered per family.</summary>
public enum FileKind
{
    Unknown,
    Image,
    Vector,
    Pdf,
    Document,
    Markup,
    Video,
    Audio,
}

public sealed record FormatInfo(string Id, string Display, FileKind Kind, params string[] Extensions);

/// <summary>Every input format convi recognises, keyed by file extension.</summary>
public static class Formats
{
    public static readonly IReadOnlyList<FormatInfo> All =
    [
        new("jpg", "JPEG", FileKind.Image, ".jpg", ".jpeg", ".jpe", ".jfif"),
        new("png", "PNG", FileKind.Image, ".png"),
        new("webp", "WebP", FileKind.Image, ".webp"),
        new("avif", "AVIF", FileKind.Image, ".avif"),
        new("heic", "HEIC", FileKind.Image, ".heic", ".heif"),
        new("tiff", "TIFF", FileKind.Image, ".tif", ".tiff"),
        new("bmp", "BMP", FileKind.Image, ".bmp", ".dib"),
        new("gif", "GIF", FileKind.Image, ".gif"),
        new("ico", "ICO", FileKind.Image, ".ico"),
        new("jxl", "JPEG XL", FileKind.Image, ".jxl"),
        new("svg", "SVG", FileKind.Vector, ".svg"),
        new("pdf", "PDF", FileKind.Pdf, ".pdf"),
        new("docx", "Word", FileKind.Document, ".docx", ".doc", ".odt", ".rtf"),
        new("xlsx", "Excel", FileKind.Document, ".xlsx", ".xls", ".ods"),
        new("pptx", "PowerPoint", FileKind.Document, ".pptx", ".ppt", ".odp"),
        new("md", "Markdown", FileKind.Markup, ".md", ".markdown"),
        new("html", "HTML", FileKind.Markup, ".html", ".htm"),
        new("txt", "Text", FileKind.Markup, ".txt"),
        new("mp4", "MP4", FileKind.Video, ".mp4", ".m4v"),
        new("mkv", "MKV", FileKind.Video, ".mkv"),
        new("webm", "WebM", FileKind.Video, ".webm"),
        new("mov", "MOV", FileKind.Video, ".mov"),
        new("avi", "AVI", FileKind.Video, ".avi"),
        new("wmv", "WMV", FileKind.Video, ".wmv"),
        new("flv", "FLV", FileKind.Video, ".flv"),
        new("ts", "MPEG-TS", FileKind.Video, ".ts", ".mts", ".m2ts"),
        new("mp3", "MP3", FileKind.Audio, ".mp3"),
        new("m4a", "M4A", FileKind.Audio, ".m4a", ".aac"),
        new("wav", "WAV", FileKind.Audio, ".wav"),
        new("flac", "FLAC", FileKind.Audio, ".flac"),
        new("ogg", "OGG", FileKind.Audio, ".ogg", ".oga"),
        new("opus", "Opus", FileKind.Audio, ".opus"),
        new("wma", "WMA", FileKind.Audio, ".wma"),
    ];

    private static readonly Dictionary<string, FormatInfo> ByExtension = All
        .SelectMany(f => f.Extensions.Select(e => (e, f)))
        .ToDictionary(p => p.e, p => p.f, StringComparer.OrdinalIgnoreCase);

    public static FormatInfo? Detect(string path)
    {
        var ext = Path.GetExtension(path);
        return ext.Length > 0 && ByExtension.TryGetValue(ext, out var f) ? f : null;
    }

    public static FileKind KindOf(string path) => Detect(path)?.Kind ?? FileKind.Unknown;
}
