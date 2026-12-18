using System.IO;
using System.Windows.Media.Imaging;
using Convi.Core;
using NetVips;
using Target = Convi.Core.Target;
using VImage = NetVips.Image;

namespace Convi.Engines;

/// <summary>
/// Images through libvips: streaming, multi-threaded and light on memory.
/// Formats libvips cannot read here (BMP, ICO, HEIC) are decoded with the
/// Windows Imaging Component first. BMP and ICO are written directly.
/// </summary>
public sealed class ImageEngine : IEngine
{
    static ImageEngine()
    {
        // libvips caches open files between operations; convi must never keep
        // a user's file locked after a job, so the operation cache is off.
        Cache.Max = 0;
        Cache.MaxFiles = 0;
    }

    public Task<EngineResult> RunAsync(JobRequest job, Target target, IProgress<double> progress, CancellationToken ct)
    {
        var input = job.Inputs[0];
        ct.ThrowIfCancellationRequested();
        using var image = Load(input);
        progress.Report(0.3);

        var o = job.Options;
        string output = target.Id switch
        {
            "img.png" or "img.jpg" or "img.webp" or "img.avif" or "img.gif" or "img.tiff" or "img.jxl" or "img.bmp" or "img.ico" =>
                Out.Write(Out.For(job, input, target.OutputExtension!), tmp => Save(image, tmp, o.Quality, o.KeepMetadata)),
            "img.pdf" =>
                Out.Write(Out.For(job, input, ".pdf"), tmp => PdfEngine.ImagesToPdf([image], tmp)),
            "tool.compress-1mb" => Compress(job, input, image, 1_000_000),
            "tool.compress-500kb" => Compress(job, input, image, 500_000),
            "tool.resize-50" => SameFormat(job, input, target, image.Resize(0.5, kernel: Enums.Kernel.Lanczos3)),
            "tool.resize-1920" => SameFormat(job, input, target, FitInside(image, 1920)),
            "tool.rotate-90" => SameFormat(job, input, target, image.Rot90()),
            "tool.strip" => SameFormat(job, input, target, image, forceStrip: true),
            _ => throw new ConviException($"The image engine cannot run {target.Id}."),
        };
        progress.Report(1);
        return Task.FromResult(new EngineResult([output], "libvips"));
    }

    /// <summary>True when this libvips build can write the given extension.</summary>
    public static bool CanWrite(string extension)
    {
        try
        {
            return extension switch
            {
                ".bmp" or ".ico" => true,
                _ => NetVips.NetVips.TypeFind("VipsOperation", SaverFor(extension)) != 0,
            };
        }
        catch (VipsException)
        {
            return false;
        }
    }

    private static string SaverFor(string extension) => extension switch
    {
        ".jpg" or ".jpeg" => "jpegsave",
        ".png" => "pngsave",
        ".webp" => "webpsave",
        ".avif" or ".heic" or ".heif" => "heifsave",
        ".gif" => "gifsave",
        ".tif" or ".tiff" => "tiffsave",
        ".jxl" => "jxlsave",
        _ => "unknownsave",
    };

    public static VImage Load(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        VImage image;
        if (ext is ".bmp" or ".dib" or ".ico")
        {
            image = LoadWithWic(path);
        }
        else if (ext == ".svg")
        {
            // Render SVGs at 2x so small icons do not come out blurry.
            image = VImage.Svgload(path, scale: 2.0);
        }
        else
        {
            try
            {
                image = VImage.NewFromFile(path, memory: false, access: Enums.Access.Random);
            }
            catch (VipsException) when (ext is ".heic" or ".heif" or ".tif" or ".tiff" or ".gif" or ".jpg" or ".jpeg" or ".png")
            {
                image = LoadWithWic(path);
            }
            catch (VipsException ex)
            {
                throw new ConviException($"Could not read {Path.GetFileName(path)}: {FirstLine(ex.Message)}");
            }
        }

        // Respect the camera's orientation flag, then drop it.
        var rotated = image.Autorot();
        if (!ReferenceEquals(rotated, image)) image.Dispose();
        return rotated;
    }

    private static VImage LoadWithWic(string path)
    {
        try
        {
            BitmapSource frame;
            using (var fs = File.OpenRead(path))
            {
                var decoder = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                // ICO files hold several sizes; take the largest.
                frame = decoder.Frames.OrderByDescending(f => f.PixelWidth * f.PixelHeight).First();
            }
            var bgra = new FormatConvertedBitmap(frame, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4;
            var pixels = new byte[stride * h];
            bgra.CopyPixels(pixels, stride, 0);
            // BGRA to RGBA
            for (var i = 0; i < pixels.Length; i += 4)
                (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
            var img = VImage.NewFromMemory(pixels, w, h, 4, Enums.BandFormat.Uchar);
            return img.Copy(interpretation: Enums.Interpretation.Srgb);
        }
        catch (Exception ex) when (ex is not ConviException)
        {
            var hint = Path.GetExtension(path).ToLowerInvariant() is ".heic" or ".heif"
                ? " HEIC needs the free HEIF and HEVC Video Extensions from the Microsoft Store."
                : "";
            throw new ConviException($"Could not read {Path.GetFileName(path)}.{hint}");
        }
    }

    /// <summary>Writes <paramref name="image"/> in the format given by the extension of <paramref name="path"/>.</summary>
    public static void Save(VImage image, string path, int quality, bool keepMetadata)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var keep = keepMetadata ? Enums.ForeignKeep.All : Enums.ForeignKeep.Icc;

        switch (ext)
        {
            case ".jpg" or ".jpeg":
                using (var flat = Flatten(image))
                    flat.Jpegsave(path, q: quality, keep: keep, optimizeCoding: true, interlace: true);
                break;
            case ".png":
                image.Pngsave(path, compression: 6, keep: keep);
                break;
            case ".webp":
                image.Webpsave(path, q: quality, effort: 4, keep: keep);
                break;
            case ".avif":
                // Effort 2 keeps AVIF fast; the size gain from higher effort is small.
                image.Heifsave(path, q: Math.Max(30, quality - 25), compression: Enums.ForeignHeifCompression.Av1, effort: 2, keep: keep);
                break;
            case ".gif":
                image.Gifsave(path, keep: keep);
                break;
            case ".tif" or ".tiff":
                image.Tiffsave(path, compression: Enums.ForeignTiffCompression.Deflate, keep: keep);
                break;
            case ".jxl":
                image.Jxlsave(path, q: quality, effort: 5, keep: keep);
                break;
            case ".bmp":
                BitmapWriter.WriteBmp(image, path);
                break;
            case ".ico":
                BitmapWriter.WriteIco(image, path);
                break;
            default:
                throw new ConviException($"Cannot write {ext} images.");
        }
    }

    /// <summary>JPEG has no transparency: put transparent pixels on white.</summary>
    public static VImage Flatten(VImage image)
    {
        var srgb = image.Interpretation == Enums.Interpretation.Srgb || image.Bands < 3 ? image : image.Colourspace(Enums.Interpretation.Srgb);
        if (!srgb.HasAlpha()) return srgb.Copy();
        return srgb.Flatten(background: [255.0, 255.0, 255.0]);
    }

    private static VImage FitInside(VImage image, int edge)
    {
        var longest = Math.Max(image.Width, image.Height);
        return longest <= edge ? image.Copy() : image.Resize((double)edge / longest, kernel: Enums.Kernel.Lanczos3);
    }

    private static string SameFormat(JobRequest job, string input, Target target, VImage result, bool forceStrip = false)
    {
        using (result)
        {
            var ext = WritableExtension(input);
            var keep = !forceStrip && job.Options.KeepMetadata;
            return Out.Write(Out.For(job, input, ext, Out.Suffix(target.Id)), tmp => Save(result, tmp, job.Options.Quality, keep));
        }
    }

    /// <summary>The input's own extension if convi can write it, otherwise PNG.</summary>
    private static string WritableExtension(string input)
    {
        var ext = Path.GetExtension(input).ToLowerInvariant();
        if (ext is ".jpeg" or ".jpe" or ".jfif") return ".jpg";
        if (ext is ".heic" or ".heif" or ".dib") return ".jpg";
        return CanWrite(ext) ? ext : ".png";
    }

    /// <summary>
    /// Finds the best quality that fits under <paramref name="maxBytes"/> with a
    /// binary search on the encoder quality, and scales down only if even low
    /// quality is too big. JPEG and WebP keep their format, PNG with
    /// transparency becomes WebP, everything else becomes JPEG.
    /// </summary>
    private string Compress(JobRequest job, string input, VImage image, long maxBytes)
    {
        var inExt = Path.GetExtension(input).ToLowerInvariant();
        var ext = inExt switch
        {
            ".webp" => ".webp",
            ".jpg" or ".jpeg" or ".jfif" or ".jpe" => ".jpg",
            _ => image.HasAlpha() ? ".webp" : ".jpg",
        };

        if (new FileInfo(input).Length <= maxBytes && Path.GetExtension(input).Equals(ext, StringComparison.OrdinalIgnoreCase))
        {
            // Already small enough: still write a stripped copy so the user gets a result.
            return Out.Write(Out.For(job, input, ext, Out.Suffix(job.TargetId)), tmp => File.Copy(input, tmp, overwrite: true));
        }

        var keep = job.Options.KeepMetadata ? Enums.ForeignKeep.All : Enums.ForeignKeep.None;
        var current = image.Copy();
        try
        {
            for (var round = 0; round < 6; round++)
            {
                byte[]? best = null;
                int lo = 35, hi = 92;
                while (lo <= hi)
                {
                    var q = (lo + hi) / 2;
                    var buf = Encode(current, ext, q, keep);
                    if (buf.Length <= maxBytes) { best = buf; lo = q + 1; }
                    else hi = q - 1;
                }

                if (best is not null)
                    return Out.Write(Out.For(job, input, ext, Out.Suffix(job.TargetId)), tmp => File.WriteAllBytes(tmp, best));

                // Still too big at the lowest quality: shrink and try again.
                var low = Encode(current, ext, 35, keep).Length;
                var scale = Math.Clamp(Math.Sqrt((double)maxBytes / low) * 0.92, 0.3, 0.9);
                var smaller = current.Resize(scale, kernel: Enums.Kernel.Lanczos3);
                current.Dispose();
                current = smaller;
            }
        }
        finally
        {
            current.Dispose();
        }
        throw new ConviException($"Could not get {Path.GetFileName(input)} under {Sizes.Format(maxBytes)}.");
    }

    private static byte[] Encode(VImage image, string ext, int q, Enums.ForeignKeep keep)
    {
        if (ext == ".webp") return image.WebpsaveBuffer(q: q, effort: 4, keep: keep);
        using var flat = Flatten(image);
        return flat.JpegsaveBuffer(q: q, keep: keep, optimizeCoding: true, interlace: true);
    }

    private static string FirstLine(string s) => s.Split('\n', 2)[0].Trim();
}
