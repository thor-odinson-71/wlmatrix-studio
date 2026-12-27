using MatrixStudio.Core;

namespace MatrixStudio.Core.Tests;

public sealed class StudioPreferencesTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("studio-prefs-");
    private StudioPreferencesStore Store => new(Path.Combine(_temp.FullName, "studio-settings.json"));

    [Fact]
    public void MissingSettingsDefaultToVisibleTrayWithoutCreatingFile()
    {
        var snapshot = Store.Load();
        Assert.True(snapshot.Preferences.TrayEnabled);
        Assert.False(File.Exists(Store.Path));
    }

    [Fact]
    public void TraySettingPersistsAcrossReloads()
    {
        var first = Store.Save(Store.Load(), new(false));
        Assert.False(Store.Load().Preferences.TrayEnabled);
        Store.Save(first, new(true));
        Assert.True(Store.Load().Preferences.TrayEnabled);
    }

    [Fact]
    public void ConcurrentEditDoesNotGetOverwritten()
    {
        var before = Store.Load();
        Store.Save(before, new(false));
        Assert.Throws<IOException>(() => Store.Save(before, new(true)));
        Assert.False(Store.Load().Preferences.TrayEnabled);
    }

    [Theory]
    [InlineData("invalid")]
    [InlineData("{\"Schema\":2,\"TrayEnabled\":true}")]
    [InlineData("{\"Schema\":1}")]
    public void InvalidPreferencesAreNotSilentlyReplaced(string content)
    {
        File.WriteAllText(Store.Path, content);
        Assert.Throws<InvalidDataException>(() => Store.Load());
        Assert.Equal(content, File.ReadAllText(Store.Path));
    }

    [Fact]
    public void StudioPreferencesAreSeparateFromRendererConfig()
    {
        var config = Path.Combine(_temp.FullName, "config.toml");
        File.WriteAllText(config, "fps = 30\n");
        Store.Save(Store.Load(), new(false));
        Assert.Equal("fps = 30\n", File.ReadAllText(config));
    }

    public void Dispose() => _temp.Delete(true);
}
