using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;

namespace Laplacehub.Core;

/// <summary>
/// 一个私服域名的连通性实测结果。<c>Detail</c> 是给人看的一句话，<c>Local</c> 表示解析结果是不是全指向本机，
/// <c>ExpectedRemote</c> 表示这个域名**本来就不该**指本机（目前只有 <c>cloud.nikke-kr.com</c>）。
/// </summary>
public sealed record HostProbe(
    string Host,
    string[] Addresses,
    bool Local,
    string Tcp,
    long TcpMs,
    string? TlsError,
    string? CertSubject,
    string? CertIssuer,
    string? CertExpires,
    bool ExpectedRemote = false)
{
    public bool DnsOk => Addresses.Length > 0;

    /// <summary>解析方向对不对：该走回环的走回环，该走真网的走真网。</summary>
    public bool AddressedRight => DnsOk && (ExpectedRemote ? !Local : Local);
}

/// <summary>
/// 「登录成功、进不去游戏」这一类故障的定位探针。
///
/// 2026-12-13 的现场：服务端日志证明账号密码校验通过、authtoken 已下发，
/// 但之后九十秒内一条 lobby 请求都没有 —— 也就是问题根本不在服务端逻辑里，
/// 而在「客户端拿不到本地地址 / TLS 过不去」这一段。当时诊断包里没有 hosts、
/// 没有域名解析结果、没有 TLS 握手结论，只能靠猜。
///
/// 这里把这一段全落盘：hosts 原文、每个域名的解析地址、443 的 TCP 与 TLS 实测、
/// 443 上实际出示的证书主体/签发者/有效期。任何时候「进不去游戏」都能一眼分清
/// 「没走本机」和「走了本机但握手不过」。
/// </summary>
public static class ConnectivityProbe
{
    static readonly TimeSpan PerHostTimeout = TimeSpan.FromSeconds(3);

    /// <summary>hosts 原文。Windows 上就在 System32 下，改动全靠这个文件。</summary>
    public static string HostsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "etc", "hosts");

    public static string HostsText()
    {
        try
        {
            var path = HostsPath;
            if (!File.Exists(path)) return $"（找不到 {path}）";
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return DiagnosticsService.Redact(reader.ReadToEnd());
        }
        catch (Exception ex)
        {
            return "读取失败：" + ex.Message;
        }
    }

    /// <summary>options：并发探测所有域名。任何一个失败都只写进结果，不抛。</summary>
    public static async Task<IReadOnlyList<HostProbe>> ProbeAsync(
        IReadOnlyList<string> hosts, int port, IReadOnlyCollection<string>? expectedRemote = null, CancellationToken ct = default)
    {
        if (hosts.Count == 0) return Array.Empty<HostProbe>();

        var remote = new HashSet<string>(expectedRemote ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        using var gate = new SemaphoreSlim(8);
        var tasks = hosts.Distinct(StringComparer.OrdinalIgnoreCase).Select(async host =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try { return await ProbeOneAsync(host, port, remote.Contains(host), ct).ConfigureAwait(false); }
            finally { gate.Release(); }
        });

        return await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    /// <summary>同步入口：诊断包导出走这条（并发 + 单条 3 秒封顶）。</summary>
    public static IReadOnlyList<HostProbe> Probe(
        IReadOnlyList<string> hosts, int port, IReadOnlyCollection<string>? expectedRemote = null)
    {
        try { return ProbeAsync(hosts, port, expectedRemote).GetAwaiter().GetResult(); }
        catch (Exception ex) { return [new HostProbe("<probe>", [], false, "探测失败：" + ex.Message, 0, null, null, null, null)]; }
    }

    static async Task<HostProbe> ProbeOneAsync(string host, int port, bool expectedRemote, CancellationToken ct)
    {
        string[] addresses;
        try
        {
            addresses = Dns.GetHostAddresses(host).Select(a => a.ToString()).ToArray();
        }
        catch (Exception ex)
        {
            return new HostProbe(host, [], false, "域名解析失败：" + NetDiagnostics.Explain(ex), 0, null, null, null, null, expectedRemote);
        }

        if (addresses.Length == 0)
            return new HostProbe(host, [], false, "域名解析为空（被 DNS 拦截或 hosts 写错）", 0, null, null, null, null, expectedRemote);

        var local = addresses.All(a => a is "127.0.0.1" or "::1");
        var target = addresses.FirstOrDefault(a => a is not "::1") ?? addresses[0];

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(PerHostTimeout);

        var sw = Stopwatch.StartNew();
        using var tcp = new TcpClient();
        try
        {
            await tcp.ConnectAsync(target, port, cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            sw.Stop();
            var hint = local ? "本机没在监听" : "解析到了外网地址且连不上";
            return new HostProbe(host, addresses, local, $"连接失败（{hint}）：{NetDiagnostics.Explain(ex)}", sw.ElapsedMilliseconds, null, null, null, null, expectedRemote);
        }

        sw.Stop();
        var tcpMs = sw.ElapsedMilliseconds;

        // 只有连上了才值得握手。握手用「不校验证书」的方式做，目的不是判对错，
        // 而是把「到底出示了哪张证书」抓出来 —— 证书名不匹配正是客户端报
        // 「无法连线到服务器」最常见的原因之一。
        X509Certificate2? cert = null;
        try
        {
            using var ssl = new SslStream(tcp.GetStream(), false, (_, c, _, _) =>
            {
                if (c is not null) cert = new X509Certificate2(c);
                return true;
            });

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(PerHostTimeout);

            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = host,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
            }, timeout.Token).ConfigureAwait(false);

            return new HostProbe(host, addresses, local, $"TCP 通（{tcpMs} ms），TLS 握手成功",
                tcpMs, null, cert?.Subject, cert?.Issuer, cert?.NotAfter.ToString("yyyy-MM-dd"), expectedRemote);
        }
        catch (Exception ex)
        {
            return new HostProbe(host, addresses, local, $"TCP 通（{tcpMs} ms），TLS 握手失败",
                tcpMs, NetDiagnostics.Explain(ex), cert?.Subject, cert?.Issuer, cert?.NotAfter.ToString("yyyy-MM-dd"), expectedRemote);
        }
    }

    /// <summary>给诊断包 owner 看的一句话结论：方向对了、握手成功，才叫「客户端这条路是通的」。</summary>
    public static string Verdict(IReadOnlyList<HostProbe> probes)
    {
        if (probes.Count == 0) return "没有可探测的域名（配置里的 PrivateHosts 是空的）";

        var noDns = probes.Where(p => !p.DnsOk).ToList();
        if (noDns.Count > 0)
            return $"{noDns.Count}/{probes.Count} 个域名解析不出来（{string.Join("、", noDns.Take(4).Select(p => p.Host))}）—— " +
                   "这些域名已被官方指向黑洞，必须靠 hosts 写死地址。先点「玩私服」重写 hosts，再点诊断。";

        var wrong = probes.Where(p => !p.AddressedRight).ToList();
        if (wrong.Count > 0)
        {
            var cdnWrong = wrong.Where(p => p.ExpectedRemote).ToList();
            if (cdnWrong.Count > 0)
                return $"{CloudCdn.Host} 被指到了本机 —— 客户端要的补丁清单（pck/latest-659.txt）在私服里是空目录，" +
                       "会回 500 空响应、弹「系统错误」。它必须指向真 CDN（点「玩私服」会自动改）。";
            return $"{wrong.Count}/{probes.Count} 个域名没有指向本机（{string.Join("、", wrong.Take(4).Select(p => p.Host))}）—— " +
                   "这些请求会打到真实服务器，客户端会报「无法连线到服务器」。先点「玩私服」重写 hosts，再点诊断。";
        }

        var broken = probes.Where(p => p.TlsError is not null).ToList();
        if (broken.Count > 0)
            return $"{broken.Count}/{probes.Count} 个域名 TCP 通了但 TLS 握手失败（{string.Join("、", broken.Take(4).Select(p => p.Host))}）—— " +
                   "多半是根证书没装或服务端没在 443 上监听。";

        return $"全部 {probes.Count} 个域名方向正确且握手成功 —— 客户端到服务端这一层是通的，" +
               "问题在更后面的接口/数据（看服务端日志里的 POST /v1/... 与 Game is requesting）。";
    }
}
