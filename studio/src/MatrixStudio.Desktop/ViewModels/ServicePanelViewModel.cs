using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MatrixStudio.Core;

namespace MatrixStudio.Desktop.ViewModels;

public sealed partial class ServicePanelViewModel(ScreensaverService service) : ObservableObject
{
    private CancellationTokenSource? _lifetime;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RuntimeText))]
    [NotifyPropertyChangedFor(nameof(AutostartText))]
    [NotifyPropertyChangedFor(nameof(StatusBrush))]
    [NotifyPropertyChangedFor(nameof(CanStart))]
    [NotifyPropertyChangedFor(nameof(CanStop))]
    [NotifyPropertyChangedFor(nameof(CanRestart))]
    [NotifyPropertyChangedFor(nameof(CanToggleAutostart))]
    [NotifyPropertyChangedFor(nameof(AutostartButtonText))]
    private ScreensaverServiceStatus _status = ScreensaverServiceStatus.Unknown;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStart))]
    [NotifyPropertyChangedFor(nameof(CanStop))]
    [NotifyPropertyChangedFor(nameof(CanRestart))]
    [NotifyPropertyChangedFor(nameof(CanToggleAutostart))]
    [NotifyPropertyChangedFor(nameof(CanRefresh))]
    private bool _isBusy;

    [ObservableProperty] private string _statusMessage = StudioText.T("Dienststatus wird ermittelt …");
    [ObservableProperty] private string _actionMessage = "";

    public string RuntimeText => Status.IsMissing ? StudioText.T("Nicht installiert") : Status.IsMasked ? StudioText.T("Maskiert")
        : Status.LoadState != "loaded" ? StudioText.T("Nicht verfügbar")
        : Status.ActiveState switch
        {
            "active" => StudioText.T("Aktiv"),
            "inactive" => StudioText.T("Gestoppt"),
            "failed" => StudioText.T("Fehler"),
            "activating" => StudioText.T("Wird gestartet"),
            "deactivating" => StudioText.T("Wird gestoppt"),
            "reloading" => StudioText.T("Wird neu geladen"),
            _ => StudioText.T("Unbekannt: ") + Status.ActiveState
        };
    public string AutostartText => Status.UnitFileState switch
    {
        "enabled" => StudioText.T("Aktiviert"),
        "disabled" => StudioText.T("Deaktiviert"),
        "enabled-runtime" => StudioText.T("Nur diese Sitzung"),
        "masked" or "masked-runtime" => StudioText.T("Maskiert"),
        "" => StudioText.T("Unbekannt"),
        _ => Status.UnitFileState
    };
    public IBrush StatusBrush => new SolidColorBrush(Color.Parse(
        Status.IsUsable && Status.ActiveState == "active" ? "#78EDAB"
        : Status.IsMissing || Status.IsMasked || Status.ActiveState == "failed" ? "#FFA69A"
        : "#E8C06F"));
    public bool CanStart => !IsBusy && Status.CanStart;
    public bool CanStop => !IsBusy && Status.CanStop;
    public bool CanRestart => !IsBusy && Status.CanRestart;
    public bool CanToggleAutostart => !IsBusy && (Status.CanEnableAutostart || Status.CanDisableAutostart);
    public bool CanRefresh => !IsBusy;
    public string AutostartButtonText => Status.CanDisableAutostart ? StudioText.T("Autostart deaktivieren") : StudioText.T("Autostart aktivieren");

    public void Attach()
    {
        if (_lifetime is not null) return;
        _lifetime = new CancellationTokenSource();
    }

    public void Detach()
    {
        var lifetime = _lifetime;
        _lifetime = null;
        if (lifetime is null) return;
        lifetime.Cancel();
        lifetime.Dispose();
    }

    // All callers run on the Avalonia UI thread, so this gate serialises
    // periodic polling with explicitly requested operations.
    [RelayCommand]
    public Task RefreshAsync() => RunAsync(null);

    [RelayCommand]
    private Task StartAsync() => CanStart ? RunAsync(ScreensaverServiceAction.Start) : Task.CompletedTask;

    [RelayCommand]
    private Task StopAsync() => CanStop ? RunAsync(ScreensaverServiceAction.Stop) : Task.CompletedTask;

    [RelayCommand]
    private Task RestartAsync() => CanRestart ? RunAsync(ScreensaverServiceAction.Restart) : Task.CompletedTask;

    [RelayCommand]
    private Task ToggleAutostartAsync() => CanToggleAutostart
        ? RunAsync(Status.CanDisableAutostart
            ? ScreensaverServiceAction.DisableAutostart
            : ScreensaverServiceAction.EnableAutostart)
        : Task.CompletedTask;

    private async Task RunAsync(ScreensaverServiceAction? action)
    {
        if (IsBusy || _lifetime is null) return;
        if (!StudioPaths.SupportsLinuxIdleService)
        {
            Status = ScreensaverServiceStatus.Unknown;
            StatusMessage = StudioText.T("Dienstverwaltung ist nur für Linux mit systemd verfügbar.");
            return;
        }
        var token = _lifetime.Token;
        IsBusy = true;
        try
        {
            if (action is { } requested)
            {
                ActionMessage = StudioText.T("Dienstauftrag wird ausgeführt …");
                try
                {
                    // Re-read before mutating, because systemctl can also be used outside Studio.
                    var current = await service.GetStatusAsync(token);
                    token.ThrowIfCancellationRequested();
                    Status = current;
                    bool allowed = requested switch
                    {
                        ScreensaverServiceAction.Start => current.CanStart,
                        ScreensaverServiceAction.Stop => current.CanStop,
                        ScreensaverServiceAction.Restart => current.CanRestart,
                        ScreensaverServiceAction.EnableAutostart => current.CanEnableAutostart,
                        ScreensaverServiceAction.DisableAutostart => current.CanDisableAutostart,
                        _ => false
                    };
                    if (!allowed)
                        ActionMessage = StudioText.T("Dienststatus hat sich geändert. Kein Auftrag ausgeführt.");
                    else
                    {
                        await service.ExecuteAsync(requested, token);
                        token.ThrowIfCancellationRequested();
                        ActionMessage = StudioText.T("Dienstauftrag erfolgreich ausgeführt.");
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    ActionMessage = StudioText.T("Dienstauftrag fehlgeschlagen: ") + ex.Message;
                }
            }

            var status = await service.GetStatusAsync(token);
            token.ThrowIfCancellationRequested();
            Status = status;
            StatusMessage = status.IsMissing ? StudioText.T("wl-screensaver.service wurde nicht gefunden. Es wurde nichts installiert.")
                : status.IsMasked ? StudioText.T("Der Dienst ist maskiert. Studio hebt die Maskierung nicht automatisch auf.")
                : status.IsUsable ? (status.ActiveState == "failed"
                    ? StudioText.T("Dienstfehler: ") + (string.IsNullOrEmpty(status.Result) ? StudioText.T("unbekannt") : status.Result)
                    : StudioText.T("Laufzeitstatus und Autostart werden unabhängig voneinander gesteuert."))
                : StudioText.T("Dienst kann nicht verwaltet werden: ") + status.LoadState;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Status = ScreensaverServiceStatus.Unknown;
            StatusMessage = StudioText.T("Dienststatus nicht verfügbar: ") + ex.Message;
        }
        finally { IsBusy = false; }
    }
}
