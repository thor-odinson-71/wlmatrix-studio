using System.Globalization;

namespace MatrixStudio.Core;

public sealed record StudioLanguageOption(string Code, string NativeName)
{
    public override string ToString() => NativeName;
}

/// <summary>UI locale selected once at process startup. Stored configuration identifiers
/// and profile names remain invariant; no process-global culture changes during editing.</summary>
public static partial class StudioText
{
    private static string _language = "de";
    public static string Language => _language;
    public static IReadOnlyList<StudioLanguageOption> Languages { get; } =
        Array.AsReadOnly(new StudioLanguageOption[] { new("de", "Deutsch"), new("en", "English"), new("es", "Español") });

    public static bool IsSupported(string? code) => code is "de" or "en" or "es";

    public static string ResolveLanguage(string? systemLanguage)
    {
        string code = (systemLanguage ?? "").Split('-', '_')[0].ToLowerInvariant();
        return IsSupported(code) ? code : "en";
    }

    public static CultureInfo CultureFor(string language) => CultureInfo.GetCultureInfo(ResolveLanguage(language) switch
    {
        "de" => "de-DE",
        "es" => "es-ES",
        _ => "en-GB"
    });

    public static void Initialize(string language) => _language = ResolveLanguage(language);

    public static string Translate(string german, string language)
    {
        if (!Catalogue.TryGetValue(german, out var item)) return german;
        return ResolveLanguage(language) switch { "en" => item.En, "es" => item.Es, _ => german };
    }

    public static string T(string german) => Translate(german, _language);
    public static string F(FormattableString german) =>
        string.Format(CultureFor(_language), T(german.Format), german.GetArguments());
    public static IReadOnlyCollection<string> Keys => Catalogue.Keys.ToArray();

    private static readonly IReadOnlyDictionary<string, string> Colours = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["green"] = "Grün", ["blue"] = "Blau", ["cyan"] = "Cyan", ["ice"] = "Eisblau",
        ["purple"] = "Violett", ["magenta"] = "Magenta", ["pink"] = "Rosa", ["red"] = "Rot",
        ["orange"] = "Orange", ["amber"] = "Bernstein", ["gold"] = "Gold", ["lime"] = "Limette",
        ["white"] = "Weiß"
    };
    private static readonly IReadOnlyDictionary<string, string> CharacterSets = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["ascii"] = "ASCII", ["alnum"] = "Alphanumerisch", ["binary"] = "Binär",
        ["digits"] = "Ziffern", ["katakana"] = "Katakana"
    };
    public static string PaletteLabel(string code, string? language = null) =>
        Translate(Colours.GetValueOrDefault(code, code), language ?? _language);
    public static string? PaletteCode(string? label, string? language = null) =>
        Colours.Keys.FirstOrDefault(k => PaletteLabel(k, language) == label);
    public static string CharsetLabel(string code, string? language = null) =>
        Translate(CharacterSets.GetValueOrDefault(code, code), language ?? _language);
    public static string? CharsetCode(string? label, string? language = null) =>
        CharacterSets.Keys.FirstOrDefault(k => CharsetLabel(k, language) == label);
}
