using Convi.Core;

namespace Convi.Tests;

public class FormatTests
{
    [Theory]
    [InlineData("a.JPG", FileKind.Image)]
    [InlineData("a.heic", FileKind.Image)]
    [InlineData("a.svg", FileKind.Vector)]
    [InlineData("a.pdf", FileKind.Pdf)]
    [InlineData("a.docx", FileKind.Document)]
    [InlineData("a.md", FileKind.Markup)]
    [InlineData("a.mkv", FileKind.Video)]
    [InlineData("a.flac", FileKind.Audio)]
    [InlineData("a.xyz", FileKind.Unknown)]
    public void Detects_kind_by_extension(string path, FileKind kind) => Assert.Equal(kind, Formats.KindOf(path));
}

public class TargetTests
{
    [Fact]
    public void Images_get_image_targets_but_not_their_own_format()
    {
        var ids = TargetCatalog.For(["a.png", "b.png"], TargetMode.Convert).Select(t => t.Id).ToList();
        Assert.Contains("img.webp", ids);
        Assert.Contains("img.jpg", ids);
        Assert.DoesNotContain("img.png", ids);
        Assert.DoesNotContain("vid.mp4", ids);
    }

    [Fact]
    public void Mixed_formats_keep_every_shared_target()
    {
        var ids = TargetCatalog.For(["a.png", "b.jpg"], TargetMode.Convert).Select(t => t.Id).ToList();
        Assert.Contains("img.png", ids);
        Assert.Contains("img.jpg", ids);
    }

    [Fact]
    public void Mixed_kinds_only_share_actions()
    {
        Assert.Empty(TargetCatalog.For(["a.png", "b.mp4"], TargetMode.Convert));
        Assert.Contains(TargetCatalog.For(["a.png", "b.mp4"], TargetMode.Actions), t => t.Id == "act.zip");
    }

    [Fact]
    public void Video_can_become_audio()
    {
        var ids = TargetCatalog.For(["clip.mov"], TargetMode.Convert).Select(t => t.Id).ToList();
        Assert.Contains("aud.mp3", ids);
        Assert.Contains("vid.mp4", ids);
        Assert.DoesNotContain("vid.mov", ids);
    }

    [Fact]
    public void Availability_filter_hides_targets()
    {
        var ids = TargetCatalog.For(["a.png"], TargetMode.Convert, t => t.Id != "img.jxl").Select(t => t.Id);
        Assert.DoesNotContain("img.jxl", ids);
    }

    [Fact]
    public void Target_ids_are_unique() =>
        Assert.Equal(TargetCatalog.All.Count, TargetCatalog.All.Select(t => t.Id).Distinct().Count());
}

public class PlannerTests
{
    [Fact]
    public void One_job_per_file_unless_the_target_combines()
    {
        var files = new[] { "a.png", "b.png", "c.mp4" };
        Assert.Equal(2, JobPlanner.Plan(TargetCatalog.Get("img.webp"), files, "", new()).Count);
        var merged = JobPlanner.Plan(TargetCatalog.Get("tool.images-pdf"), files, "", new());
        Assert.Single(merged);
        Assert.Equal(2, merged[0].Inputs.Length);
    }
}

public class OutputPathTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("convi-test-").FullName;

    public void Dispose() => Directory.Delete(dir, true);

    [Fact]
    public void Never_overwrites()
    {
        Assert.Equal(Path.Combine(dir, "photo.webp"), OutputPaths.Free(dir, "photo", ".webp"));
        File.WriteAllText(Path.Combine(dir, "photo.webp"), "x");
        Assert.Equal(Path.Combine(dir, "photo (2).webp"), OutputPaths.Free(dir, "photo", ".webp"));
        File.WriteAllText(Path.Combine(dir, "photo (2).webp"), "x");
        Assert.Equal(Path.Combine(dir, "photo (3).webp"), OutputPaths.Free(dir, "photo", "webp"));
    }

    [Fact]
    public void Commit_moves_to_a_free_name_if_taken_meanwhile()
    {
        var desired = Path.Combine(dir, "out.txt");
        var tmp = OutputPaths.TempFor(desired);
        File.WriteAllText(tmp, "new");
        File.WriteAllText(desired, "someone else");
        var final = OutputPaths.Commit(tmp, desired);
        Assert.Equal(Path.Combine(dir, "out (2).txt"), final);
        Assert.Equal("someone else", File.ReadAllText(desired));
        Assert.False(File.Exists(tmp));
    }
}

public class SizeTests
{
    [Theory]
    [InlineData(512, "512 B")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(2_516_582, "2.4 MB")]
    public void Formats_sizes(long bytes, string text) => Assert.Equal(text, Sizes.Format(bytes));

    [Fact]
    public void Describes_change() => Assert.Equal("2 MB to 512 KB, 75% smaller", Sizes.Change(2 * 1024 * 1024, 512 * 1024));
}

public class SettingsTests
{
    [Fact]
    public void Round_trips_and_survives_a_broken_file()
    {
        var path = Path.Combine(Path.GetTempPath(), $"convi-settings-{Guid.NewGuid():N}.json");
        try
        {
            new Settings { Quality = 70, Theme = ThemeChoice.Dark }.Save(path);
            var loaded = Settings.Load(path);
            Assert.Equal(70, loaded.Quality);
            Assert.Equal(ThemeChoice.Dark, loaded.Theme);
            File.WriteAllText(path, "{ not json");
            Assert.Equal(85, Settings.Load(path).Quality);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class WireTests
{
    [Fact]
    public void Commands_round_trip()
    {
        var cmd = new WorkerCommand { Type = "run", Job = new JobRequest { Id = "j1", TargetId = "img.webp", Inputs = ["C:\\a b\\c.png"] } };
        var back = Wire.Decode<WorkerCommand>(Wire.Encode(cmd))!;
        Assert.Equal("img.webp", back.Job!.TargetId);
        Assert.Equal("C:\\a b\\c.png", back.Job.Inputs[0]);
        Assert.DoesNotContain("\n", Wire.Encode(cmd));
    }
}
