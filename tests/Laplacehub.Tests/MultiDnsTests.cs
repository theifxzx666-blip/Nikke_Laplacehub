using Laplacehub.Core;

namespace Laplacehub.Tests;

/// <summary>
/// <see cref="MultiDns"/> 的离线测试：只锁纯函数行为（报文拼装/解析、v6 池归属判据）。
/// 真实的 UDP 查询依赖网络环境，不进单测（<see cref="SmokeTests"/> 里跑全链路）。
/// </summary>
public class MultiDnsTests
{
    // ---------------------------------------------------------------- 报文拼装

    [Fact]
    public void BuildQuery_标准头与QNAME编码()
    {
        var q = MultiDns.BuildQuery(0x1234, "cloud.nikke-kr.com", 1);

        Assert.Equal(0x12, q[0]);          // ID 高字节
        Assert.Equal(0x34, q[1]);          // ID 低字节
        Assert.Equal(0x01, q[2]);          // RD=1
        Assert.Equal(0x00, q[3]);
        Assert.Equal(0x00, q[4]); Assert.Equal(0x01, q[5]);   // QDCOUNT=1

        // QNAME：5 cloud 8 nikke-kr 3 com 0
        var expect = new byte[] { 5, (byte)'c', (byte)'l', (byte)'o', (byte)'u', (byte)'d',
                                  8, (byte)'n', (byte)'i', (byte)'k', (byte)'k', (byte)'e', (byte)'-', (byte)'k', (byte)'r',
                                  3, (byte)'c', (byte)'o', (byte)'m', 0 };
        var tail = q.Skip(12).ToArray();
        Assert.Equal(expect, tail[..expect.Length]);
        // 类型 A(1) + IN
        Assert.Equal(new byte[] { 0, 1, 0, 1 }, tail[^4..]);
    }

    [Fact]
    public void BuildQuery_AAAA类型编码正确()
    {
        var q = MultiDns.BuildQuery(1, "a.com", 28);
        var tail = q.Skip(12).ToArray();
        Assert.Equal(new byte[] { 0, 28, 0, 1 }, tail[^4..]);   // 28 = AAAA
    }

    // ---------------------------------------------------------------- 报文解析

    static byte[] SynthResponse((int Type, byte[] Rdata, bool CompressedName)[] answers, ushort qd = 1)
    {
        // question: cloud.nikke-kr.com A IN
        var qname = new byte[] { 5, (byte)'c', (byte)'l', (byte)'o', (byte)'u', (byte)'d',
                                 8, (byte)'n', (byte)'i', (byte)'k', (byte)'k', (byte)'e', (byte)'-', (byte)'k', (byte)'r',
                                 3, (byte)'c', (byte)'o', (byte)'m', 0 };
        using var ms = new MemoryStream();
        void W(byte[] b) => ms.Write(b, 0, b.Length);

        W(new byte[] { 0x12, 0x34, 0x81, 0x80, (byte)(qd >> 8), (byte)qd,
                       (byte)(answers.Length >> 8), (byte)answers.Length, 0, 0, 0, 0 });
        W(qname);
        W(new byte[] { 0, 1, 0, 1 });

        foreach (var (type, rdata, compressed) in answers)
        {
            W(compressed ? new byte[] { 0xC0, 0x0C } : qname);   // 名字
            W(new byte[] { (byte)(type >> 8), (byte)type, 0, 1 });
            W(new byte[] { 0, 0, 0, 60 });                        // TTL
            W(new byte[] { (byte)(rdata.Length >> 8), (byte)rdata.Length });
            W(rdata);
        }
        return ms.ToArray();
    }

    [Fact]
    public void ParseAnswers_提取A与AAAA并跳过CNAME()
    {
        // 模拟：CNAME → A → AAAA 的链（污染/CDN 场景最常见的应答结构）
        var cname = new byte[] { 3, (byte)'c', (byte)'d', (byte)'n', 4, (byte)'e', (byte)'d', (byte)'g', (byte)'e', 3, (byte)'n', (byte)'e', (byte)'t', 0 };
        var a = new byte[] { 108, 156, 144, 16 };
        var aaaa = new byte[] { 0x26, 0, 0x90, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x10, 0x0F };
        var buf = SynthResponse(new[] { (5, cname, false), (1, a, true), (28, aaaa, true) });

        var list = MultiDns.ParseAnswers(buf);

        Assert.Equal(2, list.Count);                     // CNAME 的 rdata 是名字，不进结果
        Assert.Contains("108.156.144.16", list);
        Assert.Contains("2600:9000::100f", list);        // IPAddress 规范化后的最短形式
    }

    [Fact]
    public void ParseAnswers_空应答与坏包不抛()
    {
        Assert.Empty(MultiDns.ParseAnswers(Array.Empty<byte>()));

        // 有 header 没有 question 区
        var bogus = new byte[] { 0x12, 0x34, 0x81, 0x80, 0, 0, 0, 0, 0, 0, 0, 0 };
        Assert.Empty(MultiDns.ParseAnswers(bogus));
    }

    // ---------------------------------------------------------------- v6 池归属

    [Fact]
    public void V6PoolFor_按内置候选的v4归属配池()
    {
        var pools = new MultiDns.V6Pools(
            new[] { "2600:9000:1::1", "2600:9000:2::1" },
            new[] { "2402:4e00:1::1", "2402:4e00:2::1" });

        var cloud = MultiDns.V6PoolFor("cloud.nikke-kr.com", null, pools);
        // cloud 内置候选既有 108.156.*（CloudFront）也有 43.174.*（腾讯）→ 双池都配
        Assert.Contains("2600:9000:1::1", cloud);
        Assert.Contains("2402:4e00:1::1", cloud);

        var gateway = MultiDns.V6PoolFor("jp-lobby.nikke-kr.com", null, pools);
        Assert.Contains("2402:4e00:1::1", gateway);      // 内置候选是 43.174.* → EdgeOne 池
        Assert.DoesNotContain("2600:9000:1::1", gateway);
    }

    [Fact]
    public void V6PoolFor_内置候选里两种段都有的域名拿双池()
    {
        var cfg = new AppConfig();
        cfg.HostSeeds["cos-dev.nikke-kr.com"] = new[] { "108.156.144.16" };   // 用户加了 CloudFront 线路

        var pools = new MultiDns.V6Pools(new[] { "2600:9000:1::1" }, new[] { "2402:4e00:1::1" });

        var pool = MultiDns.V6PoolFor("cos-dev.nikke-kr.com", cfg, pools);
        Assert.Contains("2600:9000:1::1", pool);         // 内置是 43.174.* → EdgeOne
        Assert.Contains("2402:4e00:1::1", pool);         // 用户加了 108.156.* → CloudFront 也带上
    }

    [Fact]
    public void V6PoolFor_没有归属信息的域名不带池()
    {
        var pools = new MultiDns.V6Pools(new[] { "2600:9000:1::1" }, new[] { "2402:4e00:1::1" });
        Assert.Empty(MultiDns.V6PoolFor("unknown.example.com", null, pools));
    }

    // ---------------------------------------------------------------- v6 出口探测

    [Fact]
    public void HasLiveV6_重复调用结果一致且缓存()
    {
        // 本机环境里跑两次，结果必须一致（进程内缓存语义）
        var a = MultiDns.HasLiveV6();
        var b = MultiDns.HasLiveV6();
        Assert.Equal(a, b);
    }
}
