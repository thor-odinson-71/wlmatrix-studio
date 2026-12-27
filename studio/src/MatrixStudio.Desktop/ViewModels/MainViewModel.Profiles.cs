using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MatrixStudio.Core;

namespace MatrixStudio.Desktop.ViewModels;

public sealed partial class MainViewModel
{
    private ProfileStore? _profileStore;
    private ProfileSnapshot? _profileSnapshot;

    [ObservableProperty] private IReadOnlyList<MatrixProfile> _profiles = ProfileStore.BuiltIns;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedProfile))]
    [NotifyPropertyChangedFor(nameof(CanModifyProfile))]
    private MatrixProfile? _selectedProfile;
    [ObservableProperty] private string _profileName = "";
    [ObservableProperty] private string _profileStatus = StudioText.T("Profile werden geladen …");

    public bool HasSelectedProfile => SelectedProfile is not null;
    public bool CanModifyProfile => _profileSnapshot is not null && SelectedProfile is { IsBuiltIn: false };
    public bool CanWriteProfiles => _profileSnapshot is not null;

    partial void OnSelectedProfileChanged(MatrixProfile? value) => ProfileName = value?.Name ?? "";

    private void InitializeProfiles()
    {
        _profileStore = new ProfileStore(Path.Combine(Path.GetDirectoryName(_store.Path)!, "studio-profiles.json"));
        ReloadProfiles();
    }

    private void PublishProfiles(ProfileSnapshot snapshot, Guid? selection)
    {
        _profileSnapshot = snapshot;
        Profiles = snapshot.AllProfiles;
        SelectedProfile = Profiles.FirstOrDefault(p => p.Id == selection);
        OnPropertyChanged(nameof(CanWriteProfiles));
        OnPropertyChanged(nameof(CanModifyProfile));
    }

    [RelayCommand]
    private void ReloadProfiles()
    {
        if (_profileStore is null || IsBusy) return;
        try
        {
            PublishProfiles(_profileStore.Load(), SelectedProfile?.Id);
            ProfileStatus = StudioText.T("Profile geladen. Die aktive Konfiguration bleibt unverändert.");
        }
        catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is ArgumentException)
        {
            _profileSnapshot = null;
            Profiles = ProfileStore.BuiltIns;
            SelectedProfile = null;
            OnPropertyChanged(nameof(CanWriteProfiles));
            OnPropertyChanged(nameof(CanModifyProfile));
            ProfileStatus = StudioText.T("Profile konnten nicht geladen werden: ") + ex.Message;
        }
    }

    public void LoadSelectedProfile(Guid id)
    {
        if (IsBusy || SelectedProfile is not { } profile || profile.Id != id) return;
        Display(profile.Settings);
        IsDirty = _snapshot is null || _snapshot.Settings != profile.Settings;
        StatusMessage = StudioText.F($"Profil „{profile.Name}“ als Entwurf übernommen. Noch nicht auf die aktive Konfiguration angewendet.");
        ProfileStatus = StudioText.T("Das Profil ist geladen. Mit Speichern wird der Entwurf zum aktiven Screensaver.");
    }

    private void ChangeProfiles(Func<ProfileStore, ProfileSnapshot, ProfileSnapshot> operation,
        Func<ProfileSnapshot, Guid?> selection, string message)
    {
        if (IsBusy || _profileStore is null || _profileSnapshot is null) return;
        try
        {
            var next = operation(_profileStore, _profileSnapshot);
            PublishProfiles(next, selection(next));
            ProfileStatus = message;
        }
        catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is ArgumentException)
        {
            ProfileStatus = StudioText.T("Profilaktion fehlgeschlagen: ") + ex.Message;
        }
    }

    [RelayCommand]
    private void CreateProfile()
    {
        if (HasValidationError) { ProfileStatus = StudioText.T("Bitte zuerst die Einstellungen korrigieren."); return; }
        ChangeProfiles((store, snapshot) => store.Create(snapshot, ProfileName, MakeSettings()),
            next => next.CustomProfiles[^1].Id, StudioText.T("Aktueller Entwurf als eigenes Profil gespeichert."));
    }

    [RelayCommand]
    private void DuplicateProfile()
    {
        if (SelectedProfile is not { } selected) return;
        ChangeProfiles((store, snapshot) => store.Duplicate(snapshot, selected.Id, ProfileName),
            next => next.CustomProfiles[^1].Id, StudioText.T("Profil dupliziert. Die Kopie enthält die Einstellungen des ausgewählten Profils."));
    }

    [RelayCommand]
    private void RenameProfile()
    {
        if (!CanModifyProfile || SelectedProfile is not { } selected) return;
        ChangeProfiles((store, snapshot) => store.Rename(snapshot, selected.Id, ProfileName),
            _ => selected.Id, StudioText.T("Profil umbenannt."));
    }

    [RelayCommand]
    private void UpdateProfile()
    {
        if (!CanModifyProfile || SelectedProfile is not { } selected) return;
        if (HasValidationError) { ProfileStatus = StudioText.T("Bitte zuerst die Einstellungen korrigieren."); return; }
        ChangeProfiles((store, snapshot) => store.Update(snapshot, selected.Id, MakeSettings()),
            _ => selected.Id, StudioText.T("Aktueller Entwurf in das ausgewählte Profil übernommen."));
    }

    public void DeleteSelectedProfile(Guid id)
    {
        if (!CanModifyProfile || SelectedProfile?.Id != id) return;
        ChangeProfiles((store, snapshot) => store.Delete(snapshot, id),
            _ => null, StudioText.T("Profil gelöscht. Die aktive Konfiguration bleibt unverändert."));
    }
}
