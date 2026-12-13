using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;

namespace Laplacehub.Core;

/// <summary>
/// <c>cloud.nikke-kr.com</c> 的钉 IP 结果。<c>Source</c> 说明这个 IP 是从哪来的（hosts 沿用 / 候选探测 / DNS）。
/// </summary>
public sealed record CdnPin(string Ip, string Source, string Detail);

/// <summary>
/// 官方 CDN 域名 <c>cloud.nikke-kr.com</c> 的定位与校验。
///
/// 为什么这不是「顺手写一行 hosts」那么简单（2026-12-13 另一台机器实测）：
///   ① 这个域名现在全球 DNS 都被 CNAME 到 <c>black.nikke-kr.com</c>，解析结果要么 NXDOMAIN、
///      要么 0.0.1 级黑洞。**不能靠 DNS 拿地址，必须写死 IP。**
///   ② 但它绝不能指向 127.0.0.1。客户端拿完 ResourceHosts 必做
///      <c>GetVersionAsync → {ResourceBaseURL}/pck/latest-659.txt</c>，而私服
///      <c>cache\prdenv\&lt;hash&gt;\StandaloneWindows64\pck\</c> 是空目录，EpinelPS 对缺失文件
///      直接抛异常 → Kestrel 回 500 空 body → 客户端弹「系统错误」。
///      也就是说：**该走真网的被指到回环，故障会从「无法连线」变成「系统错误」，更难认。**
///   ③ 参考机上它是真公网 IP + DigiCert 真证书，只有 13 个 lobby/intlgame 域名走回环。
///
/// 所以这里做三件事：从 hosts 沿用已有非回环地址、用候选列表做 TLS 实测、把「服务器到底是不是
/// 我们自己的私服」判出来（签发者是 EpinelPS-CA 就说明指错了方向，绝不能采用）。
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
        return !(v.StartsWith("0.", StringComparison.Ordinal) || v is "::" or "::0");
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
    /// 全都拿不到就返回 null，调用方**不要**写回环顶上去 —— 那正是 500 的来源。
    /// </summary>
    public static CdnPin? Resolve(AppConfig cfg, Action<string>? log = null)
    {
        List<string>? lines = null;
        try { lines = HostsManager.ReadLines(); }
        catch (Exception ex) { log?.Invoke("  读取 hosts 失败（跳过沿用）：" + ex.Message); }

        var existing = IpFromHostsLine(lines);
        if (IsUsable(existing))
            return new CdnPin(existing!, "hosts", "hosts 里已有可用地址，直接沿用");

        if (existing is not null)
            log?.Invoke($"  hosts 里的 {Host} 指向 {existing}（回环/黑洞），需要改写真地址");

        foreach (var ip in cfg.CloudCdnCandidates ?? Array.Empty<string>())
        {
            if (!IsUsable(ip)) continue;
            var pin = ProbeAsync(ip).GetAwaiter().GetResult();
            if (pin is null) continue;
            if (pin.Source == "probe") return pin;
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
                var pin = ProbeAsync(addrs[0]).GetAwaiter().GetResult();
                if (pin is { Source: "probe" }) return pin with { Source = "dns" };
            }
        }
        catch (Exception ex) { log?.Invoke($"  {Host} 的 DNS 也解析不出来（{NetDiagnostics.Explain(ex)}）"); }

        return null;
    }
}
