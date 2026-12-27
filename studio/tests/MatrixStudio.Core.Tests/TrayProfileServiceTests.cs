using MatrixStudio.Core;

namespace MatrixStudio.Core.Tests;

public sealed class TrayProfileServiceTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("matrix-tray-");
    private ConfigStore Config => new(Path.Combine(_temp.FullName, "config.toml"));
    private ProfileStore Profiles => new(Path.Combine(_temp.FullName, "studio-profiles.json"));
    private TrayProfileService Service => new(Config, Profiles);

    [Fact]
    public void SelectedPresetBecomesActiveAndPreservesUnknownSettings()
    {
        File.WriteAllText(Config.Path, "# local\ncolor = \"green\"\nunknown = 17\n");
        var preset = ProfileStore.BuiltIns.Single(p => p.Name == "Ice");
        var result = Service.Apply(Config.Load(), preset.Id, false);
        Assert.True(result.Saved.Changed);
        Assert.Equal(preset.Id, result.Profile.Id);
        Assert.Equal(preset.Settings, result.Saved.Snapshot.Settings);
        Assert.Contains("unknown = 17", File.ReadAllText(Config.Path));
        Assert.NotNull(result.Saved.BackupPath);
        Assert.False(File.Exists(Profiles.Path));
    }

    [Fact]
    public void ExistingDraftIsNeverOverwritten()
    {
        File.WriteAllText(Config.Path, "fps = 30\n");
        var before = Config.Load();
        Assert.Throws<InvalidOperationException>(() => Service.Apply(before, ProfileStore.BuiltIns[0].Id, true));
        Assert.Equal(before.OriginalText, File.ReadAllText(Config.Path));
        Assert.Single(Directory.GetFiles(_temp.FullName));
    }

    [Fact]
    public void SavedCustomProfileIsAppliedWithoutChangingProfileFile()
    {
        var created = Profiles.Create(Profiles.Load(), "Arbeitsplatz", MatrixSettings.Defaults with { Fps = 44, Depth = 3 });
        var custom = Assert.Single(created.CustomProfiles);
        string before = File.ReadAllText(Profiles.Path);
        var result = Service.Apply(Config.Load(), custom.Id, false);
        Assert.Equal(custom.Settings, result.Saved.Snapshot.Settings);
        Assert.Equal(before, File.ReadAllText(Profiles.Path));
    }

    [Fact]
    public void DeletedProfileDoesNotChangeConfiguration()
    {
        var created = Profiles.Create(Profiles.Load(), "Temporär", MatrixSettings.Defaults);
        var id = Assert.Single(created.CustomProfiles).Id;
        Profiles.Delete(created, id);
        Assert.Throws<InvalidOperationException>(() => Service.Apply(Config.Load(), id, false));
        Assert.False(File.Exists(Config.Path));
    }

    [Fact]
    public void ExternalConfigEditIsNotOverwritten()
    {
        File.WriteAllText(Config.Path, "fps = 30\n");
        var before = Config.Load();
        File.WriteAllText(Config.Path, "fps = 42\n");
        Assert.Throws<IOException>(() => Service.Apply(before, ProfileStore.BuiltIns[1].Id, false));
        Assert.Equal("fps = 42\n", File.ReadAllText(Config.Path));
    }

    [Fact]
    public void ReapplyingSameProfileDoesNotRewriteOrBackup()
    {
        var initial = Service.Apply(Config.Load(), ProfileStore.BuiltIns[0].Id, false);
        Assert.True(initial.Saved.Changed);
        var again = Service.Apply(initial.Saved.Snapshot, ProfileStore.BuiltIns[0].Id, false);
        Assert.False(again.Saved.Changed);
        Assert.Null(again.Saved.BackupPath);
    }

    [Fact]
    public void CorruptProfileFileStopsActivation()
    {
        File.WriteAllText(Profiles.Path, "not json");
        Assert.Throws<InvalidDataException>(() => Service.Apply(Config.Load(), ProfileStore.BuiltIns[0].Id, false));
        Assert.False(File.Exists(Config.Path));
    }

    public void Dispose() => _temp.Delete(true);
}
