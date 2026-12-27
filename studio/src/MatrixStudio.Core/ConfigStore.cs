using System.Text;

namespace MatrixStudio.Core;

public sealed record ConfigSnapshot(string Path, string? OriginalText, MatrixSettings Settings, IReadOnlyList<string> Warnings);
public sealed record ConfigSaveResult(ConfigSnapshot Snapshot, string? BackupPath, bool Changed);

public sealed class ConfigStore
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    public string Path { get; }

    public ConfigStore(string path) => Path = System.IO.Path.GetFullPath(path);

    public ConfigSnapshot Load()
    {
        string? text = ReadExisting();
        var parsed = ConfigDocument.Parse(text);
        return new(Path, text, parsed.Settings, parsed.Warnings);
    }

    private string? ReadExisting()
    {
        try { return File.ReadAllText(Path, Utf8); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    public ConfigSaveResult Save(ConfigSnapshot expected, MatrixSettings settings)
    {
        settings.Validate();
        if (!string.Equals(expected.Path, Path, StringComparison.Ordinal))
            throw new InvalidOperationException(StudioText.T("Konfigurationsdatei stimmt nicht überein."));
        // Optimistic comparison: do not overwrite intervening manual edits.
        string? old = ReadExisting();
        if (!string.Equals(old, expected.OriginalText, StringComparison.Ordinal))
            throw new IOException(StudioText.T("Die Konfiguration wurde außerhalb von Studio geändert. Bitte neu laden."));
        if (old is not null && expected.Settings == settings)
            return new(expected, null, false);
        if (new FileInfo(Path).LinkTarget is not null)
            throw new IOException(StudioText.T("Die Konfigurationsdatei ist ein symbolischer Link. Bitte die Zieldatei direkt bearbeiten."));

        string content = ConfigDocument.Merge(old, settings);
        string directory = System.IO.Path.GetDirectoryName(Path)!;
        Directory.CreateDirectory(directory);
        string temp = System.IO.Path.Combine(directory, ".matrix-studio-" + Guid.NewGuid().ToString("N") + ".tmp");
        string? backup = null;
        try
        {
            // Create alongside destination for atomic rename on Linux.
            File.WriteAllText(temp, content, Utf8);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(temp, old is null ? UnixFileMode.UserRead | UnixFileMode.UserWrite : File.GetUnixFileMode(Path));
            if (!string.Equals(ReadExisting(), old, StringComparison.Ordinal))
                throw new IOException(StudioText.T("Die Konfiguration wurde zwischenzeitlich geändert. Bitte neu laden."));
            if (old is not null)
            {
                backup = Path + ".bak-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff", System.Globalization.CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..8];
                File.Copy(Path, backup, overwrite: false);
            }
            File.Move(temp, Path, overwrite: true);
            return new(Load(), backup, true);
        }
        finally
        {
            try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}

public static class StudioPaths
{
    public static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static string DefaultConfigPath()
    {
        string basePath;
        if (OperatingSystem.IsWindows())
            basePath = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        else if (OperatingSystem.IsMacOS())
            basePath = System.IO.Path.Combine(Home, "Library", "Application Support");
        else
        {
            var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            basePath = !string.IsNullOrWhiteSpace(xdg) && System.IO.Path.IsPathFullyQualified(xdg)
                ? xdg : System.IO.Path.Combine(Home, ".config");
        }
        return System.IO.Path.Combine(basePath, "wlmatrix", "config.toml");
    }

    public static string? FindRenderer()
    {
        string binary = OperatingSystem.IsWindows() ? "wlmatrix.exe" : "wlmatrix";
        string local = System.IO.Path.Combine(Home, ".local", "bin", binary);
        if (File.Exists(local)) return local;
        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!System.IO.Path.IsPathFullyQualified(directory)) continue;
            string candidate = System.IO.Path.Combine(directory, binary);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}
