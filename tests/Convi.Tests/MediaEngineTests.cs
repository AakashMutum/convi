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
    public void Converts_video_and_audio(string target, string ext)
    {
        if (Ffmpeg is null) return;
        var result = Run(target, Clip());
        var output = Assert.Single(result.Outputs);
        Assert.EndsWith(ext, output);
        Assert.True(new FileInfo(output).Length > 1000);
        var info = MediaEngine.Probe(Ffmpeg, output, CancellationToken.None).GetAwaiter().GetResult();
        if (ext != ".gif") Assert.InRange(info.Duration.TotalSeconds, 3.5, 4.5);
        if (target == "tool.video-mute") Assert.False(info.HasAudio);
    }

    [Fact]
    public void Lists_working_encoders()
    {
        if (Ffmpeg is null) return;
        var working = Encoders.For(Ffmpeg).Working;
        Assert.NotEmpty(working);
    }
}
