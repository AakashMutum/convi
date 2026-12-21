using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Convi.Core;

namespace Convi.App.Views;

/// <summary>The one question a tool needs before it runs: a new password, the current password, or a line of text.</summary>
public sealed class PromptWindow : Window
{
    private readonly TargetPrompt prompt;
    private readonly PasswordBox first = new() { Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(8, 6, 8, 6) };
    private readonly PasswordBox second = new() { Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(8, 6, 8, 6) };
    private readonly TextBox text = new() { Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(8, 6, 8, 6), Text = "CONFIDENTIAL" };
    private readonly TextBlock error = new() { Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly Button ok;
    private Dictionary<string, string>? answer;

    private PromptWindow(Target target, int count)
    {
        prompt = target.Prompt;
        Style = (Style)FindResource("ConviWindow");
        Title = "convi";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        error.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
        foreach (var c in new Control[] { first, second, text })
        {
            c.SetResourceReference(BackgroundProperty, "Surface");
            c.SetResourceReference(ForegroundProperty, "Text");
            c.SetResourceReference(BorderBrushProperty, "Border");
        }

        var files = count == 1 ? "this PDF" : $"these {count} PDFs";
        var (heading, hint, action) = prompt switch
        {
            TargetPrompt.NewPassword => ("Protect with a password", $"Anyone opening {files} will need it. convi does not keep it, so do not lose it.", "Protect"),
            TargetPrompt.Password => ("Unlock", $"Type the password of {files}. The copy convi saves opens without one.", "Unlock"),
            _ => ("Watermark", $"This text is stamped across every page of {files}, softly, at an angle.", "Add watermark"),
        };

        var panel = new StackPanel { Margin = new Thickness(24, 18, 24, 20) };
        panel.Children.Add(new TextBlock { Text = heading, Style = (Style)FindResource("Heading") });
        panel.Children.Add(new TextBlock { Text = hint, Style = (Style)FindResource("Secondary"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 12) });
        switch (prompt)
        {
            case TargetPrompt.NewPassword:
                panel.Children.Add(new TextBlock { Text = "Password" });
                panel.Children.Add(first);
                panel.Children.Add(new TextBlock { Text = "Type it again", Margin = new Thickness(0, 10, 0, 0) });
                panel.Children.Add(second);
                break;
            case TargetPrompt.Password:
                panel.Children.Add(new TextBlock { Text = "Password" });
                panel.Children.Add(first);
                break;
            default:
                panel.Children.Add(new TextBlock { Text = "Text" });
                panel.Children.Add(text);
                break;
        }
        panel.Children.Add(error);

        ok = new Button { Content = action, Style = (Style)FindResource("PrimaryButton"), IsDefault = true, Margin = new Thickness(8, 0, 0, 0) };
        ok.Click += (_, _) => Accept();
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("GhostButton"), IsCancel = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        panel.Children.Add(buttons);
        Content = panel;

        Loaded += (_, _) =>
        {
            if (prompt == TargetPrompt.Text) { text.Focus(); text.SelectAll(); }
            else first.Focus();
        };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private void Accept()
    {
        string? problem = null;
        switch (prompt)
        {
            case TargetPrompt.NewPassword when first.Password.Length == 0:
                problem = "Type a password.";
                break;
            case TargetPrompt.NewPassword when first.Password != second.Password:
                problem = "The two passwords are not the same.";
                break;
            case TargetPrompt.Password when first.Password.Length == 0:
                problem = "Type the password.";
                break;
            case TargetPrompt.Text when text.Text.Trim().Length == 0:
                problem = "Type the text to stamp.";
                break;
        }
        if (problem is not null)
        {
            error.Text = problem;
            error.Visibility = Visibility.Visible;
            return;
        }
        answer = prompt == TargetPrompt.Text
            ? new() { ["text"] = text.Text.Trim() }
            : new() { ["password"] = first.Password };
        DialogResult = true;
    }

    /// <summary>"May not convert perfectly", with the reasons. True to convert anyway.</summary>
    public static bool Confirm(Target target, IReadOnlyList<string> notes, Window? owner)
    {
        var w = Warning(target, notes);
        if (owner is not null) w.Owner = owner;
        else { w.WindowStartupLocation = WindowStartupLocation.CenterScreen; w.Topmost = true; }
        return w.ShowDialog() == true;
    }

    internal static Window Warning(Target target, IReadOnlyList<string> notes)
    {
        var w = new Window
        {
            Style = (Style)Application.Current.FindResource("ConviWindow"),
            Title = "convi",
            Width = 460,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var panel = new StackPanel { Margin = new Thickness(24, 18, 24, 20) };
        panel.Children.Add(new TextBlock { Text = $"{target.Label} may not come out exactly like the PDF", Style = (Style)Application.Current.FindResource("Heading"), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text = "convi checked the file first and found:", Style = (Style)Application.Current.FindResource("Secondary"), Margin = new Thickness(0, 4, 0, 8) });
        foreach (var note in notes)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
            var dot = new TextBlock { Text = "\u2022", Margin = new Thickness(2, 0, 8, 0) };
            dot.SetResourceReference(TextBlock.ForegroundProperty, "AccentStrong");
            DockPanel.SetDock(dot, Dock.Left);
            row.Children.Add(dot);
            row.Children.Add(new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(row);
        }
        var ok = new Button { Content = "Convert anyway", Style = (Style)Application.Current.FindResource("PrimaryButton"), IsDefault = true, Margin = new Thickness(8, 0, 0, 0) };
        ok.Click += (_, _) => w.DialogResult = true;
        var cancel = new Button { Content = "Cancel", Style = (Style)Application.Current.FindResource("GhostButton"), IsCancel = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        panel.Children.Add(buttons);
        w.Content = panel;
        return w;
    }

    /// <summary>An unshown dialog for convi --render-docs.</summary>
    internal static Window ForDocs(Target target, int count) => new PromptWindow(target, count);

    /// <summary>Asks the question for <paramref name="target"/>. Null when the person cancels.</summary>
    public static Dictionary<string, string>? Ask(Target target, IReadOnlyList<string> files, Window? owner)
    {
        var w = new PromptWindow(target, files.Count);
        if (owner is not null) w.Owner = owner;
        else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        w.Topmost = owner is null;
        return w.ShowDialog() == true ? w.answer : null;
    }
}
