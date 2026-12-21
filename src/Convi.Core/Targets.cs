namespace Convi.Core;

/// <summary>Wheel mode. Shift cycles through them in order.</summary>
public enum TargetMode
{
    Convert,
    Tools,
    Actions,
}

/// <summary>Which engine runs a target inside the worker.</summary>
public enum EngineKind
{
    Image,
    Pdf,
    Document,
    Media,
    Action,
}

/// <summary>What convi asks before it runs a target.</summary>
public enum TargetPrompt
{
    None,
    /// <summary>The merge and organize screen: order, rotate and remove pages first.</summary>
    Studio,
    /// <summary>A new password, typed twice.</summary>
    NewPassword,
    /// <summary>The file's current password.</summary>
    Password,
    /// <summary>A line of text, such as a watermark.</summary>
    Text,
    /// <summary>The files are checked first; convi warns only if they may not convert cleanly.</summary>
    Check,
}

/// <summary>
/// One thing convi can do with a set of files: a conversion, a tool or an action.
/// </summary>
/// <param name="Id">Stable id, used in presets, the CLI and the worker protocol.</param>
/// <param name="Label">Short label for the wheel slice.</param>
/// <param name="Description">One line shown in the main window and tooltips.</param>
/// <param name="OutputExtension">Extension of the result, or null when the result keeps the input's extension.</param>
/// <param name="Combines">True when all inputs produce a single output (merge, zip).</param>
/// <param name="Prompt">What to ask before running.</param>
/// <param name="MinFiles">Shown only for at least this many files.</param>
/// <param name="MaxFiles">Shown only for at most this many files.</param>
/// <param name="Hidden">Kept for the command line and internal use, never offered in the wheel or window.</param>
public sealed record Target(
    string Id,
    string Label,
    string Description,
    TargetMode Mode,
    EngineKind Engine,
    FileKind[] Accepts,
    string? OutputExtension,
    bool Combines = false,
    TargetPrompt Prompt = TargetPrompt.None,
    int MinFiles = 1,
    int MaxFiles = int.MaxValue,
    bool Hidden = false)
{
    public bool AcceptsKind(FileKind kind) => Accepts.Contains(kind);
}

public static class TargetCatalog
{
    private static readonly FileKind[] Raster = [FileKind.Image, FileKind.Vector];
    private static readonly FileKind[] Img = [FileKind.Image];
    private static readonly FileKind[] Pdf = [FileKind.Pdf];
    /// <summary>Everything that can become pages of a PDF.</summary>
    private static readonly FileKind[] Pageable = [FileKind.Pdf, FileKind.Image, FileKind.Vector, FileKind.Document, FileKind.Markup];
    private static readonly FileKind[] Vid = [FileKind.Video];
    private static readonly FileKind[] AudioIn = [FileKind.Video, FileKind.Audio];
    private static readonly FileKind[] Aud = [FileKind.Audio];
    private static readonly FileKind[] Any =
        [FileKind.Image, FileKind.Vector, FileKind.Pdf, FileKind.Document, FileKind.Markup, FileKind.Video, FileKind.Audio, FileKind.Unknown];

    /// <summary>All targets, in wheel order (most used first within each family).</summary>
    public static readonly IReadOnlyList<Target> All =
    [
        // Images and SVG
        new("img.png", "PNG", "Lossless PNG", TargetMode.Convert, EngineKind.Image, Raster, ".png"),
        new("img.jpg", "JPG", "JPEG, small and universal", TargetMode.Convert, EngineKind.Image, Raster, ".jpg"),
        new("img.webp", "WebP", "Modern web image", TargetMode.Convert, EngineKind.Image, Raster, ".webp"),
        new("img.avif", "AVIF", "Smallest modern image", TargetMode.Convert, EngineKind.Image, Raster, ".avif"),
        new("img.pdf", "PDF", "One PDF per image", TargetMode.Convert, EngineKind.Image, Raster, ".pdf"),
        new("img.ico", "ICO", "Windows icon, 16 to 256 px", TargetMode.Convert, EngineKind.Image, Raster, ".ico"),
        new("img.gif", "GIF", "GIF image", TargetMode.Convert, EngineKind.Image, Raster, ".gif"),
        new("img.tiff", "TIFF", "TIFF for print and archives", TargetMode.Convert, EngineKind.Image, Raster, ".tif"),
        new("img.bmp", "BMP", "Uncompressed bitmap", TargetMode.Convert, EngineKind.Image, Raster, ".bmp"),
        new("img.jxl", "JXL", "JPEG XL", TargetMode.Convert, EngineKind.Image, Raster, ".jxl"),

        // PDF
        new("pdf.png", "PNG", "Each page as a PNG", TargetMode.Convert, EngineKind.Pdf, Pdf, ".png"),
        new("pdf.jpg", "JPG", "Each page as a JPEG", TargetMode.Convert, EngineKind.Pdf, Pdf, ".jpg"),
        new("pdf.txt", "TXT", "Extract the text", TargetMode.Convert, EngineKind.Pdf, Pdf, ".txt"),
        new("pdf.docx", "Word", "Editable Word document", TargetMode.Convert, EngineKind.Pdf, Pdf, ".docx", Prompt: TargetPrompt.Check),
        new("pdf.xlsx", "Excel", "Tables into an Excel workbook", TargetMode.Convert, EngineKind.Pdf, Pdf, ".xlsx", Prompt: TargetPrompt.Check),
        new("pdf.pptx", "PowerPoint", "One editable slide per page", TargetMode.Convert, EngineKind.Pdf, Pdf, ".pptx", Prompt: TargetPrompt.Check),

        // Office and markup
        new("doc.pdf", "PDF", "Office file to PDF", TargetMode.Convert, EngineKind.Document, [FileKind.Document], ".pdf"),
        new("md.html", "HTML", "Markdown to a web page", TargetMode.Convert, EngineKind.Document, [FileKind.Markup], ".html"),
        new("md.pdf", "PDF", "Markdown, HTML or text to PDF", TargetMode.Convert, EngineKind.Document, [FileKind.Markup], ".pdf"),

        // Video
        new("vid.mp4", "MP4", "H.264 MP4, plays everywhere", TargetMode.Convert, EngineKind.Media, Vid, ".mp4"),
        new("vid.webm", "WebM", "VP9 WebM for the web", TargetMode.Convert, EngineKind.Media, Vid, ".webm"),
        new("vid.mkv", "MKV", "Matroska, keeps every stream", TargetMode.Convert, EngineKind.Media, Vid, ".mkv"),
        new("vid.mov", "MOV", "QuickTime MOV", TargetMode.Convert, EngineKind.Media, Vid, ".mov"),
        new("vid.hevc", "HEVC", "H.265 MP4, half the size", TargetMode.Convert, EngineKind.Media, Vid, ".mp4"),
        new("vid.gif", "GIF", "Animated GIF", TargetMode.Convert, EngineKind.Media, Vid, ".gif"),

        // Audio (video inputs extract their sound track)
        new("aud.mp3", "MP3", "MP3, high quality VBR", TargetMode.Convert, EngineKind.Media, AudioIn, ".mp3"),
        new("aud.m4a", "M4A", "AAC in M4A", TargetMode.Convert, EngineKind.Media, AudioIn, ".m4a"),
        new("aud.wav", "WAV", "Uncompressed WAV", TargetMode.Convert, EngineKind.Media, AudioIn, ".wav"),
        new("aud.flac", "FLAC", "Lossless FLAC", TargetMode.Convert, EngineKind.Media, AudioIn, ".flac"),
        new("aud.opus", "Opus", "Opus, best at low bitrates", TargetMode.Convert, EngineKind.Media, AudioIn, ".opus"),
        new("aud.ogg", "OGG", "Ogg Vorbis", TargetMode.Convert, EngineKind.Media, AudioIn, ".ogg"),

        // Tools
        new("tool.compress-1mb", "< 1 MB", "Each image under 1 MB", TargetMode.Tools, EngineKind.Image, Img, null),
        new("tool.compress-500kb", "< 500 KB", "Each image under 500 KB", TargetMode.Tools, EngineKind.Image, Img, null),
        new("tool.resize-50", "50%", "Half the width and height", TargetMode.Tools, EngineKind.Image, Img, null),
        new("tool.resize-1920", "1920 px", "Fit inside 1920 px", TargetMode.Tools, EngineKind.Image, Img, null),
        new("tool.rotate-90", "Rotate", "Rotate 90 degrees clockwise", TargetMode.Tools, EngineKind.Image, Img, null),
        new("tool.strip", "Strip", "Remove EXIF and GPS data", TargetMode.Tools, EngineKind.Image, Img, null),
        new("tool.merge", "Merge", "Put files in order and merge into one PDF", TargetMode.Tools, EngineKind.Pdf, Pageable, ".pdf", Combines: true, Prompt: TargetPrompt.Studio, MinFiles: 2),
        new("tool.pdf-organize", "Organize", "Reorder, rotate, delete or pick out pages", TargetMode.Tools, EngineKind.Pdf, Pdf, ".pdf", Combines: true, Prompt: TargetPrompt.Studio, MaxFiles: 1),
        new("tool.pdf-compress", "Compress", "Smaller PDF, same pages", TargetMode.Tools, EngineKind.Pdf, Pdf, null),
        new("tool.pdf-split", "Split", "One PDF per page", TargetMode.Tools, EngineKind.Pdf, Pdf, ".pdf"),
        new("tool.pdf-rotate", "Rotate", "Rotate every page 90 degrees", TargetMode.Tools, EngineKind.Pdf, Pdf, ".pdf"),
        new("tool.pdf-protect", "Protect", "Lock with a password (AES-256)", TargetMode.Tools, EngineKind.Pdf, Pdf, null, Prompt: TargetPrompt.NewPassword),
        new("tool.pdf-unlock", "Unlock", "Remove the password", TargetMode.Tools, EngineKind.Pdf, Pdf, null, Prompt: TargetPrompt.Password),
        new("tool.pdf-watermark", "Watermark", "Stamp text across every page", TargetMode.Tools, EngineKind.Pdf, Pdf, null, Prompt: TargetPrompt.Text),
        new("tool.pdf-numbers", "Numbers", "Add page numbers", TargetMode.Tools, EngineKind.Pdf, Pdf, null),
        new("tool.pdf-images", "Images", "Save the pictures inside", TargetMode.Tools, EngineKind.Pdf, Pdf, null),
        new("tool.images-pdf", "1 PDF", "All images into one PDF", TargetMode.Tools, EngineKind.Pdf, Raster, ".pdf", Combines: true, Hidden: true),
        new("tool.pdf-merge", "Merge", "Merge PDFs into one, in the given order", TargetMode.Tools, EngineKind.Pdf, Pdf, ".pdf", Combines: true, Hidden: true),
        new("internal.pdf-check", "Check", "Reasons a PDF may not convert cleanly", TargetMode.Tools, EngineKind.Pdf, Pdf, null, Combines: true, Hidden: true),
        new("internal.pages", "Pages", "Page previews for the merge screen", TargetMode.Tools, EngineKind.Pdf, Pageable, null, Hidden: true),
        new("tool.video-25mb", "< 25 MB", "Compress to under 25 MB", TargetMode.Tools, EngineKind.Media, Vid, ".mp4"),
        new("tool.video-10mb", "< 10 MB", "Compress to under 10 MB", TargetMode.Tools, EngineKind.Media, Vid, ".mp4"),
        new("tool.video-720p", "720p", "Scale down to 720p", TargetMode.Tools, EngineKind.Media, Vid, ".mp4"),
        new("tool.video-mute", "Mute", "Remove the sound track", TargetMode.Tools, EngineKind.Media, Vid, null),
        new("tool.audio-normalize", "Loudness", "Normalize loudness (EBU R128)", TargetMode.Tools, EngineKind.Media, Aud, null),

        // Actions
        new("act.copy-path", "Copy path", "Copy the full paths", TargetMode.Actions, EngineKind.Action, Any, null, Combines: true),
        new("act.zip", "Zip", "Zip everything together", TargetMode.Actions, EngineKind.Action, Any, ".zip", Combines: true),
        new("act.copy-name", "Copy name", "Copy the file names", TargetMode.Actions, EngineKind.Action, Any, null, Combines: true),
    ];

    private static readonly Dictionary<string, Target> ById = All.ToDictionary(t => t.Id);

    public static Target? Find(string id) => ById.GetValueOrDefault(id);

    public static Target Get(string id) =>
        ById.TryGetValue(id, out var t) ? t : throw new ArgumentException($"Unknown target '{id}'.", nameof(id));

    /// <summary>
    /// Targets that fit every one of <paramref name="paths"/> in the given mode.
    /// A conversion to the format a file already has is hidden when all files share it.
    /// </summary>
    public static IReadOnlyList<Target> For(IReadOnlyCollection<string> paths, TargetMode mode, Func<Target, bool>? isAvailable = null)
    {
        if (paths.Count == 0) return [];
        var formats = paths.Select(Formats.Detect).ToList();
        var kinds = formats.Select(f => f?.Kind ?? FileKind.Unknown).ToHashSet();

        return All
            .Where(t => t.Mode == mode && !t.Hidden)
            .Where(t => paths.Count >= t.MinFiles && paths.Count <= t.MaxFiles)
            .Where(t => kinds.All(t.AcceptsKind))
            .Where(t => !IsNoOp(t, formats))
            .Where(t => isAvailable?.Invoke(t) ?? true)
            .ToList();
    }

    private static bool IsNoOp(Target t, List<FormatInfo?> formats)
    {
        if (t.Mode != TargetMode.Convert || t.OutputExtension is null || t.Id == "vid.hevc") return false;
        return formats.All(f => f is not null && f.Extensions.Contains(t.OutputExtension, StringComparer.OrdinalIgnoreCase));
    }
}
