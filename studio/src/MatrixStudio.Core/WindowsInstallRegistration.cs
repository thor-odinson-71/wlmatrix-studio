using Microsoft.Win32;
using System.Runtime.Versioning;

namespace MatrixStudio.Core;

/// <summary>Installer-only preflight. Never writes Windows screen saver settings,
/// machine-wide keys, policy or startup approval state.</summary>
[SupportedOSPlatform("windows")]
public static class WindowsInstallRegistration
{
    public const int SelectedSaver = 20;
    public const int ConflictingAutostart = 21;
    public const int InvalidInstallation = 22;
    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Programs", "Matrix Screensaver Studio");

    public static int Check(string directory, bool removeAutostart)
    {
        try
        {
            if (!string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)),
                DefaultDirectory, StringComparison.OrdinalIgnoreCase))
                return InvalidInstallation;

            string saver = Path.Combine(directory, "wlmatrix.scr");
            string launcher = Path.Combine(directory, "MatrixStudio.Desktop.exe");

            using var desktop = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
            using var userPolicy = Registry.CurrentUser.OpenSubKey(@"Software\Policies\Microsoft\Windows\Control Panel\Desktop");
            using var machinePolicy = Registry.LocalMachine.OpenSubKey(@"Software\Policies\Microsoft\Windows\Control Panel\Desktop");
            foreach (var key in new[] { desktop, userPolicy, machinePolicy })
            {
                if (key?.GetValue("SCRNSAVE.EXE") is string value &&
                    ReferencesSaver(value, saver))
                    return SelectedSaver;
            }

            // Preserve a foreign Run value, even if it happens to use our name.
            using var run = Registry.CurrentUser.OpenSubKey(WindowsStudioAutostartStore.RunKeyPath);
            object? raw = run?.GetValue(WindowsStudioAutostartStore.ValueName, null,
                RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (raw is string command)
            {
                if (run!.GetValueKind(WindowsStudioAutostartStore.ValueName) == RegistryValueKind.String &&
                    string.Equals(command, WindowsAutostartCommand.Render(launcher), StringComparison.Ordinal))
                {
                    if (removeAutostart)
                        new WindowsStudioAutostartStore(WindowsStudioAutostartStore.RunKeyPath, launcher).SetEnabled(false);
                }
                else if (Environment.ExpandEnvironmentVariables(command).Contains(launcher, StringComparison.OrdinalIgnoreCase))
                    return ConflictingAutostart;
            }
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                   ArgumentException or System.Security.SecurityException or NotSupportedException)
        {
            return InvalidInstallation;
        }
    }

    // Conservatively block an ambiguous filename-only or short-name reference.
    // Avoid touching registry values even when the saver is not enabled.
    public static bool ReferencesSaver(string configured, string expected)
    {
        string value = Environment.ExpandEnvironmentVariables(configured.Trim().Trim('"'));
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (Path.GetFileName(value).Equals("wlmatrix.scr", StringComparison.OrdinalIgnoreCase))
            return true;
        if (!Path.IsPathFullyQualified(value)) return false;
        return string.Equals(Path.GetFullPath(value), Path.GetFullPath(expected), StringComparison.OrdinalIgnoreCase);
    }
}
