using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace Laplacehub.Core;

/// <summary>
/// 候选池的「多 DNS 视角合并 + 动态 IPv6 边缘发现」（2026-12-14，借鉴 nikke-hosts-tool 0.6.0）。
///
/// 为什么单靠本机 DNS（<see cref="Dns.GetHostAddresses"/>）不够：
///   · 本地 DNS 被污染时（black.nikke-kr.com CNAME → 127.0.0.1），本机路一个候选都拿不到；
///   · 不同公共 DNS 看到的 CDN 边缘不一样 —— 国内 DNS 偏国内的腾讯云节点，Cloudflare/Google
///     偏 CloudFront 边缘。只问一家等于只看到半个世界。
///
/// 动态 v6 的原理：NIKKE 域名大多不回 AAAA，但同一张 CDN 网络的「捐献者域名」会回 ——
/// CloudFront 问 d1.awsstatic.com 拿 2600:9000:* 池，EdgeOne 问 edgeone.ai 拿 2402:4e00:* 池。
/// 池内地址再对目标域名做严格 TLS 校验（复用 <see cref="HostPlanBuilder.TlsAsync"/>），
/// 证书对不上的自然被淘汰，所以捐献者给错了也不会写进 hosts。
///
/// 实现全部走裸 UDP DNS（拼 QNAME / 解 A+AAAA，自写解析），不引第三方包。
/// </summary>
public static class MultiDns
{
    const ushort TypeA = 1;
    const ushort TypeAaaa = 28;
    static readonly TimeSpan QueryTimeout = TimeSpan.FromMilliseconds(1000);

    /// <summary>解析结果缓存有效期：一次选优会话内复用，过期重查（以前永久缓存，网络切了也不更新）。</summary>
    internal const int ResolveCacheTtlSeconds = 180;
    internal const int PoolCacheTtlSeconds = 300;
    internal const int V6EgressCacheTtlSeconds = 300;

    /// <summary>公共 DNS 池（v4）。国内国外混着放 —— 谁活着用谁，答案由 IsUsable + 实测把关。</summary>
    static readonly string[] V4Servers =
    {
        "1.1.1.1", "1.0.0.1",             // Cloudflare
        "8.8.8.8", "8.8.4.4",             // Google
        "9.9.9.9", "149.112.112.112",     // Quad9
        "223.5.5.5", "223.6.6.6",         // 阿里
        "119.29.29.29",                   // 腾讯
        "114.114.114.114",
        "208.67.222.222",                 // OpenDNS
        "94.140.14.14",                   // AdGuard
    };

    /// <summary>公共 DNS 池（v6）。只在 <see cref="HasLiveV6"/> 为真时才问，否则全是白等。</summary>
    static readonly string[] V6Servers =
    {
        "2606:4700:4700::1111",   // Cloudflare
        "2001:4860:4860::8888",   // Google
        "2620:fe::fe",            // Quad9
        "2402:4e00::",            // 腾讯 DNSPod（境外任播段）
    };

    /// <summary>
    /// v6 捐献者：查这些域名的 AAAA，按前缀收编成边缘池。
    /// 前缀过滤兼做污染防线 —— 本地 DNS 把 edgeone.ai 解成 240e:（国内节点，证书不匹配）时直接被剔。
    /// </summary>
    sealed record Donor(string Domain, string Prefix);

    static readonly Donor[] Donors =
    {
        new("d1.awsstatic.com", "2600:9000:"),      // CloudFront
        new("docs.aws.amazon.com", "2600:9000:"),
        new("aws.amazon.com", "2600:9000:"),
        new("edgeone.ai", "2402:4e00:"),            // 腾讯 EdgeOne
    };

    const int PoolCap = 4;   // 每张池最多带几个 v6 进候选，控制探测耗时

    static readonly ConcurrentDictionary<string, ResolveEntry> ResolveCache = new(StringComparer.OrdinalIgnoreCase);
    static readonly object PoolSync = new();
    static V6Pools? _poolCache;
    static DateTime _poolAt;
    static int _v6Live = -1;   // -1 未测 / 0 无 v6 出口 / 1 有
    static DateTime _v6At;

    sealed record ResolveEntry(DateTime At, string[] Ips);

    /// <summary>一次发现的 v6 边缘池，按 CDN 归属分组。</summary>
    public sealed record V6Pools(IReadOnlyList<string> CloudFront, IReadOnlyList<string> EdgeOne)
    {
        public static readonly V6Pools Empty = new(Array.Empty<string>(), Array.Empty<string>());
    }

    // ---------------------------------------------------------------- 主入口

    /// <summary>
    /// 向所有公共 DNS 并发查 A+AAAA，合并去重（v4 在前）。
    /// 单台 DNS 失败只损失那一路视角，不影响整体。
    /// </summary>
    public static async Task<IReadOnlyList<string>> ResolveAsync(string domain, CancellationToken ct = default)
    {
        var key = domain.Trim().ToLowerInvariant();
        if (ResolveCache.TryGetValue(key, out var hit) &&
            (DateTime.UtcNow - hit.At).TotalSeconds < ResolveCacheTtlSeconds)
            return hit.Ips;

        var servers = HasLiveV6() ? V4Servers.Concat(V6Servers) : V4Servers.AsEnumerable();
        var tasks = servers
            .SelectMany(s => new[] { (Server: s, Type: TypeA), (Server: s, Type: TypeAaaa) })
            .Select(p => QueryAsync(p.Server, BuildQuery(NextId(), key, p.Type), ct))
            .ToArray();

        try { await Task.WhenAll(tasks).ConfigureAwait(false); }
        catch { /* 单路失败已在 QueryAsync 内消化，这里不会抛，防御性兜住 */ }

        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in tasks)
        {
            if (t.Status != TaskStatus.RanToCompletion || t.Result is null) continue;
            foreach (var a in t.Result)
                if (CloudCdn.IsUsable(a) && seen.Add(a)) list.Add(a);
        }

        var merged = list.OrderBy(ip => ip.Contains(':') ? 1 : 0).ToArray();   // v4 优先
        // 取消导致的残缺结果不写缓存，免得把「这一秒没问全」记成 3 分钟的答案
        if (!ct.IsCancellationRequested) ResolveCache[key] = new ResolveEntry(DateTime.UtcNow, merged);
        return merged;
    }

    /// <summary>清空解析缓存与 v6 池缓存（网络切换 / 测试用）。</summary>
    public static void ClearCaches()
    {
        ResolveCache.Clear();
        lock (PoolSync) { _poolCache = null; }
        _v6Live = -1;
    }

    /// <summary>
    /// 用捐献者域名发现 v6 边缘池。缓存 5 分钟（<see cref="PoolCacheTtlSeconds"/>）。
    /// 没有可用的 v6 出口时返回 <see cref="V6Pools.Empty"/>。
    /// </summary>
    public static async Task<V6Pools> DiscoverV6EdgesAsync(CancellationToken ct = default)
    {
        if (!HasLiveV6()) return V6Pools.Empty;
        lock (PoolSync)
        {
            if (_poolCache is { } cached && (DateTime.UtcNow - _poolAt).TotalSeconds < PoolCacheTtlSeconds)
                return cached;
        }

        var tasks = Donors.Select(d => (Donor: d,
                               Task: QueryAsync(d.Domain, BuildQuery(NextId(), d.Domain, TypeAaaa), ct)))
                          .ToArray();
        try { await Task.WhenAll(tasks.Select(t => t.Task)).ConfigureAwait(false); }
        catch { /* 同上 */ }

        var cf = new List<string>();
        var eo = new List<string>();
        foreach (var t in tasks)
        {
            if (t.Task.Status != TaskStatus.RanToCompletion || t.Task.Result is null) continue;
            var pool = t.Donor.Prefix == "2600:9000:" ? cf : eo;
            foreach (var a in t.Task.Result.Where(a => CloudCdn.IsUsable(a) && MatchesPrefix(a, t.Donor.Prefix)))
                if (!pool.Contains(a)) pool.Add(a);
        }

        var result = new V6Pools(cf.Take(PoolCap).ToArray(), eo.Take(PoolCap).ToArray());
        if (!ct.IsCancellationRequested)
            lock (PoolSync) { _poolCache = result; _poolAt = DateTime.UtcNow; }
        return result;
    }

    /// <summary>
    /// 按域名内置候选的 v4 归属，决定给它配哪几张 v6 池：
    /// 候选里有 108.156.*（CloudFront 段）→ 配 CloudFront 池；有 43.174.*（腾讯国际段）→ 配 EdgeOne 池。
    /// 塞满两张池给全部 17 个域名只会让探测时间爆炸 —— 严格 TLS 校验反正会剔掉错配的。
    /// </summary>
    public static IReadOnlyList<string> V6PoolFor(string domain, AppConfig? cfg, V6Pools pools)
    {
        var seeds = HostCatalog.SeedsFor(domain, cfg);
        var wantCf = seeds.Any(s => s.StartsWith("108.156.", StringComparison.Ordinal));
        var wantEo = seeds.Any(s => s.StartsWith("43.174.", StringComparison.Ordinal));

        if (wantCf && wantEo) return pools.CloudFront.Concat(pools.EdgeOne).ToArray();
        if (wantCf) return pools.CloudFront;
        if (wantEo) return pools.EdgeOne;
        return Array.Empty<string>();
    }

    /// <summary>
    /// 本机有没有「真能出公网」的 v6。先看网卡上有没有全局单播地址，
    /// 再拿 Cloudflare 的 v6 任播地址做一次 2 秒的 TCP 试连 ——
    /// 有地址 ≠ 能路由（隧道网络有地址没出口很常见），没出口时 v6 候选只会白白浪费探测时间。
    /// </summary>
    public static bool HasLiveV6()
    {
        var v = _v6Live;
        if (v != -1 && (DateTime.UtcNow - _v6At).TotalSeconds < V6EgressCacheTtlSeconds) return v == 1;

        var ok = false;
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                if (ni.GetIPProperties().UnicastAddresses.Any(u =>
                        u.Address.AddressFamily == AddressFamily.InterNetworkV6 &&
                        CloudCdn.IsUsable(u.Address.ToString())))
                {
                    ok = true;
                    break;
                }
            }
        }
        catch { ok = false; }

        if (ok)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                using var tcp = new TcpClient(AddressFamily.InterNetworkV6);
                tcp.ConnectAsync("2606:4700:4700::1111", 443, cts.Token).GetAwaiter().GetResult();
            }
            catch { ok = false; }   // 有地址没出口
        }

        _v6Live = ok ? 1 : 0;
        _v6At = DateTime.UtcNow;
        return ok;
    }

    // ---------------------------------------------------------------- DNS 报文（公开给测试）

    /// <summary>拼一条标准查询：ID + RD + 1 问题（QNAME + 类型 + IN）。</summary>
    public static byte[] BuildQuery(ushort id, string name, ushort type)
    {
        var labels = name.TrimEnd('.').Split('.');
        var len = 12 + 1 + labels.Sum(l => 1 + l.Length) + 4;
        var buf = new byte[len];

        // header
        buf[0] = (byte)(id >> 8); buf[1] = (byte)id;
        buf[2] = 0x01; buf[3] = 0x00;             // RD=1
        buf[4] = 0; buf[5] = 1;                   // QDCOUNT=1
        // QNAME
        var o = 12;
        foreach (var l in labels)
        {
            if (l.Length is 0 or > 63) throw new ArgumentException($"标签长度非法：{l}");
            buf[o++] = (byte)l.Length;
            Encoding.ASCII.GetBytes(l).CopyTo(buf, o);
            o += l.Length;
        }
        buf[o++] = 0;
        buf[o++] = (byte)(type >> 8); buf[o++] = (byte)type;
        buf[o++] = 0; buf[o] = 1;                 // IN
        return buf;
    }

    /// <summary>
    /// 解析应答里的 A/AAAA 记录（跳过 CNAME —— 它的目标地址会以 A/AAAA 形式跟在后面）。
    /// 兼容压缩指针（0xC0 开头）。解析失败返回空表。
    /// </summary>
    public static List<string> ParseAnswers(byte[] buf) => ParseAnswers(buf, buf.Length);

    public static List<string> ParseAnswers(byte[] buf, int length)
    {
        var result = new List<string>();
        try
        {
            if (length < 12 || (buf[2] & 0x80) == 0) return result;   // 不是应答
            var qd = (buf[4] << 8) | buf[5];
            var an = (buf[6] << 8) | buf[7];

            var o = 12;
            for (var i = 0; i < qd; i++) { o = SkipName(buf, length, o); o += 4; }

            for (var i = 0; i < an && o + 10 <= length; i++)
            {
                o = SkipName(buf, length, o);
                var type = (ushort)((buf[o] << 8) | buf[o + 1]);
                var rdlen = (ushort)((buf[o + 8] << 8) | buf[o + 9]);
                o += 10;
                if (o + rdlen > length) break;

                if (type == TypeA && rdlen == 4)
                    result.Add(new IPAddress(buf.AsSpan(o, 4)).ToString());
                else if (type == TypeAaaa && rdlen == 16)
                    result.Add(new IPAddress(buf.AsSpan(o, 16)).ToString());

                o += rdlen;
            }
        }
        catch (IndexOutOfRangeException) { /* 坏包，按空处理 */ }
        return result;
    }

    /// <summary>跳过一个（可能带压缩指针的）域名。返回名字结束后的偏移。</summary>
    static int SkipName(byte[] buf, int length, int o)
    {
        while (o < length)
        {
            var b = buf[o];
            if ((b & 0xC0) == 0xC0) return o + 2;   // 指针：2 字节
            if (b == 0) return o + 1;
            o += 1 + b;
        }
        return length;
    }

    static bool MatchesPrefix(string addr, string prefix) =>
        addr.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- 单路查询

    /// <summary>
    /// 向一台 DNS 发 UDP 查询。单次超时 1 秒（对齐 nikke-hosts-studio 的 DNSTimeoutMS）：
    /// 12 台服务器 × A/AAAA 两路已足够冗余，超时的那一路直接放弃；
    /// 以前每路还重发一次，49 个域名时最坏每域名白等 2.4 秒，是整轮选优拖慢的主因之一。
    /// </summary>
    static async Task<string[]?> QueryAsync(string server, byte[] query, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(QueryTimeout);

            using var udp = new UdpClient(
                server.Contains(':') ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork);
            await udp.Client.ConnectAsync(server, 53, cts.Token).ConfigureAwait(false);
            await udp.SendAsync(query, cts.Token).ConfigureAwait(false);
            var res = await udp.ReceiveAsync(cts.Token).ConfigureAwait(false);

            var answers = ParseAnswers(res.Buffer);
            return answers.Count == 0 ? Array.Empty<string>() : answers.ToArray();
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            if (ct.IsCancellationRequested) throw;
            return null;
        }
    }

    static ushort NextId() => (ushort)Random.Shared.Next(1, ushort.MaxValue);
}
