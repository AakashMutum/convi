using System.IO.Pipes;
using System.Text;
using Convi.Core;

namespace Convi.App.Services;

/// <summary>What a second copy of convi asks the running one to do.</summary>
public sealed record InstanceRequest(string Command, string[] Files, string? Target = null);

/// <summary>
/// One convi per user. A second launch (from the right-click menu, a shortcut
/// or the command line) passes its request to the running copy over a named
/// pipe and exits.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private static readonly string Name = "convi-" + Environment.UserName.ToLowerInvariant();
    private readonly Mutex mutex;
    private readonly CancellationTokenSource cts = new();

    public bool IsFirst { get; }

    public event Action<InstanceRequest>? Received;

    public SingleInstance()
    {
        mutex = new Mutex(true, @"Local\" + Name, out var created);
        IsFirst = created;
    }

    public void Listen() => _ = Task.Run(ListenLoop);

    private async Task ListenLoop()
    {
        while (!cts.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(Name, PipeDirection.In, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(cts.Token);
                using var reader = new StreamReader(server, Encoding.UTF8);
                var line = await reader.ReadLineAsync(cts.Token);
                if (line is not null && Wire.Decode<InstanceRequest>(line) is { } req) Received?.Invoke(req);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                await Task.Delay(100);
            }
        }
    }

    /// <summary>Sends a request to the running copy. Returns false if none answered.</summary>
    public static bool Send(InstanceRequest request)
    {
        try
        {
            // Let the running copy bring its wheel or window to the front.
            Native.AllowSetForegroundWindow(Native.ASFW_ANY);
            using var client = new NamedPipeClientStream(".", Name, PipeDirection.Out);
            client.Connect(2000);
            using var writer = new StreamWriter(client, new UTF8Encoding(false));
            writer.WriteLine(Wire.Encode(request));
            writer.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        cts.Cancel();
        try { if (IsFirst) mutex.ReleaseMutex(); } catch { /* not owned */ }
        mutex.Dispose();
    }
}
