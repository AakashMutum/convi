using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Threading;
using Convi.Core;
using Convi.Engines;

namespace Convi.App.Services;

public enum JobStatus
{
    Queued,
    Running,
    Done,
    Failed,
    Cancelled,
}

/// <summary>One row in the job list.</summary>
public sealed class JobItem : INotifyPropertyChanged
{
    private JobStatus status = JobStatus.Queued;
    private double progress;
    private string? error;
    private string? engine;
    private string[] outputs = [];
    private long outputBytes;

    public required JobRequest Request { get; init; }
    public required Target Target { get; init; }
    public required Batch Batch { get; init; }
    public long InputBytes { get; init; }

    public string Title => Request.Inputs.Length == 1
        ? Path.GetFileName(Request.Inputs[0])
        : $"{Path.GetFileName(Request.Inputs[0])} and {Request.Inputs.Length - 1} more";

    public string TargetText => Target.Mode == TargetMode.Convert ? $"to {Target.Label}" : Target.Label;

    public JobStatus Status { get => status; set { Set(ref status, value); Raise(nameof(Detail)); Raise(nameof(IsActive)); Raise(nameof(IsDone)); } }
    public double Progress { get => progress; set => Set(ref progress, value); }
    public string? Error { get => error; set { Set(ref error, value); Raise(nameof(Detail)); } }
    public string? Engine { get => engine; set { Set(ref engine, value); Raise(nameof(Detail)); } }
    public string[] Outputs { get => outputs; set { Set(ref outputs, value); Raise(nameof(Detail)); } }
    public long OutputBytes { get => outputBytes; set { Set(ref outputBytes, value); Raise(nameof(Detail)); } }
    public DateTime? StartedAt { get; set; }
    public TimeSpan Elapsed { get; set; }

    public bool IsActive => Status is JobStatus.Queued or JobStatus.Running;
    public bool IsDone => Status == JobStatus.Done;

    public string Detail => Status switch
    {
        JobStatus.Queued => "Waiting",
        JobStatus.Running => Engine is null ? "Converting" : $"Converting with {Engine}",
        JobStatus.Done => Outputs.Length > 1
            ? $"{Outputs.Length} files, {Sizes.Format(OutputBytes)} · {Elapsed.TotalSeconds:0.0} s"
            : $"{Sizes.Change(InputBytes, OutputBytes)} · {Elapsed.TotalSeconds:0.0} s{(Engine is null ? "" : " · " + Engine)}",
        JobStatus.Cancelled => "Cancelled",
        _ => Error ?? "Failed",
    };

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Raise(name!);
    }

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>All jobs started by one drop or one click. The toast follows a batch.</summary>
public sealed class Batch
{
    public required Target Target { get; init; }
    public List<JobItem> Jobs { get; } = [];
    public DateTime StartedAt { get; } = DateTime.Now;

    public bool IsFinished => Jobs.All(j => !j.IsActive);
    public double Progress => Jobs.Count == 0 ? 1 : Jobs.Average(j => j.IsActive ? j.Progress : 1);
    public int Failed => Jobs.Count(j => j.Status == JobStatus.Failed);
    public long InputBytes => Jobs.Where(j => j.IsDone).Sum(j => j.InputBytes);
    public long OutputBytes => Jobs.Sum(j => j.OutputBytes);
    public IEnumerable<string> Outputs => Jobs.SelectMany(j => j.Outputs);

    public event Action<Batch>? Changed;
    internal void RaiseChanged() => Changed?.Invoke(this);
}

/// <summary>Plans jobs, sends them to the worker pool and keeps the job list up to date on the UI thread.</summary>
public sealed class JobManager : IDisposable
{
    private readonly Dispatcher ui;
    private readonly WorkerPool pool;
    private readonly Func<Settings> settings;

    public ObservableCollection<JobItem> Jobs { get; } = [];

    public event Action<Batch>? BatchStarted;
    public event Action<string>? NeedsFfmpeg;

    public JobManager(Dispatcher ui, Func<Settings> settings)
    {
        this.ui = ui;
        this.settings = settings;
        pool = new WorkerPool(settings().EffectiveParallel);
    }

    public void Prewarm() => pool.Prewarm();

    public void ApplySettings() => pool.Resize(settings().EffectiveParallel);

    /// <summary>Runs <paramref name="target"/> on <paramref name="files"/>. Returns the batch, or null when nothing fits.</summary>
    public Batch? Run(Target target, IReadOnlyList<string> files, Dictionary<string, string>? parameters = null)
    {
        if (target.Engine == EngineKind.Action && target.Id is "act.copy-path" or "act.copy-name")
        {
            var text = string.Join(Environment.NewLine, files.Select(f => target.Id == "act.copy-path" ? Path.GetFullPath(f) : Path.GetFileName(f)));
            Clipboard.SetText(text);
            var b = new Batch { Target = target };
            BatchStarted?.Invoke(b);
            b.RaiseChanged();
            return b;
        }

        var s = settings();
        var requests = JobPlanner.Plan(target, files, s.OutputFolder, s.ToJobOptions(FfmpegLocator.Find()), parameters);
        if (requests.Count == 0) return null;

        var batch = new Batch { Target = target };
        foreach (var req in requests)
        {
            var item = new JobItem { Request = req, Target = target, Batch = batch, InputBytes = Sizes.Total(req.Inputs) };
            batch.Jobs.Add(item);
            Jobs.Insert(0, item);
        }
        BatchStarted?.Invoke(batch);

        foreach (var item in batch.Jobs)
            pool.Submit(item.Request, msg => ui.BeginInvoke(() => OnMessage(item, msg)));
        return batch;
    }

    private void OnMessage(JobItem item, WorkerMessage msg)
    {
        switch (msg.Type)
        {
            case "started":
                item.Status = JobStatus.Running;
                item.StartedAt = DateTime.Now;
                break;
            case "progress":
                item.Progress = msg.Progress;
                break;
            case "done":
                item.Elapsed = item.StartedAt is { } t ? DateTime.Now - t : TimeSpan.Zero;
                item.Engine = msg.Engine ?? item.Engine;
                if (msg.Ok)
                {
                    item.Outputs = msg.Outputs;
                    item.OutputBytes = Sizes.Total(msg.Outputs);
                    item.Progress = 1;
                    item.Status = JobStatus.Done;
                }
                else if (msg.Error == "Cancelled")
                {
                    item.Status = JobStatus.Cancelled;
                }
                else
                {
                    var error = msg.Error ?? "Failed";
                    if (error.StartsWith("needs-ffmpeg: ", StringComparison.Ordinal))
                    {
                        error = error["needs-ffmpeg: ".Length..];
                        NeedsFfmpeg?.Invoke(error);
                    }
                    else if (error.StartsWith("needs-office: ", StringComparison.Ordinal))
                    {
                        error = error["needs-office: ".Length..];
                    }
                    item.Error = error;
                    item.Status = JobStatus.Failed;
                }
                break;
        }
        item.Batch.RaiseChanged();
    }

    /// <summary>Runs a job that is not shown in the activity list (page previews for the merge screen).</summary>
    public Task<WorkerMessage> RunQuietAsync(string targetId, string input, string outputFolder, CancellationToken ct = default) =>
        RunQuietAsync(targetId, [input], outputFolder, null, ct);

    public Task<WorkerMessage> RunQuietAsync(string targetId, IReadOnlyList<string> inputs, string outputFolder,
        Dictionary<string, string>? parameters, CancellationToken ct = default)
    {
        var request = new JobRequest
        {
            Id = Guid.NewGuid().ToString("N")[..12],
            TargetId = targetId,
            Inputs = [.. inputs],
            OutputFolder = outputFolder,
            Options = settings().ToJobOptions(FfmpegLocator.Find()),
            Parameters = parameters,
        };
        var tcs = new TaskCompletionSource<WorkerMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        ct.Register(() => pool.Cancel(request.Id));
        pool.Submit(request, msg => { if (msg.Type == "done") tcs.TrySetResult(msg); });
        return tcs.Task;
    }

    public void Cancel(Batch batch)
    {
        foreach (var j in batch.Jobs.Where(j => j.IsActive)) pool.Cancel(j.Request.Id);
    }

    public void Cancel(JobItem job)
    {
        if (job.IsActive) pool.Cancel(job.Request.Id);
    }

    /// <summary>Sends a batch's results to the Recycle Bin. Sources were never touched, so that is a full undo.</summary>
    public int Undo(Batch batch)
    {
        var n = 0;
        foreach (var job in batch.Jobs.Where(j => j.IsDone))
        {
            foreach (var path in job.Outputs)
            {
                if (Recycle(path)) n++;
            }
            job.Outputs = [];
            job.OutputBytes = 0;
            job.Status = JobStatus.Cancelled;
            job.Error = "Undone";
        }
        batch.RaiseChanged();
        return n;
    }

    public static bool Recycle(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path,
                Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void ClearFinished()
    {
        foreach (var j in Jobs.Where(j => !j.IsActive).ToList()) Jobs.Remove(j);
    }

    public void Dispose() => pool.Dispose();
}
