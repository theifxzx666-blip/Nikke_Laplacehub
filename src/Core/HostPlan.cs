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
    /// <summary>
    /// 网关稳定性得分（越低越好）：P95 + 抖动(P95−P50) + 重传尖峰×80 + 失败×500。
    /// 参考 nikke-hosts-studio：只看 4 次握手最小值会选到「最快但经常抽风」的节点，
    /// 表现就是官服能进一次、下次登录就「加载错误」。null = 没测（非网关 / 没竞争候选）。
    /// </summary>
    public int? StabilityMs { get; init; }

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
        : $"{Best.Ip} {Best.LatencyMs} ms{CertPart()}{(Best.Kbps is { } k ? $" · {k / 1024.0:N1} MB/s" : "")}"
          + (Best.StabilityMs is { } s ? $" · 稳 {s}" : "");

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
///
/// 2026-12-31 提速（对齐 nikke-hosts-studio 的 Scan 流程，49 域名一轮从几分种压到十几秒）：
///   · 准备阶段与探测阶段拆开：先并发解析全部候选（hosts 只读一次、v6 池只发现一次），再并发探测；
///   · 每个候选先做 800ms 短超时 TCP 预检（IP 级缓存 + single-flight），死节点不再白等 5×1.5 秒；
///   · 完整延迟（预热+4 轮）只对每协议族预检最快的几个候选做；网关稳定性采样按 IP 缓存，
///     多个网关域名共用同一批 IP 时只测一次；
///   · 资源域名 256KB 粗测并行 → 只对最快的前两个做 2MB 正式测速；
///   · 缓存命中时用短连接预检（同样带 IP 缓存），不再每个域名重测 5 轮；
///   · 整体进度按「准备 3→20%，探测 20→95%，收尾 100%」上报百分比（<see cref="HostPlanProgress"/>）。
/// </summary>
public static class HostPlanBuilder
{
    static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(1.5);
    static readonly TimeSpan TlsTimeout = TimeSpan.FromSeconds(5);
    static readonly TimeSpan SpeedCap = TimeSpan.FromSeconds(6);
    const int Warmup = 1;
    const int Rounds = 4;
    const int SpeedBytes = 2 * 1024 * 1024;
    const int QuickSpeedBytes = 256 * 1024;

    // 规模 / 并发参数（参考 nikke-hosts-studio constants.go，按本机实测收敛）
    internal const int MaxCandidates = 16;      // 单域名候选上限（seeds 在前，mdns / v6 超出即裁）
    internal const int MaxCheckPerFamily = 6;   // 预检通过后每协议族最多几个进入 TLS / 完整检测
    internal const int PlanWorkers = 12;        // 域名探测并发
    internal const int PrepareWorkers = 24;     // 候选准备（DNS 解析）并发
    internal const int LatencyTopN = 4;         // 非网关域名做完整延迟（预热+4 轮）的候选数
    internal const int SpeedPrecheckTop = 4;    // 资源域名 256KB 粗测候选数
    internal const int SpeedFinalTop = 2;       // 资源域名 2MB 正式测速候选数
    internal const int QuickTimeoutMs = 800;
    internal static readonly TimeSpan ProbeCacheTtl = TimeSpan.FromSeconds(180);

    // IP 级探测缓存（180 秒） + single-flight：同一批边缘 IP 被多个域名共用，只真测一次
    static readonly ProbeCache<int?> QuickCache = new(ProbeCacheTtl);
    static readonly ProbeCache<int?> LatencyCache = new(ProbeCacheTtl);
    static readonly ProbeCache<(CertState State, string? Note, string? Subject)> TlsCache = new(ProbeCacheTtl);
    static readonly ProbeCache<(int? Score, int? MinMs)> StabilityCache = new(ProbeCacheTtl);

    /// <summary>清空 IP 级探测缓存（强制重测 / 单测用）。</summary>
    internal static void ClearProbeCaches()
    {
        QuickCache.Clear();
        LatencyCache.Clear();
        TlsCache.Clear();
        StabilityCache.Clear();
    }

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
        ClearProbeCaches();
    }

    // ------------------------------------------------------------------ 主入口

    /// <summary>
    /// 给一批域名选 IP。命中缓存（且缓存里的 IP 仍连得上）就直接返回，否则全量实测。
    /// 进度消息统一为 <c>[NN%] 文案</c>（见 <see cref="HostPlanProgress"/>）。
    /// </summary>
    public static HostPlan Build(
        IReadOnlyList<(string Domain, string Role)> targets,
        AppConfig? cfg = null,
        Action<string>? log = null,
        bool withSpeed = true,
        bool allowCache = true,
        IProgress<string>? progress = null,
        CancellationToken ct = default, bool saveCache = true)
    {
        ct.ThrowIfCancellationRequested();
        if (targets.Count == 0)
            return new HostPlan { Picks = Array.Empty<DomainPick>(), Verdict = "没有要选的域名" };

        var clock = Stopwatch.StartNew();

        // 1) 缓存：目标域名全在缓存里 + 未过期 + 这些 IP 仍连得上
        if (allowCache && LoadCache(cfg?.HostPlanCacheHours ?? 12) is { } cached &&
            CachedStillAlive(cached, targets, log, ct))
        {
            ct.ThrowIfCancellationRequested();
            // 只取这次要的那几条 —— 缓存里可能还存着官服的 17 个域名，
            // 原样返回会让私服模式把 17 条全写进 hosts（那会把大厅请求打到公网）。
            var subset = targets
                .Select(t => cached.For(t.Domain))
                .Where(p => p is not null)
                .Select(p => p!)
                .ToArray();

            if (subset.Length == targets.Count)
            {
                var line = $"沿用 {cached.At:MM-dd HH:mm} 的选优结果（缓存命中）";
                log?.Invoke("  " + line);
                Report(progress, 100, line);
                return new HostPlan
                {
                    At = cached.At,
                    FromCache = true,
                    Picks = subset,
                    Verdict = cached.Verdict
                };
            }
        }

        // 2) 准备候选：全部域名并发解析（系统 DNS / 多 DNS / hosts / v6 池），hosts 只读一次
        Report(progress, 3, $"解析 {targets.Count} 个域名的候选地址…");
        var hostsLines = SafeHostsLines() ?? new List<string>();
        var pools = MultiDns.V6Pools.Empty;
        if (MultiDns.HasLiveV6())
        {
            try { pools = MultiDns.DiscoverV6EdgesAsync(ct).GetAwaiter().GetResult(); }
            catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }
        }

        var prepared = new List<(string Ip, string Source)>[targets.Count];
        ParallelRunAsync(targets.Count, PrepareWorkers, ct, async i =>
        {
            try
            {
                prepared[i] = await CollectCandidatesAsync(targets[i].Domain, cfg, hostsLines, pools, log, ct)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                prepared[i] = new List<(string Ip, string Source)>();
                log?.Invoke($"  {targets[i].Domain} 候选解析异常：{NetDiagnostics.Explain(ex)}");
            }
        }).GetAwaiter().GetResult();
        ct.ThrowIfCancellationRequested();

        // 3) 探测：域名之间并发（每族预检后只对少量候选做完整检测），gateway / cdn 各自加测
        var speedPath = withSpeed ? ResolveSpeedPathAsync(cfg, log, ct).GetAwaiter().GetResult() : null;
        var results = new DomainPick[targets.Count];
        var done = 0;
        Report(progress, 20, $"候选地址就绪，开始探测 {targets.Count} 个域名…");

        ParallelRunAsync(targets.Count, PlanWorkers, ct, async i =>
        {
            var t = targets[i];
            try
            {
                results[i] = await ProbeDomainAsync(t.Domain, t.Role, prepared[i], speedPath, log, ct)
                    .ConfigureAwait(false);
                var n = Interlocked.Increment(ref done);
                var pct = 20 + (int)(75.0 * n / targets.Count);
                Report(progress, pct, $"[{n}/{targets.Count}] {t.Domain} → {results[i].Summary}");
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                results[i] = EmptyPick(t.Domain, t.Role);
                log?.Invoke($"  {t.Domain} 探测异常：{NetDiagnostics.Explain(ex)}");
            }
        }).GetAwaiter().GetResult();

        var plan = new HostPlan
        {
            At = DateTime.Now,
            Picks = results,
            Verdict = Describe(results)
        };

        if (saveCache && plan.UsableCount > 0) SaveCache(plan);
        Report(progress, 100, $"选优完成：{plan.Verdict}，耗时 {clock.Elapsed.TotalSeconds:0.0} 秒");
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
    /// 后台预热线路：清掉旧缓存，把 hosts 会钉的所有域名（主域名 + 网关 + CDN + 账号 + 论坛）
    /// 完整实测一遍（延迟 + 证书 + 吞吐/稳定性），结果写进缓存。
    /// 用途：客户端首装完成 —— 用户刚等完几十 GB 的下载，不差这几分钟，
    /// 而第一次启动/下载就能直接用上最优节点，不会因为没有优化而慢。
    /// 异步触发、失败只记日志，绝不阻塞安装流程本身。
    /// </summary>
    public static void WarmUpInBackground(AppConfig cfg, Action<string>? log = null) => Task.Run(() =>
    {
        try
        {
            Invalidate();
            var targets = HostCatalog.IntlTargets.ToArray();
            log?.Invoke($"线路预热开始：后台实测 {targets.Length} 个域名（延迟 + 证书 + 吞吐/稳定性），不影响安装结果");
            Build(targets, cfg, log, withSpeed: true, allowCache: false);
            log?.Invoke("线路预热完成，选优结果已缓存；下次启动私服/官服直接用上最优节点");
        }
        catch (Exception ex)
        {
            LogService.Current?.Warn("线路预热失败（不影响使用，下次启动会自动实测）：" + ex.Message);
        }
    });

    /// <summary>缓存里这些 IP 现在还能不能连上（短连接预检，800ms×2 封顶，并发 + IP 缓存）。</summary>
    static bool CachedStillAlive(HostPlan cached, IReadOnlyList<(string Domain, string Role)> targets,
                                 Action<string>? log, CancellationToken ct)
    {
        var picks = targets
            .Select(t => cached.For(t.Domain))
            .Where(p => p?.Ip is not null)
            .Select(p => p!)
            .ToArray();

        // 缓存里缺域名不算「活着」，交给全量探测去补
        if (picks.Length != targets.Count || picks.Length == 0) return false;

        var ok = 0;
        try
        {
            Task.WhenAll(picks.Select(async p =>
            {
                if (await QuickTcpAsync(p.Ip!, ct).ConfigureAwait(false) is not null)
                    Interlocked.Increment(ref ok);
            })).GetAwaiter().GetResult();
        }
        catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }
        ct.ThrowIfCancellationRequested();

        var alive = ok >= Math.Max(1, picks.Length - 1);
        if (!alive) log?.Invoke($"  缓存里有 {picks.Length - ok} 个地址已连不上，重新测速");
        return alive;
    }

    // ------------------------------------------------------------------ 候选准备

    /// <summary>
    /// 收集一个域名的全部候选：内置/配置 seeds → 本机 DNS → hosts 现有行 → 多 DNS 视角 → 动态 v6 池。
    /// 超过 <see cref="MaxCandidates"/> 按优先级裁（前面的来源优先级更高）。
    /// </summary>
    static async Task<List<(string Ip, string Source)>> CollectCandidatesAsync(
        string domain, AppConfig? cfg, List<string> hostsLines, MultiDns.V6Pools pools,
        Action<string>? log, CancellationToken ct)
    {
        var all = new List<(string Ip, string Source)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string? ip, string source)
        {
            if (!CloudCdn.IsUsable(ip)) return;
            if (!seen.Add(ip!)) return;
            all.Add((ip!, source));
        }

        foreach (var ip in HostCatalog.SeedsFor(domain, cfg)) Add(ip, "candidate");

        // 本机 DNS 给的地址也当候选：DNS 没被污染时通常就是最近节点（放线程池，避免阻塞其它域名准备）
        foreach (var ip in await SafeDnsAsync(domain).ConfigureAwait(false)) Add(ip, "dns");

        // hosts 里该域名现有的生效 IP：可能用户手工填过好地址，值得一起测
        foreach (var ip in HostsIpsFor(domain, hostsLines)) Add(ip, "hosts");

        // 多 DNS 视角合并：本地 DNS 被污染或只看到半个世界时，公共 DNS 能补出别的边缘节点
        try
        {
            var before = all.Count;
            foreach (var ip in await MultiDns.ResolveAsync(domain, ct).ConfigureAwait(false))
                Add(ip, "mdns");
            if (all.Count > before)
                log?.Invoke($"  多 DNS 为 {domain} 补充 {all.Count - before} 个候选");
        }
        catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }

        // 动态 v6 边缘：只在本机真有 v6 出口时才纳入（没出口的 v6 每个白等）
        foreach (var ip in MultiDns.V6PoolFor(domain, cfg, pools)) Add(ip, "v6");

        if (all.Count > MaxCandidates)
        {
            log?.Invoke($"  候选 {all.Count} 个超出上限，裁到 {MaxCandidates}");
            all.RemoveRange(MaxCandidates, all.Count - MaxCandidates);
        }
        return all;
    }

    // ------------------------------------------------------------------ 单域名探测

    /// <summary>
    /// 单域名探测（对齐 nikke-hosts-studio 的 scanDomain）：
    ///   ① 全部候选并行做 800ms 短超时 TCP 预检（IP 级缓存），连不上的直接淘汰；
    ///   ② 每协议族按预检延迟取最快的前 <see cref="MaxCheckPerFamily"/> 个；
    ///   ③ 对这些候选并行做严格 TLS 证书校验（IP+域名级缓存，TCP 通但握手超时重试一次）；
    ///   ④ 网关：证书通过的候选做稳定性采样（10 次建连，IP 级缓存）；其余：最快 top N 做完整延迟；
    ///   ⑤ 资源域名：256KB 粗测 → 最快前两个做 2MB 正式测速。
    /// 只有候选数不够（单域名一个并发）时才会比旧版多花时间；正常路径从「候选数 × 20 秒」变成几秒。
    /// </summary>
    static async Task<DomainPick> ProbeDomainAsync(
        string domain, string role, IReadOnlyList<(string Ip, string Source)> all,
        string? speedPath, Action<string>? log, CancellationToken ct)
    {
        if (all.Count == 0)
            return EmptyPick(domain, role);

        // ① 短超时预检：并行、每 IP 缓存 180 秒（多个域名共用同一 IP 时只连一次）
        var quickMs = await Task.WhenAll(all.Select(c => QuickTcpAsync(c.Ip, ct))).ConfigureAwait(false);

        var alive = new List<int>();
        for (var i = 0; i < all.Count; i++)
            if (quickMs[i] is not null) alive.Add(i);

        // 预检全军覆没不等于真不可用（短超时 + 丢 SYN）：再用完整延迟测一轮兜底，
        // 避免单候选域名因为一两个丢包被误判成「无可用 IP」。
        if (alive.Count == 0)
        {
            var full = await Task.WhenAll(all.Select(c => LatencyAsync(c.Ip, 443, ct))).ConfigureAwait(false);
            for (var i = 0; i < all.Count; i++)
            {
                if (full[i] is null) continue;
                alive.Add(i);
                quickMs[i] = full[i];
            }
        }
        if (alive.Count == 0)
        {
            log?.Invoke($"  {domain}：{all.Count} 个候选都没通过 TCP 预检");
            return EmptyPick(domain, role);
        }

        // ② 每协议族按预检延迟取最快的前 N 个（v4/v6 分开，避免 v6 把 v4 全挤掉）
        var check = alive
            .GroupBy(i => all[i].Ip.Contains(':') ? 6 : 4)
            .SelectMany(g => g.OrderBy(i => quickMs[i] ?? int.MaxValue).Take(MaxCheckPerFamily))
            .ToList();

        // ③ 严格 TLS 证书校验：并行（候选之间互不依赖），结果按 IP+域名缓存
        var certs = await Task.WhenAll(check.Select(async i =>
        {
            var ip = all[i].Ip;
            var cert = await TlsCachedAsync(ip, domain, ct).ConfigureAwait(false);
            // 并发探测 49 个域名时偶发单次握手超时（2026-12-31 sg-act/sg-dr 实测：节点可达但 5s 内没握完手），
            // TCP 已通说明节点在，重试一次再判死，免得可用域名被漏掉。
            if (ShouldRetryTls(cert.State, quickMs[i]))
            {
                await Task.Delay(300, ct).ConfigureAwait(false);
                cert = await TlsAsync(ip, domain, ct).ConfigureAwait(false);
            }
            return cert;
        })).ConfigureAwait(false);

        var rows = new List<IpScore>(check.Count);
        for (var k = 0; k < check.Count; k++)
        {
            var idx = check[k];
            var (ip, source) = all[idx];
            rows.Add(new IpScore(ip, quickMs[idx], certs[k].State, certs[k].Note, null, source));
        }

        if (role == HostCatalog.RoleGateway)
        {
            // ④ 网关：证书通过且预检最快的候选做 10 次建连稳定性采样（IP 级缓存，多网关域名共用）
            var okIdx = Enumerable.Range(0, rows.Count)
                .Where(i => rows[i].Usable)
                .OrderBy(i => rows[i].LatencyMs ?? int.MaxValue)
                .Take(MaxCheckPerFamily)
                .ToList();
            if (okIdx.Count > 1)
            {
                var stats = await Task.WhenAll(okIdx.Select(i => StabilityCachedAsync(rows[i].Ip, ct))).ConfigureAwait(false);
                for (var k = 0; k < okIdx.Count; k++)
                {
                    var i = okIdx[k];
                    var (score, minMs) = stats[k];
                    if (score is null) continue;
                    rows[i] = rows[i] with { LatencyMs = minMs ?? rows[i].LatencyMs, StabilityMs = score };
                }
            }
        }
        else
        {
            // ④ 非网关：证书通过、预检最快的 top N 做完整延迟（预热 1 次 + 4 轮，取最优）
            var top = Enumerable.Range(0, rows.Count)
                .Where(i => rows[i].Usable)
                .OrderBy(i => rows[i].LatencyMs ?? int.MaxValue)
                .ThenBy(i => rows[i].Ip, StringComparer.Ordinal)
                .Take(LatencyTopN)
                .ToList();
            if (top.Count > 0)
            {
                var full = await Task.WhenAll(top.Select(i => LatencyCachedAsync(rows[i].Ip, ct))).ConfigureAwait(false);
                for (var k = 0; k < top.Count; k++)
                    if (full[k] is { } ms) rows[top[k]] = rows[top[k]] with { LatencyMs = ms };
            }
        }

        if (role == HostCatalog.RoleCdn && speedPath is not null)
        {
            // ⑤ 资源域名：只对证书过关、延迟最快的前几个候选测吞吐
            var top = Enumerable.Range(0, rows.Count)
                .Where(i => rows[i].Usable)
                .OrderBy(i => rows[i].LatencyMs ?? int.MaxValue)
                .ThenBy(i => rows[i].Ip, StringComparer.Ordinal)
                .Take(SpeedPrecheckTop)
                .ToList();

            // 256KB 粗测并行 → 只对最快的前 SpeedFinalTop 个做 2MB 正式测速
            var quick = await Task.WhenAll(top.Select(i => QuickThroughputAsync(rows[i].Ip, domain, speedPath, ct)))
                .ConfigureAwait(false);
            for (var k = 0; k < top.Count; k++)
                if (quick[k] is > 0)
                    rows[top[k]] = rows[top[k]] with { Kbps = quick[k] };   // 先记粗测值，正式测速失败也有数

            var finals = top
                .Select((i, k) => (Index: i, Quick: quick[k] ?? 0))
                .Where(x => x.Quick > 0)
                .OrderByDescending(x => x.Quick)
                .Take(SpeedFinalTop)
                .Select(x => x.Index)
                .ToList();
            if (finals.Count == 0) finals = top.Take(1).ToList();

            var measured = await Task.WhenAll(finals.Select(i => ThroughputAsync(rows[i].Ip, domain, speedPath, ct)))
                .ConfigureAwait(false);
            for (var k = 0; k < finals.Count; k++)
                if (measured[k] is > 0)
                    rows[finals[k]] = rows[finals[k]] with { Kbps = measured[k] };
        }

        var best = Rank(rows, role == HostCatalog.RoleCdn);
        if (best is null && rows.Count > 0)
            log?.Invoke($"  {domain}：{rows.Count} 个候选全不可用（{string.Join("；", rows.Take(3).Select(r => $"{r.Ip} {r.CertText}{(r.Note is null ? "" : " " + r.Note)}"))}）");

        return new DomainPick { Domain = domain, Role = role, Rows = rows, Best = best };
    }

    static DomainPick EmptyPick(string domain, string role) => new()
    {
        Domain = domain,
        Role = role,
        Rows = Array.Empty<IpScore>(),
        Best = null
    };

    /// <summary>
    /// 排序：证书过关的才算候选；资源域名有吞吐就按吞吐排（降序）；
    /// 其余域名有稳定性得分就按稳定性排，否则按延迟（升序）。
    ///
    /// 「有吞吐就按吞吐」不能改成「延迟 + 吞吐加权」—— 实测 64 ms / 819 KB/s 和
    /// 170 ms / 6.7 MB/s 摆在一起，加权还会选前者，那就是重演「能连上但进不去」。
    /// 网关同理由：单次延迟最低 ≠ 最稳，参考 nikke-hosts-studio 用 P95 + 抖动 + 尖峰 + 失败惩罚。
    /// </summary>
    public static IpScore? Rank(IReadOnlyList<IpScore> rows, bool preferThroughput)
    {
        var good = rows.Where(r => r.Usable).ToList();
        if (good.Count == 0) return null;

        return preferThroughput && good.Any(r => r.Kbps is > 0)
            ? good.OrderByDescending(r => r.Kbps ?? 0).ThenBy(r => r.LatencyMs ?? int.MaxValue).First()
            : good.OrderBy(r => r.StabilityMs ?? r.LatencyMs ?? int.MaxValue)
                  .ThenBy(r => r.LatencyMs ?? int.MaxValue)
                  .ThenByDescending(r => r.Kbps ?? 0).First();
    }

    // ------------------------------------------------------------------ 缓存包装（IP 级 + single-flight）

    /// <summary>
    /// 单次短超时 TCP 预检（毫秒），IP 级缓存 180 秒 + single-flight。
    /// 最多试 2 轮：部分边缘节点会丢约 20% 的 SYN（实测 150.109.28.70 / 101.32.174.59 三轮里各丢一次），
    /// 只试一次会把可用候选误杀 —— 单候选域名直接变成「无可用 IP」。
    /// </summary>
    internal static Task<int?> QuickTcpAsync(string ip, CancellationToken ct = default) =>
        QuickCache.GetAsync(ip, async () =>
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(QuickTimeoutMs);
                using var tcp = NewTcp(ip);
                var sw = Stopwatch.StartNew();
                try
                {
                    await tcp.ConnectAsync(ip, 443, cts.Token).ConfigureAwait(false);
                    sw.Stop();
                    return (int?)sw.ElapsedMilliseconds;
                }
                catch (Exception ex) when (ex is SocketException or OperationCanceledException)
                {
                    if (ct.IsCancellationRequested) return null;
                }
            }
            return null;
        }, _ => !ct.IsCancellationRequested);

    /// <summary>完整延迟（预热 1 + 4 轮），IP 级缓存 180 秒 + single-flight。</summary>
    internal static Task<int?> LatencyCachedAsync(string ip, CancellationToken ct = default) =>
        LatencyCache.GetAsync(ip, () => LatencyAsync(ip, 443, ct), _ => !ct.IsCancellationRequested);

    /// <summary>严格 TLS 校验，按 IP+域名缓存；不通（Unreachable）不缓存 —— 留给重试。</summary>
    internal static Task<(CertState State, string? Note, string? Subject)> TlsCachedAsync(
        string ip, string domain, CancellationToken ct = default) =>
        TlsCache.GetAsync($"{ip}|{domain}", () => TlsAsync(ip, domain, ct),
            r => r.State != CertState.Unreachable && !ct.IsCancellationRequested);

    /// <summary>稳定性采样结果（惩罚分 + 最小延迟），IP 级缓存 180 秒 + single-flight。</summary>
    internal static Task<(int? Score, int? MinMs)> StabilityCachedAsync(string ip, CancellationToken ct = default) =>
        StabilityCache.GetAsync(ip, () => StabilitySampleAsync(ip, 443, ct), _ => !ct.IsCancellationRequested);

    // ------------------------------------------------------------------ 测量

    /// <summary>TCP 已通但 TLS 没握上（多为并发探测下的偶发超时）→ 值得重试一次。</summary>
    internal static bool ShouldRetryTls(CertState state, int? tcpMs) =>
        state == CertState.Unreachable && tcpMs is not null;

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
    /// 网关稳定性得分：预热 1 次后连续建连 10 次，按
    /// <c>P95 + 抖动(P95−P50) + 重传尖峰×80 + 失败×500</c> 算惩罚分（越低越稳）。
    /// 参考 nikke-hosts-studio：单看 4 次握手最小值，可能选到偶尔抽风的节点。
    /// 一次都没连上返回 null。
    /// </summary>
    public static async Task<int?> StabilityScoreAsync(string ip, int port = 443, CancellationToken ct = default)
        => (await StabilitySampleAsync(ip, port, ct).ConfigureAwait(false)).Score;

    /// <summary>稳定性采样：返回 (惩罚分, 最小延迟)。</summary>
    public static async Task<(int? Score, int? MinMs)> StabilitySampleAsync(string ip, int port = 443, CancellationToken ct = default)
    {
        const int probes = 10;
        const int warmup = 1;
        var samples = new List<int>(probes);
        var fails = 0;

        for (var i = 0; i < warmup + probes; i++)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(ConnectTimeout);

            using var tcp = NewTcp(ip);
            var sw = Stopwatch.StartNew();
            try
            {
                await tcp.ConnectAsync(ip, port, cts.Token).ConfigureAwait(false);
                sw.Stop();
                if (i >= warmup) samples.Add((int)sw.ElapsedMilliseconds);
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException)
            {
                if (i >= warmup) fails++;
            }
            finally
            {
                try { tcp.Close(); } catch { /* 无所谓 */ }
            }
        }

        if (samples.Count == 0) return (null, null);
        samples.Sort();
        int Pct(double q) => samples[Math.Clamp((int)Math.Ceiling(q * samples.Count) - 1, 0, samples.Count - 1)];
        var p50 = Pct(0.50);
        var p95 = Pct(0.95);
        var threshold = Math.Max(2 * p50, p50 + 300);
        var spikes = samples.Count(s => s > threshold);
        var jitter = p95 - p50;
        return (p95 + jitter + spikes * 80 + fails * 500, samples[0]);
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

    /// <summary>256KB 单连接粗测：只用于给资源域名的候选排个先后，不参与最终排序（正式测速失败时才兜底）。</summary>
    static Task<long?> QuickThroughputAsync(string ip, string domain, string path, CancellationToken ct) =>
        DownloadOnceAsync(ip, domain, path, 0, QuickSpeedBytes, false, ct);

    static async Task<long?> DownloadOnceAsync(string ip, string domain, string path, int offset, int length, bool segmented, CancellationToken ct, bool strictTls = false)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(SpeedCap);

        try
        {
            using var tcp = NewTcp(ip);
            await tcp.ConnectAsync(ip, 443, cts.Token).ConfigureAwait(false);

            using var ssl = new SslStream(tcp.GetStream(), false, strictTls ? null : (_, _, _, _) => true);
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
    static async Task<string?> ResolveSpeedPathAsync(AppConfig? cfg, Action<string>? log, CancellationToken ct)
    {
        var paths = new List<string>();
        try
        {
            if (File.Exists(SpeedPathCache))
            {
                var cached = File.ReadAllText(SpeedPathCache).Trim();
                if (IsUsableSpeedPath(cached)) paths.Add(cached);
            }
        }
        catch (IOException ex) { LogService.Current?.Warn("读取测速路径缓存失败：" + ex.Message); }
        catch (UnauthorizedAccessException ex) { LogService.Current?.Warn("读取测速路径缓存失败：" + ex.Message); }

        paths.AddRange(HostCatalog.SpeedPaths.Where(IsUsableSpeedPath));
        var candidates = SafeDns(CloudCdn.Host).Where(CloudCdn.IsUsable).Take(2)
            .Concat(HostCatalog.SeedsFor(CloudCdn.Host, cfg).Take(3))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(9));
        foreach (var path in paths.Distinct(StringComparer.Ordinal))
        {
            if (budget.IsCancellationRequested) break;
            const int sample = 1024;
            // 请求最后一段，避免把几百字节的清单当成 2 MiB 吞吐样本。
            var probes = candidates.Select(ip => DownloadOnceAsync(ip, CloudCdn.Host, path,
                SpeedBytes - sample, sample, true, budget.Token, strictTls: true));
            var matches = await Task.WhenAll(probes).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (!matches.Any(value => value.HasValue)) continue;
            try { File.WriteAllText(SpeedPathCache, path); }
            catch (IOException ex) { LogService.Current?.Warn("写入测速路径缓存失败：" + ex.Message); }
            catch (UnauthorizedAccessException ex) { LogService.Current?.Warn("写入测速路径缓存失败：" + ex.Message); }
            return path;
        }

        ct.ThrowIfCancellationRequested();
        log?.Invoke("  未找到支持 Range 的测速样本，本轮只比较延迟与证书");
        return null;
    }

    internal static bool IsUsableSpeedPath(string value) =>
        value.Length > 1 && value[0] == '/' && value[1] != '/' &&
        !value.Any(ch => char.IsWhiteSpace(ch) || char.IsControl(ch)) &&
        !value.Contains('#') && !value.Contains((char)92);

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

    // ------------------------------------------------------------------ 收尾 / 小工具

    static void Report(IProgress<string>? progress, int percent, string message) =>
        progress?.Report(HostPlanProgress.Format(percent, message));

    /// <summary>受限并发的异步批处理：最多 <paramref name="workers"/> 个同时跑，任一取消即整体取消。</summary>
    static async Task ParallelRunAsync(int count, int workers, CancellationToken ct, Func<int, Task> body)
    {
        if (count <= 0) return;
        using var gate = new SemaphoreSlim(Math.Max(1, Math.Min(workers, count)));
        var tasks = new Task[count];
        for (var i = 0; i < count; i++)
        {
            var index = i;
            tasks[i] = Task.Run(async () =>
            {
                await gate.WaitAsync(ct).ConfigureAwait(false);
                try { await body(index).ConfigureAwait(false); }
                finally { gate.Release(); }
            }, ct);
        }
        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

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

    static Task<string[]> SafeDnsAsync(string domain) => Task.Run(() => SafeDns(domain));

    static List<string>? SafeHostsLines()
    {
        try { return HostsManager.ReadLines(); }
        catch (Exception ex)
        {
            LogService.Current?.Warn("已忽略非关键异常：" + ex.Message);
            return null;
        }
    }

    /// <summary>hosts 里该域名现有的生效 IP（可能多行）。</summary>
    static List<string> HostsIpsFor(string domain, List<string> lines)
    {
        var list = new List<string>();
        foreach (var line in lines)
        {
            var t = line.Trim();
            if (t.Length == 0 || t.StartsWith('#')) continue;
            var parts = t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            var match = false;
            for (var k = 1; k < parts.Length; k++)
                if (parts[k].Equals(domain, StringComparison.OrdinalIgnoreCase)) { match = true; break; }
            if (match) list.Add(parts[0]);
        }
        return list;
    }
}
