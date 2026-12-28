using System.Diagnostics;

namespace MatrixStudio.Core;

/// <summary>Delegates selection and timing to Windows. No registry writes,
/// background idle detector, elevation, or password/lock policy changes.</summary>
public static class WindowsScreensaver
{
    public const string FileName = "wlmatrix.scr";
    public static bool IsSupported => OperatingSystem.IsWindows();
    public static bool PackagedSaverExists => IsSupported && File.Exists(Path.Combine(AppContext.BaseDirectory, FileName));

    public static ProcessStartInfo CreateSettingsStartInfo(string systemDirectory)
    {
        var info = SystemTool(systemDirectory, "control.exe");
        info.ArgumentList.Add("desk.cpl,,@screensaver");
        return info;
    }

    /// <summary>Windows' documented InstallScreenSaver entry point selects the
    /// specific packaged saver for the current user. Only call on explicit user action.</summary>
    public static ProcessStartInfo CreateSelectionStartInfo(string systemDirectory, string applicationDirectory)
    {
        if (!Path.IsPathFullyQualified(applicationDirectory))
            throw new ArgumentException("Expected an absolute application directory.", nameof(applicationDirectory));
        string saver = Path.Combine(applicationDirectory, FileName);
        if (!File.Exists(saver))
            throw new FileNotFoundException(StudioText.T("Die Windows-Bildschirmschonerdatei fehlt."), saver);
        var info = SystemTool(systemDirectory, "rundll32.exe");
        info.ArgumentList.Add(Path.Combine(systemDirectory, "desk.cpl") + ",InstallScreenSaver");
        info.ArgumentList.Add(saver);
        return info;
    }

    public static void OpenSettings()
    {
        if (!IsSupported) throw new PlatformNotSupportedException();
        Launch(CreateSettingsStartInfo(Environment.SystemDirectory));
    }

    public static void SelectPackagedSaver()
    {
        if (!IsSupported) throw new PlatformNotSupportedException();
        Launch(CreateSelectionStartInfo(Environment.SystemDirectory, AppContext.BaseDirectory));
    }

    private static ProcessStartInfo SystemTool(string systemDirectory, string tool)
    {
        if (!Path.IsPathFullyQualified(systemDirectory))
            throw new ArgumentException("Expected an absolute Windows system directory.", nameof(systemDirectory));
        return new ProcessStartInfo(Path.Combine(systemDirectory, tool))
        {
            UseShellExecute = false,
            WorkingDirectory = systemDirectory
        };
    }

    private static void Launch(ProcessStartInfo info)
    {
        using var process = Process.Start(info) ?? throw new InvalidOperationException(
            StudioText.T("Die Windows-Bildschirmschonereinstellungen konnten nicht geöffnet werden."));
        // The Windows dialog is independent of Studio. Do not wait, kill it,
        // or claim a successful selection before the user has confirmed it.
    }
}
