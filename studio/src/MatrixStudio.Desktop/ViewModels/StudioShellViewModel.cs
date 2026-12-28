using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MatrixStudio.Core;

namespace MatrixStudio.Desktop.ViewModels;

public sealed partial class StudioShellViewModel : ObservableObject
{
    private readonly StudioPreferencesStore _preferences;
    private readonly IStudioAutostartStore? _autostart;
    private StudioPreferencesSnapshot? _snapshot;
    private bool _trayEnabled = true;
    private bool _autostartEnabled;
    private bool _autostartKnown;
    private bool _trayAvailable;

    [ObservableProperty] private string _message = "";
    public event Action<bool>? TrayVisibilityChanged;
    public event Action? ExitRequested;

    public StudioShellViewModel(StudioPreferencesStore preferences, IStudioAutostartStore? autostart)
    {
        _preferences = preferences;
        _autostart = autostart;
        try
        {
            _snapshot = _preferences.Load();
            _trayEnabled = _snapshot.Preferences.TrayEnabled;
        }
        catch (Exception ex) { Message = StudioText.T("Studio-Einstellungen konnten nicht gelesen werden: ") + ex.Message; }
        RefreshAutostart();
    }

    public IReadOnlyList<StudioLanguageOption> LanguageOptions => StudioText.Languages;
    public bool CanChangeLanguage => _snapshot is not null;
    public StudioLanguageOption? SelectedLanguage
    {
        get => StudioText.Languages.First(x => x.Code == (_snapshot?.Preferences.Language ?? StudioText.Language));
        set
        {
            if (value is null || _snapshot is null || !StudioText.IsSupported(value.Code) ||
                value.Code == (_snapshot.Preferences.Language ?? StudioText.Language)) return;
            try
            {
                _snapshot = _preferences.Save(_snapshot, _snapshot.Preferences with { Language = value.Code });
                OnPropertyChanged(nameof(SelectedLanguage));
                Message = StudioText.T("Sprache gespeichert. Bitte Studio vollständig beenden und neu starten.");
            }
            catch (Exception ex)
            {
                Message = StudioText.T("Sprache konnte nicht gespeichert werden: ") + ex.Message;
                OnPropertyChanged(nameof(SelectedLanguage));
            }
        }
    }

    public bool SupportsWindowsScreensaver => WindowsScreensaver.IsSupported;
    public bool CanSelectWindowsScreensaver => WindowsScreensaver.PackagedSaverExists;
    public bool CanChangeTray => _trayAvailable && _snapshot is not null;
    public bool SupportsStudioAutostart => _autostart is not null;
    public bool CanChangeAutostart => _autostart is not null && _autostartKnown
        && (_autostart.LauncherExists || _autostartEnabled);
    public string TrayStatus => !_trayAvailable ? StudioText.T("Tray nicht verfügbar – Studio bleibt ein Fensterprogramm.")
        : _trayEnabled ? StudioText.T("Schließen oder Minimieren legt Studio ins Tray.")
        : StudioText.T("Tray ausgeblendet. Schließen beendet Studio.");
    public string AutostartStatus => _autostart is null ? "" : !_autostartKnown ? StudioText.T("Autostart konnte nicht ermittelt werden.")
        : !_autostart.LauncherExists ? StudioText.T("Eigenständigen Studio-Launcher zuerst installieren.")
        : _autostartEnabled ? (SupportsWindowsScreensaver
            ? (_trayEnabled && _trayAvailable ? StudioText.T("Windows-Autostarteintrag vorhanden (Tray-Start).")
                : StudioText.T("Windows-Autostarteintrag vorhanden (Fensterstart)."))
                + " " + StudioText.T("Windows kann den Autostarteintrag separat deaktivieren.")
            : (_trayEnabled && _trayAvailable ? StudioText.T("Studio startet bei der Anmeldung im Tray.")
                : StudioText.T("Studio startet bei der Anmeldung als Fenster.")))
        : SupportsWindowsScreensaver ? StudioText.T("Studio startet nicht automatisch. Der Windows-Bildschirmschoner ist davon unabhängig.")
        : StudioText.T("Studio startet nicht automatisch. Der Idle-Dienst ist davon unabhängig.");

    public bool TrayEnabled
    {
        get => _trayEnabled;
        set
        {
            if (_trayEnabled == value || !CanChangeTray || _snapshot is null) return;
            try
            {
                _snapshot = _preferences.Save(_snapshot, _snapshot.Preferences with { TrayEnabled = value });
                _trayEnabled = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TrayStatus));
                OnPropertyChanged(nameof(AutostartStatus));
                Message = value ? StudioText.T("Tray-Symbol aktiviert.") : StudioText.T("Tray-Symbol ausgeblendet.");
                TrayVisibilityChanged?.Invoke(value);
            }
            catch (Exception ex)
            {
                Message = StudioText.T("Tray-Einstellung fehlgeschlagen: ") + ex.Message;
                OnPropertyChanged(nameof(TrayEnabled));
            }
        }
    }

    public bool AutostartEnabled
    {
        get => _autostartEnabled;
        set
        {
            if (_autostart is null || _autostartEnabled == value || !CanChangeAutostart) return;
            try
            {
                _autostart.SetEnabled(value);
                _autostartEnabled = _autostart.IsEnabled();
                Message = SupportsWindowsScreensaver
                    ? (value ? StudioText.T("Windows-Autostarteintrag angelegt.") : StudioText.T("Windows-Autostarteintrag entfernt."))
                    : (value ? StudioText.T("Studio-Autostart aktiviert.") : StudioText.T("Studio-Autostart deaktiviert."));
            }
            catch (Exception ex) { Message = StudioText.T("Studio-Autostart fehlgeschlagen: ") + ex.Message; }
            NotifyAutostart();
        }
    }

    public void SetTrayAvailable(bool available)
    {
        _trayAvailable = available;
        OnPropertyChanged(nameof(CanChangeTray));
        OnPropertyChanged(nameof(TrayStatus));
        OnPropertyChanged(nameof(AutostartStatus));
    }

    public void RefreshAutostart()
    {
        if (_autostart is null) return;
        try { _autostartEnabled = _autostart.IsEnabled(); _autostartKnown = true; }
        catch (Exception ex) { _autostartKnown = false; Message = StudioText.T("Autostart: ") + ex.Message; }
        NotifyAutostart();
    }

    private void NotifyAutostart()
    {
        OnPropertyChanged(nameof(AutostartEnabled));
        OnPropertyChanged(nameof(CanChangeAutostart));
        OnPropertyChanged(nameof(AutostartStatus));
    }

    [RelayCommand]
    private void OpenWindowsScreensaverSettings()
    {
        try { WindowsScreensaver.OpenSettings(); }
        catch (Exception ex) { Message = StudioText.T("Windows-Bildschirmschonereinstellungen: ") + ex.Message; }
    }

    [RelayCommand]
    private void SelectWindowsScreensaver()
    {
        try { WindowsScreensaver.SelectPackagedSaver(); }
        catch (Exception ex) { Message = StudioText.T("Windows-Bildschirmschonereinstellungen: ") + ex.Message; }
    }

    [RelayCommand]
    private void Exit() => ExitRequested?.Invoke();
}
