using MatrixStudio.Core;

namespace MatrixStudio.Core.Tests;

public sealed class ConfigStoreTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("matrix-studio-test-");
    private string Config => Path.Combine(_temp.FullName, "config.toml");

    [Fact]
    public void FirstSaveCreatesConfigButNoBackup()
    {
        var store = new ConfigStore(Config);
        var snapshot = store.Load();
        Assert.Null(snapshot.OriginalText);
        var result = store.Save(snapshot, snapshot.Settings with { Fps = 40 });
        Assert.True(result.Changed);
        Assert.Null(result.BackupPath);
        Assert.Equal(40, result.Snapshot.Settings.Fps);
        Assert.True(File.Exists(Config));
    }

    [Fact]
    public void ExistingConfigIsBackedUpBeforeAtomicSave()
    {
        const string original = "# handwritten\ncolor = \"green\"\nfps = 25\nunknown = 17\n";
        File.WriteAllText(Config, original);
        var store = new ConfigStore(Config);
        var snapshot = store.Load();
        var result = store.Save(snapshot, snapshot.Settings with { Fps = 35 });
        Assert.True(result.Changed);
        Assert.NotNull(result.BackupPath);
        Assert.Equal(original, File.ReadAllText(result.BackupPath!));
        Assert.Contains("unknown = 17", File.ReadAllText(Config));
        Assert.Equal(35, store.Load().Settings.Fps);
        Assert.DoesNotContain(Directory.GetFiles(_temp.FullName), x => x.EndsWith(".tmp"));
    }

    [Fact]
    public void UnmodifiedSaveDoesNotRewriteOrBackUp()
    {
        const string raw = "# original comment\nfps = 30";
        File.WriteAllText(Config, raw);
        var store = new ConfigStore(Config);
        var snapshot = store.Load();
        var result = store.Save(snapshot, snapshot.Settings);
        Assert.False(result.Changed);
        Assert.Equal(raw, File.ReadAllText(Config));
        Assert.Null(result.BackupPath);
        Assert.Single(Directory.GetFiles(_temp.FullName));
    }

    [Fact]
    public void ExternalEditIsNotOverwritten()
    {
        File.WriteAllText(Config, "fps = 30\n");
        var store = new ConfigStore(Config);
        var snapshot = store.Load();
        File.WriteAllText(Config, "fps = 39\n");
        Assert.Throws<IOException>(() => store.Save(snapshot, snapshot.Settings with { Fps = 40 }));
        Assert.Equal("fps = 39\n", File.ReadAllText(Config));
        Assert.Single(Directory.GetFiles(_temp.FullName));
    }

    [Fact]
    public void InvalidSaveDoesNotModifyOriginal()
    {
        File.WriteAllText(Config, "fps = 30\n");
        var store = new ConfigStore(Config);
        var snapshot = store.Load();
        Assert.Throws<ArgumentException>(() => store.Save(snapshot, snapshot.Settings with { Fps = 0 }));
        Assert.Equal("fps = 30\n", File.ReadAllText(Config));
    }

    [Fact]
    public void PreviewUsesSingleLiteralArgumentAndDoesNotInvokeShell()
    {
        var info = PreviewService.CreateStartInfo("/tmp/my renderer", "/tmp/file with space;name.toml", _temp.FullName);
        Assert.False(info.UseShellExecute);
        Assert.Equal("/tmp/my renderer", info.FileName);
        Assert.Equal(new[] { "--config", "/tmp/file with space;name.toml" }, info.ArgumentList.ToArray());
        Assert.Equal(_temp.FullName, info.WorkingDirectory);
    }

    public void Dispose() => _temp.Delete(recursive: true);
}
