using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using MatrixStudio.Core;
using MatrixStudio.Desktop.ViewModels;
using MatrixStudio.Desktop.Views;

namespace MatrixStudio.Desktop.Integration;

/// <summary>Native tray menu sharing the window's existing service view model.
/// Visibility and application lifetime are controlled by StudioHost.</summary>
internal sealed class StudioTray
{
    private readonly MainWindow _window;
    private readonly MainViewModel _vm;
    private readonly ServicePanelViewModel _service;
    private readonly StudioShellViewModel _shell;
    private readonly Action _showWindow;
    private readonly NativeMenuItem _studioAutostart;
    private readonly NativeMenuItem _hideTray;
    private readonly TrayIcon _icon;
    private readonly NativeMenuItem _status = new(StudioText.T("Dienststatus")) { IsEnabled = false };
    private readonly NativeMenuItem _startNow;
    private readonly NativeMenuItem _startService;
    private readonly NativeMenuItem _stopService;
    private readonly NativeMenuItem _restartService;
    private readonly NativeMenuItem _autostart;
    private readonly NativeMenuItem _profiles = new(StudioText.T("Profil aktivieren"));
    private readonly NativeMenu _profileMenu = new();
    private readonly NativeMenuItem _profileHint = new(StudioText.T("Aktive Konfiguration auswählen")) { IsEnabled = false };
    private readonly List<(MatrixProfile Profile, NativeMenuItem Item)> _profileItems = [];
    private bool _disposed;

    private StudioTray(MainWindow window, MainViewModel vm, ServicePanelViewModel service,
        StudioShellViewModel shell, Action showWindow, Action requestExit)
    {
        _window = window;
        _vm = vm;
        _service = service;
        _shell = shell;
        _showWindow = showWindow;
        _studioAutostart = Item(StudioText.T("Studio-Autostart aktivieren"), () =>
        {
            if (!_shell.CanChangeAutostart) return;
            bool desired = !_shell.AutostartEnabled;
            _shell.AutostartEnabled = desired;
            if (_shell.AutostartEnabled != desired) ShowWindow();
        });
        _hideTray = Item(StudioText.T("Tray-Symbol ausblenden"), () => { if (_shell.CanChangeTray) _shell.TrayEnabled = false; });
        _startNow = Item(StudioText.T("Jetzt starten"), () => { if (_vm.CanEdit) _vm.StartActiveScreensaverCommand.Execute(null); });
        _startService = Item(StudioText.T("Dienst starten"), () => { if (_vm.CanEdit && _service.CanStart) _service.StartCommand.Execute(null); });
        _stopService = Item(StudioText.T("Dienst stoppen"), () => { if (_vm.CanEdit && _service.CanStop) _service.StopCommand.Execute(null); });
        _restartService = Item(StudioText.T("Dienst neu starten"), () => { if (_vm.CanEdit && _service.CanRestart) _service.RestartCommand.Execute(null); });
        _autostart = Item(StudioText.T("Autostart aktivieren"), () => { if (_vm.CanEdit && _service.CanToggleAutostart) _service.ToggleAutostartCommand.Execute(null); });
        _profiles.Menu = _profileMenu;
        var menu = new NativeMenu();
        menu.Items.Add(_status);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(_startNow);
        if (StudioPaths.SupportsLinuxIdleService)
        {
            menu.Items.Add(_startService);
            menu.Items.Add(_stopService);
            menu.Items.Add(_restartService);
            menu.Items.Add(_autostart);
        }
        else if (OperatingSystem.IsWindows())
            menu.Items.Add(Item(StudioText.T("Windows-Einstellungen öffnen"), WindowsScreensaver.OpenSettings));
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(_profiles);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(_studioAutostart);
        menu.Items.Add(_hideTray);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(Item(StudioText.T("Matrix Studio öffnen"), ShowWindow));
        menu.Items.Add(Item(StudioText.T("Studio beenden"), requestExit));
        _icon = new TrayIcon
        {
            Icon = StudioTrayIcon.Create(),
            ToolTipText = "Matrix Screensaver Studio",
            Menu = menu,
            Command = new RelayCommand(ShowWindow),
            IsVisible = shell.TrayEnabled
        };
        RebuildProfiles();
        RefreshMenu();
    }

    public static StudioTray? Attach(Application app, MainWindow window, MainViewModel vm,
        StudioShellViewModel shell, Action showWindow, Action requestExit)
    {
        if (!StudioPaths.SupportsInstanceGate) return null;
        StudioTray? tray = null;
        try
        {
            var panel = window.FindControl<ServicePanel>("ScreensaverServicePanel")
                ?? throw new InvalidOperationException(StudioText.T("Das Dienstpanel wurde nicht gefunden."));
            tray = new StudioTray(window, vm, panel.ViewModel, shell, showWindow, requestExit);
            TrayIcon.SetIcons(app, new TrayIcons { tray._icon });
            vm.PropertyChanged += tray.OnChanged;
            panel.ViewModel.PropertyChanged += tray.OnChanged;
            shell.PropertyChanged += tray.OnChanged;
            window.Closed += tray.OnClosed;
            return tray;
        }
        catch (Exception ex)
        {
            tray?.Dispose();
            vm.ReportFilePickerError(StudioText.T("Tray-Symbol nicht verfügbar: ") + ex.Message);
            return null;
        }
    }

    private NativeMenuItem Item(string title, Action action)
    {
        var item = new NativeMenuItem(title);
        item.Click += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (_disposed || !item.IsEnabled) return;
            try { action(); }
            catch (Exception ex)
            {
                _vm.ReportFilePickerError(StudioText.T("Tray-Aktion fehlgeschlagen: ") + ex.Message);
                ShowWindow();
            }
        });
        return item;
    }

    private void RebuildProfiles()
    {
        _profileMenu.Items.Clear();
        _profileItems.Clear();
        _profileMenu.Items.Add(_profileHint);
        _profileMenu.Items.Add(new NativeMenuItemSeparator());
        foreach (var profile in _vm.Profiles)
        {
            Guid id = profile.Id;
            var item = Item(profile.Name, () =>
            {
                if (!_vm.CanApplyTrayProfile) return;
                if (!_vm.ApplyTrayProfile(id)) ShowWindow();
            });
            _profileItems.Add((profile, item));
            _profileMenu.Items.Add(item);
        }
    }

    private void RefreshMenu()
    {
        if (_disposed) return;
        _status.Header = StudioPaths.SupportsLinuxIdleService
            ? StudioText.T("Dienst: ") + _service.RuntimeText + StudioText.T(" · Autostart: ") + _service.AutostartText
            : StudioText.T("Windows-Bildschirmschoner");
        bool editable = _vm.CanEdit;
        _startNow.IsEnabled = editable;
        _startService.IsEnabled = editable && _service.CanStart;
        _stopService.IsEnabled = editable && _service.CanStop;
        _restartService.IsEnabled = editable && _service.CanRestart;
        _autostart.Header = StudioText.T("Dienst: ") + _service.AutostartButtonText;
        _studioAutostart.Header = _shell.AutostartEnabled ? StudioText.T("Studio-Autostart deaktivieren") : StudioText.T("Studio-Autostart aktivieren");
        _studioAutostart.IsEnabled = _shell.CanChangeAutostart;
        _hideTray.IsEnabled = _shell.CanChangeTray;
        _autostart.IsEnabled = editable && _service.CanToggleAutostart;
        _profileHint.Header = _vm.IsDirty ? StudioText.T("Entwurf zuerst speichern oder verwerfen")
            : !_vm.CanApplyTrayProfile ? StudioText.T("Profilwechsel derzeit nicht verfügbar") : StudioText.T("Auswahl gilt ab dem nächsten Start");
        foreach (var (profile, item) in _profileItems)
        {
            item.Header = (_vm.IsActiveTrayProfile(profile) ? "✓ " : "") + profile.Name;
            item.IsEnabled = _vm.CanApplyTrayProfile;
        }
        _icon.ToolTipText = StudioPaths.SupportsLinuxIdleService
            ? "Matrix Screensaver · " + _service.RuntimeText : "Matrix Screensaver Studio";
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_disposed) return;
        // The models exclusively publish UI-thread changes.
        if (ReferenceEquals(sender, _vm) && e.PropertyName == nameof(MainViewModel.Profiles))
            RebuildProfiles();
        RefreshMenu();
    }

    private void ShowWindow()
    {
        if (_disposed) return;
        _showWindow();
    }

    public void SetVisibility(bool enabled)
    {
        if (!_disposed) _icon.IsVisible = enabled;
    }

    private void OnClosed(object? sender, EventArgs e) => Dispose();

    private void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _vm.PropertyChanged -= OnChanged;
        _service.PropertyChanged -= OnChanged;
        _shell.PropertyChanged -= OnChanged;
        _window.Closed -= OnClosed;
        _icon.Dispose();
    }
}
