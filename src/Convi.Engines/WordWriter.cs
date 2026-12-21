using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;

namespace Convi.Engines;

/// <summary>
/// Writes pages as a Word document: paragraphs in reading order, headings from larger
/// or bold text, tables as Word tables, pictures between the paragraphs where they sat.
/// </summary>
internal static partial class WordWriter
{
    private const long EmuPerPoint = 12700;

    [GeneratedRegex(@"^(\u2022|\u25AA|\u25CF|\u25E6|\u2013|-|\*|\d{1,3}[.)]|[a-z][.)])\s")]
    private static partial Regex ListStartRx();

    public static void Write(IReadOnlyList<LPage> pages, string path)
    {
        var body = BodySize(pages);
        var first = pages.FirstOrDefault();
        var pageW = first?.Width ?? 612;
        var pageH = first?.Height ?? 792;
        var allText = pages.SelectMany(p => p.Blocks).Select(b => b.Box).ToList();
        var margin = Math.Clamp(allText.Count > 0 ? allText.Min(b => b.X) : 72, 36, 90);
        var textWidth = pageW - 2 * margin;

        using var doc = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var main = doc.AddMainDocumentPart();
        AddStyles(main, body);
        var content = new Body();
        var imageId = 1u;

        for (var pi = 0; pi < pages.Count; pi++)
        {
            var page = pages[pi];
            if (pi > 0) content.Append(new Paragraph(new Run(new Break { Type = BreakValues.Page })));

            // Tables and pictures go before the first block that starts below them.
            var extras = page.Tables.Select(t => (t.Box.Y, (object)t))
                .Concat(page.Images.Select(i => (i.Box.Y, (object)i)))
                .OrderBy(e => e.Y).ToList();
            var queue = new Queue<(double Y, object Item)>(extras);
            foreach (var block in page.Blocks)
            {
                while (queue.Count > 0 && queue.Peek().Y <= block.Box.Y + 2)
                    Emit(queue.Dequeue().Item);
                foreach (var p in Paragraphs(block, page.Dots, body, margin, textWidth)) content.Append(p);
            }
            while (queue.Count > 0) Emit(queue.Dequeue().Item);
        }

        content.Append(new SectionProperties(
            new PageSize { Width = (UInt32Value)(uint)(pageW * 20), Height = (UInt32Value)(uint)(pageH * 20), Orient = pageW > pageH ? PageOrientationValues.Landscape : PageOrientationValues.Portrait },
            new PageMargin { Left = (UInt32Value)(uint)(margin * 20), Right = (UInt32Value)(uint)(margin * 20), Top = 1080, Bottom = 1080, Header = 720, Footer = 720, Gutter = 0 }));
        main.Document = new Document(content);
        main.Document.Save();

        void Emit(object item)
        {
            if (item is LTable t) content.Append(Table(t, textWidth), new Paragraph());
            else if (item is LImage i) content.Append(Picture(main, i, imageId++, textWidth));
        }
    }

    /// <summary>The most common text size, weighted by how much text has it.</summary>
    internal static double BodySize(IEnumerable<LPage> pages)
    {
        var sizes = pages.SelectMany(p => p.Words).GroupBy(w => w.Size).Select(g => (Size: g.Key, Count: g.Sum(w => w.Text.Length)));
        return sizes.OrderByDescending(s => s.Count).Select(s => s.Size).FirstOrDefault(11);
    }

    internal static int HeadingLevel(LBlock block, double body)
    {
        var size = block.Size;
        var text = string.Join(' ', block.Lines.Select(l => l.Text));
        if (text.Length > 200 || body <= 0) return 0;
        if (size >= body * 1.6) return 1;
        if (size >= body * 1.3) return 2;
        if (size >= body * 1.1 || (block.Bold && block.Lines.Count <= 2 && text.Length <= 90 && !text.EndsWith('.'))) return 3;
        return 0;
    }

    private static bool HasBullet(LLine line, List<Box> dots) =>
        dots.Any(d => d.CenterY > line.Box.Y && d.CenterY < line.Box.Bottom && d.Right < line.Box.X && d.Right > line.Box.X - line.Size * 2.5);

    private static IEnumerable<Paragraph> Paragraphs(LBlock block, List<Box> dots, double body, double margin, double textWidth)
    {
        var level = HeadingLevel(block, body);
        var box = block.Box;
        var centered = Math.Abs(box.CenterX - (margin + textWidth / 2)) < textWidth * 0.06 && box.W < textWidth * 0.7;

        // A block may hold a list or short lines: start a new paragraph at each bullet or number,
        // and after a line that stops well short of the block's width (the end of a paragraph).
        var groups = new List<List<LLine>>();
        var widest = block.Lines.Max(l => l.Box.W);
        var bullets = new HashSet<LLine>();
        for (var li = 0; li < block.Lines.Count; li++)
        {
            var line = block.Lines[li];
            var bullet = HasBullet(line, dots);
            if (bullet) bullets.Add(line);
            var endedShort = li > 0 && block.Lines[li - 1].Box.W < widest * 0.75;
            if (groups.Count == 0 || bullet || endedShort || ListStartRx().IsMatch(line.Text)) groups.Add([line]);
            else groups[^1].Add(line);
        }

        foreach (var lines in groups)
        {
            var isBullet = bullets.Contains(lines[0]);
            var props = new ParagraphProperties();
            if (level > 0) props.Append(new ParagraphStyleId { Val = $"Heading{level}" });
            if (centered) props.Append(new Justification { Val = JustificationValues.Center });
            var indent = lines[0].Box.X - margin;
            if (isBullet) props.Append(new Indentation { Left = ((int)(Math.Max(indent, 18) * 20)).ToString(), Hanging = "360" });
            else if (!centered && level == 0 && indent > 12 && indent < textWidth * 0.25) props.Append(new Indentation { Left = ((int)(indent * 20)).ToString() });
            var p = new Paragraph(props);
            if (isBullet) p.Append(new Run(new Text("\u2022\t") { Space = SpaceProcessingModeValues.Preserve }));

            var words = new List<(LWord Word, bool JoinNoSpace)>();
            for (var li = 0; li < lines.Count; li++)
            {
                var lw = lines[li].Words;
                for (var wi = 0; wi < lw.Count; wi++)
                {
                    var w = lw[wi];
                    var noSpace = false;
                    if (wi == 0 && li > 0 && words.Count > 0)
                    {
                        // Re-join a word hyphenated at the end of the line before.
                        var prev = words[^1].Word;
                        if (prev.Text.EndsWith('-') && prev.Text.Length > 1 && char.IsLower(w.Text[0]))
                        {
                            words[^1] = (prev with { Text = prev.Text[..^1] }, words[^1].JoinNoSpace);
                            noSpace = true;
                        }
                    }
                    words.Add((w, noSpace));
                }
            }

            // Runs: neighbouring words with the same look.
            var i = 0;
            while (i < words.Count)
            {
                var look = words[i].Word;
                var text = new System.Text.StringBuilder();
                var j = i;
                while (j < words.Count && Same(words[j].Word, look))
                {
                    if (j > 0 && !words[j].JoinNoSpace) text.Append(' ');
                    text.Append(words[j].Word.Text);
                    j++;
                }
                var rp = new RunProperties();
                if (look.Bold && level == 0) rp.Append(new Bold());
                if (look.Italic) rp.Append(new Italic());
                if (look.Color != "000000" && !IsNearlyBlack(look.Color)) rp.Append(new Color { Val = look.Color });
                if (level == 0 && Math.Abs(look.Size - body) > 0.6 && look.Size > 3)
                    rp.Append(new FontSize { Val = ((int)Math.Round(look.Size * 2)).ToString() });
                var run = new Run();
                if (rp.HasChildren) run.Append(rp);
                run.Append(new Text(text.ToString()) { Space = SpaceProcessingModeValues.Preserve });
                p.Append(run);
                i = j;
            }
            yield return p;
        }
    }

    private static bool Same(LWord a, LWord b) => a.Bold == b.Bold && a.Italic == b.Italic && a.Color == b.Color && Math.Abs(a.Size - b.Size) < 0.6;

    private static bool IsNearlyBlack(string hex) =>
        Convert.ToInt32(hex[..2], 16) < 40 && Convert.ToInt32(hex[2..4], 16) < 40 && Convert.ToInt32(hex[4..], 16) < 40;

    private static Table Table(LTable t, double textWidth)
    {
        // Columns at least as wide as their longest text, so numbers do not wrap.
        var widthsIn = t.Widths.Select((w, c) =>
            Math.Max(w, t.Cells.Max(r => c < r.Length ? r[c].Length : 0) * 6.0 + 14)).ToArray();
        t = t with { Widths = widthsIn };
        var total = t.Widths.Sum();
        var scale = total > textWidth ? textWidth / total : 1;
        var widths = t.Widths.Select(w => (int)(w * scale * 20)).ToArray();
        var border = (uint)(t.Ruled ? 4 : 0);
        BorderValues kind = t.Ruled ? BorderValues.Single : BorderValues.None;
        var table = new Table(new TableProperties(
            new TableWidth { Type = TableWidthUnitValues.Dxa, Width = widths.Sum().ToString() },
            new TableBorders(
                new TopBorder { Val = kind, Size = border }, new BottomBorder { Val = kind, Size = border },
                new LeftBorder { Val = kind, Size = border }, new RightBorder { Val = kind, Size = border },
                new InsideHorizontalBorder { Val = kind, Size = border }, new InsideVerticalBorder { Val = kind, Size = border }),
            new TableLayout { Type = TableLayoutValues.Fixed }));
        var grid = new TableGrid();
        foreach (var w in widths) grid.Append(new GridColumn { Width = w.ToString() });
        table.Append(grid);
        foreach (var row in t.Cells)
        {
            var tr = new TableRow();
            for (var c = 0; c < widths.Length; c++)
            {
                var text = c < row.Length ? row[c] : "";
                tr.Append(new TableCell(
                    new TableCellProperties(new TableCellWidth { Type = TableWidthUnitValues.Dxa, Width = widths[c].ToString() }),
                    new Paragraph(new Run(new Text(text) { Space = SpaceProcessingModeValues.Preserve }))));
            }
            table.Append(tr);
        }
        return table;
    }

    private static Paragraph Picture(MainDocumentPart main, LImage image, uint id, double textWidth)
    {
        var part = main.AddImagePart(ImagePartType.Png);
        using (var ms = new MemoryStream(image.Png)) part.FeedData(ms);
        var rel = main.GetIdOfPart(part);
        var w = image.Box.W;
        var h = image.Box.H;
        if (w > textWidth) { h *= textWidth / w; w = textWidth; }
        long cx = (long)(w * EmuPerPoint), cy = (long)(h * EmuPerPoint);

        var drawing = new Drawing(new DW.Inline(
            new DW.Extent { Cx = cx, Cy = cy },
            new DW.EffectExtent { LeftEdge = 0, TopEdge = 0, RightEdge = 0, BottomEdge = 0 },
            new DW.DocProperties { Id = id, Name = $"Picture {id}" },
            new DW.NonVisualGraphicFrameDrawingProperties(new A.GraphicFrameLocks { NoChangeAspect = true }),
            new A.Graphic(new A.GraphicData(
                new PIC.Picture(
                    new PIC.NonVisualPictureProperties(new PIC.NonVisualDrawingProperties { Id = id, Name = $"picture{id}.png" }, new PIC.NonVisualPictureDrawingProperties()),
                    new PIC.BlipFill(new A.Blip { Embed = rel }, new A.Stretch(new A.FillRectangle())),
                    new PIC.ShapeProperties(
                        new A.Transform2D(new A.Offset { X = 0, Y = 0 }, new A.Extents { Cx = cx, Cy = cy }),
                        new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle })))
            { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" }))
        { DistanceFromTop = 0, DistanceFromBottom = 0, DistanceFromLeft = 0, DistanceFromRight = 0 });
        return new Paragraph(new Run(drawing));
    }

    private static void AddStyles(MainDocumentPart main, double body)
    {
        var part = main.AddNewPart<StyleDefinitionsPart>();
        var half = ((int)Math.Round(Math.Clamp(body, 6, 30) * 2)).ToString();
        var styles = new Styles(
            new DocDefaults(
                new RunPropertiesDefault(new RunPropertiesBaseStyle(
                    new RunFonts { Ascii = "Calibri", HighAnsi = "Calibri", ComplexScript = "Calibri", EastAsia = "Calibri" },
                    new FontSize { Val = half }, new FontSizeComplexScript { Val = half })),
                new ParagraphPropertiesDefault(new ParagraphPropertiesBaseStyle(new SpacingBetweenLines { After = "120", Line = "264", LineRule = LineSpacingRuleValues.Auto }))),
            new Style(new StyleName { Val = "Normal" }, new PrimaryStyle()) { Type = StyleValues.Paragraph, StyleId = "Normal", Default = true });
        foreach (var (level, scale) in new[] { (1, 1.8), (2, 1.45), (3, 1.15) })
        {
            var size = ((int)Math.Round(Math.Clamp(body * scale, 8, 60) * 2)).ToString();
            styles.Append(new Style(
                new StyleName { Val = $"heading {level}" },
                new BasedOn { Val = "Normal" },
                new NextParagraphStyle { Val = "Normal" },
                new PrimaryStyle(),
                new StyleParagraphProperties(new KeepNext(), new SpacingBetweenLines { Before = level == 1 ? "240" : "160", After = "80" }, new OutlineLevel { Val = level - 1 }),
                new StyleRunProperties(new Bold(), new FontSize { Val = size }, new FontSizeComplexScript { Val = size }))
            { Type = StyleValues.Paragraph, StyleId = $"Heading{level}" });
        }
        part.Styles = styles;
        part.Styles.Save();
    }
}
