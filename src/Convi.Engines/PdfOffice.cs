using System.Text.Json;
using Convi.Core;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Content;
using PdfSharp.Pdf.Content.Objects;
using PdfSharp.Pdf.IO;
using SkiaSharp;

namespace Convi.Engines;

/// <summary>PDF to Word, Excel and PowerPoint, without Office, and the check that warns before.</summary>
public sealed partial class PdfEngine
{
    private static string ToOffice(JobRequest job, string targetId, IProgress<double> progress, CancellationToken ct)
    {
        var input = job.Inputs[0];
        var ext = targetId switch { "pdf.docx" => ".docx", "pdf.xlsx" => ".xlsx", _ => ".pptx" };
        using (Open(input, PdfDocumentOpenMode.Import)) { } // clear message for a locked PDF

        var withImages = targetId != "pdf.xlsx";
        var pages = PdfLayout.Read(input, withImages, withOcr: true, ct, new Scale(progress, 0, 0.7));
        if (pages.Count == 0) throw new ConviException($"{Path.GetFileName(input)} has no pages.");
        if (targetId != "pdf.pptx" && pages.All(p => p.Words.Count == 0 && p.Images.Count == 0))
            throw new ConviException($"{Path.GetFileName(input)} has no text or pictures convi can read.");

        return Out.Write(Out.For(job, input, ext), tmp =>
        {
            switch (targetId)
            {
                case "pdf.docx":
                    WordWriter.Write(pages, tmp);
                    break;
                case "pdf.xlsx":
                    ExcelWriter.Write(pages, tmp);
                    break;
                default:
                    var backgrounds = Drawings(input, pages, ct);
                    progress.Report(0.9);
                    PowerPointWriter.Write(pages, backgrounds, tmp);
                    break;
            }
        });
    }

    private sealed class Scale(IProgress<double> inner, double start, double span) : IProgress<double>
    {
        public void Report(double value) => inner.Report(start + value * span);
    }

    /// <summary>
    /// Each page drawn without its text and pictures: the lines, shapes and fills that slides
    /// keep as a background. Null for pages where nothing is left but white.
    /// </summary>
    internal static List<byte[]?> Drawings(string input, IReadOnlyList<LPage> pages, CancellationToken ct)
    {
        var result = new List<byte[]?>();
        byte[] stripped;
        using (var doc = PdfReader.Open(input, PdfDocumentOpenMode.Modify))
        {
            foreach (var page in doc.Pages)
            {
                var content = ContentReader.ReadContent(page);
                var images = ImageNames(page);
                page.Contents.ReplaceContent(Strip(content, images));
            }
            using var ms = new MemoryStream();
            doc.Save(ms, false);
            stripped = ms.ToArray();
        }
        for (var i = 0; i < pages.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (pages[i].Ocr) { result.Add(null); continue; } // a scan: its text is already in the boxes
            using var bitmap = PdfLayout.Render(stripped, i, 150);
            if (IsBlank(bitmap)) { result.Add(null); continue; }
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            result.Add(data.ToArray());
        }
        return result;
    }

    private static HashSet<string> ImageNames(PdfPage page)
    {
        var names = new HashSet<string>();
        if (page.Elements.GetDictionary("/Resources")?.Elements.GetDictionary("/XObject") is not { } xobjects) return names;
        foreach (var key in xobjects.Elements.Keys)
        {
            var item = xobjects.Elements[key];
            var dict = item is PdfSharp.Pdf.Advanced.PdfReference r ? r.Value as PdfDictionary : item as PdfDictionary;
            if (dict?.Elements.GetName("/Subtype") == "/Image") names.Add(key);
        }
        return names;
    }

    /// <summary>Removes text objects (BT to ET), image XObjects and inline images.</summary>
    private static CSequence Strip(CSequence content, HashSet<string> images)
    {
        var output = new CSequence();
        var inText = false;
        foreach (var item in content)
        {
            if (item is COperator op)
            {
                var name = op.OpCode.OpCodeName;
                if (name == OpCodeName.BT) { inText = true; continue; }
                if (name == OpCodeName.ET) { inText = false; continue; }
                if (inText) continue;
                if (name == OpCodeName.Do && op.Operands.Count == 1 && op.Operands[0] is CName n && images.Contains(n.Name)) continue;
                if (name is OpCodeName.BI or OpCodeName.ID or OpCodeName.EI) continue;
            }
            else if (inText) continue;
            output.Add(item);
        }
        return output;
    }

    private static bool IsBlank(SKBitmap bitmap)
    {
        // Sample a grid of pixels: a page is blank when every sample is nearly white.
        for (var y = 0; y < bitmap.Height; y += 4)
            for (var x = 0; x < bitmap.Width; x += 4)
            {
                var c = bitmap.GetPixel(x, y);
                if (c.Red < 245 || c.Green < 245 || c.Blue < 245) return false;
            }
        return true;
    }

    // ---------- the check before converting ----------

    /// <summary>
    /// Reasons a PDF may not convert cleanly to <paramref name="targetId"/>, in plain words.
    /// Empty when there is nothing to warn about.
    /// </summary>
    public static List<string> Check(string input, string targetId, CancellationToken ct)
    {
        var pages = PdfLayout.Read(input, withImages: false, withOcr: false, ct);
        var notes = new List<string>();
        var name = Path.GetFileName(input);
        var scanned = pages.Count(p => p.Scanned);
        if (scanned > 0)
        {
            var which = scanned == pages.Count ? (pages.Count == 1 ? "It is a scan" : "All pages are scans") : $"{Plural(scanned, "page")} {(scanned == 1 ? "is a scan" : "are scans")}";
            notes.Add(WindowsOcr.Available
                ? $"{which}, so convi reads the text with Windows text recognition ({WindowsOcr.Language}). Check names and numbers."
                : $"{which}, and Windows has no text recognition language installed, so {(scanned == 1 ? "it comes" : "they come")} out as pictures. Add one in Settings, Time and language, Language and region.");
        }
        if (targetId != "pdf.pptx" && pages.Any(p => p.Columns))
            notes.Add("Text is set in columns. convi follows the reading order, but check where paragraphs break.");
        var images = pages.Sum(p => p.ImageCount);
        if (targetId == "pdf.docx" && images >= 6)
            notes.Add($"It has {images} pictures. Word puts them between paragraphs, not exactly where they were on the page.");
        if (targetId != "pdf.pptx" && pages.Any(p => p.UnruledTable))
            notes.Add("Its tables have no lines, so convi guesses the columns from how the text lines up. Some cells may split or join.");
        if (targetId == "pdf.xlsx" && pages.All(p => p.Tables.Count == 0) && !pages.Any(p => p.UnruledTable))
            notes.Add("convi found no tables, so each line of text becomes a row.");
        return notes.Select(n => $"{name}: {n}").ToList();
    }

    private static string Plural(int n, string word) => n == 1 ? $"1 {word}" : $"{n} {word}s";

    private static string[] CheckJob(JobRequest job, CancellationToken ct)
    {
        var target = job.Param("target") ?? "pdf.docx";
        var notes = job.Inputs.SelectMany(i => Check(i, target, ct)).ToList();
        var folder = string.IsNullOrEmpty(job.OutputFolder) ? Path.Combine(Path.GetTempPath(), "convi-check") : job.OutputFolder;
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"check-{job.Id}.json");
        File.WriteAllText(path, JsonSerializer.Serialize(notes));
        return [path];
    }
}
