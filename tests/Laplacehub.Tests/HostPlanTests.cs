using Laplacehub.Core;

namespace Laplacehub.Tests;

/// <summary>
/// hosts 选优（<see cref="HostPlanBuilder"/> / <see cref="HostCatalog"/>）的判据测试。
///
/// 这组测试锁的是「选错了会怎样」：
///   ① 延迟低但吞吐差的节点必须先被淘汰 —— 2026-12-13 那台机器就是选了 64 ms / 819 KB/s 的，
///      结论是「能连上、进不去」，比连不上更难查。
///   ② 证书不过关的（过期 / 别人的 / 私服自己的）一律不算候选 —— 只看 TCP 通会选中
///      证书 2023 年就过期的 18.65.x 节点，游戏能启动、能选服、登录时 TLS 直接抛错。
///   ③ 官服区块必须「每个域名写自己的 IP」—— 共用一个 IP 是这次迭代之前的做法，
///      日服和北美是不同机房，共用必然有一半人吃亏。
/// </summary>
public class HostPlanTests
{
    [Theory]
    [InlineData("HTTP/1.1 206 Partial Content\r\nContent-Range: bytes 512-1023/4096", true)]
    [InlineData("HTTP/1.1 206 Partial Content\r\nContent-Range: bytes 0-511/4096", false)]
    [InlineData("HTTP/1.1 200 OK\r\nContent-Length: 4096", false)]
    public void SpeedRangeRequiresMatchingPartialResponse(string headers, bool expected)
        => Assert.Equal(expected, HostPlanBuilder.MatchesSpeedRange(headers, 512, 512));

    static IpScore Score(string ip, int ms, CertState cert = CertState.Ok, long? kbps = null) =>
        new(ip, ms, cert, null, kbps, "candidate");

    // ---------------------------------------------------------------- 排序

    [Fact]
    public void Rank_资源域名按吞吐排_延迟低但慢的不能选()
    {
        var rows = new[]
        {
            Score("43.174.12.42", 64, kbps: 819),        // 延迟最低，但只有 819 KB/s
            Score("108.156.144.16", 170, kbps: 6800),    // 延迟高，6.7 MB/s
            Score("43.174.108.150", 90, kbps: 142),
        };

        var best = HostPlanBuilder.Rank(rows, preferThroughput: true);

        Assert.NotNull(best);
        Assert.Equal("108.156.144.16", best!.Ip);
    }

    [Fact]
    public void Rank_网关稳定性得分优先于单次延迟()
    {
        var fastFlaky = Score("flaky", 30) with { StabilityMs = 900 };
        var slowerStable = Score("stable", 55) with { StabilityMs = 140 };

        var best = HostPlanBuilder.Rank(new[] { fastFlaky, slowerStable }, preferThroughput: false);

        Assert.Equal("stable", best!.Ip);
    }

    [Fact]
    public void SeedsFor_账号与论坛域名带内置候选()
    {
        Assert.NotEmpty(HostCatalog.SeedsFor("pass.levelinfinite.com"));
        Assert.NotEmpty(HostCatalog.SeedsFor("aws-na.intlgame.com"));
        Assert.NotEmpty(HostCatalog.SeedsFor("www.blablalink.com"));
        Assert.NotEmpty(HostCatalog.SeedsFor("nikke-kr.com"));
    }

    [Fact]
    public void Rank_网关域名按延迟排()
    {
        var rows = new[]
        {
            Score("a", 170, kbps: 6800),
            Score("b", 64, kbps: 400),
            Score("c", 90),
        };

        var best = HostPlanBuilder.Rank(rows, preferThroughput: false);

        Assert.Equal("b", best!.Ip);
    }

    [Fact]
    public void Rank_证书不过关的一律不作候选()
    {
        var rows = new[]
        {
            Score("expired", 20, CertState.Expired),
            Score("mismatch", 30, CertState.Mismatch),
            Score("untrusted", 40, CertState.Untrusted),
            Score("ok-but-slow", 500, CertState.Ok),
        };

        var best = HostPlanBuilder.Rank(rows, preferThroughput: true);

        Assert.Equal("ok-but-slow", best!.Ip);
    }

    [Fact]
    public void Rank_全不可用时返回null而不是硬塞一个()
    {
        var rows = new[] { Score("x", 10, CertState.Expired), Score("y", 20, CertState.Mismatch) };
        Assert.Null(HostPlanBuilder.Rank(rows, preferThroughput: true));
    }

    [Fact]
    public void Rank_没有吞吐数据时退回按延迟排()
    {
        // cloud 找不到可测的大文件时就是这种情况：不能因为「没速度」就判死
        var rows = new[] { Score("slow", 300), Score("fast", 80) };
        Assert.Equal("fast", HostPlanBuilder.Rank(rows, preferThroughput: true)!.Ip);
    }

    // ---------------------------------------------------------------- 候选池

    [Fact]
    public void SeedsFor_包含内置候选且不含回环()
    {
        var seeds = HostCatalog.SeedsFor("cloud.nikke-kr.com");

        Assert.NotEmpty(seeds);
        Assert.Contains("108.156.144.16", seeds);
        Assert.All(seeds, ip => Assert.True(CloudCdn.IsUsable(ip), $"{ip} 不该进候选池"));
    }

    [Fact]
    public void SeedsFor_用户配置只追加不覆盖()
    {
        var cfg = new AppConfig();
        cfg.HostSeeds["cloud.nikke-kr.com"] = new[] { "203.0.113.9" };

        var seeds = HostCatalog.SeedsFor("cloud.nikke-kr.com", cfg);

        Assert.Contains("203.0.113.9", seeds);
        Assert.Contains("108.156.144.16", seeds);   // 内置的还在
    }

    [Fact]
    public void SeedsFor_用户填回环会被剔掉()
    {
        var cfg = new AppConfig();
        cfg.HostSeeds["cloud.nikke-kr.com"] = new[] { "127.0.0.1", "0.0.0.0" };

        var seeds = HostCatalog.SeedsFor("cloud.nikke-kr.com", cfg);

        Assert.DoesNotContain("127.0.0.1", seeds);
        Assert.DoesNotContain("0.0.0.0", seeds);
    }

    [Fact]
    public void SeedsFor_未单独列出的网关域名走网关兜底池()
    {
        var seeds = HostCatalog.SeedsFor("hmt-match.nikke-kr.com");
        Assert.NotEmpty(seeds);
        Assert.All(seeds, ip => Assert.StartsWith("43.", ip));
    }

    // ---------------------------------------------------------------- 官服区块

    [Fact]
    public void BuildOfficialBlock_每个域名写自己的IP()
    {
        var domains = new[] { "jp-lobby.nikke-kr.com", "us-lobby.nikke-kr.com", "cloud.nikke-kr.com" };
        var map = new Dictionary<string, string>
        {
            ["jp-lobby.nikke-kr.com"] = "43.174.250.69",
            ["us-lobby.nikke-kr.com"] = "43.174.196.205",
            ["cloud.nikke-kr.com"] = "108.156.144.16",
        };

        var block = HostsManager.BuildOfficialBlock(domains, d => map.GetValueOrDefault(d));

        Assert.Contains("43.174.250.69\tjp-lobby.nikke-kr.com", block);
        Assert.Contains("43.174.196.205\tus-lobby.nikke-kr.com", block);
        Assert.Contains("108.156.144.16\tcloud.nikke-kr.com", block);
    }

    [Fact]
    public void BuildOfficialBlock_没有IP的域名跳过而不是写回环()
    {
        var block = HostsManager.BuildOfficialBlock(
            new[] { "jp-lobby.nikke-kr.com", "us-lobby.nikke-kr.com" },
            d => d.Contains("jp") ? "43.174.250.69" : null);

        Assert.Contains("43.174.250.69\tjp-lobby.nikke-kr.com", block);
        Assert.DoesNotContain(block, l => l.Contains("us-lobby"));
        Assert.DoesNotContain(block, l => l.StartsWith("127.0.0.1\t"));
    }

    [Fact]
    public void BuildOfficialBlock_只含ASCII()
    {
        var block = HostsManager.BuildOfficialBlock(
            new[] { "jp-lobby.nikke-kr.com" }, _ => "43.174.250.69");

        // hosts 用 Latin1 读写，中文会被静默写成 '?' —— 区块里出现问号就是这条漏了
        Assert.All(block, l => Assert.All(l, ch => Assert.True(ch < 128, $"非 ASCII：{l}")));
    }

    [Fact]
    public void OfficialDomains_含主域名网关CDN与账号论坛()
    {
        var domains = HostsManager.OfficialDomains().ToArray();

        Assert.Contains("jp-lobby.nikke-kr.com", domains);
        Assert.Contains("global-match.nikke-kr.com", domains);
        Assert.Contains("cloud.nikke-kr.com", domains);
        // 主域名 DNS 在本机被污染成 127.0.0.1 —— 官服方案必须钉（参考 nikke-hosts-studio）
        Assert.Contains("nikke-jp.com", domains);
        Assert.Contains("nikke-kr.com", domains);
        Assert.Contains("nikke-en.com", domains);
        // 账号（Level Infinite Pass）与官方论坛依赖
        Assert.Contains("pass.levelinfinite.com", domains);
        Assert.Contains("sg-act.playerinfinite.com", domains);
        Assert.Contains("aws-na.intlgame.com", domains);
        Assert.Contains("www.blablalink.com", domains);
    }

    [Fact]
    public void PinsForOfficial_有代理时不钉资源CDN()
    {
        var pins = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["jp-lobby.nikke-kr.com"] = "43.174.250.69",
            ["us-match.nikke-kr.com"] = "43.174.196.205",
            ["Cloud.Nikke-KR.com"] = "108.156.144.16", // 大小写混合，过滤必须不区分大小写
        };

        var filtered = HostsManager.PinsForOfficial(pins, new Uri("http://127.0.0.1:7897"));

        Assert.Equal("43.174.250.69", filtered["jp-lobby.nikke-kr.com"]);
        Assert.Equal("43.174.196.205", filtered["us-match.nikke-kr.com"]);
        // 钉了 cloud 就等于把 HTTP(S) 解析在本地完成，代理收不到这个请求
        Assert.False(filtered.ContainsKey("cloud.nikke-kr.com"));
    }

    [Fact]
    public void PinsForOfficial_无代理时原样保留()
    {
        var pins = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["jp-lobby.nikke-kr.com"] = "43.174.250.69",
            ["cloud.nikke-kr.com"] = "108.156.144.16",
        };

        var filtered = HostsManager.PinsForOfficial(pins, null);

        Assert.Equal(2, filtered.Count);
    }

    // ---------------------------------------------------------------- IPv6

    [Fact]
    public void IsUsable_IPv6_公网放行_私有与链路本地剔除()
    {
        // 公网 v6（GUA）必须放行 —— 选优要能选它
        Assert.True(CloudCdn.IsUsable("240e:1234:abcd::16"));
        Assert.True(CloudCdn.IsUsable("2606:4700:3037::6815:2ba9"));

        // 回环 / 全零 / 链路本地 / ULA / v4 映射：全部剔除
        Assert.False(CloudCdn.IsUsable("::1"));
        Assert.False(CloudCdn.IsUsable("::"));
        Assert.False(CloudCdn.IsUsable("fe80::1"));
        Assert.False(CloudCdn.IsUsable("fd12:3456::1"));
        Assert.False(CloudCdn.IsUsable("::ffff:43.174.12.42"));
        Assert.False(CloudCdn.IsUsable(""));
        Assert.False(CloudCdn.IsUsable(null));
    }

    [Fact]
    public void NewTcp_按地址字面量选协议族()
    {
        using var v6 = HostPlanBuilder.NewTcp("240e:1234:abcd::16");
        Assert.Equal(System.Net.Sockets.AddressFamily.InterNetworkV6, v6.Client.AddressFamily);

        using var v4 = HostPlanBuilder.NewTcp("43.174.12.42");
        Assert.Equal(System.Net.Sockets.AddressFamily.InterNetwork, v4.Client.AddressFamily);
    }

    [Fact]
    public void BuildOfficialBlock_IPv6行也是合法hosts行()
    {
        var block = HostsManager.BuildOfficialBlock(
            new[] { "jp-lobby.nikke-kr.com", "cloud.nikke-kr.com" },
            d => d.Contains("cloud") ? "240e:1234:abcd::16" : "43.174.250.69");

        Assert.Contains("240e:1234:abcd::16\tcloud.nikke-kr.com", block);
        Assert.Contains("43.174.250.69\tjp-lobby.nikke-kr.com", block);
        // hosts 用 Latin1 读写 —— v6 冒号也是 ASCII，天然安全
        Assert.All(block, l => Assert.All(l, ch => Assert.True(ch < 128, $"非 ASCII：{l}")));
    }

    // ---------------------------------------------------------------- 官服区块过期重测

    [Fact]
    public void ParseOfficialPlanAt_从区块首行还原选优时间()
    {
        var at = new DateTime(2026, 12, 14, 8, 30, 0);
        var block = HostsManager.BuildOfficialBlock(
            new[] { "jp-lobby.nikke-kr.com" }, _ => "43.174.250.69", at);

        var parsed = HostsManager.ParseOfficialPlanAt(block);

        Assert.Equal(at, parsed);
    }

    [Fact]
    public void IsOfficialSchemaStale_旧版无schema区块判过期_新版与无区块不判()
    {
        var fresh = HostsManager.BuildOfficialBlock(new[] { "jp-lobby.nikke-kr.com" }, _ => "43.174.250.69");
        Assert.False(HostsManager.IsOfficialSchemaStale(fresh));

        var legacy = new List<string>
        {
            HostsManager.OfficialBegin,
            "43.174.250.69\tjp-lobby.nikke-kr.com",
            HostsManager.OfficialEnd
        };
        Assert.True(HostsManager.IsOfficialSchemaStale(legacy));

        // 用户手配（没有我们的官方区块）不判过期
        Assert.False(HostsManager.IsOfficialSchemaStale(new List<string> { "43.174.250.69\tjp-lobby.nikke-kr.com" }));
    }

    [Fact]
    public void ParseOfficialPlanAt_没有区块或用户手配条目返回null()
    {
        Assert.Null(HostsManager.ParseOfficialPlanAt(null));
        Assert.Null(HostsManager.ParseOfficialPlanAt(Array.Empty<string>()));

        // 用户手配 / UsbEAm 写的行：没有区块标记，解析必须返回 null（永不判过期）
        var userOnly = new List<string> { "43.174.250.69\tjp-lobby.nikke-kr.com", "#UHE_something" };
        Assert.Null(HostsManager.ParseOfficialPlanAt(userOnly));

        // 有区块头但没有 plan= 标记（老版本写的）：宁可判不出也别误判
        var legacy = new List<string> { HostsManager.OfficialBegin, "1.2.3.4\tjp-lobby.nikke-kr.com", HostsManager.OfficialEnd };
        Assert.Null(HostsManager.ParseOfficialPlanAt(legacy));
    }

    [Fact]
    public void IsOfficialPlanStale_按小时数判定且可关闭()
    {
        var fresh = HostsManager.BuildOfficialBlock(
            new[] { "jp-lobby.nikke-kr.com" }, _ => "43.174.250.69", DateTime.Now);
        var stale = HostsManager.BuildOfficialBlock(
            new[] { "jp-lobby.nikke-kr.com" }, _ => "43.174.250.69", DateTime.Now.AddHours(-13));

        Assert.False(HostsManager.IsOfficialPlanStale(12, fresh));     // 12h 内：不重测，启动零等待
        Assert.True(HostsManager.IsOfficialPlanStale(12, stale));      // 过期：这次启动重测
        Assert.False(HostsManager.IsOfficialPlanStale(0, stale));      // 0 = 关闭自动重测
        Assert.False(HostsManager.IsOfficialPlanStale(12, null));      // 没有区块：不触发
    }

    // ---------------------------------------------------------------- 计划对象

    [Fact]
    public void Pins_只包含选到IP的域名()
    {
        var plan = new HostPlan
        {
            Picks = new[]
            {
                new DomainPick
                {
                    Domain = "a", Role = HostCatalog.RoleGateway,
                    Rows = Array.Empty<IpScore>(),
                    Best = Score("1.1.1.1", 50)
                },
                new DomainPick
                {
                    Domain = "b", Role = HostCatalog.RoleGateway,
                    Rows = Array.Empty<IpScore>(), Best = null
                },
            }
        };

        Assert.Equal("1.1.1.1", plan.IpOf("a"));
        Assert.Null(plan.IpOf("b"));
        Assert.Single(plan.Pins);
        Assert.Equal(1, plan.UsableCount);
    }

    [Fact]
    public void IpOf_域名大小写不敏感()
    {
        var plan = new HostPlan
        {
            Picks = new[]
            {
                new DomainPick
                {
                    Domain = "Cloud.Nikke-KR.com", Role = HostCatalog.RoleCdn,
                    Rows = Array.Empty<IpScore>(), Best = Score("1.1.1.1", 50)
                }
            }
        };

        Assert.Equal("1.1.1.1", plan.IpOf("cloud.nikke-kr.com"));
    }

    // ---------------------------------------------------------------- 配置自愈

    [Fact]
    public void 老配置没有HostSeeds时选优仍能用内置池()
    {
        var cfg = new AppConfig();
        Assert.NotNull(cfg.HostSeeds);
        Assert.Equal(12, cfg.HostPlanCacheHours);
        Assert.True(cfg.AutoPickCdn);

        // 老配置反序列化后 HostSeeds 会是空字典 —— 不能因此就没有候选
        Assert.NotEmpty(HostCatalog.SeedsFor("cloud.nikke-kr.com", cfg));
    }

    [Fact]
    public void ShouldRetryTls_仅对TCP通但握手失败重试()
    {
        Assert.True(HostPlanBuilder.ShouldRetryTls(CertState.Unreachable, 87));
        Assert.False(HostPlanBuilder.ShouldRetryTls(CertState.Unreachable, null));   // TCP 都不通，重试没意义
        Assert.False(HostPlanBuilder.ShouldRetryTls(CertState.Ok, 87));
        Assert.False(HostPlanBuilder.ShouldRetryTls(CertState.Mismatch, 87));
    }

    [Fact]
    public void LaunchSpeedPick_默认关闭_普通启动不受影响()
    {
        // 「启动前测速」是主动选项：默认必须关，否则每个用户每次启动都要干等几十秒。
        // 首装预热走后台 WarmUpInBackground，与此开关无关。
        var cfg = new AppConfig();
        Assert.False(cfg.LaunchSpeedPick);
        Assert.True(cfg.LaunchClientWithServer);
    }
}
