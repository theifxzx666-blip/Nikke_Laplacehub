using Laplacehub.Core;

namespace Laplacehub.Tests;

public sealed class HostTemplateRefreshTests
{
    [Fact]
    public void PrivateTemplateNormalizesNamesAndExcludesCdnFromLoopback()
    {
        var cfg = new AppConfig
        {
            PrivateHosts = [" GLOBAL-LOBBY.NIKKE-KR.COM ", "global-lobby.nikke-kr.com", " cloud.nikke-kr.com "]
        };
        var entries = HostsManager.ExpectedEntries(cfg, null);
        Assert.Equal(new[] { "127.0.0.1 global-lobby.nikke-kr.com" }, entries);
        Assert.Single(HostsManager.BuildBlock(cfg, null), row => row.StartsWith("127.0.0.1"));
    }

    [Theory]
    [InlineData("/prdenv/StaticData.pack", true)]
    [InlineData("//cdn.example/file", false)]
    [InlineData("/file sample", false)]
    [InlineData("/file#fragment", false)]
    public void SpeedSamplePathRequiresSafeRelativeRequestTarget(string path, bool expected) =>
        Assert.Equal(expected, HostPlanBuilder.IsUsableSpeedPath(path));
}
