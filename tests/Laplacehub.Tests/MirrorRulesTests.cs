using Laplacehub.Core;

namespace Laplacehub.Tests;

/// <summary>
/// CHG-20261213-51：三资源接入 Gitee 国内直连源。
/// 这组用例钉住两件事——① 分卷也要有备用源（此前 DownloadPartsAsync 只传 Url）；
/// ② 清单多源时主源必须排第一（国内用户不能被先推去连 GitHub）。
/// </summary>
public class MirrorRulesTests
{
    static MirrorRule Rule(string from, string to) => new() { From = from, To = to };

    const string GiteeServer = "https://gitee.com/kabosu666/nikke_-epine-ips/releases/download/154.8.6/";
    const string GithubServer = "https://github.com/theifxzx666-blip/Nikke_Laplacehub/releases/download/server-154.8.6/";

    [Fact]
    public void Apply_RewritesPrefix_AndKeepsFileName()
    {
        var url = GiteeServer + "server-154.8.6.zip.002";
        var got = MirrorRules.Apply(Rule(GiteeServer, GithubServer), url);

        Assert.Equal(GithubServer + "server-154.8.6.zip.002", got);
    }

    [Fact]
    public void Apply_ReturnsEmpty_WhenPrefixDoesNotMatch()
    {
        var got = MirrorRules.Apply(Rule(GiteeServer, GithubServer), "https://example.com/a.zip");
        Assert.Equal("", got);
    }

    [Fact]
    public void Candidates_PrimaryFirst_ThenRule_ThenPrefixMirror()
    {
        var url = GiteeServer + "server-154.8.6.zip.001";
        var list = MirrorRules.Candidates(
            url,
            new[] { Rule(GiteeServer, GithubServer) },
            new[] { "https://ghfast.top/" });

        Assert.Equal(3, list.Count);
        Assert.Equal(url, list[0]);                                        // 主源 = Gitee
        Assert.Equal(GithubServer + "server-154.8.6.zip.001", list[1]);     // 规则 = GitHub
        Assert.Equal("https://ghfast.top/" + list[1], list[2]);                 // 前缀镜像
    }

    [Fact]
    public void Candidates_Dedupes_WhenRulePointsBackToPrimary()
    {
        var url = GiteeServer + "x.zip.001";
        var list = MirrorRules.Candidates(url, new[] { Rule(GiteeServer, GiteeServer) });

        Assert.Single(list);
        Assert.Equal(url, list[0]);
    }

    [Fact]
    public void Candidates_IgnoresIncompleteRules()
    {
        var url = GiteeServer + "x.zip.001";
        var list = MirrorRules.Candidates(url, new[] { Rule("", ""), Rule(GiteeServer, "") });

        Assert.Single(list);
    }

    [Fact]
    public void Urls_MirrorFirst_ThenPrimary_SkipsBlankAndDuplicates()
    {
        var list = MirrorRules.Urls(
            "https://github.com/o/r/releases/download/client-154.8.6/client-manifest.json",
            new[]
            {
                "",
                "https://gitee.com/kabosu666/nikke-client/raw/master/manifests/client-manifest.json",
                "https://github.com/o/r/releases/download/client-154.8.6/client-manifest.json"
            });

        Assert.Equal(2, list.Count);
        Assert.StartsWith("https://gitee.com/", list[0]);   // 国内源优先
        Assert.StartsWith("https://github.com/", list[1]);  // 主地址兜底
    }

    [Fact]
    public void Urls_LocalPrimary_DoesNotMixNetworkMirrors()
    {
        var list = MirrorRules.Urls("file:///F:/tmp/client-manifest.json", new[] { "https://gitee.com/x" });

        Assert.Single(list);
        Assert.StartsWith("file:", list[0]);
    }

    [Fact]
    public void Urls_EmptyWhenNothingConfigured()
    {
        Assert.Empty(MirrorRules.Urls(null, null));
        Assert.Empty(MirrorRules.Urls("  ", Array.Empty<string>()));
    }

    [Theory]
    [InlineData("gitee.com")]
    [InlineData("raw.giteeusercontent.com")]
    [InlineData("foruda.gitee.com")]      // 发行版附件 302 到这里，必须直连
    public void GiteeHosts_BypassProxy(string host)
    {
        Assert.True(NetProxy.IsBypassHost(host));
    }
}
