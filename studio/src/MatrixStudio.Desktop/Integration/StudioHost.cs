using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using MatrixStudio.Core;
using MatrixStudio.Desktop.ViewModels;
using MatrixStudio.Desktop.Views;

namespace MatrixStudio.Desktop.Integration;

/// <summary>One desktop window, one shared service monitor and one optional tray.</summary>
internal sealed class StudioHost
{
    private readonly IClassicDesktopStyleApplicationLifetime _desktop;
    private readonly MainWindow _window;
    private readonly MainViewModel _vm;
    private readonly StudioShellViewModel _shell;
    private readonly ServicePanel _servicePanel;
    private readonly StudioInstanceGate? _instance;
    private readonly DispatcherTimer _activationTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly StudioTray? _tray;
    private WindowState _restoreState = WindowState.Normal;
    private bool _exitPending;
    private bool _closed;

    public StudioHost(Application app, IClassicDesktopStyleApplicationLifetime desktop, MainWindow window,
        MainViewModel vm, StudioInstanceGate? instance, bool background)
    {
        _desktop = desktop;
        _window = window;
        _vm = vm;
        _instance = instance;
        _desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        string configDir = Path.GetDirectoryName(vm.ConfigPath)!;
        _shell = new(new StudioPreferencesStore(Path.Combine(configDir, "studio-settings.json")),
            OperatingSystem.IsWindows() ? WindowsStudioAutostartStore.ForCurrentUser()
            : StudioPaths.SupportsLinuxIdleService ? StudioAutostartStore.ForCurrentUser() : null);
        _servicePanel = window.FindControl<ServicePanel>("ScreensaverServicePanel")
            ?? throw new InvalidOperationException(StudioText.T("Das Dienstpanel wurde nicht gefunden."));
        var settings = window.FindControl<StudioSettingsPanel>("StudioSettings")
            ?? throw new InvalidOperationException(StudioText.T("Die Studio-Einstellungen wurden nicht gefunden."));
        settings.DataContext = _shell;
        _tray = StudioTray.Attach(app, window, vm, _shell, ShowWindow, RequestExit);
        _shell.SetTrayAvailable(_tray is not null);
        _shell.TrayVisibilityChanged += OnTrayVisibilityChanged;
        _shell.ExitRequested += RequestExit;
        _window.HideOnCloseRequested = HideIntoTray;
        _window.PropertyChanged += OnWindowPropertyChanged;
        _window.Closed += OnClosed;
        _vm.PropertyChanged += OnModelChanged;
        _servicePanel.BeginBackgroundMonitoring();
        _activationTimer.Tick += (_, _) =>
        {
            try { if (_instance?.ConsumeShowRequest() == true) ShowWindow(); }
            catch (Exception ex) { _vm.ReportFilePickerError(StudioText.T("Studio-Aktivierung: ") + ex.Message); }
        };
        if (_instance is not null) _activationTimer.Start();

        // Avalonia automatically shows MainWindow on startup. Leave it unset
        // for an actual tray-only launch, but retain the one Window instance.
        _desktop.MainWindow = background && TrayVisible ? null : window;
    }

    private bool TrayVisible => _tray is not null && _shell.TrayEnabled;

    private void OnTrayVisibilityChanged(bool enabled)
    {
        // If a user hides the icon via its own menu while the window is hidden,
        // restore the window first so the app always remains reachable.
        if (!enabled) ShowWindow();
        _tray?.SetVisibility(enabled);
    }

    private void ShowWindow()
    {
        if (_closed) return;
        _desktop.MainWindow = _window;
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = _restoreState;
        if (!_window.IsVisible) _window.Show();
        _window.Activate();
        _shell.RefreshAutostart();
    }

    private bool HideIntoTray()
    {
        if (!TrayVisible || _closed || _exitPending || _vm.IsBusy) return false;
        if (_vm.IsLivePreviewEnabled) _vm.ToggleLivePreviewCommand.Execute(null);
        _window.Hide();
        return true;
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != Window.WindowStateProperty || _closed) return;
        if (_window.WindowState != WindowState.Minimized)
            _restoreState = _window.WindowState;
        else if (TrayVisible)
            Dispatcher.UIThread.Post(() =>
            {
                if (_window.WindowState == WindowState.Minimized) HideIntoTray();
            });
    }

    private void RequestExit()
    {
        if (_closed || _exitPending) return;
        ShowWindow();
        if (_vm.IsBusy)
        {
            _exitPending = true;
            _vm.StopPreview();
            return;
        }
        _window.RequestStudioExit();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_exitPending && e.PropertyName == nameof(MainViewModel.IsBusy) && !_vm.IsBusy)
        {
            _exitPending = false;
            Dispatcher.UIThread.Post(RequestExit);
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_closed) return;
        _closed = true;
        _activationTimer.Stop();
        _shell.TrayVisibilityChanged -= OnTrayVisibilityChanged;
        _shell.ExitRequested -= RequestExit;
        _window.PropertyChanged -= OnWindowPropertyChanged;
        _window.Closed -= OnClosed;
        _vm.PropertyChanged -= OnModelChanged;
        _servicePanel.EndBackgroundMonitoring();
        Dispatcher.UIThread.Post(() => _desktop.Shutdown());
    }
}
