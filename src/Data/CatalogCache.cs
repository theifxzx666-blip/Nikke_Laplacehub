using System.Text.Json;
using Laplacehub.Core;
using Laplacehub.Services;

namespace Laplacehub.Data;

/// <summary>searchGameData 支持的数据类型（取自服务端 <c>AdminApiController.SearchGameData</c> 的 switch）。</summary>
public static class GameDataTypes
{
    public const int Character = 4;
    public const int Item = 5;
    public const int Frame = 6;
    public const int Bgm = 8;
    public const int LiveWallpaper = 10;
    public const int Costume = 12;
    public const int FavoriteItem = 43;
    public const int ProfileCardObject = 44;
    public const int UserTitle = 46;
    public const int Album = 48;

    /// <summary>GM 工具需要预载入的全部类型。</summary>
    public static readonly (int Type, string Title)[] All =
    [
        (Item, "道具"),
        (Character, "角色"),
        (Costume, "皮肤"),
        (FavoriteItem, "收藏品"),
        (UserTitle, "称号"),
        (Frame, "头像框"),
        (Bgm, "BGM"),
        (LiveWallpaper, "动态壁纸"),
        (ProfileCardObject, "名片"),
        (Album, "相册"),
    ];

    public static string TitleOf(int type) =>
        All.FirstOrDefault(x => x.Type == type).Title ?? $"类型 {type}";
}

/// <summary>
/// 游戏数据缓存（预载入）。
///
/// 首次登录后把 10 类数据拉到本地 JSON，后续启动直接读盘，不再请求
/// <c>searchGameData</c>。缓存按 baseUrl 哈希分目录，避免多个服务端串数据。
/// 过期时间可通过 <see cref="MaxAge"/> 调整。
/// </summary>
public sealed class CatalogCache
{
    private static readonly JsonSerializerOptions JsonOpt = new() { WriteIndented = false };

    private readonly NameDb _names;
    private readonly LogService _log;

    /// <summary>内存缓存：type → 已解析好的条目。</summary>
    private readonly Dictionary<int, List<CatalogItem>> _memory = [];

    /// <summary>内存缓存：type → 落盘时间。</summary>
    private readonly Dictionary<int, DateTime> _savedAt = [];

    public TimeSpan MaxAge { get; set; } = TimeSpan.FromDays(7);

    public CatalogCache(NameDb names, LogService log)
    {
        _names = names;
        _log = log;
    }

    private static string RootDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Laplacehub", "cache");

    private static string FilePath(string baseUrl, int type)
    {
        // 用 baseUrl 的稳定哈希做子目录名，避免特殊字符
        ulong h = 1469598103934665603UL;
        foreach (char c in baseUrl.TrimEnd('/').ToLowerInvariant())
            h = (h ^ c) * 1099511628211UL;

        return Path.Combine(RootDir, $"{(h & 0xFFFFFF):x6}", $"catalog_{type}.json");
    }

    /// <summary>磁盘上是否已有未过期的缓存。</summary>
    public bool HasFresh(string baseUrl, int type)
    {
        if (_memory.ContainsKey(type)) return true;
        string path = FilePath(baseUrl, type);
        return File.Exists(path) && DateTime.Now - File.GetLastWriteTime(path) < MaxAge;
    }

    /// <summary>取缓存里的条目数（不触发网络）。</summary>
    public int CachedCount(int type) => _memory.TryGetValue(type, out var list) ? list.Count : 0;

    /// <summary>取缓存落盘时间（不触发网络）。</summary>
    public DateTime? CachedAt(int type) => _savedAt.TryGetValue(type, out var t) ? t : null;

    /// <summary>
    /// 取某一类型的数据。优先内存 → 磁盘 → 网络。全部缓存命中时**不发请求**。
    /// </summary>
    public async Task<List<CatalogItem>> GetAsync(ApiClient api, int type, bool forceRefresh = false)
    {
        if (!forceRefresh && _memory.TryGetValue(type, out var hit))
            return hit;

        if (!forceRefresh)
        {
            var fromDisk = TryReadDisk(api.BaseUrl, type);
            if (fromDisk is not null)
            {
                _memory[type] = fromDisk;
                _savedAt[type] = File.GetLastWriteTime(FilePath(api.BaseUrl, type));
                return fromDisk;
            }
        }

        return await FetchAsync(api, type);
    }

    /// <summary>强制联网拉取并写盘。</summary>
    public async Task<List<CatalogItem>> FetchAsync(ApiClient api, int type)
    {
        var hits = await api.SearchAsync(type, "");
        var list = new List<CatalogItem>(hits.Count);
        foreach (var h in hits)
        {
            var (zh, en) = _names.Resolve(h.Name);
            list.Add(new CatalogItem(h.Id, zh, en, h.Name));
        }

        _memory[type] = list;
        _savedAt[type] = DateTime.Now;
        WriteDisk(api.BaseUrl, type, hits);
        _log.Success($"已载入{GameDataTypes.TitleOf(type)} {list.Count} 条");
        return list;
    }

    private List<CatalogItem>? TryReadDisk(string baseUrl, int type)
    {
        string path = FilePath(baseUrl, type);
        if (!File.Exists(path)) return null;

        try
        {
            if (DateTime.Now - File.GetLastWriteTime(path) >= MaxAge) return null;

            using var fs = File.OpenRead(path);
            var dto = JsonSerializer.Deserialize<List<HitDto>>(fs, JsonOpt);
            if (dto is null) return null;

            var list = new List<CatalogItem>(dto.Count);
            foreach (var d in dto)
            {
                var (zh, en) = _names.Resolve(d.N ?? "");
                list.Add(new CatalogItem(d.I, zh, en, d.N ?? ""));
            }
            return list;
        }
        catch (Exception ex)
        {
            _log.Warn($"读取缓存失败（{GameDataTypes.TitleOf(type)}）：{ex.Message}");
            return null;
        }
    }

    private void WriteDisk(string baseUrl, int type, List<SearchHit> hits)
    {
        try
        {
            string path = FilePath(baseUrl, type);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var dto = hits.Select(h => new HitDto { I = h.Id, N = h.Name }).ToList();
            File.WriteAllText(path, JsonSerializer.Serialize(dto, JsonOpt));
        }
        catch (Exception ex)
        {
            _log.Warn($"写入缓存失败（{GameDataTypes.TitleOf(type)}）：{ex.Message}");
        }
    }

    /// <summary>清空全部缓存（内存 + 磁盘）。</summary>
    public void ClearAll(string? baseUrl = null)
    {
        _memory.Clear();
        _savedAt.Clear();
        try
        {
            if (Directory.Exists(RootDir))
                Directory.Delete(RootDir, recursive: true);
        }
        catch (Exception ex)
        {
            _log.Warn("清空缓存失败：" + ex.Message);
        }
    }

    private sealed class HitDto
    {
        public int I { get; set; }
        public string? N { get; set; }
    }
}
