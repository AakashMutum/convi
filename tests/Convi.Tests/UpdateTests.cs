using System.Net;
using System.Security.Cryptography;
using Convi.Core;

namespace Convi.Tests;

/// <summary>Finding, offering and downloading a newer convi, against a local stand-in for GitHub.</summary>
public class UpdateTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("convi-update-").FullName;

    public void Dispose() => Directory.Delete(dir, true);

    private static string ReleaseJson(string tag, string baseUrl = "https://example.invalid", bool prerelease = false) => $$"""
        {
          "tag_name": "{{tag}}",
          "html_url": "https://github.com/AakashMutum/convi/releases/tag/{{tag}}",
          "draft": false,
          "prerelease": {{(prerelease ? "true" : "false")}},
          "body": "### Added\r\n\r\n* In-app updates.\r\n* [Docs](https://example.invalid) for **it**.\r\n",
          "assets": [
            { "name": "convi-portable.zip", "browser_download_url": "{{baseUrl}}/convi-portable.zip" },
            { "name": "convi-setup.exe", "browser_download_url": "{{baseUrl}}/convi-setup.exe" },
            { "name": "SHA256SUMS.txt", "browser_download_url": "{{baseUrl}}/SHA256SUMS.txt" }
          ]
        }
        """;

    [Fact]
    public void Reads_the_github_latest_release_answer()
    {
        var r = Updates.Parse(ReleaseJson("v0.5.0"))!;
        Assert.Equal(new Version(0, 5, 0), r.Version);
        Assert.Equal("https://example.invalid/convi-setup.exe", r.SetupUrl);
        Assert.Equal("https://example.invalid/SHA256SUMS.txt", r.SumsUrl);
        Assert.Null(Updates.Parse(ReleaseJson("v0.5.0", prerelease: true)));
        Assert.Null(Updates.Parse("""{"message":"API rate limit exceeded"}"""));
        Assert.Null(Updates.Parse("not json"));
    }

    [Fact]
    public void Offers_only_newer_versions_that_were_not_dismissed_or_put_off()
    {
        var r = Updates.Parse(ReleaseJson("v0.5.0"))!;
        var now = DateTimeOffset.Now;
        Assert.True(Updates.ShouldOffer(r, new Version(0, 4, 0, 0), new Settings(), now));
        Assert.False(Updates.ShouldOffer(r, new Version(0, 5, 0, 0), new Settings(), now));
        Assert.False(Updates.ShouldOffer(r, new Version(0, 6, 0), new Settings(), now));
        Assert.False(Updates.ShouldOffer(r, new Version(0, 4, 0), new Settings { DismissedUpdate = "0.5.0" }, now));
        Assert.True(Updates.ShouldOffer(r, new Version(0, 4, 0), new Settings { DismissedUpdate = "0.4.1" }, now));
        Assert.False(Updates.ShouldOffer(r, new Version(0, 4, 0), new Settings { RemindUpdateAfter = now.AddHours(3) }, now));
        Assert.True(Updates.ShouldOffer(r, new Version(0, 4, 0), new Settings { RemindUpdateAfter = now.AddHours(-1) }, now));
        Assert.True(Updates.IsNewer(new Version(1, 0, 0), new Version(0, 10, 9)));
    }

    [Fact]
    public void Turns_release_notes_into_plain_lines()
    {
        var notes = Updates.PlainNotes(Updates.Parse(ReleaseJson("v0.5.0"))!.Notes);
        Assert.Equal("Added\n\n\u2022 In-app updates.\n\u2022 Docs for it.", notes);
    }

    [Fact]
    public void Survives_settings_round_trip()
    {
        var path = Path.Combine(dir, "settings.json");
        var after = DateTimeOffset.Now.AddDays(1);
        new Settings { DismissedUpdate = "0.5.0", RemindUpdateAfter = after }.Save(path);
        var back = Settings.Load(path);
        Assert.Equal("0.5.0", back.DismissedUpdate);
        Assert.Equal(after, back.RemindUpdateAfter);
    }

    /// <summary>Serves a release answer, an installer and its checksum file on localhost.</summary>
    private sealed class FakeGitHub : IDisposable
    {
        private readonly HttpListener listener = new();
        public string Url { get; }
        public FakeGitHub(byte[] setup, string sums)
        {
            var port = Random.Shared.Next(20000, 60000);
            Url = $"http://127.0.0.1:{port}";
            listener.Prefixes.Add(Url + "/");
            listener.Start();
            _ = Task.Run(async () =>
            {
                while (listener.IsListening)
                {
                    HttpListenerContext ctx;
                    try { ctx = await listener.GetContextAsync(); } catch { return; }
                    var body = ctx.Request.Url!.AbsolutePath switch
                    {
                        "/latest" => System.Text.Encoding.UTF8.GetBytes(ReleaseJson("v9.0.0", Url)),
                        "/convi-setup.exe" => setup,
                        "/SHA256SUMS.txt" => System.Text.Encoding.ASCII.GetBytes(sums),
                        _ => null,
                    };
                    if (body is null) ctx.Response.StatusCode = 404;
                    else await ctx.Response.OutputStream.WriteAsync(body);
                    ctx.Response.Close();
                }
            });
        }
        public void Dispose() => listener.Close();
    }

    [Fact]
    public async Task Downloads_the_installer_and_checks_its_checksum()
    {
        var setup = RandomNumberGenerator.GetBytes(300_000);
        var hash = Convert.ToHexStringLower(SHA256.HashData(setup));
        using var gh = new FakeGitHub(setup, $"{new string('0', 64)}  convi-portable.zip\r\n{hash}  convi-setup.exe\r\n");
        using var http = Updates.Client();
        var release = await Updates.LatestAsync(http, gh.Url + "/latest", default);
        Assert.Equal(new Version(9, 0, 0), release!.Version);
        double last = 0;
        var path = await Updates.DownloadSetupAsync(http, release, dir, new Progress<double>(p => last = p), default);
        Assert.Equal(setup, File.ReadAllBytes(path));
        Assert.EndsWith("convi-setup-9.0.0.exe", path);
    }

    [Fact]
    public async Task Deletes_an_installer_that_does_not_match()
    {
        var setup = RandomNumberGenerator.GetBytes(10_000);
        using var gh = new FakeGitHub(setup, $"{new string('a', 64)}  convi-setup.exe\n");
        using var http = Updates.Client();
        var release = await Updates.LatestAsync(http, gh.Url + "/latest", default);
        await Assert.ThrowsAsync<InvalidDataException>(() => Updates.DownloadSetupAsync(http, release!, dir, null, default));
        Assert.Empty(Directory.GetFiles(dir));
    }

    [Fact]
    public async Task No_network_means_no_offer()
    {
        using var http = Updates.Client();
        Assert.Null(await Updates.LatestAsync(http, "http://127.0.0.1:1/latest", default));
    }
}
