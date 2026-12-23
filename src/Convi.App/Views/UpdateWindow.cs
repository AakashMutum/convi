using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Convi.App.Services;
using Convi.Core;

namespace Convi.App.Views;

/// <summary>
/// Card above the taskbar, like the conversion card: a new version, what changed in it,
/// and Install, Remind me later or Dismiss. It shows the download while it runs.
/// </summary>
public sealed class UpdateWindow : Window
{
    private readonly StackPanel body = new();
    private readonly TextBlock title = new();
    private readonly TextBlock detail = new();
    private readonly ScrollViewer notesView = new() { MaxHeight = 230, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 10, 0, 0) };
    private readonly ProgressBar bar = new() { Maximum = 1, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
    private readonly StackPanel buttons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
    private readonly Button install, remind, dismiss;

    public event Action? InstallChosen;
    public event Action? RemindChosen;
    public event Action? DismissChosen;

    public UpdateWindow(ReleaseInfo release, Version current, bool installed) : this()
    {
        title.Text = $"convi {release.Version.ToString(3)} is available";
        detail.Text = installed
            ? $"You have {current.ToString(3)}. Install updates convi and opens it again."
            : $"You have {current.ToString(3)}. This copy is portable, so the download opens on the release page.";
        notesView.Content = Notes(Updates.PlainNotes(release.Notes));
        body.Children.Add(notesView);
        body.Children.Add(bar);
        install.Content = installed ? "Install" : "Download";
        buttons.Children.Add(install);
        buttons.Children.Add(remind);
        buttons.Children.Add(dismiss);
        body.Children.Add(buttons);
    }

    private UpdateWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Width = 400;
        SizeToContent = SizeToContent.Height;
        Title = "convi update";
        UseLayoutRounding = true;

        install = new Button { Style = Style("PrimaryButton"), Margin = new Thickness(0, 0, 6, 0) };
        install.Click += (_, _) => InstallChosen?.Invoke();
        remind = new Button { Content = "Remind me later", Style = Style("GhostButton"), Margin = new Thickness(0, 0, 6, 0) };
        remind.Click += (_, _) => { RemindChosen?.Invoke(); HideCard(); };
        dismiss = new Button { Content = "Dismiss", Style = Style("GhostButton"), ToolTip = "Skip this version" };
        dismiss.Click += (_, _) => { DismissChosen?.Invoke(); HideCard(); };

        title.Style = Style("Heading");
        title.FontSize = 14;
        title.TextWrapping = TextWrapping.Wrap;
        detail.Style = Style("Secondary");
        detail.Margin = new Thickness(0, 2, 0, 0);
        detail.TextWrapping = TextWrapping.Wrap;

        var head = new DockPanel();
        var logo = new LogoMark { Width = 22, Height = 22, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 10, 0) };
        DockPanel.SetDock(logo, Dock.Left);
        head.Children.Add(logo);
        var text = new StackPanel();
        text.Children.Add(title);
        text.Children.Add(detail);
        head.Children.Add(text);
        body.Children.Add(head);

        var panel = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1) };
        panel.SetResourceReference(Border.BackgroundProperty, "GlassPanel");
        panel.SetResourceReference(Border.BorderBrushProperty, "Border");
        panel.Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 2, Opacity = 0.25 };
        var edge = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1, 1, 1, 0), Margin = new Thickness(1) };
        edge.SetResourceReference(Border.BorderBrushProperty, "GlassEdge");
        var content = new Border { Padding = new Thickness(14, 12, 14, 12), Child = body };
        content.SetResourceReference(TextElement.ForegroundProperty, "Text");
        var grid = new Grid { Margin = new Thickness(12) };
        grid.Children.Add(panel);
        grid.Children.Add(edge);
        grid.Children.Add(content);
        Content = grid;
    }

    /// <summary>The short note after an update: the new version and an OK button.</summary>
    public static UpdateWindow Updated(Version version)
    {
        var w = new UpdateWindow();
        w.title.Text = $"convi is updated to {version.ToString(3)}";
        w.detail.Text = "Everything you set up is kept.";
        var ok = new Button { Content = "OK", Style = Style("PrimaryButton") };
        ok.Click += (_, _) => w.HideCard();
        w.buttons.Children.Add(ok);
        w.body.Children.Add(w.buttons);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        timer.Tick += (_, _) => { timer.Stop(); if (!w.IsMouseOver) w.HideCard(); };
        w.Loaded += (_, _) => timer.Start();
        return w;
    }

    private static Style Style(string key) => (Style)Application.Current.FindResource(key);

    private static StackPanel Notes(string plain)
    {
        var list = new StackPanel();
        foreach (var line in plain.Split('\n'))
        {
            if (line.Length == 0) { list.Children.Add(new Border { Height = 6 }); continue; }
            var bullet = line.StartsWith('\u2022');
            var t = new TextBlock
            {
                Text = bullet ? line[1..].TrimStart() : line,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(bullet ? 14 : 0, 1, 0, 1),
            };
            if (!bullet)
            {
                t.FontWeight = FontWeights.SemiBold;
                list.Children.Add(t);
                continue;
            }
            var row = new Grid();
            var dot = new TextBlock { Text = "\u2022", Margin = new Thickness(2, 1, 0, 0) };
            dot.SetResourceReference(TextBlock.ForegroundProperty, "AccentStrong");
            row.Children.Add(dot);
            row.Children.Add(t);
            list.Children.Add(row);
        }
        return list;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        var ex = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, (IntPtr)(ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE));
    }

    public void ShowCard()
    {
        Show();
        Place();
    }

    public void HideCard() => Close();

    private void Place()
    {
        UpdateLayout();
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - 4;
        Top = area.Bottom - ActualHeight - 4;
    }

    public void ShowDownloading()
    {
        detail.Text = "Downloading the update...";
        bar.Visibility = Visibility.Visible;
        bar.IsIndeterminate = true;
        foreach (var b in new[] { install, remind, dismiss }) b.IsEnabled = false;
        Place();
    }

    public void SetProgress(double value)
    {
        bar.IsIndeterminate = false;
        bar.Value = value;
    }

    public void ShowInstalling()
    {
        detail.Text = "Installing. convi opens again in a moment.";
        bar.IsIndeterminate = true;
        Place();
    }

    public void ShowFailed(string reason)
    {
        detail.Text = $"The update did not install: {reason}";
        bar.Visibility = Visibility.Collapsed;
        install.Content = "Try again";
        foreach (var b in new[] { install, remind, dismiss }) b.IsEnabled = true;
        Place();
    }
}
