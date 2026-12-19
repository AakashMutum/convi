using System.Text.Json;
using Convi.Core;
using NetVips;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.IO;
using SkiaSharp;
using VImage = NetVips.Image;

namespace Convi.Engines;

/// <summary>The iLovePDF-style tools: merge with a plan, page previews, compress, protect, unlock, stamp, extract images.</summary>
public sealed partial class PdfEngine
{
    /// <summary>Width of the page previews in the merge screen, in pixels.</summary>
    public const int PreviewWidth = 220;

    // ---------- merge and organize ----------

    /// <summary>
    /// Builds one PDF from a page plan. Without a plan (the command line) every
    /// input is used in order: all pages of a PDF, one page per image, and Office
    /// or Markdown files converted to PDF first.
    /// </summary>
    private static async Task<string> MergePlan(JobRequest job, IProgress<double> progress, CancellationToken ct)
    {
        var first = job.Inputs[0];
        var folder = string.IsNullOrEmpty(job.OutputFolder) ? Path.GetDirectoryName(Path.GetFullPath(first))! : job.OutputFolder;
        var name = job.Param("name") is { Length: > 0 } n
            ? OutputPaths.Clean(n)
            : Path.GetFileNameWithoutExtension(first) + (job.Inputs.Length > 1 ? " merged" : " organized");
        var desired = OutputPaths.Free(folder, name, ".pdf");

        var scratch = Path.Combine(Path.GetTempPath(), $"convi-merge-{Guid.NewGuid():N}");
        var temps = new List<string>();
        var open = new Dictionary<string, PdfDocument>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var plan = job.Param("plan") is { } json
                ? JsonSerializer.Deserialize<PagePlan[]>(json, Wire.Options) ?? []
                : await DefaultPlan(job, scratch, ct);
            if (plan.Length == 0) throw new ConviException("There are no pages to merge.");

            return Out.Write(desired, tmp =>
            {
                using var output = new PdfDocument();
                for (var i = 0; i < plan.Length; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var p = plan[i];
                    PdfPage page;
                    if (p.Page < 0)
                    {
                        using var image = ImageEngine.Load(p.Path);
                        page = AddImagePage(output, image, folder, temps);
                    }
                    else
                    {
                        if (!open.TryGetValue(p.Path, out var src)) open[p.Path] = src = OpenForImport(p.Path);
                        if (p.Page >= src.PageCount) throw new ConviException($"{Path.GetFileName(p.Path)} has no page {p.Page + 1}.");
                        page = output.AddPage(src.Pages[p.Page]);
                    }
                    var turn = ((p.Rotate % 360) + 360) % 360;
                    if (turn != 0) page.Rotate = (page.Rotate + turn) % 360;
                    progress.Report((i + 1.0) / plan.Length);
                }
                output.Options.CompressContentStreams = true;
                output.Save(tmp);
            });
        }
        finally
        {
            foreach (var d in open.Values) d.Dispose();
            foreach (var t in temps) OutputPaths.TryDelete(t);
            try { if (Directory.Exists(scratch)) Directory.Delete(scratch, true); } catch (IOException) { }
        }
    }

    private static async Task<PagePlan[]> DefaultPlan(JobRequest job, string scratch, CancellationToken ct)
    {
        var plan = new List<PagePlan>();
        foreach (var input in job.Inputs)
        {
            var pdf = await AsPdfOrImage(input, scratch, job.Options, ct);
            if (pdf is null) { plan.Add(new PagePlan(input, -1)); continue; }
            using var doc = OpenForImport(pdf);
            for (var i = 0; i < doc.PageCount; i++) plan.Add(new PagePlan(pdf, i));
        }
        return plan.ToArray();
    }

    /// <summary>The PDF to take pages from: the file itself, or a conversion in <paramref name="scratch"/>. Null for an image.</summary>
    private static async Task<string?> AsPdfOrImage(string input, string scratch, JobOptions options, CancellationToken ct)
    {
        var kind = Formats.KindOf(input);
        if (kind is FileKind.Image or FileKind.Vector) return null;
        if (kind == FileKind.Pdf) return input;
        var targetId = kind switch
        {
            FileKind.Document => "doc.pdf",
            FileKind.Markup => "md.pdf",
            _ => throw new ConviException($"{Path.GetFileName(input)} cannot be turned into PDF pages."),
        };
        Directory.CreateDirectory(scratch);
        var result = await EngineHost.RunAsync(new JobRequest { Id = "pages", TargetId = targetId, Inputs = [input], OutputFolder = scratch, Options = options }, ct: ct);
        return result.Outputs[0];
    }

    /// <summary>
    /// Previews for the merge screen. Outputs: the file to take pages from
    /// (the input, or its PDF conversion), then one PNG per page.
    /// </summary>
    private static async Task<string[]> Pages(JobRequest job, IProgress<double> progress, CancellationToken ct)
    {
        var input = job.Inputs[0];
        var folder = string.IsNullOrEmpty(job.OutputFolder) ? Path.GetTempPath() : job.OutputFolder;
        Directory.CreateDirectory(folder);
        var stem = $"{Guid.NewGuid():N}"[..10];
        var pdf = await AsPdfOrImage(input, folder, job.Options, ct);

        if (pdf is null)
        {
            var thumb = Path.Combine(folder, stem + " p0.png");
            using var image = VImage.Thumbnail(input, PreviewWidth, height: PreviewWidth * 4, size: Enums.Size.Down);
            using var flat = image.HasAlpha() ? image.Flatten(background: [255, 255, 255]) : image;
            flat.Pngsave(thumb, compression: 1);
            return [input, thumb];
        }

        var bytes = await File.ReadAllBytesAsync(pdf, ct);
        int count;
        try { count = PDFtoImage.Conversion.GetPageCount(bytes); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // PDFium cannot open encrypted files without a password; PDFsharp gives the clearer message.
            using var _ = OpenForImport(pdf);
            throw new ConviException($"Could not read the pages of {Path.GetFileName(input)}: {ex.Message}");
        }
        var options = new PDFtoImage.RenderOptions(Width: PreviewWidth, WithAspectRatio: true, WithAnnotations: true, BackgroundColor: SKColors.White);
        var outputs = new List<string>(count + 1) { pdf };
        for (var i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            using var bitmap = PDFtoImage.Conversion.ToImage(bytes, page: (Index)i, options: options);
            var path = Path.Combine(folder, $"{stem} p{i}.png");
            using (var data = bitmap.Encode(SKEncodedImageFormat.Png, 60))
            using (var fs = File.Create(path))
                data.SaveTo(fs);
            outputs.Add(path);
            progress.Report((i + 1.0) / count);
        }
        return outputs.ToArray();
    }

    // ---------- compress ----------

    /// <summary>Longest side kept for pictures inside a compressed PDF. About 200 dpi on an A4 page.</summary>
    public const int CompressMaxSide = 2000;
    private const int CompressQuality = 72;

    /// <summary>
    /// Re-encodes the pictures inside a PDF (JPEG at quality 72, at most 2000 px
    /// on the long side) and compresses its page content. Text and vector
    /// drawings stay as they are. A picture is replaced only when the new one is
    /// clearly smaller, and if the whole file does not get smaller the result is
    /// a copy, never a bigger file.
    /// </summary>
    private static string Compress(JobRequest job, IProgress<double> progress, CancellationToken ct)
    {
        var input = job.Inputs[0];
        return Out.Write(Out.For(job, input, ".pdf", Out.Suffix("tool.pdf-compress")), tmp =>
        {
            using (var doc = Open(input, PdfDocumentOpenMode.Modify))
            {
                var images = doc.Internals.GetAllObjects().OfType<PdfDictionary>()
                    .Where(d => d.Stream is not null && d.Elements.GetName("/Subtype") == "/Image")
                    .ToList();
                for (var i = 0; i < images.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    try { Recompress(images[i]); }
                    catch (Exception ex) when (ex is not OperationCanceledException) { /* leave this picture as it was */ }
                    progress.Report((i + 1.0) / (images.Count + 1));
                }
                doc.Options.CompressContentStreams = true;
                doc.Options.FlateEncodeMode = PdfFlateEncodeMode.BestCompression;
                doc.Options.NoCompression = false;
                doc.Save(tmp);
            }
            if (new FileInfo(tmp).Length >= new FileInfo(input).Length) File.Copy(input, tmp, overwrite: true);
        });
    }

    private static void Recompress(PdfDictionary image)
    {
        var e = image.Elements;
        if (e.GetBoolean("/ImageMask") || e.ContainsKey("/Decode") || e.GetInteger("/BitsPerComponent") != 8) return;
        var filter = SingleName(e, "/Filter");
        var width = e.GetInteger("/Width");
        var height = e.GetInteger("/Height");
        if (width < 64 || height < 64) return;
        var encoded = image.Stream.Value;

        VImage? decoded = null;
        try
        {
            if (filter == "/DCTDecode")
            {
                decoded = VImage.NewFromBuffer(encoded, access: Enums.Access.Sequential);
            }
            else if (filter == "/FlateDecode" && !e.ContainsKey("/DecodeParms") && !e.ContainsKey("/SMask"))
            {
                var bands = SingleName(e, "/ColorSpace") switch { "/DeviceRGB" => 3, "/DeviceGray" => 1, _ => 0 };
                if (bands == 0) return;
                var raw = image.Stream.UnfilteredValue;
                if (raw.Length != width * height * bands) return;
                decoded = VImage.NewFromMemory(raw, width, height, bands, Enums.BandFormat.Uchar);
            }
            else return;

            if (decoded.Bands is not (1 or 3)) return; // CMYK and others stay untouched
            var scale = Math.Min(1.0, (double)CompressMaxSide / Math.Max(decoded.Width, decoded.Height));
            using var sized = scale < 1 ? decoded.Resize(scale, kernel: Enums.Kernel.Lanczos3) : decoded.Copy();
            var jpeg = sized.JpegsaveBuffer(q: CompressQuality, optimizeCoding: true, keep: Enums.ForeignKeep.None);
            // Flate pictures are often screenshots or line art, where JPEG only wins by a lot for photos.
            var worthIt = filter == "/DCTDecode" ? jpeg.Length < encoded.Length * 0.9 : jpeg.Length < encoded.Length * 0.5;
            if (!worthIt) return;

            image.Stream.Value = jpeg;
            e.SetInteger("/Length", jpeg.Length);
            e.SetName("/Filter", "/DCTDecode");
            e.Remove("/DecodeParms");
            e.SetInteger("/Width", sized.Width);
            e.SetInteger("/Height", sized.Height);
            if (sized.Bands == 1) e.SetName("/ColorSpace", "/DeviceGray");
        }
        finally
        {
            decoded?.Dispose();
        }
    }

    private static string? SingleName(PdfDictionary.DictionaryElements e, string key)
    {
        var v = e[key];
        if (v is PdfReference r) v = r.Value;
        if (v is PdfName n) return n.Value;
        if (v is PdfArray { Elements.Count: 1 } a && a.Elements[0] is PdfName one) return one.Value;
        return null;
    }

    // ---------- protect and unlock ----------

    private static string Protect(JobRequest job)
    {
        var input = job.Inputs[0];
        var password = job.Param("password");
        if (string.IsNullOrEmpty(password)) throw new ConviException("Type a password to protect the PDF with.");
        return Out.Write(Out.For(job, input, ".pdf", Out.Suffix("tool.pdf-protect")), tmp =>
        {
            using var doc = Open(input, PdfDocumentOpenMode.Modify);
            doc.SecuritySettings.UserPassword = password;
            doc.SecuritySettings.OwnerPassword = password;
            doc.SecurityHandler.SetEncryptionToV5();
            doc.Save(tmp);
        });
    }

    private static string Unlock(JobRequest job)
    {
        var input = job.Inputs[0];
        var password = job.Param("password") ?? "";
        return Out.Write(Out.For(job, input, ".pdf", Out.Suffix("tool.pdf-unlock")), tmp =>
        {
            if (OpensWithoutPassword(input)) throw new ConviException($"{Path.GetFileName(input)} has no password.");
            using var doc = Open(input, PdfDocumentOpenMode.Modify, password);
            doc.SecurityHandler.SetEncryptionToNoneAndResetPasswords();
            doc.Save(tmp);
        });
    }

    private static bool OpensWithoutPassword(string path)
    {
        try
        {
            using var _ = PdfReader.Open(path, PdfDocumentOpenMode.Import);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    // ---------- watermark and page numbers ----------

    private static string Stamp(JobRequest job, string targetId)
    {
        var input = job.Inputs[0];
        var watermark = targetId == "tool.pdf-watermark";
        var text = (job.Param("text") ?? "").Trim();
        if (watermark && text.Length == 0) text = "CONFIDENTIAL";
        return Out.Write(Out.For(job, input, ".pdf", Out.Suffix(targetId)), tmp =>
        {
            using var doc = Open(input, PdfDocumentOpenMode.Modify);
            var count = doc.PageCount;
            for (var i = 0; i < count; i++)
            {
                var page = doc.Pages[i];
                using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
                double w = page.Width.Point, h = page.Height.Point;
                if (watermark) DrawWatermark(gfx, text, w, h);
                else DrawPageNumber(gfx, $"{i + 1} / {count}", w, h);
            }
            doc.Save(tmp);
        });
    }

    private static void DrawWatermark(XGraphics gfx, string text, double w, double h)
    {
        var angle = -Math.Atan2(h, w) * 180 / Math.PI;
        var diagonal = Math.Sqrt(w * w + h * h);
        var probe = new XFont("Arial", 100, XFontStyleEx.Bold);
        var size = Math.Clamp(100 * diagonal * 0.7 / gfx.MeasureString(text, probe).Width, 12, 160);
        var font = new XFont("Arial", size, XFontStyleEx.Bold);
        var state = gfx.Save();
        gfx.TranslateTransform(w / 2, h / 2);
        gfx.RotateTransform(angle);
        gfx.DrawString(text, font, new XSolidBrush(XColor.FromArgb(70, 120, 120, 120)), 0, 0, XStringFormats.Center);
        gfx.Restore(state);
    }

    private static void DrawPageNumber(XGraphics gfx, string text, double w, double h)
    {
        var font = new XFont("Arial", Math.Clamp(Math.Min(w, h) / 60, 8, 14), XFontStyleEx.Regular);
        gfx.DrawString(text, font, new XSolidBrush(XColor.FromArgb(255, 80, 80, 80)), new XRect(0, h - 36, w, 24), XStringFormats.Center);
    }

    // ---------- extract images ----------

    private static string[] ExtractImages(JobRequest job, IProgress<double> progress, CancellationToken ct)
    {
        var input = job.Inputs[0];
        var outputs = new List<string>();
        using var doc = Open(input, PdfDocumentOpenMode.Import);
        var images = doc.Internals.GetAllObjects().OfType<PdfDictionary>()
            .Where(d => d.Stream is not null && d.Elements.GetName("/Subtype") == "/Image" && !d.Elements.GetBoolean("/ImageMask"))
            .Where(d => d.Elements.GetInteger("/Width") >= 48 && d.Elements.GetInteger("/Height") >= 48)
            .ToList();
        var digits = Math.Max(2, images.Count.ToString().Length);
        for (var i = 0; i < images.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var d = images[i];
            var e = d.Elements;
            var suffix = $" image {(outputs.Count + 1).ToString().PadLeft(digits, '0')}";
            var filter = SingleName(e, "/Filter");
            if (filter == "/DCTDecode")
            {
                var bytes = d.Stream.Value;
                outputs.Add(Out.Write(Out.For(job, input, ".jpg", suffix), tmp => File.WriteAllBytes(tmp, bytes)));
            }
            else if (filter is "/FlateDecode" or null && !e.ContainsKey("/DecodeParms") && e.GetInteger("/BitsPerComponent") == 8)
            {
                var bands = SingleName(e, "/ColorSpace") switch { "/DeviceRGB" => 3, "/DeviceGray" => 1, _ => 0 };
                int w = e.GetInteger("/Width"), h = e.GetInteger("/Height");
                var raw = filter is null ? d.Stream.Value : d.Stream.UnfilteredValue;
                if (bands == 0 || raw.Length != w * h * bands) continue;
                outputs.Add(Out.Write(Out.For(job, input, ".png", suffix), tmp =>
                {
                    using var img = VImage.NewFromMemory(raw, w, h, bands, Enums.BandFormat.Uchar);
                    img.Pngsave(tmp, compression: 6);
                }));
            }
            progress.Report((i + 1.0) / images.Count);
        }
        if (outputs.Count == 0) throw new ConviException($"{Path.GetFileName(input)} has no pictures convi can save.");
        return outputs.ToArray();
    }
}
