using SkiaSharp;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.DocumentLayoutAnalysis.PageSegmenter;
using UglyToad.PdfPig.DocumentLayoutAnalysis.ReadingOrderDetector;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;
using PigDocument = UglyToad.PdfPig.PdfDocument;

namespace Convi.Engines;

/// <summary>A rectangle in PDF points, measured from the top-left corner of the page.</summary>
internal readonly record struct Box(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
    public double CenterX => X + W / 2;
    public double CenterY => Y + H / 2;
    public double Area => W * H;
    public bool Contains(double x, double y, double pad = 0) => x >= X - pad && x <= Right + pad && y >= Y - pad && y <= Bottom + pad;

    public static Box Union(IEnumerable<Box> boxes)
    {
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        foreach (var b in boxes)
        {
            x0 = Math.Min(x0, b.X); y0 = Math.Min(y0, b.Y);
            x1 = Math.Max(x1, b.Right); y1 = Math.Max(y1, b.Bottom);
        }
        return x0 == double.MaxValue ? default : new Box(x0, y0, x1 - x0, y1 - y0);
    }
}

internal sealed record LWord(string Text, Box Box, double Size, bool Bold, bool Italic, string Color = "000000");

internal sealed record LLine(List<LWord> Words)
{
    public Box Box => Box.Union(Words.Select(w => w.Box));
    public string Text => string.Join(' ', Words.Select(w => w.Text));
    public double Size => Median(Words.Select(w => w.Size));
    public bool Bold => Words.Count > 0 && Words.Count(w => w.Bold) * 2 > Words.Count;

    internal static double Median(IEnumerable<double> values)
    {
        var v = values.Order().ToArray();
        return v.Length == 0 ? 0 : v[v.Length / 2];
    }
}

internal sealed record LBlock(List<LLine> Lines)
{
    public Box Box => Box.Union(Lines.Select(l => l.Box));
    public double Size => LLine.Median(Lines.Select(l => l.Size));
    public bool Bold => Lines.All(l => l.Bold);
}

/// <summary>A grid of cells. Ruled tables come from drawn lines; the others from text that lines up.</summary>
internal sealed record LTable(Box Box, string[][] Cells, bool Ruled, double[] Widths)
{
    public int Columns => Cells.Length == 0 ? 0 : Cells.Max(r => r.Length);
}

internal sealed record LImage(Box Box, byte[] Png, int PixelWidth, int PixelHeight);

internal sealed class LPage
{
    public required int Number { get; init; }
    public required double Width { get; init; }
    public required double Height { get; init; }
    /// <summary>Text blocks in reading order, without the text inside tables.</summary>
    public List<LBlock> Blocks { get; } = [];
    /// <summary>Text blocks including the text inside tables, for slides where tables stay drawn.</summary>
    public List<LBlock> AllBlocks { get; } = [];
    public List<LTable> Tables { get; } = [];
    public List<LImage> Images { get; } = [];
    /// <summary>Every word on the page, for table guessing and for slides.</summary>
    public List<LWord> Words { get; } = [];
    public bool Scanned { get; set; }
    public bool Ocr { get; set; }
    public bool Columns { get; set; }
    public bool UnruledTable { get; set; }
    public int ImageCount { get; set; }
    public bool HasDrawings { get; set; }
    /// <summary>Small filled shapes, usually list bullets drawn as graphics.</summary>
    public List<Box> Dots { get; } = [];
}

/// <summary>
/// Reads a PDF into pages of text blocks, tables and pictures, the shared model behind
/// PDF to Word, Excel and PowerPoint. Text comes from the PDF's own text layer; pages
/// that are only a scanned picture are read with the text recognition built into Windows.
/// </summary>
internal static class PdfLayout
{
    public const int ImageDpi = 150;

    public static List<LPage> Read(string path, bool withImages, bool withOcr, CancellationToken ct, IProgress<double>? progress = null)
    {
        var bytes = File.ReadAllBytes(path);
        using var doc = PigDocument.Open(bytes);
        var pages = new List<LPage>();
        var total = doc.NumberOfPages;
        for (var i = 1; i <= total; i++)
        {
            ct.ThrowIfCancellationRequested();
            var page = doc.GetPage(i);
            var lp = ReadPage(page, i);
            SKBitmap? render = null;
            try
            {
                if (lp.Scanned && withOcr)
                {
                    render = Render(bytes, i - 1, 300);
                    var lines = WindowsOcr.Read(render, page.Width / render.Width);
                    if (lines is { Count: > 0 })
                    {
                        lp.Ocr = true;
                        lines = TidyOcr(lines);
                        lp.Words.AddRange(lines.SelectMany(l => l.Words));
                        lp.Tables.AddRange(Tables.FindUnruled(lp.Words, []));
                        Segment(lp, lines
                            .Select(l => new LLine(l.Words.Where(w => !lp.Tables.Any(t => t.Box.Contains(w.Box.CenterX, w.Box.CenterY, 1))).ToList()))
                            .Where(l => l.Words.Count > 0).ToList());
                        // Slides keep table text as text boxes too.
                        foreach (var t in lp.Tables)
                        {
                            var inside = Tables.Lines(lp.Words.Where(w => t.Box.Contains(w.Box.CenterX, w.Box.CenterY, 1)));
                            if (inside.Count > 0) lp.AllBlocks.Add(new LBlock(inside));
                        }
                        // Photos and drawings in the scan: areas with ink but no words.
                        if (withImages) lp.Images.AddRange(ScanPictures(render, lp));
                    }
                }
                if (withImages && lp.ImageCount > 0 && !lp.Ocr)
                {
                    render ??= Render(bytes, i - 1, ImageDpi);
                    foreach (var image in page.GetImages())
                    {
                        var box = ToBox(image.Bounds, page.Height);
                        if (box.W < 8 || box.H < 8) continue;
                        if (Crop(render, box, page.Width, page.Height) is { } crop) lp.Images.Add(crop);
                    }
                }
            }
            finally
            {
                render?.Dispose();
            }
            pages.Add(lp);
            progress?.Report((double)i / total);
        }
        return pages;
    }

    internal static SKBitmap Render(byte[] pdf, int index, int dpi) =>
        PDFtoImage.Conversion.ToImage(pdf, page: index, options: new PDFtoImage.RenderOptions(Dpi: dpi, WithAnnotations: true, BackgroundColor: SKColors.White));

    private static LImage? Crop(SKBitmap render, Box box, double pageW, double pageH)
    {
        var sx = render.Width / pageW;
        var sy = render.Height / pageH;
        var r = SKRectI.Round(new SKRect((float)(box.X * sx), (float)(box.Y * sy), (float)(box.Right * sx), (float)(box.Bottom * sy)));
        r.Intersect(new SKRectI(0, 0, render.Width, render.Height));
        if (r.Width < 4 || r.Height < 4) return null;
        using var subset = new SKBitmap();
        if (!render.ExtractSubset(subset, r)) return null;
        using var image = SKImage.FromBitmap(subset);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return new LImage(box, data.ToArray(), r.Width, r.Height);
    }

    private static string Hex(UglyToad.PdfPig.Graphics.Colors.IColor? color)
    {
        if (color is null) return "000000";
        try
        {
            var (r, g, b) = color.ToRGBValues();
            return $"{(int)Math.Round(r * 255):X2}{(int)Math.Round(g * 255):X2}{(int)Math.Round(b * 255):X2}";
        }
        catch (Exception) { return "000000"; }
    }

    internal static Box ToBox(UglyToad.PdfPig.Core.PdfRectangle r, double pageHeight) =>
        new(r.Left, pageHeight - r.Top, r.Width, r.Height);

    private static LPage ReadPage(Page page, int number)
    {
        var lp = new LPage { Number = number, Width = page.Width, Height = page.Height };

        var words = page.GetWords(NearestNeighbourWordExtractor.Instance)
            .Where(w => !string.IsNullOrWhiteSpace(w.Text))
            .ToList();
        var images = page.GetImages().ToList();
        lp.ImageCount = images.Count(im => im.Bounds.Width >= 8 && im.Bounds.Height >= 8);
        var imageArea = images.Sum(im => Math.Abs(im.Bounds.Width * im.Bounds.Height));
        var letters = words.Sum(w => w.Letters.Count);
        lp.Scanned = letters < 20 && imageArea > page.Width * page.Height * 0.4;

        var paths = page.ExperimentalAccess.Paths;
        lp.HasDrawings = paths.Count > 0;
        foreach (var path in paths)
        {
            if (!path.IsFilled || path.IsClipping) continue;
            foreach (var sub in path)
                if (sub.GetBoundingRectangle() is { } r && r.Width is > 1 and <= 7 && r.Height is > 1 and <= 7 && Math.Abs(r.Width - r.Height) < 1.5)
                    lp.Dots.Add(ToBox(r, page.Height));
        }

        foreach (var w in words)
        {
            var font = w.Letters.Count > 0 ? w.Letters[0].FontName ?? "" : "";
            var color = w.Letters.Count > 0 ? Hex(w.Letters[0].Color) : "000000";
            var size = LLine.Median(w.Letters.Select(l => l.PointSize > 0 ? l.PointSize : l.GlyphRectangle.Height));
            if (size <= 0) size = w.BoundingBox.Height;
            lp.Words.Add(new LWord(w.Text, ToBox(w.BoundingBox, page.Height), Math.Round(size * 2) / 2,
                font.Contains("Bold", StringComparison.OrdinalIgnoreCase) || font.Contains("Black", StringComparison.OrdinalIgnoreCase) || font.Contains("Heavy", StringComparison.OrdinalIgnoreCase),
                font.Contains("Italic", StringComparison.OrdinalIgnoreCase) || font.Contains("Oblique", StringComparison.OrdinalIgnoreCase), color));
        }

        // Ruled tables from the page's drawn lines.
        lp.Tables.AddRange(Tables.Ruled(paths, page.Height, lp.Words));
        // Tables without lines: rows of short pieces of text that line up.
        lp.Tables.AddRange(Tables.FindUnruled(lp.Words, lp.Tables));
        if (lp.Words.Count == 0) return lp;

        // Text blocks in reading order, from PdfPig's layout analysis.
        var blocks = DocstrumBoundingBoxes.Instance.GetBlocks(words);
        var ordered = UnsupervisedReadingOrderDetector.Instance.Get(blocks).ToList();
        var index = lp.Words.ToDictionary(w => (w.Box.X, w.Box.Y, w.Text));
        foreach (var block in ordered)
        {
            var lines = new List<LLine>();
            var all = new List<LLine>();
            foreach (var line in block.TextLines)
            {
                var lw = line.Words
                    .Select(w => index.GetValueOrDefault((w.BoundingBox.Left, page.Height - w.BoundingBox.Top, w.Text)))
                    .OfType<LWord>()
                    .OrderBy(w => w.Box.X)
                    .ToList();
                if (lw.Count > 0) all.Add(new LLine(lw));
                var outside = lw.Where(w => !lp.Tables.Any(t => t.Box.Contains(w.Box.CenterX, w.Box.CenterY, 1))).ToList();
                if (outside.Count > 0) lines.Add(new LLine(outside));
            }
            if (lines.Count > 0) lp.Blocks.Add(new LBlock(lines));
            if (all.Count > 0) lp.AllBlocks.Add(new LBlock(all));
        }
        Finish(lp);
        return lp;
    }

    /// <summary>Blocks for a page read with OCR: lines that sit close together and overlap become one block.</summary>
    /// <summary>
    /// OCR lines can run across two columns, and their sizes vary with the letters in them:
    /// split lines at wide gaps and give lines close to the usual size exactly that size.
    /// </summary>
    private static List<LLine> TidyOcr(List<LLine> lines)
    {
        var usual = LLine.Median(lines.Select(l => l.Size));
        var result = new List<LLine>();
        foreach (var line in lines)
        {
            var size = usual > 0 && Math.Abs(line.Size - usual) < usual * 0.3 ? usual : line.Size;
            var words = line.Words.Select(w => w with { Size = size }).OrderBy(w => w.Box.X).ToList();
            var current = new List<LWord>();
            foreach (var w in words)
            {
                if (current.Count > 0 && w.Box.X - current[^1].Box.Right > size * 1.5)
                {
                    result.Add(new LLine(current));
                    current = [];
                }
                current.Add(w);
            }
            if (current.Count > 0) result.Add(new LLine(current));
        }
        return result;
    }

    private static void Segment(LPage lp, List<LLine> lines)
    {
        lp.Blocks.Clear();
        var blocks = new List<List<LLine>>();
        foreach (var line in lines.OrderBy(l => l.Box.Y))
        {
            var box = line.Box;
            var home = blocks.LastOrDefault(b =>
            {
                var last = b[^1].Box;
                var gap = box.Y - last.Bottom;
                var overlap = Math.Min(box.Right, last.Right) - Math.Max(box.X, last.X);
                return gap > -last.H * 0.5 && gap < last.H * 0.9 && overlap > Math.Min(box.W, last.W) * 0.3;
            });
            if (home is null) blocks.Add([line]);
            else home.Add(line);
        }
        var ordered = ReadingOrder(blocks.Select(b => new LBlock(b)).ToList());
        lp.Blocks.AddRange(ordered);
        lp.AllBlocks.AddRange(ordered);
        Finish(lp);
    }

    /// <summary>
    /// Reading order by recursive cuts: split the blocks at the widest empty band that runs
    /// all the way across (between rows) or all the way down (between columns), and repeat
    /// in each part. A column gutter is usually wider than the gap between paragraphs, so
    /// columns are read top to bottom before moving right.
    /// </summary>
    internal static List<LBlock> ReadingOrder(List<LBlock> blocks)
    {
        if (blocks.Count <= 1) return blocks;
        var (yAt, yGap) = BestCut(blocks, b => b.Box.Y, b => b.Box.Bottom);
        var (xAt, xGap) = BestCut(blocks, b => b.Box.X, b => b.Box.Right);
        if (yAt < 0 && xAt < 0) return blocks.OrderBy(b => b.Box.Y).ThenBy(b => b.Box.X).ToList();
        var byX = xAt >= 0 && (yAt < 0 || xGap > yGap);
        var sorted = byX ? blocks.OrderBy(b => b.Box.X).ToList() : blocks.OrderBy(b => b.Box.Y).ToList();
        var at = byX ? xAt : yAt;
        return [.. ReadingOrder(sorted.Take(at).ToList()), .. ReadingOrder(sorted.Skip(at).ToList())];
    }

    private static (int At, double Gap) BestCut(List<LBlock> blocks, Func<LBlock, double> start, Func<LBlock, double> end)
    {
        var sorted = blocks.OrderBy(start).ToList();
        var reach = end(sorted[0]);
        var best = (At: -1, Gap: double.MinValue);
        for (var i = 1; i < sorted.Count; i++)
        {
            var gap = start(sorted[i]) - reach;
            if (gap >= -1 && gap > best.Gap) best = (i, gap);
            reach = Math.Max(reach, end(sorted[i]));
        }
        return best;
    }

    /// <summary>
    /// Pictures in a scanned page: a coarse grid of the page marks cells with ink and no
    /// recognised words; joined areas big enough to be a photo or drawing are cut out.
    /// </summary>
    private static IEnumerable<LImage> ScanPictures(SKBitmap render, LPage lp)
    {
        const int cell = 12; // pixels at 300 dpi, about 3 points
        int gw = render.Width / cell, gh = render.Height / cell;
        var k = lp.Width / render.Width; // points per pixel
        var ink = new bool[gw, gh];
        var wordBoxes = lp.Words.Select(w => w.Box).ToList();
        for (var gy = 0; gy < gh; gy++)
            for (var gx = 0; gx < gw; gx++)
            {
                var dark = 0;
                for (var y = 0; y < cell; y += 3)
                    for (var x = 0; x < cell; x += 3)
                    {
                        var c = render.GetPixel(gx * cell + x, gy * cell + y);
                        if (c.Red < 225 || c.Green < 225 || c.Blue < 225) dark++;
                    }
                if (dark < 8) continue;
                var px = (gx + 0.5) * cell * k;
                var py = (gy + 0.5) * cell * k;
                if (wordBoxes.Any(b => b.Contains(px, py, 2))) continue;
                ink[gx, gy] = true;
            }

        var seen = new bool[gw, gh];
        for (var sy = 0; sy < gh; sy++)
            for (var sx = 0; sx < gw; sx++)
            {
                if (!ink[sx, sy] || seen[sx, sy]) continue;
                int x0 = sx, x1 = sx, y0 = sy, y1 = sy, count = 0;
                var stack = new Stack<(int, int)>();
                stack.Push((sx, sy));
                seen[sx, sy] = true;
                while (stack.Count > 0)
                {
                    var (x, y) = stack.Pop();
                    count++;
                    x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                    foreach (var (nx, ny) in new[] { (x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1) })
                        if (nx >= 0 && ny >= 0 && nx < gw && ny < gh && ink[nx, ny] && !seen[nx, ny]) { seen[nx, ny] = true; stack.Push((nx, ny)); }
                }
                int w = x1 - x0 + 1, h = y1 - y0 + 1;
                // Big and mostly filled: a picture, not stray marks or rules.
                if (w * h < gw * gh * 0.012 || w < 6 || h < 6 || count < w * h * 0.5) continue;
                var box = new Box(x0 * cell * k, y0 * cell * k, w * cell * k, h * cell * k);
                if (Crop(render, box, lp.Width, lp.Height) is { } crop) yield return crop;
            }
    }

    private static void Finish(LPage lp)
    {
        // Text set in columns: two substantial blocks side by side.
        var big = lp.Blocks.Where(b => b.Lines.Count >= 3).Select(b => b.Box).ToList();
        lp.Columns = big.Any(a => big.Any(b =>
            !a.Equals(b) && (b.X >= a.Right + 4) &&
            Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y) > Math.Min(a.H, b.H) * 0.5));

        lp.UnruledTable = lp.Tables.Any(t => !t.Ruled);
    }
}

/// <summary>Finding tables: from drawn lines when there are any, otherwise from text that lines up.</summary>
internal static class Tables
{
    private const double Tol = 2.5;

    private readonly record struct Seg(bool Horizontal, double At, double From, double To);

    public static IEnumerable<LTable> Ruled(IReadOnlyList<UglyToad.PdfPig.Graphics.PdfPath> paths, double pageHeight, List<LWord> words)
    {
        var segs = new List<Seg>();
        foreach (var path in paths)
        {
            foreach (var sub in path)
            {
                if (sub.GetBoundingRectangle() is not { } r) continue;
                var b = PdfLayout.ToBox(r, pageHeight);
                if (b.H <= 3 && b.W >= 6) segs.Add(new Seg(true, b.CenterY, b.X, b.Right));
                else if (b.W <= 3 && b.H >= 6) segs.Add(new Seg(false, b.CenterX, b.Y, b.Bottom));
                else if (b.W >= 6 && b.H >= 6 && sub.IsClosed() && sub.Commands.Count <= 6)
                {
                    // A drawn rectangle (a cell border or the table frame): its four edges.
                    segs.Add(new Seg(true, b.Y, b.X, b.Right));
                    segs.Add(new Seg(true, b.Bottom, b.X, b.Right));
                    segs.Add(new Seg(false, b.X, b.Y, b.Bottom));
                    segs.Add(new Seg(false, b.Right, b.Y, b.Bottom));
                }
            }
        }
        if (segs.Count < 4) yield break;

        // Group touching lines (union-find), then make a grid from each group.
        var parent = Enumerable.Range(0, segs.Count).ToArray();
        int Find(int i) => parent[i] == i ? i : parent[i] = Find(parent[i]);
        for (var i = 0; i < segs.Count; i++)
            for (var j = i + 1; j < segs.Count; j++)
                if (Touch(segs[i], segs[j])) parent[Find(i)] = Find(j);

        foreach (var group in Enumerable.Range(0, segs.Count).GroupBy(Find).Select(g => g.Select(i => segs[i]).ToList()))
        {
            var ys = Cluster(group.Where(s => s.Horizontal).Select(s => s.At));
            var xs = Cluster(group.Where(s => !s.Horizontal).Select(s => s.At));
            if (ys.Count < 2 || xs.Count < 2 || (ys.Count - 1) * (xs.Count - 1) < 2) continue;
            var box = new Box(xs[0], ys[0], xs[^1] - xs[0], ys[^1] - ys[0]);
            if (box.W < 30 || box.H < 10) continue;

            var cells = new List<string>[ys.Count - 1, xs.Count - 1];
            foreach (var w in words.Where(w => box.Contains(w.Box.CenterX, w.Box.CenterY, 1)).OrderBy(w => w.Box.Y).ThenBy(w => w.Box.X))
            {
                var r = Slot(ys, w.Box.CenterY);
                var c = Slot(xs, w.Box.CenterX);
                (cells[r, c] ??= []).Add(w.Text);
            }
            var rows = new string[ys.Count - 1][];
            for (var r = 0; r < rows.Length; r++)
            {
                rows[r] = new string[xs.Count - 1];
                for (var c = 0; c < rows[r].Length; c++) rows[r][c] = cells[r, c] is { } t ? string.Join(' ', t) : "";
            }
            // A frame around a single block of text is not a table.
            if (rows.SelectMany(r => r).Count(c => c.Length > 0) < 2) continue;
            yield return new LTable(box, rows, Ruled: true, xs.Zip(xs.Skip(1), (a, b) => b - a).ToArray());
        }
    }

    private static bool Touch(Seg a, Seg b)
    {
        if (a.Horizontal == b.Horizontal)
            return Math.Abs(a.At - b.At) <= Tol && a.From <= b.To + Tol && b.From <= a.To + Tol;
        var (h, v) = a.Horizontal ? (a, b) : (b, a);
        return v.At >= h.From - Tol && v.At <= h.To + Tol && h.At >= v.From - Tol && h.At <= v.To + Tol;
    }

    private static List<double> Cluster(IEnumerable<double> values)
    {
        var result = new List<double>();
        foreach (var v in values.Order())
            if (result.Count == 0 || v - result[^1] > Tol) result.Add(v);
        return result;
    }

    private static int Slot(List<double> edges, double at)
    {
        for (var i = 0; i < edges.Count - 1; i++)
            if (at < edges[i + 1]) return i;
        return edges.Count - 2;
    }

    /// <summary>Words on the same baseline, left to right, top to bottom.</summary>
    public static List<LLine> Lines(IEnumerable<LWord> words)
    {
        var lines = new List<List<LWord>>();
        foreach (var w in words.OrderBy(w => w.Box.CenterY))
        {
            var line = lines.LastOrDefault(l => Math.Abs(l[0].Box.CenterY - w.Box.CenterY) < Math.Max(2, Math.Min(l[0].Box.H, w.Box.H) * 0.5));
            if (line is null) lines.Add([w]);
            else line.Add(w);
        }
        return lines.Select(l => new LLine(l.OrderBy(w => w.Box.X).ToList())).ToList();
    }

    private sealed record Piece(double X, double Right, string Text);

    private static List<Piece> Pieces(LLine line)
    {
        var pieces = new List<Piece>();
        var gap = Math.Max(4, line.Size * 0.9);
        LWord? prev = null;
        foreach (var w in line.Words)
        {
            if (prev is null || w.Box.X - prev.Box.Right > gap) pieces.Add(new Piece(w.Box.X, w.Box.Right, w.Text));
            else pieces[^1] = pieces[^1] with { Right = w.Box.Right, Text = pieces[^1].Text + " " + w.Text };
            prev = w;
        }
        return pieces;
    }

    /// <summary>
    /// Tables without lines: three or more neighbouring rows, each split into two or more short
    /// pieces by wide gaps, whose pieces start at the same places. Body text set in columns
    /// does not qualify, because its pieces are long.
    /// </summary>
    public static List<LTable> FindUnruled(List<LWord> words, IReadOnlyList<LTable> ruled)
    {
        var free = words.Where(w => !ruled.Any(t => t.Box.Contains(w.Box.CenterX, w.Box.CenterY, 1))).ToList();
        var found = new List<LTable>();
        var run = new List<LLine>();
        var anchors = new List<double>();
        var size = Math.Max(4, LLine.Median(free.Select(w => w.Size)));

        void Close()
        {
            if (run.Count >= 3 && anchors.Count >= 2)
            {
                var table = Unruled(run.SelectMany(l => l.Words).ToList());
                if (table is { Columns: >= 2 }) found.Add(table);
            }
            run.Clear();
            anchors.Clear();
        }

        foreach (var line in Lines(free))
        {
            var pieces = Pieces(line);
            var qualifies = pieces.Count >= 2 && pieces.All(p => p.Text.Length <= 40) && pieces.Average(p => p.Text.Length) <= 24;
            if (!qualifies) { Close(); continue; }
            if (run.Count > 0)
            {
                var near = line.Box.Y - run[^1].Box.Bottom <= size * 2.2;
                var shared = pieces.Count(p => anchors.Any(a => Math.Abs(a - p.X) < size * 1.2));
                if (!near || shared < Math.Min(2, pieces.Count)) Close();
            }
            run.Add(line);
            foreach (var p in pieces)
                if (!anchors.Any(a => Math.Abs(a - p.X) < size * 1.2)) anchors.Add(p.X);
        }
        Close();
        return found;
    }

    /// <summary>
    /// A table guessed from text alignment: each line is a row, split where the gap between
    /// words is wider than a couple of spaces, and the pieces are put in columns by where they start.
    /// </summary>
    public static LTable? Unruled(List<LWord> words)
    {
        if (words.Count == 0) return null;
        var rows = new List<List<(double X, string Text)>>();
        foreach (var line in Lines(words))
        {
            var cells = new List<(double X, string Text)>();
            var gap = Math.Max(4, line.Size * 0.9);
            LWord? prev = null;
            foreach (var w in line.Words)
            {
                if (prev is null || w.Box.X - prev.Box.Right > gap) cells.Add((w.Box.X, w.Text));
                else cells[^1] = (cells[^1].X, cells[^1].Text + " " + w.Text);
                prev = w;
            }
            rows.Add(cells);
        }

        // Column anchors: starting points shared by several rows.
        var size = LLine.Median(words.Select(w => w.Size));
        var starts = rows.SelectMany(r => r.Select(c => c.X)).Order().ToList();
        var anchors = new List<(double X, int Count)>();
        foreach (var x in starts)
        {
            if (anchors.Count > 0 && x - anchors[^1].X < size * 1.2) anchors[^1] = (anchors[^1].X, anchors[^1].Count + 1);
            else anchors.Add((x, 1));
        }
        var cols = anchors.Select(a => a.X).ToList();
        var grid = rows.Select(r =>
        {
            var row = new string[cols.Count];
            Array.Fill(row, "");
            foreach (var (x, text) in r)
            {
                var c = cols.FindLastIndex(a => a <= x + size * 1.2);
                if (c < 0) c = 0;
                row[c] = row[c].Length == 0 ? text : row[c] + " " + text;
            }
            return row;
        }).ToArray();

        // Drop columns that no row uses.
        var used = Enumerable.Range(0, cols.Count).Where(c => grid.Any(r => r[c].Length > 0)).ToArray();
        var table = grid.Select(r => used.Select(c => r[c]).ToArray()).ToArray();
        var box = Box.Union(words.Select(w => w.Box));
        var edges = used.Select(c => cols[c]).Append(box.Right).ToArray();
        return new LTable(box, table, Ruled: false, edges.Zip(edges.Skip(1), (a, b) => Math.Max(20, b - a)).ToArray());
    }
}
