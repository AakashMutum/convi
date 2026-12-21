using Convi.Core;
using Convi.Engines;
using NetVips;
using VImage = NetVips.Image;
using static Convi.Tests.TestImage;

namespace Convi.Tests;

internal static class TestImage
{
    /// <summary>Reads from memory so no file handle outlives the test folder.</summary>
    public static VImage Load(string path) => VImage.NewFromBuffer(File.ReadAllBytes(path));
}

/// <summary>Real conversions on generated files. Each test writes into its own temp folder.</summary>
public class ImageEngineTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("convi-img-").FullName;

    public void Dispose() => Directory.Delete(dir, true);

    internal static string MakePhoto(string dir, string name, int w = 1600, int h = 1000, bool alpha = false)
    {
        using var xyz = VImage.Xyz(w, h);
        using var r = (xyz[0] * (255.0 / w)).Cast(Enums.BandFormat.Uchar);
        using var g = (xyz[1] * (255.0 / h)).Cast(Enums.BandFormat.Uchar);
        using var noise = VImage.Gaussnoise(w, h, sigma: 25);
        using var b = (noise + 100).Cast(Enums.BandFormat.Uchar);
        using var rgb = r.Bandjoin(g, b).Copy(interpretation: Enums.Interpretation.Srgb);
        var path = Path.Combine(dir, name);
        if (alpha)
        {
            using var a = rgb.Bandjoin(200);
            a.WriteToFile(path);
        }
        else rgb.WriteToFile(path, name.EndsWith(".jpg") ? new VOption { { "Q", 95 } } : null);
        return path;
    }

    private EngineResult Run(string target, params string[] inputs) =>
        EngineHost.RunAsync(new JobRequest { Id = "t", TargetId = target, Inputs = inputs }).GetAwaiter().GetResult();

    [Theory]
    [InlineData("img.jpg", ".jpg")]
    [InlineData("img.webp", ".webp")]
    [InlineData("img.avif", ".avif")]
    [InlineData("img.gif", ".gif")]
    [InlineData("img.tiff", ".tif")]
    [InlineData("img.png", ".png")]
    public void Converts_between_raster_formats(string target, string ext)
    {
        var src = MakePhoto(dir, target == "img.png" ? "p.jpg" : "p.png", 640, 400);
        var result = Run(target, src);
        var output = Assert.Single(result.Outputs);
        Assert.EndsWith(ext, output);
        using var back = Load(output);
        Assert.Equal(640, back.Width);
        Assert.Equal(400, back.Height);
        Assert.True(File.Exists(src), "the source must never be touched");
    }

    [Fact]
    public void Writes_bmp_and_reads_it_back()
    {
        var src = MakePhoto(dir, "p.png", 300, 200, alpha: true);
        var bmp = Assert.Single(Run("img.bmp", src).Outputs);
        var bytes = File.ReadAllBytes(bmp);
        Assert.Equal((byte)'B', bytes[0]);
        Assert.Equal(54 + 300 * 200 * 4, bytes.Length);
        // and BMP is accepted as an input again (through WIC)
        var png = Assert.Single(Run("img.png", bmp).Outputs);
        using var back = Load(png);
        Assert.Equal(300, back.Width);
    }

    [Fact]
    public void Writes_multi_size_ico()
    {
        var src = MakePhoto(dir, "logo.png", 512, 300, alpha: true);
        var ico = Assert.Single(Run("img.ico", src).Outputs);
        var bytes = File.ReadAllBytes(ico);
        Assert.Equal(1, BitConverter.ToInt16(bytes, 2)); // type: icon
        Assert.Equal(7, BitConverter.ToInt16(bytes, 4)); // 16..256
    }

    [Fact]
    public void Compress_gets_under_the_limit()
    {
        var src = MakePhoto(dir, "big.png", 3000, 2000);
        Assert.True(new FileInfo(src).Length > 2_000_000);
        var out1 = Assert.Single(Run("tool.compress-500kb", src).Outputs);
        Assert.True(new FileInfo(out1).Length <= 500_000);
        Assert.EndsWith(" small.jpg", out1);
    }

    [Fact]
    public void Resize_halves_and_keeps_format()
    {
        var src = MakePhoto(dir, "p.jpg", 800, 600);
        var output = Assert.Single(Run("tool.resize-50", src).Outputs);
        Assert.EndsWith("p 50%.jpg", output);
        using var img = Load(output);
        Assert.Equal(400, img.Width);
    }

    [Fact]
    public void Rotate_swaps_dimensions()
    {
        var src = MakePhoto(dir, "p.png", 300, 100);
        using var img = Load(Assert.Single(Run("tool.rotate-90", src).Outputs));
        Assert.Equal(100, img.Width);
        Assert.Equal(300, img.Height);
    }

    [Fact]
    public void Repeated_conversion_never_overwrites()
    {
        var src = MakePhoto(dir, "p.png", 64, 64);
        var a = Assert.Single(Run("img.webp", src).Outputs);
        var b = Assert.Single(Run("img.webp", src).Outputs);
        Assert.EndsWith("p.webp", a);
        Assert.EndsWith("p (2).webp", b);
        Assert.Empty(Directory.GetFiles(dir, "*" + OutputPaths.TempSuffix + "*"));
    }

    [Fact]
    public void Svg_rasterizes()
    {
        var svg = Path.Combine(dir, "icon.svg");
        File.WriteAllText(svg, """<svg xmlns="http://www.w3.org/2000/svg" width="64" height="32"><rect width="64" height="32" fill="#3D8D7A"/></svg>""");
        using var img = Load(Assert.Single(Run("img.png", svg).Outputs));
        Assert.Equal(128, img.Width); // rendered at 2x
    }

    [Fact]
    public void Broken_file_gives_a_clear_error()
    {
        var bad = Path.Combine(dir, "broken.png");
        File.WriteAllText(bad, "not an image");
        var ex = Assert.ThrowsAny<Exception>(() => Run("img.jpg", bad));
        Assert.Contains("broken.png", ex.Message);
        Assert.Single(Directory.GetFiles(dir)); // nothing half-written left behind
    }
}

public class PdfEngineTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("convi-pdf-").FullName;

    public void Dispose() => Directory.Delete(dir, true);

    private EngineResult Run(string target, params string[] inputs) =>
        EngineHost.RunAsync(new JobRequest { Id = "t", TargetId = target, Inputs = inputs }).GetAwaiter().GetResult();

    private string TextPdf(string name, params string[] pages)
    {
        PdfSharp.Fonts.GlobalFontSettings.UseWindowsFontsUnderWindows = true;
        var path = Path.Combine(dir, name);
        using var doc = new PdfSharp.Pdf.PdfDocument();
        var font = new PdfSharp.Drawing.XFont("Arial", 20);
        foreach (var text in pages)
        {
            var page = doc.AddPage();
            using var gfx = PdfSharp.Drawing.XGraphics.FromPdfPage(page);
            gfx.DrawString(text, font, PdfSharp.Drawing.XBrushes.Black, 72, 100);
        }
        doc.Save(path);
        return path;
    }

    [Fact]
    public void Images_become_one_pdf_and_pages_render_back()
    {
        var a = ImageEngineTests.MakePhoto(dir, "a.jpg", 800, 600);
        var b = ImageEngineTests.MakePhoto(dir, "b.png", 400, 400, alpha: true);
        var pdf = Assert.Single(Run("tool.images-pdf", a, b).Outputs);
        using (var doc = PdfSharp.Pdf.IO.PdfReader.Open(pdf, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import))
            Assert.Equal(2, doc.PageCount);

        var pngs = Run("pdf.png", pdf).Outputs;
        Assert.Equal(2, pngs.Length);
        Assert.EndsWith("page 1.png", pngs[0]);
    }

    [Fact]
    public void Merges_splits_and_rotates()
    {
        var one = TextPdf("one.pdf", "first");
        var two = TextPdf("two.pdf", "second", "third");
        var merged = Assert.Single(Run("tool.pdf-merge", one, two).Outputs);
        using (var doc = PdfSharp.Pdf.IO.PdfReader.Open(merged, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import))
            Assert.Equal(3, doc.PageCount);

        Assert.Equal(3, Run("tool.pdf-split", merged).Outputs.Length);

        var rotated = Assert.Single(Run("tool.pdf-rotate", two).Outputs);
        using var r = PdfSharp.Pdf.IO.PdfReader.Open(rotated, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import);
        Assert.All(r.Pages.Cast<PdfSharp.Pdf.PdfPage>(), p => Assert.Equal(90, p.Rotate));
    }

    [Fact]
    public void Extracts_text()
    {
        var pdf = TextPdf("letter.pdf", "Hello from convi");
        var txt = Assert.Single(Run("pdf.txt", pdf).Outputs);
        Assert.Contains("Hello from convi", File.ReadAllText(txt));
    }
}

public class DocumentEngineTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("convi-doc-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(dir, true); } catch { /* Edge can hold a file briefly */ }
    }

    [Fact]
    public async Task Markdown_to_html()
    {
        var md = Path.Combine(dir, "notes.md");
        File.WriteAllText(md, "# Title\n\n| a | b |\n|---|---|\n| 1 | 2 |\n");
        var html = Assert.Single((await EngineHost.RunAsync(new JobRequest { Id = "t", TargetId = "md.html", Inputs = [md] })).Outputs);
        var text = File.ReadAllText(html);
        Assert.Contains("<h1", text);
        Assert.Contains("<table>", text);
    }

    [Fact]
    public async Task Markdown_to_pdf_with_edge()
    {
        if (DocumentEngine.FindEdge() is null) return; // Edge ships with Windows 10 and 11
        var md = Path.Combine(dir, "notes.md");
        File.WriteAllText(md, "# Printed by convi\n\nSome text.");
        var pdf = Assert.Single((await EngineHost.RunAsync(new JobRequest { Id = "t", TargetId = "md.pdf", Inputs = [md] })).Outputs);
        Assert.StartsWith("%PDF", File.ReadAllText(pdf)[..4]);
    }
}

public class MediaPlanTests
{
    private const string Sample = """
        Input #0, mov,mp4,m4a,3gp,3g2,mj2, from 'clip.mp4':
          Duration: 00:01:30.50, start: 0.000000, bitrate: 5000 kb/s
          Stream #0:0[0x1](und): Video: h264 (High) (avc1 / 0x31637661), yuv420p(tv, bt709, progressive), 1920x1080 [SAR 1:1 DAR 16:9], 4800 kb/s, 29.97 fps, 29.97 tbr, 30k tbn (default)
          Stream #0:1[0x2](und): Audio: aac (LC) (mp4a / 0x6134706D), 48000 Hz, stereo, fltp, 192 kb/s (default)
        """;

    private static readonly JobRequest Job = new() { Id = "t", TargetId = "vid.mp4", Inputs = [@"C:\v\clip.mp4"], OutputFolder = Path.GetTempPath() };

    [Fact]
    public void Parses_ffmpeg_stream_info()
    {
        var info = MediaEngine.ParseInfo(Sample);
        Assert.Equal(TimeSpan.FromSeconds(90.5), info.Duration);
        Assert.Equal(1920, info.Width);
        Assert.Equal(1080, info.Height);
        Assert.Equal(29.97, info.Fps, 2);
        Assert.True(info.HasAudio);
    }

    [Fact]
    public void Prefers_the_gpu_encoder()
    {
        var plan = MediaEngine.BuildPlan(Job, TargetCatalog.Get("vid.mp4"), Job.Inputs[0], MediaEngine.ParseInfo(Sample),
            Encoders.Fixed("h264_nvenc", "h264_mf", "libopenh264"));
        Assert.Equal("h264_nvenc", plan.Engine);
        Assert.Contains("+faststart", plan.Args);
    }

    [Fact]
    public void Falls_back_to_software()
    {
        var plan = MediaEngine.BuildPlan(Job, TargetCatalog.Get("vid.webm"), Job.Inputs[0], MediaEngine.ParseInfo(Sample),
            Encoders.Fixed("libopenh264", "libsvtav1", "libvpx-vp9"));
        Assert.Equal("libsvtav1", plan.Engine);
    }

    [Fact]
    public void Size_target_budget_fits()
    {
        var plan = MediaEngine.BuildPlan(Job, TargetCatalog.Get("tool.video-10mb"), Job.Inputs[0], MediaEngine.ParseInfo(Sample),
            Encoders.Fixed("h264_qsv"));
        var kbps = int.Parse(plan.Args[Array.IndexOf(plan.Args, "-b:v") + 1].TrimEnd('k'));
        // video + 96k audio over 90.5 s must stay under 10 MB
        Assert.True((kbps + 96) * 1000 / 8.0 * 90.5 < 10_000_000);
    }

    private const string Mkv = """
        Input #0, matroska,webm, from 'clip.mkv':
          Metadata:
            title           : clip.mkv
          Duration: 00:00:10.00, start: 0.000000, bitrate: 3000 kb/s
          Stream #0:0: Video: h264 (High), yuv420p(progressive), 1280x720 [SAR 1:1 DAR 16:9], 23.98 fps, 23.98 tbr, 1k tbn (default)
          Stream #0:1: Audio: aac (LC), 48000 Hz, stereo, fltp (default)
          Stream #0:2: Video: mjpeg (Baseline), yuvj420p(pc), 600x600, 90k tbr, 90k tbn (attached pic)
        """;

    [Fact]
    public void Video_keeps_the_source_frame_rate_steady_and_drops_the_old_title()
    {
        var plan = MediaEngine.BuildPlan(Job, TargetCatalog.Get("vid.mp4"), Job.Inputs[0], MediaEngine.ParseInfo(Mkv), Encoders.Fixed("h264_amf"));
        var args = string.Join(' ', plan.Args);
        Assert.Contains("-fps_mode cfr -r 24000/1001", args);
        Assert.Contains("-metadata title=", args);
        Assert.Contains("-map 0:V:0", args); // not the cover picture
    }

    [Fact]
    public void Gif_never_buffers_the_whole_video()
    {
        // split + palettegen + paletteuse in one command keeps every frame in memory until the end.
        var plan = MediaEngine.BuildPlan(Job, TargetCatalog.Get("vid.gif"), Job.Inputs[0], MediaEngine.ParseInfo(Mkv), Encoders.Fixed("h264_mf"));
        Assert.DoesNotContain(plan.Args, a => a.Contains("split") || a.Contains("palettegen"));
        Assert.Contains(MediaEngine.GifPalette(), a => a.Contains("palettegen"));
    }

    [Theory]
    [InlineData(29.97, "30000/1001")]
    [InlineData(59.94, "60000/1001")]
    [InlineData(25, "25")]
    [InlineData(1000, null)]
    [InlineData(2, null)]
    public void Frame_rates_are_exact(double fps, string? expected) => Assert.Equal(expected, MediaEngine.ExactRate(fps));

    [Fact]
    public void Unknown_frame_rate_is_left_alone()
    {
        var info = MediaEngine.ParseInfo(Mkv.Replace("23.98 fps, 23.98 tbr", "1k tbr"));
        Assert.Null(info.Rate);
        Assert.Empty(MediaEngine.Cfr(info));
    }

    [Fact]
    public void Mkv_tries_stream_copy_first()
    {
        var plan = MediaEngine.BuildPlan(Job, TargetCatalog.Get("vid.mkv"), Job.Inputs[0], MediaEngine.ParseInfo(Sample), Encoders.Fixed("h264_mf"));
        Assert.Equal("stream copy", plan.Engine);
        Assert.NotNull(plan.Fallback);
    }
}
