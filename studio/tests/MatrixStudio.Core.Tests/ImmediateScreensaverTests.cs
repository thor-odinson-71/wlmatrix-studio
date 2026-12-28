using MatrixStudio.Core;

namespace MatrixStudio.Core.Tests;

public sealed class ImmediateScreensaverTests
{
    [Fact]
    public void ManualStartUsesOnlyActiveConfigAndNoShell()
    {
        string home = Path.Combine(Path.GetTempPath(), "home with spaces");
        string renderer = Path.Combine(home, ".local", "bin", "wlmatrix");
        string config = Path.Combine(home, ".config", "wlmatrix", "config.toml");
        var info = ImmediateScreensaverService.CreateStartInfo(renderer, config, home);
        Assert.Equal("flock", info.FileName);
        Assert.False(info.UseShellExecute);
        Assert.True(info.RedirectStandardError);
        Assert.True(info.RedirectStandardOutput);
        Assert.Equal(home, info.WorkingDirectory);
        Assert.Equal(new[] { "--nonblock", "--no-fork", "--conflict-exit-code", "75",
            ImmediateScreensaverService.LockPath(home), renderer, "--config", config }, info.ArgumentList.ToArray());
    }

    [Fact]
    public void WindowsManualStartUsesOnlySavedConfigAndNoShell()
    {
        string home = Path.Combine(Path.GetTempPath(), "home with spaces");
        string renderer = Path.Combine(home, "Matrix Studio", "wlmatrix.exe");
        string config = Path.Combine(home, "config with spaces.toml");
        var info = ImmediateScreensaverService.CreateWindowsStartInfo(renderer, config, home);
        Assert.Equal(renderer, info.FileName);
        Assert.False(info.UseShellExecute);
        Assert.True(info.RedirectStandardError);
        Assert.True(info.RedirectStandardOutput);
        Assert.True(info.CreateNoWindow);
        Assert.Equal(home, info.WorkingDirectory);
        Assert.Equal(new[] { "--config", config }, info.ArgumentList.ToArray());
    }

    [Fact]
    public void LockPathMatchesIdleDaemonConvention()
    {
        string home = Path.Combine(Path.GetTempPath(), "test-home");
        Assert.Equal(Path.Combine(home, ".cache", "wlmatrix", "renderer.lock"),
            ImmediateScreensaverService.LockPath(home));
        Assert.Equal(75, ImmediateScreensaverService.AlreadyRunningExitCode);
    }
}
