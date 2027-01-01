using Laplacehub.Core;

namespace Laplacehub.Tests;

public class DeltaFallbackTests
{
    [Theory]
    [InlineData("UPD-7001")]
    [InlineData("UPD-7002")]
    [InlineData("UPD-7003")]
    public async Task ExhaustedSourcesRequestBase(string code)
    {
        string? notice = null;
        var zip = await ClientManager.TryDeltaAsync(() => Task.FromException<string>(
            new SelfUpdateException(code, "test")), default, c => notice = c);
        Assert.Null(zip);
        Assert.Equal(code, notice);
    }

    [Fact]
    public async Task SuccessKeepsDelta()
    {
        Assert.Equal("delta.zip", await ClientManager.TryDeltaAsync(
            () => Task.FromResult("delta.zip"), default, _ => Assert.Fail()));
    }

    [Fact]
    public async Task CancelDuringFailurePreventsFallback()
    {
        using var source = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ClientManager.TryDeltaAsync(() =>
        {
            source.Cancel();
            throw new SelfUpdateException("UPD-7001", "test");
        }, source.Token, _ => Assert.Fail()));
    }

    [Fact]
    public async Task LocalFailurePropagates()
    {
        await Assert.ThrowsAsync<IOException>(() => ClientManager.TryDeltaAsync(
            () => throw new IOException(), default, _ => Assert.Fail()));
    }
}
