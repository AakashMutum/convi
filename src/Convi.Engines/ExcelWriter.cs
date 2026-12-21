using System.Globalization;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace Convi.Engines;

/// <summary>
/// Writes tables as an Excel workbook, one sheet per table. Ruled tables are used when the
/// PDF has any; otherwise each page's text is split into columns where it lines up.
/// Numbers become real numbers so they can be summed.
/// </summary>
internal static partial class ExcelWriter
{
    [GeneratedRegex(@"^\(?-?[$\u20AC\u00A3\u20B9\u00A5]?\s?(\d{1,3}(,\d{3})+|\d+)(\.\d+)?\)?$")]
    private static partial Regex NumberRx();

    /// <summary>The tables that go into the workbook, with their sheet names.</summary>
    internal static List<(string Name, LTable Table)> Sheets(IReadOnlyList<LPage> pages)
    {
        var sheets = new List<(string, LTable)>();
        if (pages.Any(p => p.Tables.Count > 0))
        {
            foreach (var page in pages)
                for (var i = 0; i < page.Tables.Count; i++)
                    sheets.Add((page.Tables.Count == 1 ? $"Page {page.Number}" : $"Page {page.Number} table {i + 1}", page.Tables[i]));
        }
        else
        {
            foreach (var page in pages)
                if (Tables.Unruled(page.Words) is { Cells.Length: > 0 } t)
                    sheets.Add(($"Page {page.Number}", t));
        }
        return sheets;
    }

    public static void Write(IReadOnlyList<LPage> pages, string path)
    {
        var sheets = Sheets(pages);
        if (sheets.Count == 0) throw new ConviException("This PDF has no text convi can read, so there is nothing to put in cells.");

        using var doc = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook);
        var book = doc.AddWorkbookPart();
        book.Workbook = new Workbook(new Sheets());
        AddStyles(book);
        var list = book.Workbook.Sheets!;
        uint id = 1;
        foreach (var (name, table) in sheets)
        {
            var part = book.AddNewPart<WorksheetPart>();
            part.Worksheet = Sheet(table);
            part.Worksheet.Save();
            list.Append(new Sheet { Id = book.GetIdOfPart(part), SheetId = id++, Name = name.Length > 31 ? name[..31] : name });
        }
        book.Workbook.Save();
    }

    private static Worksheet Sheet(LTable table)
    {
        var cols = table.Columns;
        var data = new SheetData();
        // A first row of words over rows with numbers is a header: make it bold.
        var header = table.Cells.Length > 1 && table.Cells[0].All(c => !IsNumber(c)) && table.Cells.Skip(1).Any(r => r.Any(IsNumber));
        for (var r = 0; r < table.Cells.Length; r++)
        {
            var row = new Row { RowIndex = (uint)(r + 1) };
            for (var c = 0; c < table.Cells[r].Length; c++)
            {
                var text = table.Cells[r][c];
                if (text.Length == 0) continue;
                var cell = new Cell { CellReference = Ref(c, r) };
                if (Number(text) is { } n)
                {
                    cell.CellValue = new CellValue(n.ToString(CultureInfo.InvariantCulture));
                    cell.DataType = CellValues.Number;
                }
                else if (Percent(text) is { } pc)
                {
                    cell.CellValue = new CellValue(pc.ToString(CultureInfo.InvariantCulture));
                    cell.DataType = CellValues.Number;
                    cell.StyleIndex = 2;
                }
                else
                {
                    cell.DataType = CellValues.InlineString;
                    cell.InlineString = new InlineString(new Text(text) { Space = SpaceProcessingModeValues.Preserve });
                }
                if (header && r == 0) cell.StyleIndex = 1;
                row.Append(cell);
            }
            data.Append(row);
        }

        var columns = new Columns();
        for (var c = 0; c < cols; c++)
        {
            var longest = table.Cells.Max(r => c < r.Length ? r[c].Length : 0);
            columns.Append(new Column { Min = (uint)(c + 1), Max = (uint)(c + 1), Width = Math.Clamp(longest * 1.1 + 2, 6, 60), CustomWidth = true });
        }
        var sheet = new Worksheet();
        if (cols > 0) sheet.Append(columns);
        sheet.Append(data);
        return sheet;
    }

    internal static bool IsNumber(string text) => Number(text) is not null || Percent(text) is not null;

    /// <summary>"20.8%" is 0.208, shown as a percentage.</summary>
    internal static double? Percent(string text)
    {
        var t = text.Trim();
        return t.Length > 1 && t.EndsWith('%') && Number(t[..^1]) is { } n ? Math.Round(n / 100, 10) : null;
    }

    /// <summary>"1,234.50", "(12)" and "-7" are numbers; "007" and "12 kg" stay text.</summary>
    internal static double? Number(string text)
    {
        var t = text.Trim();
        if (t.Length == 0 || t.Length > 24 || !NumberRx().IsMatch(t)) return null;
        var negative = t.StartsWith('(') && t.EndsWith(')') || t.Contains('-');
        var digits = new string(t.Where(ch => char.IsDigit(ch) || ch == '.').ToArray());
        if (digits.Length > 1 && digits[0] == '0' && digits[1] != '.') return null;
        if (!double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return null;
        return negative ? -v : v;
    }

    private static string Ref(int col, int row)
    {
        var name = "";
        for (var c = col + 1; c > 0; c = (c - 1) / 26) name = (char)('A' + (c - 1) % 26) + name;
        return name + (row + 1);
    }

    private static void AddStyles(WorkbookPart book)
    {
        var part = book.AddNewPart<WorkbookStylesPart>();
        part.Stylesheet = new Stylesheet(
            new Fonts(new Font(new FontSize { Val = 11 }, new FontName { Val = "Calibri" }),
                      new Font(new Bold(), new FontSize { Val = 11 }, new FontName { Val = "Calibri" })) { Count = 2 },
            new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }), new Fill(new PatternFill { PatternType = PatternValues.Gray125 })) { Count = 2 },
            new Borders(new Border()) { Count = 1 },
            new CellFormats(new CellFormat(), new CellFormat { FontId = 1, ApplyFont = true },
                new CellFormat { NumberFormatId = 10, ApplyNumberFormat = true }) { Count = 3 });
        part.Stylesheet.Save();
    }
}
