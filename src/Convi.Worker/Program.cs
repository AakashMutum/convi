using System.Collections.Concurrent;
using System.Text;
using Convi.Core;
using Convi.Engines;

// convi-worker: runs conversions for the convi app in a separate process.
// The app writes one JSON command per line on stdin and reads one JSON
// message per line from stdout. If a file makes an engine crash or hang,
// only this process dies; the app restarts it and the wheel never freezes.

Console.InputEncoding = new UTF8Encoding(false);
var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
var writeLock = new object();
void Send(WorkerMessage m)
{
    var line = Wire.Encode(m);
    lock (writeLock) stdout.WriteLine(line);
}

if (int.TryParse(Environment.GetEnvironmentVariable("CONVI_VIPS_THREADS"), out var threads) && threads > 0)
    NetVips.NetVips.Concurrency = threads;

var running = new ConcurrentDictionary<string, CancellationTokenSource>();
var tasks = new ConcurrentDictionary<string, Task>();
Send(new WorkerMessage { Type = "ready" });

string? line;
while ((line = Console.ReadLine()) is not null)
{
    WorkerCommand? cmd;
    try { cmd = Wire.Decode<WorkerCommand>(line); }
    catch { Send(new WorkerMessage { Type = "log", Error = "Bad command line." }); continue; }
    if (cmd is null) continue;

    switch (cmd.Type)
    {
        case "run" when cmd.Job is { } job:
            var cts = new CancellationTokenSource();
            running[job.Id] = cts;
            tasks[job.Id] = Task.Run(() => RunJob(job, cts.Token));
            break;
        case "cancel" when cmd.JobId is { } id:
            if (running.TryGetValue(id, out var c)) c.Cancel();
            break;
        case "exit":
            foreach (var c2 in running.Values) c2.Cancel();
            await Task.WhenAll(tasks.Values).WaitAsync(TimeSpan.FromSeconds(5)).ContinueWith(_ => { });
            return 0;
    }
}
return 0;

async Task RunJob(JobRequest job, CancellationToken ct)
{
    var lastSent = 0.0;
    var progress = new SyncProgress(p =>
    {
        // Throttle progress to about 1% steps so the pipe stays quiet.
        if (p - lastSent < 0.01 && p < 1) return;
        lastSent = p;
        Send(new WorkerMessage { Type = "progress", JobId = job.Id, Progress = p });
    });

    try
    {
        var result = await EngineHost.RunAsync(job, progress, ct);
        Send(new WorkerMessage { Type = "done", JobId = job.Id, Ok = true, Outputs = result.Outputs, Engine = result.EngineName });
    }
    catch (OperationCanceledException)
    {
        Send(new WorkerMessage { Type = "done", JobId = job.Id, Ok = false, Error = "Cancelled" });
    }
    catch (ConviException ex)
    {
        Send(new WorkerMessage { Type = "done", JobId = job.Id, Ok = false, Error = ex.Code is null ? ex.Message : $"{ex.Code}: {ex.Message}" });
    }
    catch (Exception ex)
    {
        Send(new WorkerMessage { Type = "done", JobId = job.Id, Ok = false, Error = ex.Message });
    }
    finally
    {
        running.TryRemove(job.Id, out _);
        tasks.TryRemove(job.Id, out _);
    }
}

/// <summary>IProgress that reports on the calling thread (Progress&lt;T&gt; would post to the thread pool out of order).</summary>
sealed class SyncProgress(Action<double> report) : IProgress<double>
{
    public void Report(double value) => report(value);
}
