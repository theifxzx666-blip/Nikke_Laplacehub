using System.Text.Json;
using Laplacehub.Core;

namespace Laplacehub.Tests;

/// <summary>
/// CHG-20261213-51 收尾：清单文本与默认源的回归护栏。
///
/// 两件事都在生产上真实踩过/会踩：
///   ① Gitee raw 上的副本可能带 BOM，而 <c>JsonSerializer</c> 见到 U+FEFF 直接抛异常；
///   ② <see cref="AppConfig"/> 的默认值一旦被改回纯 GitHub，国内用户会在没有任何编译错误的情况下
///      重新变成「检查失败」，只能靠人肉发现——所以把默认值钉进用例。
/// </summary>
public class ManifestSourcesTests
{
    [Fact]
    public void StripBom_RemovesLeadingBom()
    {
        Assert.Equal("{\"a\":1}", RemoteTextLoader.StripBom("\uFEFF{\"a\":1}"));
    }

    [Fact]
    public void StripBom_LeavesCleanTextUnchanged()
    {
        Assert.Equal("{\"a\":1}", RemoteTextLoader.StripBom("{\"a\":1}"));
    }

    [Fact]
    public void StripBom_HandlesEmptyAndNull()
    {
        Assert.Equal("", RemoteTextLoader.StripBom(""));
        Assert.Equal("", RemoteTextLoader.StripBom(null));
    }

    [Fact]
    public void StripBom_OnlyTrimsLeadingBom_NotInnerOnes()
    {
        // 正文里出现的 U+FEFF 属于内容，削掉就是改数据了
        Assert.Equal("a\uFEFFb", RemoteTextLoader.StripBom("a\uFEFFb"));
    }

    [Fact]
    public void BomPrefixedManifest_ParsesAfterStrip()
    {
        // 与 SelfUpdateChecker.JsonOptions 同口径：清单是 camelCase，属性是 PascalCase
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        const string json = "{\"schema\":1,\"product\":\"laplacehub\",\"version\":\"1.40.9\"}";
        var manifest = JsonSerializer.Deserialize<SelfUpdateManifest>(
            RemoteTextLoader.StripBom("\uFEFF" + json), options);

        Assert.NotNull(manifest);
        Assert.Equal("1.40.9", manifest!.Version);
    }

    [Fact]
    public void DefaultConfig_ClientManifest_FallsBackFromGiteeToGithub()
    {
        var cfg = new AppConfig();
        var urls = MirrorRules.Urls(cfg.ClientManifestUrl, cfg.ClientManifestUrls);

        // 国内副本在前：国内用户不该先被推去连 GitHub
        Assert.Contains("gitee.com", urls[0], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("github.com", urls[^1], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DefaultConfig_ServerManifest_FallsBackFromGiteeToGithub()
    {
        var cfg = new AppConfig();
        var urls = MirrorRules.Urls(cfg.ServerManifestUrl, cfg.ServerManifestUrls);

        Assert.Contains("gitee.com", urls[0], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("github.com", urls[^1], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DefaultConfig_SelfManifest_HasGiteeCopy()
    {
        var cfg = new AppConfig();
        var urls = MirrorRules.Urls(cfg.SelfUpdateManifestUrl, cfg.SelfManifestUrls);

        Assert.Contains("gitee.com", urls[0], StringComparison.OrdinalIgnoreCase);
        Assert.Equal(SelfUpdateChecker.DefaultManifestUrl, urls[^1]);
    }

    /// <summary>
    /// 升级上来的机器最容易踩：旧配置里存过空数组，之后无论代码默认值怎么改都读成空，
    /// 于是「兜底」一条源都不试。冒烟实测把主地址指到死端口时，报的就是「1 个源都不可用」。
    /// </summary>
    [Fact]
    public void HealMirrorSources_RestoresDefaults_WhenArraysAreEmpty()
    {
        var cfg = new AppConfig
        {
            ClientManifestUrls = Array.Empty<string>(),
            ServerManifestUrls = Array.Empty<string>(),
            SelfManifestUrls = Array.Empty<string>(),
        };

        cfg.HealMirrorSources();

        Assert.Contains("gitee.com", cfg.ClientManifestUrls[0], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("gitee.com", cfg.ServerManifestUrls[0], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("gitee.com", cfg.SelfManifestUrls[0], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HealMirrorSources_TreatsBlankEntriesAsEmpty()
    {
        var cfg = new AppConfig { ClientManifestUrls = new[] { "", "  " } };

        cfg.HealMirrorSources();

        Assert.Contains("gitee.com", cfg.ClientManifestUrls[0], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HealMirrorSources_KeepsSelfHostedMirror()
    {
        var mine = new[] { "https://mirror.example.com/manifests/client.json" };
        var cfg = new AppConfig { ClientManifestUrls = mine };

        cfg.HealMirrorSources();

        // 自建镜像不能被默认值挤掉——只有「空」才补，非空一律尊重
        Assert.Same(mine, cfg.ClientManifestUrls);
    }

    [Fact]
    public void DefaultConfig_GithubFallbacks_Pin155()
    {
        var cfg = new AppConfig();

        Assert.Contains("server-155.6.11", cfg.ServerManifestUrl);
        Assert.Contains("client-155.6.11", cfg.ClientManifestUrl);
        Assert.DoesNotContain("154.8.6", cfg.ServerManifestUrl);
        Assert.DoesNotContain("154.8.6", cfg.ClientManifestUrl);
    }

    /// <summary>
    /// 升级上来的配置里原样存着 154 时代的内置 GitHub 兜底串；不迁的话 Gitee 一挂就回落 154 清单。
    /// </summary>
    [Fact]
    public void HealMirrorSources_UpgradesLegacy154GithubFallback()
    {
        var cfg = new AppConfig
        {
            ServerManifestUrl = "https://github.com/theifxzx666-blip/Nikke_Laplacehub/releases/download/server-154.8.6/server-manifest.json",
            ClientManifestUrl = "https://github.com/theifxzx666-blip/Nikke_Laplacehub/releases/download/client-154.8.6/client-manifest.json",
        };

        cfg.HealMirrorSources();

        Assert.Contains("server-155.6.11", cfg.ServerManifestUrl);
        Assert.Contains("client-155.6.11", cfg.ClientManifestUrl);
    }

    [Fact]
    public void HealMirrorSources_KeepsCustomManifestUrl()
    {
        const string mine = "https://mirror.example.com/manifests/server-manifest.json";
        var cfg = new AppConfig { ServerManifestUrl = mine };

        cfg.HealMirrorSources();

        Assert.Equal(mine, cfg.ServerManifestUrl);
    }
}
