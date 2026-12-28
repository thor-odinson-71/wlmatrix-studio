using Microsoft.Win32;
using System.Runtime.Versioning;

namespace MatrixStudio.Core;

/// <summary>Explicit user-local Windows login registration. The only managed
/// value is MatrixScreensaverStudio in HKCU's Run key. Windows may independently
/// disable a startup app; do not touch StartupApproved or any policy.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsStudioAutostartStore(string runKeyPath, string launcher) : IStudioAutostartStore
{
    public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ValueName = "MatrixScreensaverStudio";
    public string Launcher { get; } = Path.GetFullPath(launcher);
    public bool LauncherExists => File.Exists(Launcher);

    public static WindowsStudioAutostartStore ForCurrentUser() =>
        new(RunKeyPath, Path.Combine(AppContext.BaseDirectory, "MatrixStudio.Desktop.exe"));

    private string? Read(RegistryKey? key)
    {
        if (key is null || !key.GetValueNames().Contains(ValueName, StringComparer.OrdinalIgnoreCase))
            return null;
        // Never expand variables, reinterpret another registry type, or
        // overwrite an entry that belongs to a different launch command.
        if (key.GetValueKind(ValueName) != RegistryValueKind.String ||
            key.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string command)
            throw new IOException(StudioText.T("Ein fremder Windows-Autostarteintrag bleibt unverändert."));
        if (!string.Equals(command, WindowsAutostartCommand.Render(Launcher), StringComparison.Ordinal))
            throw new IOException(StudioText.T("Ein fremder Windows-Autostarteintrag bleibt unverändert."));
        return command;
    }

    public bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(runKeyPath);
        return Read(key) is not null;
    }

    public void SetEnabled(bool enabled)
    {
        // Reject foreign data even on disable; never remove a whole key.
        using (var existing = Registry.CurrentUser.OpenSubKey(runKeyPath, writable: true))
        {
            string? old = Read(existing);
            if (!enabled)
            {
                if (old is not null)
                    existing!.DeleteValue(ValueName, throwOnMissingValue: false);
                return;
            }
            if (!LauncherExists)
                throw new FileNotFoundException(StudioText.T("Bitte zuerst den Studio-Launcher installieren."), Launcher);
            string command = WindowsAutostartCommand.Render(Launcher);
            if (old is not null) return;
            if (existing is not null)
            {
                // Check once more before the only write we perform.
                if (Read(existing) is null)
                    existing.SetValue(ValueName, command, RegistryValueKind.String);
                return;
            }
        }
        // Only create the key after explicit activation and launcher validation.
        using var created = Registry.CurrentUser.CreateSubKey(runKeyPath, writable: true)
            ?? throw new IOException(StudioText.T("Windows-Autostarteintrag konnte nicht geöffnet werden."));
        if (Read(created) is null)
            created.SetValue(ValueName, WindowsAutostartCommand.Render(Launcher), RegistryValueKind.String);
    }
}

/// <summary>Pure construction of the REG_SZ Run command, testable on each OS.</summary>
public static class WindowsAutostartCommand
{
    public static string Render(string launcher)
    {
        if (!Path.IsPathFullyQualified(launcher) ||
            !string.Equals(Path.GetExtension(launcher), ".exe", StringComparison.OrdinalIgnoreCase) ||
            launcher.Any(c => char.IsControl(c) || c is '"' or '%'))
            throw new ArgumentException(StudioText.T("Der Windows-Launcherpfad ist für den Autostart ungeeignet."));
        string command = $"\"{launcher}\" --background";
        // Microsoft documents a 260-character limit for Run values.
        if (command.Length > 260)
            throw new ArgumentException(StudioText.T("Der Windows-Launcherpfad ist für den Autostart zu lang."));
        return command;
    }
}
