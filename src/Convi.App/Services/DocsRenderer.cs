using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Rectangle = System.Windows.Shapes.Rectangle;
using Convi.App.Views;
using Convi.Core;
using NetVips;
using VImage = NetVips.Image;

namespace Convi.App.Services;

/// <summary>
/// Developer tool behind "convi --render-docs [folder]": runs real
/// conversions on generated sample files and renders the app's own windows to
/// PNG for the README, in light and dark.
/// </summary>
public static class DocsRenderer
{
    public static async void Run(App app, string folder)
    {
        try
        {
            folder = Path.GetFullPath(folder);
            Directory.CreateDirectory(folder);
            var samples = Path.Combine(Path.GetTempPath(), "convi-samples");
            if (Directory.Exists(samples)) Directory.Delete(samples, true);
            Directory.CreateDirectory(samples);
            var photos = MakeSamples(samples);
            // Solid backgrounds for the regular shots; glass gets its own, captured from the screen.
            ThemeService.Apply(ThemeChoice.Light, Palettes.DefaultId, glass: false);

            var main = app.MainWin;
            main.Left = -20000;
            main.Top = 0;
            main.Show();
            ThemeService.StyleTitleBar(main);

            // Real work for the activity list.
            var webp = app.Jobs.Run(TargetCatalog.Get("img.webp"), photos)!;
            var avif = app.Jobs.Run(TargetCatalog.Get("img.avif"), photos.Take(1).ToList())!;
            var pdf = app.Jobs.Run(TargetCatalog.Get("tool.images-pdf"), photos)!;
            var small = app.Jobs.Run(TargetCatalog.Get("tool.compress-500kb"), photos.Skip(1).Take(1).ToList())!;
            foreach (var b in new[] { webp, avif, pdf, small })
                while (!b.IsFinished) await Task.Delay(50);
            await Task.Delay(300);
            app.Toast.Hide();

            main.SetFiles(photos);
            foreach (var dark in new[] { false, true })
            {
                ThemeService.Apply(dark ? ThemeChoice.Dark : ThemeChoice.Light);
                var suffix = dark ? "dark" : "light";
                await Settle();
                Save(main, Path.Combine(folder, $"main-{suffix}.png"));

                var wheel = new WheelWindow(app.IsAvailable);
                var canvas = wheel.Showcase(photos, TargetMode.Convert, 2);
                wheel.Left = -20000;
                wheel.Show();
                await Settle();
                Save(canvas, Path.Combine(folder, $"wheel-{suffix}.png"));
                wheel.Showcase(photos, TargetMode.Tools, 0);
                await Settle();
                Save(canvas, Path.Combine(folder, $"wheel-tools-{suffix}.png"));
                wheel.Close();

                app.Toast.Follow(webp);
                app.Toast.Left = -20000;
                await Settle();
                Save(app.Toast, Path.Combine(folder, $"toast-{suffix}.png"));
                app.Toast.Hide();
            }

            ThemeService.Apply(ThemeChoice.Light);
            main.SetFiles([]);
            await Settle();
            Save(main, Path.Combine(folder, "main-empty.png"));

            var settings = new SettingsWindow(app) { Left = -20000, Top = 0 };
            settings.Show();
            await Settle();
            // The whole settings page, not just what fits in the scroll view.
            SaveElement(settings.Body, Path.Combine(folder, "settings.png"), settings.Background, new Thickness(24, 18, 24, 18));
            settings.Close();

            await RenderThemes(main, photos, folder);
            await RenderWheelGif(app, photos, folder);
            await RenderBanner(app, photos, folder);
            await RenderStudio(app, photos, samples, folder);
            ThemeService.Apply(ThemeChoice.Light, Palettes.DefaultId, glass: false);

            Console.WriteLine("Rendered screenshots to " + folder);
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(folder, "render-error.txt"), ex.ToString());
        }
        finally
        {
            app.Quit();
        }
    }

    /// <summary>The main window in four colour schemes, two light and two dark, in one picture.</summary>
    private static async Task RenderThemes(MainWindow main, List<string> photos, string folder)
    {
        main.SetFiles(photos);
        (string Id, bool Dark)[] looks = [("ocean", false), ("plum", true), ("ember", false), ("forest", true)];
        var shots = new List<BitmapSource>();
        foreach (var (id, dark) in looks)
        {
            ThemeService.Apply(dark ? ThemeChoice.Dark : ThemeChoice.Light, id, glass: false);
            await Settle();
            var root = (FrameworkElement)VisualTreeHelper.GetChild(main, 0);
            var bmp = new RenderTargetBitmap((int)root.ActualWidth * 2, (int)root.ActualHeight * 2, 192, 192, PixelFormats.Pbgra32);
            bmp.Render(root);
            bmp.Freeze();
            shots.Add(bmp);
        }
        const double gap = 16;
        var cellW = shots[0].Width / 2;
        var cellH = shots[0].Height / 2;
        var w = cellW * 2 + gap * 3;
        var h = cellH * 2 + gap * 3;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            for (var i = 0; i < shots.Count; i++)
            {
                var r = new Rect(gap + (i % 2) * (cellW + gap), gap + (i / 2) * (cellH + gap), cellW, cellH);
                dc.PushClip(new RectangleGeometry(r, 12, 12));
                dc.DrawImage(shots[i], r);
                dc.Pop();
                dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(40, 0, 0, 0)), 1), r, 12, 12);
            }
        }
        Write(w, h, bmp => bmp.Render(dv), Path.Combine(folder, "themes.png"));
        ThemeService.Apply(ThemeChoice.Light, Palettes.DefaultId, glass: false);
    }

    /// <summary>
    /// An animated GIF of the wheel: it opens, the pointer moves round the
    /// slices, Shift switches to Tools. Every frame is the real wheel drawn by the app.
    /// </summary>
    private static async Task RenderWheelGif(App app, List<string> photos, string folder)
    {
        var wheel = new WheelWindow(app.IsAvailable);
        wheel.Configure(Settings.DefaultWheelRadius, 0);
        wheel.Left = -20000;
        wheel.Show();
        var frames = new List<(byte[] Png, int Ms)>();
        var backdrop = new LinearGradientBrush(Color.FromRgb(0xE9, 0xF2, 0xEE), Color.FromRgb(0xFF, 0xFA, 0xCD), 45);
        backdrop.Freeze();

        async Task Frame(TargetMode mode, int hover, double zoom, int ms)
        {
            var canvas = wheel.Showcase(photos, mode, hover);
            canvas.RenderTransformOrigin = new Point(0.5, 0.5);
            canvas.LayoutTransform = Transform.Identity;
            wheel.ShowcaseZoom(zoom);
            await Settle();
            var size = canvas.Width;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(backdrop, null, new Rect(0, 0, size, size));
                dc.DrawRectangle(new VisualBrush(canvas), null, new Rect(0, 0, size, size));
            }
            var bmp = new RenderTargetBitmap((int)(size * 1.5), (int)(size * 1.5), 144, 144, PixelFormats.Pbgra32);
            bmp.Render(dv);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var ms2 = new MemoryStream();
            enc.Save(ms2);
            frames.Add((ms2.ToArray(), ms));
        }

        foreach (var z in new[] { 0.86, 0.94, 1.01, 1.0 }) await Frame(TargetMode.Convert, -1, z, 40);
        await Frame(TargetMode.Convert, -1, 1, 500);
        foreach (var i in new[] { 0, 1, 2, 3 }) await Frame(TargetMode.Convert, i, 1, 550);
        await Frame(TargetMode.Tools, -1, 1, 600);
        foreach (var i in new[] { 0, 1, 4 }) await Frame(TargetMode.Tools, i, 1, 550);
        await Frame(TargetMode.Actions, 1, 1, 900);
        wheel.Close();

        var images = frames.Select(f => VImage.NewFromBuffer(f.Png).Flatten()).ToArray();
        using var strip = VImage.Arrayjoin(images, across: 1);
        using var gif = strip.Mutate(m =>
        {
            m.Set(GValue.GIntType, "page-height", images[0].Height);
            m.Set(GValue.ArrayIntType, "delay", frames.Select(f => f.Ms).ToArray());
            m.Set(GValue.GIntType, "loop", 0);
        });
        gif.Gifsave(Path.Combine(folder, "wheel.gif"), effort: 7, bitdepth: 8);
        foreach (var i in images) i.Dispose();
    }

    /// <summary>The README banner, drawn with the app's own logo and a real wheel.</summary>
    private static async Task RenderBanner(App app, List<string> photos, string folder)
    {
        const double W = 1280, H = 400;
        var teal = Color.FromRgb(0x3D, 0x8D, 0x7A);
        var deep = Color.FromRgb(0x1F, 0x4E, 0x43);
        var chiffon = Color.FromRgb(0xFF, 0xFA, 0xCD);

        var wheel = new WheelWindow(app.IsAvailable);
        wheel.Configure(Settings.DefaultWheelRadius, 0);
        wheel.Left = -20000;
        wheel.Show();
        var canvas = wheel.Showcase(photos, TargetMode.Convert, 2);
        await Settle();

        var root = new Grid { Width = W, Height = H, ClipToBounds = true };
        root.Background = new LinearGradientBrush(teal, deep, new Point(0, 0), new Point(1, 1));
        // Soft chiffon glows behind the text and the wheel.
        foreach (var (x, y, r, a) in new[] { (180.0, 60.0, 260.0, 0.16), (1010.0, 210.0, 300.0, 0.20), (620.0, 420.0, 200.0, 0.10) })
        {
            var glow = new System.Windows.Shapes.Ellipse
            {
                Width = r * 2, Height = r * 2, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(x - r, y - r, 0, 0),
                Fill = new RadialGradientBrush(Color.FromArgb((byte)(a * 255), chiffon.R, chiffon.G, chiffon.B), Color.FromArgb(0, chiffon.R, chiffon.G, chiffon.B)),
            };
            root.Children.Add(glow);
        }

        var text = new StackPanel { Margin = new Thickness(72, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Width = 640, HorizontalAlignment = HorizontalAlignment.Left };
        var title = new StackPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(new System.Windows.Controls.Image { Source = new BitmapImage(new Uri("pack://application:,,,/Assets/convi.png")), Width = 76, Height = 76, Margin = new Thickness(0, 0, 18, 0) });
        title.Children.Add(new TextBlock { Text = "convi", FontSize = 84, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(chiffon), FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -10, 0, 0) });
        text.Children.Add(title);
        text.Children.Add(new TextBlock { Text = "Drag a file. Tap Shift. Drop it on a format.", FontSize = 30, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(chiffon), Margin = new Thickness(4, 14, 0, 0), FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI") });
        text.Children.Add(new TextBlock { Text = "A fast, private file converter for Windows. Images, PDFs, Office, video and audio, converted on your own PC.", FontSize = 19, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromArgb(225, chiffon.R, chiffon.G, chiffon.B)), Margin = new Thickness(4, 12, 0, 0) });
        var chips = new WrapPanel { Margin = new Thickness(0, 22, 0, 0) };
        foreach (var c in new[] { "Offline", "GPU video", "Never overwrites", "Undo" })
        {
            chips.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(40, 255, 250, 205)), BorderBrush = new SolidColorBrush(Color.FromArgb(110, 255, 250, 205)),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(14, 5, 14, 6), Margin = new Thickness(4, 0, 6, 0),
                Child = new TextBlock { Text = c, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(chiffon) },
            });
        }
        text.Children.Add(chips);
        root.Children.Add(text);

        var wheelImage = new Rectangle { Width = canvas.Width * 1.08, Height = canvas.Height * 1.08, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 70, 0), Fill = new VisualBrush(canvas) };
        root.Children.Add(wheelImage);

        root.Measure(new Size(W, H));
        root.Arrange(new Rect(0, 0, W, H));
        root.UpdateLayout();
        await Settle();
        Write(W, H, bmp => bmp.Render(root), Path.Combine(folder, "banner.png"));
        wheel.Close();
    }

    /// <summary>The merge screen with a Markdown file, a photo and a 3-page PDF, in both views, then a real merge.</summary>
    private static async Task RenderStudio(App app, List<string> photos, string samples, string folder)
    {
        ThemeService.Apply(ThemeChoice.Light, Palettes.DefaultId, glass: false);
        var notes = Path.Combine(samples, "project notes.md");
        File.WriteAllText(notes, "# Project notes\n\nMerged by convi with a scanned receipt and two photos.\n\n| Item | Cost |\n|---|---|\n| Train | 420 |\n| Hotel | 2,800 |\n");
        var scans = app.Jobs.Run(TargetCatalog.Get("tool.images-pdf"), photos)!;
        while (!scans.IsFinished) await Task.Delay(50);
        var scanPdf = scans.Outputs.Single();
        var renamed = Path.Combine(samples, "scans.pdf");
        File.Move(scanPdf, renamed, overwrite: true);
        app.Toast.Hide();

        var studio = new StudioWindow(app, [notes, photos[0], renamed]) { Left = -20000, Top = 0, Width = 1040, Height = 640 };
        studio.Show();
        await studio.WhenReadAsync();
        await Settle();
        Save(studio, Path.Combine(folder, "merge-files.png"));

        studio.ShowPages(true);
        await studio.WhenReadAsync();
        foreach (var c in studio.Showcase.Skip(2).Take(2)) c.IsSelected = true;
        await Settle();
        Save(studio, Path.Combine(folder, "merge-pages.png"));
        foreach (var c in studio.Showcase) c.IsSelected = false;

        // A real merge from the screen: 1 Markdown page, 1 photo, 3 PDF pages.
        var batch = studio.MergeForDocs();
        var check = Path.Combine(folder, "merge-check.txt");
        if (batch is null) { File.WriteAllText(check, "merge did not start"); return; }
        while (!batch.IsFinished) await Task.Delay(50);
        var output = batch.Outputs.FirstOrDefault();
        var pages = output is null ? 0 : PdfSharp.Pdf.IO.PdfReader.Open(output, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import).PageCount;
        foreach (var (id, file) in new[] { ("tool.pdf-protect", "prompt-protect.png"), ("tool.pdf-watermark", "prompt-watermark.png") })
        {
            var prompt = PromptWindow.ForDocs(TargetCatalog.Get(id), 1);
            prompt.Left = -20000;
            prompt.Top = 0;
            prompt.Show();
            await Settle();
            Save(prompt, Path.Combine(folder, file));
            prompt.Close();
        }
        // The warning before PDF to Word, with notes from a real check of a two-column scan.
        var sample = Path.Combine(folder, "brochure.pdf");
        WriteBrochure(sample);
        var warnNotes = Convi.Engines.PdfEngine.Check(sample, "pdf.docx", default);
        var warning = PromptWindow.Warning(TargetCatalog.Get("pdf.docx"), warnNotes.Count > 0 ? warnNotes : ["brochure.pdf: no notes"]);
        warning.Left = -20000;
        warning.Top = 0;
        warning.Show();
        await Settle();
        Save(warning, Path.Combine(folder, "pdf-warning.png"));
        warning.Close();
        File.Delete(sample);
        // The update card, with the notes of a release as GitHub returns them.
        var release = new ReleaseInfo(new Version(0, 5, 0), "v0.5.0",
            "### Added\n\n* Updates inside convi: a card like this one shows what is new, and Install updates convi and opens it again.\n* Remind me later asks again the next day, and Dismiss skips that version.",
            "https://example.invalid/convi-setup.exe", "https://example.invalid/SHA256SUMS.txt", "https://github.com/AakashMutum/convi/releases");
        var card = new UpdateWindow(release, new Version(0, 4, 0), installed: true) { Left = -20000, Top = 0 };
        card.Show();
        await Settle();
        Save(card, Path.Combine(folder, "update.png"));
        card.Close();
        File.WriteAllText(check, $"output: {output}\npages: {pages}\nfailed: {batch.Failed}\n{string.Join("\n", batch.Jobs.Select(j => j.Error))}");
        app.Toast.Hide();
    }

    /// <summary>A page with two columns of text and a large photo.</summary>
    private static void WriteBrochure(string path)
    {
        PdfSharp.Fonts.GlobalFontSettings.UseWindowsFontsUnderWindows = true;
        using var doc = new PdfSharp.Pdf.PdfDocument();
        var page = doc.AddPage();
        using (var g = PdfSharp.Drawing.XGraphics.FromPdfPage(page))
        {
            var font = new PdfSharp.Drawing.XFont("Arial", 10);
            string[] text =
            [
                "The spring programme opens with a walk along", "the river path, followed by a picnic lunch in", "the old orchard. Bring water and good shoes,",
                "as the ground can be soft after rain. Guides", "meet everyone at the north gate at nine, and", "the walk takes about three hours in total.",
                "In the afternoon there is a short talk about", "the birds that nest along the banks, with time", "for questions and a look through the scopes.",
            ];
            for (var col = 0; col < 2; col++)
                for (var line = 0; line < text.Length; line++)
                    g.DrawString(text[line], font, PdfSharp.Drawing.XBrushes.Black, 60 + col * 260, 100 + line * 14);
        }
        doc.Save(path);
    }

    private static async Task Settle()
    {
        await Task.Delay(250);
        await Application.Current.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    /// <summary>Renders a window (client area) or a root-level element as it is on screen.</summary>
    private static void Save(Visual visual, string path)
    {
        // For a window, render its root (the client area) so the size excludes the title bar.
        if (visual is Window w) visual = (Visual)VisualTreeHelper.GetChild(w, 0);
        var fe = (FrameworkElement)visual;
        fe.UpdateLayout();
        Write(fe.ActualWidth, fe.ActualHeight, bmp => bmp.Render(visual), path);
    }

    /// <summary>Renders an element that sits inside other layout (such as a scrolled page) at its full size.</summary>
    private static void SaveElement(FrameworkElement element, string path, Brush background, Thickness pad)
    {
        element.UpdateLayout();
        var bounds = VisualTreeHelper.GetDescendantBounds(element);
        var w = bounds.Right + pad.Left + pad.Right;
        var h = bounds.Bottom + pad.Top + pad.Bottom;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(background, null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(element), null, new Rect(pad.Left + bounds.X, pad.Top + bounds.Y, bounds.Width, bounds.Height));
        }
        Write(w, h, bmp => bmp.Render(dv), path);
    }

    private static void Write(double w, double h, Action<RenderTargetBitmap> render, string path)
    {
        var bmp = new RenderTargetBitmap((int)Math.Ceiling(w * 2), (int)Math.Ceiling(h * 2), 192, 192, PixelFormats.Pbgra32);
        render(bmp);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    /// <summary>Three "photos" made of smooth gradients and noise, so encoders have something real to chew on.</summary>
    private static List<string> MakeSamples(string dir)
    {
        var names = new[] { "beach sunset.jpg", "team photo.png", "receipt scan.jpg" };
        var result = new List<string>();
        for (var i = 0; i < names.Length; i++)
        {
            using var x = VImage.Xyz(2400, 1600);
            using var r = (x[0] / 2400.0 * 255).Cast(Enums.BandFormat.Uchar);
            using var g = (x[1] / 1600.0 * 200 + 30 * i).Cast(Enums.BandFormat.Uchar);
            using var b = ((x[0] + x[1]) / 4000.0 * 180 + 40).Cast(Enums.BandFormat.Uchar);
            using var noise = VImage.Gaussnoise(2400, 1600, sigma: 18);
            using var rgb = r.Bandjoin(g, b);
            using var noisy = (rgb + noise).Cast(Enums.BandFormat.Uchar);
            using var img = noisy.Copy(interpretation: Enums.Interpretation.Srgb);
            var path = Path.Combine(dir, names[i]);
            if (path.EndsWith(".png")) img.Pngsave(path);
            else img.Jpegsave(path, q: 95);
            result.Add(path);
        }
        return result;
    }
}
