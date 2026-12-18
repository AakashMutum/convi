using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Convi.App.Views;
using Convi.Core;
using Microsoft.Win32;
using NetVips;
using VImage = NetVips.Image;

namespace Convi.App.Services;

/// <summary>
/// Developer tool behind "convi --bench [report.md]": measures the wheel, the
/// worker start-up and real conversions through the same worker pool the app
/// uses, and writes a Markdown report.
/// </summary>
public static class Bench
{
    public static async void Run(App app, string reportPath)
    {
        var sb = new StringBuilder();
        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "convi-bench");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            var photos = Generate(dir, "photo", 12, 4000, 3000, ".jpg");
            var shots = Generate(dir, "screen", 4, 2560, 1440, ".png");

            sb.AppendLine($"Measured {DateTime.Now:yyyy-MM-dd} with `convi --bench`, convi {typeof(App).Assembly.GetName().Version?.ToString(3)}.");
            sb.AppendLine();
            sb.AppendLine($"Machine: {Cpu()}, {Environment.ProcessorCount} logical cores, {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1L << 30)} GB RAM, Windows build {Environment.OSVersion.Version.Build}. libvips {NetVips.NetVips.Version(0)}.{NetVips.NetVips.Version(1)}.{NetVips.NetVips.Version(2)}, {app.Settings.EffectiveParallel} worker processes.");
            sb.AppendLine();

            // 1. Worker start-up (process start until it reports ready).
            var starts = new List<double>();
            for (var i = 0; i < 5; i++) starts.Add(WorkerStartMs());
            sb.AppendLine("| What | Result |");
            sb.AppendLine("|---|---|");
            sb.AppendLine($"| Worker process start to ready, 5 starts | median {Median(starts):0} ms, max {starts.Max():0} ms |");

            // 2. Wheel: call to open until WPF has laid it out and rendered a frame.
            var wheel = new WheelWindow(app.IsAvailable);
            wheel.Prewarm();
            var opens = new List<double>();
            for (var i = 0; i < 30; i++)
            {
                var sw = Stopwatch.StartNew();
                wheel.OpenForFiles(photos);
                await Application.Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
                sw.Stop();
                opens.Add(sw.Elapsed.TotalMilliseconds);
                wheel.HideWheel();
                await Task.Delay(30);
            }
            wheel.Close();
            sb.AppendLine($"| Wheel open (pre-warmed) to first rendered frame, 30 opens with 12 files | median {Median(opens):0.0} ms, max {opens.Max():0.0} ms |");
            sb.AppendLine();

            // 3. Conversions through the worker pool, like a click in the app.
            app.Jobs.Prewarm();
            await Task.Delay(500);
            sb.AppendLine("| Conversion (through the worker pool) | Files | Wall time | Size before | Size after |");
            sb.AppendLine("|---|---|---|---|---|");
            async Task Measure(string label, string targetId, IReadOnlyList<string> files)
            {
                var sw = Stopwatch.StartNew();
                var batch = app.Jobs.Run(TargetCatalog.Get(targetId), files)!;
                while (!batch.IsFinished) await Task.Delay(10);
                sw.Stop();
                var failed = batch.Failed > 0 ? $" ({batch.Failed} failed: {batch.Jobs.First(j => j.Error is not null).Error})" : "";
                sb.AppendLine($"| {label}{failed} | {files.Count} | {sw.Elapsed.TotalSeconds:0.00} s | {Sizes.Format(Sizes.Total(files))} | {Sizes.Format(batch.OutputBytes)} |");
            }
            await Measure("12 MP JPEG to WebP", "img.webp", photos);
            await Measure("12 MP JPEG to AVIF", "img.avif", photos);
            await Measure("12 MP JPEG to PNG", "img.png", photos);
            await Measure("12 MP JPEG, each under 1 MB", "tool.compress-1mb", photos);
            await Measure("12 MP JPEG, fit inside 1920 px", "tool.resize-1920", photos);
            await Measure("12 MP JPEG into one PDF", "tool.images-pdf", photos);
            await Measure("1440p PNG screenshot to JPG", "img.jpg", shots);
            await Measure("Zip 12 photos", "act.zip", photos);
            sb.AppendLine();
            sb.AppendLine("The test photos are generated (gradients plus noise, 4000 x 3000, JPEG quality 92), so sizes differ from camera photos. Each row is one run on a warm worker pool.");

            File.WriteAllText(reportPath, sb.ToString());
            Directory.Delete(dir, true);
        }
        catch (Exception ex)
        {
            File.WriteAllText(reportPath, sb + "\n\nBench failed: " + ex);
        }
        finally
        {
            app.Quit();
        }
    }

    private static double WorkerStartMs()
    {
        var sw = Stopwatch.StartNew();
        using var p = Process.Start(new ProcessStartInfo(WorkerPool.WorkerPath)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true,
        })!;
        p.StandardOutput.ReadLine();
        sw.Stop();
        p.StandardInput.WriteLine(Wire.Encode(new WorkerCommand { Type = "exit" }));
        p.WaitForExit(3000);
        return sw.Elapsed.TotalMilliseconds;
    }

    private static List<string> Generate(string dir, string name, int count, int w, int h, string ext)
    {
        var result = new List<string>();
        for (var i = 0; i < count; i++)
        {
            using var xyz = VImage.Xyz(w, h);
            using var r = (xyz[0] * (255.0 / w)).Cast(Enums.BandFormat.Uchar);
            using var g = (xyz[1] * (200.0 / h) + 5 * i).Cast(Enums.BandFormat.Uchar);
            using var noise = VImage.Gaussnoise(w, h, sigma: 12);
            using var b = (noise + 90).Cast(Enums.BandFormat.Uchar);
            using var img = r.Bandjoin(g, b).Copy(interpretation: Enums.Interpretation.Srgb);
            var path = Path.Combine(dir, $"{name} {i + 1:00}{ext}");
            if (ext == ".jpg") img.Jpegsave(path, q: 92);
            else img.Pngsave(path);
            result.Add(path);
        }
        return result;
    }

    private static double Median(List<double> v)
    {
        var s = v.Order().ToList();
        return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
    }

    private static string Cpu()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        return (key?.GetValue("ProcessorNameString") as string)?.Trim() ?? "unknown CPU";
    }
}
