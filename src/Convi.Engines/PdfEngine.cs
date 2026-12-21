using System.Text;
using System.Text.Json;
using Convi.Core;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using SkiaSharp;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using VImage = NetVips.Image;

namespace Convi.Engines;

/// <summary>
/// PDF work: PDFium renders pages, PDFsharp writes, merges, splits, compresses,
/// encrypts and stamps, PdfPig extracts text.
/// </summary>
public sealed partial class PdfEngine : IEngine
{
    private const int RenderDpi = 150;

    static PdfEngine()
    {
        // Watermarks and page numbers use Arial from the Windows font folder.
        GlobalFontSettings.UseWindowsFontsUnderWindows = true;
    }

    public async Task<EngineResult> RunAsync(JobRequest job, Target target, IProgress<double> progress, CancellationToken ct)
    {
        var outputs = target.Id switch
        {
            "pdf.png" => RenderPages(job, SKEncodedImageFormat.Png, ".png", progress, ct),
            "pdf.jpg" => RenderPages(job, SKEncodedImageFormat.Jpeg, ".jpg", progress, ct),
            "pdf.txt" => [ExtractText(job)],
            "pdf.docx" or "pdf.xlsx" or "pdf.pptx" => [ToOffice(job, target.Id, progress, ct)],
            "internal.pdf-check" => CheckJob(job, ct),
            "tool.images-pdf" => [ImagesToOnePdf(job, progress, ct)],
            "tool.pdf-merge" => [Merge(job, progress, ct)],
            "tool.merge" or "tool.pdf-organize" => [await MergePlan(job, progress, ct)],
            "tool.pdf-split" => Split(job, progress, ct),
            "tool.pdf-rotate" => [Rotate(job)],
            "tool.pdf-compress" => [Compress(job, progress, ct)],
            "tool.pdf-protect" => [Protect(job)],
            "tool.pdf-unlock" => [Unlock(job)],
            "tool.pdf-watermark" => [Stamp(job, target.Id)],
            "tool.pdf-numbers" => [Stamp(job, target.Id)],
            "tool.pdf-images" => ExtractImages(job, progress, ct),
            "internal.pages" => await Pages(job, progress, ct),
            _ => throw new ConviException($"The PDF engine cannot run {target.Id}."),
        };
        progress.Report(1);
        var engine = target.Id switch
        {
            "pdf.png" or "pdf.jpg" or "internal.pages" => "PDFium",
            "pdf.txt" or "internal.pdf-check" => "PdfPig",
            "pdf.docx" or "pdf.xlsx" or "pdf.pptx" => "PdfPig and OpenXML",
            "tool.pdf-compress" or "tool.pdf-images" => "PDFsharp and libvips",
            _ => "PDFsharp",
        };
        return new EngineResult(outputs, engine);
    }

    private static string[] RenderPages(JobRequest job, SKEncodedImageFormat format, string ext, IProgress<double> progress, CancellationToken ct)
    {
        var input = job.Inputs[0];
        var bytes = File.ReadAllBytes(input);
        var count = PDFtoImage.Conversion.GetPageCount(bytes);
        var outputs = new List<string>(count);
        var options = new PDFtoImage.RenderOptions(Dpi: RenderDpi, WithAnnotations: true, BackgroundColor: SKColors.White);
        var digits = count.ToString().Length;

        for (var i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            using var bitmap = PDFtoImage.Conversion.ToImage(bytes, page: (Index)i, options: options);
            var suffix = count == 1 ? "" : $" page {(i + 1).ToString().PadLeft(digits, '0')}";
            outputs.Add(Out.Write(Out.For(job, input, ext, suffix), tmp =>
            {
                using var data = bitmap.Encode(format, format == SKEncodedImageFormat.Jpeg ? job.Options.Quality : 100);
                using var fs = File.Create(tmp);
                data.SaveTo(fs);
            }));
            progress.Report((i + 1.0) / count);
        }
        return outputs.ToArray();
    }

    private static string ExtractText(JobRequest job)
    {
        var input = job.Inputs[0];
        var sb = new StringBuilder();
        using (var doc = UglyToad.PdfPig.PdfDocument.Open(input))
        {
            foreach (var page in doc.GetPages())
            {
                if (sb.Length > 0) sb.Append("\r\n\f\r\n");
                sb.Append(ContentOrderTextExtractor.GetText(page));
            }
        }
        if (sb.ToString().Trim().Length == 0)
            throw new ConviException($"{Path.GetFileName(input)} has no text layer (it may be a scan).");
        return Out.Write(Out.For(job, input, ".txt"), tmp => File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(true)));
    }

    private static string ImagesToOnePdf(JobRequest job, IProgress<double> progress, CancellationToken ct)
    {
        var first = job.Inputs[0];
        var name = job.Inputs.Length == 1 ? Path.GetFileNameWithoutExtension(first) : Path.GetFileNameWithoutExtension(first) + " and more";
        var folder = string.IsNullOrEmpty(job.OutputFolder) ? Path.GetDirectoryName(Path.GetFullPath(first))! : job.OutputFolder;
        var desired = OutputPaths.Free(folder, name, ".pdf");

        return Out.Write(desired, tmp =>
        {
            var images = new List<VImage>();
            try
            {
                for (var i = 0; i < job.Inputs.Length; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    images.Add(ImageEngine.Load(job.Inputs[i]));
                    progress.Report((i + 1.0) / (job.Inputs.Length + 1));
                }
                ImagesToPdf(images, tmp);
            }
            finally
            {
                foreach (var img in images) img.Dispose();
            }
        });
    }

    /// <summary>One page per image, each page sized to its image at 96 dpi.</summary>
    public static void ImagesToPdf(IReadOnlyList<VImage> images, string path)
    {
        using var doc = new PdfDocument();
        var temps = new List<string>();
        // Scratch files sit next to the output, which is known to be writable.
        var scratch = Path.GetDirectoryName(Path.GetFullPath(path))!;
        try
        {
            foreach (var image in images) AddImagePage(doc, image, scratch, temps);
            doc.Save(path);
        }
        finally
        {
            foreach (var t in temps) OutputPaths.TryDelete(t);
        }
    }

    private static PdfPage AddImagePage(PdfDocument doc, VImage image, string scratch, List<string> temps)
    {
        // JPEG for opaque images keeps the PDF small; PNG keeps transparency.
        var alpha = image.HasAlpha();
        var tmp = Path.Combine(scratch, $".convi-{Guid.NewGuid():N}{(alpha ? ".png" : ".jpg")}");
        temps.Add(tmp);
        using (var rgb = alpha ? BitmapWriter.ToRgba(image) : ImageEngine.Flatten(image))
        {
            if (alpha) rgb.Pngsave(tmp, compression: 6);
            else rgb.Jpegsave(tmp, q: 92);
        }

        var page = doc.AddPage();
        page.Width = XUnit.FromPoint(image.Width * 0.75);
        page.Height = XUnit.FromPoint(image.Height * 0.75);
        using var gfx = XGraphics.FromPdfPage(page);
        using var x = XImage.FromFile(tmp);
        gfx.DrawImage(x, 0, 0, page.Width.Point, page.Height.Point);
        return page;
    }

    private static string Merge(JobRequest job, IProgress<double> progress, CancellationToken ct)
    {
        var first = job.Inputs[0];
        var folder = string.IsNullOrEmpty(job.OutputFolder) ? Path.GetDirectoryName(Path.GetFullPath(first))! : job.OutputFolder;
        var desired = OutputPaths.Free(folder, Path.GetFileNameWithoutExtension(first) + " merged", ".pdf");
        return Out.Write(desired, tmp =>
        {
            using var output = new PdfDocument();
            for (var i = 0; i < job.Inputs.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                using var src = OpenForImport(job.Inputs[i]);
                foreach (var page in src.Pages) output.AddPage(page);
                progress.Report((i + 1.0) / job.Inputs.Length);
            }
            output.Save(tmp);
        });
    }

    private static string[] Split(JobRequest job, IProgress<double> progress, CancellationToken ct)
    {
        var input = job.Inputs[0];
        using var src = OpenForImport(input);
        var count = src.PageCount;
        var digits = count.ToString().Length;
        var outputs = new List<string>();
        for (var i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var suffix = $" page {(i + 1).ToString().PadLeft(digits, '0')}";
            outputs.Add(Out.Write(Out.For(job, input, ".pdf", suffix), tmp =>
            {
                using var one = new PdfDocument();
                one.AddPage(src.Pages[i]);
                one.Save(tmp);
            }));
            progress.Report((i + 1.0) / count);
        }
        return outputs.ToArray();
    }

    private static string Rotate(JobRequest job)
    {
        var input = job.Inputs[0];
        return Out.Write(Out.For(job, input, ".pdf", Out.Suffix("tool.pdf-rotate")), tmp =>
        {
            using var doc = PdfReader.Open(input, PdfDocumentOpenMode.Modify);
            foreach (var page in doc.Pages) page.Rotate = (page.Rotate + 90) % 360;
            doc.Save(tmp);
        });
    }

    private static PdfDocument OpenForImport(string path) => Open(path, PdfDocumentOpenMode.Import);

    private static PdfDocument Open(string path, PdfDocumentOpenMode mode, string? password = null)
    {
        try
        {
            return password is null ? PdfReader.Open(path, mode) : PdfReader.Open(path, password, mode);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var name = Path.GetFileName(path);
            if (password is not null && ex.Message.Contains("password", StringComparison.OrdinalIgnoreCase))
                throw new ConviException($"That password does not open {name}.");
            if (ex.Message.Contains("password", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("encrypt", StringComparison.OrdinalIgnoreCase))
                throw new ConviException($"{name} is locked with a password. Unlock it first (Tools, Unlock).");
            throw new ConviException($"Could not open {name}: {ex.Message}");
        }
    }
}
