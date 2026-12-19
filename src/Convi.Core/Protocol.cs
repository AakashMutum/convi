using System.Text.Json;
using System.Text.Json.Serialization;

namespace Convi.Core;

/// <summary>
/// One unit of work sent to a worker process. A job either maps one input to
/// its outputs, or (for targets that combine) all inputs to one output.
/// </summary>
public sealed record JobRequest
{
    public required string Id { get; init; }
    public required string TargetId { get; init; }
    public required string[] Inputs { get; init; }
    /// <summary>Folder for results. Empty means next to the first input.</summary>
    public string OutputFolder { get; init; } = "";
    public JobOptions Options { get; init; } = new();
    /// <summary>Answers to the target's prompt and other per-job values, for example "password" or "plan".</summary>
    public Dictionary<string, string>? Parameters { get; init; }

    public string? Param(string key) => Parameters is not null && Parameters.TryGetValue(key, out var v) ? v : null;
}

/// <summary>
/// One page of a merge: a page of a PDF, or a whole image (Page = -1), with an
/// extra clockwise rotation in degrees. The merge screen sends a list of these
/// as the "plan" parameter, in the order the pages should appear.
/// </summary>
public sealed record PagePlan(string Path, int Page, int Rotate = 0);

public sealed record JobOptions
{
    public int Quality { get; init; } = 85;
    public bool UseGpu { get; init; } = true;
    public bool KeepMetadata { get; init; } = false;
    public string? FfmpegPath { get; init; }
}

/// <summary>Messages a worker writes on stdout, one JSON object per line.</summary>
public sealed record WorkerMessage
{
    /// <summary>"ready", "progress", "done" or "log".</summary>
    public required string Type { get; init; }
    public string? JobId { get; init; }
    public double Progress { get; init; }
    public bool Ok { get; init; }
    public string[] Outputs { get; init; } = [];
    public string? Error { get; init; }
    /// <summary>Encoder or engine that did the work, shown in the job list (for example "h264_nvenc").</summary>
    public string? Engine { get; init; }
}

/// <summary>Messages the app writes on a worker's stdin.</summary>
public sealed record WorkerCommand
{
    /// <summary>"run", "cancel" or "exit".</summary>
    public required string Type { get; init; }
    public JobRequest? Job { get; init; }
    public string? JobId { get; init; }
}

public static class Wire
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    public static string Encode<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static T? Decode<T>(string line) => JsonSerializer.Deserialize<T>(line, Options);
}
