using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Laplacehub.Services;

namespace Laplacehub.Core;

/// <summary>一个 IP 的证书体检结论。<see cref="Ok"/> 之外的一律不能写进 hosts。</summary>
public enum CertState
{
    /// <summary>链完整、域名对得上、没过期、且不是我们自己的私服证书。</summary>
    Ok,

    /// <summary>证书属于别人（含「签发者是私服自己」这种）。</summary>
    Mismatch,

    /// <summary>SAN 对得上但已过期 —— 游戏会在 TLS 阶段直接拒绝，表现为「能选服、登录失败」。</summary>
    Expired,

    /// <summary>链验不过（缺中间证书 / 自签根没装）。</summary>
    Untrusted,

    /// <summary>连不上或握手超时。</summary>
    Unreachable
}

/// <summary>单个 IP 的实测结果。<c>Source</c> 是 candidate / dns / hosts。</summary>
public sealed record IpScore(
    string Ip,
    int? LatencyMs,
    CertState Cert,
    string? Note,
    long? Kbps,
    string Source)
{
    public bool Usable => Cert == CertState.Ok && LatencyMs is not null;

    public string CertText => Cert switch
    {
        CertState.Ok => "OK",
        CertState.Mismatch => "不符",
        CertState.Expired => "过期",
        CertState.Untrusted => "不受信",
        _ => "不通"
    };
}

/// <summary>一个域名选出的结果。<c>Best</c> 为 null 表示这个域名没有可用 IP。</summary>
public sealed class DomainPick
{
    public required string Domain { get; init; }
    public required string Role { get; init; }
    public required IReadOnlyList<IpScore> Rows { get; init; }
    public IpScore? Best { get; init; }

    public string? Ip => Best?.Ip;
    public bool Usable => Best is not null;

    public string Summary => Best is null
        ? "无可用 IP"
        : $"{Best.Ip} {Best.LatencyMs} ms{CertPart()}{(Best.Kbps is { } k ? $" · {k / 1024.0:N1} MB/s" : "")}";

    string CertPart() => Best is { Cert: not CertState.Ok } ? $"（{Best.CertText}）" : "";
}

/// <summary>
/// 一次选优的完整结果（每个域名一条）。可落盘当缓存，也可直接喂给 <see cref="HostsManager"/>。
/// </summary>
public sealed class HostPlan
{
    public DateTime At { get; init; } = DateTime.Now;
    public bool FromCache { get; init; }
    public required IReadOnlyList<DomainPick> Picks { get; init; }
    public string Verdict { get; init; } = "";

    public DomainPick? For(string domain) =>
        Picks.FirstOrDefault(p => p.Domain.Equals(domain, StringComparison.OrdinalIgnoreCase));

    public string? IpOf(string domain) => For(domain)?.Ip;

    /// <summary>可用域名的「域名 → IP」映射，写 hosts 时用。</summary>
    public IReadOnlyDictionary<string, string> Pins
    {
        get
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Picks)
                if (p.Ip is { } ip) map[p.Domain] = ip;
            return map;
        }
    }

    public int UsableCount => Picks.Count(p => p.Usable);
}

/// <summary>
/// 按「本机网络实际情况」给每个域名挑边缘节点。
///
/// 判据三个，缺一不可（社区工具 nikke-hosts-tool 踩过的坑，这里全部照抄）：
///   ① <b>延迟</b>：TCP 443 建连，先预热 1 次再测 4 次取最优。不预热会虚高 50%~100%。
///   ② <b>证书</b>：SAN 匹配 + 严格链校验 + 有效期。只看 SAN 会选到 2023 年就过期的节点。
///   ③ <b>吞吐</b>：只对资源域名测（2 MB 采样两次取最好）。延迟低不代表下得动。
///
/// 另外一条本项目独有的判据：<b>签发者是 EpinelPS 的一律排除</b>。我们把私服根证书装进了系统，
/// 所以私服自己那张证书链是「验得过」的 —— 不显式排除的话，会把私服地址当成 CDN 选出来，
/// 结果是客户端拿到 500 空包弹「系统错误」。
/// </summary>
public static class HostPlanBuilder
{
    static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(1.5);
    static readonly TimeSpan TlsTimeout = TimeSpan.FromSeconds(5);
    static readonly TimeSpan SpeedCap = TimeSpan.FromSeconds(6);
    const int Warmup = 1;
    const int Rounds = 4;
    const int SpeedBytes = 2 * 1024 * 1024;

    /// <summary>测速路径缓存：探通过的那条记下来，下次不用再挨个试。</summary>
    public static string SpeedPathCache => Path.Combine(ConfigStore.DataDir, "host-speed-path.txt");

    public static string PlanCachePath => Path.Combine(ConfigStore.DataDir, "host-plan.json");

    /// <summary>
    /// 清掉选优缓存（服务端更新完成后调用）。下一次启动私服 / 切官服会重新实测。
    /// 不删 <see cref="SpeedPathCache"/> —— 测速路径与线路无关，包更新后仍然有效。
    /// </summary>
    public static void Invalidate()
    {
        try { File.Delete(PlanCachePath); }
        catch (FileNotFoundException) { /* 本来就没有，正合心意 */ }
        catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }
    }

    // ------------------------------------------------------------------ 主入口

    /// <summary>
    /// 给一批域名选 IP。命中缓存（且缓存里的 IP 仍连得上）就直接返回，否则全量实测。
    /// </summary>
    public static HostPlan Build(
        IReadOnlyList<(string Domain, string Role)> targets,
        AppConfig? cfg = null,
        Action<string>? log = null,
        bool withSpeed = true,
        bool allowCache = true,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (targets.Count == 0)
            return new HostPlan { Picks = Array.Empty<DomainPick>(), Verdict = "没有要选的域名" };

        // 1) 缓存：目标域名全在缓存里 + 未过期 + 这些 IP 仍连得上
        if (allowCache && LoadCache(cfg?.HostPlanCacheHours ?? 12) is { } cached &&
            CachedStillAlive(cached, targets, log))
        {
            // 只取这次要的那几条 —— 缓存里可能还存着官服的 17 个域名，
            // 原样返回会让私服模式把 17 条全写进 hosts（那会把大厅请求打到公网）。
            var subset = targets
                .Select(t => cached.For(t.Domain))
                .Where(p => p is not null)
                .Select(p => p!)
                .ToArray();

            if (subset.Length == targets.Count)
            {
                log?.Invoke($"  沿用 {cached.At:MM-dd HH:mm} 的选优结果（缓存命中）");
                return new HostPlan
                {
                    At = cached.At,
                    FromCache = true,
                    Picks = subset,
                    Verdict = cached.Verdict
                };
            }
        }

        // 2) 全量实测：域名之间并发，域名内的候选串行（同一个域名要复用连接做 TLS）
        var speedPath = withSpeed ? ResolveSpeedPath(log) : null;
        var results = new DomainPick[targets.Count];
        var gate = new SemaphoreSlim(6);
        var done = 0;

        var tasks = targets.Select(async (t, index) =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                results[index] = await ProbeDomainAsync(t.Domain, t.Role, cfg, speedPath, log, ct, progress)
                    .ConfigureAwait(false);
                var n = Interlocked.Increment(ref done);
                progress?.Report($"[{n}/{targets.Count}] {t.Domain} → {results[index].Summary}");
            }
            catch (Exception ex)
            {
                results[index] = new DomainPick
                {
                    Domain = t.Domain,
                    Role = t.Role,
                    Rows = Array.Empty<IpScore>(),
                    Best = null
                };
                log?.Invoke($"  {t.Domain} 探测异常：{NetDiagnostics.Explain(ex)}");
            }
            finally { gate.Release(); }
        });

        try { Task.WhenAll(tasks).GetAwaiter().GetResult(); }
        catch (AggregateException ex) { log?.Invoke("  探测整体失败：" + NetDiagnostics.Explain(ex)); }

        var plan = new HostPlan
        {
            At = DateTime.Now,
            Picks = results,
            Verdict = Describe(results)
        };

        if (plan.UsableCount > 0) SaveCache(plan);
        return plan;
    }

    /// <summary>单域名选优。私服模式下只用到这一个（cloud）。</summary>
    public static DomainPick? PickOne(string domain, string role, AppConfig? cfg = null,
                                      Action<string>? log = null, bool withSpeed = true,
                                      CancellationToken ct = default,
                                      IProgress<string>? progress = null)
    {
        var plan = Build(new[] { (domain, role) }, cfg, log, withSpeed, allowCache: true,
            progress: progress, ct: ct);
        return plan.For(domain);
    }

    /// <summary>
    /// 后台预热线路：清掉旧缓存，把 hosts 会钉的所有域名（网关 + 资源 CDN，共 14 个）
    /// 完整实测一遍（延迟 + 证书 + 吞吐），结果写进缓存。
    /// 用途：客户端首装完成 —— 用户刚等完几十 GB 的下载，不差这几分钟，
    /// 而第一次启动/下载就能直接用上最优节点，不会因为没有优化而慢。
    /// 异步触发、失败只记日志，绝不阻塞安装流程本身。
    /// </summary>
    public static void WarmUpInBackground(AppConfig cfg, Action<string>? log = null) => Task.Run(() =>
    {
        try
        {
            Invalidate();
            var targets = HostCatalog.IntlTargets
                .Where(t => t.Role is HostCatalog.RoleGateway or HostCatalog.RoleCdn)
                .ToArray();
            log?.Invoke($"线路预热开始：后台实测 {targets.Length} 个域名（延迟 + 证书 + 吞吐），不影响安装结果");
            Build(targets, cfg, log, withSpeed: true, allowCache: false);
            log?.Invoke("线路预热完成，选优结果已缓存；下次启动私服/官服直接用上最优节点");
        }
        catch (Exception ex)
        {
            LogService.Current?.Warn("线路预热失败（不影响使用，下次启动会自动实测）：" + ex.Message);
        }
    });

    /// <summary>缓存里这些 IP 现在还能不能连上（一次 TCP，1.5 秒封顶，并发）。</summary>
    static bool CachedStillAlive(HostPlan cached, IReadOnlyList<(string Domain, string Role)> targets,
                                 Action<string>? log)
    {
        var picks = targets
            .Select(t => cached.For(t.Domain))
            .Where(p => p?.Ip is not null)
            .Select(p => p!)
            .ToArray();

        // 缓存里缺域名不算「活着」，交给全量探测去补
        if (picks.Length != targets.Count || picks.Length == 0) return false;

        var ok = 0;
        var tasks = picks.Select(async p =>
        {
            if (await LatencyAsync(p.Ip!, ct: CancellationToken.None).ConfigureAwait(false) is not null)
                Interlocked.Increment(ref ok);
        });

        try { Task.WhenAll(tasks).GetAwaiter().GetResult(); }
        catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }

        var alive = ok >= Math.Max(1, picks.Length - 1);
        if (!alive) log?.Invoke($"  缓存里有 {picks.Length - ok} 个地址已连不上，重新测速");
        return alive;
    }

    // ------------------------------------------------------------------ 单域名探测

    /// <summary>
    /// 单域名探测。progress 逐候选上报 —— 一次完整实测最坏要 20+ 秒/候选
    /// （预热+4 次延迟 + TLS + 2×2 MB 吞吐），没有逐候选反馈时用户只会看到
    /// 几分钟一动不动，误以为程序卡死（2026-12-14 用户实测反馈）。
    /// </summary>
    static async Task<DomainPick> ProbeDomainAsync(string domain, string role, AppConfig? cfg,
                                                   string? speedPath, Action<string>? log,
                                                   CancellationToken ct,
                                                   IProgress<string>? progress = null)
    {
        var candidates = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string? ip, string source, List<(string Ip, string Source)> into)
        {
            if (!CloudCdn.IsUsable(ip)) return;
            if (!seen.Add(ip!)) return;
            into.Add((ip!, source));
        }

        var all = new List<(string Ip, string Source)>();
        foreach (var ip in HostCatalog.SeedsFor(domain, cfg)) Add(ip, "candidate", all);

        // DNS 也當候选：如果这台机器的 DNS 恰好没被污染，它给的地址通常就是最近的节点
        foreach (var ip in SafeDns(domain)) Add(ip, "dns", all);

        // hosts 里现有的那条：可能用户手工填过好地址，值得一起测
        foreach (var ip in new[] { CloudCdn.IpFromHostsLine(SafeHostsLines()) }) Add(ip, "hosts", all);

        // 多 DNS 视角合并（2026-12-14，借鉴 nikke-hosts-tool 0.6）：
        // 本地 DNS 被污染（black CNAME）或只看到半个世界时，公共 DNS 能补出别的边缘节点
        try
        {
            var before = all.Count;
            foreach (var ip in await MultiDns.ResolveAsync(domain, ct).ConfigureAwait(false))
                Add(ip, "mdns", all);
            if (all.Count > before)
                log?.Invoke($"  多 DNS 为 {domain} 补充 {all.Count - before} 个候选");
        }
        catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }

        // 动态 v6 边缘：只在本机真有 v6 出口时才值得测（没出口的 v6 每个白等 7.5 秒）
        if (MultiDns.HasLiveV6())
        {
            try
            {
                var pools = await MultiDns.DiscoverV6EdgesAsync(ct).ConfigureAwait(false);
                foreach (var ip in MultiDns.V6PoolFor(domain, cfg, pools)) Add(ip, "v6", all);
            }
            catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }
        }

        // 探测耗时 ∝ 候选数，超上限按优先级裁（前面的来源优先级更高）
        const int maxCandidates = 16;
        if (all.Count > maxCandidates)
        {
            log?.Invoke($"  候选 {all.Count} 个超出上限，裁到 {maxCandidates}");
            all.RemoveRange(maxCandidates, all.Count - maxCandidates);
        }

        if (all.Count == 0)
            return new DomainPick { Domain = domain, Role = role, Rows = Array.Empty<IpScore>(), Best = null };

        var rows = new List<IpScore>(all.Count);
        for (var ci = 0; ci < all.Count; ci++)
        {
            var (ip, source) = all[ci];
            ct.ThrowIfCancellationRequested();

            progress?.Report($"[{domain}] {ci + 1}/{all.Count} 候选 {ip}（{source}）：测延迟…");
            var ms = await LatencyAsync(ip, ct: ct).ConfigureAwait(false);
            if (ms is null)
            {
                rows.Add(new IpScore(ip, null, CertState.Unreachable, null, null, source));
                progress?.Report($"[{domain}] {ci + 1}/{all.Count} 候选 {ip}：连不上，跳过");
                continue;
            }

            var (state, note, _) = await TlsAsync(ip, domain, ct).ConfigureAwait(false);
            long? kbps = null;

            // 只有资源域名、且证书过关、且找到了可测的大文件，才值得花 6 秒测吞吐
            if (state == CertState.Ok && role == HostCatalog.RoleCdn && speedPath is not null)
            {
                progress?.Report($"[{domain}] {ci + 1}/{all.Count} 候选 {ip}：{ms}ms，证书 OK，测吞吐…");
                kbps = await ThroughputAsync(ip, domain, speedPath, ct).ConfigureAwait(false);
            }

            rows.Add(new IpScore(ip, ms, state, note, kbps, source));

            var speed = kbps is { } k ? $" · {k / 1024.0:N1} MB/s" : "";
            var verdict = state == CertState.Ok ? "✓" : $"{state switch { CertState.Expired => "过期", CertState.Mismatch => "证书不符", CertState.Untrusted => "不受信", _ => "不通" }}";
            progress?.Report($"[{domain}] {ci + 1}/{all.Count} 候选 {ip}：{ms}ms{speed} {verdict}");
        }

        var best = Rank(rows, role == HostCatalog.RoleCdn);
        if (best is null && rows.Count > 0)
            log?.Invoke($"  {domain}：{rows.Count} 个候选全不可用（{string.Join("；", rows.Take(3).Select(r => $"{r.Ip} {r.CertText}{(r.Note is null ? "" : " " + r.Note)}"))}）");

        return new DomainPick { Domain = domain, Role = role, Rows = rows, Best = best };
    }

    /// <summary>
    /// 排序：证书过关的才算候选；资源域名有吞吐就按吞吐排（降序），否则按延迟（升序）。
    ///
    /// 「有吞吐就按吞吐」不能改成「延迟 + 吞吐加权」—— 实测 64 ms / 819 KB/s 和
    /// 170 ms / 6.7 MB/s 摆在一起，加权还会选前者，那就是重演「能连上但进不去」。
    /// </summary>
    public static IpScore? Rank(IReadOnlyList<IpScore> rows, bool preferThroughput)
    {
        var good = rows.Where(r => r.Usable).ToList();
        if (good.Count == 0) return null;

        return preferThroughput && good.Any(r => r.Kbps is > 0)
            ? good.OrderByDescending(r => r.Kbps ?? 0).ThenBy(r => r.LatencyMs ?? int.MaxValue).First()
            : good.OrderBy(r => r.LatencyMs ?? int.MaxValue).ThenByDescending(r => r.Kbps ?? 0).First();
    }

    // ------------------------------------------------------------------ 测量

    /// <summary>
    /// 按地址字面量建 socket：IPv6 字面量必须显式用 v6 协议族 ——
    /// 无参 <see cref="TcpClient"/> 默认 v4，拿去连 v6 地址只会得到「地址族不匹配」。
    /// </summary>
    public static TcpClient NewTcp(string ip) => new(
        ip.Contains(':') ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork);

    /// <summary>TCP 443 建连耗时（毫秒，取最优）。预热 1 次丢弃，避免冷启动虚高。</summary>
    public static async Task<int?> LatencyAsync(string ip, int port = 443, CancellationToken ct = default)
    {
        int? best = null;
        for (var i = 0; i < Warmup + Rounds; i++)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(ConnectTimeout);

            using var tcp = NewTcp(ip);
            var sw = Stopwatch.StartNew();
            try
            {
                await tcp.ConnectAsync(ip, port, cts.Token).ConfigureAwait(false);
                sw.Stop();
                if (i >= Warmup)
                {
                    var ms = (int)sw.ElapsedMilliseconds;
                    best = best is null ? ms : Math.Min(best.Value, ms);
                }
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException)
            {
                // 单轮失败不算死：拥塞链路上偶发丢一个 SYN 很常见
            }
            finally
            {
                try { tcp.Close(); } catch { /* 无所谓 */ }
            }
        }
        return best;
    }

    /// <summary>
    /// 用目标域名做 SNI 握手，把证书抓下来判三件事：过期 / 是不是别人的 / 链是否完整。
    /// 返回的 <see cref="X509Certificate2"/> 只用于展示，调用方不需要释放（由 using 管）。
    /// </summary>
    public static async Task<(CertState State, string? Note, string? Subject)> TlsAsync(
        string ip, string domain, CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TlsTimeout);

        X509Certificate2? cert = null;
        try
        {
            using var tcp = NewTcp(ip);
            await tcp.ConnectAsync(ip, 443, cts.Token).ConfigureAwait(false);

            using var ssl = new SslStream(tcp.GetStream(), false, (_, c, _, _) =>
            {
                if (c is not null) cert = new X509Certificate2(c);
                return true;   // 先放行拿到证书，校验自己判 —— 要把「为什么不行」说清楚
            });

            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = domain,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck
            }, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return (CertState.Unreachable, "握手超时", null);
        }
        catch (Exception ex)
        {
            return (CertState.Unreachable, NetDiagnostics.Explain(ex), null);
        }

        if (cert is null) return (CertState.Unreachable, "没拿到证书", null);

        var subject = cert.Subject;
        var now = DateTime.Now;

        // 顺序有讲究：先排私服。私服根证书是我们自己装的，链校验必然通过 —— 放后面判就漏了。
        if (CloudCdn.IsPrivateIssuer(cert.Issuer))
            return (CertState.Mismatch, $"签发者是私服自己（{Short(cert.Issuer)}），不能当公网 CDN", subject);

        if (cert.NotAfter < now)
            return (CertState.Expired, $"证书 {cert.NotAfter:yyyy-MM-dd} 已过期", subject);

        if (cert.NotBefore > now)
            return (CertState.Expired, $"证书要到 {cert.NotBefore:yyyy-MM-dd} 才生效", subject);

        if (!cert.MatchesHostname(domain))
            return (CertState.Mismatch, $"证书是 {cert.GetNameInfo(X509NameType.DnsName, false)}，不覆盖 {domain}", subject);

        try
        {
            using var chain = new X509Chain();
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            chain.ChainPolicy.VerificationFlags = X509VerificationFlags.NoFlag;
            if (!chain.Build(cert))
            {
                var first = chain.ChainStatus.FirstOrDefault();
                var why = first.Status == X509ChainStatusFlags.NoError ? "链不完整" : first.StatusInformation.Trim();
                return (CertState.Untrusted, why, subject);
            }
        }
        catch (Exception ex)
        {
            return (CertState.Untrusted, NetDiagnostics.Explain(ex), subject);
        }

        return (CertState.Ok, null, subject);
    }

    /// <summary>
    /// 从这个 IP 拉 2 MB，按并发分段的总字节和墙钟时间计算 KB/s（两次采样取最好）。拿不到就返回 null（当作「无吞吐数据」，不判死）。
    /// </summary>
    public static async Task<long?> ThroughputAsync(string ip, string domain, string path, CancellationToken ct = default)
    {
        var samples = new List<long>(2);
        for (var i = 0; i < 2; i++)
        {
            const int segments = 4;
            const int segmentBytes = SpeedBytes / segments;
            var clock = Stopwatch.StartNew();
            var parts = await Task.WhenAll(Enumerable.Range(0, segments).Select(i =>
                DownloadOnceAsync(ip, domain, path, i * segmentBytes, segmentBytes, true, ct))).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            var v = parts.All(p => p.HasValue) && clock.Elapsed.TotalSeconds > 0
                ? (long?)(SpeedBytes / clock.Elapsed.TotalSeconds / 1024)
                : await DownloadOnceAsync(ip, domain, path, 0, SpeedBytes, false, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (v is > 0) samples.Add(v.Value);
            if (i == 0) await Task.Delay(200, ct).ConfigureAwait(false);
        }
        return samples.Count == 0 ? null : samples.Max();
    }

    static async Task<long?> DownloadOnceAsync(string ip, string domain, string path, int offset, int length, bool segmented, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(SpeedCap);

        try
        {
            using var tcp = NewTcp(ip);
            await tcp.ConnectAsync(ip, 443, cts.Token).ConfigureAwait(false);

            using var ssl = new SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = domain,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck
            }, cts.Token).ConfigureAwait(false);

            var req = $"GET {path} HTTP/1.1\r\nHost: {domain}\r\n" +
                      $"Range: bytes={offset}-{offset + length - 1}\r\n" +
                      "User-Agent: Laplacehub\r\nAccept: */*\r\nConnection: close\r\n\r\n";
            await ssl.WriteAsync(Encoding.ASCII.GetBytes(req), cts.Token).ConfigureAwait(false);
            await ssl.FlushAsync(cts.Token).ConfigureAwait(false);

            var buf = new byte[64 * 1024];
            var head = new List<byte>(2048);
            long body = 0;
            var headerDone = false;
            var sw = Stopwatch.StartNew();

            while (body < length && sw.Elapsed < SpeedCap)
            {
                int n;
                try { n = await ssl.ReadAsync(buf, cts.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
                if (n <= 0) break;

                if (!headerDone)
                {
                    for (var k = 0; k < n; k++) head.Add(buf[k]);
                    var idx = IndexOfHeaderEnd(head);
                    if (idx < 0)
                    {
                        if (head.Count > 64 * 1024) return null;
                        continue;
                    }

                    var statusLine = Encoding.ASCII.GetString(head.GetRange(0, Math.Min(idx, 64)).ToArray());
                    if (!statusLine.Contains(" 200") && !statusLine.Contains(" 206")) return null;
                    if (segmented && !MatchesSpeedRange(Encoding.ASCII.GetString(head.Take(idx).ToArray()), offset, length))
                        return null;
                    headerDone = true;
                    body += head.Count - (idx + 4);
                    continue;
                }
                body += n;
            }

            var secs = sw.Elapsed.TotalSeconds;
            if (body <= 0 || secs <= 0 || (segmented && body < length)) return null;
            return (long)(Math.Min(body, length) / secs / 1024);
        }
        catch (Exception ex) when (ex is SocketException or IOException or AuthenticationException or OperationCanceledException)
        {
            return null;
        }
    }

    internal static bool MatchesSpeedRange(string headers, int offset, int length)
    {
        var lines = headers.Split("\r\n", StringSplitOptions.None);
        if (!lines[0].StartsWith("HTTP/1.1 206 ", StringComparison.Ordinal)) return false;
        var range = $"Content-Range: bytes {offset}-{offset + length - 1}/";
        return lines.Skip(1).Any(line => line.StartsWith(range, StringComparison.OrdinalIgnoreCase));
    }

    static int IndexOfHeaderEnd(List<byte> buf)
    {
        for (var i = 3; i < buf.Count; i++)
            if (buf[i] == (byte)'\n' && buf[i - 1] == (byte)'\r' && buf[i - 2] == (byte)'\n' && buf[i - 3] == (byte)'\r')
                return i - 3;
        return -1;
    }

    /// <summary>找出一个真能下大文件的路径。全失效返回 null（退化成只按延迟选）。</summary>
    static string? ResolveSpeedPath(Action<string>? log)
    {
        var paths = new List<string>();
        try
        {
            if (File.Exists(SpeedPathCache))
            {
                var cached = File.ReadAllText(SpeedPathCache).Trim();
                if (cached.Length > 1 && cached.StartsWith('/')) paths.Add(cached);
            }
        }
        catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }

        foreach (var p in HostCatalog.SpeedPaths)
            if (!paths.Contains(p, StringComparer.Ordinal)) paths.Add(p);

        // 探活只需要一个能连通的 cloud 节点，用 DNS 或第一个候选都行
        var ip = SafeDns(CloudCdn.Host).FirstOrDefault()
                 ?? HostCatalog.SeedsFor(CloudCdn.Host).FirstOrDefault();
        if (ip is null) return null;

        foreach (var p in paths)
        {
            if (PathAlive(ip, CloudCdn.Host, p))
            {
                try { File.WriteAllText(SpeedPathCache, p); }
                catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }
                return p;
            }
        }

        log?.Invoke("  没找到可测速的大文件，资源域名只按延迟选");
        return null;
    }

    static bool PathAlive(string ip, string domain, string path)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            using var tcp = NewTcp(ip);
            tcp.ConnectAsync(ip, 443, cts.Token).GetAwaiter().GetResult();

            using var ssl = new SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
            ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = domain,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck
            }, cts.Token).GetAwaiter().GetResult();

            var req = $"HEAD {path} HTTP/1.1\r\nHost: {domain}\r\nUser-Agent: Laplacehub\r\nConnection: close\r\n\r\n";
            ssl.Write(Encoding.ASCII.GetBytes(req));
            ssl.Flush();

            var buf = new byte[512];
            var n = ssl.Read(buf, 0, buf.Length);
            if (n <= 0) return false;
            var line = Encoding.ASCII.GetString(buf, 0, n);
            return line.Contains(" 200") || line.Contains(" 206");
        }
        catch (Exception ex)
        {
            LogService.Current?.Warn("已忽略非关键异常：" + ex.Message);
            return false;
        }
    }

    // ------------------------------------------------------------------ 缓存

    sealed class CacheDto
    {
        public DateTime At { get; set; }
        public string Verdict { get; set; } = "";
        public List<CacheRow> Rows { get; set; } = new();
    }

    sealed class CacheRow
    {
        public string Domain { get; set; } = "";
        public string Role { get; set; } = "";
        public string Ip { get; set; } = "";
        public int? Latency { get; set; }
        public long? Kbps { get; set; }
    }

    public static void SaveCache(HostPlan plan)
    {
        try
        {
            var dto = new CacheDto { At = plan.At, Verdict = plan.Verdict };
            foreach (var p in plan.Picks.Where(p => p.Best is not null))
                dto.Rows.Add(new CacheRow
                {
                    Domain = p.Domain,
                    Role = p.Role,
                    Ip = p.Best!.Ip,
                    Latency = p.Best.LatencyMs,
                    Kbps = p.Best.Kbps
                });

            Directory.CreateDirectory(ConfigStore.DataDir);
            File.WriteAllText(PlanCachePath, JsonSerializer.Serialize(dto), Encoding.UTF8);
        }
        catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }
    }

    public static HostPlan? LoadCache(int hours)
    {
        try
        {
            if (hours <= 0 || !File.Exists(PlanCachePath)) return null;
            var dto = JsonSerializer.Deserialize<CacheDto>(File.ReadAllText(PlanCachePath, Encoding.UTF8));
            if (dto is null || dto.Rows.Count == 0) return null;
            if (DateTime.Now - dto.At > TimeSpan.FromHours(hours)) return null;

            var picks = dto.Rows.Select(r => new DomainPick
            {
                Domain = r.Domain,
                Role = r.Role,
                Rows = Array.Empty<IpScore>(),
                Best = new IpScore(r.Ip, r.Latency, CertState.Ok, null, r.Kbps, "cache")
            }).ToList();

            return new HostPlan { At = dto.At, Picks = picks, Verdict = dto.Verdict, FromCache = true };
        }
        catch (Exception ex)
        {
            LogService.Current?.Warn("已忽略非关键异常：" + ex.Message);
            return null;
        }
    }

    // ------------------------------------------------------------------ 收尾

    static string Describe(IReadOnlyList<DomainPick> picks)
    {
        var total = picks.Count;
        var ok = picks.Count(p => p.Usable);
        if (ok == 0) return $"{total} 个域名都没找到可用 IP —— 检查本机网络/安全软件，或改用代理";

        var expired = picks.SelectMany(p => p.Rows).Count(r => r.Cert == CertState.Expired);
        var mismatch = picks.SelectMany(p => p.Rows).Count(r => r.Cert == CertState.Mismatch);
        var tail = expired + mismatch > 0
            ? $"（另有 {expired} 个候选证书过期、{mismatch} 个证书不符，已排除）"
            : "";
        return $"{ok}/{total} 个域名选到可用 IP{tail}";
    }

    static string Short(string dn)
    {
        foreach (var part in dn.Split(','))
            if (part.TrimStart().StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
                return part.Trim()[3..];
        return dn.Length > 40 ? dn[..40] : dn;
    }

    /// <summary>
    /// 本机 DNS 给的地址也当候选（DNS 没被污染时它给的通常就是最近节点）。
    /// 2026-12-13 起连 AAAA（IPv6）一起收 —— 但 v4 排前面：
    /// 本机没有 v6 出口时（_tunnelled 网络很常见），拿 v6 去探测速路径只会白等 6 秒。
    /// </summary>
    static string[] SafeDns(string domain)
    {
        try
        {
            return Dns.GetHostAddresses(domain)
                .Where(a => a.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6)
                .Select(a => a.ToString())
                .Where(CloudCdn.IsUsable)
                .Distinct()
                .OrderBy(ip => ip.Contains(':') ? 1 : 0)   // v4 优先
                .ToArray();
        }
        catch (Exception ex)
        {
            LogService.Current?.Warn("已忽略非关键异常：" + ex.Message);
            return Array.Empty<string>();
        }
    }

    static List<string>? SafeHostsLines()
    {
        try { return HostsManager.ReadLines(); }
        catch (Exception ex)
        {
            LogService.Current?.Warn("已忽略非关键异常：" + ex.Message);
            return null;
        }
    }
}
