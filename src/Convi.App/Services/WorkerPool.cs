using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Convi.Core;

namespace Convi.App.Services;

/// <summary>
/// A small pool of convi-worker processes. Each worker runs one job at a time,
/// so N workers give N parallel conversions. All workers live in a Windows Job
/// Object with a memory cap and kill-on-close, so a runaway file cannot eat the
/// PC's memory and closing convi never leaves stray FFmpeg processes behind.
/// </summary>
public sealed class WorkerPool : IDisposable
{
    private readonly List<Worker> workers = [];
    private readonly Queue<(JobRequest Job, Action<WorkerMessage> OnMessage)> queue = new();
    private readonly object gate = new();
    private readonly IntPtr jobObject;
    private int size;

    public WorkerPool(int size)
    {
        this.size = Math.Max(1, size);
        jobObject = CreateSandbox();
    }

    public static string WorkerPath => Path.Combine(AppContext.BaseDirectory, "convi-worker.exe");

    public void Resize(int newSize)
    {
        lock (gate) size = Math.Max(1, newSize);
        Pump();
    }

    /// <summary>Starts one worker ahead of time so the first conversion does not pay the start-up cost.</summary>
    public void Prewarm()
    {
        lock (gate)
        {
            if (workers.Count == 0) workers.Add(StartWorker());
        }
    }

    public void Submit(JobRequest job, Action<WorkerMessage> onMessage)
    {
        lock (gate) queue.Enqueue((job, onMessage));
        Pump();
    }

    public void Cancel(string jobId)
    {
        lock (gate)
        {
            // Still queued: drop it.
            var kept = queue.Where(q => q.Job.Id != jobId).ToList();
            if (kept.Count != queue.Count)
            {
                var dropped = queue.First(q => q.Job.Id == jobId);
                queue.Clear();
                foreach (var k in kept) queue.Enqueue(k);
                dropped.OnMessage(new WorkerMessage { Type = "done", JobId = jobId, Ok = false, Error = "Cancelled" });
                return;
            }
            workers.FirstOrDefault(w => w.CurrentJob == jobId)?.Send(new WorkerCommand { Type = "cancel", JobId = jobId });
        }
    }

    private void Pump()
    {
        lock (gate)
        {
            workers.RemoveAll(w => w.HasExited && w.CurrentJob is null);
            while (queue.Count > 0)
            {
                var idle = workers.FirstOrDefault(w => w.CurrentJob is null && !w.HasExited);
                if (idle is null)
                {
                    if (workers.Count >= size) return;
                    idle = StartWorker();
                    workers.Add(idle);
                }
                var (job, onMessage) = queue.Dequeue();
                idle.Run(job, onMessage);
            }
        }
    }

    private Worker StartWorker()
    {
        var w = new Worker(jobObject, Math.Max(1, Environment.ProcessorCount / Math.Max(1, size)));
        w.Freed += Pump;
        return w;
    }

    private static IntPtr CreateSandbox()
    {
        var job = Native.CreateJobObject(IntPtr.Zero, null);
        if (job == IntPtr.Zero) return IntPtr.Zero;
        var total = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        var cap = (ulong)Math.Max(2L << 30, (long)(total * 0.6));
        var info = new Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            BasicLimitInformation = new Native.JOBOBJECT_BASIC_LIMIT_INFORMATION
            {
                LimitFlags = Native.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE | Native.JOB_OBJECT_LIMIT_PROCESS_MEMORY
                             | Native.JOB_OBJECT_LIMIT_DIE_ON_UNHANDLED_EXCEPTION,
            },
            ProcessMemoryLimit = (UIntPtr)cap,
        };
        Native.SetInformationJobObject(job, Native.JobObjectExtendedLimitInformation, ref info, Marshal.SizeOf(info));
        return job;
    }

    public void Dispose()
    {
        lock (gate)
        {
            foreach (var w in workers) w.Stop();
            workers.Clear();
        }
    }

    private sealed class Worker
    {
        private readonly Process process;
        private readonly object sendLock = new();
        private Action<WorkerMessage>? onMessage;
        private DateTime started;

        public string? CurrentJob { get; private set; }
        public bool HasExited => process.HasExited;
        public event Action? Freed;

        public Worker(IntPtr jobObject, int vipsThreads)
        {
            var psi = new ProcessStartInfo(WorkerPath)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardInputEncoding = new UTF8Encoding(false),
            };
            psi.Environment["CONVI_VIPS_THREADS"] = vipsThreads.ToString();
            process = new Process { StartInfo = psi, EnableRaisingEvents = true };
            process.OutputDataReceived += (_, e) => { if (e.Data is not null) OnLine(e.Data); };
            process.ErrorDataReceived += (_, _) => { };
            process.Exited += (_, _) => OnExit();
            process.Start();
            if (jobObject != IntPtr.Zero) Native.AssignProcessToJobObject(jobObject, process.Handle);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }

        public void Run(JobRequest job, Action<WorkerMessage> handler)
        {
            CurrentJob = job.Id;
            onMessage = handler;
            started = DateTime.UtcNow;
            handler(new WorkerMessage { Type = "started", JobId = job.Id });
            Send(new WorkerCommand { Type = "run", Job = job });
        }

        public void Send(WorkerCommand cmd)
        {
            try
            {
                lock (sendLock) process.StandardInput.WriteLine(Wire.Encode(cmd));
            }
            catch (Exception) when (process.HasExited)
            {
                // OnExit reports the failure.
            }
        }

        private void OnLine(string line)
        {
            WorkerMessage? msg;
            try { msg = Wire.Decode<WorkerMessage>(line); } catch { return; }
            if (msg is null || msg.JobId is null || msg.JobId != CurrentJob) return;
            onMessage?.Invoke(msg);
            if (msg.Type == "done") Free();
        }

        private void OnExit()
        {
            if (CurrentJob is { } id)
            {
                var crashed = new WorkerMessage
                {
                    Type = "done", JobId = id, Ok = false,
                    Error = "The converter stopped on this file (it may be damaged or too large). convi itself is fine.",
                };
                onMessage?.Invoke(crashed);
                Free();
            }
        }

        private void Free()
        {
            CurrentJob = null;
            onMessage = null;
            Freed?.Invoke();
        }

        public void Stop()
        {
            try
            {
                Send(new WorkerCommand { Type = "exit" });
                if (!process.WaitForExit(1500)) process.Kill(entireProcessTree: true);
            }
            catch { /* already gone */ }
        }
    }
}
