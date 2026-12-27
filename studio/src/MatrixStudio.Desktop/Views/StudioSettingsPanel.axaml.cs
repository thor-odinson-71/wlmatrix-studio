using MatrixStudio.Core;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using MatrixStudio.Desktop.Integration;
using MatrixStudio.Desktop.ViewModels;

namespace MatrixStudio.Desktop.Views;

public partial class StudioSettingsPanel : UserControl
{
    public StudioSettingsPanel() => InitializeComponent();

    private void OpenOriginalProject(object? sender, RoutedEventArgs e)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(OriginalCredits.ProjectUrl) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            if (DataContext is StudioShellViewModel vm) vm.Message = StudioText.T("GitHub konnte nicht geöffnet werden: ") + ex.Message;
        }
    }

    private async void ShowLicense(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not Window parent) return;
        var dialog = new Window
        {
            Title = StudioText.T("wlmatrix – MIT-Lizenz von Asaf Saar"),
            Width = 680, Height = 510,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ScrollViewer
            {
                Margin = new Thickness(20),
                Content = new SelectableTextBlock
                {
                    Text = OriginalCredits.LicenseText,
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap
                }
            }
        };
        try { await dialog.ShowDialog(parent); }
        catch (Exception ex)
        {
            if (DataContext is StudioShellViewModel vm) vm.Message = StudioText.T("Lizenz konnte nicht angezeigt werden: ") + ex.Message;
        }
    }
}
