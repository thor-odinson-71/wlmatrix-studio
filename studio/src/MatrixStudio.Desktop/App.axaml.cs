using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using MatrixStudio.Core;
using MatrixStudio.Desktop.ViewModels;

namespace MatrixStudio.Desktop;

public partial class App : Application
{
    internal Integration.StudioHost? Host { get; private set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var vm = new MainViewModel(new ConfigStore(StudioPaths.DefaultConfigPath()), new PreviewService());
            var window = new MainWindow { DataContext = vm };
            Host = new Integration.StudioHost(this, desktop, window, vm, Program.Instance, Program.StartInBackground);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
