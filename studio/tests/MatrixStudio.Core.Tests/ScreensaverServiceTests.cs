using MatrixStudio.Core;

namespace MatrixStudio.Core.Tests;

public sealed class ScreensaverServiceTests
{
    private static string Status(string active, string file, string load = "loaded", string result = "success")
        => $"LoadState={load}\nActiveState={active}\nSubState=running\nUnitFileState={file}\nResult={result}\n";

    [Fact]
    public void RuntimeAndAutostartAreIndependent()
    {
        var running = ScreensaverServiceStatus.Parse(Status("active", "disabled"));
        Assert.True(running.CanStop);
        Assert.True(running.CanRestart);
        Assert.False(running.CanStart);
        Assert.True(running.CanEnableAutostart);
        Assert.False(running.CanDisableAutostart);
        var stopped = ScreensaverServiceStatus.Parse(Status("inactive", "enabled"));
        Assert.True(stopped.CanStart);
        Assert.False(stopped.CanStop);
        Assert.False(stopped.CanRestart);
        Assert.True(stopped.CanDisableAutostart);
        Assert.False(stopped.CanEnableAutostart);
    }

    [Fact]
    public void FailedServiceCanBeStartedOrRestarted()
    {
        var state = ScreensaverServiceStatus.Parse(Status("failed", "enabled", result: "exit-code"));
        Assert.True(state.CanStart);
        Assert.True(state.CanRestart);
        Assert.False(state.CanStop);
        Assert.Equal("exit-code", state.Result);
    }

    [Theory]
    [InlineData("activating")]
    [InlineData("deactivating")]
    [InlineData("reloading")]
    [InlineData("unknown")]
    public void TransitionalOrUnrecognisedRuntimeStateHasNoRuntimeActions(string active)
    {
        var state = ScreensaverServiceStatus.Parse(Status(active, "enabled"));
        Assert.False(state.CanStart);
        Assert.False(state.CanStop);
        Assert.False(state.CanRestart);
    }

    [Theory]
    [InlineData("enabled-runtime")]
    [InlineData("static")]
    [InlineData("indirect")]
    [InlineData("linked")]
    [InlineData("generated")]
    [InlineData("")]
    public void OtherUnitFileStatesDoNotPermitAutostartChanges(string file)
    {
        var state = ScreensaverServiceStatus.Parse(Status("active", file));
        Assert.False(state.CanEnableAutostart);
        Assert.False(state.CanDisableAutostart);
        Assert.True(state.CanStop);
    }

    [Theory]
    [InlineData("masked", "enabled")]
    [InlineData("loaded", "masked")]
    [InlineData("loaded", "masked-runtime")]
    [InlineData("not-found", "")]
    [InlineData("error", "enabled")]
    public void UnusableUnitsHaveNoActions(string load, string file)
    {
        var state = ScreensaverServiceStatus.Parse(Status("active", file, load));
        Assert.False(state.IsUsable);
        Assert.False(state.CanStart);
        Assert.False(state.CanStop);
        Assert.False(state.CanRestart);
        Assert.False(state.CanEnableAutostart);
        Assert.False(state.CanDisableAutostart);
    }

    [Fact]
    public void UnknownStatusNeverPermitsActions()
    {
        var state = ScreensaverServiceStatus.Unknown;
        Assert.False(state.IsUsable);
        Assert.False(state.CanStart);
        Assert.False(state.CanStop);
        Assert.False(state.CanRestart);
        Assert.False(state.CanEnableAutostart);
        Assert.False(state.CanDisableAutostart);
    }

    [Fact]
    public void ParsesCarriageReturnsAndIgnoresUnrecognisedProperties()
    {
        var state = ScreensaverServiceStatus.Parse("Result=exit=code\r\nOther=42\r\n" +
            "ActiveState=failed\r\nLoadState=loaded\r\nUnitFileState=enabled\r\nSubState=failed\r\n");
        Assert.Equal("exit=code", state.Result);
        Assert.Equal("failed", state.SubState);
        Assert.True(state.CanStart);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Failed to connect to bus")]
    [InlineData("LoadState=loaded\n")]
    public void MalformedStatusIsNotInterpretedAsStopped(string output)
        => Assert.Throws<InvalidDataException>(() => ScreensaverServiceStatus.Parse(output));

    [Theory]
    [InlineData(ScreensaverServiceAction.Start, "start")]
    [InlineData(ScreensaverServiceAction.Stop, "stop")]
    [InlineData(ScreensaverServiceAction.Restart, "restart")]
    [InlineData(ScreensaverServiceAction.EnableAutostart, "enable")]
    [InlineData(ScreensaverServiceAction.DisableAutostart, "disable")]
    public async Task CommandsTargetOnlyTheUserScreensaverService(ScreensaverServiceAction action, string verb)
    {
        var runner = new FakeRunner(new(0, "", ""));
        await new ScreensaverService(runner).ExecuteAsync(action, TestContext.Current.CancellationToken);
        Assert.Equal(new[] { "--user", "--no-pager", "--no-ask-password", verb, "wl-screensaver.service" },
            Assert.Single(runner.Calls));
    }

    [Fact]
    public void UnknownActionIsRejected()
        => Assert.Throws<ArgumentOutOfRangeException>(() => ScreensaverService.ActionArguments((ScreensaverServiceAction)999));

    [Fact]
    public async Task StatusUsesMachineReadablePropertiesAndDoesNotMutate()
    {
        var runner = new FakeRunner(new(0, Status("active", "enabled"), ""));
        var status = await new ScreensaverService(runner).GetStatusAsync(TestContext.Current.CancellationToken);
        Assert.True(status.CanStop);
        Assert.Equal(new[] { "--user", "--no-pager", "--no-ask-password", "show",
            "--property=LoadState,ActiveState,SubState,UnitFileState,Result", "wl-screensaver.service" },
            Assert.Single(runner.Calls));
    }

    [Fact]
    public async Task MissingUnitCanBeReportedEvenWhenSystemctlReturnsNonzero()
    {
        var runner = new FakeRunner(new(1, "LoadState=not-found\nActiveState=inactive\n", "Unit not found."));
        var status = await new ScreensaverService(runner).GetStatusAsync(TestContext.Current.CancellationToken);
        Assert.True(status.IsMissing);
        Assert.False(status.CanStart);
    }

    [Fact]
    public async Task FailedConnectionDoesNotLookLikeAnInactiveService()
    {
        var runner = new FakeRunner(new(1, "", "Failed to connect to bus"));
        var ex = await Assert.ThrowsAsync<IOException>(() => new ScreensaverService(runner).GetStatusAsync(TestContext.Current.CancellationToken));
        Assert.Contains("Failed to connect to bus", ex.Message);
    }

    [Fact]
    public async Task NonzeroActionSurfacesItsDiagnostic()
    {
        var runner = new FakeRunner(new(1, "", "Access denied"));
        var ex = await Assert.ThrowsAsync<IOException>(() => new ScreensaverService(runner).ExecuteAsync(ScreensaverServiceAction.Stop, TestContext.Current.CancellationToken));
        Assert.Contains("Access denied", ex.Message);
    }

    [Fact]
    public async Task CancellationIsForwardedToRunner()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var runner = new FakeRunner(new(0, "", ""));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new ScreensaverService(runner).ExecuteAsync(ScreensaverServiceAction.Start, cts.Token));
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public void ProcessArgumentsAreNotShellInterpreted()
    {
        var args = ScreensaverService.ActionArguments(ScreensaverServiceAction.EnableAutostart);
        var info = SystemctlProcessRunner.CreateStartInfo(args);
        Assert.Equal("systemctl", info.FileName);
        Assert.False(info.UseShellExecute);
        Assert.True(info.RedirectStandardError);
        Assert.True(info.RedirectStandardOutput);
        Assert.Equal("C", info.Environment["LC_ALL"]);
        Assert.Equal(args.ToArray(), info.ArgumentList.ToArray());
        Assert.DoesNotContain("--now", info.ArgumentList);
    }

    private sealed class FakeRunner(SystemctlResult response) : ISystemctlRunner
    {
        public List<string[]> Calls { get; } = [];
        public Task<SystemctlResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls.Add(arguments.ToArray());
            return Task.FromResult(response);
        }
    }
}
