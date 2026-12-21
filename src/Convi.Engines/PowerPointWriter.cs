using System.Globalization;
using System.Security;
using System.Text;
using DocumentFormat.OpenXml.Packaging;

namespace Convi.Engines;

/// <summary>
/// Writes one slide per page. Text becomes editable text boxes at the place it had on the
/// page, pictures are separate pictures, and lines, shapes and fills are kept as a
/// picture behind everything (the page drawn without its text and pictures).
/// </summary>
internal static class PowerPointWriter
{
    private const long Emu = 12700;
    private const string P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    /// <param name="backgrounds">For each page, its drawings without text and pictures as PNG, or null.</param>
    public static void Write(IReadOnlyList<LPage> pages, IReadOnlyList<byte[]?> backgrounds, string path)
    {
        var first = pages[0];
        // PowerPoint allows slides from 1 to 56 inches on a side.
        var slideW = (long)Math.Clamp(first.Width * Emu, 914400, 51206400);
        var slideH = (long)Math.Clamp(first.Height * Emu, 914400, 51206400);

        using var doc = PresentationDocument.Create(path, DocumentFormat.OpenXml.PresentationDocumentType.Presentation);
        var pres = doc.AddPresentationPart();
        var master = pres.AddNewPart<SlideMasterPart>("rId1");
        var layout = master.AddNewPart<SlideLayoutPart>("rId1");
        var theme = master.AddNewPart<ThemePart>("rId2");
        layout.AddPart(master, "rId1");
        pres.AddPart(theme, "rId2");
        Feed(theme, Theme);
        Feed(master, Master);
        Feed(layout, Layout);

        var slideIds = new StringBuilder();
        for (var i = 0; i < pages.Count; i++)
        {
            var slide = pres.AddNewPart<SlidePart>($"rId{i + 10}");
            slide.AddPart(layout, "rId1");
            Feed(slide, Slide(slide, pages[i], i < backgrounds.Count ? backgrounds[i] : null, slideW, slideH));
            slideIds.Append($"<p:sldId id=\"{256 + i}\" r:id=\"rId{i + 10}\"/>");
        }

        Feed(pres, $"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <p:presentation xmlns:a="{A}" xmlns:r="{R}" xmlns:p="{P}" saveSubsetFonts="1">
              <p:sldMasterIdLst><p:sldMasterId id="2147483648" r:id="rId1"/></p:sldMasterIdLst>
              <p:sldIdLst>{slideIds}</p:sldIdLst>
              <p:sldSz cx="{slideW}" cy="{slideH}"/>
              <p:notesSz cx="6858000" cy="9144000"/>
              <p:defaultTextStyle><a:lvl1pPr><a:defRPr lang="en-US"/></a:lvl1pPr></p:defaultTextStyle>
            </p:presentation>
            """);
    }

    private static string Slide(SlidePart part, LPage page, byte[]? background, long slideW, long slideH)
    {
        // Pages of another size than the first are scaled to fit the slide.
        var k = Math.Min(slideW / (page.Width * Emu), slideH / (page.Height * Emu)) * Emu;
        long X(double v) => (long)Math.Round(v * k);
        var shapes = new StringBuilder();
        var id = 2;

        if (background is not null)
            shapes.Append(Picture(part, background, id++, "Drawings", 0, 0, X(page.Width), X(page.Height)));
        foreach (var image in page.Images)
            shapes.Append(Picture(part, image.Png, id++, $"Picture {id}", X(image.Box.X), X(image.Box.Y), X(image.Box.W), X(image.Box.H)));

        foreach (var block in page.AllBlocks)
        {
            var box = block.Box;
            var paragraphs = new StringBuilder();
            for (var li = 0; li < block.Lines.Count; li++)
            {
                var line = block.Lines[li];
                // Line pitch from where the next line starts, so lines land where they were.
                var pitch = li + 1 < block.Lines.Count ? block.Lines[li + 1].Box.Y - line.Box.Y : line.Box.H * 1.2;
                if (pitch <= 0 || pitch > line.Size * 3) pitch = Math.Max(line.Size * 1.2, 1);
                var indent = X(line.Box.X - box.X);
                paragraphs.Append($"<a:p><a:pPr marL=\"{indent}\" indent=\"0\"><a:lnSpc><a:spcPts val=\"{(int)Math.Round(pitch * k / Emu * 100)}\"/></a:lnSpc><a:spcBef><a:spcPts val=\"0\"/></a:spcBef></a:pPr>");
                foreach (var run in Runs(line))
                {
                    var size = (int)Math.Round(Math.Clamp(run.Size * k / Emu, 1, 400) * 100);
                    paragraphs.Append($"<a:r><a:rPr lang=\"en-US\" sz=\"{size}\"{(run.Bold ? " b=\"1\"" : "")}{(run.Italic ? " i=\"1\"" : "")} dirty=\"0\">" +
                        $"<a:solidFill><a:srgbClr val=\"{run.Color}\"/></a:solidFill><a:latin typeface=\"Calibri\"/></a:rPr><a:t>{Esc(run.Text)}</a:t></a:r>");
                }
                paragraphs.Append("</a:p>");
            }
            // A little extra room, because Calibri is rarely the same width as the original font.
            shapes.Append($"""
                <p:sp><p:nvSpPr><p:cNvPr id="{id}" name="Text {id}"/><p:cNvSpPr txBox="1"/><p:nvPr/></p:nvSpPr>
                <p:spPr><a:xfrm><a:off x="{X(box.X)}" y="{X(box.Y - block.Size * 0.15)}"/><a:ext cx="{X(box.W * 1.08 + 4)}" cy="{X(box.H + block.Size * 0.3)}"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom><a:noFill/></p:spPr>
                <p:txBody><a:bodyPr wrap="none" lIns="0" tIns="0" rIns="0" bIns="0" rtlCol="0"><a:noAutofit/></a:bodyPr><a:lstStyle/>{paragraphs}</p:txBody></p:sp>
                """);
            id++;
        }

        return $"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <p:sld xmlns:a="{A}" xmlns:r="{R}" xmlns:p="{P}">
              <p:cSld><p:spTree>
                <p:nvGrpSpPr><p:cNvPr id="1" name=""/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>
                <p:grpSpPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="0" cy="0"/><a:chOff x="0" y="0"/><a:chExt cx="0" cy="0"/></a:xfrm></p:grpSpPr>
                {shapes}
              </p:spTree></p:cSld>
              <p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr>
            </p:sld>
            """;
    }

    private static IEnumerable<(string Text, double Size, bool Bold, bool Italic, string Color)> Runs(LLine line)
    {
        var words = line.Words;
        var i = 0;
        while (i < words.Count)
        {
            var look = words[i];
            var sb = new StringBuilder();
            var j = i;
            while (j < words.Count && words[j].Bold == look.Bold && words[j].Italic == look.Italic && words[j].Color == look.Color && Math.Abs(words[j].Size - look.Size) < 0.6)
            {
                if (j > 0) sb.Append(' ');
                sb.Append(words[j].Text);
                j++;
            }
            yield return (sb.ToString(), look.Size, look.Bold, look.Italic, look.Color);
            i = j;
        }
    }

    private static string Picture(SlidePart part, byte[] png, int id, string name, long x, long y, long cx, long cy)
    {
        var image = part.AddImagePart(ImagePartType.Png);
        using (var ms = new MemoryStream(png)) image.FeedData(ms);
        var rel = part.GetIdOfPart(image);
        return $"""
            <p:pic><p:nvPicPr><p:cNvPr id="{id}" name="{Esc(name)}"/><p:cNvPicPr><a:picLocks noChangeAspect="1"/></p:cNvPicPr><p:nvPr/></p:nvPicPr>
            <p:blipFill><a:blip r:embed="{rel}"/><a:stretch><a:fillRect/></a:stretch></p:blipFill>
            <p:spPr><a:xfrm><a:off x="{x}" y="{y}"/><a:ext cx="{Math.Max(cx, 1)}" cy="{Math.Max(cy, 1)}"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></p:spPr></p:pic>
            """;
    }

    private static string Esc(string s)
    {
        // XML 1.0 forbids most control characters; PDFs sometimes contain them.
        var clean = new string(s.Where(c => c == '\t' || c >= ' ').ToArray());
        return SecurityElement.Escape(clean) ?? "";
    }

    private static void Feed(OpenXmlPart part, string xml)
    {
        using var ms = new MemoryStream(new UTF8Encoding(false).GetBytes(xml.TrimStart()));
        part.FeedData(ms);
    }

    private const string Master = $"""
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <p:sldMaster xmlns:a="{A}" xmlns:r="{R}" xmlns:p="{P}">
          <p:cSld><p:bg><p:bgRef idx="1001"><a:schemeClr val="bg1"/></p:bgRef></p:bg><p:spTree>
            <p:nvGrpSpPr><p:cNvPr id="1" name=""/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>
            <p:grpSpPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="0" cy="0"/><a:chOff x="0" y="0"/><a:chExt cx="0" cy="0"/></a:xfrm></p:grpSpPr>
          </p:spTree></p:cSld>
          <p:clrMap bg1="lt1" tx1="dk1" bg2="lt2" tx2="dk2" accent1="accent1" accent2="accent2" accent3="accent3" accent4="accent4" accent5="accent5" accent6="accent6" hlink="hlink" folHlink="folHlink"/>
          <p:sldLayoutIdLst><p:sldLayoutId id="2147483649" r:id="rId1"/></p:sldLayoutIdLst>
          <p:txStyles><p:titleStyle/><p:bodyStyle/><p:otherStyle/></p:txStyles>
        </p:sldMaster>
        """;

    private const string Layout = $"""
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <p:sldLayout xmlns:a="{A}" xmlns:r="{R}" xmlns:p="{P}" type="blank" preserve="1">
          <p:cSld name="Blank"><p:spTree>
            <p:nvGrpSpPr><p:cNvPr id="1" name=""/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>
            <p:grpSpPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="0" cy="0"/><a:chOff x="0" y="0"/><a:chExt cx="0" cy="0"/></a:xfrm></p:grpSpPr>
          </p:spTree></p:cSld>
          <p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr>
        </p:sldLayout>
        """;

    private const string Theme = $"""
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <a:theme xmlns:a="{A}" name="convi">
          <a:themeElements>
            <a:clrScheme name="convi">
              <a:dk1><a:srgbClr val="000000"/></a:dk1><a:lt1><a:srgbClr val="FFFFFF"/></a:lt1>
              <a:dk2><a:srgbClr val="1F2A28"/></a:dk2><a:lt2><a:srgbClr val="FFFACD"/></a:lt2>
              <a:accent1><a:srgbClr val="3D8D7A"/></a:accent1><a:accent2><a:srgbClr val="ED7D31"/></a:accent2>
              <a:accent3><a:srgbClr val="A5A5A5"/></a:accent3><a:accent4><a:srgbClr val="FFC000"/></a:accent4>
              <a:accent5><a:srgbClr val="4472C4"/></a:accent5><a:accent6><a:srgbClr val="70AD47"/></a:accent6>
              <a:hlink><a:srgbClr val="0563C1"/></a:hlink><a:folHlink><a:srgbClr val="954F72"/></a:folHlink>
            </a:clrScheme>
            <a:fontScheme name="convi">
              <a:majorFont><a:latin typeface="Calibri"/><a:ea typeface=""/><a:cs typeface=""/></a:majorFont>
              <a:minorFont><a:latin typeface="Calibri"/><a:ea typeface=""/><a:cs typeface=""/></a:minorFont>
            </a:fontScheme>
            <a:fmtScheme name="convi">
              <a:fillStyleLst><a:solidFill><a:schemeClr val="phClr"/></a:solidFill><a:solidFill><a:schemeClr val="phClr"/></a:solidFill><a:solidFill><a:schemeClr val="phClr"/></a:solidFill></a:fillStyleLst>
              <a:lnStyleLst><a:ln w="6350"><a:solidFill><a:schemeClr val="phClr"/></a:solidFill></a:ln><a:ln w="12700"><a:solidFill><a:schemeClr val="phClr"/></a:solidFill></a:ln><a:ln w="19050"><a:solidFill><a:schemeClr val="phClr"/></a:solidFill></a:ln></a:lnStyleLst>
              <a:effectStyleLst><a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle></a:effectStyleLst>
              <a:bgFillStyleLst><a:solidFill><a:schemeClr val="phClr"/></a:solidFill><a:solidFill><a:schemeClr val="phClr"/></a:solidFill><a:solidFill><a:schemeClr val="phClr"/></a:solidFill></a:bgFillStyleLst>
            </a:fmtScheme>
          </a:themeElements>
        </a:theme>
        """;
}
