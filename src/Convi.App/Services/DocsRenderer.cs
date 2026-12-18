using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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

            var settings = new SettingsWindow(new Settings()) { Left = -20000, Top = 0 };
            settings.Show();
            await Settle();
            // The whole settings page, not just what fits in the scroll view.
            SaveElement(settings.Body, Path.Combine(folder, "settings.png"), settings.Background, new Thickness(24, 18, 24, 18));
            settings.Close();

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
