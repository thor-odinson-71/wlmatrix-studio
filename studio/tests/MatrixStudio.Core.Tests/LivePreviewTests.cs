using MatrixStudio.Core;

namespace MatrixStudio.Core.Tests;

public sealed class LivePreviewTests
{
    private static byte[] Header() => [0x57, 0x4c, 0x4d, 0x50, 0x80, 0x02, 0, 0, 0x68, 0x01, 0, 0];

    [Fact]
    public void HeaderMatchesRustProtocol()
    {
        LivePreviewProtocol.ValidateHeader(Header());
        Assert.Equal(921600, LivePreviewProtocol.FrameSize);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(8)]
    public void RejectsUnknownMagicOrDimensions(int offset)
    {
        byte[] header = Header();
        header[offset]++;
        Assert.Throws<InvalidDataException>(() => LivePreviewProtocol.ValidateHeader(header));
    }

    [Fact]
    public async Task ReadsExactFrameWithoutConsumingNextFrame()
    {
        byte[] payload = new byte[LivePreviewProtocol.FrameSize * 2];
        payload[0] = 0x12;
        payload[LivePreviewProtocol.FrameSize - 1] = 0xff;
        payload[LivePreviewProtocol.FrameSize] = 0x34;
        using var stream = new MemoryStream([.. Header(), .. payload]);
        await LivePreviewProtocol.ReadHeaderAsync(stream, CancellationToken.None);
        byte[] frame = new byte[LivePreviewProtocol.FrameSize];
        await LivePreviewProtocol.ReadFrameAsync(stream, frame, CancellationToken.None);
        Assert.Equal((byte)0x12, frame[0]);
        Assert.Equal((byte)0xff, frame[^1]);
        await LivePreviewProtocol.ReadFrameAsync(stream, frame, CancellationToken.None);
        Assert.Equal((byte)0x34, frame[0]);
        Assert.Equal(stream.Length, stream.Position);
    }

    [Fact]
    public async Task TruncatedHeaderFails()
    {
        using var stream = new MemoryStream(Header()[..6]);
        await Assert.ThrowsAsync<EndOfStreamException>(() => LivePreviewProtocol.ReadHeaderAsync(stream, CancellationToken.None));
    }

    [Fact]
    public async Task TruncatedFrameFailsWithoutAValidPartialFrame()
    {
        using var stream = new MemoryStream(new byte[8]);
        await Assert.ThrowsAsync<EndOfStreamException>(() =>
            LivePreviewProtocol.ReadFrameAsync(stream, new byte[LivePreviewProtocol.FrameSize], CancellationToken.None));
    }

    [Fact]
    public async Task WrongBufferSizeFails()
    {
        using var stream = new MemoryStream();
        await Assert.ThrowsAsync<ArgumentException>(() => LivePreviewProtocol.ReadFrameAsync(stream, new byte[4], CancellationToken.None));
    }

    [Fact]
    public async Task CancelledReadIsNotAValidFrame()
    {
        using var stream = new MemoryStream(new byte[LivePreviewProtocol.FrameSize]);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            LivePreviewProtocol.ReadFrameAsync(stream, new byte[LivePreviewProtocol.FrameSize], cts.Token));
    }

    [Fact]
    public void PreviewProcessUsesArgumentsNotShell()
    {
        var info = LivePreviewService.CreateStartInfo("/home/test/.local/bin/wlmatrix",
            "/tmp/config with spaces.toml", "/home/test");
        Assert.False(info.UseShellExecute);
        Assert.True(info.RedirectStandardOutput);
        Assert.True(info.RedirectStandardError);
        Assert.Equal(new[] { "--config", "/tmp/config with spaces.toml", "--preview-stream" }, info.ArgumentList.ToArray());
    }
}
