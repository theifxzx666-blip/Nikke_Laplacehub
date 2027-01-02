using System.Diagnostics;
using Laplacehub.Services;

namespace Laplacehub.Core;

public sealed class EnvStatus
{
    public bool OfficialRootOk { get; init; }
    public bool PrivateRootOk { get; init; }
    public bool ServerOk { get; init; }
    public bool OfficialLauncherOk { get; init; }
    public bool PrivateLauncherOk { get; init; }

    public bool HostsBlock { get; init; }
    public bool NewsHijacked { get; init; }
    public string? CdnLine { get; init; }

    /// <summary>
    /// hosts 里 <c>cloud.nikke-kr.com</c> 是否指向可用的真 CDN。
    /// false 的两种情形都很致命：缺行（域名已全球黑洞，解析直接失败）或指回环
    /// （私服没有补丁包 → 客户端拿 500 → 弹「系统错误」）。
    /// </summary>
    public bool CdnOk { get; init; }

    /// <summary>hosts 里 cloud 当前指向的 IP（null = 没有这一行）。</summary>
    public string? CdnIp { get; init; }
    public bool CaInstalled { get; init; }
    public bool PortOpen { get; init; }
    public bool NewsPolluted { get; init; }
    public List<ProcInfo> Processes { get; init; } = new();

    /// <summary>hosts 里生效的 lobby 条目数。0 表示官服模式下列名一个入口都没有，进不去。</summary>
    public int OfficialLobby { get; init; }

    /// <summary>这些 lobby 条目用的 IP（取第一条），用于在界面上直说「现在走的是哪个入口」。</summary>
    public string? LobbyIp { get; init; }

    /// <summary>最近一次探测结果（只在内存里，不落配置）。</summary>
    public string? ProbeText { get; set; }

    /// <summary>0 = 官服基线，1 = 本机私服，2 = 中间态</summary>
    public int Mode
    {
        get
        {
            var flags = (HostsBlock ? 1 : 0) + (CaInstalled ? 1 : 0) + (PortOpen ? 1 : 0);
            return flags == 0 ? 0 : flags == 3 ? 1 : 2;
        }
    }

    public string ModeText => Mode switch
    {
        0 => OfficialLobby == 0 ? "官服基线（无 lobby 入口）" : $"官服基线 · {LobbyIp}",
        1 => "本机私服",
        _ => "环境不完整"
    };
}

public sealed class EnvException : Exception
{
    public EnvException(string message) : base(message) { }
}

/// <summary>
/// 切换就是一件事：把环境收敛到目标态。调用方不用先点“恢复”，也不用记顺序。
/// 每次进来先体检，缺什么补什么，多余的清掉，已经对就跳过。
/// </summary>
public static class EnvController
{
    public static EnvStatus Check(AppConfig cfg)
    {
        var lines = HostsManager.ReadLines();

        // 只挑游戏相关进程（服务端 + 客户端白名单）。全量枚举所有进程的 MainModule
        // 要两三秒，而这个方法每次点按钮都会走到；诊断报告那边另有全量扫描。
        var (servers, clients) = SplitProcesses(cfg);

        var cdnIp = CloudCdn.IpFromHostsLine(lines);

        return new EnvStatus
        {
            OfficialRootOk = cfg.OfficialRoot is not null && Directory.Exists(cfg.OfficialRoot),
            PrivateRootOk = cfg.PrivateRoot is not null && Directory.Exists(cfg.PrivateRoot),
            ServerOk = cfg.ServerExePath is not null && File.Exists(cfg.ServerExePath),
            OfficialLauncherOk = LauncherFinder.ResolveOfficial(cfg) is not null,
            PrivateLauncherOk = LauncherFinder.Resolve(cfg) is not null,
            HostsBlock = HostsManager.HasBlock(lines),
            NewsHijacked = HostsManager.NewsDomainHijacked(lines),
            CdnLine = HostsManager.FindCdnLine(lines),
            CdnOk = CloudCdn.IsUsable(cdnIp),
            CdnIp = cdnIp,
            OfficialLobby = HostsManager.CountLiveLobby(lines),
            LobbyIp = HostsManager.FindLobbyIp(lines),
            CaInstalled = CertManager.IsInstalled(cfg),
            PortOpen = ServerRunner.IsPortOpen(cfg.ServerPort),
            NewsPolluted = NewsRepair.IsPolluted(cfg),
            Processes = servers.Concat(clients).ToList()
        };
    }

    // ---------------------------------------------------------------- 进程分类

    static bool IsServer(ProcInfo p, AppConfig cfg) =>
        cfg.ServerExePath is not null &&
        string.Equals(p.Path, cfg.ServerExePath, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 只有客户端进程需要用户自己关。EpinelPS 是工具起的后台服务，自动停/自动复用都安全；
    /// 第三方启动器（双端共存启动器、妮姬启动QAQ 之类）虽然也在私服目录下，但不参与判断。
    ///
    /// 先按进程名过滤再读 MainModule —— 全量枚举几百个进程的模块路径要一两秒，
    /// 而这个方法每次点按钮都会走到。
    /// </summary>
    static (List<ProcInfo> Servers, List<ProcInfo> Clients) SplitProcesses(AppConfig cfg)
    {
        var roots = cfg.Roots;
        var servers = new List<ProcInfo>();
        var clients = new List<ProcInfo>();
        if (roots.Length == 0) return (servers, clients);

        var serverName = cfg.ServerExePath is null
            ? null
            : Path.GetFileNameWithoutExtension(cfg.ServerExePath);

        foreach (var p in Process.GetProcesses())
        {
            try
            {
                var maybeServer = serverName is not null &&
                                  p.ProcessName.Equals(serverName, StringComparison.OrdinalIgnoreCase);
                var maybeClient = ProcessScanner.IsClient(p.ProcessName);
                if (!maybeServer && !maybeClient) continue;

                var path = p.MainModule?.FileName;
                if (string.IsNullOrEmpty(path) || !ProcessScanner.InRoots(path, roots)) continue;

                if (maybeServer && string.Equals(path, cfg.ServerExePath, StringComparison.OrdinalIgnoreCase))
                    servers.Add(new ProcInfo(p.Id, p.ProcessName, path));
                else if (maybeClient)
                    clients.Add(new ProcInfo(p.Id, p.ProcessName, path));
            }
            catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }
            finally { p.Dispose(); }
        }
        return (servers, clients);
    }

    /// <summary>
    /// allowOfficial：切官服时传 true。官服启动器开着不构成阻碍，
    /// 它不占用私服的文件和端口，拦它反而会让用户卡死（既关不掉也切不了）。
    /// </summary>
    static void RequireNoClient(EnvStatus s, AppConfig cfg, bool allowOfficial = false)
    {
        // 复用 Check 已经扫好的结果，别再枚举一遍进程
        var clients = s.Processes
            .Where(p => !IsServer(p, cfg) && ProcessScanner.IsClient(p.Name))
            .ToList();

        if (allowOfficial && cfg.OfficialRoot is not null)
            clients = clients.Where(p => !ProcessScanner.InRoot(p.Path, cfg.OfficialRoot)).ToList();

        if (clients.Count == 0) return;

        // launcher 开着的时候，tbs_browser / intl_service 都是它的子进程，
        // 列出来只会让用户以为要关八个东西
        var meaningful = ProcessScanner.MustClose(clients);

        var summary = string.Join("、", meaningful
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.Count() > 1 ? $"{g.Key} ×{g.Count()}" : g.Key));

        var extra = clients.Count - meaningful.Count;
        if (extra > 0) summary += $"（另有 {extra} 个子进程）";

        throw new EnvException(
            $"游戏或启动器还开着：{summary}\r\n\r\n" +
            "请完全退出（含右下角托盘图标）后再点一次。\r\n" +
            "工具不会强杀客户端 —— 正在下载更新或存进度时杀掉会出问题。");
    }

    // ---------------------------------------------------------------- 单机

    public static void GoPrivate(AppConfig cfg, Action<string> log, bool startClient = true,
                                 bool captureOutput = true, bool forceSpeedPick = false,
                                 IProgress<string>? progress = null)
    {
        if (cfg.ServerExePath is null || !File.Exists(cfg.ServerExePath))
            throw new EnvException(
                $"找不到私服服务端：{cfg.ServerExePath}\r\n\r\n" +
                "如果这台机器只玩官服，直接点「启动官服」就行。\r\n" +
                "要玩单机的话，到「设置 → 路径」把私服根目录指对。");

        // B16：EpinelPS 0.152 缺 gamecommon.json 会直接退出，缺 sodium.dll/log4net 会运行期炸。
        // 在改 hosts / 拉服务之前先拦，并给出明确的修复路径。
        var serverDir = Path.GetDirectoryName(cfg.ServerExePath)!;
        var missing = ServerPreflight.Missing(serverDir);
        if (missing.Count > 0)
            throw new EnvException(
                "服务端缺少启动必需文件：" + string.Join("、", missing) + "\r\n\r\n" +
                ServerPreflight.Guidance(serverDir));

        var gameCommonError = ServerPreflight.ValidateGameCommon(Path.Combine(serverDir, "gamecommon.json"));
        if (gameCommonError is not null)
            throw new EnvException(
                "gamecommon.json 内容不正确：" + gameCommonError + "\r\n\r\n" +
                ServerPreflight.Guidance(serverDir));

        // 「登录成功但进不去游戏」只有 Kestrel 的请求行能定位：客户端到底打了哪个接口、
        // 服务端回了 200 还是 500。包内 appsettings 默认把它压掉了，启动前补一行开关。
        var requestLog = ServerPreflight.EnsureRequestLog(serverDir);
        if (requestLog.StartsWith("已开启", StringComparison.Ordinal)) log("  " + requestLog);

        // 不认死 NIKKEG：一键包里客户端目录可能叫 NIKKE，或被改名塞进自建目录
        var launcher = LauncherFinder.Resolve(cfg);
        if (launcher is null)
            throw new EnvException(
                "找不到私服客户端启动器：nikke_launcher.exe\r\n\r\n" +
                $"已在 {cfg.PrivateRoot} 下试过 NIKKEG\\Launcher、NIKKE\\Launcher 等常见位置，" +
                $"并向下找了 {LauncherFinder.Depth} 层。\r\n" +
                "客户端装在别处的话，到「设置 → 路径」把私服根目录指到含 EpinelPS 与客户端的那一层。");

        // 勾选「启动前测速」：先完整实测一遍 cloud（延迟+证书+吞吐）并把结果写进缓存，
        // 后面 CloudCdn.Resolve 直接命中新缓存。平时不勾 —— 走 12h 缓存零等待。
        // progress 逐候选上报（「cloud.nikke-kr.com 5/16 …」），界面上能看到在动，不是卡死。
        if (forceSpeedPick)
        {
            log("  已勾选「启动前测速」：先实测线路（视候选数可能要等几十秒）…");
            HostPlanBuilder.Build(new[] { (CloudCdn.Host, HostCatalog.RoleCdn) },
                cfg, log, withSpeed: true, allowCache: false, progress);
        }

        var s = Check(cfg);
        var launcherRunning = s.Processes.Any(p =>
            string.Equals(p.Path, launcher, StringComparison.OrdinalIgnoreCase));

        // 端口能连上但进程列表里没有 EpinelPS —— 443 被别人占了。
        // 这种情况下服务根本起不来，直接讲清楚比等 90 秒超时有用。
        if (s.PortOpen && !s.Processes.Any(p => IsServer(p, cfg)))
        {
            var owner = NetInfo.ListenerOwner(cfg.ServerPort);
            var who = owner is null ? "另一个程序" : $"{owner.Value.Name}（PID {owner.Value.Pid}）";
            throw new EnvException(
                $"443 端口被 {who} 占用，而且不是 EpinelPS。\r\n\r\n" +
                "先把它关掉（可能是别的私服服务端、IIS、代理软件），再点启动。\r\n" +
                "判断依据：端口能连上，但进程列表里找不到 EpinelPS.exe。");
        }

        // 已经完整在跑就什么都别做，避免连点两下弹一堆提示。
        // hosts 不能只看「有没有区块」—— 内容过期（域名列表变了）也得重写。
        // 不勾「同时启动客户端」时，客户端开没开不算「没就绪」。
        //
        // cloud → 真 CDN 这一条要单独算：缺了它 host 区块看着全绿，客户端照样弹「系统错误」
        // （2026-12-13 另一台机器：13 条 lobby 全指本机、服务端全 200，卡在 pck 清单 500）。
        var cdn = CloudCdn.Resolve(cfg, log, progress: progress);

        // 代理模式：hosts 里本来就不写 cloud 行（写了会让代理失效），
        // 所以「CdnOk 为假」在这里是预期状态，不能当成「需要修」。
        var cdnByProxy = cdn?.Source == "proxy";

        var envReady = s.PortOpen && s.HostsBlock && s.CaInstalled
                       && (cdnByProxy || s.CdnOk)
                       && !s.NewsPolluted && HostsManager.IsBlockCurrent(cfg, cdn?.Ip, cdnByProxy)
                       // sodium 不对，前面全绿也白搭：登录后第一批加密包必失败
                       && ClientPatcher.SodiumPatched(cfg);

        if (envReady && (!startClient || launcherRunning))
        {
            if (startClient && cfg.AceHookEnabled)
                AceBypass.Arm(cfg, log);
            log(startClient
                ? "私服已在运行（服务与启动器都在），未做改动"
                : "私服服务已在运行，未做改动");
            return;
        }

        RequireNoClient(s, cfg);

        // 官服启动器一升级（0.0.6.905 这类），会把私服启动器 exe、CA、gameversion 一起带偏。
        // 先看再修：只动这三样，客户端本体没被换就不用拉整包。
        var drift = ClientGuard.Probe(cfg);
        if (drift.Any)
        {
            var got = drift.LauncherVersion.Length > 0 ? drift.LauncherVersion : "缺文件";
            log($"  启动器被官服动过（{got}），就地修回");
            var fix = ClientGuard.Repair(cfg);
            log("  " + fix.Message);
        }

        var gv = VersionRepair.Probe(cfg);
        if (!gv.LauncherOk && File.Exists(cfg.GameVersionPath))
        {
            var fix = VersionRepair.FixLauncher(cfg);
            log("  " + fix.Message);
        }

        // B17：客户端 sodium.dll 必须与服务端内置同一把 X25519 公钥。
        // 重装客户端 / 「校验并修复」会把官方原版 libsodium 放回去，补丁包又不含它，
        // 结果就是握手成功、登录后第一批 gzip,enc 请求全部 MAC 校验失败（客户端弹「系统错误」）。
        var sodium = ClientPatcher.EnsureSodium(cfg, log);
        if (!sodium.Ok)
            throw new EnvException(
                "客户端加密库 sodium.dll 不是私服补丁版，进游戏必卡在登录后第一批加密包。\r\n\r\n" +
                sodium.Message + "\r\n\r\n" +
                "两种修法：\r\n" +
                "① 服务端目录里应该有同款 sodium.dll（服务端包 r2 起内置），把 EpinelPS 路径指对再来一次；\r\n" +
                "② 或到「版本更新 → 一键打补丁」，它会自动从服务端目录取并覆盖。");

        // 竞技场 Hook 的 PatchSession 按 LocalLow 找补丁库；启动前保证它指向真实资源目录。
        var lowLink = ClientResourceState.EnsureLocalLowLink(cfg);
        log("  " + lowLink.Message);

        var todo = new List<string>();
        if (!s.HostsBlock) todo.Add("hosts");
        if (!s.CdnOk && !cdnByProxy) todo.Add("CDN");
        if (!s.CaInstalled) todo.Add("证书");
        if (s.NewsPolluted) todo.Add("新闻页");
        if (!s.PortOpen) todo.Add("服务");

        log(todo.Count == 0 ? "环境已就绪" : $"自动补齐：{string.Join("、", todo)}");

        if (!s.HostsBlock || !HostsManager.IsBlockCurrent(cfg, cdn?.Ip, cdnByProxy))
        {
            // 探不到真 CDN 时退化成「只写 lobby 段」，绝不拿 127.0.0.1 顶上去：
            // 那会让 client 的 pck 清单请求打到私服空目录，变成更难认的 500「系统错误」。
            // 代理模式额外把区块外生效的 cloud 钉行一并注释（官服客户端的 # op_game、老工具残留）：
            // 留着它，cloud 就被钉死在直连上绕过代理 —— 实测同机 0.3 MB/s vs 走代理 4.9 MB/s。
            var hadCdnPin = cdnByProxy && CloudCdn.IpFromHostsLine(HostsManager.ReadLines()) is not null;
            HostsManager.Enable(cfg, cdn?.Ip, cdnByProxy);
            log(s.HostsBlock ? "  hosts 区块内容有变，已重写" : "  hosts 私服区块已写入");
            if (hadCdnPin)
                log($"  已把残留的 {CloudCdn.Host} 钉行注释掉（代理模式下 cloud 流量走代理，钉 IP 反而更慢）");
            if (cdn is null)
                log($"  [注意] 探不到 {CloudCdn.Host} 的可用地址：本次只写 lobby 段。" +
                    "首次进入客户端会在资源校验处失败（弹「无法连线」或「系统错误」），" +
                    "关掉代理再点一次，或到「设置 → 高级」把 HostSeeds 里补一条能用的 IP。");
            else if (cdn.Source == "proxy")
                log($"  {cdn.Detail}");
            else if (cdn.Source == "unverified")
                log($"  [注意] {CloudCdn.Host} 仍写入 {cdn.Ip}，但本机此刻没探通（{cdn.Detail}）。" +
                    "多数是网络忙导致的误判，先按这个地址试；若客户端仍报「无法连线」，" +
                    "到「设置 → 高级」把 HostSeeds 换成能进服机器上解析出来的 IP 再点一次。");
            else
                log($"  {CloudCdn.Host} → {cdn.Ip}（{cdn.Source}，真 CDN · {cdn.Detail}）");
        }

        if (!s.CaInstalled)
        {
            var thumb = CertManager.Install(cfg);
            log($"  私服根证书已安装（{thumb[..Math.Min(12, thumb.Length)]}…）");
        }

        if (s.NewsPolluted)
        {
            var r = NewsRepair.Repair(cfg);
            log($"  新闻页已重写（{r.Actions.Count} 项）");
            foreach (var w in r.Warnings) log("  [注意] " + w);
        }

        if (!s.PortOpen)
        {
            // 启动服务前补一次选择器路径（服务端不读它，只是让旧启动器不再显示错路径）
            SelectorSync.WriteIfStale(cfg, log);

            var pid = ServerRunner.Start(cfg, out var reused, log, captureOutput);
            log(reused
                ? $"  复用已有服务进程 PID {pid}"
                : captureOutput
                    ? $"  服务已启动 PID {pid}，输出接入工作台"
                    : $"  服务已启动 PID {pid}（独立控制台窗口，输出不接入「服务端日志」面板）");
            var wait = ServerRunner.WaitPortOrExit(cfg, cfg.ServerReadyTimeoutSec, processId: pid);
            if (wait == ServerWaitResult.Exited)
            {
                // LastExitCode 只属于 ServerHost 自己拉起/接管的那一个进程；
                // 独立控制台窗口启动/复用的外部进程不能拿旧退出码来报错。
                var host = ServerHost.Shared;
                var code = host.Pid == pid ? host.LastExitCode : null;
                var tail = ServerRunner.TailServerOutput(6);
                throw new EnvException(
                    $"服务端启动后立即退出（exit {code?.ToString() ?? "?"}），{cfg.ServerPort} 端口没有监听。" +
                    (code == 0 ? "（EpinelPS 遇到致命错误也以 0 退出，exit 0 不代表正常结束）" : "") + "\r\n\r\n" +
                    "服务端最后的输出：\r\n" + tail + "\r\n\r\n" +
                    $"日志目录：{ConfigStore.LogDir}\r\n" +
                    DiagnoseExit(tail));
            }
            if (wait == ServerWaitResult.Canceled)
                throw new EnvException("启动已取消。");

            if (wait != ServerWaitResult.Ready)
                throw new EnvException(
                    $"服务端已启动，但 {cfg.ServerReadyTimeoutSec} 秒内 {cfg.ServerPort} 未监听。\r\n\r\n" +
                    "服务端最后的输出：\r\n" + ServerRunner.TailServerOutput(6) + "\r\n\r\n" +
                    $"日志目录：{ConfigStore.LogDir}");
            log($"  {cfg.ServerPort} 已监听");
        }

        if (startClient)
        {
            if (cfg.AceHookEnabled)
                AceBypass.Arm(cfg, log);
            ServerRunner.StartClient(cfg, official: false);
            log("已打开私服启动器");

            // 首次安装 27.7 GB 是正常量级，不说清楚就会被当成「卡住」—— 重启一次等于重跑规划。
            var res = ClientResourceState.Notice(cfg);
            if (res is not null) log("  " + res);
        }
        else
        {
            log("未勾选「同时启动客户端」，只起服务端");
        }
    }

    // ---------------------------------------------------------------- 官服

    public static void GoOfficial(AppConfig cfg, Action<string> log, bool forceSpeedPick = false,
                                  IProgress<string>? progress = null)
    {
        // 先确认官服入口在，别清完环境才发现没得开。
        // 官服根可能被填到 Launcher 那一层（D:\NIKKE\Launcher），也可能填盘符，
        // 统一交给 ResolveOfficial，别在这里再写一条死路径 —— 设置页显示 √ 而这里报 ×，
        // 就是两套判据打架。
        var launcher = LauncherFinder.ResolveOfficial(cfg);
        if (launcher is null)
            throw new EnvException(
                "找不到官服启动器：nikke_launcher.exe\r\n\r\n" +
                $"已在 {cfg.OfficialRoot} 下试过 NIKKE\\Launcher、Launcher、根目录，以及 nikkeminiloader 兜底。\r\n" +
                "官服根要填「含 NIKKE\\Launcher 的那一层」：\r\n" +
                "  客户端在 D:\\NIKKE\\Launcher\\ → 填 D:\\NIKKE\r\n" +
                "  客户端在 D:\\NIKKE\\NIKKE\\Launcher\\ → 填 D:\\");

        var s = Check(cfg);

        // 判断「官服是否在运行」必须带路径边界，否则 root=`D:\Game` 会把
        // `D:\Game\nikke153.6.10\...` 的私服客户端也算成官服，导致误报「官服已在运行」。
        // 根可能被填到 Launcher 那一层，所以用启动器反推游戏根，别直接信 cfg.OfficialRoot。
        var officialRoot = AppConfig.GameRootOf(launcher);
        var officialRunning = s.Processes.Any(p =>
            ProcessScanner.IsClient(p.Name) && ProcessScanner.InRoot(p.Path, officialRoot));

        if (officialRunning && s.Mode == 0 && s.OfficialLobby > 0)
        {
            log("官服已在运行，未做改动");
            return;
        }

        // 官服启动器开着不算阻碍：它不占私服的文件和端口，拦它会让用户卡死
        RequireNoClient(s, cfg, allowOfficial: true);

        // 需要动 hosts 的有三种情况：
        //   1. 私服区块还在 —— 必须摘，否则 lobby 解析到 127.0.0.1
        //   2. 一条 lobby 入口都没有 —— 官方 DNS 已被 CNAME 到黑洞地址，不补就进不去
        //   3. 我们写的官服区块选优记录过期（默认 12h）—— 官服直连，CDN 边缘质量随时变，
        //      过期就在这次启动时重测覆写；用户手配的条目（UsbEAm 等）没有 plan= 标记，
        //      永远不会被判过期，不会被自动覆写。
        // 其余情况（用户已有 OfficialPins / UsbEAm 等，且没有私服残留）一律不碰，
        // 不要替用户改他已经调好的环境。
        var planStale = !s.HostsBlock && s.OfficialLobby > 0 && HostsManager.IsOfficialPlanStale(cfg.HostPlanCacheHours);
        // 旧版官方区块（只有网关/CDN，缺主域名/账号/论坛）按新方案重写一次
        var schemaStale = !s.HostsBlock && HostsManager.IsOfficialSchemaStale();
        var needHosts = s.HostsBlock || s.OfficialLobby == 0 || planStale || schemaStale || forceSpeedPick;

        // 提前判权限：没提权又非改 hosts 不可时，先给结论，别把服务端停了才发现写不进去。
        // 2026-12-12 反馈里那句「Access to the path '...\hosts' is denied.」就是缺这一道。
        if (needHosts && !Elevation.IsElevated())
            throw new HostsPermissionException(HostsPermissionException.NeedAdminText);

        var (servers, _) = SplitProcesses(cfg);
        var todo = new List<string>();
        if (servers.Count > 0 || s.PortOpen) todo.Add("停止私服服务");
        if (needHosts) todo.Add("切换 hosts");
        if (s.CaInstalled) todo.Add("卸载证书");

        if (todo.Count == 0)
        {
            log($"环境已是官服基线（入口 {s.LobbyIp}），未做改动");
        }
        else
        {
            log($"正在清理私服环境：{string.Join("、", todo)}");

            if (needHosts)
            {
                HostsManager.ValidateBlocks(HostsManager.ReadLines());
                // 按本机网络给每个域名各挑一个节点，而不是所有域名共用一个 IP。
                // 「一个 IP 通吃」在官服这边站不住：jp-lobby 与 us-lobby 是不同机房，
                // 实测两个候选的延迟差 100 ms、吞吐差 8 倍（2026-12-13）。
                if (planStale)
                    log($"  上次选优已超过 {cfg.HostPlanCacheHours} 小时，重新实测线路（每 {cfg.HostPlanCacheHours} 小时一次，平时启动零等待）");
                if (schemaStale)
                    log("  官方 hosts 方案为旧版（仅网关/CDN），按新方案重测主域名/账号/论坛域名并重写");
                if (forceSpeedPick)
                    log("  已勾选「启动前测速」：本次启动强制重新实测线路");
                log("  按本机网络挑选官方节点（延迟 + 证书 + 吞吐）…");
                var targets = HostCatalog.IntlTargets.ToArray();

                HostPlan? plan = null;
                try { plan = HostPlanBuilder.Build(targets, cfg, log, withSpeed: true, allowCache: true, progress); }
                catch (Exception ex) { log("  测速失败：" + NetDiagnostics.Explain(ex)); }

                if (plan != null && plan.Pins.Any(m => HostsManager.IsOfficialEntry(m.Key, m.Value)))
                {
                    var (_, _, detail) = HostsManager.EnableOfficial(cfg, plan);
                    log($"  hosts {detail}");
                    foreach (var p in plan.Picks.Where(p => p.Usable).Take(4))
                        log($"    {p.Domain} → {p.Summary}");
                    if (plan.UsableCount < targets.Length)
                        log($"    （{targets.Length - plan.UsableCount} 个域名没测到可用节点，见诊断包 host-plan.json）");
                }
                else
                {
                    // 测速全军覆没时才退回老的「单 IP 探活」—— 它至少能证明有个入口活着
                    log("  选优没有结果，退回单 IP 探测");
                    var probe = OfficialProbe.Probe(cfg.LobbyCandidates, 1500, log);
                    if (!probe.Ok) log("  候选全部不可达");

                    // 即使探测失败也走一遍：EnableOfficial 会先把被注释的第三方条目还原，
                    // 用户本来就有 OfficialPins / UsbEAm 的话，靠它们也能进官服。
                    var (_, _, detail) = HostsManager.EnableOfficial(cfg, probe.Ip);
                    log($"  hosts {detail}");
                }

                var applied = HostsManager.ReadLines();
                if (HostsManager.HasBlock(applied) || HostsManager.CountLiveLobby(applied) == 0)
                    throw new EnvException(
                        "官方 lobby 一个可用入口都没有，hosts 没能补上。\r\n\r\n" +
                        "候选 IP：" + string.Join("、", cfg.LobbyCandidates) + "\r\n\r\n" +
                        "可能是网络不通，也可能官方又换了入口。\r\n" +
                        "把新的 lobby IP 填到配置文件的 HostSeeds 里（域名 → IP 数组），\r\n" +
                        "或者直接改 LobbyCandidates 第 1 条：\r\n" +
                        ConfigStore.PrimaryPath);
            }

            if (servers.Count > 0 || s.PortOpen)
            {
                var n = ServerRunner.Stop(cfg);
                log($"  私服服务已停止（{n} 个进程）");
            }

            if (s.CaInstalled)
            {
                var n = CertManager.Remove(cfg);
                log($"  私服根证书已卸载（{n} 张）");
            }
        }

        ServerRunner.StartClient(cfg, official: true);
        log("已打开官服启动器");
    }

    // ---------------------------------------------------------------- 应急

    /// <summary>只把系统环境收回官服基线，不开任何客户端。环境彻底乱了才用。</summary>
    public static void Restore(AppConfig cfg, Action<string> log)
    {
        var (servers, _) = SplitProcesses(cfg);

        if (servers.Count > 0) log($"停止私服服务（{ServerRunner.Stop(cfg)} 个进程）");
        else log("私服服务未运行");

        log(HostsManager.Disable() is null ? "hosts 无私服区块" : "hosts 已还原");

        var n = CertManager.Remove(cfg);
        log(n == 0 ? "私服根证书未安装" : $"私服根证书已卸载（{n} 张）");

        log("环境已回到官服基线");
    }


    /// <summary>
    /// 把服务端最后几行输出翻译成人话。EpinelPS 自己把致命错误 catch 成 exit 0，
    /// 所以光看退出码判不出原因，必须看文本。
    /// </summary>
    public static string DiagnoseExit(string tail)
    {
        if (tail.Contains("no such table", StringComparison.OrdinalIgnoreCase))
            return "原因：服务端数据库 epinelps.db 缺表（未初始化或旧版本残留）。\r\n" +
                   "处理：版更管理 → EpinelPS → 更多 → 重新安装（db.json 会保留，进度不丢）；" +
                   "若目录里的 epinelps.db 是 0 字节，先删掉它再重装。";
        if (tail.Contains("gamecommon.json does not exist", StringComparison.OrdinalIgnoreCase))
            return "原因：服务端目录缺 gamecommon.json（包不完整）。处理：重装服务端。";
        if (tail.Contains("already running", StringComparison.OrdinalIgnoreCase))
            return "原因：已有一个 EpinelPS 占着 443（单实例互斥）。处理：先结束旧进程。";
        return "常见原因：服务端包缺文件（如 gamecommon.json）、epinelps.db 缺失，或 gameconfig/db.json 不匹配。";
    }
    public static NewsRepairResult RepairNews(AppConfig cfg, Action<string> log)
    {
        log("备份并重写新闻页…");
        var r = NewsRepair.Repair(cfg);
        foreach (var a in r.Actions) log("  " + a);
        foreach (var w in r.Warnings) log("  [注意] " + w);
        return r;
    }
}