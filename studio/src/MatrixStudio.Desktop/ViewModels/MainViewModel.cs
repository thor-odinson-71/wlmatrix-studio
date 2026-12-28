using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MatrixStudio.Core;

namespace MatrixStudio.Desktop.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly ConfigStore _store;
    private readonly PreviewService _preview;
    private ConfigSnapshot? _snapshot;
    private bool _loading;
    private static string All => StudioText.T("Alle Monitore");
    private static string Active => StudioText.T("Aktiver Monitor");
    private static string Custom => StudioText.T("Benutzerdefiniert");
    private static readonly HashSet<string> EditableProperties = new(StringComparer.Ordinal)
    {
        nameof(IdleSeconds), nameof(SelectedMonitor), nameof(Fps), nameof(FontSize),
        nameof(SpeedMin), nameof(SpeedMax), nameof(Depth), nameof(Glow),
        nameof(SelectedColor), nameof(CustomColor), nameof(SelectedCharset), nameof(CustomCharset),
        nameof(FontPath), nameof(MaskPath), nameof(MaskText), nameof(MaskIntensity), nameof(MaskContrast)
    };

    public MainViewModel(ConfigStore store, PreviewService preview)
    {
        _store = store;
        _preview = preview;
        PropertyChanged += (_, e) =>
        {
            if (_loading || e.PropertyName is null || !EditableProperties.Contains(e.PropertyName)) return;
            IsDirty = true;
            UpdateValidation();
        };
        LoadFromDisk();
        InitializeProfiles();
    }

    public string ConfigPath => _store.Path;
    public string RendererPath => StudioPaths.FindRenderer() ?? StudioText.T("Nicht gefunden");
    public IReadOnlyList<string> MonitorOptions { get; } = [All, Active];
    public IReadOnlyList<string> ColorOptions { get; } = [.. ColorCatalog.Names.Select(code => StudioText.PaletteLabel(code)), Custom];
    public IReadOnlyList<string> CharsetOptions { get; } = [.. ColorCatalog.Charsets.Select(code => StudioText.CharsetLabel(code)), Custom];
    // Until the native Windows integration is connected, do not expose Linux-only controls.
    public bool SupportsLinuxIdleService => StudioPaths.SupportsLinuxIdleService;
    public bool SupportsImmediateStart => ImmediateScreensaverService.IsSupported;
    public bool CanEdit => !IsBusy;
    public bool CanSave => !IsBusy && !HasValidationError && _snapshot is not null;
    public bool CanPreview => !IsBusy && !HasValidationError;
    public bool HasValidationError => !string.IsNullOrEmpty(ValidationMessage);
    public bool HasLoadWarnings => !string.IsNullOrEmpty(LoadWarnings);
    public bool IsCustomColor => SelectedColor == Custom;
    public bool IsCustomCharset => SelectedCharset == Custom;
    public bool HasPreviewOutput => !string.IsNullOrWhiteSpace(PreviewOutput);
    public string DraftStatus => IsDirty ? StudioText.T("Nicht gespeichert") : StudioText.T("Konfiguration geladen");
    public IBrush ColorSwatch => ColorCatalog.TryResolve(IsCustomColor ? CustomColor : StudioText.PaletteCode(SelectedColor), out _, out var hex)
        ? new SolidColorBrush(Color.Parse(hex)) : new SolidColorBrush(Color.Parse("#55636A"));

    [ObservableProperty] private string _idleSeconds = "300";
    [ObservableProperty] private string _selectedMonitor = All;
    [ObservableProperty] private string _fps = "30";
    [ObservableProperty] private string _fontSize = "26";
    [ObservableProperty] private string _speedMin = "6";
    [ObservableProperty] private string _speedMax = "24";
    [ObservableProperty] private string _depth = "1";
    [ObservableProperty] private bool _glow;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomColor))]
    [NotifyPropertyChangedFor(nameof(ColorSwatch))]
    private string _selectedColor = StudioText.PaletteLabel("green");
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ColorSwatch))]
    private string _customColor = "#00FF28";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomCharset))]
    private string _selectedCharset = StudioText.CharsetLabel("ascii");
    [ObservableProperty] private string _customCharset = "01";
    [ObservableProperty] private string _fontPath = "";
    [ObservableProperty] private string _maskPath = "";
    [ObservableProperty] private string _maskText = "";
    [ObservableProperty] private string _maskIntensity = Format(0.85m);
    [ObservableProperty] private string _maskContrast = "0";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DraftStatus))]
    private bool _isDirty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    [NotifyPropertyChangedFor(nameof(CanPreview))]
    private bool _isBusy;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationError))]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    [NotifyPropertyChangedFor(nameof(CanPreview))]
    private string _validationMessage = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLoadWarnings))]
    private string _loadWarnings = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreviewOutput))]
    private string _previewOutput = "";
    [ObservableProperty] private string _statusMessage = StudioText.T("Konfiguration wird geladen …");

    private static string Format(decimal value) => value.ToString("0.############################", CultureInfo.CurrentCulture);

    private void Display(MatrixSettings s)
    {
        _loading = true;
        try
        {
            IdleSeconds = Format(s.IdleSeconds);
            SelectedMonitor = s.Monitors == "active" ? Active : All;
            Fps = Format(s.Fps);
            FontSize = Format(s.FontSize);
            SpeedMin = Format(s.SpeedMin);
            SpeedMax = Format(s.SpeedMax);
            Depth = Format(s.Depth);
            Glow = s.Glow;
            SelectedColor = ColorCatalog.Names.Contains(s.Color) ? StudioText.PaletteLabel(s.Color) : Custom;
            if (IsCustomColor) CustomColor = s.Color;
            SelectedCharset = ColorCatalog.Charsets.Contains(s.Charset) ? StudioText.CharsetLabel(s.Charset) : Custom;
            if (IsCustomCharset) CustomCharset = s.Charset;
            FontPath = s.FontPath;
            MaskPath = s.MaskPath;
            MaskText = s.MaskText;
            MaskIntensity = Format(s.MaskIntensity);
            MaskContrast = Format(s.MaskContrast);
        }
        finally { _loading = false; }
        UpdateValidation();
    }

    private MatrixSettings MakeSettings()
    {
        string? color = IsCustomColor ? CustomColor : StudioText.PaletteCode(SelectedColor);
        if (!ColorCatalog.TryResolve(color, out string canonical, out _))
            throw new ArgumentException(StudioText.T("Bitte eine gültige Farbe eingeben (#RRGGBB oder #RRGGBB/#RRGGBB)."));
        var settings = new MatrixSettings
        {
            IdleSeconds = NumberText.Parse(IdleSeconds, StudioText.T("Aktivierungszeit")),
            Monitors = SelectedMonitor == Active ? "active" : "all",
            Fps = NumberText.ParseInteger(Fps, StudioText.T("Bildrate")),
            FontSize = NumberText.Parse(FontSize, StudioText.T("Zeichengröße")),
            SpeedMin = NumberText.Parse(SpeedMin, StudioText.T("Minimale Geschwindigkeit")),
            SpeedMax = NumberText.Parse(SpeedMax, StudioText.T("Maximale Geschwindigkeit")),
            Depth = NumberText.ParseInteger(Depth, StudioText.T("Tiefenebenen")),
            Glow = Glow,
            Color = canonical,
            Charset = (IsCustomCharset ? CustomCharset : StudioText.CharsetCode(SelectedCharset)) ?? "",
            FontPath = FontPath ?? "",
            MaskPath = MaskPath ?? "",
            MaskText = MaskText ?? "",
            MaskIntensity = NumberText.Parse(MaskIntensity, StudioText.T("Maskenintensität")),
            MaskContrast = NumberText.Parse(MaskContrast, StudioText.T("Maskenkontrast"))
        };
        settings.Validate();
        return settings;
    }

    private void UpdateValidation()
    {
        try { _ = MakeSettings(); ValidationMessage = ""; }
        catch (ArgumentException e) { ValidationMessage = e.Message; }
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(CanPreview));
        ScheduleLivePreview();
    }

    private void LoadFromDisk()
    {
        try
        {
            _snapshot = _store.Load();
            Display(_snapshot.Settings);
            LoadWarnings = string.Join("\n", _snapshot.Warnings);
            IsDirty = false;
            StatusMessage = _snapshot.OriginalText is null
                ? StudioText.T("Noch keine Konfigurationsdatei – Standardwerte wurden geladen.")
                : StudioText.T("Vorhandene wlmatrix-Konfiguration geladen.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            StatusMessage = StudioText.T("Laden fehlgeschlagen: ") + e.Message;
        }
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(RendererPath));
    }

    [RelayCommand]
    private void Reload()
    {
        if (!IsBusy) LoadFromDisk();
    }

    [RelayCommand]
    private void RestoreDefaults()
    {
        if (IsBusy) return;
        Display(MatrixSettings.Defaults);
        IsDirty = true;
        StatusMessage = StudioText.T("Werkseinstellungen als Entwurf übernommen. Noch nicht gespeichert.");
    }

    [RelayCommand]
    private void Classic()
    {
        if (IsBusy) return;
        SelectedCharset = StudioText.CharsetLabel("ascii");
        Glow = false;
        StatusMessage = StudioText.T("Classic: ASCII und ohne Glühen (Entwurf).");
    }

    [RelayCommand]
    private void Neo()
    {
        if (IsBusy) return;
        SelectedCharset = StudioText.CharsetLabel("katakana");
        Glow = true;
        StatusMessage = StudioText.T("Neo: Katakana und Glühen (Entwurf).");
    }

    [RelayCommand]
    private void Save()
    {
        if (!CanSave || _snapshot is null) return;
        try
        {
            var saved = _store.Save(_snapshot, MakeSettings());
            _snapshot = saved.Snapshot;
            Display(_snapshot.Settings);
            LoadWarnings = string.Join("\n", _snapshot.Warnings);
            IsDirty = false;
            StatusMessage = saved.Changed
                ? StudioText.T("Gespeichert. Die Änderungen gelten beim nächsten Start.") +
                  (saved.BackupPath is null ? "" : StudioText.T(" Sicherung: ") + System.IO.Path.GetFileName(saved.BackupPath))
                : StudioText.T("Keine Änderungen zu speichern.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            StatusMessage = StudioText.T("Speichern fehlgeschlagen: ") + e.Message;
        }
    }

    [RelayCommand]
    private async Task PreviewAsync(CancellationToken cancellationToken)
    {
        if (!CanPreview) return;
        try
        {
            var settings = MakeSettings();
            IsBusy = true;
            await PauseLivePreviewAsync();
            cancellationToken.ThrowIfCancellationRequested();
            PreviewOutput = "";
            StatusMessage = StudioText.T("Vollbildvorschau läuft. Mit Maus oder Tastatur beenden; automatischer Stopp nach 60 Sekunden.");
            var result = await _preview.RunAsync(settings, cancellationToken);
            PreviewOutput = result.Output;
            StatusMessage = result.Cancelled ? StudioText.T("Vorschau beendet.")
                : result.TimedOut ? StudioText.T("Vorschau nach 60 Sekunden beendet.")
                : OperatingSystem.IsWindows() && result.ExitCode == ImmediateScreensaverService.AlreadyRunningExitCode ? StudioText.T("Der Screensaver läuft bereits.")
                : result.ExitCode == 0 ? StudioText.T("Vorschau beendet. Konfiguration blieb unverändert.")
                : StudioText.F($"Vorschau mit Fehlercode {result.ExitCode} beendet. Details siehe Ausgabe.");
        }
        catch (OperationCanceledException) { StatusMessage = StudioText.T("Vorschau abgebrochen."); }
        catch (Exception e) { StatusMessage = StudioText.T("Vorschau fehlgeschlagen: ") + e.Message; }
        finally { IsBusy = false; ScheduleLivePreview(); }
    }

    [RelayCommand]
    public void StopPreview()
    {
        PreviewCommand.Cancel();
        StartActiveScreensaverCommand.Cancel();
    }

    public void ReportFilePickerError(string message) => StatusMessage = message;
}
