using System.Text;
using System.Text.Json;

namespace MatrixStudio.Core;

public sealed record MatrixProfile(Guid Id, string Name, MatrixSettings Settings, bool IsBuiltIn = false)
{
    public override string ToString() => IsBuiltIn ? Name + StudioText.T(" (Vorgabe)") : Name;
}

public sealed record ProfileSnapshot(string? OriginalText, IReadOnlyList<MatrixProfile> CustomProfiles)
{
    public IReadOnlyList<MatrixProfile> AllProfiles => [.. ProfileStore.BuiltIns, .. CustomProfiles];
}

/// <summary>Profiles are a separate file; none of these methods reads or writes config.toml.</summary>
public sealed class ProfileStore
{
    private const int Schema = 1;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private sealed record ProfileFile(int SchemaVersion, MatrixProfile[] Profiles);

    public static IReadOnlyList<MatrixProfile> BuiltIns { get; } = Array.AsReadOnly(new[]
    {
        new MatrixProfile(Guid.Parse("00000000-0000-0000-0000-000000000001"), "Classic", MatrixSettings.Defaults, true),
        new MatrixProfile(Guid.Parse("00000000-0000-0000-0000-000000000002"), "Neo", MatrixSettings.Defaults with { Charset = "katakana", Glow = true, Depth = 3 }, true),
        new MatrixProfile(Guid.Parse("00000000-0000-0000-0000-000000000003"), "Ice", MatrixSettings.Defaults with { Color = "ice", Glow = true, Depth = 2 }, true),
        new MatrixProfile(Guid.Parse("00000000-0000-0000-0000-000000000004"), "Amber", MatrixSettings.Defaults with { Color = "amber", Charset = "alnum", Glow = true }, true)
    });

    public string Path { get; }
    public ProfileStore(string path) => Path = System.IO.Path.GetFullPath(path);

    private string? ReadExisting()
    {
        try { return File.ReadAllText(Path, Utf8); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    public ProfileSnapshot Load()
    {
        string? text = ReadExisting();
        if (text is null) return new(null, Array.Empty<MatrixProfile>());
        try
        {
            var data = JsonSerializer.Deserialize<ProfileFile>(text, JsonOptions);
            if (data is null || data.SchemaVersion != Schema || data.Profiles is null)
                throw new InvalidDataException(StudioText.T("Unbekanntes Profilformat."));
            ValidateProfiles(data.Profiles);
            return new(text, Array.AsReadOnly(data.Profiles));
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            throw new InvalidDataException(StudioText.T("Profildatei ist ungültig. Sie wurde nicht verändert."), ex);
        }
    }

    public static string NormalizeName(string name)
    {
        string result = (name ?? "").Trim();
        if (result.Length is < 1 or > 80 || result.Any(char.IsControl))
            throw new ArgumentException(StudioText.T("Profilname: 1–80 Zeichen, keine Steuerzeichen."));
        return result;
    }

    private static void ValidateProfiles(IEnumerable<MatrixProfile> profiles)
    {
        var names = new HashSet<string>(BuiltIns.Select(p => p.Name), StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<Guid>(BuiltIns.Select(p => p.Id));
        foreach (var p in profiles)
        {
            if (p is null || p.Settings is null || p.IsBuiltIn || p.Id == Guid.Empty ||
                !ids.Add(p.Id) || !names.Add(NormalizeName(p.Name)) || p.Name != NormalizeName(p.Name))
                throw new ArgumentException(StudioText.T("Ungültiges Profil oder doppelter Profilname."));
            p.Settings.Validate();
        }
    }

    public ProfileSnapshot Create(ProfileSnapshot expected, string name, MatrixSettings settings)
        => Write(expected, [.. expected.CustomProfiles, new MatrixProfile(Guid.NewGuid(), NormalizeName(name), settings)]);

    public ProfileSnapshot Duplicate(ProfileSnapshot expected, Guid id, string name)
    {
        var source = expected.AllProfiles.SingleOrDefault(p => p.Id == id)
            ?? throw new ArgumentException(StudioText.T("Profil nicht gefunden."));
        return Create(expected, name, source.Settings);
    }

    public ProfileSnapshot Rename(ProfileSnapshot expected, Guid id, string name)
        => Change(expected, id, p => p with { Name = NormalizeName(name) });

    public ProfileSnapshot Update(ProfileSnapshot expected, Guid id, MatrixSettings settings)
        => Change(expected, id, p => p with { Settings = settings });

    public ProfileSnapshot Delete(ProfileSnapshot expected, Guid id)
    {
        RequireCustom(expected, id);
        return Write(expected, expected.CustomProfiles.Where(p => p.Id != id).ToArray());
    }

    private static void RequireCustom(ProfileSnapshot expected, Guid id)
    {
        if (!expected.CustomProfiles.Any(p => p.Id == id))
            throw new ArgumentException(StudioText.T("Nur eigene Profile können geändert oder gelöscht werden."));
    }

    private ProfileSnapshot Change(ProfileSnapshot expected, Guid id, Func<MatrixProfile, MatrixProfile> change)
    {
        RequireCustom(expected, id);
        return Write(expected, expected.CustomProfiles.Select(p => p.Id == id ? change(p) : p).ToArray());
    }

    private ProfileSnapshot Write(ProfileSnapshot expected, MatrixProfile[] profiles)
    {
        ValidateProfiles(profiles);
        var directory = System.IO.Path.GetDirectoryName(Path)!;
        Directory.CreateDirectory(directory);
        // Serialise competing Studio writers. The snapshot check also catches manual edits.
        using var writeLock = new FileStream(Path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (!string.Equals(ReadExisting(), expected.OriginalText, StringComparison.Ordinal))
            throw new IOException(StudioText.T("Profile wurden außerhalb von Studio geändert. Bitte Profile neu laden."));
        if (new FileInfo(Path).LinkTarget is not null)
            throw new IOException(StudioText.T("Profildatei ist ein symbolischer Link."));
        string text = JsonSerializer.Serialize(new ProfileFile(Schema, profiles), JsonOptions);
        string temp = System.IO.Path.Combine(directory, ".matrix-profiles-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(temp, text, Utf8);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            if (!string.Equals(ReadExisting(), expected.OriginalText, StringComparison.Ordinal))
                throw new IOException(StudioText.T("Profile wurden zwischenzeitlich geändert. Bitte Profile neu laden."));
            File.Move(temp, Path, overwrite: true);
            return new(text, Array.AsReadOnly(profiles));
        }
        finally
        {
            try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
