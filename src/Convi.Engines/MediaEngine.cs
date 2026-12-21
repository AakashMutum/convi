using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Convi.Core;

namespace Convi.Engines;

/// <summary>
/// Video and audio through FFmpeg. Hardware encoders (NVIDIA NVENC, Intel
/// Quick Sync, AMD AMF, then Windows Media Foundation) are probed once and
/// used first, with software encoders as the fallback.
/// </summary>
public sealed partial class MediaEngine : IEngine
{
    public async Task<EngineResult> RunAsync(JobRequest job, Target target, IProgress<double> progress, CancellationToken ct)
    {
        var ffmpeg = FfmpegLocator.Find(job.Options.FfmpegPath)
            ?? throw new ConviException("FFmpeg is not installed yet. Open convi and click Get FFmpeg.", "needs-ffmpeg");
        var input = job.Inputs[0];
        var info = await Probe(ffmpeg, input, ct);
        var encoders = job.Options.UseGpu ? Encoders.For(ffmpeg) : Encoders.SoftwareOnly(ffmpeg);

        var plan = BuildPlan(job, target, input, info, encoders);
        var output = await Out.WriteAsync(plan.Output, async tmp =>
        {
            if (target.Id == "vid.gif")
            {
                var palette = Path.Combine(Path.GetTempPath(), $"convi-palette-{Guid.NewGuid():N}.png");
                try
                {
                    await Encode(ffmpeg, input, GifPalette(), palette, info.Duration, new Scaled(progress, 0, 0.4), ct, throwOnFail: true);
                    await Encode(ffmpeg, input, ["-i", palette, .. plan.Args], tmp, info.Duration, new Scaled(progress, 0.4, 0.6), ct, throwOnFail: true);
                }
                finally
                {
                    try { File.Delete(palette); } catch (IOException) { }
                }
                return;
            }
            var ok = await Encode(ffmpeg, input, plan.Args, tmp, info.Duration, progress, ct, throwOnFail: plan.Fallback is null);
            if (!ok && plan.Fallback is not null)
            {
                // Stream copy was refused by the container: transcode instead.
                plan = plan with { Engine = plan.Fallback.Value.Engine };
                await Encode(ffmpeg, input, plan.Fallback.Value.Args, tmp, info.Duration, progress, ct, throwOnFail: true);
            }
        });
        progress.Report(1);
        return new EngineResult([output], plan.Engine);
    }

    // ---------- planning ----------

    internal sealed record Plan(string Output, string[] Args, string Engine, (string[] Args, string Engine)? Fallback = null);

    internal static Plan BuildPlan(JobRequest job, Target target, string input, MediaInfo info, Encoders enc)
    {
        string Dest(string ext) => Out.For(job, input, ext, Out.Suffix(target.Id));
        var inExt = Path.GetExtension(input).ToLowerInvariant();

        switch (target.Id)
        {
            case "vid.mp4":
            {
                var (v, name) = enc.H264(info);
                return new(Dest(".mp4"), [.. Map(info), .. Cfr(info), .. v, .. Aac(), .. NoTitle, "-movflags", "+faststart"], name);
            }
            case "vid.hevc":
            {
                var (v, name) = enc.Hevc(info) ?? throw new ConviException("No HEVC encoder found. HEVC needs a recent GPU or the HEVC Video Extensions.");
                return new(Dest(".mp4"), [.. Map(info), .. Cfr(info), .. v, "-tag:v", "hvc1", .. Aac(), .. NoTitle, "-movflags", "+faststart"], name);
            }
            case "vid.webm":
            {
                var (v, name) = enc.WebM(info);
                return new(Dest(".webm"), [.. Map(info), .. Cfr(info), .. v, "-c:a", "libopus", "-b:a", "128k", .. NoTitle], name);
            }
            case "vid.mkv":
            {
                var (v, name) = enc.H264(info);
                return new(Dest(".mkv"), ["-map", "0", "-c", "copy", .. NoTitle], "stream copy", ([.. Map(info), .. Cfr(info), .. v, .. Aac(), .. NoTitle], name));
            }
            case "vid.mov":
            {
                var (v, name) = enc.H264(info);
                return new(Dest(".mov"), [.. Map(info), "-c", "copy", .. NoTitle, "-movflags", "+faststart"], "stream copy",
                    ([.. Map(info), .. Cfr(info), .. v, .. Aac(), .. NoTitle, "-movflags", "+faststart"], name));
            }
            case "vid.gif":
                // Second pass; the palette from GifPalette() is the second input.
                return new(Dest(".gif"),
                [
                    "-lavfi", $"[0:V:0]{GifFrames}[x];[x][1:v]paletteuse=dither=bayer:bayer_scale=4", "-an", "-loop", "0",
                ], "gif palette");

            case "aud.mp3" or "aud.m4a" or "aud.wav" or "aud.flac" or "aud.opus" or "aud.ogg":
            {
                if (!info.HasAudio) throw new ConviException($"{Path.GetFileName(input)} has no sound track.");
                var ext = target.OutputExtension!;
                var (a, name) = AudioCodec(ext);
                return new(Dest(ext), ["-vn", "-map", "0:a:0", .. a], name);
            }

            case "tool.video-25mb":
                return SizeTarget(25L * 1000 * 1000);
            case "tool.video-10mb":
                return SizeTarget(10L * 1000 * 1000);
            case "tool.video-720p":
            {
                var (v, name) = enc.H264(info);
                return new(Dest(".mp4"), [.. Map(info), "-vf", "scale=-2:'min(720,ih)'", .. Cfr(info), .. v, .. Aac(), .. NoTitle, "-movflags", "+faststart"], name);
            }
            case "tool.video-mute":
                return new(Dest(inExt), ["-map", "0", "-map", "-0:a", "-c", "copy", .. NoTitle], "stream copy");
            case "tool.audio-normalize":
            {
                var ext = inExt is ".mp3" or ".m4a" or ".wav" or ".flac" or ".opus" or ".ogg" ? inExt : ".m4a";
                var (a, name) = AudioCodec(ext);
                return new(Dest(ext), ["-vn", "-af", "loudnorm=I=-16:TP=-1.5:LRA=11", .. a], name + " + loudnorm");
            }
            default:
                throw new ConviException($"The media engine cannot run {target.Id}.");
        }

        Plan SizeTarget(long bytes)
        {
            if (info.Duration <= TimeSpan.Zero) throw new ConviException("Could not read the video length, so a size target is not possible.");
            const int audioKbps = 96;
            var totalKbps = bytes * 8 / 1000.0 * 0.96 / info.Duration.TotalSeconds;
            var videoKbps = (int)Math.Max(120, totalKbps - (info.HasAudio ? audioKbps : 0));
            var height = videoKbps switch { < 500 => 480, < 1500 => 720, _ => 1080 };
            var (v, name) = enc.H264Bitrate(videoKbps);
            string[] audio = info.HasAudio ? ["-c:a", "aac", "-b:a", $"{audioKbps}k"] : ["-an"];
            return new(Dest(".mp4"),
                [.. Map(info), "-vf", $"scale=-2:'min({height},ih)'", .. Cfr(info), .. v, .. audio, .. NoTitle, "-movflags", "+faststart"], name);
        }
    }

    private const string GifFrames = "fps=12,scale='min(640,iw)':-2:flags=lanczos";

    /// <summary>
    /// First GIF pass: one palette for the whole video. Doing this in the same command as the GIF
    /// (split, palettegen, paletteuse) makes FFmpeg hold every frame in memory until the end:
    /// 6.5 GB for a 10 minute video, so long files failed with "Nothing was written".
    /// </summary>
    internal static string[] GifPalette() =>
        ["-map", "0:V:0", "-an", "-vf", GifFrames + ",palettegen=stats_mode=diff", "-frames:v", "1", "-update", "1"];

    // 0:V skips cover art and thumbnails, which FFmpeg also lists as video streams.
    private static string[] Map(MediaInfo info) =>
        info.HasAudio ? ["-map", "0:V:0", "-map", "0:a:0?"] : ["-map", "0:V:0"];

    /// <summary>
    /// A steady frame rate equal to the source's. MKV files from screen recorders and phones
    /// often have a variable frame rate, which many players (Windows Media Player included)
    /// stutter on once it is in an MP4. It also tells hardware encoders the real rate.
    /// </summary>
    internal static string[] Cfr(MediaInfo info) => info.Rate is { } r ? ["-fps_mode", "cfr", "-r", r] : [];

    /// <summary>
    /// The source's title tag is often its old file name (MKV muxers write it), and players
    /// show it instead of the new name, so video results leave it out.
    /// </summary>
    private static readonly string[] NoTitle = ["-metadata", "title=", "-metadata:s:v", "title="];

    private static string[] Aac() => ["-c:a", "aac", "-b:a", "160k"];

    internal static (string[] Args, string Name) AudioCodec(string ext) => ext switch
    {
        ".mp3" => (["-c:a", "libmp3lame", "-q:a", "2"], "libmp3lame"),
        ".m4a" => (["-c:a", "aac", "-b:a", "192k"], "aac"),
        ".wav" => (["-c:a", "pcm_s16le"], "pcm"),
        ".flac" => (["-c:a", "flac"], "flac"),
        ".opus" => (["-c:a", "libopus", "-b:a", "128k"], "libopus"),
        ".ogg" => (["-c:a", "libvorbis", "-q:a", "5"], "libvorbis"),
        _ => throw new ConviException($"Cannot write {ext} audio."),
    };

    // ---------- running ----------

    private sealed class Scaled(IProgress<double> inner, double start, double span) : IProgress<double>
    {
        public void Report(double value) => inner.Report(start + value * span);
    }

    private static async Task<bool> Encode(string ffmpeg, string input, string[] args, string output, TimeSpan duration,
        IProgress<double> progress, CancellationToken ct, bool throwOnFail)
    {
        string[] full = ["-hide_banner", "-nostdin", "-y", "-loglevel", "error", "-progress", "pipe:1", "-nostats", "-i", input, .. args, output];
        var (code, err) = await Proc.RunAsync(ffmpeg, full, TimeSpan.FromHours(6), ct, onStdOut: line =>
        {
            if (duration <= TimeSpan.Zero || !line.StartsWith("out_time_us=", StringComparison.Ordinal)) return;
            if (long.TryParse(line.AsSpan(12), out var us) && us > 0)
                progress.Report(Math.Clamp(us / 1_000_000.0 / duration.TotalSeconds, 0, 0.99));
        });
        if (code == 0) return true;
        if (!throwOnFail) return false;
        var reason = err.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? $"exit code {code}";
        throw new ConviException($"FFmpeg failed: {reason}");
    }

    // ---------- probing ----------

    internal sealed record MediaInfo(TimeSpan Duration, int Width, int Height, double Fps, bool HasAudio, bool HasVideo)
    {
        /// <summary>The source frame rate for -r, exact for the NTSC rates; null when unknown or implausible.</summary>
        public string? Rate { get; init; }
    }

    [GeneratedRegex(@"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)")]
    private static partial Regex DurationRx();

    [GeneratedRegex(@"Stream #\S+.*?Video:.*?(\d{2,5})x(\d{2,5})")]
    private static partial Regex VideoRx();

    [GeneratedRegex(@"(\d+(?:\.\d+)?) fps")]
    private static partial Regex FpsRx();

    [GeneratedRegex(@"(\d+(?:\.\d+)?)(k?) tbr")]
    private static partial Regex TbrRx();

    internal static async Task<MediaInfo> Probe(string ffmpeg, string input, CancellationToken ct)
    {
        // "ffmpeg -i file" prints stream info on stderr and exits with an error; that is expected.
        var (_, err) = await Proc.RunAsync(ffmpeg, ["-hide_banner", "-nostdin", "-i", input], TimeSpan.FromSeconds(30), ct);
        return ParseInfo(err);
    }

    internal static MediaInfo ParseInfo(string text)
    {
        var duration = TimeSpan.Zero;
        if (DurationRx().Match(text) is { Success: true } d)
            duration = TimeSpan.FromHours(int.Parse(d.Groups[1].Value)) + TimeSpan.FromMinutes(int.Parse(d.Groups[2].Value))
                       + TimeSpan.FromSeconds(double.Parse(d.Groups[3].Value, CultureInfo.InvariantCulture));
        int w = 0, h = 0;
        double fps = 30;
        string? rate = null;
        var video = text.Split('\n').FirstOrDefault(l => l.Contains("Video:", StringComparison.Ordinal) && !l.Contains("attached pic", StringComparison.Ordinal));
        if (video is not null)
        {
            if (VideoRx().Match(video) is { Success: true } v) { w = int.Parse(v.Groups[1].Value); h = int.Parse(v.Groups[2].Value); }
            double? found = null;
            if (FpsRx().Match(video) is { Success: true } f) found = double.Parse(f.Groups[1].Value, CultureInfo.InvariantCulture);
            else if (TbrRx().Match(video) is { Success: true } t && t.Groups[2].Value.Length == 0) found = double.Parse(t.Groups[1].Value, CultureInfo.InvariantCulture);
            if (found is { } x)
            {
                fps = x;
                rate = ExactRate(x);
            }
        }
        var hasAudio = text.Contains("Audio:", StringComparison.Ordinal);
        return new MediaInfo(duration, w, h, fps, hasAudio, video is not null) { Rate = rate };
    }

    /// <summary>29.97 becomes 30000/1001 so frames are not dropped or repeated over a long video.</summary>
    internal static string? ExactRate(double fps)
    {
        if (fps < 5 || fps > 240) return null;
        foreach (var n in new[] { 24, 30, 48, 60, 120, 240 })
            if (Math.Abs(fps - n * 1000.0 / 1001) < 0.011) return $"{n * 1000}/1001";
        return Math.Round(fps, 3).ToString(CultureInfo.InvariantCulture);
    }
}

/// <summary>Finds ffmpeg.exe: bundled, downloaded by convi, or on PATH.</summary>
public static class FfmpegLocator
{
    public static string DownloadFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "convi", "engines");

    public static string? Find(string? preferred = null)
    {
        if (!string.IsNullOrEmpty(preferred) && File.Exists(preferred)) return preferred;
        string[] local =
        [
            Path.Combine(AppContext.BaseDirectory, "engines", "ffmpeg.exe"),
            Path.Combine(DownloadFolder, "ffmpeg.exe"),
        ];
        foreach (var p in local) if (File.Exists(p)) return p;
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        return path.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(dir => Path.Combine(dir.Trim('"'), "ffmpeg.exe"))
            .FirstOrDefault(File.Exists);
    }
}

/// <summary>
/// The encoders that actually work on this PC. Being listed by FFmpeg is not
/// enough (NVENC is listed on PCs without an NVIDIA card), so each candidate
/// encodes a few frames once. Results are cached per FFmpeg build.
/// </summary>
public sealed class Encoders
{
    private static readonly string[] H264Order = ["h264_nvenc", "h264_qsv", "h264_amf", "h264_mf", "libopenh264"];
    private static readonly string[] HevcOrder = ["hevc_nvenc", "hevc_qsv", "hevc_amf", "hevc_mf"];
    private static readonly string[] Av1Order = ["av1_nvenc", "av1_qsv", "av1_amf", "libsvtav1", "libaom-av1"];
    private static readonly string[] Vp9 = ["libvpx-vp9"];
    private static readonly HashSet<string> Software = ["libopenh264", "libsvtav1", "libaom-av1", "libvpx-vp9"];

    private static readonly object Gate = new();
    private static Encoders? cached;

    public IReadOnlyList<string> Working { get; }

    private Encoders(IReadOnlyList<string> working) => Working = working;

    public static Encoders For(string ffmpeg)
    {
        lock (Gate) return cached ??= Load(ffmpeg);
    }

    public static Encoders SoftwareOnly(string ffmpeg) =>
        new(For(ffmpeg).Working.Where(Software.Contains).Append("h264_mf").Distinct().ToList());

    /// <summary>For tests: a fixed list of working encoders.</summary>
    public static Encoders Fixed(params string[] names) => new(names);

    public bool Has(string name) => Working.Contains(name);

    private static Encoders Load(string ffmpeg)
    {
        var fi = new FileInfo(ffmpeg);
        var key = $"{fi.Length}-{fi.LastWriteTimeUtc.Ticks}";
        var cacheFile = Path.Combine(Settings.Folder, "encoders.json");
        try
        {
            if (File.Exists(cacheFile) && JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(cacheFile)) is { } map
                && map.TryGetValue(key, out var hit))
                return new Encoders(hit);
        }
        catch { /* re-probe */ }

        var listed = ListEncoders(ffmpeg);
        var candidates = H264Order.Concat(HevcOrder).Concat(Av1Order).Concat(Vp9).Where(listed.Contains).ToList();
        var working = candidates.AsParallel().Where(e => Software.Contains(e) || TryEncoder(ffmpeg, e)).ToList();
        // keep preference order
        working = candidates.Where(working.Contains).ToList();

        try
        {
            Directory.CreateDirectory(Settings.Folder);
            File.WriteAllText(cacheFile, JsonSerializer.Serialize(new Dictionary<string, string[]> { [key] = working.ToArray() }));
        }
        catch { /* cache is optional */ }
        return new Encoders(working);
    }

    private static HashSet<string> ListEncoders(string ffmpeg)
    {
        var (_, _, stdout) = RunSync(ffmpeg, "-hide_banner -encoders", 15_000);
        var set = new HashSet<string>();
        foreach (var line in stdout.Split('\n'))
        {
            var parts = line.Trim().Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && parts[0].Length == 6 && parts[0][0] is 'V' or 'A') set.Add(parts[1]);
        }
        return set;
    }

    private static bool TryEncoder(string ffmpeg, string encoder)
    {
        var (ok, _, _) = RunSync(ffmpeg,
            $"-hide_banner -loglevel error -f lavfi -i color=c=black:s=320x240:r=30:d=0.2 -frames:v 5 -pix_fmt yuv420p -c:v {encoder} -f null -",
            15_000);
        return ok;
    }

    private static (bool Ok, string Err, string Out) RunSync(string exe, string args, int timeoutMs)
    {
        try
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, args)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardError = true, RedirectStandardOutput = true,
            })!;
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs)) { p.Kill(true); return (false, "timeout", ""); }
            return (p.ExitCode == 0, errTask.Result, outTask.Result);
        }
        catch (Exception ex)
        {
            return (false, ex.Message, "");
        }
    }

    // ---------- argument sets ----------

    internal (string[] Args, string Name) H264(MediaEngine.MediaInfo info)
    {
        var name = H264Order.FirstOrDefault(Has) ?? throw new ConviException("No H.264 encoder is available.");
        string[] args = name switch
        {
            "h264_nvenc" => ["-c:v", name, "-preset", "p5", "-rc", "vbr", "-cq", "23", "-b:v", "0"],
            "h264_qsv" => ["-c:v", name, "-preset", "medium", "-global_quality", "23"],
            "h264_amf" => ["-c:v", name, "-quality", "balanced", "-rc", "cqp", "-qp_i", "22", "-qp_p", "24"],
            _ => ["-c:v", name, "-b:v", $"{EstimateKbps(info)}k"],
        };
        return ([.. args, "-pix_fmt", "yuv420p"], name);
    }

    internal (string[] Args, string Name) H264Bitrate(int kbps)
    {
        var name = H264Order.FirstOrDefault(Has) ?? throw new ConviException("No H.264 encoder is available.");
        string[] rc = name == "h264_nvenc" ? ["-rc", "vbr"] : [];
        return (["-c:v", name, .. rc, "-b:v", $"{kbps}k", "-maxrate", $"{kbps * 3 / 2}k", "-bufsize", $"{kbps * 2}k", "-pix_fmt", "yuv420p"], name);
    }

    internal (string[] Args, string Name)? Hevc(MediaEngine.MediaInfo info)
    {
        var name = HevcOrder.FirstOrDefault(Has);
        if (name is null) return null;
        string[] args = name switch
        {
            "hevc_nvenc" => ["-c:v", name, "-preset", "p5", "-rc", "vbr", "-cq", "28", "-b:v", "0"],
            "hevc_qsv" => ["-c:v", name, "-preset", "medium", "-global_quality", "27"],
            "hevc_amf" => ["-c:v", name, "-quality", "balanced", "-rc", "cqp", "-qp_i", "26", "-qp_p", "28"],
            _ => ["-c:v", name, "-b:v", $"{EstimateKbps(info) * 6 / 10}k"],
        };
        return ([.. args, "-pix_fmt", "yuv420p"], name);
    }

    internal (string[] Args, string Name) WebM(MediaEngine.MediaInfo info)
    {
        var av1 = Av1Order.FirstOrDefault(Has);
        string[]? args = av1 switch
        {
            "av1_nvenc" => ["-c:v", av1, "-preset", "p5", "-rc", "vbr", "-cq", "32", "-b:v", "0"],
            "av1_qsv" => ["-c:v", av1, "-preset", "medium", "-global_quality", "30"],
            "av1_amf" => ["-c:v", av1, "-quality", "balanced"],
            "libsvtav1" => ["-c:v", av1, "-preset", "10", "-crf", "35"],
            _ => null,
        };
        if (args is not null) return ([.. args, "-pix_fmt", "yuv420p"], av1!);
        if (Has("libvpx-vp9"))
            return (["-c:v", "libvpx-vp9", "-deadline", "realtime", "-cpu-used", "6", "-row-mt", "1", "-crf", "32", "-b:v", "0"], "libvpx-vp9");
        throw new ConviException("No WebM video encoder is available in this FFmpeg build.");
    }

    /// <summary>About 0.1 bits per pixel per frame: visually clean for most footage.</summary>
    internal static int EstimateKbps(MediaEngine.MediaInfo info)
    {
        if (info.Width == 0 || info.Height == 0) return 5000;
        var kbps = info.Width * info.Height * Math.Min(info.Fps, 60) * 0.1 / 1000;
        return (int)Math.Clamp(kbps, 800, 40_000);
    }
}
