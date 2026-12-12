using Laplacehub.Services;

namespace Laplacehub.Core;

/// <summary>服务端静态数据缓存（EpinelPS\cache）；加载失败时清掉让服务端重新下载。</summary>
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

    /// <summary>删除整个 cache 目录；返回删除的文件数/字节数。</summary>
    public static (int Files, long Bytes) Clear(AppConfig cfg)
    {
        var (files, bytes) = Measure(cfg);
        try
        {
            var dir = CacheDir(cfg);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
        catch (Exception ex)
        {
            LogService.Current?.Warn("清理服务端缓存失败：" + ex.Message);
        }
        return (files, bytes);
    }
}
