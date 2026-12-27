using MatrixStudio.Core;

namespace MatrixStudio.Core.Tests;

public sealed class StudioAutostartTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("studio-auto-");
    private StudioAutostartStore Store => new(Path.Combine(_temp.FullName, "autostart", "matrix-studio.desktop"),
        Path.Combine(_temp.FullName, "bin", "matrix studio"));

    private void InstallFakeLauncher()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Store.Launcher)!);
        File.WriteAllText(Store.Launcher, "fake launcher");
    }

    [Fact]
    public void NoFileMeansAutostartDisabled() => Assert.False(Store.IsEnabled());

    [Fact]
    public void CannotEnableWithoutInstalledLauncher()
    {
        Assert.Throws<FileNotFoundException>(() => Store.SetEnabled(true));
        Assert.False(File.Exists(Store.Path));
    }

    [Fact]
    public void ExplicitEnableDisableOnlyControlsStudioEntry()
    {
        InstallFakeLauncher();
        var daemon = Path.Combine(_temp.FullName, "wl-screensaver.service");
        File.WriteAllText(daemon, "original unit");
        Store.SetEnabled(true);
        Assert.True(Store.IsEnabled());
        Assert.Contains(" --background", File.ReadAllText(Store.Path));
        Store.SetEnabled(false);
        Assert.False(Store.IsEnabled());
        Assert.Equal("original unit", File.ReadAllText(daemon));
        Assert.True(File.Exists(Store.Launcher));
    }

    [Fact]
    public void LauncherWithSpacesIsQuotedAsOneDesktopArgument()
    {
        string text = StudioAutostartStore.Render(Store.Launcher);
        Assert.Contains($"Exec=\"{Store.Launcher}\" --background", text);
        Assert.Contains(StudioAutostartStore.Marker, text);
    }

    [Theory]
    [InlineData("/tmp/bad%u")]
    [InlineData("/tmp/bad\nlaunch")]
    [InlineData("/tmp/bad\"launch")]
    [InlineData("/tmp/bad$launch")]
    public void ReservedExecCharactersAreRejected(string path)
    {
        Assert.Throws<ArgumentException>(() => StudioAutostartStore.Render(path));
    }

    [Fact]
    public void ForeignAutostartEntryIsPreserved()
    {
        InstallFakeLauncher();
        Directory.CreateDirectory(Path.GetDirectoryName(Store.Path)!);
        const string foreign = "[Desktop Entry]\nExec=other\n";
        File.WriteAllText(Store.Path, foreign);
        Assert.Throws<IOException>(() => Store.SetEnabled(false));
        Assert.Throws<IOException>(() => Store.SetEnabled(true));
        Assert.Equal(foreign, File.ReadAllText(Store.Path));
    }

    [Fact]
    public void ExternallyEditedManagedEntryIsNotOverwritten()
    {
        InstallFakeLauncher();
        Store.SetEnabled(true);
        File.AppendAllText(Store.Path, "Hidden=true\n");
        Assert.Throws<IOException>(() => Store.IsEnabled());
        Assert.Throws<IOException>(() => Store.SetEnabled(false));
        Assert.Contains("Hidden=true", File.ReadAllText(Store.Path));
    }

    public void Dispose() => _temp.Delete(true);
}
