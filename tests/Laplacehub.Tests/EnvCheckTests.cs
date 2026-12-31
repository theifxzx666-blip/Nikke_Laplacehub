using Laplacehub.Core;

namespace Laplacehub.Tests;

/// <summary>
/// 官服基线误报回归：点过「玩官服」后 hosts 无私服区块、私服证书已卸载，
/// 这是正常状态，环境检查不能再判成 ENV-0104 / ENV-0105 待处理（启动页横幅误报）。
/// </summary>
public class EnvCheckTests
{
    static EnvIssue Issue(string key, bool ok, string detail) => new(key, key, ok, detail, true);

    static List<EnvIssue> OfficialBaselineItems() =>
    [
        Issue("paths", true, "私服有效；官服未配置（只玩私服也算正常）"),
        Issue("hosts", false, "未写入私服区块"),
        Issue("cdn", true, "cloud.nikke-kr.com → 1.2.3.4（真 CDN）"),
        Issue("cert", false, "根证书未安装"),
        Issue("port", true, "空闲"),
    ];

    [Fact]
    public void 官服基线时hosts与cert不再判失败()
    {
        var adj = EnvCheckService.AdjustForOfficialBaseline(OfficialBaselineItems(), officialBaseline: true);

        Assert.All(adj, i => Assert.True(i.Ok, $"{i.Key} 不应为失败"));
        var hosts = adj.Single(i => i.Key == "hosts");
        var cert = adj.Single(i => i.Key == "cert");
        Assert.Contains("官服模式", hosts.Detail);
        Assert.Contains("官服模式", cert.Detail);
    }

    [Fact]
    public void 非官服基线时缺失项原样保留()
    {
        var adj = EnvCheckService.AdjustForOfficialBaseline(OfficialBaselineItems(), officialBaseline: false);

        Assert.Equal(2, adj.Count(i => !i.Ok));
        Assert.False(adj.Single(i => i.Key == "hosts").Ok);
        Assert.False(adj.Single(i => i.Key == "cert").Ok);
    }

    [Fact]
    public void 官服基线不能掩盖其他失败项()
    {
        var items = OfficialBaselineItems();
        items.Add(Issue("client", false, "未安装客户端"));

        var adj = EnvCheckService.AdjustForOfficialBaseline(items, officialBaseline: true);

        var client = adj.Single(i => i.Key == "client");
        Assert.False(client.Ok);
        Assert.Equal(1, adj.Count(i => !i.Ok));
    }
}
