using Laplacehub.Services;

namespace Laplacehub.Core;

/// <summary>服务端静态数据缓存（EpinelPS\cache）；清理前先备份，云端不可达时可恢复。</summary>
public static class ServerCache
{
    public static string CacheDir(AppConfig cfg) => Path.Combine(cfg.ServerDir ?? "", "cache");

    public static (int Files, long Bytes) Measure(AppConfig cfg)
    {
        try
        {
            var dir = CacheDir(cfg);
            if (!Directory.Exists(dir)) return (0, 0);
            var files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories);
            return (files.Length, files.Sum(f => new FileInfo(f).Length));
        }
        catch { return (0, 0); }
    }

    /// <summary>把 cache 改名为 cache.bak-时间戳（不直接删）；返回统计与备份路径。</summary>
    public static (int Files, long Bytes, string? Backup) BackupAndClear(AppConfig cfg)
    {
        var (files, bytes) = Measure(cfg);
        var dir = CacheDir(cfg);
        if (!Directory.Exists(dir)) return (0, 0, null);

        var bak = dir + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
        try
        {
            Directory.Move(dir, bak);
            LogService.Current?.Info("服务端缓存已备份：" + bak, "server cache backed up");
            return (files, bytes, bak);
        }
        catch (Exception ex)
        {
            LogService.Current?.Warn("备份服务端缓存失败，改为删除：" + ex.Message);
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
            return (files, bytes, null);
        }
    }

    /// <summary>把最近一次 cache.bak-* 恢复回 cache；返回备份路径，没有则 null。</summary>
    public static string? RestoreLatest(AppConfig cfg)
    {
        var dir = CacheDir(cfg);
        var parent = Path.GetDirectoryName(dir);
        if (string.IsNullOrWhiteSpace(parent) || !Directory.Exists(parent)) return null;

        var bak = Directory.GetDirectories(parent, "cache.bak-*")
            .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        if (bak is null) return null;

        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.Move(bak, dir);
            LogService.Current?.Info("服务端缓存已从备份恢复：" + dir, "server cache restored");
            return bak;
        }
        catch (Exception ex)
        {
            LogService.Current?.Warn("恢复服务端缓存失败：" + ex.Message);
            return null;
        }
    }
}
