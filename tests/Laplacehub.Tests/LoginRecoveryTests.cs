using Laplacehub.Core;

namespace Laplacehub.Tests;

public class LoginRecoveryTests
{
    [Theory]
    [InlineData("EpinelPS", true)]
    [InlineData("NIKKE", true)]
    [InlineData("nikke_launcher", true)]
    [InlineData("Laplacehub", false)]
    public void OnlyGameAndServerBlock(string name, bool blocked) =>
        Assert.Equal(blocked, LoginRecovery.Blocks(name));

    [Fact]
    public void RejectChangedTools()
    {
        foreach (var name in LoginRecovery.Tools.Keys)
            Assert.Throws<InvalidDataException>(() => LoginRecovery.Verify(name, new MemoryStream([1,2,3])));
    }
}
