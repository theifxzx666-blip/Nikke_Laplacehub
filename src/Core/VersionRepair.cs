using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Laplacehub.Core;

/// <summary>
/// 环境修复：从原「版本对齐」页里保留下来的两个真正有用的动作。
///
/// 它们解决的是「玩私服打不开 / 进图黑屏」的两个根因：
///   ① gameversion 的启动器版本被上游更新覆盖成别的号（pipeline 部署后会改回内置启动器版本，这里是事后修复）；
///   ② 客户端缓存里缺 <c>cache\prdenv\&lt;版本&gt;\staticdata\StaticData.pack</c>（更新会联网下载，这里是本地拷贝兜底）。
///
/// 页面上不再放六行只读表 —— 那些信息一半重复、一半看了也做不了什么。
/// </summary>
public static class VersionRepair
{
    public const string TargetLauncherVersion = "nikke_launcher_0.0.6.935";

    public sealed record Status(
        string WantedLauncher,
        string ActualLauncher,
        bool LauncherOk,
        string StaticPackPath,
        bool StaticOk,
        string? GameConfigError);

    public static Status Probe(AppConfig cfg)
    {
        var wanted = ReadLauncherVersionName(cfg.GameVersionPath) ?? TargetLauncherVersion;
        var actual = ReadFileVersion(cfg.PrivateLauncherPath) ?? "";

        var launcherOk = !string.IsNullOrWhiteSpace(actual) &&
                         (wanted.EndsWith(actual, StringComparison.OrdinalIgnoreCase) ||
                          wanted.Contains(actual, StringComparison.OrdinalIgnoreCase));

        var game = ReadGameConfig(cfg.GameConfigPath);
        var expectedDir = ExpectedPrdenv(game.StaticDataUrl);
        var packRel = PrdenvPackRel(game.StaticDataUrl);
        var packPath = expectedDir is null || packRel is null
            ? ""
            : Path.Combine(PrdenvRoot(cfg), expectedDir, packRel);
        var staticOk = packPath.Length > 0 && File.Exists(packPath) && new FileInfo(packPath).Length > 0;

        return new Status(wanted, actual, launcherOk, packPath, staticOk, game.Error);
    }

    /// <summary>把 gameversion 里的启动器版本改回 0.0.6.935（改前自动备份 .bak-时间戳）。</summary>
    public static (bool Ok, string Message) FixLauncher(AppConfig cfg)
    {
        var path = cfg.GameVersionPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return (false, "找不到 gameversion.json：" + (path ?? "(未配置)"));

        try
        {
            WriteLauncherVersion(path, TargetLauncherVersion);
            return (true, "已把启动器版本改回 " + TargetLauncherVersion);
        }
        catch (Exception ex)
        {
            return (false, "改写失败：" + ex.Message);
        }
    }

    /// <summary>缺静态表时，从服务端 wwwroot / 安装目录找一份拷过去。找不到源就如实说。</summary>
    public static (bool Ok, string Message) EnsureStaticPack(AppConfig cfg)
    {
        var game = ReadGameConfig(cfg.GameConfigPath);
        var expectedDir = ExpectedPrdenv(game.StaticDataUrl);
        var packRel = PrdenvPackRel(game.StaticDataUrl);
        if (expectedDir is null || packRel is null)
            return (false, "gameconfig 的 StaticDataMpk.Url 里没有 prdenv 段，无法判断目标位置");

        var target = Path.Combine(PrdenvRoot(cfg), expectedDir, packRel);
        if (File.Exists(target) && new FileInfo(target).Length > 0)
            return (true, "静态表已存在，无需补：" + target);

        var source = FindStaticPack(cfg);
        if (source is null)
            return (false, "本地找不到 StaticData.pack（服务端 wwwroot / 私服根目录都翻了），需要联网更新一次服务端");

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, true);
            return (true, $"已从 {Path.GetFileName(Path.GetDirectoryName(source))} 拷贝 StaticData.pack → {target}");
        }
        catch (Exception ex)
        {
            return (false, "拷贝失败：" + ex.Message);
        }
    }

    // ───────────── 解析辅助（从原版本对齐页搬过来，逻辑未改） ─────────────

    public static string? ExpectedPrdenv(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var idx = url.IndexOf("/prdenv/", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;
        var rest = url[(idx + 8)..];
        var slash = rest.IndexOf('/');
        return slash < 0 ? rest : rest[..slash];
    }

    public static string? PrdenvPackRel(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var idx = url.IndexOf("/prdenv/", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;
        var rest = url[(idx + 8)..];
        var slash = rest.IndexOf('/');
        if (slash < 0 || slash + 1 >= rest.Length) return null;
        return rest[(slash + 1)..].Replace('/', '\\');
    }

    public static string PrdenvRoot(AppConfig cfg)
    {
        if (cfg.PrivateRoot is not null &&
            Directory.Exists(Path.Combine(cfg.PrivateRoot, "cache", "prdenv")))
            return Path.Combine(cfg.PrivateRoot, "cache", "prdenv");
        if (cfg.ServerDir is not null &&
            Directory.Exists(Path.Combine(cfg.ServerDir, "cache", "prdenv")))
            return Path.Combine(cfg.ServerDir, "cache", "prdenv");
        return cfg.PrivateRoot is null
            ? Path.Combine(cfg.ServerDir ?? ".", "cache", "prdenv")
            : Path.Combine(cfg.PrivateRoot, "cache", "prdenv");
    }

    static string? FindStaticPack(AppConfig cfg)
    {
        var candidates = new List<string>();
        if (cfg.ServerDir is not null)
        {
            candidates.Add(Path.Combine(cfg.ServerDir, "wwwroot", "StaticData.pack"));
            candidates.Add(Path.Combine(cfg.ServerDir, "wwwroot", "staticdata", "StaticData.pack"));
            candidates.Add(Path.Combine(cfg.ServerDir, "StaticData.pack"));
        }
        if (cfg.PrivateRoot is not null) candidates.Add(Path.Combine(cfg.PrivateRoot, "StaticData.pack"));
        return candidates.FirstOrDefault(File.Exists);
    }

    static string? ReadFileVersion(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try { return FileVersionInfo.GetVersionInfo(path).FileVersion; }
        catch { return null; }
    }

    public sealed record GameConfig(string? TargetVersion, string? StaticDataUrl, string? Error);

    static GameConfig ReadGameConfig(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return new(null, null, "找不到 gameconfig.json");
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            var target = root.TryGetProperty("TargetVersion", out var tv) ? tv.GetString() : null;
            string? url = null;
            if (root.TryGetProperty("StaticDataMpk", out var sm) && sm.ValueKind == JsonValueKind.Object &&
                sm.TryGetProperty("Url", out var su)) url = su.GetString();
            return new(target, url, null);
        }
        catch (Exception ex)
        {
            return new(null, null, "解析 gameconfig 失败：" + ex.Message);
        }
    }

    static string? ReadLauncherVersionName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.TryGetProperty("launcher_version_info", out var info) &&
                info.ValueKind == JsonValueKind.Object &&
                info.TryGetProperty("version_name", out var v)) return v.GetString();
            return null;
        }
        catch { return null; }
    }

    static void WriteLauncherVersion(string path, string version)
    {
        var text = File.ReadAllText(path);
        var node = JsonNode.Parse(text) as JsonObject ?? throw new InvalidOperationException("gameversion.json 根节点不是对象");
        if (node["launcher_version_info"] is not JsonObject info)
            throw new InvalidOperationException("gameversion.json 缺少 launcher_version_info");

        var backup = path + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
        File.Copy(path, backup, true);
        info["version_name"] = version;
        File.WriteAllText(path, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }
}
