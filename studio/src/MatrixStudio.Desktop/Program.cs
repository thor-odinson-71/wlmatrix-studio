using Avalonia;
using MatrixStudio.Core;
using System.Globalization;

namespace MatrixStudio.Desktop;

internal static class Program
{
    internal static StudioInstanceGate? Instance { get; private set; }
    internal static bool StartInBackground { get; private set; }

    [STAThread]
    public static void Main(string[] args)
    {
        if (OperatingSystem.IsWindows() && args.Length == 1 &&
            args[0] is "--installer-check-uninstall" or "--installer-remove-autostart")
        {
            Environment.ExitCode = WindowsInstallRegistration.Check(AppContext.BaseDirectory,
                args[0] == "--installer-remove-autostart");
            return;
        }
        // Existence of this session-local object tells Setup that Studio is running.
        using var installerGuard = OperatingSystem.IsWindows()
            ? new Mutex(false, @"Local\MatrixScreensaverStudio.StudioProcess.v1")
            : null;
        string language = StudioText.ResolveLanguage(CultureInfo.CurrentUICulture.Name);
        try
        {
            string configDir = Path.GetDirectoryName(StudioPaths.DefaultConfigPath())!;
            var preferences = new StudioPreferencesStore(Path.Combine(configDir, "studio-settings.json")).Load();
            language = preferences.Preferences.Language ?? language;
        }
        catch (Exception ex) when (ex is IOException || ex is InvalidDataException ||
                                   ex is UnauthorizedAccessException || ex is ArgumentException)
        {
            // The settings panel reports unreadable settings without replacing them.
        }
        StudioText.Initialize(language);
        var culture = StudioText.CultureFor(language);
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        StartInBackground = args.Contains("--background", StringComparer.Ordinal);
        string[] forwarded = args.Where(a => a != "--background").ToArray();
        if (StudioPaths.SupportsInstanceGate)
        {
            string directory = StudioInstanceGate.DefaultDirectory;
            using var instance = StudioInstanceGate.TryAcquire(directory);
            if (instance is null)
            {
                if (!StartInBackground) StudioInstanceGate.RequestShow(directory);
                return;
            }
            Instance = instance;
            try { BuildAvaloniaApp().StartWithClassicDesktopLifetime(forwarded); }
            finally { Instance = null; }
        }
        else BuildAvaloniaApp().StartWithClassicDesktopLifetime(forwarded);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .WithInterFont()
        .LogToTrace();
}
