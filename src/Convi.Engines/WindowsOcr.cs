using System.Runtime.InteropServices.WindowsRuntime;
using SkiaSharp;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Convi.Engines;

/// <summary>
/// The text recognition built into Windows 10 and 11 (Windows.Media.Ocr). It runs on the PC,
/// uses the languages installed in Windows, and needs nothing downloaded by convi.
/// </summary>
internal static class WindowsOcr
{
    private static readonly Lazy<OcrEngine?> Engine = new(Create);

    /// <summary>True when Windows has a text recognition language installed.</summary>
    public static bool Available => Engine.Value is not null;

    /// <summary>The recognition language, for messages (for example "English (United States)").</summary>
    public static string? Language => Engine.Value?.RecognizerLanguage.DisplayName;

    private static OcrEngine? Create()
    {
        try
        {
            return OcrEngine.TryCreateFromUserProfileLanguages()
                   ?? OcrEngine.AvailableRecognizerLanguages.Select(l => OcrEngine.TryCreateFromLanguage(new Language(l.LanguageTag))).FirstOrDefault(e => e is not null);
        }
        catch (Exception) when (OperatingSystem.IsWindows())
        {
            return null;
        }
    }

    /// <summary>
    /// Words found in <paramref name="page"/>, with boxes in PDF points
    /// (<paramref name="pointsPerPixel"/> converts). Null when Windows has no recognizer.
    /// </summary>
    public static List<LLine>? Read(SKBitmap page, double pointsPerPixel)
    {
        var engine = Engine.Value;
        if (engine is null) return null;

        var scale = 1.0;
        var max = (int)OcrEngine.MaxImageDimension;
        SKBitmap? resized = null;
        if (page.Width > max || page.Height > max)
        {
            scale = Math.Min((double)max / page.Width, (double)max / page.Height);
            resized = page.Resize(new SKImageInfo((int)(page.Width * scale), (int)(page.Height * scale)), new SKSamplingOptions(SKFilterMode.Linear));
        }
        var source = resized ?? page;
        try
        {
            using var bgra = new SKBitmap(new SKImageInfo(source.Width, source.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
            source.CopyTo(bgra, SKColorType.Bgra8888);
            var bytes = bgra.Bytes;
            using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(bytes.AsBuffer(), BitmapPixelFormat.Bgra8, bgra.Width, bgra.Height, BitmapAlphaMode.Premultiplied);
            var result = engine.RecognizeAsync(bitmap).AsTask().GetAwaiter().GetResult();

            var k = pointsPerPixel / scale;
            var lines = new List<LLine>();
            foreach (var line in result.Lines)
            {
                if (line.Words.Count == 0) continue;
                // One size for the whole line: the tallest word box (capital to descender) is about the font size.
                var height = line.Words.Max(w => w.BoundingRect.Height) * k;
                var size = Math.Round(height * 1.1 * 2) / 2;
                lines.Add(new LLine(line.Words.Select(w =>
                {
                    var r = w.BoundingRect;
                    return new LWord(w.Text, new Box(r.X * k, r.Y * k, r.Width * k, r.Height * k), size, false, false);
                }).ToList()));
            }
            return lines;
        }
        finally
        {
            resized?.Dispose();
        }
    }
}
