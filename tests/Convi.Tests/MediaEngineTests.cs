using System.Diagnostics;
using Convi.Core;
using Convi.Engines;

namespace Convi.Tests;

/// <summary>
/// End-to-end video and audio conversions. They need ffmpeg.exe (set
/// CONVI_FFMPEG, or have it on PATH or in %LOCALAPPDATA%\convi\engines);
/// without it they return early. CI downloads FFmpeg so they run there.
/// </summary>
public class MediaEngineTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("convi-media-").FullName;
    private static readonly string? Ffmpeg = FfmpegLocator.Find(Environment.GetEnvironmentVariable("CONVI_FFMPEG"));

    public void Dispose()
    {
        try { Directory.Delete(dir, true); } catch { /* best effort */ }
    }

    private string Clip()
    {
        var path = Path.Combine(dir, "clip.mp4");
        if (File.Exists(path)) return path;
        // 4 s test pattern with a tone, encoded with whatever H.264 or MPEG-4 encoder this build has.
        var psi = new ProcessStartInfo(Ffmpeg!,
            "-hide_banner -loglevel error -f lavfi -i testsrc2=s=640x360:r=30:d=4 -f lavfi -i sine=f=440:d=4 " +
            $"-c:v mpeg4 -q:v 4 -c:a aac -shortest \"{path}\"") { UseShellExecute = false, CreateNoWindow = true };
        using var p = Process.Start(psi)!;
        p.WaitForExit(60_000);
        Assert.True(File.Exists(path), "could not make the test clip");
        return path;
    }

    private EngineResult Run(string target, string input) =>
        EngineHost.RunAsync(new JobRequest { Id = "t", TargetId = target, Inputs = [input], Options = new JobOptions { FfmpegPath = Ffmpeg } })
            .GetAwaiter().GetResult();

    [Theory]
    [InlineData("vid.mp4", ".mp4")]
    [InlineData("vid.webm", ".webm")]
    [InlineData("vid.mkv", ".mkv")]
    [InlineData("vid.gif", ".gif")]
    [InlineData("aud.mp3", ".mp3")]
    [InlineData("aud.m4a", ".m4a")]
    [InlineData("aud.opus", ".opus")]
    [InlineData("aud.flac", ".flac")]
    [InlineData("tool.video-10mb", ".mp4")]
    [InlineData("tool.video-mute", ".mp4")]
    public async Task Converts_video_and_audio(string target, string ext)
    {
        if (Ffmpeg is null) return;
        var result = Run(target, Clip());
        var output = Assert.Single(result.Outputs);
        Assert.EndsWith(ext, output);
        Assert.True(new FileInfo(output).Length > 1000);
        var info = await MediaEngine.Probe(Ffmpeg, output, CancellationToken.None);
        if (ext != ".gif") Assert.InRange(info.Duration.TotalSeconds, 3.5, 4.5);
        if (target == "tool.video-mute") Assert.False(info.HasAudio);
    }

    private string Ffmpeg_(string args)
    {
        var psi = new ProcessStartInfo(Ffmpeg!, "-hide_banner -loglevel error " + args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        using var p = Process.Start(psi)!;
        var text = p.StandardOutput.ReadToEnd();
        p.WaitForExit(60_000);
        return text;
    }

    private string RunProbe(string file, string entries)
    {
        var ffprobe = Path.Combine(Path.GetDirectoryName(Ffmpeg!)!, "ffprobe.exe");
        if (!File.Exists(ffprobe)) return "";
        var psi = new ProcessStartInfo(ffprobe, $"-v error -select_streams v:0 -count_frames -show_entries {entries} -of csv=p=0 \"{file}\"")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        using var p = Process.Start(psi)!;
        var text = p.StandardOutput.ReadToEnd().Trim();
        p.WaitForExit(60_000);
        return text;
    }

    [Fact]
    public void Mkv_with_variable_frame_rate_and_title_gives_a_steady_mp4_without_the_old_name()
    {
        if (Ffmpeg is null) return;
        // A 60 fps screen-recording-like MKV that drops every 7th frame, titled with its own file name.
        var mkv = Path.Combine(dir, "screen recording.mkv");
        Ffmpeg_("-f lavfi -i testsrc2=s=640x360:r=60:d=4 -f lavfi -i sine=f=440:d=4 " +
                "-vf \"select='not(eq(mod(n\\,7)\\,3))'\" -fps_mode vfr -c:v mpeg4 -q:v 4 -c:a aac -shortest " +
                $"-metadata title=\"screen recording.mkv\" \"{mkv}\"");
        Assert.True(File.Exists(mkv), "could not make the test MKV");

        var output = Assert.Single(Run("vid.mp4", mkv).Outputs);
        var meta = Ffmpeg_($"-i \"{output}\" -f ffmetadata -");
        Assert.DoesNotContain("screen recording", meta);

        var rates = RunProbe(output, "stream=r_frame_rate,avg_frame_rate,nb_read_frames");
        if (rates.Length == 0) return; // no ffprobe next to this ffmpeg
        var parts = rates.Split(',');
        Assert.Equal("60/1", parts[0]);
        Assert.Equal("60/1", parts[1]);
        Assert.InRange(int.Parse(parts[2]), 235, 245); // 4 s at a steady 60 fps
    }

    [Fact]
    public void Mkv_with_cover_and_subtitles_becomes_a_gif()
    {
        if (Ffmpeg is null) return;
        var cover = Path.Combine(dir, "cover.png");
        Ffmpeg_($"-f lavfi -i color=red:s=1600x1600:d=1 -frames:v 1 \"{cover}\"");
        var srt = Path.Combine(dir, "s.srt");
        File.WriteAllText(srt, "1\n00:00:00,500 --> 00:00:03,000\nHello\n");
        var mkv = Path.Combine(dir, "film.mkv");
        Ffmpeg_($"-f lavfi -i testsrc2=s=640x360:r=24:d=4 -i \"{srt}\" -map 0 -map 1 -c:v mpeg4 -q:v 4 -c:s ass " +
                $"-attach \"{cover}\" -metadata:s:t:0 mimetype=image/png -metadata:s:t:0 filename=cover.png \"{mkv}\"");
        Assert.True(File.Exists(mkv), "could not make the test MKV");

        var gif = Assert.Single(Run("vid.gif", mkv).Outputs);
        Assert.Equal("GIF89a", File.ReadAllText(gif)[..6]);
        Assert.Empty(Directory.GetFiles(Path.GetTempPath(), "convi-palette-*.png"));
    }

    [Fact]
    public void Lists_working_encoders()
    {
        if (Ffmpeg is null) return;
        var working = Encoders.For(Ffmpeg).Working;
        Assert.NotEmpty(working);
    }
}
