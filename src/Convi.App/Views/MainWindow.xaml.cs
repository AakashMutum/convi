using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Convi.App.Services;
using Convi.Core;
using Convi.Engines;
using Microsoft.Win32;

namespace Convi.App.Views;

public partial class MainWindow : Window
{
    private readonly App app;
    private readonly List<string> selection = [];

    public MainWindow(App app)
    {
        this.app = app;
        InitializeComponent();
        JobList.ItemsSource = app.Jobs.Jobs;
        app.Jobs.Jobs.CollectionChanged += (_, _) => UpdateEmpty();
        UpdateEmpty();

        DragEnter += OnDragOver;
        DragOver += OnDragOver;
        DragLeave += (_, _) => DropBorder.Opacity = 0.7;
        Drop += OnDrop;
        SourceInitialized += (_, _) => ThemeService.StyleTitleBar(this);
        Closing += OnClosing;
        ThemeService.Changed += () => { if (selection.Count > 0) BuildTargets(); };
        RefreshEngineStatus();
    }

    public void SetFiles(IEnumerable<string> files, bool append = false)
    {
        if (!append) selection.Clear();
        foreach (var f in files.Where(File.Exists))
            if (!selection.Contains(f, StringComparer.OrdinalIgnoreCase)) selection.Add(f);
        BuildTargets();
    }

    private void BuildTargets()
    {
        var has = selection.Count > 0;
        DropZone.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        Picker.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        TargetGroups.Children.Clear();
        if (!has) return;

        var kinds = selection.Select(Formats.Detect).Select(f => f?.Display ?? "file").Distinct().ToList();
        SelectionTitle.Text = selection.Count == 1 ? Path.GetFileName(selection[0]) : $"{selection.Count} files";
        SelectionDetail.Text = $"{Sizes.Format(Sizes.Total(selection))} · {string.Join(", ", kinds)}";

        var any = false;
        foreach (var mode in new[] { TargetMode.Convert, TargetMode.Tools, TargetMode.Actions })
        {
            var targets = TargetCatalog.For(selection, mode, app.IsAvailable);
            if (targets.Count == 0) continue;
            any = true;
            TargetGroups.Children.Add(new TextBlock
            {
                Text = mode switch { TargetMode.Convert => "Convert to", TargetMode.Tools => "Tools", _ => "Actions" },
                Style = (Style)FindResource("Secondary"),
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 8, 0, 8),
            });
            var wrap = new WrapPanel();
            foreach (var t in targets)
            {
                var b = new Button
                {
                    Content = t.Label,
                    ToolTip = t.Description,
                    Style = (Style)FindResource("ChipButton"),
                    Tag = t,
                };
                System.Windows.Automation.AutomationProperties.SetName(b, $"{t.Label}: {t.Description}");
                b.Click += (_, _) => app.Run(t, selection.ToList());
                wrap.Children.Add(b);
            }
            TargetGroups.Children.Add(wrap);
        }
        if (!any)
        {
            TargetGroups.Children.Add(new TextBlock
            {
                Text = "convi does not know these files yet. Try mixing fewer kinds of files.",
                Style = (Style)FindResource("Secondary"),
                TextWrapping = TextWrapping.Wrap,
            });
        }
    }

    public void RefreshEngineStatus()
    {
        _ = Task.Run(() =>
        {
            var ffmpeg = FfmpegLocator.Find();
            string media;
            if (ffmpeg is null) media = "FFmpeg not installed (needed for video and audio)";
            else
            {
                var enc = Encoders.For(ffmpeg).Working;
                var gpu = enc.FirstOrDefault(e => e.EndsWith("_nvenc") || e.EndsWith("_qsv") || e.EndsWith("_amf"));
                media = gpu is null ? "FFmpeg ready (CPU encoding)" : $"FFmpeg ready, GPU encoding with {gpu.Split('_')[1].ToUpperInvariant()}";
            }
            var office = Type.GetTypeFromProgID("Word.Application") is not null ? "Microsoft Office"
                : DocumentEngine.FindLibreOffice() is not null ? "LibreOffice" : "no Office app found";
            var vips = $"libvips {NetVips.NetVips.Version(0)}.{NetVips.NetVips.Version(1)}";
            var text = $"Images: {vips}  ·  Video and audio: {media}  ·  Office files: {office}";
            Dispatcher.BeginInvoke(() =>
            {
                EngineStatus.Text = text;
                FfmpegButton.Visibility = ffmpeg is null ? Visibility.Visible : Visibility.Collapsed;
            });
        });
    }

    private void UpdateEmpty() => EmptyActivity.Visibility = app.Jobs.Jobs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    // ---------- drag and drop onto the window ----------

    private void OnDragOver(object sender, DragEventArgs e)
    {
        var ok = e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        DropBorder.Opacity = ok ? 1 : 0.7;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        DropBorder.Opacity = 0.7;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        var files = new List<string>();
        foreach (var p in paths)
        {
            if (File.Exists(p)) files.Add(p);
            else if (Directory.Exists(p))
                files.AddRange(Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories).Where(f => Formats.Detect(f) is not null).Take(2000));
        }
        SetFiles(files, append: selection.Count > 0);
    }

    // ---------- buttons ----------

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Multiselect = true, Title = "Choose files to convert" };
        if (dlg.ShowDialog(this) == true) SetFiles(dlg.FileNames, append: selection.Count > 0);
    }

    private void Clear_Click(object sender, RoutedEventArgs e) => SetFiles([]);

    private void Settings_Click(object sender, RoutedEventArgs e) => app.ShowSettings(this);

    private void ClearFinished_Click(object sender, RoutedEventArgs e) => app.Jobs.ClearFinished();

    private async void GetFfmpeg_Click(object sender, RoutedEventArgs e)
    {
        FfmpegButton.IsEnabled = false;
        try
        {
            var progress = new Progress<double>(p => FfmpegButton.Content = $"Downloading {p:P0}");
            await FfmpegInstaller.InstallAsync(progress, CancellationToken.None);
            FfmpegButton.Content = "Get FFmpeg";
            RefreshEngineStatus();
        }
        catch (Exception ex)
        {
            FfmpegButton.Content = "Retry FFmpeg download";
            EngineStatus.Text = "FFmpeg download failed: " + ex.Message;
        }
        finally
        {
            FfmpegButton.IsEnabled = true;
        }
    }

    private static JobItem? JobOf(object sender) => (sender as FrameworkElement)?.DataContext as JobItem;

    private void JobOpen_Click(object sender, RoutedEventArgs e)
    {
        if (JobOf(sender) is { Outputs.Length: > 0 } job)
            Shell.Open(job.Outputs.Length == 1 ? job.Outputs[0] : Path.GetDirectoryName(job.Outputs[0])!);
    }

    private void JobShow_Click(object sender, RoutedEventArgs e)
    {
        if (JobOf(sender) is { Outputs.Length: > 0 } job) Shell.ShowInFolder(job.Outputs);
    }

    private void JobCancel_Click(object sender, RoutedEventArgs e)
    {
        if (JobOf(sender) is { } job) app.Jobs.Cancel(job);
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        // Closing the window keeps convi in the tray so the wheel stays available.
        if (app.Settings.MinimizeToTray && !app.IsExiting)
        {
            e.Cancel = true;
            Hide();
        }
    }
}
