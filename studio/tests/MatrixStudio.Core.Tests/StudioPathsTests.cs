using MatrixStudio.Core;

namespace MatrixStudio.Core.Tests;

public sealed class StudioPathsTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("studio-paths-");
    private string Root(string name) => Path.Combine(_temp.FullName, name);

    private StudioPathLayout Layout(StudioPlatform platform, string? xdg = null) =>
        StudioPaths.CreateLayout(platform, Root("home"), Root("Roaming AppData"), Root("Local AppData"), Root("Studio App"), xdg);

    private static string PutRenderer(string directory, string name)
    {
        Directory.CreateDirectory(directory);
        string file = Path.Combine(directory, name);
        File.WriteAllText(file, "fixture");
        return file;
    }

    [Fact]
    public void WindowsUsesRoamingConfigAndLocalSessionData()
    {
        var layout = Layout(StudioPlatform.Windows, Root("ignored-xdg"));
        Assert.Equal(Path.Combine(Root("Roaming AppData"), "wlmatrix", "config.toml"), layout.ConfigPath);
        Assert.Equal(Path.Combine(Root("Local AppData"), "MatrixStudio", "session"), layout.SessionDirectory);
        Assert.Equal("wlmatrix.exe", layout.RendererFileName);
        Assert.Equal(Root("Studio App"), Assert.Single(layout.RendererDirectories));
    }

    [Fact]
    public void LinuxPreservesOriginalLayout()
    {
        var layout = Layout(StudioPlatform.Linux);
        Assert.Equal(Path.Combine(Root("home"), ".config", "wlmatrix", "config.toml"), layout.ConfigPath);
        Assert.Equal(Path.Combine(Root("home"), ".cache", "matrix-studio", "session"), layout.SessionDirectory);
        Assert.Equal("wlmatrix", layout.RendererFileName);
        Assert.Equal(Path.Combine(Root("home"), ".local", "bin"), Assert.Single(layout.RendererDirectories));
    }

    [Fact]
    public void LinuxRespectsOnlyAbsoluteXdgConfig()
    {
        Assert.Equal(Path.Combine(Root("xdg"), "wlmatrix", "config.toml"),
            Layout(StudioPlatform.Linux, Root("xdg")).ConfigPath);
        Assert.Equal(Layout(StudioPlatform.Linux).ConfigPath,
            Layout(StudioPlatform.Linux, "relative").ConfigPath);
    }

    [Fact]
    public void MacOsConfigLocationRemainsUnchanged()
    {
        Assert.Equal(Path.Combine(Root("home"), "Library", "Application Support", "wlmatrix", "config.toml"),
            Layout(StudioPlatform.MacOS).ConfigPath);
    }

    [Theory]
    [InlineData(StudioPlatform.Windows, "wlmatrix.exe")]
    [InlineData(StudioPlatform.Linux, "wlmatrix")]
    public void PreferredRendererBeatsPathLookup(StudioPlatform platform, string name)
    {
        var layout = Layout(platform);
        string expected = PutRenderer(Assert.Single(layout.RendererDirectories), name);
        _ = PutRenderer(Root("path dir"), name);
        Assert.Equal(expected, StudioPaths.FindRenderer(layout, Root("path dir")));
    }

    [Fact]
    public void WindowsFallsBackToAbsolutePathOnly()
    {
        var layout = Layout(StudioPlatform.Windows);
        string expected = PutRenderer(Root("path dir"), "wlmatrix.exe");
        Assert.Equal(expected, StudioPaths.FindRenderer(layout,
            string.Join(Path.PathSeparator, "relative", Root("missing"), Root("path dir"))));
        Assert.Null(StudioPaths.FindRenderer(layout, "relative"));
    }

    [Fact]
    public void WindowsNeverMistakesUnixBinaryForRenderer()
    {
        var layout = Layout(StudioPlatform.Windows);
        _ = PutRenderer(Assert.Single(layout.RendererDirectories), "wlmatrix");
        Assert.Null(StudioPaths.FindRenderer(layout, null));
    }

    [Fact]
    public void CurrentPathsAreAbsoluteAndPlatformCapabilitiesMatch()
    {
        Assert.True(Path.IsPathFullyQualified(StudioPaths.DefaultConfigPath()));
        Assert.True(Path.IsPathFullyQualified(StudioInstanceGate.DefaultDirectory));
        Assert.Equal(OperatingSystem.IsLinux(), StudioPaths.SupportsLinuxIdleService);
        Assert.Equal(OperatingSystem.IsLinux() || OperatingSystem.IsWindows(), StudioPaths.SupportsInstanceGate);
    }

    [Fact]
    public void WindowsPathsWithSpacesAndBackslashesRoundTripThroughConfigAndProcessArguments()
    {
        const string font = @"C:\Users\Test User\Fonts\a.ttf";
        const string mask = @"C:\Users\Test User\Pictures\a # b.png";
        var settings = MatrixSettings.Defaults with { FontPath = font, MaskPath = mask };
        var parsed = ConfigDocument.Parse(ConfigDocument.RenderPreview(settings));
        Assert.Equal(font, parsed.Settings.FontPath);
        Assert.Equal(mask, parsed.Settings.MaskPath);
        Assert.Empty(parsed.Warnings);
        var info = PreviewService.CreateStartInfo(@"C:\Program Files\MatrixStudio\wlmatrix.exe",
            @"C:\Users\Test User\config.toml", _temp.FullName);
        Assert.False(info.UseShellExecute);
        Assert.True(info.CreateNoWindow);
        Assert.Equal(new[] { "--config", @"C:\Users\Test User\config.toml" }, info.ArgumentList.ToArray());
    }

    public void Dispose() => _temp.Delete(recursive: true);
}
