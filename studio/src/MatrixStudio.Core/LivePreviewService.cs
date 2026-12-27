using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;

namespace MatrixStudio.Core;

public static class LivePreviewProtocol
{
    public const int Width = 640;
    public const int Height = 360;
    public const int FrameSize = Width * Height * 4;

    public static void ValidateHeader(ReadOnlySpan<byte> header)
    {
        if (header.Length != 12 || !header[..4].SequenceEqual("WLMP"u8) ||
            BinaryPrimitives.ReadUInt32LittleEndian(header[4..8]) != Width ||
            BinaryPrimitives.ReadUInt32LittleEndian(header[8..12]) != Height)
            throw new InvalidDataException(StudioText.T("Unbekanntes Vorschauformat. wlmatrix MS04 wird benötigt."));
    }

    public static async Task ReadHeaderAsync(Stream stream, CancellationToken token)
    {
        var header = new byte[12];
        await stream.ReadExactlyAsync(header, token).ConfigureAwait(false);
        ValidateHeader(header);
    }

    public static async Task ReadFrameAsync(Stream stream, byte[] buffer, CancellationToken token)
    {
        if (buffer.Length != FrameSize) throw new ArgumentException(StudioText.T("Falsche Framegröße."), nameof(buffer));
        await stream.ReadExactlyAsync(buffer, token).ConfigureAwait(false);
    }
}

/// <summary>Reads actual renderer pixels, never opens a fullscreen window.
/// The frame buffer is reused only after the awaited consumer has finished copying it.</summary>
public sealed class LivePreviewService
{
    public static ProcessStartInfo CreateStartInfo(string renderer, string config, string workingDirectory)
    {
        var info = PreviewService.CreateStartInfo(renderer, config, workingDirectory);
        info.ArgumentList.Add("--preview-stream");
        return info;
    }

    public async Task RunAsync(MatrixSettings settings, Func<byte[], CancellationToken, Task> consume,
        CancellationToken token)
    {
        settings.Validate();
        token.ThrowIfCancellationRequested();
        string renderer = StudioPaths.FindRenderer() ?? throw new FileNotFoundException(StudioText.T("wlmatrix wurde nicht gefunden."));
        var temp = Directory.CreateTempSubdirectory("matrix-studio-live-");
        try
        {
            string config = Path.Combine(temp.FullName, "config.toml");
            await File.WriteAllTextAsync(config, ConfigDocument.RenderPreview(settings), new UTF8Encoding(false), token)
                .ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            using var process = new Process { StartInfo = CreateStartInfo(renderer, config, StudioPaths.Home) };
            if (!process.Start()) throw new InvalidOperationException(StudioText.T("wlmatrix konnte nicht gestartet werden."));
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            using var stopRegistration = token.Register(() => TryTerminate(process));
            Exception? failure = null;
            try
            {
                Stream stream = process.StandardOutput.BaseStream;
                await ReadWithDeadlineAsync(process, ct => LivePreviewProtocol.ReadHeaderAsync(stream, ct), token)
                    .ConfigureAwait(false);
                var frame = new byte[LivePreviewProtocol.FrameSize];
                while (true)
                {
                    await ReadWithDeadlineAsync(process, ct => LivePreviewProtocol.ReadFrameAsync(stream, frame, ct), token)
                        .ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    await consume(frame, token).ConfigureAwait(false);
                }
            }
            catch (Exception ex) { failure = ex; }
            finally
            {
                TryTerminate(process);
                await process.WaitForExitAsync().ConfigureAwait(false);
            }
            string diagnostics = (await stderr.ConfigureAwait(false)).Trim();
            token.ThrowIfCancellationRequested();
            string detail = failure?.Message ?? StudioText.T("Der Renderer hat den Datenstrom beendet.");
            throw new IOException(StudioText.T("Live-Vorschau beendet. Prüfe wlmatrix MS04. ") + detail +
                (diagnostics.Length == 0 ? "" : " " + diagnostics), failure);
        }
        finally
        {
            try { temp.Delete(true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static void TryTerminate(Process process)
    {
        try { if (!process.HasExited) process.Kill(); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) when (process.HasExited) { }
    }

    private static async Task ReadWithDeadlineAsync(Process process, Func<CancellationToken, Task> read,
        CancellationToken sessionToken)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        // Closing the child also unblocks pipes on platforms where an outstanding
        // read does not respond immediately to CancellationToken.
        using var stop = deadline.Token.Register(() => TryTerminate(process));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token, sessionToken);
        try { await read(linked.Token).ConfigureAwait(false); }
        catch (Exception ex) when (deadline.IsCancellationRequested && !sessionToken.IsCancellationRequested)
        {
            throw new TimeoutException(StudioText.T("Der Renderer liefert keine Vorschau innerhalb von 15 Sekunden."), ex);
        }
    }
}
