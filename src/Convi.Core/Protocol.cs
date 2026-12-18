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
}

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
