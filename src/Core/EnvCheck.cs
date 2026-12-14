using System.Diagnostics;
using System.IO;
using System.Net;
using Laplacehub.Services;

namespace Laplacehub.Core;

public sealed record EnvIssue(string Key, string Label, bool Ok, string Detail, bool NeedsElevation = false, string? Code = null)
{
    /// <summary>
    /// 事件代码：界面横幅、日志、体检表共用同一套号，用户报问题时贴一句就够定位。
    /// 缺省按 Key 推导，特殊项可以显式传 Code 覆盖。
    /// </summary>
    public string DisplayCode => Code ?? Key switch
    {
        "paths" => "ENV-0101",
        "server" => "ENV-0102",
        "client" => "ENV-0103",
        "hosts" => "ENV-0104",
        "cert" => "ENV-0105",
        "port" => "ENV-0106",
        _ => "ENV-0100"
    };
}

public sealed class EnvReport
{
    public List<EnvIssue> Items { get; init; } = new();
    public bool TimedOut { get; init; }
    public DateTime At { get; } = DateTime.Now;
    public int IssueCount => Items.Count(x => !x.Ok);
    public bool AllOk => IssueCount == 0;

    public static List<EnvIssue> NormalItems() => new()
    {
        new("paths", "路径", true, "私服/官服根目录有效"),
        new("server", "服务端文件", true, "齐全"),
        new("client", "客户端", true, "版本一致"),
        new("hosts", "hosts", true, "私服区块存在"),
        new("cdn", "官方 CDN", true, "cloud.nikke-kr.com → 真 CDN"),
        new("cert", "证书", true, "根证书已安装"),
        new("port", "端口 443", true, "空闲")
    };

    public static List<EnvIssue> IssueItems() => new()
    {
        new("paths", "路径", true, "私服/官服根目录有效"),
        new("server", "服务端文件", false, "缺：site.pfx"),
        new("client", "客户端", false, "未安装客户端"),
        new("hosts", "hosts", false, "未写入私服区块", true),
        new("cdn", "官方 CDN", false, "cloud.nikke-kr.com 指到了本机", true),
        new("cert", "证书", true, "根证书已安装"),
        new("port", "端口 443", true, "空闲")
    };
}

/// <summary>启动后静默跑一次六项环境检查；不弹窗、不抢焦点。</summary>
public static class EnvCheckService
{
    public static async Task<EnvReport> RunAsync(AppConfig cfg, TimeSpan? budget = null)
    {
        using var scope = LogScope.Begin("env.check", new { root = cfg.Root, port = cfg.ServerPort });
        var timeout = budget ?? TimeSpan.FromSeconds(3);
        var cts = new CancellationTokenSource(timeout);
        var report = new EnvReport();
        var issues = new List<EnvIssue>();

        var envTask = Task.Run(() => EnvController.Check(cfg), cts.Token);
        var clientTask = ClientManager.CheckAsync(cfg, false, cts.Token);

        try { await Task.WhenAll(envTask, clientTask).WaitAsync(timeout, cts.Token); }
        catch (Exception ex)
        {
            // 限时内没跑完 ≠ 环境有问题：以前这里 Warn，慢机器上每次刷新都刷一条
            // 「环境检查超时或失败：A task was canceled」，一天十几条全是它（2026-12-14 反馈）。
            // 没跑完的项各自按「未检测」处理，信息量已经足够，这里降为 Info。
            LogService.Current?.Info("环境检查限时内未完成（未跑完的项按未检测处理）：" + ex.Message);
        }

        var env = envTask.Status == TaskStatus.RanToCompletion ? envTask.Result : null;
        var client = clientTask.Status == TaskStatus.RanToCompletion ? clientTask.Result : null;

        // 1 路径
        // 官服那一半必须走 OfficialPaths.Normalize：用户可能填到 NIKKE 这一层、
        // 也可能填到它的父目录，只有 Normalize 同时认两种。以前这里手拼
        // 「官方根\NIKKE\sail_files\sail_version.dat」，填到 NIKKE 层就被判无效——
        // 于是同一个目录，一键体检说正常、启动页横幅说无效（2026-12-13 反馈）。
        //
        // 2026-12-14 反馈「双端不一定都装齐全了，一直报错很骚扰人」：OfficialRoot 为空
        // （用户没装/没填官服）是**正常状态**，不算待处理项——只玩私服的机器每天被
        // 「官服=无效」刷横幅。只有「填了但目录无效」才报。
        bool priv = cfg.Root is not null &&
                    (Directory.Exists(cfg.ClientRoot) || Directory.Exists(cfg.ServerDir));
        bool offiMissing = string.IsNullOrWhiteSpace(cfg.OfficialRoot);
        bool offi = offiMissing || OfficialPaths.IsValid(cfg.OfficialRoot);
        issues.Add(new EnvIssue("paths", "路径", priv && offi,
            priv && offi
                ? offiMissing ? "私服有效；官服未配置（只玩私服也算正常）" : "私服/官服根目录有效"
                : $"私服={(priv ? "有效" : "无效")}" +
                  (offiMissing ? "" : $"，官服={(offi ? "有效" : "无效")}")));

        // 2 服务端文件
        var serverDir = cfg.ServerDir;
        var missing = new List<string>();
        if (serverDir is null) missing.Add("ServerDir");
        else foreach (var f in new[] { "EpinelPS.exe", "gameconfig.json", "site.pfx", "db.json" })
            if (!File.Exists(Path.Combine(serverDir, f))) missing.Add(f);
        issues.Add(new EnvIssue("server", "服务端文件", missing.Count == 0,
            missing.Count == 0 ? "EpinelPS.exe / gameconfig / site.pfx / db.json 齐全" : "缺：" + string.Join("、", missing)));

        // 3 客户端（版本一致还不够：sodium 不配对时版本全对也进不去）
        // 2026-12-12 那次「登录后加密包全 500」的日志里只有 ok=False，没说哪项、更没提 dll，
        // 于是只能靠人肉比对 sodium.dll。这里把指纹固定写进日志与 Detail。
        var sodium = ClientPatcher.Probe(ClientPatcher.SodiumPath(cfg));
        ClientPatcher.TraceOnce("PATCH-0001 " + sodium.Line);

        if (client is null)
            // 清单拉取超时 ≠ 环境有问题：启动页横幅只该报「真拦路」的项（路径/hosts/证书/端口）。
            // 客户端版本与文件完整性有版更页的显式检查，这里标成「未检测」，不计入待处理。
            issues.Add(new EnvIssue("client", "客户端", true, $"未检测（清单拉取超时）；sodium {sodium.Verdict}"));
        else
        {
            var detail = client.Status switch
            {
                ClientStatus.NotInstalled => "未安装客户端",
                ClientStatus.UpdateAvailable => $"需更新：{client.LocalVersion} → {client.TargetVersion}",
                ClientStatus.ClientNewer => "客户端过新，服务端需升级",
                ClientStatus.NeedsRepair => $"需修复 {client.IssueCount} 个文件",
                _ => "版本一致"
            };
            bool versionOk = client.Status is ClientStatus.InSync or ClientStatus.NeedsRepair;
            bool sodiumOk = sodium.PubKeyHits > 0;
            bool ok = versionOk && sodiumOk;
            var text = !versionOk || sodiumOk
                ? $"{detail}；sodium {sodium.Verdict}"
                : $"版本一致但 sodium 不配对（{sodium.Size:N0} B, hits={sodium.PubKeyHits}）—— 进游戏会握手成功、登录后第一批加密包全 500";
            issues.Add(new EnvIssue("client", "客户端", ok, text));
        }

        // 4 hosts / 5 证书
        if (env is null)
        {
            issues.Add(new EnvIssue("hosts", "hosts", false, "检查超时"));
            issues.Add(new EnvIssue("cert", "证书", false, "检查超时"));
        }
        else
        {
            issues.Add(new EnvIssue("hosts", "hosts", env.HostsBlock, env.HostsBlock ? "私服区块存在" : "未写入私服区块", true));

            // 官方 CDN 单独一项：它缺了 lobby 段可能全绿，客户端照样弹「系统错误」。
            // 但它是「点一下就好」的项，所以只在真的缺/指错时才算待处理。
            //
            // 代理模式下**本来就不该**有 cloud 行：钉了 IP，域名在本地就解析成固定地址，
            // 请求根本不进代理，加速器等于白开（2026-12-13 实测同机同文件差 16 倍）。
            // 所以这种情况不能报「没指向真 CDN」，否则用户会以为坏了，反复去改 hosts。
            var cdnOk = env.CdnOk;
            var (proxy, proxySource) = NetProxy.Current();
            var byProxy = !cdnOk && proxy is not null;
            issues.Add(new EnvIssue("cdn", "官方 CDN", cdnOk || byProxy,
                cdnOk
                    ? $"cloud.nikke-kr.com → {env.CdnIp}（真 CDN）"
                    : byProxy
                        ? $"交给代理（{proxySource}），不钉 IP —— 钉了代理会失效"
                        : "cloud.nikke-kr.com 没有指向真 CDN —— 首次进游戏会卡在资源校验（弹「无法连线」或「系统错误」）",
                true));

            issues.Add(new EnvIssue("cert", "证书", env.CaInstalled, env.CaInstalled ? "根证书已安装" : "根证书未安装", true));
        }

        // 6 端口 443
        var owner = NetInfo.ListenerOwner(cfg.ServerPort);
        bool portOk = owner is null || owner.Value.Name.Equals("EpinelPS", StringComparison.OrdinalIgnoreCase) ||
                      (cfg.ServerExePath is not null && owner.Value.Name.Equals(Path.GetFileNameWithoutExtension(cfg.ServerExePath), StringComparison.OrdinalIgnoreCase));
        issues.Add(new EnvIssue("port", "端口 " + cfg.ServerPort, portOk,
            owner is null ? "空闲" : portOk ? $"EpinelPS PID {owner.Value.Pid}" : $"被 {owner.Value.Name} 占用（PID {owner.Value.Pid}）"));

        report.Items.AddRange(issues);
        // 失败时把「哪几项、为什么」写进日志：以前只留一个 ok=False，等于没写
        var failed = string.Join("; ", issues.Where(x => !x.Ok).Select(x => $"{x.Key}:{x.Detail}"));
        scope.End(report.AllOk, report.AllOk ? null : "ENV-0001", report.AllOk ? null : failed);
        return report;
    }
}