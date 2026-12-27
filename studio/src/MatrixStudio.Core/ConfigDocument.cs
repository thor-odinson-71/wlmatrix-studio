using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MatrixStudio.Core;

public sealed record ParsedConfig(MatrixSettings Settings, IReadOnlyList<string> Warnings);

/// <summary>Reads the renderer's flat TOML dialect, not general TOML. Order matters:
/// style and speed are applied immediately, while the idle daemon uses the first idle_ms.</summary>
public static partial class ConfigDocument
{
    private const string Begin = "# --- Matrix Screensaver Studio: Einstellungen ---";
    private const string End = "# --- Ende Matrix Screensaver Studio ---";
    private static readonly HashSet<string> Managed = new(StringComparer.Ordinal)
    {
        "idle_ms", "monitors", "fps", "font_size", "font-size", "speed_min", "speed_max", "speed",
        "color", "charset", "font", "glow", "depth", "style", "mask", "mask_text", "mask-text",
        "mask_intensity", "mask-intensity", "mask_contrast", "mask-contrast"
    };

    private sealed record Entry(string Key, string Value, string? Comment);

    private static Entry? ReadEntry(string line)
    {
        string trimmed = line.Trim();
        if (trimmed.Length == 0 || trimmed.StartsWith('#') || trimmed.StartsWith('['))
            return null;
        int eq = trimmed.IndexOf('=');
        if (eq < 0) return null;
        string key = trimmed[..eq].Trim();
        string rest = trimmed[(eq + 1)..].Trim();
        if (rest.StartsWith('"'))
        {
            int end = rest.IndexOf('"', 1);
            // Precisely the flat renderer behavior: no backslash escapes.
            if (end < 0) return new(key, rest[1..], null);
            string suffix = rest[(end + 1)..];
            int hash = suffix.IndexOf('#');
            return new(key, rest[1..end], hash >= 0 ? suffix[hash..] : null);
        }
        int comment = rest.IndexOf('#');
        return comment < 0 ? new(key, rest, null) : new(key, rest[..comment].Trim(), rest[comment..]);
    }

    private static IEnumerable<string> Lines(string text)
    {
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
            yield return line;
    }

    public static ParsedConfig Parse(string? text)
    {
        var settings = MatrixSettings.Defaults;
        var warnings = new List<string>();
        bool idleSeen = false;
        int lineNo = 0;
        foreach (string line in Lines(text ?? ""))
        {
            lineNo++;
            // The upstream shell daemon uses the first line matching ^\s*idle_ms,
            // then extracts the first digit sequence. Keep that precedence.
            if (!idleSeen && IdleLine().IsMatch(line))
            {
                idleSeen = true;
                var number = Digits().Match(line);
                if (number.Success && long.TryParse(number.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var ms))
                    settings = settings with { IdleSeconds = ms / 1000m };
                else warnings.Add(StudioText.F($"Zeile {lineNo}: Ungültige Aktivierungszeit; Standard wird angezeigt."));
            }

            var entry = ReadEntry(line);
            if (entry is null || !Managed.Contains(entry.Key)) continue;
            try
            {
                settings = Apply(settings, entry);
            }
            catch (FormatException)
            {
                warnings.Add(StudioText.F($"Zeile {lineNo}: Ungültiger Wert für {entry.Key}; letzter gültiger Wert wird angezeigt."));
            }
            // Rust applies this normalization after EACH setting.
            if (settings.SpeedMin > settings.SpeedMax)
                settings = settings with { SpeedMin = settings.SpeedMax, SpeedMax = settings.SpeedMin };
            settings = settings with { SpeedMin = Math.Max(0.5m, settings.SpeedMin) };
        }
        try { settings.Validate(); }
        catch (ArgumentException e) { warnings.Add(e.Message + StudioText.T(" Bitte vor dem Speichern korrigieren.")); }
        return new(settings, warnings.AsReadOnly());
    }

    private static MatrixSettings Apply(MatrixSettings s, Entry e)
    {
        string v = e.Value;
        decimal Number() => decimal.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            ? number : throw new FormatException();
        int Integer() => int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
            ? number : throw new FormatException();

        switch (e.Key)
        {
            case "idle_ms": return s;
            case "monitors":
                string mode = v.Trim().ToLowerInvariant();
                return mode is "all" or "active" ? s with { Monitors = mode } : throw new FormatException();
            case "fps":
                if (!ulong.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var fps))
                    throw new FormatException();
                return s with { Fps = (int)Math.Clamp(fps, 1UL, 240UL) };
            case "font-size": case "font_size":
                decimal size = Number();
                return size >= 4 ? s with { FontSize = size } : throw new FormatException();
            case "speed_min": return s with { SpeedMin = Number() };
            case "speed_max": return s with { SpeedMax = Number() };
            case "speed":
                int dash = v.IndexOf('-');
                if (dash >= 0)
                {
                    if (!decimal.TryParse(v[..dash].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var min) ||
                        !decimal.TryParse(v[(dash + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var max))
                        throw new FormatException();
                    return s with { SpeedMin = min, SpeedMax = max };
                }
                decimal speed = Number();
                return s with { SpeedMin = speed * 0.4m, SpeedMax = speed };
            case "color":
                return ColorCatalog.TryResolve(v, out string canonical, out _) ? s with { Color = canonical } : throw new FormatException();
            case "charset":
                string charset = v.ToLowerInvariant();
                return s with { Charset = v.Length == 0 ? "ascii" : ColorCatalog.Charsets.Contains(charset) ? charset : v };
            case "font": return s with { FontPath = v };
            case "glow": return s with { Glow = v.Trim().ToLowerInvariant() is "1" or "true" or "yes" or "on" };
            case "depth":
                int depth = Integer();
                if (depth < 0) throw new FormatException();
                return s with { Depth = Math.Clamp(depth, 1, 4) };
            case "style":
                return v.Trim().ToLowerInvariant() switch
                {
                    "neo" => s with { Glow = true, Charset = "katakana" },
                    "classic" or "matrix" => s with { Glow = false },
                    _ => throw new FormatException()
                };
            case "mask": return s with { MaskPath = v };
            case "mask_text": case "mask-text": return s with { MaskText = v };
            case "mask_intensity": case "mask-intensity": return s with { MaskIntensity = Math.Clamp(Number(), 0m, 1m) };
            case "mask_contrast": case "mask-contrast": return s with { MaskContrast = Math.Clamp(Number(), 0m, 1m) };
            default: return s;
        }
    }

    private static string N(decimal x) => x.ToString("0.############################", CultureInfo.InvariantCulture);
    private static string Q(string value) => "\"" + value + "\"";

    /// <summary>Canonical known settings only. The speed pair must be written
    /// in ONE command because Rust normalizes min/max after every assignment.</summary>
    public static IReadOnlyList<string> CanonicalLines(MatrixSettings s)
    {
        s.Validate();
        ColorCatalog.TryResolve(s.Color, out var color, out _);
        var lines = new List<string>
        {
            "idle_ms = " + N(s.IdleSeconds * 1000m),
            "monitors = " + Q(s.Monitors),
            "fps = " + N(s.Fps), "font_size = " + N(s.FontSize),
            "speed = " + Q(N(s.SpeedMin) + "-" + N(s.SpeedMax)),
            "depth = " + N(s.Depth), "glow = " + (s.Glow ? "true" : "false"),
            "color = " + Q(color), "charset = " + Q(s.Charset),
            "mask = " + Q(s.MaskPath), "mask_text = " + Q(s.MaskText),
            "mask_intensity = " + N(s.MaskIntensity), "mask_contrast = " + N(s.MaskContrast)
        };
        // Absent font = automatic discovery; font = "" would ask Rust to open an empty path.
        if (s.FontPath.Length > 0) lines.Add("font = " + Q(s.FontPath));
        return lines.AsReadOnly();
    }

    public static string RenderPreview(MatrixSettings s) =>
        string.Join("\n", CanonicalLines(s)) + "\n";

    /// <summary>Replace managed assignments; retain unknown lines and comments.
    /// No duplicated style/speed/idle assignments or accumulating managed blocks.
    /// The idle line goes first, because the daemon uses FIRST match, unlike Rust.</summary>
    public static string Merge(string? original, MatrixSettings s)
    {
        var canonical = CanonicalLines(s);
        string newline = original?.Contains("\r\n", StringComparison.Ordinal) == true ? "\r\n" : "\n";
        var retained = new List<string>();
        foreach (var line in Lines(original ?? ""))
        {
            if (line.Trim() == Begin || line.Trim() == End) continue;
            var entry = ReadEntry(line);
            if (entry is not null && Managed.Contains(entry.Key))
            {
                if (entry.Comment is not null)
                    retained.Add(entry.Comment);
                continue;
            }
            retained.Add(line);
        }
        // Avoid accumulating the separator on every save.
        while (retained.Count > 0 && string.IsNullOrWhiteSpace(retained[^1])) retained.RemoveAt(retained.Count - 1);
        while (retained.Count > 0 && string.IsNullOrWhiteSpace(retained[0])) retained.RemoveAt(0);

        var output = new List<string> { canonical[0] };
        if (retained.Count > 0)
        {
            output.Add("");
            output.AddRange(retained);
        }
        output.Add("");
        output.Add(Begin);
        output.AddRange(canonical.Skip(1));
        output.Add(End);
        return string.Join(newline, output) + newline;
    }

    [GeneratedRegex(@"^\s*idle_ms", RegexOptions.CultureInvariant)]
    private static partial Regex IdleLine();
    [GeneratedRegex(@"[0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex Digits();
}
