using MatrixStudio.Core;
using System.Globalization;

namespace MatrixStudio.Core.Tests;

public sealed class ConfigTests
{
    [Fact]
    public void MissingConfigUsesRendererDefaults()
    {
        var parsed = ConfigDocument.Parse(null);
        Assert.Equal(MatrixSettings.Defaults, parsed.Settings);
        Assert.Empty(parsed.Warnings);
    }

    [Fact]
    public void ExistingUserConfigurationIsLoadedWithoutChangingItsLook()
    {
        const string text = """
            idle_ms = 300000
            # style = "neo"
            glow = true
            depth = 3
            mask_intensity = 0.85
            mask_contrast = 0.0
            fps = 30
            font_size = 26
            speed_min = 4
            speed_max = 20
            color = "green"
            charset = "ascii"
            """;
        var parsed = ConfigDocument.Parse(text);
        Assert.Equal(MatrixSettings.Defaults with { Glow = true, Depth = 3, SpeedMin = 4, SpeedMax = 20 }, parsed.Settings);
        Assert.Empty(parsed.Warnings);
    }

    [Fact]
    public void PresetAndExplicitSettingsRespectRendererOrder()
    {
        var p = ConfigDocument.Parse("charset = \"digits\"\nstyle = \"neo\"\nglow = false\ncharset = \"binary\"");
        Assert.Equal("binary", p.Settings.Charset);
        Assert.False(p.Settings.Glow);
        var classic = ConfigDocument.Parse("style = \"neo\"\nstyle = \"classic\"");
        Assert.Equal("katakana", classic.Settings.Charset);
        Assert.False(classic.Settings.Glow);
    }

    [Fact]
    public void SpeedPairIsAppliedInOneAssignmentEvenAboveTheDefaultMaximum()
    {
        var s = MatrixSettings.Defaults with { SpeedMin = 40, SpeedMax = 80 };
        var text = ConfigDocument.RenderPreview(s);
        Assert.Contains("speed = \"40-80\"", text);
        Assert.Equal(s, ConfigDocument.Parse(text).Settings);
    }

    [Fact]
    public void SequentialSpeedNormalizationMatchesRust()
    {
        var s = ConfigDocument.Parse("speed_min = 40\nspeed_max = 80").Settings;
        Assert.Equal(24m, s.SpeedMin);
        Assert.Equal(80m, s.SpeedMax);
        var pair = ConfigDocument.Parse("speed = \"25-5\"").Settings;
        Assert.Equal(5m, pair.SpeedMin);
        Assert.Equal(25m, pair.SpeedMax);
    }

    [Fact]
    public void DaemonUsesFirstIdleWhileRendererUsesLastFps()
    {
        var p = ConfigDocument.Parse("idle_ms = 5000\nidle_ms = 10000\nfps = 20\nfps = 60");
        Assert.Equal(5m, p.Settings.IdleSeconds);
        Assert.Equal(60, p.Settings.Fps);
    }

    [Fact]
    public void QuotedHashesAndLiteralBackslashesAreNotCommentsOrEscapes()
    {
        var p = ConfigDocument.Parse("color = \"#aabbcc/#123456\" # theme\nmask = \"/tmp/a # b.png\"\nmask_text = \"a\\b # c\"");
        Assert.Equal("#AABBCC/#123456", p.Settings.Color);
        Assert.Equal("/tmp/a # b.png", p.Settings.MaskPath);
        Assert.Equal("a\\b # c", p.Settings.MaskText);
    }

    [Fact]
    public void MergeKeepsCommentsAndUnknownKeysAndRemovesManagedDuplicates()
    {
        string old = "# keep this\r\nstyle = \"neo\" # style note\r\nidle_ms = 5000\r\nidle_ms = 9000\r\nfuture_setting = \"value\"\r\nfont-size = 28\r\nspeed_min = 5\r\n";
        var desired = ConfigDocument.Parse(old).Settings with { IdleSeconds = 12.345m, Fps = 42, FontSize = 31 };
        string next = ConfigDocument.Merge(old, desired);
        Assert.StartsWith("idle_ms = 12345\r\n", next);
        Assert.Contains("# keep this", next);
        Assert.Contains("# style note", next);
        Assert.Contains("future_setting = \"value\"", next);
        Assert.DoesNotContain("style = \"neo\"", next);
        Assert.DoesNotContain("font-size", next);
        Assert.Equal(1, next.Split('\n').Count(l => l.TrimStart().StartsWith("idle_ms =")));
        Assert.Equal(desired, ConfigDocument.Parse(next).Settings);
        Assert.Equal(next, ConfigDocument.Merge(next, desired));
    }

    [Fact]
    public void PreviewRoundTripPreservesAllSupportedFieldsAndSkipsEmptyFont()
    {
        var s = MatrixSettings.Defaults with
        {
            IdleSeconds = 45.25m, Monitors = "active", Fps = 75, FontSize = 28.5m,
            SpeedMin = 8.5m, SpeedMax = 60.25m, Depth = 4, Glow = true, Color = "#FF00DD/#402080",
            Charset = "アイウエオ01", FontPath = "/tmp/my font.ttf", MaskPath = "/tmp/a # b.png",
            MaskText = "HELLO # Matrix", MaskIntensity = .55m, MaskContrast = .25m
        };
        Assert.Equal(s, ConfigDocument.Parse(ConfigDocument.RenderPreview(s)).Settings);
        Assert.DoesNotContain("font =", ConfigDocument.RenderPreview(MatrixSettings.Defaults));
    }

    [Fact]
    public void InvalidKnownValueProducesVisibleWarning()
    {
        var p = ConfigDocument.Parse("fps = 50\nfps = nonsense\ncolor = \"???????\"");
        Assert.Equal(50, p.Settings.Fps);
        Assert.Equal("green", p.Settings.Color);
        Assert.Equal(2, p.Warnings.Count);
    }

    [Theory]
    [InlineData("matrix", "green", "#00FF28")]
    [InlineData("VIOLET", "purple", "#C800FF")]
    [InlineData("yellow", "gold", "#FFD700")]
    [InlineData("abcdef", "#ABCDEF", "#ABCDEF")]
    [InlineData("#ffffff / #abcdef", "#FFFFFF/#ABCDEF", "#ABCDEF")]
    public void ColorAliasesAndCustomColors(string input, string canonical, string trail)
    {
        Assert.True(ColorCatalog.TryResolve(input, out var actual, out var actualTrail));
        Assert.Equal(canonical, actual);
        Assert.Equal(trail, actualTrail);
    }

    [Theory]
    [InlineData("#ABC")]
    [InlineData("unknown")]
    [InlineData("#FF00FF/#AABBCC/#000000")]
    public void InvalidColorIsRejected(string input) => Assert.False(ColorCatalog.TryResolve(input, out _, out _));

    [Fact]
    public void InvalidSettingsCannotBeSerialized()
    {
        Assert.Throws<ArgumentException>(() => ConfigDocument.RenderPreview(MatrixSettings.Defaults with { SpeedMin = 20, SpeedMax = 10 }));
        Assert.Throws<ArgumentException>(() => ConfigDocument.RenderPreview(MatrixSettings.Defaults with { IdleSeconds = 0 }));
        Assert.Throws<ArgumentException>(() => ConfigDocument.RenderPreview(MatrixSettings.Defaults with { IdleSeconds = 1.2345m }));
        Assert.Throws<ArgumentException>(() => ConfigDocument.RenderPreview(MatrixSettings.Defaults with { MaskIntensity = 1.1m }));
        Assert.Throws<ArgumentException>(() => ConfigDocument.RenderPreview(MatrixSettings.Defaults with { Charset = new string('A', 257) }));
        Assert.Throws<ArgumentException>(() => ConfigDocument.RenderPreview(MatrixSettings.Defaults with { MaskText = "x\"\nfps = 240" }));
        Assert.Throws<ArgumentException>(() => ConfigDocument.RenderPreview(MatrixSettings.Defaults with { FontPath = "x\r\ny" }));
    }

    [Fact]
    public void UserDecimalParsingAcceptsGermanOrInvariantWithoutGrouping()
    {
        var de = CultureInfo.GetCultureInfo("de-DE");
        Assert.Equal(0.85m, NumberText.Parse("0,85", "x", de));
        Assert.Equal(0.85m, NumberText.Parse("0.85", "x", de));
        Assert.Equal(30, NumberText.ParseInteger("30", "x", de));
        Assert.Throws<ArgumentException>(() => NumberText.ParseInteger("2,5", "x", de));
        Assert.Throws<ArgumentException>(() => NumberText.Parse("1.234,56", "x", de));
    }
}
