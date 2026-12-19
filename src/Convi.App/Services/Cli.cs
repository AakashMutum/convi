using Convi.Core;
using Convi.Engines;

namespace Convi.App.Services;

/// <summary>
/// convi convert --to webp photo.png "C:\shots\*.jpg"
/// Runs through the same worker processes as the app, without any window.
/// </summary>
public static class Cli
{
    private const string Usage = """
        Usage:
          convi convert --to <format or target id> [options] <files...>
          convi convert --list [files...]

        Options:
          --to <x>        A format such as webp, pdf, mp4, mp3, or a target id such as tool.compress-1mb
          --out <folder>  Write results here instead of next to each file
          --quality <n>   JPEG, WebP and AVIF quality, 40 to 100 (default 85)
          --no-gpu        Encode video on the CPU only
          --password <x>  For tool.pdf-protect and tool.pdf-unlock
          --text <x>      Watermark text for tool.pdf-watermark (default CONFIDENTIAL)
          --name <x>      File name for tool.merge, without .pdf
          --list          Show what convi can do with the given files

        Files may use wildcards, for example "D:\photos\*.heic".
        """;

    public static int Run(string[] args)
    {
        // A GUI exe has no console of its own: borrow the one it was started from, unless output is piped.
        if (!Console.IsOutputRedirected) Native.AttachConsole(Native.ATTACH_PARENT_PROCESS);
        Console.WriteLine();
        try
        {
            return Execute(args);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("convi: " + ex.Message);
            return 1;
        }
    }

    private static int Execute(string[] args)
    {
        string? to = null, outDir = null;
        var quality = 85;
        var gpu = true;
        var list = false;
        var patterns = new List<string>();
        var parameters = new Dictionary<string, string>();
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--to" when i + 1 < args.Length: to = args[++i]; break;
                case "--out" when i + 1 < args.Length: outDir = Path.GetFullPath(args[++i]); break;
                case "--quality" when i + 1 < args.Length: quality = Math.Clamp(int.Parse(args[++i]), 40, 100); break;
                case "--no-gpu": gpu = false; break;
                case "--password" when i + 1 < args.Length: parameters["password"] = args[++i]; break;
                case "--text" when i + 1 < args.Length: parameters["text"] = args[++i]; break;
                case "--name" when i + 1 < args.Length: parameters["name"] = args[++i]; break;
                case "--list": list = true; break;
                case "-h" or "--help": Console.WriteLine(Usage); return 0;
                default: patterns.Add(args[i]); break;
            }
        }

        var files = Expand(patterns);
        if (list)
        {
            var source = files.Count > 0 ? TargetCatalog.All.Where(t => TargetCatalog.For(files, t.Mode).Contains(t)) : TargetCatalog.All;
            foreach (var t in source) Console.WriteLine($"  {t.Id,-22} {t.Label,-10} {t.Description}");
            return 0;
        }
        if (to is null || files.Count == 0)
        {
            Console.WriteLine(Usage);
            return 2;
        }

        var target = Resolve(to, files) ?? throw new ArgumentException($"Cannot convert these files with '{to}'. Try: convi convert --list <files>");
        if (outDir is not null) Directory.CreateDirectory(outDir);
        var options = new JobOptions { Quality = quality, UseGpu = gpu, FfmpegPath = FfmpegLocator.Find() };
        if (target.Prompt is TargetPrompt.NewPassword or TargetPrompt.Password && !parameters.ContainsKey("password"))
            throw new ArgumentException($"{target.Label} needs --password.");
        var jobs = JobPlanner.Plan(target, files, outDir ?? "", options, parameters.Count > 0 ? parameters : null);
        if (jobs.Count == 0) throw new ArgumentException($"{target.Label} does not apply to these files.");

        Console.WriteLine($"convi: {jobs.Count} job(s), {target.Description}");
        var settings = Settings.Load();
        using var pool = new WorkerPool(settings.EffectiveParallel);
        var remaining = jobs.Count;
        var failed = 0;
        using var done = new ManualResetEventSlim(false);
        var gate = new object();
        var started = DateTime.Now;

        foreach (var job in jobs)
        {
            var inBytes = Sizes.Total(job.Inputs);
            pool.Submit(job, msg =>
            {
                if (msg.Type != "done") return;
                lock (gate)
                {
                    var name = Path.GetFileName(job.Inputs[0]);
                    if (msg.Ok)
                        foreach (var o in msg.Outputs) Console.WriteLine($"  ok    {name} -> {Path.GetFileName(o)}  ({Sizes.Change(inBytes, Sizes.Total(msg.Outputs))})");
                    else
                    {
                        failed++;
                        Console.WriteLine($"  fail  {name}: {msg.Error}");
                    }
                    if (--remaining == 0) done.Set();
                }
            });
        }
        done.Wait();
        Console.WriteLine($"convi: finished in {(DateTime.Now - started).TotalSeconds:0.0} s, {jobs.Count - failed} ok, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private static List<string> Expand(IEnumerable<string> patterns)
    {
        var result = new List<string>();
        foreach (var p in patterns)
        {
            if (p.IndexOfAny(['*', '?']) >= 0)
            {
                var dir = Path.GetDirectoryName(p);
                dir = string.IsNullOrEmpty(dir) ? "." : dir;
                if (Directory.Exists(dir)) result.AddRange(Directory.GetFiles(dir, Path.GetFileName(p)).Order());
            }
            else if (File.Exists(p)) result.Add(Path.GetFullPath(p));
            else throw new FileNotFoundException($"No such file: {p}");
        }
        return result;
    }

    /// <summary>Accepts a target id, or a short name matched against labels and extensions.</summary>
    internal static Target? Resolve(string to, IReadOnlyCollection<string> files)
    {
        if (TargetCatalog.Find(to) is { } exact) return exact;
        var key = to.TrimStart('.').ToLowerInvariant();
        var candidates = new[] { TargetMode.Convert, TargetMode.Tools, TargetMode.Actions }.SelectMany(m => TargetCatalog.For(files, m));
        return candidates.FirstOrDefault(t =>
            t.Label.Equals(key, StringComparison.OrdinalIgnoreCase)
            || (t.OutputExtension?.TrimStart('.').Equals(key, StringComparison.OrdinalIgnoreCase) ?? false)
            || t.Id.EndsWith("." + key, StringComparison.OrdinalIgnoreCase));
    }
}
