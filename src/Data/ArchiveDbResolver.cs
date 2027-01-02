using Laplacehub.Core;

namespace Laplacehub.Data;

public enum ArchiveDbSource
{
    None,
    RunningServer,
    ServerDir,
    Manual,
    Scan,
}

/// <summary>存档定位结果；<see cref="Path"/> 为 null 表示没找到。</summary>
public sealed record ArchiveDbResolution(string? Path, ArchiveDbSource Source, bool Corrected, string? Note)
{
    public bool Found => !string.IsNullOrWhiteSpace(Path);
}

/// <summary>
/// 存档（db.json）定位策略。
///
/// EpinelPS 的 JsonDb 只读写 <c>AppDomain.BaseDirectory\db.json</c>（自己 exe 所在目录），
/// 所以工作台也必须以「当前服务端」为准来定位存档，优先级：
///   1. 运行中的 EpinelPS 进程目录（最权威，游戏正在连的就是它）
///   2. 配置的服务端目录 <c>cfg.ServerDir\db.json</c>
///   3. 用户手选 / 旧配置带来的 DbPathOverride（仅当前两者都不存在时才采信）
///   4. 扫盘兜底（排除备份目录，见 <see cref="DbLocator.Scan"/>）
///
/// 2026-12-29 的两份诊断包：DbPathOverride 还停在旧机子的
/// <c>D:\Backup\Downloads\EpinelPS\db.json</c>，且在旧逻辑里排在最前面，
/// 把服务端目录的 db.json 顶掉了 —— GM 改的是备份副本，服务端 reload 自己目录的 db，
/// 游戏里自然看不到变化，看起来就像「改档失效 + 刷新客户端没用」。
/// </summary>
public static class ArchiveDbResolver
{
    /// <summary>存在才返回规范化后的完整路径；否则 null。</summary>
    public static string? Existing(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            var p = path.Trim().Trim('"');
            return File.Exists(p) ? Path.GetFullPath(p) : null;
        }
        catch { return null; }
    }

    public static bool SamePath(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        try
        {
            return string.Equals(Path.GetFullPath(a.Trim().Trim('"')), Path.GetFullPath(b.Trim().Trim('"')),
                StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>
    /// 解析本机工作台应读写的 db.json。
    /// <paramref name="runningProbe"/> 只是为了让单测注入「运行中的服务端」，省略时走真实进程探测。
    /// </summary>
    public static ArchiveDbResolution Resolve(
        AppConfig? cfg,
        string? overridePath = null,
        bool allowScan = false,
        int scanDepth = 3,
        Action<string>? log = null,
        Func<string?>? runningProbe = null)
    {
        var configured = Existing(cfg?.DbPath);
        var running = InWorkspace(cfg, Existing(runningProbe is null ? DbLocator.FromRunningServer(log) : runningProbe()));
        var manual = InWorkspace(cfg, Existing(overridePath));

        var resolved = Decide(configured, running, manual);
        if (resolved.Found) return resolved;

        if (!allowScan) return resolved;

        var scanned = cfg?.Root is { Length: > 0 } root
            ? Existing(DbLocator.Scan(root, scanDepth, Environment.TickCount64 + 15_000))
            : Existing(DbLocator.Probe(null, log, scanDepth, scanDrives: true));
        return scanned is null ? resolved : new ArchiveDbResolution(scanned, ArchiveDbSource.Scan, false, null);
    }

    static string? InWorkspace(AppConfig? cfg, string? path)
    {
        if (path is null || string.IsNullOrWhiteSpace(cfg?.Root)) return path;
        var relative = Path.GetRelativePath(Path.GetFullPath(cfg.Root), path);
        return SamePath(path, cfg.DbPath) || (!Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)) ? path : null;
    }

    /// <summary>纯优先级判定（不做文件检查）：运行中服务端 → 配置的服务端目录 → 手选/旧记录。</summary>
    internal static ArchiveDbResolution Decide(string? configuredDb, string? runningDb, string? manualDb)
    {
        string? path = null;
        var source = ArchiveDbSource.None;
        if (!string.IsNullOrWhiteSpace(runningDb)) { path = runningDb; source = ArchiveDbSource.RunningServer; }
        else if (!string.IsNullOrWhiteSpace(configuredDb)) { path = configuredDb; source = ArchiveDbSource.ServerDir; }
        else if (!string.IsNullOrWhiteSpace(manualDb)) { path = manualDb; source = ArchiveDbSource.Manual; }

        if (path is null) return new ArchiveDbResolution(null, ArchiveDbSource.None, false, null);

        var corrected = !string.IsNullOrWhiteSpace(manualDb) && !SamePath(path, manualDb);
        var note = corrected
            ? $"存档路径已纠正：原记录的 {manualDb} 不是当前服务端用的存档，已改用 {path}"
            : null;

        if (note is null && source == ArchiveDbSource.RunningServer &&
            !string.IsNullOrWhiteSpace(configuredDb) && !SamePath(runningDb, configuredDb))
        {
            note = $"运行中的服务端在 {Path.GetDirectoryName(runningDb)}，和配置的服务端目录不一致；已按运行中的实例定位存档";
        }

        return new ArchiveDbResolution(path, source, corrected, note);
    }

    /// <summary>
    /// 用户手动选 db.json 时调用：选中的不是当前服务端的存档就返回警告文字，否则 null。
    /// </summary>
    public static string? SelectionWarning(AppConfig? cfg, string selected)
    {
        var chosen = Existing(selected);
        if (chosen is null) return null;

        var expected = InWorkspace(cfg, Existing(DbLocator.FromRunningServer())) ?? Existing(cfg?.DbPath);
        if (expected is null || SamePath(expected, chosen)) return null;

        return $"这个 db.json 不在当前服务端目录下（服务端只用自己目录里的存档）：\r\n" +
               $"已选：{chosen}\r\n当前服务端：{expected}\r\n\r\n" +
               "选它的话 GM 改档不会进游戏、刷新客户端也不会有变化。确定仍要使用吗？";
    }
}
