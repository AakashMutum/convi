using System.IO.Compression;
using Convi.Core;

namespace Convi.Engines;

/// <summary>File actions that produce a file. Clipboard actions run in the app itself.</summary>
public sealed class ActionEngine : IEngine
{
    public Task<EngineResult> RunAsync(JobRequest job, Target target, IProgress<double> progress, CancellationToken ct)
    {
        if (target.Id != "act.zip") throw new ConviException($"{target.Label} runs in the app, not in the worker.");

        var first = Path.GetFullPath(job.Inputs[0]);
        var folder = string.IsNullOrEmpty(job.OutputFolder) ? Path.GetDirectoryName(first)! : job.OutputFolder;
        var name = job.Inputs.Length == 1
            ? Path.GetFileNameWithoutExtension(first)
            : new DirectoryInfo(Path.GetDirectoryName(first)!).Name is { Length: > 0 } dir && !dir.EndsWith(':') ? dir : "files";

        var output = Out.Write(OutputPaths.Free(folder, name, ".zip"), tmp =>
        {
            using var zip = ZipFile.Open(tmp, ZipArchiveMode.Create);
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < job.Inputs.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                var entry = UniqueEntry(Path.GetFileName(job.Inputs[i]), used);
                // Already-compressed media gains nothing from deflate, so store it to save time.
                var level = IsCompressed(job.Inputs[i]) ? CompressionLevel.NoCompression : CompressionLevel.Fastest;
                zip.CreateEntryFromFile(job.Inputs[i], entry, level);
                progress.Report((i + 1.0) / job.Inputs.Length);
            }
        });
        return Task.FromResult(new EngineResult([output], "zip"));
    }

    private static string UniqueEntry(string name, HashSet<string> used)
    {
        var candidate = name;
        for (var n = 2; !used.Add(candidate); n++)
            candidate = $"{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}";
        return candidate;
    }

    private static bool IsCompressed(string path) => Formats.KindOf(path) is FileKind.Video or FileKind.Audio
        || Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".webp" or ".avif" or ".zip" or ".7z" or ".heic";
}
