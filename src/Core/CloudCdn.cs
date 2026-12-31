using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using Laplacehub.Services;

namespace Laplacehub.Core;

/// <summary>
/// <c>cloud.nikke-kr.com</c> 的钉 IP 结果。<c>Source</c> 说明这个 IP 是从哪来的（hosts 沿用 / 候选探测 / DNS）。
/// </summary>
public sealed record CdnPin(string Ip, string Source, string Detail);

/// <summary>
/// 官方 CDN 域名 <c>cloud.nikke-kr.com</c> 的定位与校验。
///
/// 为什么这不是「顺手写一行 hosts」那么简单（2026-12-13 两台机器实测）：
///   ① 这个域名**不能靠 DNS 拿地址**。12-13 上午它被 CNAME 到 <c>black.nikke-kr.com</c>
///      （解析结果是 0.0.1 级黑洞），当天晚上又变成 <c>eo.dnse3.com</c> → CloudFront。
///      解析结果随时在变，而且国内连通性不可靠 —— 必须由本机实测挑，不能写死。
///   ② 但它绝不能指向 127.0.0.1。客户端拿完 ResourceHosts 必做
///      <c>GetVersionAsync → {ResourceBaseURL}/pck/latest-659.txt</c>，而私服
///      <c>cache\prdenv\&lt;hash&gt;\StandaloneWindows64\pck\</c> 是空目录，EpinelPS 对缺失文件
///      直接抛异常 → Kestrel 回 500 空 body → 客户端弹「系统错误」。
///      也就是说：**该走真网的被指到回环，故障会从「无法连线」变成「系统错误」，更难认。**
///   ③ 同一个 IP 不同时段天差地别。12-13 上午 <c>43.174.108.150</c> 有 185 KB/s，
///      晚上掉到 142 KB/s（27.9 GB 要 57 小时），而走 CloudFront 能到 6 MB/s。
///      **钉死某个 IP 等于把「慢」变成「永久慢」**，所以现在改成按本机实测定（见 <see cref="HostPlanBuilder"/>）。
///
/// 所以这里做三件事：从 hosts 沿用已有地址、按实测挑最优节点、把「服务器到底是不是
/// 我们自己的私服」判出来（签发者是 EpinelPS 就说明指错了方向，绝不能采用）。
/// </summary>
public static class CloudCdn
{
    public const string Host = "cloud.nikke-kr.com";

    /// <summary>
    /// 私服证书的签发者特征。命中说明这个 IP 上跑的是我们自己的 Kestrel，
    /// 拿它当 CDN 会直接换来 500。
    /// </summary>
    const string PrivateIssuerMark = "EpinelPS";

    static readonly TimeSpan PerCandidateTimeout = TimeSpan.FromSeconds(3);

    public static bool IsLoopback(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip)) return false;
        var v = ip.Trim();
        return v.Equals("::1", StringComparison.OrdinalIgnoreCase) ||
               v.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
               v.StartsWith("127.", StringComparison.Ordinal);
    }

    /// <summary>能用的公网地址：不是回环，也不是 0.0.0.0/0.0.0.1 这类黑洞占位。</summary>
    public static bool IsUsable(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip)) return false;
        var v = ip.Trim();
        if (IsLoopback(v)) return false;
        if (v.StartsWith("0.", StringComparison.Ordinal) || v is "::" or "::0") return false;

        // IPv6 不可路由段：fe80::/10 链路本地（连公网要 scope id，写 hosts 必然废）、
        // fc00::/7 ULA 私有网、::ffff:x.x.x.x 映射写法（语义混乱，让 v4 用它自己的写法）。
        // DNS 的 AAAA 里混进这些时直接剔掉，别浪费一次探测。
        if (v.Contains(':'))
        {
            var s = v.ToLowerInvariant();
            if (s.StartsWith("fe8") || s.StartsWith("fe9") || s.StartsWith("fea") || s.StartsWith("feb") ||
                s.StartsWith("fc") || s.StartsWith("fd") || s.StartsWith("::ffff:")) return false;
        }
        return true;
    }

    /// <summary>签发者是不是我们自己的私服 CA。是 → 这个地址不能当 CDN 用。</summary>
    public static bool IsPrivateIssuer(string? issuer) =>
        issuer is not null && issuer.Contains(PrivateIssuerMark, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 从 hosts 里读出 <c>cloud.nikke-kr.com</c> 的 IP（第一段）。注释行不算。
    /// EpinelPS 自己也会写一行（带 <c># op_game</c> 尾注），格式与手工行一致。
    /// </summary>
    public static string? IpFromHostsLine(IEnumerable<string>? lines)
    {
        if (lines is null) return null;
        foreach (var line in lines)
        {
            var t = line?.Trim();
            if (string.IsNullOrEmpty(t) || t.StartsWith('#')) continue;
            var parts = t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            if (!parts[1].Equals(Host, StringComparison.OrdinalIgnoreCase)) continue;
            return parts[0];
        }
        return null;
    }

    /// <summary>hosts 里是否有一条「cloud → 回环」的错误映射（老版本手误留下的就是这种）。</summary>
    public static bool HostsPointsToLoopback(IEnumerable<string>? lines)
    {
        var ip = IpFromHostsLine(lines);
        return ip is not null && !IsUsable(ip);
    }

    /// <summary>
    /// 实测一个 IP 能不能当 CDN：TCP 连上 + 用 <c>cloud.nikke-kr.com</c> 做 SNI 握手成功，
    /// 且出示的证书签发者不是私服 CA。第二个条件是关键 —— 只判「握手成功」会把私服自己认成 CDN。
    /// </summary>
    public static async Task<CdnPin?> ProbeAsync(string ip, CancellationToken ct = default)
    {
        if (!IsUsable(ip)) return null;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(PerCandidateTimeout);

        X509Certificate2? cert = null;
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(ip, 443, cts.Token).ConfigureAwait(false);

            using var ssl = new SslStream(tcp.GetStream(), false, (_, c, _, _) =>
            {
                if (c is not null) cert = new X509Certificate2(c);
                return true;
            });

            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = Host,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
            }, cts.Token).ConfigureAwait(false);

            if (IsPrivateIssuer(cert?.Issuer))
                return new CdnPin(ip, "probe", $"TLS 通，但签发者是私服自己（{cert!.Issuer}）—— 这是私服地址，不能当 CDN");

            return new CdnPin(ip, "probe", $"TLS 通，证书 {cert?.Subject ?? "?"}（{cert?.Issuer ?? "?"}）");
        }
        catch (Exception ex)
        {
            return new CdnPin(ip, "probe-failed", NetDiagnostics.Explain(ex));
        }
    }

    /// <summary>
    /// 决定这次「玩私服」要把 cloud 钉到哪个 IP。
    /// 顺序：hosts 里已有的可用地址 → 配置里的候选列表（逐个 TLS 实测）→ 当前 DNS（几乎必然是空的）。
    ///
    /// 2026-12-13 晚第二起「无法连线」复盘：原来「全部探测失败 → 返回 null → hosts 里不写 cloud 行」，
    /// 结果那台机器的区块只有 14 条 lobby、没有 cloud，客户端拿不到 pck 清单，症状和「hosts 没写」一模一样，
    /// 而界面上只有一行日志提到过。探测失败有两种：**真的连不上**，和**当时网络忙/3 秒超时误判**。
    /// 后者占多数 —— 一旦误判，这台机器就永久停在坏状态（用户不会为一个日志行去改高级设置）。
    /// 所以现在：探测失败也要返回第一个候选，标 <c>unverified</c>，由调用方写进去并明确告警。
    /// 仍然**绝不**写回环 —— 那会让 pck 请求打到私服空目录，变成更难认的 500「系统错误」。
    /// </summary>
    public static CdnPin? Resolve(AppConfig cfg, Action<string>? log = null,
                                  Func<string, CdnPin?>? probe = null,
                                  IEnumerable<string>? hostsLines = null,
                                  IProgress<string>? progress = null)
    {
        List<string>? lines;
        if (hostsLines is not null) lines = hostsLines.ToList();
        else
        {
            lines = null;
            try { lines = HostsManager.ReadLines(); }
            catch (Exception ex) { log?.Invoke("  读取 hosts 失败（跳过沿用）：" + ex.Message); }
        }

        var existing = IpFromHostsLine(lines);

        // 默认路径：本机实测挑最优节点（延迟 + 证书 + 吞吐）。
        //
        // 以前这里是「候选列表按顺序挑第一个 TLS 通的」—— 那等于「第一个能连上的」，
        // 连得上不代表下得动。2026-12-13 那台机器选中的节点只有 142 KB/s，
        // 27.9 GB 要 57 小时，表现就是永远卡在 4/7。
        //
        // probe 非空表示调用方在做离线判定（单测注入假结果），走下面确定性的老分支。
        if (probe is null && cfg.AutoPickCdn)
        {
            // 先看「游戏会不会真的走代理」。判据是**系统代理开关**，不是「本机有代理进程」：
            // 2026-12-14 实况 —— 用户关掉 Clash 的「系统代理」后 Clash 仍常驻、7897 仍监听，
            // 旧的 NetProxy.Current() 继续报「本机代理」，于是 cloud 不钉 IP、交给 DNS；
            // 一旦 DNS 缓存里还留着旧的（黑洞）记录，客户端 GetVersionAsync 就失败 → 弹「系统错误」。
            // 游戏不是 HttpClient，只认 WinINET 系统代理，所以这里必须按 SystemProxyEnabled 判。
            // 仍在系统代理开着的场景保留原设计：钉了 IP 请求就绕开代理，加速器白开
            // （2026-12-13 实测同一份文件：钉 IP 直连 0.3 MB/s vs 走代理 4.9 MB/s）。
            // 「系统代理开着就让 cloud 走代理」这条分支默认不再生效（见 AppConfig.CloudViaProxy）。
            // 2026-12-15 00:18 实况：Clash Verge 开了系统代理 → 走这条 → cloud 钉行被省掉，
            // 可官方早把域名 CNAME 到 black.nikke-kr.com 黑洞，客户端资源校验 NameResolutionFailure，
            // 弹的却是「系统错误」这个和网络八竿子打不着的标题，绕了一整轮才定位。
            // DnsReachable 只看「这一刻 DNS 缓存」，几分钟后游戏自己解析就是另一回事，
            // 拿它当开关等于把稳定性赌在缓存 TTL 上 —— 所以默认永远钉 IP。
            // 实测 pin 之后 43.174.12.42 / 18.245.60.23 / 108.156.144.16 三个节点都直接 200。
            if (cfg.CloudViaProxy && NetProxy.SystemProxyEnabled() && DnsReachable(Host))
                return new CdnPin("", "proxy",
                    $"系统代理已开启且 {Host} 解析可用 —— 按配置不钉 IP，让它走代理");

            log?.Invoke($"  {Host} 钉 IP（不依赖 DNS，避开官方黑洞 CNAME 与缓存残留）");

            // 这里**不测吞吐**，只测延迟 + 证书。两个原因：
            //   ① 这个域名的用途是「拿 pck 清单 / catalogue」，都是几百字节到几十 MB，延迟决定卡不卡；
            //   ② 真正 28 GB 的资源本体走的是 sg-gamenative*.file.myqcloud.com（腾讯云），
            //      那个域名由游戏自己解析，hosts 改不到 —— 在 cloud 上测吞吐是在测一条用不上的链路。
            // 实测代价：测 6 个候选的吞吐要多等 20~70 秒，而点「玩私服」不该让人干等。
            // 想看吞吐就点 Hosts 窗口的「测速选优」（主动操作，愿意等）。
            var pick = HostPlanBuilder.PickOne(Host, HostCatalog.RoleCdn, cfg, log, withSpeed: false,
                progress: progress);
            if (pick?.Best is { } best)
            {
                var same = existing is not null && existing.Equals(best.Ip, StringComparison.OrdinalIgnoreCase);
                var speed = best.Kbps is { } k ? $" / {k / 1024.0:N1} MB/s" : "";
                var detail = same
                    ? $"hosts 里已有的地址，实测可用：{best.LatencyMs} ms{speed}"
                    : pick.Rows.Count > 0
                        ? $"本机实测最优：{best.LatencyMs} ms{speed}（按延迟 + 证书选，共 {pick.Rows.Count} 个候选）"
                        : $"本机实测最优：{best.LatencyMs} ms{speed}（沿用缓存结果）";
                return new CdnPin(best.Ip, same ? "hosts" : "picked", detail);
            }

            log?.Invoke($"  本机没探到可用的 {Host} 节点，退回候选顺序");
        }

        if (IsUsable(existing))
            return new CdnPin(existing!, "hosts", "hosts 里已有可用地址，直接沿用");

        if (existing is not null)
            log?.Invoke($"  hosts 里的 {Host} 指向 {existing}（回环/黑洞），需要改写真地址");

        var candidates = (cfg.CloudCdnCandidates ?? Array.Empty<string>())
            .Where(IsUsable)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var failures = new List<string>();
        foreach (var ip in candidates)
        {
            // 单次 3 秒、两个候选就可能 6 秒，而这时恰恰是网络忙的时候。
            // 同一个 IP 重试一次，能挡掉「下载/代理占满带宽导致的假阴性」。
            CdnPin? pin = null;
            for (var attempt = 0; attempt < 2; attempt++)
            {
                pin = (probe ?? DefaultProbe)(ip);
                if (pin is { Source: "probe" }) break;
            }

            if (pin is { Source: "probe" }) return pin;
            if (pin is null) continue;

            failures.Add($"{ip}：{pin.Detail}");
            log?.Invoke($"  候选 {ip} 不可用：{pin.Detail}");
        }

        try
        {
            var addrs = Dns.GetHostAddresses(Host)
                .Select(a => a.ToString())
                .Where(IsUsable)
                .Distinct()
                .ToArray();
            if (addrs.Length > 0)
            {
                var pin = (probe ?? DefaultProbe)(addrs[0]);
                if (pin is { Source: "probe" }) return pin with { Source = "dns" };
            }
        }
        catch (Exception ex) { log?.Invoke($"  {Host} 的 DNS 也解析不出来（{NetDiagnostics.Explain(ex)}）"); }

        // 候选有、但一个都没探通：仍然钉第一个。不写等于把「可能能用」变成「一定不能用」。
        if (candidates.Length > 0)
        {
            var detail = failures.Count > 0 ? string.Join("；", failures) : "探测无结果";
            return new CdnPin(candidates[0], "unverified",
                $"本机没探通，按候选第一个写入（{detail}）");
        }

        return null;
    }

    static CdnPin? DefaultProbe(string ip) => ProbeAsync(ip).GetAwaiter().GetResult();

    /// <summary>
    /// 「不靠 hosts 也能解析到这个域名，并且真连得上」。代理模式下用它决定要不要放弃钉 IP。
    ///
    /// 只判 DNS 有地址不够：2026-12-13 上午这个域名解析到 0.0.1 级黑洞，
    /// 那种「有地址」等于没有。所以再补一次 TCP 实测，1.5 秒封顶。
    /// </summary>
    static bool DnsReachable(string host)
    {
        try
        {
            var ip = Dns.GetHostAddresses(host)
                .Select(a => a.ToString())
                .FirstOrDefault(IsUsable);
            if (ip is null) return false;
            return HostPlanBuilder.LatencyAsync(ip).GetAwaiter().GetResult() is not null;
        }
        catch (Exception ex)
        {
            LogService.Current?.Warn("已忽略非关键异常：" + ex.Message);
            return false;
        }
    }
}
