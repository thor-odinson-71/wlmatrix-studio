using Avalonia.Controls;
using Avalonia.Threading;
using MatrixStudio.Core;
using MatrixStudio.Desktop.ViewModels;

namespace MatrixStudio.Desktop.Views;

public partial class ServicePanel : UserControl
{
    private readonly ServicePanelViewModel _vm = new(new ScreensaverService(new SystemctlProcessRunner()));
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(5) };

    public ServicePanelViewModel ViewModel => _vm;
    private bool _backgroundMonitoring;

    public void BeginBackgroundMonitoring()
    {
        if (!StudioPaths.SupportsLinuxIdleService) return;
        _backgroundMonitoring = true;
        _vm.Attach();
        _timer.Start();
        _ = _vm.RefreshAsync();
    }

    public void EndBackgroundMonitoring()
    {
        _backgroundMonitoring = false;
        _timer.Stop();
        _vm.Detach();
    }

    public ServicePanel()
    {
        InitializeComponent();
        DataContext = _vm;
        IsVisible = StudioPaths.SupportsLinuxIdleService;
        if (!IsVisible) return;
        _timer.Tick += async (_, _) => await _vm.RefreshAsync();
        AttachedToVisualTree += async (_, _) =>
        {
            _vm.Attach();
            _timer.Start();
            await _vm.RefreshAsync();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            if (_backgroundMonitoring) return;
            _timer.Stop();
            _vm.Detach();
        };
    }
}
