using System.Windows;
using Convi.App.Services;
using Convi.Core;
using Microsoft.Win32;

namespace Convi.App.Views;

public partial class SettingsWindow : Window
{
    private readonly Settings settings;

    public SettingsWindow(Settings current)
    {
        settings = current;
        InitializeComponent();
        SourceInitialized += (_, _) => ThemeService.StyleTitleBar(this);

        ThemeSystem.IsChecked = current.Theme == ThemeChoice.System;
        ThemeLight.IsChecked = current.Theme == ThemeChoice.Light;
        ThemeDark.IsChecked = current.Theme == ThemeChoice.Dark;
        Wheel.IsChecked = current.WheelEnabled;
        Hotkey.IsChecked = current.HotkeyEnabled;
        ContextMenu.IsChecked = ShellIntegration.IsContextMenuInstalled();
        Startup.IsChecked = ShellIntegration.IsStartupEnabled();
        Toast.IsChecked = current.ShowToast;
        OutputFolder.Text = string.IsNullOrEmpty(current.OutputFolder) ? "Next to the original file" : current.OutputFolder;
        OutputFolder.Tag = current.OutputFolder;
        Quality.Value = current.Quality;
        KeepMetadata.IsChecked = current.KeepMetadata;
        Gpu.IsChecked = current.UseGpu;
        Parallel.Value = current.MaxParallel;

        Quality.ValueChanged += (_, _) => QualityValue.Text = ((int)Quality.Value).ToString();
        Parallel.ValueChanged += (_, _) => ParallelValue.Text = Parallel.Value == 0 ? $"Auto ({new Settings().EffectiveParallel})" : ((int)Parallel.Value).ToString();
        QualityValue.Text = ((int)Quality.Value).ToString();
        ParallelValue.Text = Parallel.Value == 0 ? $"Auto ({new Settings().EffectiveParallel})" : ((int)Parallel.Value).ToString();
    }

    private void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Where should convi save results?" };
        if (dlg.ShowDialog(this) == true)
        {
            OutputFolder.Text = dlg.FolderName;
            OutputFolder.Tag = dlg.FolderName;
        }
    }

    private void ResetFolder_Click(object sender, RoutedEventArgs e)
    {
        OutputFolder.Text = "Next to the original file";
        OutputFolder.Tag = "";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        settings.Theme = ThemeDark.IsChecked == true ? ThemeChoice.Dark : ThemeLight.IsChecked == true ? ThemeChoice.Light : ThemeChoice.System;
        settings.WheelEnabled = Wheel.IsChecked == true;
        settings.HotkeyEnabled = Hotkey.IsChecked == true;
        settings.ShowToast = Toast.IsChecked == true;
        settings.OutputFolder = OutputFolder.Tag as string ?? "";
        settings.Quality = (int)Quality.Value;
        settings.KeepMetadata = KeepMetadata.IsChecked == true;
        settings.UseGpu = Gpu.IsChecked == true;
        settings.MaxParallel = (int)Parallel.Value;

        try
        {
            if (ContextMenu.IsChecked == true) ShellIntegration.InstallContextMenu();
            else ShellIntegration.RemoveContextMenu();
            ShellIntegration.SetStartup(Startup.IsChecked == true);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not update Windows integration: " + ex.Message, "convi");
        }

        DialogResult = true;
    }
}
