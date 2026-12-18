using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Convi.App.Services;
using Convi.Core;
using Microsoft.Win32;

namespace Convi.App.Views;

/// <summary>
/// Every control applies its change at once and the file is saved shortly
/// after, so there is no Save button: picking Dark turns this window dark.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly App app;
    private readonly Settings settings;
    private readonly DispatcherTimer saveTimer;
    private bool loading = true;

    public SettingsWindow(App app)
    {
        this.app = app;
        settings = app.Settings;
        InitializeComponent();
        SourceInitialized += (_, _) => ThemeService.StyleTitleBar(this);
        saveTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Background, (_, _) =>
        {
            saveTimer!.Stop();
            settings.Save();
        }, Dispatcher);
        saveTimer.Stop();
        Closed += (_, _) => { if (saveTimer.IsEnabled) { saveTimer.Stop(); settings.Save(); } };

        ThemeSystem.IsChecked = settings.Theme == ThemeChoice.System;
        ThemeLight.IsChecked = settings.Theme == ThemeChoice.Light;
        ThemeDark.IsChecked = settings.Theme == ThemeChoice.Dark;
        Glass.IsChecked = settings.Glass && ThemeService.GlassSupported;
        Glass.IsEnabled = ThemeService.GlassSupported;
        if (!ThemeService.GlassSupported) GlassHint.Text = "Needs Windows 11 22H2 or later.";
        BuildPaletteTiles();

        WheelSize.Minimum = Settings.MinWheelRadius;
        WheelSize.Maximum = Settings.MaxWheelRadius;
        WheelSize.Value = settings.WheelRadius;
        Motion.Minimum = Settings.MinMotionMs;
        Motion.Maximum = Settings.MaxMotionMs;
        Motion.Value = settings.MotionMs;

        Wheel.IsChecked = settings.WheelEnabled;
        ShiftDrag.IsChecked = settings.ShiftDragEnabled;
        Hotkey.IsChecked = settings.HotkeyEnabled;
        RightClick.IsChecked = ExplorerMenu.IsOn();
        RightClickHint.Text = ExplorerMenu.Description();
        Startup.IsChecked = ShellIntegration.IsStartupEnabled();
        Toast.IsChecked = settings.ShowToast;

        OutputFolder.Text = string.IsNullOrEmpty(settings.OutputFolder) ? "Next to the original file" : settings.OutputFolder;
        Quality.Value = settings.Quality;
        KeepMetadata.IsChecked = settings.KeepMetadata;
        Gpu.IsChecked = settings.UseGpu;
        Parallel.Value = settings.MaxParallel;
        UpdateLabels();

        foreach (var r in new[] { ThemeSystem, ThemeLight, ThemeDark }) r.Checked += (_, _) => LookChanged();
        Glass.Click += (_, _) => LookChanged();
        WheelSize.ValueChanged += (_, _) => WheelChanged();
        Motion.ValueChanged += (_, _) => WheelChanged();
        foreach (var c in new[] { Wheel, ShiftDrag, Hotkey, Toast, KeepMetadata, Gpu }) c.Click += (_, _) => GeneralChanged();
        Quality.ValueChanged += (_, _) => GeneralChanged();
        Parallel.ValueChanged += (_, _) => GeneralChanged();
        RightClick.Click += async (_, _) => await RightClickChanged();
        Startup.Click += (_, _) => Try(() => ShellIntegration.SetStartup(Startup.IsChecked == true));
        ThemeService.Changed += OnThemeChanged;
        Closed += (_, _) => ThemeService.Changed -= OnThemeChanged;
        loading = false;
    }

    // ---------- look ----------

    private void BuildPaletteTiles()
    {
        PaletteTiles.Children.Clear();
        var ids = Palettes.Presets.Select(p => p.Id).Append(Palettes.WindowsAccentId).Append(Palettes.WallpaperId);
        foreach (var id in ids)
        {
            var seed = ThemeService.SeedFor(id);
            var tile = new RadioButton
            {
                Style = (Style)FindResource("Tile"),
                GroupName = "palette",
                Tag = id,
                IsChecked = settings.Palette == id,
                Content = TileContent(seed, id),
                ToolTip = seed.Name,
            };
            System.Windows.Automation.AutomationProperties.SetName(tile, seed.Name);
            tile.Checked += (_, _) =>
            {
                if (loading) return;
                settings.Palette = id;
                LookChanged();
            };
            PaletteTiles.Children.Add(tile);
        }
    }

    /// <summary>A small window drawn in the scheme's own colours: light half on the left, dark half on the right.</summary>
    private static FrameworkElement TileContent(PaletteSeed seed, string id)
    {
        FrameworkElement Half(bool dark)
        {
            var c = Palettes.Build(seed, dark);
            Brush B(string key) => new SolidColorBrush(ThemeService.ToColor(c[key]));
            var panel = new Canvas { Width = 46, Height = 44, Background = B("Bg"), ClipToBounds = true };
            var card = new Border { Width = 34, Height = 26, CornerRadius = new CornerRadius(4), Background = B("Surface"), BorderBrush = B("Border"), BorderThickness = new Thickness(1) };
            Canvas.SetLeft(card, 6); Canvas.SetTop(card, 6);
            var line = new Rectangle { Width = 20, Height = 3, RadiusX = 1.5, RadiusY = 1.5, Fill = B("Text") };
            Canvas.SetLeft(line, 11); Canvas.SetTop(line, 12);
            var button = new Rectangle { Width = 16, Height = 7, RadiusX = 3.5, RadiusY = 3.5, Fill = B("ButtonFill") };
            Canvas.SetLeft(button, 11); Canvas.SetTop(button, 20);
            var dot = new Ellipse { Width = 8, Height = 8, Fill = B("Accent") };
            Canvas.SetLeft(dot, 6); Canvas.SetTop(dot, 34);
            panel.Children.Add(card);
            panel.Children.Add(line);
            panel.Children.Add(button);
            panel.Children.Add(dot);
            return panel;
        }

        var swatch = new Border
        {
            CornerRadius = new CornerRadius(6), ClipToBounds = true,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { Half(false), Half(true) } },
        };
        swatch.Clip = new RectangleGeometry(new Rect(0, 0, 92, 44), 6, 6);
        var name = new TextBlock
        {
            Text = seed.Name, FontSize = 11.5, Margin = new Thickness(2, 6, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 92,
        };
        var stack = new StackPanel { Width = 92, Children = { swatch, name } };
        // Every tile gets the second line, so they all line up.
        stack.Children.Add(new TextBlock
        {
            Text = id switch { Palettes.WallpaperId => "follows wallpaper", Palettes.WindowsAccentId => "follows Windows", _ => " " },
            FontSize = 10.5, Margin = new Thickness(2, 0, 0, 0), Opacity = 0.75,
        });
        return stack;
    }

    private void LookChanged()
    {
        if (loading) return;
        settings.Theme = ThemeDark.IsChecked == true ? ThemeChoice.Dark : ThemeLight.IsChecked == true ? ThemeChoice.Light : ThemeChoice.System;
        settings.Glass = Glass.IsChecked == true;
        ThemeService.Apply(settings.Theme, settings.Palette, settings.Glass);
        UpdateLabels();
        QueueSave();
    }

    private void OnThemeChanged()
    {
        // Dynamic tiles redraw when Windows changes accent or wallpaper.
        foreach (RadioButton tile in PaletteTiles.Children)
            if (tile.Tag is string id && Palettes.IsDynamic(id)) tile.Content = TileContent(ThemeService.SeedFor(id), id);
        UpdateLabels();
    }

    // ---------- wheel ----------

    private void WheelChanged()
    {
        if (loading) return;
        settings.WheelRadius = WheelSize.Value;
        settings.MotionMs = (int)Motion.Value;
        app.ConfigureWheel();
        UpdateLabels();
        QueueSave();
    }

    private void TryWheel_Click(object sender, RoutedEventArgs e) => app.PreviewWheel();

    private void ResetWheel_Click(object sender, RoutedEventArgs e)
    {
        WheelSize.Value = Settings.DefaultWheelRadius;
        Motion.Value = Settings.DefaultMotionMs;
    }

    // ---------- the rest ----------

    private void GeneralChanged()
    {
        if (loading) return;
        settings.WheelEnabled = Wheel.IsChecked == true;
        settings.ShiftDragEnabled = ShiftDrag.IsChecked == true;
        settings.HotkeyEnabled = Hotkey.IsChecked == true;
        settings.ShowToast = Toast.IsChecked == true;
        settings.Quality = (int)Quality.Value;
        settings.KeepMetadata = KeepMetadata.IsChecked == true;
        settings.UseGpu = Gpu.IsChecked == true;
        settings.MaxParallel = (int)Parallel.Value;
        app.ApplySettings();
        UpdateLabels();
        QueueSave();
    }

    private async Task RightClickChanged()
    {
        RightClick.IsEnabled = false;
        try
        {
            var error = await ExplorerMenu.SetAsync(RightClick.IsChecked == true);
            if (error is not null) MessageBox.Show(this, error, "convi");
        }
        finally
        {
            RightClick.IsChecked = ExplorerMenu.IsOn();
            RightClickHint.Text = ExplorerMenu.Description();
            RightClick.IsEnabled = true;
        }
    }

    private void UpdateLabels()
    {
        QualityValue.Text = ((int)Quality.Value).ToString();
        ParallelValue.Text = Parallel.Value == 0 ? $"Auto ({new Settings().EffectiveParallel})" : ((int)Parallel.Value).ToString();
        SizeValue.Text = WheelSize.Value == Settings.DefaultWheelRadius ? $"{WheelSize.Value:0} (default)" : $"{WheelSize.Value:0} px";
        MotionValue.Text = Motion.Value == 0 ? "Instant" : Motion.Value == Settings.DefaultMotionMs ? $"{Motion.Value:0} ms (default)" : $"{Motion.Value:0} ms";
        ModeHint.Text = settings.Theme == ThemeChoice.System
            ? $"Following Windows, now {(ThemeService.IsDark ? "dark" : "light")}."
            : $"Always {(settings.Theme == ThemeChoice.Dark ? "dark" : "light")}.";
    }

    private void QueueSave()
    {
        saveTimer.Stop();
        saveTimer.Start();
    }

    private void Try(Action action)
    {
        try { action(); }
        catch (Exception ex) { MessageBox.Show(this, "Could not update Windows: " + ex.Message, "convi"); }
    }

    private void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Where should convi save results?" };
        if (dlg.ShowDialog(this) == true)
        {
            OutputFolder.Text = dlg.FolderName;
            settings.OutputFolder = dlg.FolderName;
            QueueSave();
        }
    }

    private void ResetFolder_Click(object sender, RoutedEventArgs e)
    {
        OutputFolder.Text = "Next to the original file";
        settings.OutputFolder = "";
        QueueSave();
    }
}
