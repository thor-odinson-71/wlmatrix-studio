using MatrixStudio.Core;

namespace MatrixStudio.Core.Tests;

public sealed class WindowsScreensaverTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("matrix windows settings ");
    private string SystemDir => Path.Combine(_temp.FullName, "System32");
    private string PackageDir => Path.Combine(_temp.FullName, "Matrix Studio");

    [Fact]
    public void SettingsUsesAbsoluteSystemToolWithoutShell()
    {
        var info = WindowsScreensaver.CreateSettingsStartInfo(SystemDir);
        Assert.Equal(Path.Combine(SystemDir, "control.exe"), info.FileName);
        Assert.Equal(SystemDir, info.WorkingDirectory);
        Assert.False(info.UseShellExecute);
        Assert.Equal("desk.cpl,,@screensaver", Assert.Single(info.ArgumentList));
    }

    [Fact]
    public void SelectionUsesOnlyThePackagedSaverAndPreservesSpaces()
    {
        Directory.CreateDirectory(PackageDir);
        string saver = Path.Combine(PackageDir, WindowsScreensaver.FileName);
        File.WriteAllText(saver, "test fixture");
        var info = WindowsScreensaver.CreateSelectionStartInfo(SystemDir, PackageDir);
        Assert.Equal(Path.Combine(SystemDir, "rundll32.exe"), info.FileName);
        Assert.Equal(SystemDir, info.WorkingDirectory);
        Assert.False(info.UseShellExecute);
        Assert.Equal(new[] { Path.Combine(SystemDir, "desk.cpl") + ",InstallScreenSaver", saver }, info.ArgumentList);
    }

    [Fact]
    public void SelectionWithoutScrFailsBeforeLaunchingAnything()
    {
        Directory.CreateDirectory(PackageDir);
        File.WriteAllText(Path.Combine(PackageDir, "wlmatrix.exe"), "not a saver");
        Assert.Throws<FileNotFoundException>(() => WindowsScreensaver.CreateSelectionStartInfo(SystemDir, PackageDir));
    }

    [Fact]
    public void RelativePathsAreRejected()
    {
        Assert.Throws<ArgumentException>(() => WindowsScreensaver.CreateSettingsStartInfo("System32"));
        Assert.Throws<ArgumentException>(() => WindowsScreensaver.CreateSelectionStartInfo(SystemDir, "relative package"));
    }

    [Fact]
    public void NativeCommandsAreGuardedOnNonWindows()
    {
        Assert.Equal(OperatingSystem.IsWindows(), WindowsScreensaver.IsSupported);
        if (!OperatingSystem.IsWindows())
        {
            Assert.False(WindowsScreensaver.PackagedSaverExists);
            Assert.Throws<PlatformNotSupportedException>(WindowsScreensaver.OpenSettings);
            Assert.Throws<PlatformNotSupportedException>(WindowsScreensaver.SelectPackagedSaver);
        }
    }

    public void Dispose() => _temp.Delete(true);
}
