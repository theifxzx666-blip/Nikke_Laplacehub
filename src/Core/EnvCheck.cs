using System.Diagnostics;
using System.IO;
using System.Net;
using Laplacehub.Services;

namespace Laplacehub.Core;

public sealed record EnvIssue(string Key, string Label, bool Ok, string Detail, bool NeedsElevation = false);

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
        new("cert", "证书", true, "根证书已安装"),
        new("port", "端口 443", true, "空闲")
    };

    public static List<EnvIssue> IssueItems() => new()
    {
        new("paths", "路径", true, "私服/官服根目录有效"),
        new("server", "服务端文件", false, "缺：site.pfx"),
        new("client", "客户端", false, "未安装客户端"),
        new("hosts", "hosts", false, "未写入私服区块", true),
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
        catch (Exception ex) { LogService.Current?.Warn("环境检查超时或失败：" + ex.Message); }

        var env = envTask.Status == TaskStatus.RanToCompletion ? envTask.Result : null;
        var client = clientTask.Status == TaskStatus.RanToCompletion ? clientTask.Result : null;

        // 1 路径
        bool priv = cfg.Root is not null &&
                    (Directory.Exists(cfg.ClientRoot) || Directory.Exists(cfg.ServerDir));
        bool offi = cfg.OfficialRoot is not null &&
                    (File.Exists(Path.Combine(cfg.OfficialRoot, @"NIKKE\sail_files\sail_version.dat")) ||
                     File.Exists(Path.Combine(cfg.OfficialRoot, @"NIKKE\Launcher\nikke_launcher.exe")));
        issues.Add(new EnvIssue("paths", "路径", priv && offi,
            priv && offi ? "私服/官服根目录有效" : $"私服={(priv ? "有效" : "无效")}，官服={(offi ? "有效" : "无效")}"));

        // 2 服务端文件
        var serverDir = cfg.ServerDir;
        var missing = new List<string>();
        if (serverDir is null) missing.Add("ServerDir");
        else foreach (var f in new[] { "EpinelPS.exe", "gameconfig.json", "site.pfx", "db.json" })
            if (!File.Exists(Path.Combine(serverDir, f))) missing.Add(f);
        issues.Add(new EnvIssue("server", "服务端文件", missing.Count == 0,
            missing.Count == 0 ? "EpinelPS.exe / gameconfig / site.pfx / db.json 齐全" : "缺：" + string.Join("、", missing)));

        // 3 客户端
        if (client is null)
            issues.Add(new EnvIssue("client", "客户端", false, "检查超时"));
        else
            issues.Add(new EnvIssue("client", "客户端", client.Status == ClientStatus.InSync || client.Status == ClientStatus.NeedsRepair,
                client.Status switch
                {
                    ClientStatus.NotInstalled => "未安装客户端",
                    ClientStatus.UpdateAvailable => $"需更新：{client.LocalVersion} → {client.TargetVersion}",
                    ClientStatus.ClientNewer => "客户端过新，服务端需升级",
                    ClientStatus.NeedsRepair => $"需修复 {client.IssueCount} 个文件",
                    _ => "版本一致"
                }));

        // 4 hosts / 5 证书
        if (env is null)
        {
            issues.Add(new EnvIssue("hosts", "hosts", false, "检查超时"));
            issues.Add(new EnvIssue("cert", "证书", false, "检查超时"));
        }
        else
        {
            issues.Add(new EnvIssue("hosts", "hosts", env.HostsBlock, env.HostsBlock ? "私服区块存在" : "未写入私服区块", true));
            issues.Add(new EnvIssue("cert", "证书", env.CaInstalled, env.CaInstalled ? "根证书已安装" : "根证书未安装", true));
        }

        // 6 端口 443
        var owner = NetInfo.ListenerOwner(cfg.ServerPort);
        bool portOk = owner is null || owner.Value.Name.Equals("EpinelPS", StringComparison.OrdinalIgnoreCase) ||
                      (cfg.ServerExePath is not null && owner.Value.Name.Equals(Path.GetFileNameWithoutExtension(cfg.ServerExePath), StringComparison.OrdinalIgnoreCase));
        issues.Add(new EnvIssue("port", "端口 " + cfg.ServerPort, portOk,
            owner is null ? "空闲" : portOk ? $"EpinelPS PID {owner.Value.Pid}" : $"被 {owner.Value.Name} 占用（PID {owner.Value.Pid}）"));

        report.Items.AddRange(issues);
        scope.End(report.AllOk, report.AllOk ? null : "ENV-0001");
        return report;
    }
}