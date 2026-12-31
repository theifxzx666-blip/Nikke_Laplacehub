using Laplacehub.Core;

namespace Laplacehub.Tests;

/// <summary>
/// 2026-12-13 另一台机器的三层故障（hosts 缺行 → cloud 指回环 → 首次下 28 GB）
/// 里，前两层都能由工作台自己的模板避免。这组测试锁住三件事：
///   ① 模板必须包含 global-match；
///   ② cloud 永远不进「127.0.0.1 那一批」，而是钉真 CDN；
///   ③ 老配置（PrivateHosts 存了 13 条）能被自愈补上 —— 否则改默认值对存量用户无效。
/// </summary>
public class PrivateHostsTemplateTests
{
    static AppConfig OldConfig() => new()
    {
        // 1.40.11 及更早版本存下来的样子：13 条，没有 global-match。
        PrivateHosts = new[]
        {
            "global-lobby.nikke-kr.com",
            "jp-lobby.nikke-kr.com",
            "us-lobby.nikke-kr.com",
            "kr-lobby.nikke-kr.com",
            "sea-lobby.nikke-kr.com",
            "hmt-lobby.nikke-kr.com",
            "aws-na-dr.intlgame.com",
            "sg-vas.intlgame.com",
            "aws-na.intlgame.com",
            "common-web.intlgame.com",
            "li-sg.intlgame.com",
            "data-aws-na.intlgame.com",
            "www.jupiterlauncher.com"
        }
    };

    [Fact]
    public void DefaultTemplate_ContainsMatchDomain()
    {
        var hosts = AppConfig.DefaultHosts();
        Assert.Contains("global-match.nikke-kr.com", hosts);
        // SDK 配置域名：漏了它 SDK 会直接打到线上 LI，返回 23111202 no matched config → 弹「系统错误」
        Assert.Contains("pass.levelinfinite.com", hosts);
        Assert.Equal(hosts.Distinct().Count(), hosts.Length);
    }

    [Fact]
    public void Heal_AddsMissingMatchDomain_ToStoredList()
    {
        var cfg = OldConfig();
        cfg.HealPrivateHosts();

        Assert.Contains("global-match.nikke-kr.com", cfg.PrivateHosts);
        Assert.Contains("pass.levelinfinite.com", cfg.PrivateHosts);
        // 数量跟着模板走，避免「加一个域名就挂两条测试」
        Assert.Equal(AppConfig.DefaultHosts().Length, cfg.PrivateHosts.Length);
    }

    [Fact]
    public void Heal_IsIdempotent_AndKeepsUserEntries()
    {
        var cfg = OldConfig();
        cfg.PrivateHosts = cfg.PrivateHosts.Append("my-own.example.com").ToArray();

        cfg.HealPrivateHosts();
        var after = cfg.PrivateHosts!.ToArray();
        cfg.HealPrivateHosts();

        Assert.Equal(after, cfg.PrivateHosts);
        Assert.Contains("my-own.example.com", cfg.PrivateHosts);
    }

    [Fact]
    public void ExpectedEntries_ExcludesCloud_EvenIfUserAddedIt()
    {
        var cfg = new AppConfig
        {
            PrivateHosts = new[] { "global-lobby.nikke-kr.com", CloudCdn.Host }
        };

        var entries = HostsManager.ExpectedEntries(cfg, "43.174.108.150");

        // cloud 只能有「真 CDN」那一条，绝不能出现 127.0.0.1 cloud
        Assert.DoesNotContain(entries, e => e.StartsWith("127.0.0.1") && e.EndsWith(CloudCdn.Host));
        Assert.Contains("43.174.108.150 " + CloudCdn.Host, entries);
    }

    [Fact]
    public void ExpectedEntries_WithoutPin_LeavesCloudOut()
    {
        var cfg = new AppConfig { PrivateHosts = new[] { "global-lobby.nikke-kr.com" } };

        var entries = HostsManager.ExpectedEntries(cfg, null);

        Assert.DoesNotContain(entries, e => e.Contains(CloudCdn.Host));
    }

    [Fact]
    public void BuildBlock_HasMarkersAndBothKinds()
    {
        var cfg = new AppConfig { PrivateHosts = new[] { "global-lobby.nikke-kr.com", "global-match.nikke-kr.com" } };

        var block = HostsManager.BuildBlock(cfg, "43.174.108.150", new DateTime(2026, 12, 13, 19, 30, 0));

        Assert.StartsWith(HostsManager.MarkerBegin, block[0]);
        Assert.Contains(HostsManager.MarkerEnd, block);
        Assert.Contains("127.0.0.1\tglobal-match.nikke-kr.com", block);
        Assert.Contains("43.174.108.150\t" + CloudCdn.Host, block);
        // 注释行只解释 cloud，不参与映射
        Assert.Contains(block, l => l.StartsWith('#') && l.Contains("cloud"));
    }

    [Fact]
    public void BuildBlock_IsAsciiOnly()
    {
        var cfg = new AppConfig { PrivateHosts = AppConfig.DefaultHosts() };

        var block = HostsManager.BuildBlock(cfg, "43.174.108.150");

        // hosts 用 Latin1 读写，任何非 ASCII 都会静默变成 '?'（2026-12-13 冒烟实测）。
        Assert.All(block, line => Assert.True(line.All(c => c < 0x80), "非 ASCII 行：" + line));
    }

    [Fact]
    public void BuildBlock_NoPin_WritesNoCloudAtAll()
    {
        var cfg = new AppConfig { PrivateHosts = new[] { "global-lobby.nikke-kr.com" } };

        var block = HostsManager.BuildBlock(cfg, null);

        Assert.DoesNotContain(block, l => l.Contains(CloudCdn.Host) && !l.StartsWith('#'));
    }
}

/// <summary>
/// 2026-12-14 用户反馈：hosts 里残留着官服客户端写的
/// <c>43.174.108.150 cloud.nikke-kr.com # op_game</c>，「玩私服」检测到代理后
/// 故意不写 cloud 行让流量走代理，但那行旧映射把域名钉死在本机解析上 ——
/// 请求照样直连 43.174.108.150（实测 0.3 MB/s），代理白开。
/// 这组测试锁住：代理模式下区块外任何生效的 cloud 映射都算冲突。
/// </summary>
public class CdnPinProxyConflictTests
{
    static readonly AppConfig Cfg = new() { PrivateHosts = new[] { "global-lobby.nikke-kr.com" } };

    // 只放区块外的行：CountLiveConflicts 本身不管区块（区块行由调用方传 skip 区间排除）
    static List<string> HostsWithStalePin() => new()
    {
        "43.174.108.150 cloud.nikke-kr.com # op_game"
    };

    [Fact]
    public void ProxyMode_StaleCdnPin_CountsAsConflict()
    {
        // 代理模式下不钉（cdnIp=null）：那行残留也必须判冲突
        var n = HostsManager.CountLiveConflicts(HostsWithStalePin(), Cfg, null, cdnByProxy: true);
        Assert.Equal(1, n);
    }

    [Fact]
    public void DirectMode_StaleCdnPinUsable_DoesNotCountAsConflict()
    {
        // 直连模式下用户已有可用的真 CDN 映射时不要动它（沿用旧行为）
        var n = HostsManager.CountLiveConflicts(HostsWithStalePin(), Cfg, null, cdnByProxy: false);
        Assert.Equal(0, n);
    }

    [Fact]
    public void ProxyMode_LoopbackPin_CountsAsConflict_InBothModes()
    {
        var lines = new List<string> { "127.0.0.1 cloud.nikke-kr.com" };
        Assert.Equal(1, HostsManager.CountLiveConflicts(lines, Cfg, null, cdnByProxy: true));
        Assert.Equal(1, HostsManager.CountLiveConflicts(lines, Cfg, null, cdnByProxy: false));
    }

    [Fact]
    public void ProxyMode_CommentedPin_IsNotAConflict()
    {
        // 幂等：Enable 注释过一次之后，下次启动不能再把注释行算成新冲突（否则每次都重写 hosts）
        var lines = new List<string>
        {
            "#NIKKE-PRIV-OFF# 43.174.108.150 cloud.nikke-kr.com # op_game"
        };
        Assert.Equal(0, HostsManager.CountLiveConflicts(lines, Cfg, null, cdnByProxy: true));
    }
}

/// <summary>cloud.nikke-kr.com 的定位判据：只认「公网地址 + 不是我们自己的 CA」。</summary>
public class CloudCdnTests
{
    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("::1", true)]
    [InlineData("localhost", true)]
    [InlineData("43.174.108.150", false)]
    [InlineData("0.0.0.1", false)]
    [InlineData("", false)]
    public void IsLoopback_MatchesOnlyRealLoopback(string ip, bool expected) =>
        Assert.Equal(expected, CloudCdn.IsLoopback(ip));

    [Theory]
    [InlineData("43.174.108.150", true)]
    [InlineData("127.0.0.1", false)]
    [InlineData("0.0.0.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("", false)]
    public void IsUsable_RejectsLoopbackAndBlackhole(string ip, bool expected) =>
        Assert.Equal(expected, CloudCdn.IsUsable(ip));

    [Fact]
    public void PrivateIssuer_IsRecognised()
    {
        Assert.True(CloudCdn.IsPrivateIssuer("O=EpinelPS RootCA, CN=EpinelPS-CA"));
        Assert.False(CloudCdn.IsPrivateIssuer("CN=DigiCert TLS RSA SHA256 2020 CA1, O=DigiCert Inc"));
        Assert.False(CloudCdn.IsPrivateIssuer(null));
    }

    [Fact]
    public void HostsLine_ParsesTabSeparatedAndTrailingComment()
    {
        var lines = new[]
        {
            "# 43.1.1.1 cloud.nikke-kr.com",          // 注释行不算
            "127.0.0.1\tglobal-lobby.nikke-kr.com",
            "43.174.108.150\tcloud.nikke-kr.com # op_game"
        };

        Assert.Equal("43.174.108.150", CloudCdn.IpFromHostsLine(lines));
    }

    [Fact]
    public void HostsPointsToLoopback_DetectsTheMistake()
    {
        var bad = new[] { "127.0.0.1\tcloud.nikke-kr.com" };
        var good = new[] { "43.174.108.150\tcloud.nikke-kr.com" };

        Assert.True(CloudCdn.HostsPointsToLoopback(bad));
        Assert.False(CloudCdn.HostsPointsToLoopback(good));
        Assert.False(CloudCdn.HostsPointsToLoopback(Array.Empty<string>()));
    }

    // ── 2026-12-13 第二起「无法连线」：探测失败被当成「没有 CDN」，hosts 里干脆不写 cloud ──
    // 那台机器的区块只有 14 条 lobby、没有 cloud 行，客户端拿不到 pck 清单，
    // 症状和「hosts 完全没写」一模一样。这三条锁住「探测失败也必须钉一个地址」。

    static AppConfig CdnConfig(params string[] candidates) => new()
    {
        PrivateHosts = new[] { "global-lobby.nikke-kr.com" },
        CloudCdnCandidates = candidates
    };

    static CdnPin Fail(string ip) => new(ip, "probe-failed", "TCP 连接超时");

    [Fact]
    public void Resolve_AllProbesFail_StillPinsFirstCandidateAsUnverified()
    {
        var pin = CloudCdn.Resolve(CdnConfig("43.174.108.150"), probe: Fail, hostsLines: Array.Empty<string>());

        Assert.NotNull(pin);
        Assert.Equal("43.174.108.150", pin!.Ip);
        Assert.Equal("unverified", pin.Source);
        Assert.Contains("没探通", pin.Detail);
    }

    [Fact]
    public void Resolve_SecondCandidateWins_WhenFirstFails()
    {
        var pin = CloudCdn.Resolve(CdnConfig("43.174.108.150", "43.174.108.151"),
            probe: ip => ip.EndsWith(".151") ? new CdnPin(ip, "probe", "TLS 通") : Fail(ip),
            hostsLines: Array.Empty<string>());

        Assert.Equal("43.174.108.151", pin!.Ip);
        Assert.Equal("probe", pin.Source);
    }

    [Fact]
    public void Resolve_NoCandidatesAtAll_StaysNull()
    {
        // 候选清单被清空是唯一的 null 分支：调用方据此只写 lobby 段并告警。
        Assert.Null(CloudCdn.Resolve(CdnConfig(), probe: Fail, hostsLines: Array.Empty<string>()));
    }

    [Fact]
    public void Resolve_ExistingHostsAddressIsReused_WithoutProbing()
    {
        var probed = 0;
        var pin = CloudCdn.Resolve(CdnConfig("43.174.108.150"),
            probe: ip => { probed++; return Fail(ip); },
            hostsLines: new[] { "43.174.108.150\tcloud.nikke-kr.com # op_game" });

        Assert.Equal("hosts", pin!.Source);
        Assert.Equal(0, probed);
    }

    [Fact]
    public void HealPrivateHosts_FillsEmptyCdnCandidates()
    {
        // 「存过空数组就永远空」——候选被清空时 Resolve 只能返回 null，于是 hosts 里没有 cloud 行。
        var cfg = new AppConfig { PrivateHosts = new[] { "global-lobby.nikke-kr.com" }, CloudCdnCandidates = Array.Empty<string>() };
        cfg.HealPrivateHosts();

        Assert.NotEmpty(cfg.CloudCdnCandidates!);
        Assert.Contains("43.174.108.150", cfg.CloudCdnCandidates!);
    }

    [Fact]
    public void HealPrivateHosts_KeepsUserCdnCandidates()
    {
        var cfg = new AppConfig { CloudCdnCandidates = new[] { "203.0.113.9" } };
        cfg.HealPrivateHosts();

        Assert.Equal(new[] { "203.0.113.9" }, cfg.CloudCdnCandidates);
    }
}

/// <summary>首次安装的补丁库判据（27.7 GB 那件事）。</summary>
public class ClientResourceStateTests
{
    [Fact]
    public void Notice_IsSilentWhenClientRootUnknown()
    {
        var cfg = new AppConfig { Root = null, ClientRel = "" };
        Assert.Null(ClientResourceState.Notice(cfg));
    }

    [Fact]
    public void Probe_ReportsMissingStore_WithoutThrowing()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lph-res-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var cfg = new AppConfig { Root = dir, ClientRel = "client" };
            var state = ClientResourceState.Probe(cfg);
            Assert.False(state.Found);
            Assert.Null(state.StorePath);
        }
        finally { Directory.Delete(dir, true); }
    }
}


/// <summary>
/// 2026-12-31 官服路径实测：hosts 里历史残留的 <c>127.0.0.1 *-lobby</c> 被 Unshadow 还原成生效行后，
/// CountLiveLobby 把它算成「已有 6 条官方入口」，EnableOfficialCore 走沿用分支直接丢弃测速结果，
/// lobby/match 继续指回环。这组测试锁住三件事：
///   ① 回环/黑洞 IP 的 lobby 行不算「可用的官方入口」；
///   ② 切官服前把这类回环官方域名行重新压回注释，不留在文件里顶掉实测 IP；
///   ③ 真公网 IP 的官方入口与用户自有域名不被误伤。
/// </summary>
public class OfficialHostsLoopbackTests
{
    static List<string> LegacyLoopbackLines() => new()
    {
        "127.0.0.1\tglobal-lobby.nikke-kr.com",
        "127.0.0.1\tjp-lobby.nikke-kr.com",
        "127.0.0.1\tglobal-match.nikke-kr.com",
        "0.0.0.0\tcloud.nikke-kr.com",
    };

    [Fact]
    public void CountLiveLobby_IgnoresLoopbackAndBlackhole()
    {
        Assert.Equal(0, HostsManager.CountLiveLobby(LegacyLoopbackLines()));
        Assert.Null(HostsManager.FindLobbyIp(LegacyLoopbackLines()));
    }

    [Fact]
    public void CountLiveLobby_CountsUsablePublicIp()
    {
        var lines = new List<string>
        {
            "127.0.0.1\tglobal-lobby.nikke-kr.com",
            "43.169.55.10\tglobal-lobby.nikke-kr.com",
            "43.174.250.69\tjp-lobby.nikke-kr.com",
        };
        Assert.Equal(2, HostsManager.CountLiveLobby(lines));
        Assert.Equal("43.169.55.10", HostsManager.FindLobbyIp(lines));
    }

    [Fact]
    public void ShadowLoopbackOfficial_CommentsLoopbackOfficialDomainsOnly()
    {
        var lines = LegacyLoopbackLines();
        lines.Add("43.169.55.10\tglobal-lobby.nikke-kr.com");
        lines.Add("127.0.0.1\tmy-own.example.com");
        lines.Add("# 127.0.0.1\tus-lobby.nikke-kr.com");

        var n = HostsManager.ShadowLoopbackOfficial(lines);

        Assert.Equal(4, n);
        Assert.StartsWith(HostsManager.ShadowPrefix, lines[0]);
        Assert.Contains("global-lobby.nikke-kr.com", lines[0]);
        Assert.StartsWith(HostsManager.ShadowPrefix, lines[2]);
        Assert.StartsWith(HostsManager.ShadowPrefix, lines[3]);
        // 真公网 IP 的官方入口、用户自有域名、本来已注释的行都不动
        Assert.Equal("43.169.55.10\tglobal-lobby.nikke-kr.com", lines[4]);
        Assert.Equal("127.0.0.1\tmy-own.example.com", lines[5]);
        Assert.Equal("# 127.0.0.1\tus-lobby.nikke-kr.com", lines[6]);
        Assert.Equal(1, HostsManager.CountLiveLobby(lines));
    }

    [Fact]
    public void ShadowLoopbackOfficial_IsIdempotent()
    {
        var lines = LegacyLoopbackLines();
        Assert.Equal(4, HostsManager.ShadowLoopbackOfficial(lines));
        Assert.Equal(0, HostsManager.ShadowLoopbackOfficial(lines));
    }

    [Fact]
    public void ShadowLoopbackOfficial_MatchesCatalogGatewayDomains()
    {
        // 主域名 / 账号 / 论坛 / 网关：官方方案管理的全部域名，只要指向回环都要压回注释
        var lines = new List<string>
        {
            "127.0.0.1\tcos-dev.nikke-kr.com",
            "127.0.0.1\tsea-match.nikke-kr.com",
            "127.0.0.1\tnikke-kr.com",
            "127.0.0.1\tpass.levelinfinite.com",
            "127.0.0.1\twww.blablalink.com",
        };
        Assert.Equal(5, HostsManager.ShadowLoopbackOfficial(lines));
        Assert.All(lines, l => Assert.StartsWith(HostsManager.ShadowPrefix, l));
    }

    [Fact]
    public void ShadowBlockedByPins_CommentsOldEntriesOfPinnedDomainsOnly()
    {
        var lines = new List<string>
        {
            "43.169.55.10\tglobal-match.nikke-kr.com",
            "43.174.250.69\tglobal-lobby.nikke-kr.com",
            "127.0.0.1\tmy-own.example.com",
        };
        var pins = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["global-match.nikke-kr.com"] = "43.174.250.69",
            ["global-lobby.nikke-kr.com"] = "43.174.250.69",
        };

        Assert.Equal(2, HostsManager.ShadowBlockedByPins(lines, pins));
        Assert.StartsWith(HostsManager.ShadowPrefix, lines[0]);
        Assert.StartsWith(HostsManager.ShadowPrefix, lines[1]);
        Assert.Equal("127.0.0.1\tmy-own.example.com", lines[2]);
        Assert.Equal(0, HostsManager.ShadowBlockedByPins(lines, pins));
    }

    [Fact]
    public void ParseOfficialRows_ReadsWrittenRows()
    {
        var block = HostsManager.BuildOfficialBlock(
            new[] { "jp-lobby.nikke-kr.com", "nikke-kr.com", "pass.levelinfinite.com" },
            d => d == "nikke-kr.com" ? "43.174.12.42" : d == "jp-lobby.nikke-kr.com" ? "43.174.250.69" : "43.174.53.130");

        var rows = HostsManager.ParseOfficialRows(block);

        Assert.Equal(3, rows.Count);
        Assert.Equal("43.174.12.42", rows["nikke-kr.com"]);
        Assert.Equal("43.174.53.130", rows["pass.levelinfinite.com"]);
        Assert.Equal("43.174.250.69", rows["jp-lobby.nikke-kr.com"]);
    }
}
