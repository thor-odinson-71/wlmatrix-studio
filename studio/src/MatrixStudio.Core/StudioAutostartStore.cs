using System.Text;

namespace MatrixStudio.Core;

public interface IStudioAutostartStore
{
    bool LauncherExists { get; }
    bool IsEnabled();
    void SetEnabled(bool enabled);
}

/// <summary>Linux desktop autostart for Studio only; never edits the wl-screensaver user unit.</summary>
public sealed class StudioAutostartStore(string desktopFile, string launcher) : IStudioAutostartStore
{
    public const string Marker = "X-MatrixStudio-Managed=true";
    public string Path { get; } = System.IO.Path.GetFullPath(desktopFile);
    public string Launcher { get; } = System.IO.Path.GetFullPath(launcher);
    public bool LauncherExists => File.Exists(Launcher);
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public static StudioAutostartStore ForCurrentUser()
    {
        string home = StudioPaths.Home;
        string? xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        string config = !string.IsNullOrWhiteSpace(xdg) && System.IO.Path.IsPathFullyQualified(xdg)
            ? xdg : System.IO.Path.Combine(home, ".config");
        return new(System.IO.Path.Combine(config, "autostart", "matrix-studio.desktop"),
            System.IO.Path.Combine(home, ".local", "bin", "matrix-studio"));
    }

    public static string Render(string launcher)
    {
        // The installed launcher lives in ~/.local/bin. Allow spaces, but fail
        // closed rather than risk interpreting unusual reserved Exec characters.
        if (!System.IO.Path.IsPathFullyQualified(launcher) ||
            launcher.Any(c => char.IsControl(c) || c is '"' or '\\' or '$' or '`' or '%'))
            throw new ArgumentException(StudioText.T("Der Launcherpfad enthält für den Desktop-Autostart nicht unterstützte Zeichen."));
        return "[Desktop Entry]\nType=Application\nName=Matrix Screensaver Studio\n" +
            $"Exec=\"{launcher}\" --background\nTerminal=false\nX-GNOME-Autostart-enabled=true\n" + Marker + "\n";
    }

    private string? Read()
    {
        if (new FileInfo(Path).LinkTarget is not null)
            throw new IOException(StudioText.T("Autostart-Datei ist ein symbolischer Link."));
        try { return File.ReadAllText(Path, Utf8); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private static void RequireManaged(string? content)
    {
        if (content is not null && !content.Split('\n').Any(line => line.TrimEnd('\r') == Marker))
            throw new IOException(StudioText.T("Eine fremde Autostart-Datei existiert bereits; Studio ändert sie nicht."));
    }

    public bool IsEnabled()
    {
        string? text = Read();
        RequireManaged(text);
        // The only managed enabled form is the canonical file; never treat
        // externally edited content as an enabled launch command.
        if (text is not null && !string.Equals(text, Render(Launcher), StringComparison.Ordinal))
            throw new IOException(StudioText.T("Die verwaltete Autostart-Datei wurde extern geändert."));
        return text is not null;
    }

    public void SetEnabled(bool enabled)
    {
        string? old = Read();
        RequireManaged(old);
        if (old is not null && !string.Equals(old, Render(Launcher), StringComparison.Ordinal))
            throw new IOException(StudioText.T("Die verwaltete Autostart-Datei wurde extern geändert."));
        if (!enabled)
        {
            if (old is not null) File.Delete(Path);
            return;
        }
        if (!LauncherExists) throw new FileNotFoundException(StudioText.T("Bitte zuerst den Studio-Launcher installieren."), Launcher);
        string content = Render(Launcher);
        if (old == content) return;
        string directory = System.IO.Path.GetDirectoryName(Path)!;
        Directory.CreateDirectory(directory);
        string temp = System.IO.Path.Combine(directory, ".matrix-studio-autostart-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllText(temp, content, Utf8);
            if (!string.Equals(Read(), old, StringComparison.Ordinal))
                throw new IOException(StudioText.T("Die Autostart-Datei wurde zwischenzeitlich geändert."));
            File.Move(temp, Path, overwrite: old is not null);
        }
        finally { File.Delete(temp); }
    }
}
