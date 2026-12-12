using System.Diagnostics;
using System.Text.Json;
using Laplacehub.Services;

namespace Laplacehub.Core;

/// <summary>一条安全体检结果。State 只有三档：正常 / 注意 / 风险。</summary>
public sealed record AuditRow(string Item, string State, string Detail, string Code, bool Risk);

/// <summary>
/// 安全体检：只看本地文件与环境，不改任何东西。
///
/// 这几项都是「看起来能玩、其实埋着雷」的：
///   - gameversion.json 还指着官方 CDN → 启动器一更新就把私服补丁盖掉；
///   - 443 被别的进程占着 → 客户端连到的不是自己的服务端；
///   - 存档没有近期备份 → 改档出问题时没有退路；
///   - 客户端目录里出现同名系统 DLL → 典型的劫持/注入位置。
/// </summary>
public static class SecurityAudit
{
    static readonly string[] HijackDlls = ["winmm.dll", "version.dll", "dwmapi.dll", "wininet.dll", "dbghelp.dll"];

    public static List<AuditRow> Run(AppConfig cfg)
    {
        var rows = new List<AuditRow>();

        rows.Add(CheckClientWritable(cfg));
        rows.Add(CheckGameVersion(cfg));
        rows.Add(CheckPortOwner(cfg));
        rows.Add(CheckBackup(cfg));
        rows.Add(CheckHijackDlls(cfg));

        return rows;
    }

    static AuditRow CheckClientWritable(AppConfig cfg)
    {
        var root = cfg.ClientRoot;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return new("安全·客户端目录", "注意", "客户端目录未定位，无法检查写权限", "SEC-2001", true);

        var probe = Path.Combine(root, ".lh-write-probe");
        try
        {
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return new("安全·客户端目录可写", "正常", root, "SEC-2000", false);
        }
        catch (Exception ex)
        {
            return new("安全·客户端目录可写", "风险", "写不进去，更新会被 UAC 拦：" + ex.Message, "SEC-2002", true);
        }
    }

    static AuditRow CheckGameVersion(AppConfig cfg)
    {
        var path = cfg.GameVersionPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return new("安全·gameversion", "注意", "读不到 gameversion.json", "SEC-2011", true);

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            var text = root.ToString();

            var pointsOfficial = text.Contains("cloud.nikke-kr.com", StringComparison.OrdinalIgnoreCase)
                || text.Contains("prod/rid.", StringComparison.OrdinalIgnoreCase);

            var name = root.TryGetProperty("version_info", out var vi) && vi.TryGetProperty("version_name", out var vn)
                ? vn.GetString() ?? ""
                : "";

            if (pointsOfficial)
                return new("安全·更新源", "风险",
                    $"gameversion 仍指向官方 CDN，启动器会自动更新并覆盖私服补丁（{Short(name)}）", "SEC-2012", true);

            return new("安全·更新源", "正常", $"已改成本地/私服源（{Short(name)}）", "SEC-2010", false);
        }
        catch (Exception ex)
        {
            return new("安全·更新源", "注意", "解析失败：" + ex.Message, "SEC-2013", true);
        }
    }

    static AuditRow CheckPortOwner(AppConfig cfg)
    {
        var owner = NetInfo.ListenerOwner(cfg.ServerPort);
        if (owner is null)
            return new("安全·端口归属", "注意", $"{cfg.ServerPort} 没有监听（服务端未启动）", "SEC-2021", true);

        var expected = cfg.ServerExePath is null ? "EpinelPS" : Path.GetFileNameWithoutExtension(cfg.ServerExePath);
        var ok = owner.Value.Name.Equals(expected, StringComparison.OrdinalIgnoreCase)
                 || owner.Value.Name.Equals("EpinelPS", StringComparison.OrdinalIgnoreCase);

        return ok
            ? new("安全·端口归属", "正常", $"{cfg.ServerPort} → {owner.Value.Name}（PID {owner.Value.Pid}）", "SEC-2020", false)
            : new("安全·端口归属", "风险", $"{cfg.ServerPort} 被 {owner.Value.Name}（PID {owner.Value.Pid}）占用，客户端会连错", "SEC-2022", true);
    }

    static AuditRow CheckBackup(AppConfig cfg)
    {
        var db = cfg.DbPath;
        if (string.IsNullOrWhiteSpace(db) || !File.Exists(db))
            return new("安全·存档备份", "注意", "找不到 db.json", "SEC-2031", true);

        var dir = cfg.GmBackupDir;
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            return new("安全·存档备份", "风险", "改过档但没有 _gm-backup 目录，出问题无法回滚", "SEC-2032", true);

        var newest = Directory.GetFiles(dir, "db-*.json")
            .Select(f => new FileInfo(f))
            .OrderByDescending(f => f.LastWriteTime)
            .FirstOrDefault();

        if (newest is null)
            return new("安全·存档备份", "注意", "备份目录是空的", "SEC-2033", true);

        var days = (DateTime.Now - newest.LastWriteTime).TotalDays;
        return days <= 7
            ? new("安全·存档备份", "正常", $"最近备份 {newest.Name}（{days:0.0} 天前）", "SEC-2030", false)
            : new("安全·存档备份", "注意", $"最近备份已 {days:0} 天，建议改档前先备份", "SEC-2034", true);
    }

    static AuditRow CheckHijackDlls(AppConfig cfg)
    {
        var root = cfg.ClientRoot;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return new("安全·客户端 DLL", "注意", "客户端目录未定位", "SEC-2041", true);

        var hits = new List<string>();
        foreach (var dll in HijackDlls)
        {
            try
            {
                var p = Path.Combine(root, dll);
                if (File.Exists(p)) hits.Add(dll);
            }
            catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }
        }

        return hits.Count == 0
            ? new("安全·客户端 DLL", "正常", "没有同名系统 DLL", "SEC-2040", false)
            : new("安全·客户端 DLL", "注意", "目录里有同名系统 DLL，常见于加速器/注入工具：" + string.Join(", ", hits), "SEC-2042", true);
    }

    static string Short(string s) => string.IsNullOrWhiteSpace(s) ? "版本名未写" : (s.Length > 40 ? s[..40] + "…" : s);
}