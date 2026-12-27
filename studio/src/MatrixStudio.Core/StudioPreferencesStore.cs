using System.Text;
using System.Text.Json;

namespace MatrixStudio.Core;

public sealed record StudioPreferences(bool TrayEnabled = true, string? Language = null);
public sealed record StudioPreferencesSnapshot(string? OriginalText, StudioPreferences Preferences);

public sealed class StudioPreferencesStore(string path)
{
    public string Path { get; } = System.IO.Path.GetFullPath(path);
    private sealed record FileData(int Schema, bool? TrayEnabled, string? Language = null);
    private static readonly UTF8Encoding Utf8 = new(false, true);

    private string? Read()
    {
        try { return File.ReadAllText(Path, Utf8); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    public StudioPreferencesSnapshot Load()
    {
        string? text = Read();
        if (text is null) return new(null, new());
        try
        {
            var data = JsonSerializer.Deserialize<FileData>(text);
            if (data is null || data.Schema != 1 || data.TrayEnabled is null)
                throw new InvalidDataException(StudioText.T("Unbekanntes Format der Studio-Einstellungen."));
            if (data.Language is not null && !StudioText.IsSupported(data.Language))
                throw new InvalidDataException(StudioText.T("Ungültige Studio-Sprache."));
            return new(text, new(data.TrayEnabled.Value, data.Language));
        }
        catch (JsonException ex) { throw new InvalidDataException(StudioText.T("Studio-Einstellungen sind ungültig."), ex); }
    }

    public StudioPreferencesSnapshot Save(StudioPreferencesSnapshot expected, StudioPreferences preferences)
    {
        if (preferences.Language is not null && !StudioText.IsSupported(preferences.Language))
            throw new ArgumentException(StudioText.T("Ungültige Studio-Sprache."), nameof(preferences));
        string? old = Read();
        if (!string.Equals(old, expected.OriginalText, StringComparison.Ordinal))
            throw new IOException(StudioText.T("Studio-Einstellungen wurden zwischenzeitlich geändert. Bitte Studio neu öffnen."));
        if (old is not null && expected.Preferences == preferences) return expected;
        if (new FileInfo(Path).LinkTarget is not null)
            throw new IOException(StudioText.T("Studio-Einstellungen sind ein symbolischer Link."));
        string directory = System.IO.Path.GetDirectoryName(Path)!;
        Directory.CreateDirectory(directory);
        string temp = System.IO.Path.Combine(directory, ".studio-settings-" + Guid.NewGuid().ToString("N") + ".tmp");
        string text = JsonSerializer.Serialize(new FileData(1, preferences.TrayEnabled, preferences.Language),
            new JsonSerializerOptions { WriteIndented = true });
        try
        {
            File.WriteAllText(temp, text, Utf8);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            if (!string.Equals(Read(), old, StringComparison.Ordinal))
                throw new IOException(StudioText.T("Studio-Einstellungen wurden zwischenzeitlich geändert."));
            File.Move(temp, Path, true);
            return new(text, preferences);
        }
        finally { File.Delete(temp); }
    }
}
