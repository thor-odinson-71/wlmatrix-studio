using MatrixStudio.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using MatrixStudio.Desktop.ViewModels;

namespace MatrixStudio.Desktop;

public partial class MainWindow : Window
{
    private bool _allowClose;
    private bool _studioExitRequested;
    public Func<bool>? HideOnCloseRequested { get; set; }
    public void RequestStudioExit()
    {
        if (_confirmingClose) return;
        _studioExitRequested = true;
        Close();
    }
    private bool _confirmingClose;
    private MainViewModel? _subscribedVm;
    private void InvalidateLiveFrame() => this.FindControl<Image>("LiveFrame")?.InvalidateVisual();

    public MainWindow()
    {
        InitializeComponent();
        Closing += OnClosing;
        DataContextChanged += (_, _) =>
        {
            if (_subscribedVm is not null) _subscribedVm.LiveFrameUpdated -= InvalidateLiveFrame;
            _subscribedVm = DataContext as MainViewModel;
            if (_subscribedVm is not null) _subscribedVm.LiveFrameUpdated += InvalidateLiveFrame;
        };
        Closed += (_, _) =>
        {
            if (_subscribedVm is not null) _subscribedVm.LiveFrameUpdated -= InvalidateLiveFrame;
        };
    }

    private async void BrowseMask(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || !vm.CanEdit) return;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = StudioText.T("Bildmaske auswählen"), AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType(StudioText.T("PNG-Bild")) { Patterns = ["*.png"] }]
            });
            if (files.Count > 0)
            {
                if (files[0].TryGetLocalPath() is { } path) vm.MaskPath = path;
                else vm.ReportFilePickerError(StudioText.T("Bitte eine lokal verfügbare Bilddatei auswählen."));
            }
        }
        catch (Exception ex) { vm.ReportFilePickerError(StudioText.T("Dateiauswahl fehlgeschlagen: ") + ex.Message); }
    }

    private async void BrowseFont(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || !vm.CanEdit) return;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = StudioText.T("Schriftdatei auswählen"), AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType(StudioText.T("Schriftdatei")) { Patterns = ["*.ttf", "*.ttc", "*.otf"] }]
            });
            if (files.Count > 0)
            {
                if (files[0].TryGetLocalPath() is { } path) vm.FontPath = path;
                else vm.ReportFilePickerError(StudioText.T("Bitte eine lokal verfügbare Schriftdatei auswählen."));
            }
        }
        catch (Exception ex) { vm.ReportFilePickerError(StudioText.T("Dateiauswahl fehlgeschlagen: ") + ex.Message); }
    }

    private async Task<bool> ConfirmAsync(string title, string message, string action)
    {
        var dialog = new Window
        {
            Title = title, Width = 430, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var cancel = new Button { Content = StudioText.T("Abbrechen") };
        var confirm = new Button { Content = action };
        cancel.Click += (_, _) => dialog.Close(false);
        confirm.Click += (_, _) => dialog.Close(true);
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right
        };
        actions.Children.Add(cancel);
        actions.Children.Add(confirm);
        var body = new StackPanel { Margin = new Thickness(20), Spacing = 16 };
        body.Children.Add(new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        body.Children.Add(actions);
        dialog.Content = body;
        return await dialog.ShowDialog<bool>(this);
    }

    private async void LoadProfile(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || !vm.CanEdit || vm.SelectedProfile is not { } profile) return;
        try
        {
            if (!vm.IsDirty || await ConfirmAsync(StudioText.T("Entwurf ersetzen"),
                StudioText.F($"Der bisherige Entwurf wird durch „{profile.Name}“ ersetzt. Die aktive Konfiguration bleibt unverändert."), StudioText.T("Profil laden")))
                vm.LoadSelectedProfile(profile.Id);
        }
        catch (Exception ex) { vm.ReportFilePickerError(StudioText.T("Profil laden fehlgeschlagen: ") + ex.Message); }
    }

    private async void UpdateProfile(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || !vm.CanEdit || !vm.CanModifyProfile || vm.SelectedProfile is not { } profile) return;
        try
        {
            if (await ConfirmAsync(StudioText.T("Profil aktualisieren"),
                StudioText.F($"Die gespeicherten Werte von „{profile.Name}“ werden durch den aktuellen Entwurf ersetzt."), StudioText.T("Aktualisieren"))
                && vm.SelectedProfile?.Id == profile.Id)
                vm.UpdateProfileCommand.Execute(null);
        }
        catch (Exception ex) { vm.ReportFilePickerError(StudioText.T("Profil aktualisieren fehlgeschlagen: ") + ex.Message); }
    }

    private async void DeleteProfile(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || !vm.CanEdit || !vm.CanModifyProfile || vm.SelectedProfile is not { } profile) return;
        try
        {
            if (await ConfirmAsync(StudioText.T("Profil löschen"), StudioText.F($"„{profile.Name}“ dauerhaft aus der Profilliste entfernen?"), StudioText.T("Löschen")))
                vm.DeleteSelectedProfile(profile.Id);
        }
        catch (Exception ex) { vm.ReportFilePickerError(StudioText.T("Profil löschen fehlgeschlagen: ") + ex.Message); }
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_allowClose || DataContext is not MainViewModel vm) return;
        if (vm.IsBusy)
        {
            // Let the owned preview process and temporary files finish cleanup.
            e.Cancel = true;
            vm.StopPreview();
            _studioExitRequested = false;
            return;
        }
        // Never intercept an OS/application shutdown as a tray minimisation.
        if (!_studioExitRequested && !_confirmingClose &&
            e.CloseReason is not (WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown) &&
            HideOnCloseRequested?.Invoke() == true)
        {
            e.Cancel = true;
            return;
        }
        e.Cancel = true;
        if (_confirmingClose) return;
        _confirmingClose = true;
        try
        {
            if (!vm.IsDirty)
            {
                await Task.Yield();
                await vm.ShutdownLivePreviewAsync();
                _allowClose = true;
                Close();
                return;
            }
            var dialog = new Window
            {
                Title = StudioText.T("Nicht gespeicherte Änderungen"), Width = 430,
                SizeToContent = SizeToContent.Height, CanResize = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            var stay = new Button { Content = StudioText.T("Weiter bearbeiten") };
            var discard = new Button { Content = StudioText.T("Entwurf verwerfen") };
            stay.Click += (_, _) => dialog.Close(false);
            discard.Click += (_, _) => dialog.Close(true);
            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right
            };
            actions.Children.Add(stay);
            actions.Children.Add(discard);
            var body = new StackPanel { Margin = new Thickness(20), Spacing = 16 };
            body.Children.Add(new TextBlock
            {
                Text = StudioText.T("Deine Änderungen sind noch nicht gespeichert. Möchtest du sie verwerfen?"),
                TextWrapping = Avalonia.Media.TextWrapping.Wrap
            });
            body.Children.Add(actions);
            dialog.Content = body;
            if (await dialog.ShowDialog<bool>(this))
            {
                await vm.ShutdownLivePreviewAsync();
                _allowClose = true;
                Close();
            }
        }
        catch (Exception ex) { vm.ReportFilePickerError(StudioText.T("Schließdialog fehlgeschlagen: ") + ex.Message); }
        finally { _confirmingClose = false; _studioExitRequested = false; }
    }
}
