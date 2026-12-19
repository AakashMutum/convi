using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Convi.App.Services;
using Convi.Core;

namespace Convi.App.Views;

/// <summary>One page of the result: a page of a PDF, or a whole image (Page = -1).</summary>
public sealed class StudioPage
{
    public required string Source { get; init; }
    /// <summary>The file pages are taken from: the source, or its PDF conversion for Office and Markdown files.</summary>
    public required string PdfPath { get; init; }
    public required int Page { get; init; }
    public required int PageCount { get; init; }
    public int Rotation { get; set; }
    public BitmapSource? Thumb { get; init; }
}

/// <summary>A card on the screen: a whole file (Files view) or one page (Pages view), or a file still being read.</summary>
public sealed class StudioCard : INotifyPropertyChanged
{
    private bool busy, selected, dragged;
    private string? error;
    private int number;
    private double angle;

    public required string Source { get; init; }
    public List<StudioPage> Pages { get; set; } = [];
    public bool IsPageCard { get; init; }

    public string Title => Path.GetFileName(Source);
    public BitmapSource? Thumb => Pages.FirstOrDefault()?.Thumb;
    public bool HasThumb => Thumb is not null && !IsBusy && !HasError;

    public string Caption
    {
        get
        {
            if (IsBusy) return "Reading";
            if (HasError) return "Left out";
            if (Pages.Count == 0) return "";
            var p = Pages[0];
            if (p.Page < 0) return "Image, 1 page";
            if (IsPageCard) return $"Page {p.Page + 1} of {p.PageCount}";
            return Pages.Count == p.PageCount ? Plural(Pages.Count, "page") : $"{Pages.Count} of {p.PageCount} pages";
        }
    }

    public bool IsBusy { get => busy; set { Set(ref busy, value); Refresh(); } }
    public string? Error { get => error; set { Set(ref error, value); Refresh(); } }
    public bool HasError => error is not null;
    public bool IsSelected { get => selected; set => Set(ref selected, value); }
    public bool IsDragged { get => dragged; set => Set(ref dragged, value); }
    public int Number { get => number; set => Set(ref number, value); }
    public double Angle { get => angle; set => Set(ref angle, value); }

    public void Refresh()
    {
        foreach (var n in new[] { nameof(Caption), nameof(Thumb), nameof(HasThumb), nameof(HasError) }) Raise(n);
        angle = Pages.FirstOrDefault()?.Rotation ?? 0;
        Raise(nameof(Angle));
    }

    public static string Plural(int n, string word) => n == 1 ? $"1 {word}" : $"{n} {word}s";

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Raise(name!);
    }

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>
/// The merge and organize screen. PDFs, images, Office and Markdown files are
/// read into page previews by a worker, then put in order by dragging, rotated,
/// removed or picked out, and merged into one PDF by a worker as well. Files
/// never open in this process.
/// </summary>
public partial class StudioWindow : Window
{
    private readonly App app;
    private readonly ObservableCollection<StudioCard> cards = [];
    private readonly string scratch = Path.Combine(Path.GetTempPath(), "convi-studio", Guid.NewGuid().ToString("N")[..12]);
    private readonly CancellationTokenSource closing = new();
    private Point dragStart;
    private StudioCard? pressed;
    private bool singlePdf;
    private int running;

    public StudioWindow(App app, IReadOnlyList<string> files)
    {
        this.app = app;
        InitializeComponent();
        Cards.ItemsSource = cards;
        singlePdf = files.Count == 1 && Formats.KindOf(files[0]) == FileKind.Pdf;
        if (singlePdf)
        {
            Heading.Text = "Organize";
            Hint.Text = "Drag pages to change the order, rotate or remove them, or select some and save just those.";
            PagesView.IsChecked = true;
        }
        OutputName.Text = Path.GetFileNameWithoutExtension(files[0]) + (singlePdf ? " organized" : " merged");

        FilesView.Checked += (_, _) => Regroup(byFile: true);
        PagesView.Checked += (_, _) => Regroup(byFile: false);
        Cards.PreviewMouseLeftButtonDown += Cards_MouseDown;
        Cards.PreviewMouseMove += Cards_MouseMove;
        Cards.PreviewMouseLeftButtonUp += Cards_MouseUp;
        Cards.AllowDrop = true;
        Cards.DragOver += Cards_DragOver;
        DragOver += Window_DragOver;
        Drop += Window_Drop;
        PreviewKeyDown += Window_KeyDown;
        SourceInitialized += (_, _) => ThemeService.StyleTitleBar(this);
        Closed += (_, _) => OnClosed();

        Add(files);
    }

    private bool ByFile => FilesView.IsChecked == true;

    // ---------- reading files ----------

    private void Add(IEnumerable<string> files)
    {
        foreach (var file in files)
        {
            var kind = Formats.KindOf(file);
            if (kind is not (FileKind.Pdf or FileKind.Image or FileKind.Vector or FileKind.Document or FileKind.Markup)) continue;
            var card = new StudioCard { Source = file, IsBusy = true };
            cards.Add(card);
            _ = Read(card);
        }
        if (cards.Count > 1 && singlePdf)
        {
            singlePdf = false;
            Heading.Text = "Merge";
        }
        Update();
    }

    private async Task Read(StudioCard placeholder)
    {
        running++;
        Update();
        try
        {
            var msg = await app.Jobs.RunQuietAsync("internal.pages", placeholder.Source, scratch, closing.Token);
            if (closing.IsCancellationRequested) return;
            if (!msg.Ok || msg.Outputs.Length < 2)
            {
                placeholder.IsBusy = false;
                placeholder.Error = Friendly(msg.Error);
                return;
            }
            var source = msg.Outputs[0];
            var isImage = !source.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || Formats.KindOf(placeholder.Source) is FileKind.Image or FileKind.Vector;
            var thumbs = await Task.Run(() => msg.Outputs.Skip(1).Select(LoadThumb).ToList());
            var pages = thumbs.Select((t, i) => new StudioPage
            {
                Source = placeholder.Source,
                PdfPath = source,
                Page = isImage ? -1 : i,
                PageCount = thumbs.Count,
                Thumb = t,
            }).ToList();

            var index = cards.IndexOf(placeholder);
            if (index < 0) return; // removed while reading
            if (ByFile)
            {
                placeholder.Pages = pages;
                placeholder.IsBusy = false;
            }
            else
            {
                cards.RemoveAt(index);
                foreach (var page in pages.AsEnumerable().Reverse())
                    cards.Insert(index, new StudioCard { Source = page.Source, Pages = [page], IsPageCard = true });
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            placeholder.IsBusy = false;
            placeholder.Error = ex.Message;
        }
        finally
        {
            running--;
            Update();
        }
    }

    private static string Friendly(string? error) =>
        error is null ? "Could not read this file." : error.StartsWith("needs-office: ", StringComparison.Ordinal) ? error["needs-office: ".Length..] : error;

    private static BitmapSource LoadThumb(string path)
    {
        var image = new BitmapImage();
        using (var stream = File.OpenRead(path))
        {
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
        }
        image.Freeze();
        return image;
    }

    // ---------- views ----------

    /// <summary>Files view groups neighbouring pages of the same file into one card; Pages view shows every page.</summary>
    private void Regroup(bool byFile)
    {
        var old = cards.ToList();
        cards.Clear();
        foreach (var card in old)
        {
            if (card.IsBusy || card.HasError) { cards.Add(card); continue; }
            foreach (var page in card.Pages)
            {
                if (byFile && cards.LastOrDefault() is { IsPageCard: false, IsBusy: false, HasError: false } last
                    && last.Source == page.Source && last.Pages[^1].PdfPath == page.PdfPath)
                {
                    last.Pages.Add(page);
                    last.Refresh();
                }
                else
                {
                    cards.Add(new StudioCard { Source = page.Source, Pages = [page], IsPageCard = !byFile });
                }
            }
        }
        Update();
    }

    private void Update()
    {
        for (var i = 0; i < cards.Count; i++) cards[i].Number = i + 1;
        var pages = cards.Where(c => !c.HasError).Sum(c => c.Pages.Count);
        var files = cards.Select(c => c.Source).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var failed = cards.Count(c => c.HasError);
        var selected = cards.Where(c => c.IsSelected && !c.HasError).Sum(c => c.Pages.Count);

        Summary.Text = running > 0 ? $"Reading {StudioCard.Plural(running, "file")}..."
            : $"{StudioCard.Plural(pages, "page")} from {StudioCard.Plural(files, "file")}" + (failed > 0 ? $", {failed} left out" : "");
        MergeButton.IsEnabled = running == 0 && pages > 0;
        MergeText.Text = singlePdf ? "Save PDF" : "Merge into one PDF";
        ExtractButton.IsEnabled = running == 0 && selected > 0;
        ExtractText.Text = selected > 0 ? $"Save {StudioCard.Plural(selected, "selected page")}" : "Save selected pages";
    }

    // ---------- card actions ----------

    private static StudioCard? CardOf(object? source)
    {
        for (var d = source as DependencyObject; d is not null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is FrameworkElement { DataContext: StudioCard c }) return c;
        }
        return null;
    }

    private void RotateLeft_Click(object sender, RoutedEventArgs e) => Rotate(CardOf(sender), -90, sender);

    private void RotateRight_Click(object sender, RoutedEventArgs e) => Rotate(CardOf(sender), 90, sender);

    private void Rotate(StudioCard? card, int by, object sender)
    {
        if (card is null || card.Pages.Count == 0) return;
        var targets = card.IsSelected ? cards.Where(c => c.IsSelected && c.Pages.Count > 0).ToList() : [card];
        foreach (var c in targets)
        {
            var from = c.Angle;
            foreach (var p in c.Pages) p.Rotation = ((p.Rotation + by) % 360 + 360) % 360;
            c.Angle = from + by; // the animation below eases to here
            c.Refresh();
            Ease(c, from, from + by);
        }
    }

    /// <summary>Turns the page preview smoothly instead of jumping.</summary>
    private void Ease(StudioCard card, double from, double to)
    {
        if (Cards.ItemContainerGenerator.ContainerFromItem(card) is not ContentPresenter presenter) return;
        if (presenter.ContentTemplate.FindName("paper", presenter) is not Border { RenderTransform: RotateTransform turn }) return;
        var ms = Math.Max(1, app.Settings.MotionMs);
        turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms + 60))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop,
        });
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (CardOf(sender) is not { } card) return;
        var targets = card.IsSelected ? cards.Where(c => c.IsSelected).ToList() : [card];
        foreach (var c in targets) cards.Remove(c);
        Update();
    }

    private void Sort_Click(object sender, RoutedEventArgs e)
    {
        var sorted = cards
            .OrderBy(c => Path.GetFileName(c.Source), StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(c => c.Pages.FirstOrDefault()?.Page ?? 0)
            .ToList();
        for (var i = 0; i < sorted.Count; i++) cards.Move(cards.IndexOf(sorted[i]), i);
        Update();
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Multiselect = true,
            Title = "Add files to merge",
            Filter = "PDFs, images and documents|*.pdf;*.jpg;*.jpeg;*.png;*.webp;*.avif;*.heic;*.tif;*.tiff;*.bmp;*.gif;*.svg;*.docx;*.doc;*.odt;*.rtf;*.xlsx;*.xls;*.ods;*.pptx;*.ppt;*.odp;*.md;*.html;*.htm;*.txt|All files|*.*",
        };
        if (dialog.ShowDialog(this) == true) Add(dialog.FileNames);
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox) return;
        if (e.Key == Key.Delete && cards.Any(c => c.IsSelected))
        {
            foreach (var c in cards.Where(c => c.IsSelected).ToList()) cards.Remove(c);
            Update();
            e.Handled = true;
        }
        else if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control)
        {
            var all = !cards.All(c => c.IsSelected);
            foreach (var c in cards) c.IsSelected = all;
            Update();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            if (cards.Any(c => c.IsSelected)) { foreach (var c in cards) c.IsSelected = false; Update(); }
            else Close();
            e.Handled = true;
        }
    }

    // ---------- drag to reorder ----------

    private void Cards_MouseDown(object sender, MouseButtonEventArgs e)
    {
        pressed = IsOnButton(e.OriginalSource) ? null : CardOf(e.OriginalSource);
        dragStart = e.GetPosition(Cards);
    }

    private void Cards_MouseUp(object sender, MouseButtonEventArgs e)
    {
        // A click without a drag selects or deselects the card.
        if (pressed is { } card && !IsOnButton(e.OriginalSource) && CardOf(e.OriginalSource) == card)
        {
            card.IsSelected = !card.IsSelected;
            Update();
        }
        pressed = null;
    }

    private void Cards_MouseMove(object sender, MouseEventArgs e)
    {
        if (pressed is null || e.LeftButton != MouseButtonState.Pressed) return;
        var delta = e.GetPosition(Cards) - dragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var card = pressed;
        pressed = null;
        card.IsDragged = true;
        try
        {
            DragDrop.DoDragDrop(Cards, new DataObject(typeof(StudioCard), card), DragDropEffects.Move);
        }
        finally
        {
            card.IsDragged = false;
            Update();
        }
    }

    private void Cards_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(StudioCard)) is not StudioCard dragged) return;
        e.Effects = DragDropEffects.Move;
        e.Handled = true;

        // Scroll when the pointer nears the top or bottom edge.
        var y = e.GetPosition(Scroller).Y;
        if (y < 36) Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset - 14);
        else if (y > Scroller.ActualHeight - 36) Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset + 14);

        // Live reorder: the dragged card takes the place of the card under the pointer.
        var hit = Cards.InputHitTest(e.GetPosition(Cards)) as DependencyObject;
        if (CardOf(hit) is not { } over || over == dragged) return;
        int from = cards.IndexOf(dragged), to = cards.IndexOf(over);
        if (from < 0 || to < 0) return;
        cards.Move(from, to);
        Update();
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        if (e.Handled) return;
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : e.Data.GetDataPresent(typeof(StudioCard)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] dropped)
        {
            var files = dropped.SelectMany(p => Directory.Exists(p) ? Directory.EnumerateFiles(p).Order(StringComparer.CurrentCultureIgnoreCase) : (IEnumerable<string>)[p]).ToList();
            Add(files);
        }
    }

    private static bool IsOnButton(object? source)
    {
        for (var d = source as DependencyObject; d is not null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is ButtonBase) return true;
            if (d is ItemsControl) return false;
        }
        return false;
    }

    // ---------- merge ----------

    private void Merge_Click(object sender, RoutedEventArgs e) => Save(cards.Where(c => !c.HasError && !c.IsBusy), OutputName.Text);

    // ---------- for convi --render-docs ----------

    internal async Task WhenReadAsync()
    {
        while (running > 0 || cards.Any(c => c.IsBusy)) await Task.Delay(50);
    }

    internal IReadOnlyList<StudioCard> Showcase => cards;

    internal void ShowPages(bool pages)
    {
        if (pages) PagesView.IsChecked = true;
        else FilesView.IsChecked = true;
    }

    internal Batch? MergeForDocs()
    {
        lastBatch = null;
        Save(cards.Where(c => !c.HasError && !c.IsBusy), OutputName.Text);
        return lastBatch;
    }

    private Batch? lastBatch;

    private void Extract_Click(object sender, RoutedEventArgs e)
    {
        var name = OutputName.Text.Trim();
        Save(cards.Where(c => c.IsSelected && !c.HasError && !c.IsBusy), (name.Length == 0 ? "selected" : name) + " selected");
    }

    private void Save(IEnumerable<StudioCard> chosen, string name)
    {
        var pages = chosen.SelectMany(c => c.Pages).ToList();
        if (pages.Count == 0) return;
        var plan = pages.Select(p => new PagePlan(p.PdfPath, p.Page, p.Rotation)).ToArray();
        var sources = pages.Select(p => p.Source).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var target = TargetCatalog.Get(sources.Count == 1 && Formats.KindOf(sources[0]) == FileKind.Pdf ? "tool.pdf-organize" : "tool.merge");
        var parameters = new Dictionary<string, string>
        {
            ["plan"] = JsonSerializer.Serialize(plan, Wire.Options),
            ["name"] = name.Trim(),
        };
        var batch = app.Jobs.Run(target, sources, parameters);
        if (batch is null) return;
        lastBatch = batch;

        // The plan may point at converted files in the scratch folder: keep it until the merge is done.
        keepScratchFor.Add(batch);
        batch.Changed += b =>
        {
            if (!b.IsFinished) return;
            keepScratchFor.Remove(b);
            if (!IsLoaded) DeleteScratch();
        };
        Close();
    }

    private readonly HashSet<Batch> keepScratchFor = [];

    private void OnClosed()
    {
        closing.Cancel();
        if (keepScratchFor.Count == 0) DeleteScratch();
    }

    private void DeleteScratch()
    {
        if (keepScratchFor.Count > 0) return;
        try { if (Directory.Exists(scratch)) Directory.Delete(scratch, true); }
        catch (IOException) { /* a preview may still be open; the folder is in %TEMP% */ }
        catch (UnauthorizedAccessException) { }
    }
}
