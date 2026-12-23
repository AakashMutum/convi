using System.Windows;
using System.Windows.Threading;
using Convi.App.Services;
using Convi.App.Views;
using Convi.Core;
using Convi.Engines;
using WinForms = System.Windows.Forms;

namespace Convi.App;

public partial class App : Application
{
    private SingleInstance? instance;
    private DragWatcher? dragWatcher;
    private Hotkey? hotkey;
    private WinForms.NotifyIcon? tray;
    private Updater? updater;
    private WheelWindow? wheel;
    private ToastWindow? toast;
    private MainWindow? main;
    private readonly List<string> pendingWheelFiles = [];
    private DispatcherTimer? wheelGather;
    private bool? jxlWritable;

    public Settings Settings { get; private set; } = new();
    public JobManager Jobs { get; private set; } = null!;
    public bool IsExiting { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args;

        // Command line: convi convert --to webp a.png b.png
        if (args.Length > 0 && args[0].Equals("convert", StringComparison.OrdinalIgnoreCase))
        {
            var code = Cli.Run(args.Skip(1).ToArray());
            Shutdown(code);
            return;
        }

        // Installer and uninstaller: convi --explorer-menu on|off|remove
        if (args.Length > 1 && args[0] == "--explorer-menu")
        {
            Dispatcher.InvokeAsync(async () =>
            {
                var code = 0;
                try
                {
                    if (args[1] == "remove") await ExplorerMenu.RemoveAsync();
                    else await ExplorerMenu.SetAsync(args[1] == "on");
                }
                catch (Exception) { code = 1; }
                Shutdown(code);
            });
            return;
        }

        var request = ParseArgs(args);
        var rendering = args.Contains("--render-docs") || args.Contains("--bench");
        instance = new SingleInstance();
        if (!instance.IsFirst && !rendering)
        {
            // Another convi is running: hand it the request and leave.
            if (!SingleInstance.Send(request)) MessageBox.Show("convi is already running but did not answer.", "convi");
            Shutdown();
            return;
        }

        Settings = rendering ? new Settings() : Settings.Load();
        ThemeService.Apply(Settings.Theme, Settings.Palette, Settings.Glass);
        // Windows fires several of these in a row when the theme or wallpaper changes; react once.
        var systemChanged = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (s, _) =>
        {
            ((DispatcherTimer)s!).Stop();
            ThemeService.OnSystemChanged(Microsoft.Win32.UserPreferenceCategory.General);
        }, Dispatcher);
        systemChanged.Stop();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is Microsoft.Win32.UserPreferenceCategory.General or Microsoft.Win32.UserPreferenceCategory.Desktop
                or Microsoft.Win32.UserPreferenceCategory.Color or Microsoft.Win32.UserPreferenceCategory.VisualStyle)
                Dispatcher.BeginInvoke(() => { systemChanged.Stop(); systemChanged.Start(); });
        };

        Jobs = new JobManager(Dispatcher, () => Settings);
        Jobs.BatchStarted += b => { if (Settings.ShowToast) Toast.Follow(b); };
        Jobs.NeedsFfmpeg += _ => Dispatcher.BeginInvoke(() => ShowMain());

        if (args.Contains("--bench"))
        {
            Bench.Run(this, Path.GetFullPath(args.SkipWhile(a => a != "--bench").Skip(1).FirstOrDefault() ?? "bench.md"));
            return;
        }

        if (rendering)
        {
            var folder = args.SkipWhile(a => a != "--render-docs").Skip(1).FirstOrDefault() ?? "docs/screenshots";
            DocsRenderer.Run(this, folder);
            return;
        }

        CreateTray();
        wheel = new WheelWindow(IsAvailable);
        wheel.Configure(Settings.WheelRadius, Settings.MotionMs);
        wheel.TargetChosen += (t, files) => Run(t, files);
        wheel.MoreChosen += files => ShowMain(files);
        wheel.Prewarm();
        Jobs.Prewarm();

        dragWatcher = new DragWatcher();
        dragWatcher.ShiftTapped += first =>
        {
            if (first || !wheel.IsOpen) wheel.OpenForDrag();
            else wheel.CycleMode();
        };
        dragWatcher.StartedWithShift += () => wheel.OpenForDrag();
        // Leave a moment for the drop to land before closing the wheel.
        dragWatcher.DragEnded += () => Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { if (wheel.IsOpen) wheel.HideWheel(); });
        ApplySettings();

        instance.Received += req => Dispatcher.BeginInvoke(() => Handle(req));
        instance.Listen();

        Handle(request);
        updater = new Updater(this);
        updater.Start();
    }

    // ---------- requests ----------

    private static InstanceRequest ParseArgs(string[] args)
    {
        if (args.Length == 0) return new InstanceRequest("open", []);
        var cmd = args[0] switch
        {
            "--wheel" => "wheel",
            "--tray" => "tray",
            "--updated" => "updated",
            _ => "open",
        };
        // The right-click menu hands over very long selections as a list file, one path per line.
        if (args is ["--wheel-list", var list, ..])
        {
            string[] listed = [];
            try
            {
                listed = File.ReadAllLines(list, System.Text.Encoding.Unicode)
                    .Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
                File.Delete(list);
            }
            catch (IOException) { }
            return new InstanceRequest("wheel", listed);
        }
        var files = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).Select(Path.GetFullPath).ToArray();
        return new InstanceRequest(cmd, files);
    }

    private void Handle(InstanceRequest req)
    {
        switch (req.Command)
        {
            case "tray":
                break;
            case "updated":
                Updater.ShowUpdated();
                break;
            case "wheel":
                // The right-click menu starts one process per selected file;
                // gather them for a moment and open a single wheel.
                pendingWheelFiles.AddRange(req.Files);
                wheelGather ??= new DispatcherTimer(TimeSpan.FromMilliseconds(220), DispatcherPriority.Normal, (_, _) =>
                {
                    wheelGather!.Stop();
                    var files = pendingWheelFiles.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    pendingWheelFiles.Clear();
                    if (files.Count > 0) wheel!.OpenForFiles(files);
                }, Dispatcher);
                wheelGather.Stop();
                wheelGather.Start();
                break;
            default:
                ShowMain(req.Files.Length > 0 ? req.Files : null);
                break;
        }
    }

    public void Run(Target target, IReadOnlyList<string> files)
    {
        switch (target.Prompt)
        {
            case TargetPrompt.Studio:
                ShowStudio(files);
                return;
            case TargetPrompt.None:
                break;
            case TargetPrompt.Check:
                _ = CheckThenRun(target, files);
                return;
            default:
                var answer = PromptWindow.Ask(target, files, main is { IsVisible: true } ? main : null);
                if (answer is null) return;
                if (Jobs.Run(target, files, answer) is null) ShowMain(files);
                return;
        }
        var batch = Jobs.Run(target, files);
        if (batch is null) ShowMain(files);
    }

    /// <summary>
    /// Checks the files in a worker first and warns only when there is a reason they may
    /// not convert cleanly (scans, columns, many pictures, tables without lines).
    /// </summary>
    private async Task CheckThenRun(Target target, IReadOnlyList<string> files)
    {
        var notes = new List<string>();
        var folder = Path.Combine(Path.GetTempPath(), "convi-check");
        try
        {
            var msg = await Jobs.RunQuietAsync("internal.pdf-check", files, folder, new() { ["target"] = target.Id });
            if (msg.Ok && msg.Outputs.FirstOrDefault() is { } path && File.Exists(path))
            {
                notes = System.Text.Json.JsonSerializer.Deserialize<List<string>>(File.ReadAllText(path)) ?? [];
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            // The check is advice only: if it cannot run, convert anyway.
        }
        if (notes.Count > 0 && !PromptWindow.Confirm(target, notes, main is { IsVisible: true } ? main : null)) return;
        if (Jobs.Run(target, files) is null) ShowMain(files);
    }

    /// <summary>Opens the merge and organize screen with these files.</summary>
    public void ShowStudio(IReadOnlyList<string> files)
    {
        var studio = new StudioWindow(this, files);
        studio.Show();
        studio.Activate();
    }

    public bool IsAvailable(Target t)
    {
        if (t.Id == "img.jxl") return jxlWritable ??= ImageEngine.CanWrite(".jxl");
        return true;
    }

    // ---------- windows ----------

    public ToastWindow Toast => toast ??= new ToastWindow(Jobs);

    public MainWindow MainWin => main ??= new MainWindow(this);

    public void ShowMain(IEnumerable<string>? files = null)
    {
        if (files is not null) MainWin.SetFiles(files);
        if (!MainWin.IsVisible) MainWin.Show();
        if (MainWin.WindowState == WindowState.Minimized) MainWin.WindowState = WindowState.Normal;
        MainWin.Activate();
    }

    private SettingsWindow? settingsWindow;

    public void ShowSettings(Window? owner = null)
    {
        if (settingsWindow is { IsLoaded: true })
        {
            settingsWindow.Activate();
            return;
        }
        settingsWindow = new SettingsWindow(this);
        if (owner is { IsVisible: true }) settingsWindow.Owner = owner;
        else settingsWindow.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        settingsWindow.Closed += (_, _) => settingsWindow = null;
        settingsWindow.Show();
    }

    public void ConfigureWheel() => wheel?.Configure(Settings.WheelRadius, Settings.MotionMs);

    /// <summary>Opens the wheel at the cursor with a sample file, so size and speed can be felt.</summary>
    public void PreviewWheel() => wheel?.OpenPreview();

    public void ApplySettings()
    {
        if (dragWatcher is not null)
        {
            dragWatcher.TapShift = Settings.WheelEnabled;
            dragWatcher.HoldShift = Settings.ShiftDragEnabled;
            if (Settings.WheelEnabled || Settings.ShiftDragEnabled) dragWatcher.Start();
            else dragWatcher.Stop();
        }

        hotkey ??= new Hotkey();
        hotkey.Pressed -= OnHotkey;
        if (Settings.HotkeyEnabled)
        {
            hotkey.Pressed += OnHotkey;
            hotkey.Register();
        }
        else hotkey.Unregister();
        Jobs.ApplySettings();
    }

    private void OnHotkey()
    {
        var files = ExplorerSelection.Get();
        if (files.Count > 0) wheel?.OpenForFiles(files);
        else ShowMain();
    }

    // ---------- tray ----------

    private void CreateTray()
    {
        tray = new WinForms.NotifyIcon
        {
            Icon = TrayIcon(),
            Text = "convi: drag files and tap Shift",
            Visible = true,
        };
        // The tray icon follows the colour scheme like the windows do.
        ThemeService.Changed += () =>
        {
            if (tray is null) return;
            var old = tray.Icon;
            tray.Icon = TrayIcon();
            if (old is not null) { Native.DestroyIcon(old.Handle); old.Dispose(); }
        };
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("Open convi", null, (_, _) => ShowMain());
        menu.Items.Add("Settings", null, (_, _) => ShowSettings(main));
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Quit convi", null, (_, _) => Quit());
        tray.ContextMenuStrip = menu;
        tray.MouseClick += (_, e) => { if (e.Button == WinForms.MouseButtons.Left) ShowMain(); };
    }

    private static System.Drawing.Icon TrayIcon()
    {
        var size = Math.Max(16, WinForms.SystemInformation.SmallIconSize.Width) * 2;
        var res = Current.Resources;
        var bmp = Views.LogoMark.Render((System.Windows.Media.Brush)res["ButtonFill"], (System.Windows.Media.Brush)res["ButtonText"], size);
        var pixels = new byte[size * size * 4];
        bmp.CopyPixels(pixels, size * 4, 0);
        using var bitmap = new System.Drawing.Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        var data = bitmap.LockBits(new System.Drawing.Rectangle(0, 0, size, size), System.Drawing.Imaging.ImageLockMode.WriteOnly, bitmap.PixelFormat);
        System.Runtime.InteropServices.Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        bitmap.UnlockBits(data);
        return System.Drawing.Icon.FromHandle(bitmap.GetHicon());
    }

    public void Quit()
    {
        IsExiting = true;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        IsExiting = true;
        if (tray is not null) { tray.Visible = false; tray.Dispose(); }
        dragWatcher?.Dispose();
        hotkey?.Dispose();
        Jobs?.Dispose();
        instance?.Dispose();
        base.OnExit(e);
    }
}
