using System.Diagnostics;

namespace MatrixStudio.Core;

public enum ScreensaverServiceAction { Start, Stop, Restart, EnableAutostart, DisableAutostart }

public sealed record SystemctlResult(int ExitCode, string Output, string Error)
{
    public string Diagnostic => !string.IsNullOrWhiteSpace(Error) ? Error.Trim()
        : !string.IsNullOrWhiteSpace(Output) ? Output.Trim()
        : StudioText.F($"systemctl meldet Exitcode {ExitCode}.");
}

/// <summary>Raw, locale-independent systemd properties. Unit activation and
/// persistent autostart are independent and must never be conflated.</summary>
public sealed record ScreensaverServiceStatus(string LoadState, string ActiveState,
    string SubState, string UnitFileState, string Result)
{
    public static ScreensaverServiceStatus Unknown { get; } = new("", "", "", "", "");
    public bool IsMissing => LoadState == "not-found";
    public bool IsMasked => LoadState == "masked" || UnitFileState is "masked" or "masked-runtime";
    public bool IsUsable => LoadState == "loaded" && !IsMasked;
    public bool CanStart => IsUsable && ActiveState is "inactive" or "failed";
    public bool CanStop => IsUsable && ActiveState == "active";
    public bool CanRestart => IsUsable && ActiveState is "active" or "failed";
    public bool CanEnableAutostart => IsUsable && UnitFileState == "disabled";
    public bool CanDisableAutostart => IsUsable && UnitFileState == "enabled";

    public static ScreensaverServiceStatus Parse(string output)
    {
        var properties = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in output.Split('\n'))
        {
            int separator = line.IndexOf('=');
            if (separator <= 0) continue;
            properties[line[..separator].Trim()] = line[(separator + 1)..].Trim();
        }
        string load = properties.GetValueOrDefault("LoadState", "");
        string active = properties.GetValueOrDefault("ActiveState", "");
        // Reject unrelated output rather than presenting a nonexistent service as stopped.
        if (load.Length == 0 || (load == "loaded" && active.Length == 0))
            throw new InvalidDataException(StudioText.T("systemctl lieferte keinen vollständigen Dienststatus."));
        return new(load, active, properties.GetValueOrDefault("SubState", ""),
            properties.GetValueOrDefault("UnitFileState", ""), properties.GetValueOrDefault("Result", ""));
    }
}

public interface ISystemctlRunner
{
    Task<SystemctlResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken);
}

/// <summary>Only a noninteractive user-session systemctl client is launched;
/// the process never uses a shell or escalates privileges.</summary>
public sealed class SystemctlProcessRunner : ISystemctlRunner
{
    public static ProcessStartInfo CreateStartInfo(IReadOnlyList<string> arguments)
    {
        var info = new ProcessStartInfo("systemctl")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        info.Environment["LC_ALL"] = "C";
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        return info;
    }

    public async Task<SystemctlResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var process = new Process { StartInfo = CreateStartInfo(arguments) };
        if (!process.Start()) throw new InvalidOperationException(StudioText.T("systemctl konnte nicht gestartet werden."));
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token, cancellationToken);
        try
        {
            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Kill only our systemctl client. A submitted systemd job can continue.
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) when (process.HasExited) { }
            await process.WaitForExitAsync().ConfigureAwait(false);
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException(StudioText.T("systemctl antwortet nicht innerhalb von 15 Sekunden. Ein bereits übermittelter Dienstauftrag kann noch laufen."));
        }
        return new(process.ExitCode, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false));
    }
}

public sealed class ScreensaverService(ISystemctlRunner runner)
{
    public const string UnitName = "wl-screensaver.service";

    private static IReadOnlyList<string> ShowArguments() =>
        ["--user", "--no-pager", "--no-ask-password", "show",
         "--property=LoadState,ActiveState,SubState,UnitFileState,Result", UnitName];

    public static IReadOnlyList<string> ActionArguments(ScreensaverServiceAction action)
    {
        // No arbitrary unit names, no --now, and no system-wide operations.
        string verb = action switch
        {
            ScreensaverServiceAction.Start => "start",
            ScreensaverServiceAction.Stop => "stop",
            ScreensaverServiceAction.Restart => "restart",
            ScreensaverServiceAction.EnableAutostart => "enable",
            ScreensaverServiceAction.DisableAutostart => "disable",
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        return ["--user", "--no-pager", "--no-ask-password", verb, UnitName];
    }

    public async Task<ScreensaverServiceStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var response = await runner.RunAsync(ShowArguments(), cancellationToken).ConfigureAwait(false);
        if (response.ExitCode != 0)
        {
            // systemctl may return nonzero for an absent unit, but only accept
            // that interpretation when it explicitly reports LoadState=not-found.
            try
            {
                var parsed = ScreensaverServiceStatus.Parse(response.Output);
                if (parsed.IsMissing) return parsed;
            }
            catch (InvalidDataException) { }
            throw new IOException(response.Diagnostic);
        }
        return ScreensaverServiceStatus.Parse(response.Output);
    }

    public async Task ExecuteAsync(ScreensaverServiceAction action, CancellationToken cancellationToken = default)
    {
        var arguments = ActionArguments(action);
        var response = await runner.RunAsync(arguments, cancellationToken).ConfigureAwait(false);
        if (response.ExitCode != 0) throw new IOException(response.Diagnostic);
    }
}
