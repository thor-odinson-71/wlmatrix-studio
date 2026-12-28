using Microsoft.Win32;
using System.Runtime.Versioning;
using MatrixStudio.Core;

namespace MatrixStudio.Core.Tests;

public sealed class WindowsAutostartCommandTests
{
    [Fact]
    public void AbsoluteExeWithSpacesIsQuotedAsOneArgument()
    {
        string launcher = Path.Combine(Path.GetTempPath(), "Matrix Studio", "MatrixStudio.Desktop.exe");
        Assert.Equal($"\"{launcher}\" --background", WindowsAutostartCommand.Render(launcher));
    }

    [Fact]
    public void RelativeOrNonExePathsAreRejected()
    {
        Assert.Throws<ArgumentException>(() => WindowsAutostartCommand.Render("MatrixStudio.Desktop.exe"));
        Assert.Throws<ArgumentException>(() => WindowsAutostartCommand.Render(Path.Combine(Path.GetTempPath(), "launch.cmd")));
    }

    [Theory]
    [InlineData("bad%path.exe")]
    [InlineData("bad\"path.exe")]
    [InlineData("bad\npath.exe")]
    public void UnsafeCommandCharactersAreRejected(string file)
    {
        Assert.Throws<ArgumentException>(() => WindowsAutostartCommand.Render(Path.Combine(Path.GetTempPath(), file)));
    }

    [Fact]
    public void TooLongRunCommandIsRejected()
    {
        string launcher = Path.Combine(Path.GetTempPath(), new string('x', 260), "MatrixStudio.Desktop.exe");
        Assert.Throws<ArgumentException>(() => WindowsAutostartCommand.Render(launcher));
    }
}

[SupportedOSPlatform("windows")]
public sealed class WindowsStudioAutostartStoreTests
{
    public static bool IsWindows => OperatingSystem.IsWindows();
    private const string WindowsOnly = "Native registry integration is Windows-only.";

    // Never use the actual Run key in tests. Each test owns a unique,
    // disposable HKCU subkey and temporary launcher.
    [Fact(Skip = WindowsOnly, SkipUnless = nameof(IsWindows))]
    public void ExplicitEnableDisablePreservesOtherValuesAndLauncher()
    {
        if (!OperatingSystem.IsWindows()) return;
        string path = @"Software\MatrixStudio.Tests\" + Guid.NewGuid().ToString("N");
        using var temp = new TemporaryLauncher();
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(path, writable: true)
                ?? throw new InvalidOperationException("Unable to create disposable test key.");
            key.SetValue("OtherProgram", "unchanged");
            var store = new WindowsStudioAutostartStore(path, temp.Launcher);
            Assert.False(store.IsEnabled());
            store.SetEnabled(true);
            Assert.True(store.IsEnabled());
            Assert.Equal(RegistryValueKind.String, key.GetValueKind(WindowsStudioAutostartStore.ValueName));
            Assert.Equal(WindowsAutostartCommand.Render(temp.Launcher), Assert.IsType<string>(key.GetValue(WindowsStudioAutostartStore.ValueName)));
            store.SetEnabled(true);
            store.SetEnabled(false);
            store.SetEnabled(false);
            Assert.False(store.IsEnabled());
            Assert.Equal("unchanged", Assert.IsType<string>(key.GetValue("OtherProgram")));
            Assert.True(File.Exists(temp.Launcher));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false); }
    }

    [Fact(Skip = WindowsOnly, SkipUnless = nameof(IsWindows))]
    public void MissingLauncherDoesNotCreateRegistryKey()
    {
        if (!OperatingSystem.IsWindows()) return;
        string path = @"Software\MatrixStudio.Tests\" + Guid.NewGuid().ToString("N");
        using var temp = new TemporaryLauncher();
        File.Delete(temp.Launcher);
        try
        {
            var store = new WindowsStudioAutostartStore(path, temp.Launcher);
            Assert.False(store.LauncherExists);
            store.SetEnabled(false);
            Assert.Throws<FileNotFoundException>(() => store.SetEnabled(true));
            using var key = Registry.CurrentUser.OpenSubKey(path);
            Assert.Null(key);
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false); }
    }

    [Fact(Skip = WindowsOnly, SkipUnless = nameof(IsWindows))]
    public void ForeignCommandAndRegistryTypeAreNotChanged()
    {
        if (!OperatingSystem.IsWindows()) return;
        string path = @"Software\MatrixStudio.Tests\" + Guid.NewGuid().ToString("N");
        using var temp = new TemporaryLauncher();
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(path, writable: true)
                ?? throw new InvalidOperationException("Unable to create disposable test key.");
            var store = new WindowsStudioAutostartStore(path, temp.Launcher);
            key.SetValue(WindowsStudioAutostartStore.ValueName, "other program", RegistryValueKind.String);
            Assert.Throws<IOException>(() => store.IsEnabled());
            Assert.Throws<IOException>(() => store.SetEnabled(true));
            Assert.Throws<IOException>(() => store.SetEnabled(false));
            Assert.Equal("other program", Assert.IsType<string>(key.GetValue(WindowsStudioAutostartStore.ValueName)));
            key.SetValue(WindowsStudioAutostartStore.ValueName, 42, RegistryValueKind.DWord);
            Assert.Throws<IOException>(() => store.IsEnabled());
            Assert.Throws<IOException>(() => store.SetEnabled(false));
            Assert.Equal(42, Assert.IsType<int>(key.GetValue(WindowsStudioAutostartStore.ValueName)));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false); }
    }

    [Fact(Skip = WindowsOnly, SkipUnless = nameof(IsWindows))]
    public void ManagedEntryCanBeRemovedAfterLauncherDisappears()
    {
        if (!OperatingSystem.IsWindows()) return;
        string path = @"Software\MatrixStudio.Tests\" + Guid.NewGuid().ToString("N");
        using var temp = new TemporaryLauncher();
        try
        {
            var store = new WindowsStudioAutostartStore(path, temp.Launcher);
            store.SetEnabled(true);
            File.Delete(temp.Launcher);
            Assert.False(store.LauncherExists);
            Assert.True(store.IsEnabled());
            store.SetEnabled(false);
            Assert.False(store.IsEnabled());
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false); }
    }

    private sealed class TemporaryLauncher : IDisposable
    {
        private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("matrix autostart ");
        public string Launcher { get; }
        public TemporaryLauncher()
        {
            Launcher = Path.Combine(_temp.FullName, "MatrixStudio.Desktop.exe");
            File.WriteAllText(Launcher, "test fixture");
        }
        public void Dispose() => _temp.Delete(true);
    }
}
