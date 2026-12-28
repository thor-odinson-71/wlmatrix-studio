using System.Diagnostics;
using System.Text;

namespace MatrixStudio.Core;

public sealed record PreviewResult(int ExitCode, bool TimedOut, bool Cancelled, string Output);

/// <summary>Runs a separate renderer process against a temporary config file.
/// Does not edit the installed config or control any already running process.</summary>
public sealed class PreviewService
{
    public static ProcessStartInfo CreateStartInfo(string renderer, string configPath, string workingDirectory)
    {
        var info = new ProcessStartInfo(renderer)
        {
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
            WorkingDirectory = workingDirectory
        };
        info.ArgumentList.Add("--config");
        info.ArgumentList.Add(configPath);
        return info;
    }

    public async Task<PreviewResult> RunAsync(MatrixSettings settings, CancellationToken cancellationToken = default)
    {
        settings.Validate();
        cancellationToken.ThrowIfCancellationRequested();
        string renderer = StudioPaths.FindRenderer() ?? throw new FileNotFoundException(StudioText.T("wlmatrix wurde nicht gefunden."));
        var temp = Directory.CreateTempSubdirectory("matrix-studio-");
        try
        {
            string config = System.IO.Path.Combine(temp.FullName, "config.toml");
            await File.WriteAllTextAsync(config, ConfigDocument.RenderPreview(settings), new UTF8Encoding(false), cancellationToken);
            using var process = new Process { StartInfo = CreateStartInfo(renderer, config, StudioPaths.Home) };
            if (!process.Start()) throw new InvalidOperationException(StudioText.T("wlmatrix konnte nicht gestartet werden."));
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellationToken);
            bool timedOut = false, cancelled = false;
            try { await process.WaitForExitAsync(linked.Token); }
            catch (OperationCanceledException)
            {
                cancelled = cancellationToken.IsCancellationRequested;
                timedOut = !cancelled && timeout.IsCancellationRequested;
                // Only terminate the preview process we created.
                try { if (!process.HasExited) process.Kill(); }
                catch (InvalidOperationException) { }
                await process.WaitForExitAsync();
            }
            var output = (await stdout + "\n" + await stderr).Trim();
            return new(process.ExitCode, timedOut, cancelled, output);
        }
        finally
        {
            try { temp.Delete(true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
