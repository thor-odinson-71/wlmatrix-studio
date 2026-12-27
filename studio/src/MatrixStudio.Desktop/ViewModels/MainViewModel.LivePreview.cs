using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MatrixStudio.Core;

namespace MatrixStudio.Desktop.ViewModels;

public sealed partial class MainViewModel
{
    private readonly LivePreviewService _liveService = new();
    private CancellationTokenSource? _liveCancellation;
    private Task _liveTask = Task.CompletedTask;
    private long _liveGeneration;
    private WriteableBitmap? _liveBitmap;
    private bool _shuttingDown;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LivePreviewButtonText))]
    private bool _isLivePreviewEnabled;
    [ObservableProperty] private WriteableBitmap? _livePreviewImage;
    [ObservableProperty] private string _livePreviewStatus = StudioText.T("Live-Vorschau ausgeschaltet.");

    public string LivePreviewButtonText => IsLivePreviewEnabled ? StudioText.T("Live aus") : StudioText.T("Live-Vorschau");
    public event Action? LiveFrameUpdated;

    [RelayCommand]
    private void ToggleLivePreview()
    {
        if (IsBusy || _shuttingDown) return;
        IsLivePreviewEnabled = !IsLivePreviewEnabled;
        ScheduleLivePreview();
    }

    // Always invoked on the UI thread. A replacement waits for the previous
    // renderer to exit, so typing cannot spawn competing preview processes.
    private void ScheduleLivePreview()
    {
        _liveCancellation?.Cancel();
        _liveCancellation = null;
        long generation = ++_liveGeneration;
        LivePreviewImage = null;
        if (_shuttingDown || !IsLivePreviewEnabled)
        {
            LivePreviewStatus = StudioText.T("Live-Vorschau ausgeschaltet.");
            return;
        }
        if (IsBusy)
        {
            LivePreviewStatus = StudioText.T("Während der Vollbildvorschau pausiert.");
            return;
        }
        if (HasValidationError)
        {
            LivePreviewStatus = StudioText.T("Warte auf gültige Einstellungen.");
            return;
        }
        var settings = MakeSettings();
        var cts = new CancellationTokenSource();
        _liveCancellation = cts;
        LivePreviewStatus = StudioText.T("Live-Vorschau wird aktualisiert …");
        _liveTask = RunScheduledAsync(_liveTask, generation, settings, cts);
    }

    private async Task RunScheduledAsync(Task previous, long generation, MatrixSettings settings,
        CancellationTokenSource cts)
    {
        var token = cts.Token;
        try
        {
            await previous;
            await Task.Delay(350, token);
            await _liveService.RunAsync(settings, async (frame, ct) =>
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (ct.IsCancellationRequested || generation != _liveGeneration || _shuttingDown) return;
                    _liveBitmap ??= new WriteableBitmap(
                        new PixelSize(LivePreviewProtocol.Width, LivePreviewProtocol.Height),
                        new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
                    using (var locked = _liveBitmap.Lock())
                    {
                        const int rowSize = LivePreviewProtocol.Width * 4;
                        for (int row = 0; row < LivePreviewProtocol.Height; row++)
                            Marshal.Copy(frame, row * rowSize, IntPtr.Add(locked.Address, row * locked.RowBytes), rowSize);
                    }
                    LivePreviewImage = _liveBitmap;
                    LivePreviewStatus = StudioText.F($"Live · 640 × 360 · max. {Math.Min(settings.Fps, 15)} FPS");
                    LiveFrameUpdated?.Invoke();
                });
            }, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (generation == _liveGeneration && !token.IsCancellationRequested)
                LivePreviewStatus = ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_liveCancellation, cts)) _liveCancellation = null;
            cts.Dispose();
        }
    }

    private async Task PauseLivePreviewAsync()
    {
        ScheduleLivePreview(); // IsBusy is already true.
        await _liveTask;
    }

    public async Task ShutdownLivePreviewAsync()
    {
        _shuttingDown = true;
        IsLivePreviewEnabled = false;
        ScheduleLivePreview();
        await _liveTask;
        // The image was detached before the process was cancelled.
        _liveBitmap?.Dispose();
        _liveBitmap = null;
    }
}
