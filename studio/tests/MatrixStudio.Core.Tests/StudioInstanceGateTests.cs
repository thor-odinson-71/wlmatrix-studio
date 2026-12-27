using MatrixStudio.Core;

namespace MatrixStudio.Core.Tests;

public sealed class StudioInstanceGateTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("studio-instance-");

    [Fact]
    public void ReopenRequestIsConsumedOnce()
    {
        using var gate = StudioInstanceGate.TryAcquire(_temp.FullName);
        Assert.NotNull(gate);
        Assert.False(gate!.ConsumeShowRequest());
        StudioInstanceGate.RequestShow(_temp.FullName);
        Assert.True(gate.ConsumeShowRequest());
        Assert.False(gate.ConsumeShowRequest());
    }

    [Fact]
    public void ConcurrentGateCannotClaimTheSameInstance()
    {
        using var first = StudioInstanceGate.TryAcquire(_temp.FullName);
        Assert.NotNull(first);
        using var second = StudioInstanceGate.TryAcquire(_temp.FullName);
        Assert.Null(second);
    }

    [Fact]
    public void GateCanBeReacquiredAfterDisposal()
    {
        var first = StudioInstanceGate.TryAcquire(_temp.FullName);
        Assert.NotNull(first);
        first!.Dispose();
        using var second = StudioInstanceGate.TryAcquire(_temp.FullName);
        Assert.NotNull(second);
    }

    public void Dispose() => _temp.Delete(true);
}
