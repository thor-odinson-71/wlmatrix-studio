using System.Text.RegularExpressions;
using MatrixStudio.Core;

namespace MatrixStudio.Core.Tests;

public sealed class LocalizationTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("studio-language-");
    private StudioPreferencesStore Store => new(Path.Combine(_temp.FullName, "studio-settings.json"));

    [Theory]
    [InlineData("de-DE", "de")]
    [InlineData("de_AT", "de")]
    [InlineData("en-US", "en")]
    [InlineData("es-ES", "es")]
    [InlineData("es-MX", "es")]
    [InlineData("fr-FR", "en")]
    [InlineData("", "en")]
    [InlineData(null, "en")]
    public void SystemLanguageIsResolved(string? culture, string expected) =>
        Assert.Equal(expected, StudioText.ResolveLanguage(culture));

    [Theory]
    [InlineData("de", "Speichern", ",")]
    [InlineData("en", "Save", ".")]
    [InlineData("es", "Guardar", ",")]
    public void SaveLabelAndNumberCultureMatch(string language, string label, string separator)
    {
        Assert.Equal(label, StudioText.Translate("Speichern", language));
        var culture = StudioText.CultureFor(language);
        Assert.Equal(separator, culture.NumberFormat.NumberDecimalSeparator);
        Assert.Equal(0.85m, NumberText.Parse("0" + separator + "85", "value", culture));
        Assert.Equal(0.85m, NumberText.Parse("0.85", "value", culture));
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    [InlineData("es")]
    public void EveryTranslationHasMatchingFormatParametersAndNonemptyText(string language)
    {
        Assert.True(StudioText.Keys.Count >= 300);
        foreach (var key in StudioText.Keys)
        {
            string translation = StudioText.Translate(key, language);
            Assert.False(string.IsNullOrWhiteSpace(translation));
            if (language == "de") Assert.Equal(key, translation);
            var expected = Regex.Matches(key, @"\{\d+\}").Select(m => m.Value).Order().ToArray();
            var actual = Regex.Matches(translation, @"\{\d+\}").Select(m => m.Value).Order().ToArray();
            Assert.Equal(expected, actual);
            if (expected.Length > 0)
                Assert.False(string.IsNullOrWhiteSpace(string.Format(StudioText.CultureFor(language),
                    translation, "first", "second", "third")));
        }
    }

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    [InlineData("es")]
    public void PaletteAndCharsetLabelsRoundTripToCanonicalRendererValues(string language)
    {
        foreach (string code in ColorCatalog.Names)
        {
            string label = StudioText.PaletteLabel(code, language);
            Assert.Equal(code, StudioText.PaletteCode(label, language));
        }
        foreach (string code in ColorCatalog.Charsets)
        {
            string label = StudioText.CharsetLabel(code, language);
            Assert.Equal(code, StudioText.CharsetCode(label, language));
        }
        Assert.Equal(ColorCatalog.Names.Count, ColorCatalog.Names.Select(x => StudioText.PaletteLabel(x, language)).Distinct().Count());
        Assert.Equal(ColorCatalog.Charsets.Count, ColorCatalog.Charsets.Select(x => StudioText.CharsetLabel(x, language)).Distinct().Count());
    }

    [Fact]
    public void LegacyPreferencesWithoutLanguageStillLoad()
    {
        File.WriteAllText(Store.Path, """{"Schema":1,"TrayEnabled":false}""");
        var snapshot = Store.Load();
        Assert.False(snapshot.Preferences.TrayEnabled);
        Assert.Null(snapshot.Preferences.Language);
    }

    [Fact]
    public void LanguageAndTrayChangesPreserveEachOther()
    {
        var before = Store.Save(Store.Load(), new(false));
        var spanish = Store.Save(before, before.Preferences with { Language = "es" });
        Assert.False(Store.Load().Preferences.TrayEnabled);
        Assert.Equal("es", Store.Load().Preferences.Language);
        Store.Save(spanish, spanish.Preferences with { TrayEnabled = true });
        var after = Store.Load();
        Assert.True(after.Preferences.TrayEnabled);
        Assert.Equal("es", after.Preferences.Language);
    }

    [Fact]
    public void InvalidLanguageIsRejectedWithoutReplacingFile()
    {
        var before = Store.Save(Store.Load(), new(true, "en"));
        Assert.Throws<ArgumentException>(() => Store.Save(before, before.Preferences with { Language = "xx" }));
        Assert.Equal(before.OriginalText, File.ReadAllText(Store.Path));
        string malformed = """{"Schema":1,"TrayEnabled":true,"Language":"xx"}""";
        File.WriteAllText(Store.Path, malformed);
        Assert.Throws<InvalidDataException>(() => Store.Load());
        Assert.Equal(malformed, File.ReadAllText(Store.Path));
    }

    [Fact]
    public void UnknownTextFallsBackToOriginal() =>
        Assert.Equal("not in catalogue", StudioText.Translate("not in catalogue", "es"));

    public void Dispose() => _temp.Delete(true);
}
