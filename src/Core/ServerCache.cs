using Laplacehub.Services;

namespace Laplacehub.Core;

/// <summary>
/// 服务端静态缓存的一次探测结果。
/// 以前页面只看「cache 目录在不在」——目录在但里面是空的（第一次启动被中断、
/// 缓存清了一半）同样算「在」，于是显示一切正常，进图才黑屏。
/// </summary>
public sealed record CacheState(
    string Dir,
    bool Exists,
    int Files,
    long Bytes,
    bool StaticPackReady,
    string? Note)
{
    /// <summary>就绪＝目录在、有文件、有体积；三条缺一都算没准备好。</summary>
    public bool Ready => Exists && Files > 0 && Bytes > 0;

    public string SizeText => Ready
        ? $"{Files} 个文件 / {Bytes / 1048576.0:0.0} MB"
        : Exists ? "空目录" : "不存在";
}

/// <summary>服务端静态数据缓存（EpinelPS\cache）；清理前先备份，云端不可达时可恢复。</summary>
public static class ServerCache
{
    /// <summary>探测结果缓存：递归数文件在大目录上要几百毫秒，页面刷新一次就数一次不值。</summary>
    static readonly TimedCache<CacheState> ProbeCache = new(TimeSpan.FromSeconds(30));

    public static string CacheDir(AppConfig cfg) => Path.Combine(cfg.ServerDir ?? "", "cache");

    /// <summary>缓存就绪判定（带 30 秒缓存）。</summary>
    public static CacheState Probe(AppConfig cfg, bool force = false)
    {
        var key = CacheDir(cfg);
        if (string.IsNullOrWhiteSpace(cfg.ServerDir)) return new CacheState("", false, 0, 0, false, "未配置服务端目录");
        if (!force && ProbeCache.TryGetFresh(key, out var hit) && hit is not null) return hit;

        var state = ProbeCore(cfg);
        ProbeCache.Put(key, state);
        return state;
    }

    static CacheState ProbeCore(AppConfig cfg)
    {
        var dir = CacheDir(cfg);
        if (!Directory.Exists(dir)) return new CacheState(dir, false, 0, 0, false, "首次启动会联网下载");

        int files = 0;
        long bytes = 0;
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                files++;
                try { bytes += new FileInfo(f).Length; } catch { /* ignore: 正在被服务端写的文件拿不到长度，跳过 */ }
            }
        }
        catch (Exception ex)
        {
            return new CacheState(dir, true, files, bytes, false, "统计缓存失败：" + ex.Message);
        }

        // 静态表是进图的前提：cache\prdenv\<版本>\staticdata\StaticData.pack
        bool pack;
        string? note = null;
        try { pack = VersionRepair.Probe(cfg).StaticOk; }
        catch { pack = false; }

        if (files == 0) note = "目录为空，首次启动会联网下载";
        else if (!pack) note = "缺 StaticData.pack：进图会黑屏，可点「恢复缓存备份」或更新";
        return new CacheState(dir, true, files, bytes, pack, note);
    }

    /// <summary>清理/恢复后必须让下一次探测重新数文件。</summary>
    public static void InvalidateProbe() => ProbeCache.Clear();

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
            InvalidateProbe();
            LogService.Current?.Info("服务端缓存已备份：" + bak, "server cache backed up");
            return (files, bytes, bak);
        }
        catch (Exception ex)
        {
            LogService.Current?.Warn("备份服务端缓存失败，改为删除：" + ex.Message);
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
            InvalidateProbe();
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
            InvalidateProbe();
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
