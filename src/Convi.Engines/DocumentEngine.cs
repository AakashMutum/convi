using System.Diagnostics;
using System.Net;
using System.Text;
using Convi.Core;
using Markdig;

namespace Convi.Engines;

/// <summary>
/// Office files to PDF through Microsoft Office (if installed) or LibreOffice,
/// Markdown to HTML with Markdig, and HTML, Markdown or text to PDF through
/// the Edge engine that ships with Windows.
/// </summary>
public sealed class DocumentEngine : IEngine
{
    private static readonly MarkdownPipeline Markdown = new MarkdownPipelineBuilder().UseAdvancedExtensions().Build();

    public async Task<EngineResult> RunAsync(JobRequest job, Target target, IProgress<double> progress, CancellationToken ct)
    {
        var input = job.Inputs[0];
        string engine;
        string output;
        switch (target.Id)
        {
            case "doc.pdf":
                (output, engine) = await OfficeToPdf(job, input, ct);
                break;
            case "md.html":
                output = Out.Write(Out.For(job, input, ".html"), tmp => File.WriteAllText(tmp, ToHtml(input), new UTF8Encoding(false)));
                engine = "Markdig";
                break;
            case "md.pdf":
                output = await HtmlToPdf(job, input, ct);
                engine = "Edge";
                break;
            default:
                throw new ConviException($"The document engine cannot run {target.Id}.");
        }
        progress.Report(1);
        return new EngineResult([output], engine);
    }

    // ---------- Markdown and HTML ----------

    public static string ToHtml(string input)
    {
        var ext = Path.GetExtension(input).ToLowerInvariant();
        var text = File.ReadAllText(input);
        var title = WebUtility.HtmlEncode(Path.GetFileNameWithoutExtension(input));
        var body = ext switch
        {
            ".md" or ".markdown" => Markdig.Markdown.ToHtml(text, Markdown),
            ".txt" => $"<pre>{WebUtility.HtmlEncode(text)}</pre>",
            _ => null,
        };
        if (body is null) return text; // already HTML
        return $$"""
            <!DOCTYPE html>
            <html lang="en"><head><meta charset="utf-8"><title>{{title}}</title>
            <style>
              body { font: 16px/1.6 "Segoe UI", system-ui, sans-serif; color: #17231F; max-width: 46rem; margin: 2.5rem auto; padding: 0 1.25rem; }
              h1, h2, h3 { line-height: 1.25; color: #2E6B5C; }
              a { color: #2E6B5C; }
              code, pre { font-family: "Cascadia Code", Consolas, monospace; background: #F4F1DA; border-radius: 6px; }
              code { padding: .1em .35em; } pre { padding: 1rem; overflow: auto; white-space: pre-wrap; }
              pre code { padding: 0; background: none; }
              table { border-collapse: collapse; } th, td { border: 1px solid #D8D3B0; padding: .4rem .7rem; }
              blockquote { margin: 0; padding-left: 1rem; border-left: 4px solid #3D8D7A; color: #5C6B66; }
              img { max-width: 100%; }
            </style></head><body>
            {{body}}
            </body></html>
            """;
    }

    private static async Task<string> HtmlToPdf(JobRequest job, string input, CancellationToken ct)
    {
        var edge = FindEdge() ?? throw new ConviException("Microsoft Edge was not found, so HTML cannot be printed to PDF.");
        var desired = Out.For(job, input, ".pdf");
        var folder = Path.GetDirectoryName(desired)!;

        // Markdown and text are rendered to a scratch HTML page next to the source so relative images resolve.
        var ext = Path.GetExtension(input).ToLowerInvariant();
        string page = input;
        string? scratch = null;
        if (ext is not (".html" or ".htm"))
        {
            scratch = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(input))!, $".convi-{Guid.NewGuid():N}.html");
            await File.WriteAllTextAsync(scratch, ToHtml(input), new UTF8Encoding(false), ct);
            page = scratch;
        }

        var profile = Path.Combine(folder, $".convi-edge-{Guid.NewGuid():N}");
        try
        {
            return await Out.WriteAsync(desired, async tmp =>
            {
                var args = new[]
                {
                    "--headless", "--disable-gpu", "--no-first-run", "--no-pdf-header-footer",
                    "--disable-extensions", $"--user-data-dir={profile}",
                    $"--print-to-pdf={tmp}", new Uri(Path.GetFullPath(page)).AbsoluteUri,
                };
                var (code, err) = await Proc.RunAsync(edge, args, TimeSpan.FromSeconds(90), ct);
                if (!File.Exists(tmp)) throw new ConviException($"Edge could not print the page (exit {code}). {err}".Trim());
            });
        }
        finally
        {
            if (scratch is not null) OutputPaths.TryDelete(scratch);
            try { if (Directory.Exists(profile)) Directory.Delete(profile, true); } catch { /* Edge may still hold a lock briefly */ }
        }
    }

    public static string? FindEdge()
    {
        string[] candidates =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft\Edge\Application\msedge.exe"),
        ];
        return candidates.FirstOrDefault(File.Exists);
    }

    // ---------- Office ----------

    private static async Task<(string, string)> OfficeToPdf(JobRequest job, string input, CancellationToken ct)
    {
        var desired = Out.For(job, input, ".pdf");
        var ext = Path.GetExtension(input).ToLowerInvariant();
        var app = ext switch
        {
            ".docx" or ".doc" or ".odt" or ".rtf" => "Word.Application",
            ".xlsx" or ".xls" or ".ods" => "Excel.Application",
            ".pptx" or ".ppt" or ".odp" => "PowerPoint.Application",
            _ => throw new ConviException($"{ext} is not an Office format."),
        };

        if (Type.GetTypeFromProgID(app) is { } officeType)
        {
            var output = await Out.WriteAsync(desired, tmp => Sta.Run(() => OfficeExport(officeType, app, Path.GetFullPath(input), tmp), ct));
            return (output, "Microsoft Office");
        }

        if (FindLibreOffice() is { } soffice)
        {
            var output = await Out.WriteAsync(desired, tmp => LibreOfficeExport(soffice, input, tmp, ct));
            return (output, "LibreOffice");
        }

        throw new ConviException("Office files need Microsoft Office or LibreOffice installed.", "needs-office");
    }

    private static void OfficeExport(Type type, string app, string input, string output)
    {
        dynamic? office = null;
        try
        {
            office = Activator.CreateInstance(type)!;
            switch (app)
            {
                case "Word.Application":
                {
                    office.Visible = false;
                    office.DisplayAlerts = 0;
                    dynamic doc = office.Documents.Open(FileName: input, ReadOnly: true, AddToRecentFiles: false, Visible: false);
                    try { doc.ExportAsFixedFormat(OutputFileName: output, ExportFormat: 17); }
                    finally { doc.Close(SaveChanges: false); }
                    break;
                }
                case "Excel.Application":
                {
                    office.Visible = false;
                    office.DisplayAlerts = false;
                    dynamic wb = office.Workbooks.Open(Filename: input, ReadOnly: true, AddToMru: false);
                    try { wb.ExportAsFixedFormat(Type: 0, Filename: output); }
                    finally { wb.Close(SaveChanges: false); }
                    break;
                }
                default:
                {
                    // msoTrue = -1, msoFalse = 0; ppSaveAsPDF = 32
                    dynamic pres = office.Presentations.Open(FileName: input, ReadOnly: -1, Untitled: 0, WithWindow: 0);
                    try { pres.SaveAs(FileName: output, FileFormat: 32); }
                    finally { pres.Close(); }
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is not ConviException)
        {
            throw new ConviException($"Office could not convert {Path.GetFileName(input)}: {ex.Message}");
        }
        finally
        {
            try { office?.Quit(); } catch { /* already closed */ }
        }
    }

    public static string? FindLibreOffice()
    {
        string[] candidates =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"LibreOffice\program\soffice.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"LibreOffice\program\soffice.exe"),
        ];
        return candidates.FirstOrDefault(File.Exists);
    }

    private static async Task LibreOfficeExport(string soffice, string input, string output, CancellationToken ct)
    {
        var outDir = Path.Combine(Path.GetDirectoryName(output)!, $".convi-lo-{Guid.NewGuid():N}");
        Directory.CreateDirectory(outDir);
        try
        {
            var profile = new Uri(Path.Combine(outDir, "profile")).AbsoluteUri;
            var args = new[] { $"-env:UserInstallation={profile}", "--headless", "--norestore", "--convert-to", "pdf", "--outdir", outDir, Path.GetFullPath(input) };
            var (code, err) = await Proc.RunAsync(soffice, args, TimeSpan.FromMinutes(3), ct);
            var produced = Path.Combine(outDir, Path.GetFileNameWithoutExtension(input) + ".pdf");
            if (!File.Exists(produced)) throw new ConviException($"LibreOffice could not convert the file (exit {code}). {err}".Trim());
            File.Move(produced, output, overwrite: true);
        }
        finally
        {
            try { Directory.Delete(outDir, true); } catch { /* best effort */ }
        }
    }
}

/// <summary>Runs work on a dedicated STA thread, which Office automation needs.</summary>
internal static class Sta
{
    public static Task Run(Action action, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { action(); tcs.TrySetResult(); }
            catch (Exception ex) { tcs.TrySetException(ex); }
        }) { IsBackground = true, Name = "convi-sta" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ct.Register(() => tcs.TrySetCanceled(ct));
        return tcs.Task;
    }
}

/// <summary>Runs a child process with a deadline and cancellation, killing its whole tree when stopped.</summary>
internal static class Proc
{
    public static async Task<(int Code, string StdErr)> RunAsync(string exe, IEnumerable<string> args, TimeSpan timeout, CancellationToken ct,
        Action<string>? onStdOut = null, Action<string>? onStdErr = null)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var p = new Process { StartInfo = psi };
        var err = new StringBuilder();
        p.OutputDataReceived += (_, e) => { if (e.Data is not null) onStdOut?.Invoke(e.Data); };
        p.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            onStdErr?.Invoke(e.Data);
            lock (err) { if (err.Length < 16_000) err.AppendLine(e.Data); }
        };
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            await p.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch { /* already gone */ }
            if (ct.IsCancellationRequested) throw;
            throw new ConviException($"{Path.GetFileNameWithoutExtension(exe)} took longer than {timeout.TotalSeconds:0} s and was stopped.");
        }
        p.WaitForExit(); // flush async readers
        return (p.ExitCode, err.ToString());
    }
}
