using Convi.Core;

namespace Convi.Engines;

public sealed record EngineResult(string[] Outputs, string? EngineName = null);

/// <summary>Thrown for problems the user can act on; the message is shown as is.</summary>
public sealed class ConviException(string message, string? code = null) : Exception(message)
{
    /// <summary>Machine-readable reason, for example "needs-ffmpeg".</summary>
    public string? Code { get; } = code;
}

public interface IEngine
{
    Task<EngineResult> RunAsync(JobRequest job, Target target, IProgress<double> progress, CancellationToken ct);
}

/// <summary>Picks the engine for a target and runs the job.</summary>
public static class EngineHost
{
    public static IEngine For(EngineKind kind) => kind switch
    {
        EngineKind.Image => new ImageEngine(),
        EngineKind.Pdf => new PdfEngine(),
        EngineKind.Document => new DocumentEngine(),
        EngineKind.Media => new MediaEngine(),
        EngineKind.Action => new ActionEngine(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static Task<EngineResult> RunAsync(JobRequest job, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var target = TargetCatalog.Get(job.TargetId);
        foreach (var input in job.Inputs)
            if (!File.Exists(input)) throw new ConviException($"File not found: {input}");
        return For(target.Engine).RunAsync(job, target, progress ?? new Progress<double>(), ct);
    }
}

internal static class Out
{
    /// <summary>Final path for an input, honouring the job's output folder.</summary>
    public static string For(JobRequest job, string input, string extension, string? suffix = null) =>
        OutputPaths.ForInput(input, extension, job.OutputFolder, suffix);

    /// <summary>Runs <paramref name="write"/> against a temp file and commits it atomically.</summary>
    public static string Write(string desired, Action<string> write)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(desired)!);
        var tmp = OutputPaths.TempFor(desired);
        try
        {
            write(tmp);
            if (!File.Exists(tmp) || new FileInfo(tmp).Length == 0)
                throw new ConviException("The engine produced an empty file.");
            return OutputPaths.Commit(tmp, desired);
        }
        catch
        {
            OutputPaths.TryDelete(tmp);
            throw;
        }
    }

    public static async Task<string> WriteAsync(string desired, Func<string, Task> write)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(desired)!);
        var tmp = OutputPaths.TempFor(desired);
        try
        {
            await write(tmp);
            if (!File.Exists(tmp) || new FileInfo(tmp).Length == 0)
                throw new ConviException("The engine produced an empty file.");
            return OutputPaths.Commit(tmp, desired);
        }
        catch
        {
            OutputPaths.TryDelete(tmp);
            throw;
        }
    }

    /// <summary>Suffix used for tool outputs that keep the input's extension.</summary>
    public static string Suffix(string targetId) => targetId switch
    {
        "tool.compress-1mb" or "tool.compress-500kb" => " small",
        "tool.resize-50" => " 50%",
        "tool.resize-1920" => " 1920px",
        "tool.rotate-90" or "tool.pdf-rotate" => " rotated",
        "tool.pdf-compress" => " compressed",
        "tool.pdf-protect" => " protected",
        "tool.pdf-unlock" => " unlocked",
        "tool.pdf-watermark" => " watermarked",
        "tool.pdf-numbers" => " numbered",
        "tool.strip" => " clean",
        "tool.video-25mb" => " 25MB",
        "tool.video-10mb" => " 10MB",
        "tool.video-720p" => " 720p",
        "tool.video-mute" => " muted",
        "tool.audio-normalize" => " normalized",
        "vid.hevc" => " hevc",
        _ => "",
    };
}
