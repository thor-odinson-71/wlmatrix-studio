namespace MatrixStudio.Core;

public enum StudioPlatform
{
    Linux,
    Windows,
    MacOS,
    Other
}

/// <summary>Resolved per-user paths. Keeping the layout separate from OS detection
/// makes Windows and Linux paths testable without modifying environment variables.</summary>
public sealed record StudioPathLayout(
    string ConfigPath,
    string SessionDirectory,
    string RendererFileName,
    IReadOnlyList<string> RendererDirectories);

public static class StudioPaths
{
    public static StudioPlatform Platform => OperatingSystem.IsWindows() ? StudioPlatform.Windows
        : OperatingSystem.IsLinux() ? StudioPlatform.Linux
        : OperatingSystem.IsMacOS() ? StudioPlatform.MacOS
        : StudioPlatform.Other;

    public static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static bool SupportsLinuxIdleService => Platform == StudioPlatform.Linux;
    public static bool SupportsInstanceGate => Platform is StudioPlatform.Linux or StudioPlatform.Windows;

    public static StudioPathLayout CurrentLayout() => CreateLayout(
        Platform,
        Home,
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        AppContext.BaseDirectory,
        Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"));

    public static StudioPathLayout CreateLayout(StudioPlatform platform, string home,
        string roamingAppData, string localAppData, string applicationDirectory, string? xdgConfigHome)
    {
        if (platform == StudioPlatform.Windows)
        {
            // Matches dirs::config_dir() on Windows. Do not mix config with
            // binaries or place a transient process lock in roaming AppData.
            // A packaged/portable renderer is found beside the Studio executable.
            return new(
                Path.Combine(roamingAppData, "wlmatrix", "config.toml"),
                Path.Combine(localAppData, "MatrixStudio", "session"),
                "wlmatrix.exe",
                Array.AsReadOnly(new[] { applicationDirectory }));
        }

        string configBase = platform == StudioPlatform.MacOS
            ? Path.Combine(home, "Library", "Application Support")
            : !string.IsNullOrWhiteSpace(xdgConfigHome) && Path.IsPathFullyQualified(xdgConfigHome)
                ? xdgConfigHome : Path.Combine(home, ".config");
        // Preserve the established Linux config, session and renderer locations.
        return new(
            Path.Combine(configBase, "wlmatrix", "config.toml"),
            Path.Combine(home, ".cache", "matrix-studio", "session"),
            "wlmatrix",
            Array.AsReadOnly(new[] { Path.Combine(home, ".local", "bin") }));
    }

    public static string DefaultConfigPath() => CurrentLayout().ConfigPath;

    public static string? FindRenderer() => FindRenderer(
        CurrentLayout(), Environment.GetEnvironmentVariable("PATH"));

    public static string? FindRenderer(StudioPathLayout layout, string? pathEnvironment)
    {
        // Never launch an executable from a relative PATH entry or the current
        // working directory. Preserve native PATH separator semantics.
        foreach (string directory in layout.RendererDirectories.Concat(
                     (pathEnvironment ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)))
        {
            if (!Path.IsPathFullyQualified(directory)) continue;
            string candidate = Path.Combine(directory, layout.RendererFileName);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}
