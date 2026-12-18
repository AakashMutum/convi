using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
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
    private const int MaxSlices = 8;
    /// <summary>How far a hovered slice slides out, in pixels.</summary>
    private const double PopOut = 7;
    /// <summary>Room around the ring for the pop-out and the shadow.</summary>
    private const double RingMargin = 22;

    private double outer = Settings.DefaultWheelRadius;
    private double inner = Settings.DefaultWheelRadius * 0.42;
    private double size = (Settings.DefaultWheelRadius + RingMargin) * 2;
    private TimeSpan motion = TimeSpan.FromMilliseconds(Settings.DefaultMotionMs);

    private readonly Canvas canvas = new();
    private readonly ScaleTransform zoom = new(1, 1);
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
    private bool preview;

    public event Action<Target, IReadOnlyList<string>>? TargetChosen;
    public event Action<IReadOnlyList<string>>? MoreChosen;

    public bool IsOpen { get; private set; }

    private sealed record Slice(Canvas Group, ShapePath Highlight, TextBlock Label, SolidColorBrush LabelBrush,
        TranslateTransform Offset, Target? Target, double Start, double Sweep);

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
        AllowDrop = true;
        Title = "convi wheel";
        Content = canvas;
        canvas.RenderTransform = zoom;
        Configure(Settings.DefaultWheelRadius, Settings.DefaultMotionMs);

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

    /// <summary>Wheel size (outer radius at 100% scaling) and animation length from Settings.</summary>
    public void Configure(double radius, int motionMs)
    {
        outer = Math.Clamp(radius, Settings.MinWheelRadius, Settings.MaxWheelRadius);
        inner = Math.Round(outer * 0.42);
        size = Math.Ceiling((outer + RingMargin) * 2);
        motion = TimeSpan.FromMilliseconds(Math.Clamp(motionMs, Settings.MinMotionMs, Settings.MaxMotionMs));
        Width = Height = canvas.Width = canvas.Height = size;
        zoom.CenterX = zoom.CenterY = size / 2;
        if (IsOpen) Build();
    }

    public double Radius => outer;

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
        preview = false;
        clickMode = false;
        files = [];
        mode = TargetMode.Convert;
        OpenAtCursor();
    }

    /// <summary>Opens for files that are already known (hotkey, right-click menu).</summary>
    public void OpenForFiles(IReadOnlyList<string> paths)
    {
        preview = false;
        clickMode = true;
        files = paths;
        mode = FirstModeWithTargets(TargetMode.Convert);
        OpenAtCursor();
        Activate();
        Focus();
    }

    /// <summary>From Settings: a wheel for a sample photo. Choosing a slice only closes it.</summary>
    public void OpenPreview()
    {
        OpenForFiles(["photo.jpg"]);
        preview = true;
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

    /// <summary>For the documentation animation: the open animation frozen at one scale.</summary>
    public void ShowcaseZoom(double scale)
    {
        zoom.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        zoom.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        zoom.ScaleX = zoom.ScaleY = scale;
        canvas.Opacity = Math.Clamp((scale - 0.8) / 0.2, 0, 1);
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
        Left = Math.Clamp(x - size / 2, SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - size);
        Top = Math.Clamp(y - size / 2, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - size);
        hovered = -1;
        Build();
        IsOpen = true;
        ShowActivated = clickMode;
        SetNoActivate(!clickMode);
        AnimateOpen();
        Show();
    }

    /// <summary>Grows from 85% with a slight overshoot, like a spring settling.</summary>
    private void AnimateOpen()
    {
        if (motion == TimeSpan.Zero)
        {
            zoom.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            zoom.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            canvas.BeginAnimation(OpacityProperty, null);
            zoom.ScaleX = zoom.ScaleY = canvas.Opacity = 1;
            return;
        }
        var grow = new DoubleAnimation(0.85, 1, motion) { EasingFunction = new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut } };
        zoom.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        zoom.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        canvas.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromTicks(motion.Ticks * 2 / 3)));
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
        var c = size / 2;

        var targets = files.Count == 0 ? [] : TargetCatalog.For(files.ToList(), mode, isAvailable).ToList();
        var shown = targets.Count > MaxSlices ? targets.Take(MaxSlices - 1).ToList() : targets;
        var hasMore = targets.Count > MaxSlices;
        var count = shown.Count + (hasMore ? 1 : 0);

        var sliceFill = (Brush)FindResource("WheelSlice");
        var border = (Brush)FindResource("Border");
        var edge = (Brush)FindResource("GlassEdge");
        var fill = (Brush)FindResource("ButtonFill");
        var textColor = ((SolidColorBrush)FindResource("Text")).Color;
        var scale = outer / Settings.DefaultWheelRadius;

        // Ring background: translucent, with a soft shadow and a light inner edge.
        var ring = new Ellipse
        {
            Width = outer * 2, Height = outer * 2, Fill = sliceFill, Stroke = border, StrokeThickness = 1,
            Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.28, Color = Colors.Black },
        };
        Canvas.SetLeft(ring, c - outer);
        Canvas.SetTop(ring, c - outer);
        canvas.Children.Add(ring);
        var sheen = new Ellipse { Width = outer * 2 - 4, Height = outer * 2 - 4, Stroke = edge, StrokeThickness = 1.2, IsHitTestVisible = false };
        Canvas.SetLeft(sheen, c - outer + 2);
        Canvas.SetTop(sheen, c - outer + 2);
        canvas.Children.Add(sheen);

        if (count > 0)
        {
            var sweep = 360.0 / count;
            for (var i = 0; i < count; i++)
            {
                var start = -90 - sweep / 2 + i * sweep; // first slice centred at the top
                var target = i < shown.Count ? shown[i] : null;
                var geometry = SliceGeometry(c, start, sweep);
                var offset = new TranslateTransform();
                var group = new Canvas { Width = size, Height = size, RenderTransform = offset, IsHitTestVisible = false };
                var divider = new ShapePath { Data = geometry, Stroke = border, StrokeThickness = count > 1 ? 1 : 0 };
                var highlight = new ShapePath { Data = geometry, Fill = fill, Opacity = 0 };
                var mid = (start + sweep / 2) * Math.PI / 180;
                var r = (inner + outer) / 2 + 3;
                var labelBrush = new SolidColorBrush(textColor);
                var labelWidth = Math.Min(outer - inner + 18, 2 * r * Math.Sin(Math.Min(sweep, 120) * Math.PI / 360) + 10);
                var label = new TextBlock
                {
                    Text = target?.Label ?? "More…",
                    FontSize = Math.Clamp(14 * scale, 12, 17),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = labelBrush,
                    TextAlignment = TextAlignment.Center,
                    Width = labelWidth,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };
                label.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(label, c + r * Math.Cos(mid) - labelWidth / 2);
                Canvas.SetTop(label, c + r * Math.Sin(mid) - label.DesiredSize.Height / 2);
                group.Children.Add(highlight);
                group.Children.Add(divider);
                group.Children.Add(label);
                canvas.Children.Add(group);
                slices.Add(new Slice(group, highlight, label, labelBrush, offset, target, start, sweep));
            }
        }

        // Centre: mode, file count and the Shift hint. The text blocks are
        // reused between builds, so take them out of the previous centre first.
        foreach (var t in new[] { modeText, countText, hintText })
            (t.Parent as Panel)?.Children.Remove(t);
        modeText.FontSize = Math.Clamp(15 * scale, 13, 18);
        countText.FontSize = Math.Clamp(11 * scale, 10, 13);
        countText.MaxWidth = inner * 1.55;
        countText.MaxHeight = countText.FontSize * 2.8;
        hintText.FontSize = Math.Clamp(10 * scale, 9, 12);
        var center = new Border
        {
            Width = inner * 2 - 8, Height = inner * 2 - 8, CornerRadius = new CornerRadius(inner),
            Background = (Brush)FindResource("WheelCenter"),
            BorderBrush = edge, BorderThickness = new Thickness(1),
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
        Canvas.SetLeft(center, c - inner + 4);
        Canvas.SetTop(center, c - inner + 4);
        canvas.Children.Add(center);

        var keep = hovered;
        hovered = -1;
        SetHovered(keep, animate: false);
    }

    private Geometry SliceGeometry(double c, double startDeg, double sweepDeg)
    {
        if (sweepDeg >= 359.9)
        {
            var g = new CombinedGeometry(GeometryCombineMode.Exclude,
                new EllipseGeometry(new Point(c, c), outer - 2, outer - 2),
                new EllipseGeometry(new Point(c, c), inner, inner));
            g.Freeze();
            return g;
        }
        Point P(double r, double deg) => new(c + r * Math.Cos(deg * Math.PI / 180), c + r * Math.Sin(deg * Math.PI / 180));
        var end = startDeg + sweepDeg;
        var large = sweepDeg > 180;
        var fig = new PathFigure { StartPoint = P(inner, startDeg), IsClosed = true };
        fig.Segments.Add(new LineSegment(P(outer - 2, startDeg), true));
        fig.Segments.Add(new ArcSegment(P(outer - 2, end), new System.Windows.Size(outer - 2, outer - 2), 0, large, SweepDirection.Clockwise, true));
        fig.Segments.Add(new LineSegment(P(inner, end), true));
        fig.Segments.Add(new ArcSegment(P(inner, startDeg), new System.Windows.Size(inner, inner), 0, large, SweepDirection.Counterclockwise, true));
        var geo = new PathGeometry([fig]);
        geo.Freeze();
        return geo;
    }

    /// <summary>The hovered slice fills with the accent and slides outwards; the previous one eases back.</summary>
    private void SetHovered(int index, bool animate = true)
    {
        if (index == hovered) return;
        var previous = hovered;
        hovered = index;
        var onText = ((SolidColorBrush)FindResource("ButtonText")).Color;
        var text = ((SolidColorBrush)FindResource("Text")).Color;
        var duration = animate ? TimeSpan.FromTicks(Math.Max(motion.Ticks * 3 / 4, 0)) : TimeSpan.Zero;
        for (var i = 0; i < slices.Count; i++)
        {
            if (i != hovered && i != previous && animate) continue;
            var on = i == hovered;
            var s = slices[i];
            var mid = (s.Start + s.Sweep / 2) * Math.PI / 180;
            var push = on && slices.Count > 1 ? PopOut : 0;
            Animate(s.Offset, TranslateTransform.XProperty, push * Math.Cos(mid), duration);
            Animate(s.Offset, TranslateTransform.YProperty, push * Math.Sin(mid), duration);
            Animate(s.Highlight, OpacityProperty, on ? 1 : 0, duration);
            if (duration == TimeSpan.Zero)
            {
                s.LabelBrush.BeginAnimation(SolidColorBrush.ColorProperty, null);
                s.LabelBrush.Color = on ? onText : text;
            }
            else
            {
                s.LabelBrush.BeginAnimation(SolidColorBrush.ColorProperty,
                    new ColorAnimation(on ? onText : text, duration) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            }
        }
        if (hovered >= 0 && hovered < slices.Count)
            countText.Text = slices[hovered].Target?.Description ?? "Open in convi";
        else
            countText.Text = files.Count switch { 0 => "move to choose", 1 => "1 file", _ => $"{files.Count} files" };
    }

    private static void Animate(IAnimatable target, DependencyProperty property, double to, TimeSpan duration)
    {
        if (duration == TimeSpan.Zero)
        {
            target.BeginAnimation(property, null);
            ((DependencyObject)target).SetValue(property, to);
            return;
        }
        target.BeginAnimation(property, new DoubleAnimation(to, duration) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private int HitTest(Point p)
    {
        var c = size / 2;
        var dx = p.X - c;
        var dy = p.Y - c;
        var d = Math.Sqrt(dx * dx + dy * dy);
        if (d < inner || d > outer + RingMargin + 8 || slices.Count == 0) return -1;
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
        if (preview) return;
        if (target is null) MoreChosen?.Invoke(chosen);
        else TargetChosen?.Invoke(target, chosen);
    }
}
