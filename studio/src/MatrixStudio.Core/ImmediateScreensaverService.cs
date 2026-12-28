using System.Diagnostics;

namespace MatrixStudio.Core;

/// <summary>Launches the saved configuration, not the editor draft. The
/// Linux idle daemon uses the identical per-user flock lock. On Windows the
/// renderer owns a session-local fullscreen guard shared with the native .scr.</summary>
public sealed class ImmediateScreensaverService
{
    public const string DaemonMarker = "# WLMatrix MS05.2 renderer-lock-v1";
    public const int AlreadyRunningExitCode = 75;

    public static string LockPath(string home) => Path.Combine(home, ".cache", "wlmatrix", "renderer.lock");

    public static ProcessStartInfo CreateStartInfo(string renderer, string configPath, string home)
    {
        var info = new ProcessStartInfo("flock")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = home
        };
        // --no-fork means the process we own becomes the actual renderer.
        foreach (string value in new[] { "--nonblock", "--no-fork", "--conflict-exit-code",
                 AlreadyRunningExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture),
                 LockPath(home), renderer, "--config", configPath })
            info.ArgumentList.Add(value);
        return info;
    }

    public static bool IsSupported => OperatingSystem.IsLinux() || OperatingSystem.IsWindows();

    public static ProcessStartInfo CreateWindowsStartInfo(string renderer, string configPath, string home)
        => PreviewService.CreateStartInfo(renderer, configPath, home);

    public async Task<PreviewResult> RunAsync(string configPath, CancellationToken token)
    {
        if (!IsSupported) throw new PlatformNotSupportedException(StudioText.T("Der sofortige Start ist für Ubuntu und Windows vorgesehen."));
        token.ThrowIfCancellationRequested();
        string home = StudioPaths.Home;
        if (OperatingSystem.IsLinux())
        {
            string daemon = Path.Combine(home, ".local", "bin", "wl-screensaver");
            if (!File.Exists(daemon) || !File.ReadLines(daemon).Any(line => line == DaemonMarker))
                throw new InvalidOperationException(StudioText.T("Bitte zuerst den MS05.2-Idle-Daemon installieren. Der Sofortstart ist sonst nicht gegen Doppelstarts geschützt."));
            Directory.CreateDirectory(Path.GetDirectoryName(LockPath(home))!);
        }
        string renderer = StudioPaths.FindRenderer() ?? throw new FileNotFoundException(StudioText.T("wlmatrix wurde nicht gefunden."));
        var info = OperatingSystem.IsWindows() ? CreateWindowsStartInfo(renderer, configPath, home)
            : CreateStartInfo(renderer, configPath, home);
        using var process = new Process { StartInfo = info };
        if (!process.Start()) throw new InvalidOperationException(StudioText.T("wlmatrix konnte nicht gestartet werden."));
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        bool cancelled = false;
        try { await process.WaitForExitAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            cancelled = true;
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) when (process.HasExited) { }
            await process.WaitForExitAsync().ConfigureAwait(false);
        }
        string output = ((await stdout.ConfigureAwait(false)) + "\n" + (await stderr.ConfigureAwait(false))).Trim();
        return new(process.ExitCode, false, cancelled, output);
    }
}
