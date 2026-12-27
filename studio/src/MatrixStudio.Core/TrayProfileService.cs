namespace MatrixStudio.Core;

/// <summary>Tray selection applies the saved profile to the active configuration.
/// Explicit selection is not allowed to overwrite an unsaved editor draft.</summary>
public sealed record TrayProfileResult(ConfigSaveResult Saved, ProfileSnapshot Profiles, MatrixProfile Profile);

public sealed class TrayProfileService(ConfigStore config, ProfileStore profiles)
{
    public TrayProfileResult Apply(ConfigSnapshot expected, Guid profileId, bool hasUnsavedDraft)
    {
        if (hasUnsavedDraft)
            throw new InvalidOperationException(StudioText.T("Bitte den offenen Entwurf zuerst speichern oder verwerfen."));
        // Re-read the profiles, not a stale menu item.
        var loaded = profiles.Load();
        var profile = loaded.AllProfiles.SingleOrDefault(p => p.Id == profileId)
            ?? throw new InvalidOperationException(StudioText.T("Das Profil existiert nicht mehr. Bitte Profile neu laden."));
        return new(config.Save(expected, profile.Settings), loaded, profile);
    }
}
