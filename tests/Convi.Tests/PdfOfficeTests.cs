using System.Text.Json;
using Convi.Core;
using Convi.Engines;
using DocumentFormat.OpenXml.Packaging;
using PdfSharp.Drawing;
using PdfDocument = PdfSharp.Pdf.PdfDocument;
using W = DocumentFormat.OpenXml.Wordprocessing;
using X = DocumentFormat.OpenXml.Spreadsheet;
using P = DocumentFormat.OpenXml.Presentation;

namespace Convi.Tests;

/// <summary>PDF to Word, Excel and PowerPoint, on PDFs drawn here.</summary>
public class PdfOfficeTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("convi-pdfoffice-").FullName;

    public void Dispose() => Directory.Delete(dir, true);

    private static async Task<EngineResult> Run(string target, string input) =>
        await EngineHost.RunAsync(new JobRequest { Id = "t", TargetId = target, Inputs = [input] });

    private static readonly string[][] Rows =
    [
        ["Region", "Q1", "Q2"],
        ["North", "1,200", "1,450"],
        ["South", "980", "1,010"],
        ["East", "2,300", "2,150"],
    ];

    /// <summary>A heading, a paragraph, a table with ruled lines, and a second page of text.</summary>
    private string ReportPdf()
    {
        PdfSharp.Fonts.GlobalFontSettings.UseWindowsFontsUnderWindows = true;
        var path = Path.Combine(dir, "report.pdf");
        using var doc = new PdfDocument();
        var page = doc.AddPage();
        using (var g = XGraphics.FromPdfPage(page))
        {
            g.DrawString("Quarterly report", new XFont("Arial", 26, XFontStyleEx.Bold), XBrushes.Black, 72, 90);
            var body = new XFont("Arial", 11);
            g.DrawString("Revenue grew in every region this quarter.", body, XBrushes.Black, 72, 130);
            g.DrawString("Support tickets fell for the third month.", body, XBrushes.Black, 72, 145);
            double x0 = 72, y0 = 180, cw = 110, rh = 24;
            for (var r = 0; r <= Rows.Length; r++) g.DrawLine(XPens.Black, x0, y0 + r * rh, x0 + 3 * cw, y0 + r * rh);
            for (var c = 0; c <= 3; c++) g.DrawLine(XPens.Black, x0 + c * cw, y0, x0 + c * cw, y0 + Rows.Length * rh);
            for (var r = 0; r < Rows.Length; r++)
                for (var c = 0; c < 3; c++)
                    g.DrawString(Rows[r][c], body, XBrushes.Black, x0 + c * cw + 6, y0 + r * rh + 16);
        }
        var second = doc.AddPage();
        using (var g = XGraphics.FromPdfPage(second))
            g.DrawString("Second page text.", new XFont("Arial", 11), XBrushes.Black, 72, 90);
        doc.Save(path);
        return path;
    }

    [Fact]
    public async Task Pdf_to_word_keeps_headings_paragraphs_and_tables()
    {
        var docx = Assert.Single((await Run("pdf.docx", ReportPdf())).Outputs);
        using var word = WordprocessingDocument.Open(docx, false);
        var body = word.MainDocumentPart!.Document!.Body!;
        var heading = body.Elements<W.Paragraph>().First();
        Assert.Equal("Quarterly report", heading.InnerText);
        Assert.Equal("Heading1", heading.ParagraphProperties?.ParagraphStyleId?.Val?.Value);
        Assert.Contains(body.Elements<W.Paragraph>(), p => p.InnerText.Contains("Revenue grew in every region this quarter. Support tickets"));
        var table = Assert.Single(body.Elements<W.Table>());
        var cells = table.Elements<W.TableRow>().Select(r => r.Elements<W.TableCell>().Select(c => c.InnerText).ToArray()).ToArray();
        Assert.Equal(Rows, cells);
        Assert.Contains(body.Descendants<W.Break>(), b => b.Type?.Value == W.BreakValues.Page);
        Assert.Contains(body.Elements<W.Paragraph>(), p => p.InnerText == "Second page text.");
    }

    [Fact]
    public async Task Pdf_to_excel_puts_each_table_on_a_sheet_with_real_numbers()
    {
        var xlsx = Assert.Single((await Run("pdf.xlsx", ReportPdf())).Outputs);
        using var book = SpreadsheetDocument.Open(xlsx, false);
        var sheet = Assert.Single(book.WorkbookPart!.Workbook!.Sheets!.Elements<X.Sheet>());
        Assert.Equal("Page 1", sheet.Name?.Value);
        var part = (WorksheetPart)book.WorkbookPart.GetPartById(sheet.Id!.Value!);
        var rows = part.Worksheet!.Descendants<X.Row>().ToList();
        Assert.Equal(4, rows.Count);
        Assert.Equal("Region", rows[0].Elements<X.Cell>().First().InnerText);
        var north = rows[1].Elements<X.Cell>().ToList();
        Assert.Equal(X.CellValues.Number, north[1].DataType?.Value);
        Assert.Equal("1200", north[1].CellValue?.Text);
    }

    [Fact]
    public async Task Pdf_to_powerpoint_makes_a_slide_per_page_with_editable_text()
    {
        var pptx = Assert.Single((await Run("pdf.pptx", ReportPdf())).Outputs);
        using var deck = PresentationDocument.Open(pptx, false);
        var slides = deck.PresentationPart!.SlideParts.ToList();
        Assert.Equal(2, slides.Count);
        var text = string.Join("\n", deck.PresentationPart.Presentation!.SlideIdList!.Elements<P.SlideId>()
            .Select(id => ((SlidePart)deck.PresentationPart.GetPartById(id.RelationshipId!.Value!)).Slide!.InnerText));
        Assert.Contains("Quarterly report", text);
        Assert.Contains("North", text);
        Assert.Contains("Second page text.", text);
        // The table's lines stay as a picture behind the text.
        Assert.NotEmpty(slides.SelectMany(s => s.ImageParts));
    }

    [Fact]
    public async Task Check_warns_about_a_pdf_with_no_tables_for_excel_and_not_for_a_plain_word_page()
    {
        PdfSharp.Fonts.GlobalFontSettings.UseWindowsFontsUnderWindows = true;
        var path = Path.Combine(dir, "plain.pdf");
        using (var doc = new PdfDocument())
        {
            using var g = XGraphics.FromPdfPage(doc.AddPage());
            g.DrawString("Just a line of text.", new XFont("Arial", 11), XBrushes.Black, 72, 90);
            doc.Save(path);
        }
        Assert.Empty(PdfEngine.Check(path, "pdf.docx", default));
        Assert.Contains(PdfEngine.Check(path, "pdf.xlsx", default), n => n.Contains("table", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Excel_reads_numbers_the_way_people_write_them()
    {
        Assert.Equal(1234.5, ExcelWriter.Number("1,234.50"));
        Assert.Equal(-12, ExcelWriter.Number("(12)"));
        Assert.Equal(19.99, ExcelWriter.Number("$19.99"));
        Assert.Null(ExcelWriter.Number("007"));
        Assert.Null(ExcelWriter.Number("North"));
        Assert.Equal(0.208, ExcelWriter.Percent("20.8%"));
    }

    [Fact]
    public void Reading_order_reads_columns_top_to_bottom_before_moving_right()
    {
        static LBlock B(string t, double x, double y, double w = 200) =>
            new([new LLine([new LWord(t, new Box(x, y, w, 12), 11, false, false)])]);
        var title = B("title", 72, 50, 450);
        var left1 = B("left 1", 72, 100); var left2 = B("left 2", 72, 120);
        var right1 = B("right 1", 320, 100); var right2 = B("right 2", 320, 120);
        var footer = B("footer", 72, 400, 450);
        var order = PdfLayout.ReadingOrder([right2, footer, left2, title, right1, left1]);
        Assert.Equal(["title", "left 1", "left 2", "right 1", "right 2", "footer"], order.Select(b => b.Lines[0].Text));
    }
}
