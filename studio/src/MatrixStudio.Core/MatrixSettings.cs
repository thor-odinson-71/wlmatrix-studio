using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MatrixStudio.Core;

public sealed record MatrixSettings
{
    public decimal IdleSeconds { get; init; } = 300m;
    public string Monitors { get; init; } = "all";
    public int Fps { get; init; } = 30;
    public decimal FontSize { get; init; } = 26m;
    public decimal SpeedMin { get; init; } = 6m;
    public decimal SpeedMax { get; init; } = 24m;
    public int Depth { get; init; } = 1;
    public bool Glow { get; init; }
    public string Color { get; init; } = "green";
    public string Charset { get; init; } = "ascii";
    public string FontPath { get; init; } = "";
    public string MaskPath { get; init; } = "";
    public string MaskText { get; init; } = "";
    public decimal MaskIntensity { get; init; } = 0.85m;
    public decimal MaskContrast { get; init; }

    public static MatrixSettings Defaults => new();

    public void Validate()
    {
        if (IdleSeconds is < 1m or > 86400m || IdleSeconds * 1000m != decimal.Truncate(IdleSeconds * 1000m))
            throw new ArgumentException(StudioText.T("Aktivierungszeit: 1–86.400 Sekunden, höchstens drei Nachkommastellen."));
        if (Monitors is not ("all" or "active"))
            throw new ArgumentException(StudioText.T("Bitte einen gültigen Monitormodus auswählen."));
        if (Fps is < 1 or > 240)
            throw new ArgumentException(StudioText.T("Bildrate: 1–240 FPS."));
        if (FontSize is < 4m or > 256m)
            throw new ArgumentException(StudioText.T("Zeichengröße: 4–256 Pixel."));
        if (SpeedMin < 0.5m || SpeedMax > 1000m || SpeedMax < SpeedMin)
            throw new ArgumentException(StudioText.T("Fallgeschwindigkeit: 0,5–1.000, Maximum darf nicht kleiner als Minimum sein."));
        if (Depth is < 1 or > 4)
            throw new ArgumentException(StudioText.T("Tiefenebenen: 1–4."));
        if (!ColorCatalog.TryResolve(Color, out _, out _))
            throw new ArgumentException(StudioText.T("Farbe: Palette, #RRGGBB oder #RRGGBB/#RRGGBB (Kopf/Spur)."));
        RequireFlatText(Charset, StudioText.T("Zeichensatz"));
        int runeCount = 0;
        foreach (var rune in Charset.EnumerateRunes()) runeCount++;
        if (runeCount is < 1 or > 256)
            throw new ArgumentException(StudioText.T("Der Zeichensatz muss 1–256 Zeichen enthalten."));
        RequireFlatText(FontPath, StudioText.T("Schriftdatei"));
        RequireFlatText(MaskPath, StudioText.T("Bildmaske"));
        RequireFlatText(MaskText, StudioText.T("Maskentext"));
        if (MaskIntensity is < 0m or > 1m || MaskContrast is < 0m or > 1m)
            throw new ArgumentException(StudioText.T("Maskenintensität und -kontrast: 0–1."));
    }

    private static void RequireFlatText(string value, string label)
    {
        // wlmatrix implements a flat TOML subset without string escaping.
        if (value is null || value.Contains('"') || value.Any(char.IsControl))
            throw new ArgumentException(StudioText.F($"{label}: Anführungszeichen und Steuerzeichen werden vom Renderer nicht unterstützt."));
    }
}

public static partial class ColorCatalog
{
    // Exact palette names/aliases and trail colours from wlmatrix 0.8.0+ms01.
    private static readonly (string Name, string Trail, string? Alias)[] Palette =
    [
        ("green", "#00FF28", "matrix"), ("blue", "#286EFF", null),
        ("cyan", "#00FFD2", null), ("ice", "#8CC8FF", null),
        ("purple", "#C800FF", "violet"), ("magenta", "#FF0096", null),
        ("pink", "#FF5AAA", null), ("red", "#FF2828", "crimson"),
        ("orange", "#FF6E00", null), ("amber", "#FFB000", null),
        ("gold", "#FFD700", "yellow"), ("lime", "#A0FF00", null),
        ("white", "#AAAAAA", "mono")
    ];

    public static IReadOnlyList<string> Names { get; } = Array.AsReadOnly(Palette.Select(p => p.Name).ToArray());
    public static IReadOnlyList<string> Charsets { get; } = Array.AsReadOnly(new[] { "ascii", "alnum", "binary", "digits", "katakana" });

    public static bool TryResolve(string? value, out string canonical, out string trailHex)
    {
        string input = value?.Trim() ?? "";
        foreach (var p in Palette)
            if (string.Equals(input, p.Name, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(input, p.Alias, StringComparison.OrdinalIgnoreCase))
            {
                canonical = p.Name;
                trailHex = p.Trail;
                return true;
            }

        string[] pieces = input.Split('/');
        if ((pieces.Length is 1 or 2) && pieces.All(p => HexPart().IsMatch(p.Trim())))
        {
            string Format(string p) => "#" + p.Trim().TrimStart('#').ToUpperInvariant();
            canonical = string.Join("/", pieces.Select(Format));
            trailHex = Format(pieces[^1]);
            return true;
        }

        canonical = "";
        trailHex = "";
        return false;
    }

    [GeneratedRegex(@"\A#?[a-fA-F0-9]{6}\z", RegexOptions.CultureInvariant)]
    private static partial Regex HexPart();
}

public static class NumberText
{
    public static decimal Parse(string? text, string label, CultureInfo? culture = null)
    {
        // Accept local decimal separator or invariant dot, but never grouping.
        if (decimal.TryParse(text, NumberStyles.Float, culture ?? CultureInfo.CurrentCulture, out var value) ||
            decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            return value;
        throw new ArgumentException(StudioText.F($"{label}: Bitte eine gültige Zahl eingeben."));
    }

    public static int ParseInteger(string? text, string label, CultureInfo? culture = null)
    {
        decimal value = Parse(text, label, culture);
        if (decimal.Truncate(value) != value || value is < int.MinValue or > int.MaxValue)
            throw new ArgumentException(StudioText.F($"{label}: Bitte eine ganze Zahl eingeben."));
        return (int)value;
    }
}
