using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Convi.App.Services;
using Convi.Core;

namespace Convi.App.Views;

/// <summary>
/// Small card above the taskbar that follows one batch: progress while it
/// runs, then the size change with Open, Show in folder and Undo.
/// </summary>
public partial class ToastWindow : Window
{
    private readonly JobManager jobs;
    private readonly DispatcherTimer hideTimer = new() { Interval = TimeSpan.FromSeconds(7) };
    private Batch? batch;

    public ToastWindow(JobManager jobs)
    {
        this.jobs = jobs;
        InitializeComponent();
        hideTimer.Tick += (_, _) => { if (!IsMouseOver) HideToast(); };
        MouseLeave += (_, _) => { if (batch?.IsFinished == true) { hideTimer.Stop(); hideTimer.Start(); } };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        var ex = (long)Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, (IntPtr)(ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE));
    }

    public void Follow(Batch b)
    {
        if (batch is not null) batch.Changed -= OnChanged;
        batch = b;
        b.Changed += OnChanged;
        hideTimer.Stop();
        Render();
        if (!IsVisible) Show();
        Place();
    }

    private void OnChanged(Batch b)
    {
        if (b != batch) return;
        Render();
        Place();
    }

    private void Place()
    {
        UpdateLayout();
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - 4;
        Top = area.Bottom - ActualHeight - 4;
    }

    private void Render()
    {
        if (batch is null) return;
        var t = batch.Target;
        var n = batch.Jobs.Count;
        Bar.Value = batch.Progress;

        if (t.Id is "act.copy-path" or "act.copy-name")
        {
            TitleText.Text = t.Id == "act.copy-path" ? "Paths copied" : "Names copied";
            DetailText.Text = "Ready to paste.";
            Bar.Visibility = Visibility.Collapsed;
            Actions.Visibility = Visibility.Collapsed;
            RunningActions.Visibility = Visibility.Collapsed;
            hideTimer.Interval = TimeSpan.FromSeconds(2.5);
            hideTimer.Start();
            return;
        }

        Bar.Visibility = Visibility.Visible;
        hideTimer.Interval = TimeSpan.FromSeconds(7);
        var what = t.Mode == TargetMode.Convert ? $"to {t.Label}" : t.Description.ToLowerInvariant();

        if (!batch.IsFinished)
        {
            var done = batch.Jobs.Count(j => !j.IsActive);
            TitleText.Text = n == 1 ? $"Converting {batch.Jobs[0].Title}" : $"Converting {n} files";
            DetailText.Text = n == 1 ? (t.Mode == TargetMode.Convert ? $"to {t.Label}" : t.Description) : $"{done} of {n} done, {what}";
            Actions.Visibility = Visibility.Collapsed;
            RunningActions.Visibility = Visibility.Visible;
            return;
        }

        RunningActions.Visibility = Visibility.Collapsed;
        Bar.Visibility = Visibility.Collapsed;
        var ok = batch.Jobs.Count(j => j.IsDone);
        var failed = batch.Failed;
        var outputs = batch.Outputs.ToList();

        if (ok == 0)
        {
            var cancelled = batch.Jobs.All(j => j.Status == JobStatus.Cancelled);
            TitleText.Text = cancelled ? "Cancelled" : (n == 1 ? "Could not convert" : $"None of the {n} files converted");
            DetailText.Text = cancelled ? "Nothing was written." : batch.Jobs.FirstOrDefault(j => j.Error is not null)?.Error ?? "";
            Actions.Visibility = Visibility.Collapsed;
        }
        else
        {
            TitleText.Text = failed == 0
                ? (outputs.Count == 1 ? $"Done: {Path.GetFileName(outputs[0])}" : $"Done: {outputs.Count} files")
                : $"{ok} done, {failed} failed";
            var change = batch.InputBytes > 0 && t.Engine != EngineKind.Action ? Sizes.Change(batch.InputBytes, batch.OutputBytes) : Sizes.Format(batch.OutputBytes);
            DetailText.Text = failed == 0 ? change : $"{change}. {batch.Jobs.First(j => j.Error is not null).Error}";
            Actions.Visibility = Visibility.Visible;
            OpenButton.Content = outputs.Count == 1 ? "Open" : "Open folder";
        }
        hideTimer.Start();
    }

    private void HideToast()
    {
        hideTimer.Stop();
        Hide();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => HideToast();

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (batch is not null) jobs.Cancel(batch);
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        var outputs = batch?.Outputs.ToList() ?? [];
        if (outputs.Count == 1) Shell.Open(outputs[0]);
        else if (outputs.Count > 1) Shell.Open(Path.GetDirectoryName(outputs[0])!);
        HideToast();
    }

    private void Show_Click(object sender, RoutedEventArgs e)
    {
        var outputs = batch?.Outputs.ToList() ?? [];
        if (outputs.Count > 0) Shell.ShowInFolder(outputs);
        HideToast();
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (batch is null) return;
        var n = jobs.Undo(batch);
        TitleText.Text = "Undone";
        DetailText.Text = n == 1 ? "The new file is in the Recycle Bin." : $"{n} new files are in the Recycle Bin.";
        Actions.Visibility = Visibility.Collapsed;
        hideTimer.Interval = TimeSpan.FromSeconds(3);
        hideTimer.Start();
    }
}

public static class Shell
{
    public static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch { /* no handler for this type */ }
    }

    /// <summary>Opens Explorer with the files selected.</summary>
    public static void ShowInFolder(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;
        try { Process.Start("explorer.exe", $"/select,\"{paths[0]}\""); }
        catch { /* explorer not available */ }
    }
}
