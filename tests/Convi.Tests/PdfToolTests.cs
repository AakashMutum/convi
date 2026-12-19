using System.Text.Json;
using Convi.Core;
using Convi.Engines;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using UglyToad.PdfPig;
using PigDocument = UglyToad.PdfPig.PdfDocument;
using PdfDocument = PdfSharp.Pdf.PdfDocument;

namespace Convi.Tests;

/// <summary>The iLovePDF-style tools, on generated PDFs, images and Markdown.</summary>
public class PdfToolTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("convi-pdftools-").FullName;

    public void Dispose() => Directory.Delete(dir, true);

    private static async Task<EngineResult> Run(string target, string[] inputs, Dictionary<string, string>? parameters = null) =>
        await EngineHost.RunAsync(new JobRequest { Id = "t", TargetId = target, Inputs = inputs, Parameters = parameters });

    private string TextPdf(string name, params string[] pages)
    {
        PdfSharp.Fonts.GlobalFontSettings.UseWindowsFontsUnderWindows = true;
        var path = Path.Combine(dir, name);
        using var doc = new PdfDocument();
        foreach (var text in pages)
        {
            var page = doc.AddPage();
            using var gfx = PdfSharp.Drawing.XGraphics.FromPdfPage(page);
            gfx.DrawString(text, new PdfSharp.Drawing.XFont("Arial", 20), PdfSharp.Drawing.XBrushes.Black, 72, 100);
        }
        doc.Save(path);
        return path;
    }

    private static string[] PageTexts(string pdf, string? password = null)
    {
        using var doc = password is null ? PigDocument.Open(pdf) : PigDocument.Open(pdf, new ParsingOptions { Password = password });
        return doc.GetPages().Select(p => p.Text).ToArray();
    }

    private static int PageCount(string pdf)
    {
        using var doc = PdfReader.Open(pdf, PdfDocumentOpenMode.Import);
        return doc.PageCount;
    }

    [Fact]
    public async Task Merges_pdfs_images_and_markdown_in_the_given_order()
    {
        var pdf = TextPdf("report.pdf", "alpha", "beta");
        var photo = ImageEngineTests.MakePhoto(dir, "photo.jpg", 800, 600);
        var notes = Path.Combine(dir, "notes.md");
        File.WriteAllText(notes, "# gamma notes\n\nFrom Markdown.");
        if (DocumentEngine.FindEdge() is null) notes = TextPdf("notes.pdf", "gamma notes");

        var merged = Assert.Single((await Run("tool.merge", [notes, pdf, photo])).Outputs);
        Assert.EndsWith("notes merged.pdf", merged);
        var texts = PageTexts(merged);
        Assert.Equal(4, texts.Length);
        Assert.Contains("gamma", texts[0]);
        Assert.Contains("alpha", texts[1]);
        Assert.Contains("beta", texts[2]);
        Assert.Equal("", texts[3].Trim()); // the photo page has no text
        Assert.Empty(Directory.GetFiles(dir, ".convi-*")); // no scratch files left next to the result
    }

    [Fact]
    public async Task A_plan_reorders_rotates_and_drops_pages()
    {
        var one = TextPdf("one.pdf", "first");
        var two = TextPdf("two.pdf", "second", "third");
        var photo = ImageEngineTests.MakePhoto(dir, "photo.png", 300, 200);
        PagePlan[] plan = [new(two, 1, 90), new(photo, -1, 270), new(one, 0)];
        var parameters = new Dictionary<string, string>
        {
            ["plan"] = JsonSerializer.Serialize(plan, Wire.Options),
            ["name"] = "my: pick?",
        };
        var merged = Assert.Single((await Run("tool.merge", [one, two, photo], parameters)).Outputs);
        Assert.Equal("my_ pick_.pdf", Path.GetFileName(merged));
        var texts = PageTexts(merged);
        Assert.Equal(3, texts.Length);
        Assert.Contains("third", texts[0]);
        Assert.Contains("first", texts[2]);
        Assert.DoesNotContain(texts, t => t.Contains("second"));
        using var doc = PdfReader.Open(merged, PdfDocumentOpenMode.Import);
        Assert.Equal(90, doc.Pages[0].Rotate);
        Assert.Equal(270, doc.Pages[1].Rotate);
        Assert.Equal(0, doc.Pages[2].Rotate);
    }

    [Fact]
    public async Task Page_previews_for_the_merge_screen()
    {
        var pdf = TextPdf("three.pdf", "a", "b", "c");
        var outputs = (await Run("internal.pages", [pdf], null)).Outputs;
        Assert.Equal(4, outputs.Length);
        Assert.Equal(pdf, outputs[0]);
        foreach (var thumb in outputs.Skip(1))
        {
            using var img = TestImage.Load(thumb);
            Assert.Equal(PdfEngine.PreviewWidth, img.Width);
            Assert.True(img.Height > img.Width, "A4 and Letter pages are taller than wide");
        }

        var photo = ImageEngineTests.MakePhoto(dir, "wide.jpg", 1200, 600);
        var single = (await Run("internal.pages", [photo])).Outputs;
        Assert.Equal(2, single.Length);
        using var t = TestImage.Load(single[1]);
        Assert.Equal(PdfEngine.PreviewWidth, t.Width);
        foreach (var f in outputs.Skip(1).Concat(single.Skip(1))) File.Delete(f);
    }

    [Fact]
    public async Task Compress_shrinks_photo_heavy_pdfs_and_keeps_every_page()
    {
        var photos = Enumerable.Range(0, 3).Select(i => ImageEngineTests.MakePhoto(dir, $"scan{i}.jpg", 3000, 2000)).ToArray();
        var pdf = Assert.Single((await Run("tool.images-pdf", photos)).Outputs);
        var small = Assert.Single((await Run("tool.pdf-compress", [pdf])).Outputs);
        Assert.EndsWith(" compressed.pdf", small);
        Assert.Equal(3, PageCount(small));
        Assert.True(new FileInfo(small).Length < new FileInfo(pdf).Length * 0.6,
            $"{new FileInfo(pdf).Length} to {new FileInfo(small).Length}");
        // Pages still render.
        Assert.Equal(3, (await Run("pdf.jpg", [small])).Outputs.Length);
    }

    [Fact]
    public async Task Compress_never_makes_a_file_bigger()
    {
        var pdf = TextPdf("text.pdf", "only text here");
        var out1 = Assert.Single((await Run("tool.pdf-compress", [pdf])).Outputs);
        Assert.True(new FileInfo(out1).Length <= new FileInfo(pdf).Length);
        Assert.Contains("only text here", PageTexts(out1)[0]);
    }

    [Fact]
    public async Task Protect_then_unlock()
    {
        var pdf = TextPdf("secret.pdf", "top secret");
        var locked = Assert.Single((await Run("tool.pdf-protect", [pdf], new() { ["password"] = "s3cret pass" })).Outputs);
        Assert.ThrowsAny<Exception>(() => PdfReader.Open(locked, PdfDocumentOpenMode.Import));
        Assert.Contains("top secret", PageTexts(locked, "s3cret pass")[0]);

        var wrong = await Assert.ThrowsAsync<ConviException>(() => Run("tool.pdf-unlock", [locked], new() { ["password"] = "nope" }));
        Assert.Contains("password", wrong.Message);

        var open = Assert.Single((await Run("tool.pdf-unlock", [locked], new() { ["password"] = "s3cret pass" })).Outputs);
        Assert.Contains("top secret", PageTexts(open)[0]);

        // A locked file cannot be merged until it is unlocked, and convi says so.
        var merge = await Assert.ThrowsAsync<ConviException>(() => Run("tool.merge", [locked, pdf]));
        Assert.Contains("Unlock", merge.Message);
    }

    [Fact]
    public async Task Watermark_and_page_numbers()
    {
        var pdf = TextPdf("doc.pdf", "page one", "page two");
        var marked = Assert.Single((await Run("tool.pdf-watermark", [pdf], new() { ["text"] = "DRAFT" })).Outputs);
        Assert.All(PageTexts(marked), t => Assert.Contains("DRAFT", t));

        var numbered = Assert.Single((await Run("tool.pdf-numbers", [pdf])).Outputs);
        var texts = PageTexts(numbered);
        Assert.Contains("1 / 2", texts[0]);
        Assert.Contains("2 / 2", texts[1]);
    }

    [Fact]
    public async Task Extracts_the_pictures()
    {
        var a = ImageEngineTests.MakePhoto(dir, "a.jpg", 640, 480);
        var b = ImageEngineTests.MakePhoto(dir, "b.jpg", 500, 500);
        var pdf = Assert.Single((await Run("tool.images-pdf", [a, b])).Outputs);
        var images = (await Run("tool.pdf-images", [pdf])).Outputs;
        Assert.Equal(2, images.Length);
        var sizes = images.Select(p => { using var i = TestImage.Load(p); return (i.Width, i.Height); }).ToHashSet();
        Assert.Contains((640, 480), sizes);
        Assert.Contains((500, 500), sizes);

        var none = await Assert.ThrowsAsync<ConviException>(() => Run("tool.pdf-images", [TextPdf("plain.pdf", "x")]));
        Assert.Contains("no pictures", none.Message);
    }
}

public class PdfTargetTests
{
    private static List<string> Tools(params string[] files) =>
        TargetCatalog.For(files, TargetMode.Tools).Select(t => t.Id).ToList();

    [Fact]
    public void Merge_needs_two_files_and_organize_one_pdf()
    {
        Assert.Contains("tool.merge", Tools("a.pdf", "b.pdf"));
        Assert.DoesNotContain("tool.pdf-organize", Tools("a.pdf", "b.pdf"));
        Assert.Contains("tool.pdf-organize", Tools("a.pdf"));
        Assert.DoesNotContain("tool.merge", Tools("a.pdf"));
    }

    [Fact]
    public void Mixed_pdfs_images_and_documents_can_be_merged()
    {
        var tools = Tools("a.pdf", "b.png", "c.docx", "d.md");
        Assert.Equal(["tool.merge"], tools);
    }

    [Fact]
    public void Hidden_targets_are_never_offered_but_still_run()
    {
        Assert.DoesNotContain("internal.pages", Tools("a.pdf"));
        Assert.DoesNotContain("tool.images-pdf", Tools("a.png", "b.png"));
        Assert.NotNull(TargetCatalog.Find("tool.images-pdf"));
    }

    [Fact]
    public void Every_pdf_tool_is_offered_for_one_pdf()
    {
        var tools = Tools("a.pdf");
        foreach (var id in new[] { "tool.pdf-organize", "tool.pdf-compress", "tool.pdf-split", "tool.pdf-rotate", "tool.pdf-protect", "tool.pdf-unlock", "tool.pdf-watermark", "tool.pdf-numbers", "tool.pdf-images" })
            Assert.Contains(id, tools);
    }
}
