using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using ShapePath = System.Windows.Shapes.Path;
using Convi.App.Services;
using Convi.Core;

namespace Convi.App.Views;

/// <summary>
/// The radial menu that opens at the cursor. It is created once at start-up
/// and only shown and hidden afterwards, so it appears without delay.
///
/// Drag mode: the user is dragging files from Explorer and tapped Shift. The
/// window is an OLE drop target, so it gets the file list on DragEnter and
/// the drop itself picks the slice.
///
/// Click mode: opened from the hotkey or the right-click menu with a known
/// file list; hovering highlights, clicking runs, Esc closes.
/// </summary>
public sealed class WheelWindow : Window
{
    private const double Size = 340;
    private const double Outer = 160;
    private const double Inner = 62;
    private const int MaxSlices = 8;

    private readonly Canvas canvas = new() { Width = Size, Height = Size };
    private readonly TextBlock modeText = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock countText = new()
    {
        FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center,
        TextWrapping = TextWrapping.Wrap, MaxWidth = 96, MaxHeight = 30, Opacity = 0.85,
    };
    private readonly TextBlock hintText = new() { FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0.75, Margin = new Thickness(0, 3, 0, 0) };
    private readonly List<Slice> slices = [];
    private readonly Func<Target, bool> isAvailable;

    private IReadOnlyList<string> files = [];
    private TargetMode mode = TargetMode.Convert;
    private int hovered = -1;
    private bool clickMode;

    public event Action<Target, IReadOnlyList<string>>? TargetChosen;
    public event Action<IReadOnlyList<string>>? MoreChosen;

    public bool IsOpen { get; private set; }

    private sealed record Slice(ShapePath Shape, TextBlock Label, Target? Target, double Start, double Sweep);

    public WheelWindow(Func<Target, bool> isAvailable)
    {
        this.isAvailable = isAvailable;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Width = Size;
        Height = Size;
        AllowDrop = true;
        Title = "convi wheel";
        Content = canvas;

        DragEnter += OnDragOver;
        DragOver += OnDragOver;
        DragLeave += (_, _) => SetHovered(-1);
        Drop += OnDrop;
        MouseMove += (_, e) => { if (clickMode) SetHovered(HitTest(e.GetPosition(canvas))); };
        MouseLeftButtonUp += (_, e) => { if (clickMode) Choose(HitTest(e.GetPosition(canvas))); };
        KeyDown += OnKeyDown;
        Deactivated += (_, _) => { if (clickMode) HideWheel(); };
        ThemeService.Changed += () => { if (IsOpen) Build(); };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // Tool window: never in Alt+Tab, never steals focus during a drag.
        SetNoActivate(true);
    }

    /// <summary>During a drag the wheel must not take focus; in click mode it needs the keyboard.</summary>
    private void SetNoActivate(bool on)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        var ex = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW;
        ex = on ? ex | Native.WS_EX_NOACTIVATE : ex & ~(long)Native.WS_EX_NOACTIVATE;
        Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, (IntPtr)ex);
    }

    /// <summary>Creates the window handle and lays out once, off screen.</summary>
    public void Prewarm()
    {
        Left = -10000;
        Top = -10000;
        Show();
        // Lay out a real wheel once so the first open does not pay for JIT and layout.
        files = ["warm-up.jpg"];
        Build();
        SetHovered(0);
        UpdateLayout();
        files = [];
        hovered = -1;
        Hide();
    }

    /// <summary>Opens during a drag. The file list arrives with the first DragEnter.</summary>
    public void OpenForDrag()
    {
        clickMode = false;
        files = [];
        mode = TargetMode.Convert;
        OpenAtCursor();
    }

    /// <summary>Opens for files that are already known (hotkey, right-click menu).</summary>
    public void OpenForFiles(IReadOnlyList<string> paths)
    {
        clickMode = true;
        files = paths;
        mode = FirstModeWithTargets(TargetMode.Convert);
        OpenAtCursor();
        Activate();
        Focus();
    }

    /// <summary>For the documentation screenshots: lay out a given state without showing the window.</summary>
    public FrameworkElement Showcase(IReadOnlyList<string> paths, TargetMode showMode, int hover)
    {
        files = paths;
        mode = showMode;
        hovered = hover;
        Build();
        return canvas;
    }

    public void CycleMode()
    {
        if (!IsOpen) return;
        var next = mode;
        for (var i = 0; i < 3; i++)
        {
            next = (TargetMode)(((int)next + 1) % 3);
            if (files.Count == 0 || TargetCatalog.For(files.ToList(), next, isAvailable).Count > 0) break;
        }
        mode = next;
        Build();
    }

    public void HideWheel()
    {
        if (!IsOpen) return;
        IsOpen = false;
        hovered = -1;
        Hide();
        Left = -10000;
    }

    private void OpenAtCursor()
    {
        Native.GetCursorPos(out var p);
        var dpi = VisualTreeHelper.GetDpi(this);
        var x = p.X / dpi.DpiScaleX;
        var y = p.Y / dpi.DpiScaleY;
        // Keep the whole wheel on the virtual screen.
        Left = Math.Clamp(x - Size / 2, SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - Size);
        Top = Math.Clamp(y - Size / 2, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - Size);
        hovered = -1;
        Build();
        IsOpen = true;
        ShowActivated = clickMode;
        SetNoActivate(!clickMode);
        Show();
    }

    private TargetMode FirstModeWithTargets(TargetMode start)
    {
        var m = start;
        for (var i = 0; i < 3; i++)
        {
            if (TargetCatalog.For(files.ToList(), m, isAvailable).Count > 0) return m;
            m = (TargetMode)(((int)m + 1) % 3);
        }
        return start;
    }

    // ---------- drawing ----------

    private void Build()
    {
        canvas.Children.Clear();
        slices.Clear();
        var c = Size / 2;

        var targets = files.Count == 0 ? [] : TargetCatalog.For(files.ToList(), mode, isAvailable).ToList();
        var shown = targets.Count > MaxSlices ? targets.Take(MaxSlices - 1).ToList() : targets;
        var hasMore = targets.Count > MaxSlices;
        var count = shown.Count + (hasMore ? 1 : 0);

        var sliceFill = (Brush)FindResource("WheelSlice");
        var border = (Brush)FindResource("Border");
        var text = (Brush)FindResource("Text");

        // Ring background with a soft shadow.
        var ring = new Ellipse
        {
            Width = Outer * 2, Height = Outer * 2, Fill = sliceFill, Stroke = border, StrokeThickness = 1,
            Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.28, Color = Colors.Black },
        };
        Canvas.SetLeft(ring, c - Outer);
        Canvas.SetTop(ring, c - Outer);
        canvas.Children.Add(ring);

        if (count > 0)
        {
            var sweep = 360.0 / count;
            for (var i = 0; i < count; i++)
            {
                var start = -90 - sweep / 2 + i * sweep; // first slice centred at the top
                var target = i < shown.Count ? shown[i] : null;
                var path = new ShapePath
                {
                    Data = SliceGeometry(c, start, sweep),
                    Fill = Brushes.Transparent,
                    Stroke = border,
                    StrokeThickness = count > 1 ? 1 : 0,
                };
                var mid = (start + sweep / 2) * Math.PI / 180;
                var r = (Inner + Outer) / 2 + 4;
                var label = new TextBlock
                {
                    Text = target?.Label ?? "More…",
                    FontSize = 14,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = text,
                    TextAlignment = TextAlignment.Center,
                    Width = 84,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    IsHitTestVisible = false,
                };
                label.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(label, c + r * Math.Cos(mid) - 42);
                Canvas.SetTop(label, c + r * Math.Sin(mid) - label.DesiredSize.Height / 2);
                canvas.Children.Add(path);
                canvas.Children.Add(label);
                slices.Add(new Slice(path, label, target, start, sweep));
            }
        }

        // Centre: mode, file count and the Shift hint. The text blocks are
        // reused between builds, so take them out of the previous centre first.
        foreach (var t in new[] { modeText, countText, hintText })
            (t.Parent as Panel)?.Children.Remove(t);
        var center = new Border
        {
            Width = Inner * 2 - 8, Height = Inner * 2 - 8, CornerRadius = new CornerRadius(Inner),
            Background = (Brush)FindResource("WheelCenter"),
            Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { modeText, countText, hintText } },
        };
        modeText.Foreground = countText.Foreground = hintText.Foreground = (Brush)FindResource("WheelCenterText");
        modeText.Text = mode.ToString();
        countText.Text = files.Count switch
        {
            0 => "move to choose",
            1 => "1 file",
            _ => $"{files.Count} files",
        };
        hintText.Text = count == 0 && files.Count > 0 ? "nothing here" : "Shift: next";
        Canvas.SetLeft(center, c - Inner + 4);
        Canvas.SetTop(center, c - Inner + 4);
        canvas.Children.Add(center);

        SetHovered(hovered, force: true);
    }

    private static Geometry SliceGeometry(double c, double startDeg, double sweepDeg)
    {
        if (sweepDeg >= 359.9)
        {
            var g = new CombinedGeometry(GeometryCombineMode.Exclude,
                new EllipseGeometry(new Point(c, c), Outer - 2, Outer - 2),
                new EllipseGeometry(new Point(c, c), Inner, Inner));
            g.Freeze();
            return g;
        }
        Point P(double r, double deg) => new(c + r * Math.Cos(deg * Math.PI / 180), c + r * Math.Sin(deg * Math.PI / 180));
        var end = startDeg + sweepDeg;
        var large = sweepDeg > 180;
        var fig = new PathFigure { StartPoint = P(Inner, startDeg), IsClosed = true };
        fig.Segments.Add(new LineSegment(P(Outer - 2, startDeg), true));
        fig.Segments.Add(new ArcSegment(P(Outer - 2, end), new System.Windows.Size(Outer - 2, Outer - 2), 0, large, SweepDirection.Clockwise, true));
        fig.Segments.Add(new LineSegment(P(Inner, end), true));
        fig.Segments.Add(new ArcSegment(P(Inner, startDeg), new System.Windows.Size(Inner, Inner), 0, large, SweepDirection.Counterclockwise, true));
        var geo = new PathGeometry([fig]);
        geo.Freeze();
        return geo;
    }

    private void SetHovered(int index, bool force = false)
    {
        if (index == hovered && !force) return;
        hovered = index;
        var fill = (Brush)FindResource("ButtonFill");
        var onFill = (Brush)FindResource("ButtonText");
        var text = (Brush)FindResource("Text");
        for (var i = 0; i < slices.Count; i++)
        {
            var on = i == hovered;
            slices[i].Shape.Fill = on ? fill : Brushes.Transparent;
            slices[i].Label.Foreground = on ? onFill : text;
        }
        if (hovered >= 0 && hovered < slices.Count)
            countText.Text = slices[hovered].Target?.Description ?? "Open in convi";
        else
            countText.Text = files.Count switch { 0 => "move to choose", 1 => "1 file", _ => $"{files.Count} files" };
    }

    private int HitTest(Point p)
    {
        var c = Size / 2;
        var dx = p.X - c;
        var dy = p.Y - c;
        var d = Math.Sqrt(dx * dx + dy * dy);
        if (d < Inner || d > Outer + 30 || slices.Count == 0) return -1;
        var deg = Math.Atan2(dy, dx) * 180 / Math.PI;
        for (var i = 0; i < slices.Count; i++)
        {
            var rel = ((deg - slices[i].Start) % 360 + 360) % 360;
            if (rel < slices[i].Sweep) return i;
        }
        return -1;
    }

    // ---------- input ----------

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (files.Count == 0 && e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] dropped)
        {
            files = dropped.Where(File.Exists).ToList();
            mode = FirstModeWithTargets(mode);
            Build();
        }
        var i = HitTest(e.GetPosition(canvas));
        SetHovered(i);
        // Always a copy: the source file is never moved.
        e.Effects = i >= 0 ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        var i = HitTest(e.GetPosition(canvas));
        e.Effects = i >= 0 ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        // Let Explorer finish the drag before work starts.
        Dispatcher.BeginInvoke(() => Choose(i));
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                HideWheel();
                break;
            case Key.LeftShift or Key.RightShift or Key.Tab:
                CycleMode();
                break;
            case >= Key.D1 and <= Key.D8:
                Choose(e.Key - Key.D1);
                break;
            case >= Key.NumPad1 and <= Key.NumPad8:
                Choose(e.Key - Key.NumPad1);
                break;
        }
    }

    private void Choose(int index)
    {
        var chosen = files.ToList();
        if (index < 0 || index >= slices.Count)
        {
            if (clickMode || index < 0) HideWheel();
            return;
        }
        var target = slices[index].Target;
        HideWheel();
        if (target is null) MoreChosen?.Invoke(chosen);
        else TargetChosen?.Invoke(target, chosen);
    }
}
