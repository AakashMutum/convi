using System.Diagnostics;
using System.Windows.Threading;
using Convi.App.Views;
using Convi.Core;

namespace Convi.App.Services;

/// <summary>
/// Checks GitHub for a newer convi a little after start and then every few hours, and shows
/// the update card. Install downloads the installer, checks its checksum, runs it silently
/// and closes convi; the installer starts convi again when it is done.
/// </summary>
public sealed class Updater
{
    private static readonly TimeSpan FirstCheck = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan Every = TimeSpan.FromHours(6);

    private readonly App app;
    private readonly DispatcherTimer timer;
    private UpdateWindow? card;
    private bool busy;

    public Updater(App app)
    {
        this.app = app;
        timer = new DispatcherTimer(FirstCheck, DispatcherPriority.Background, async (_, _) =>
        {
            timer!.Interval = Every;
            await CheckAsync();
        }, app.Dispatcher);
    }

    public static Version Current => typeof(Updater).Assembly.GetName().Version ?? new Version(0, 0, 0);

    /// <summary>Set CONVI_UPDATE_FEED to try updates against a local copy of the release answer.</summary>
    private static string Feed => Environment.GetEnvironmentVariable("CONVI_UPDATE_FEED") is { Length: > 0 } f ? f : Updates.Feed;

    /// <summary>Installed by convi-setup.exe (not the portable ZIP), so the installer can update it.</summary>
    public static bool Installed => File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));

    public void Start() => timer.Start();

    private async Task CheckAsync()
    {
        if (busy || card is { IsVisible: true }) return;
        busy = true;
        try
        {
            using var http = Updates.Client();
            var release = await Updates.LatestAsync(http, Feed, CancellationToken.None);
            if (release is not null && Updates.ShouldOffer(release, Current, app.Settings, DateTimeOffset.Now)) Offer(release);
        }
        finally
        {
            busy = false;
        }
    }

    private void Offer(ReleaseInfo release)
    {
        card = new UpdateWindow(release, Current, Installed);
        card.InstallChosen += () => _ = InstallAsync(release);
        card.RemindChosen += () =>
        {
            app.Settings.RemindUpdateAfter = DateTimeOffset.Now + Updates.RemindDelay;
            app.Settings.Save();
        };
        card.DismissChosen += () =>
        {
            app.Settings.DismissedUpdate = release.Version.ToString(3);
            app.Settings.Save();
        };
        card.ShowCard();
    }

    private async Task InstallAsync(ReleaseInfo release)
    {
        if (!Installed)
        {
            // The portable copy has no installer to update it: open the release page instead.
            Open(release.PageUrl);
            card?.HideCard();
            return;
        }
        var view = card!;
        view.ShowDownloading();
        try
        {
            using var http = Updates.Client();
            var progress = new Progress<double>(view.SetProgress);
            var folder = Path.Combine(Path.GetTempPath(), "convi-update");
            var setup = await Updates.DownloadSetupAsync(http, release, folder, progress, CancellationToken.None);
            // /update=1 tells the installer to keep the right-click entry as it is and start convi again.
            Process.Start(new ProcessStartInfo(setup, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /update=1") { UseShellExecute = true });
            view.ShowInstalling();
            await Task.Delay(800);
            app.Quit();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Net.Http.HttpRequestException
                                       or TaskCanceledException or System.ComponentModel.Win32Exception)
        {
            view.ShowFailed(ex is System.ComponentModel.Win32Exception
                ? "The installer did not start. Try again, or download it from the release page."
                : ex.Message);
        }
    }

    /// <summary>After the installer started convi again: a short "updated" note.</summary>
    public static void ShowUpdated()
    {
        var note = UpdateWindow.Updated(Current);
        note.ShowCard();
    }

    internal static void Open(string url)
    {
        if (url.StartsWith("https://", StringComparison.Ordinal))
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }
}
