using System.IO.Compression;
using System.Net.Http;
using Convi.Engines;

namespace Convi.App.Services;

/// <summary>
/// Release builds ship FFmpeg in the engines folder. For builds without it,
/// this fetches the LGPL Windows build on request (about 90 MB) into
/// %LOCALAPPDATA%\convi\engines.
/// </summary>
public static class FfmpegInstaller
{
    public const string Url = "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-lgpl.zip";

    public static async Task<string> InstallAsync(IProgress<double> progress, CancellationToken ct)
    {
        var dir = FfmpegLocator.DownloadFolder;
        Directory.CreateDirectory(dir);
        var zipPath = Path.Combine(dir, "ffmpeg-download.zip");

        using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) })
        {
            http.DefaultRequestHeaders.UserAgent.ParseAdd("convi");
            using var resp = await http.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength ?? 0;
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using var dst = File.Create(zipPath);
            var buffer = new byte[1 << 16];
            long read = 0;
            int n;
            while ((n = await src.ReadAsync(buffer, ct)) > 0)
            {
                await dst.WriteAsync(buffer.AsMemory(0, n), ct);
                read += n;
                if (total > 0) progress.Report(read * 0.95 / total);
            }
        }

        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            foreach (var name in new[] { "ffmpeg.exe", "ffprobe.exe" })
            {
                var entry = zip.Entries.FirstOrDefault(e => e.FullName.EndsWith("/bin/" + name, StringComparison.OrdinalIgnoreCase))
                            ?? throw new InvalidDataException($"{name} is missing from the download.");
                entry.ExtractToFile(Path.Combine(dir, name), overwrite: true);
            }
            // Keep the licence next to the binaries.
            zip.Entries.FirstOrDefault(e => e.Name.Equals("LICENSE.txt", StringComparison.OrdinalIgnoreCase))
                ?.ExtractToFile(Path.Combine(dir, "FFMPEG-LICENSE.txt"), overwrite: true);
        }
        finally
        {
            File.Delete(zipPath);
        }
        progress.Report(1);
        return Path.Combine(dir, "ffmpeg.exe");
    }
}
