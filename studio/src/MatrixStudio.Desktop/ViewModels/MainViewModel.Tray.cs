using CommunityToolkit.Mvvm.Input;
using MatrixStudio.Core;

namespace MatrixStudio.Desktop.ViewModels;

public sealed partial class MainViewModel
{
    public bool CanApplyTrayProfile => !IsBusy && !IsDirty && !_shuttingDown && _snapshot is not null && _profileStore is not null;
    public bool IsActiveTrayProfile(MatrixProfile profile) => _snapshot is { OriginalText: not null } snapshot && snapshot.Settings == profile.Settings;

    public bool ApplyTrayProfile(Guid id)
    {
        if (!CanApplyTrayProfile || _snapshot is null || _profileStore is null) return false;
        try
        {
            var applied = new TrayProfileService(_store, _profileStore).Apply(_snapshot, id, IsDirty);
            var saved = applied.Saved;
            _snapshot = saved.Snapshot;
            Display(_snapshot.Settings);
            LoadWarnings = string.Join("\n", _snapshot.Warnings);
            IsDirty = false;
            StatusMessage = saved.Changed
                ? StudioText.T("Profil aktiviert. Die Einstellungen gelten beim nächsten Start des Screensavers.")
                : StudioText.T("Dieses Profil entspricht bereits der aktiven Konfiguration.");
            PublishProfiles(applied.Profiles, id);
            ProfileStatus = StudioText.T("Aktive Konfiguration über das Tray-Menü ausgewählt.");
            return true;
        }
        catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ArgumentException)
        {
            StatusMessage = StudioText.T("Profilwechsel fehlgeschlagen: ") + ex.Message;
            return false;
        }
    }

    [RelayCommand]
    private async Task StartActiveScreensaverAsync(CancellationToken cancellationToken)
    {
        if (!ImmediateScreensaverService.IsSupported || IsBusy || _shuttingDown) return;
        try
        {
            IsBusy = true;
            await PauseLivePreviewAsync();
            cancellationToken.ThrowIfCancellationRequested();
            PreviewOutput = "";
            StatusMessage = StudioText.T("Aktiver Screensaver wird gestartet (gespeicherte Konfiguration).");
            var result = await new ImmediateScreensaverService().RunAsync(_store.Path, cancellationToken);
            PreviewOutput = result.Output;
            StatusMessage = result.Cancelled ? StudioText.T("Screensaver beendet.")
                : result.ExitCode == ImmediateScreensaverService.AlreadyRunningExitCode ? StudioText.T("Der Screensaver läuft bereits.")
                : result.ExitCode == 0 ? StudioText.T("Screensaver beendet. Gespeicherte Konfiguration blieb unverändert.")
                : StudioText.F($"Screensaver mit Fehlercode {result.ExitCode} beendet. Details siehe Ausgabe.");
        }
        catch (OperationCanceledException) { StatusMessage = StudioText.T("Screensaver abgebrochen."); }
        catch (Exception ex) { StatusMessage = StudioText.T("Screensaver konnte nicht gestartet werden: ") + ex.Message; }
        finally { IsBusy = false; ScheduleLivePreview(); }
    }
}
