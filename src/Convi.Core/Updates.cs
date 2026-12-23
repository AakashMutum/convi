using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Convi.Core;

/// <summary>A published convi release, as GitHub describes it.</summary>
public sealed record ReleaseInfo(Version Version, string Tag, string Notes, string? SetupUrl, string? SumsUrl, string PageUrl);

/// <summary>
/// Looks for a newer convi on GitHub, decides whether to offer it, and downloads and
/// checks the installer. Windows-free, so it is tested on its own.
/// </summary>
public static partial class Updates
{
    public const string Feed = "https://api.github.com/repos/AakashMutum/convi/releases/latest";
    public const string SetupName = "convi-setup.exe";
    public const string SumsName = "SHA256SUMS.txt";

    /// <summary>How long "Remind me later" waits.</summary>
    public static readonly TimeSpan RemindDelay = TimeSpan.FromDays(1);

    /// <summary>The release in a GitHub "latest release" answer, or null if it is not one.</summary>
    public static ReleaseInfo? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            if (ParseVersion(tag) is not { } version) return null;
            if (root.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) return null;
            if (root.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True) return null;
            string? setup = null, sums = null;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                foreach (var a in assets.EnumerateArray())
                {
                    var name = a.TryGetProperty("name", out var n) ? n.GetString() : null;
                    var url = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                    if (name == SetupName) setup = url;
                    else if (name == SumsName) sums = url;
                }
            var notes = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
            var page = root.TryGetProperty("html_url", out var h) ? h.GetString() ?? "" : "";
            return new ReleaseInfo(version, tag, notes, setup, sums, page);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>"v1.2.3" or "1.2.3" as a three-part version.</summary>
    public static Version? ParseVersion(string? text)
    {
        var m = VersionRx().Match(text ?? "");
        return m.Success ? new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)) : null;
    }

    /// <summary>Only the first three parts count, so a build number never looks like an update.</summary>
    public static bool IsNewer(Version latest, Version current) =>
        new Version(latest.Major, latest.Minor, Math.Max(0, latest.Build)) >
        new Version(current.Major, current.Minor, Math.Max(0, current.Build));

    /// <summary>
    /// Offer a release when it is newer, was not dismissed, and any "Remind me later" has run out.
    /// </summary>
    public static bool ShouldOffer(ReleaseInfo release, Version current, Settings settings, DateTimeOffset now) =>
        IsNewer(release.Version, current) &&
        settings.DismissedUpdate != release.Version.ToString(3) &&
        (settings.RemindUpdateAfter is not { } after || now >= after);

    /// <summary>The release notes as plain lines: headings stay, bullets become "•", links lose their markup.</summary>
    public static string PlainNotes(string markdown)
    {
        var lines = new List<string>();
        foreach (var raw in markdown.Replace("\r", "").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Length == 0)
            {
                if (lines.Count > 0 && lines[^1].Length > 0) lines.Add("");
                continue;
            }
            line = HeadingRx().Replace(line, "");
            line = BulletRx().Replace(line, "\u2022 ");
            line = LinkRx().Replace(line, "$1");
            line = line.Replace("**", "").Replace("`", "");
            lines.Add(line);
        }
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return string.Join("\n", lines);
    }

    /// <summary>The SHA-256 for <paramref name="file"/> in a SHA256SUMS.txt, lower case.</summary>
    public static string? ExpectedHash(string sums, string file)
    {
        foreach (var line in sums.Replace("\r", "").Split('\n'))
        {
            var m = SumLineRx().Match(line.Trim());
            if (m.Success && m.Groups[2].Value.Equals(file, StringComparison.OrdinalIgnoreCase)) return m.Groups[1].Value.ToLowerInvariant();
        }
        return null;
    }

    public static HttpClient Client()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("convi-updater");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }

    /// <summary>The latest release, or null when GitHub cannot be reached or answers oddly.</summary>
    public static async Task<ReleaseInfo?> LatestAsync(HttpClient http, string feed, CancellationToken ct)
    {
        try
        {
            using var resp = await http.GetAsync(feed, ct);
            if (!resp.IsSuccessStatusCode) return null;
            return Parse(await resp.Content.ReadAsStringAsync(ct));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// Downloads the installer into <paramref name="folder"/> and checks it against the release's
    /// SHA256SUMS.txt. A file that does not match is deleted and the call throws.
    /// </summary>
    public static async Task<string> DownloadSetupAsync(HttpClient http, ReleaseInfo release, string folder, IProgress<double>? progress, CancellationToken ct)
    {
        if (release.SetupUrl is null || release.SumsUrl is null)
            throw new InvalidDataException("This release has no installer to download.");
        var sums = await http.GetStringAsync(release.SumsUrl, ct);
        var expected = ExpectedHash(sums, SetupName) ?? throw new InvalidDataException("The release does not list a checksum for the installer.");

        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"convi-setup-{release.Version.ToString(3)}.exe");
        using (var resp = await http.GetAsync(release.SetupUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength ?? 0;
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using var dst = File.Create(path);
            var buffer = new byte[1 << 16];
            long read = 0;
            int n;
            while ((n = await src.ReadAsync(buffer, ct)) > 0)
            {
                await dst.WriteAsync(buffer.AsMemory(0, n), ct);
                read += n;
                if (total > 0) progress?.Report((double)read / total);
            }
        }

        string actual;
        await using (var file = File.OpenRead(path))
            actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, ct));
        if (actual != expected)
        {
            File.Delete(path);
            throw new InvalidDataException("The downloaded installer does not match the release's checksum, so it was deleted.");
        }
        progress?.Report(1);
        return path;
    }

    [GeneratedRegex(@"^v?(\d+)\.(\d+)\.(\d+)")]
    private static partial Regex VersionRx();
    [GeneratedRegex(@"^#{1,6}\s+")]
    private static partial Regex HeadingRx();
    [GeneratedRegex(@"^\s*[*\-+]\s+")]
    private static partial Regex BulletRx();
    [GeneratedRegex(@"\[([^\]]+)\]\([^)]+\)")]
    private static partial Regex LinkRx();
    [GeneratedRegex(@"^([0-9a-fA-F]{64})\s+\*?(\S+)$")]
    private static partial Regex SumLineRx();
}
