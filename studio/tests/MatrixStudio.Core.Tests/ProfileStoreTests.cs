using MatrixStudio.Core;

namespace MatrixStudio.Core.Tests;

public sealed class ProfileStoreTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("matrix-profile-test-");
    private string ProfilePath => Path.Combine(_temp.FullName, "studio-profiles.json");
    private ProfileStore Store => new(ProfilePath);

    [Fact]
    public void MissingFileProvidesFourValidReadOnlyPresets()
    {
        var snapshot = Store.Load();
        Assert.Null(snapshot.OriginalText);
        Assert.Empty(snapshot.CustomProfiles);
        Assert.Equal(4, snapshot.AllProfiles.Count);
        Assert.All(snapshot.AllProfiles, p => { Assert.True(p.IsBuiltIn); p.Settings.Validate(); });
        Assert.False(File.Exists(ProfilePath));
    }

    [Fact]
    public void FullProfileRoundTripsWithoutTouchingActiveConfig()
    {
        string config = Path.Combine(_temp.FullName, "config.toml");
        File.WriteAllText(config, "fps = 30\n");
        var settings = MatrixSettings.Defaults with
        {
            Fps = 45, IdleSeconds = 122.5m, Monitors = "active", FontSize = 21,
            SpeedMin = 3.5m, SpeedMax = 8, Color = "#FF00FF/#AA00BB", Charset = "01",
            Depth = 3, Glow = true, FontPath = "/tmp/my font.ttf", MaskPath = "/tmp/my image.png",
            MaskText = "Grüße 世界", MaskIntensity = .55m, MaskContrast = .6m
        };
        var snapshot = Store.Create(Store.Load(), "  Mein Profil  ", settings);
        var persisted = Assert.Single(Store.Load().CustomProfiles);
        Assert.Equal("Mein Profil", persisted.Name);
        Assert.Equal(settings, persisted.Settings);
        Assert.Equal(Assert.Single(snapshot.CustomProfiles).Id, persisted.Id);
        Assert.Equal("fps = 30\n", File.ReadAllText(config));
    }

    [Fact]
    public void DuplicatePresetCreatesEditableIndependentCopy()
    {
        var initial = Store.Load();
        var preset = initial.AllProfiles[1];
        var snapshot = Store.Duplicate(initial, preset.Id, "Meine Kopie");
        var copy = Assert.Single(snapshot.CustomProfiles);
        Assert.NotEqual(preset.Id, copy.Id);
        Assert.False(copy.IsBuiltIn);
        Assert.Equal(preset.Settings, copy.Settings);
        var changed = Store.Update(snapshot, copy.Id, copy.Settings with { Fps = 60 });
        Assert.Equal(60, Assert.Single(changed.CustomProfiles).Settings.Fps);
        Assert.Equal(preset.Settings, changed.AllProfiles.Single(p => p.Id == preset.Id).Settings);
    }

    [Fact]
    public void OwnProfileCanBeRenamedUpdatedAndDeleted()
    {
        var snapshot = Store.Create(Store.Load(), "Eins", MatrixSettings.Defaults);
        var id = Assert.Single(snapshot.CustomProfiles).Id;
        snapshot = Store.Rename(snapshot, id, "Zwei");
        Assert.Equal("Zwei", Assert.Single(snapshot.CustomProfiles).Name);
        snapshot = Store.Update(snapshot, id, MatrixSettings.Defaults with { Color = "ice" });
        Assert.Equal("ice", Assert.Single(snapshot.CustomProfiles).Settings.Color);
        snapshot = Store.Delete(snapshot, id);
        Assert.Empty(snapshot.CustomProfiles);
        Assert.Empty(Store.Load().CustomProfiles);
    }

    [Fact]
    public void CannotMutateBuiltInProfiles()
    {
        var initial = Store.Load();
        var id = initial.AllProfiles[0].Id;
        Assert.Throws<ArgumentException>(() => Store.Delete(initial, id));
        Assert.Throws<ArgumentException>(() => Store.Rename(initial, id, "Anders"));
        Assert.Throws<ArgumentException>(() => Store.Update(initial, id, MatrixSettings.Defaults));
        Assert.False(File.Exists(ProfilePath));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("Classic")]
    [InlineData("neo")]
    [InlineData("Zeile\nName")]
    public void RejectsInvalidOrReservedNames(string name)
    {
        Assert.Throws<ArgumentException>(() => Store.Create(Store.Load(), name, MatrixSettings.Defaults));
        Assert.False(File.Exists(ProfilePath));
    }

    [Fact]
    public void DuplicateNamesAreCaseInsensitive()
    {
        var snapshot = Store.Create(Store.Load(), "Mein Profil", MatrixSettings.Defaults);
        Assert.Throws<ArgumentException>(() => Store.Create(snapshot, "MEIN PROFIL", MatrixSettings.Defaults));
        Assert.Single(Store.Load().CustomProfiles);
    }

    [Fact]
    public void RejectsInvalidSettingsBeforeWriting()
    {
        Assert.Throws<ArgumentException>(() => Store.Create(Store.Load(), "Test", MatrixSettings.Defaults with { Fps = 0 }));
        Assert.False(File.Exists(ProfilePath));
    }

    [Fact]
    public void StaleSnapshotDoesNotOverwriteNewProfile()
    {
        var older = Store.Load();
        Store.Create(older, "Erstes", MatrixSettings.Defaults);
        Assert.Throws<IOException>(() => Store.Create(older, "Zweites", MatrixSettings.Defaults));
        Assert.Equal("Erstes", Assert.Single(Store.Load().CustomProfiles).Name);
    }

    [Theory]
    [InlineData("{broken")]
    [InlineData("{\"SchemaVersion\":2,\"Profiles\":[]}")]
    [InlineData("{\"SchemaVersion\":1,\"Profiles\":null}")]
    public void CorruptOrUnknownFileIsNotReplaced(string content)
    {
        File.WriteAllText(ProfilePath, content);
        Assert.Throws<InvalidDataException>(() => Store.Load());
        Assert.Equal(content, File.ReadAllText(ProfilePath));
    }

    [Fact]
    public void NoTemporaryFilesAfterMutation()
    {
        Store.Create(Store.Load(), "Test", MatrixSettings.Defaults);
        Assert.DoesNotContain(Directory.GetFiles(_temp.FullName), p => p.EndsWith(".tmp"));
    }

    public void Dispose() => _temp.Delete(true);
}
