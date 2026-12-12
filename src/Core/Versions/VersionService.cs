using System.Diagnostics;
using System.Text.Json;

namespace Laplacehub.Core;

/// <summary>客户端版本读取结果，带「从哪读到的」。</summary>
public sealed record VersionedClient(string? Version, string Source, string? File, string? Error);

/// <summary>服务端版本读取结果：stamp / gameconfig / exe 三个来源分别记录，便于解释状态。</summary>
public sealed record VersionedServer(string? Version, string Source, string? GameVersion, string? ExeVersion, string? Error);

/// <summary>
/// 版本唯一入口。
///
/// 以前有两套客户端版本解析（WorkbenchProbe 三编码 / ClientManager 只 UTF-8），
/// 同一份 sail_version.dat 在两个页面能得出「153.6.10」和「未安装」两种结论；
/// 服务端又把 gameconfig.json 的 TargetVersion 当自己的版本用。
/// 这里统一：客户端只走多编码解析；服务端按 stamp → gameconfig → exe 的顺序取值并标注来源。
/// </summary>
public static class VersionService
{
    public const string SourceSailVersion = "sail_version";
    public const string SourceStamp = "stamp";
    public const string SourceGameConfig = "gameconfig";
    public const string SourceExe = "exe";
    public const string SourceNone = "none";

    // ---------------------------------------------------------------- 客户端

    public static VersionedClient ReadClient(AppConfig cfg) => ReadClientRoot(cfg.ClientRoot);

    public static VersionedClient ReadClientRoot(string? root)
    {
        if (string.IsNullOrWhiteSpace(root))
            return new VersionedClient(null, SourceNone, null, "未设置客户端目录");

        var file = Path.Combine(root, @"sail_files\sail_version.dat");
        var info = WorkbenchProbe.ReadClientVersion(file);
        return new VersionedClient(
            info.Version,
            info.Version is null ? SourceNone : SourceSailVersion,
            file,
            info.Version is null ? info.Error ?? "sail_version.dat 里没有版本号" : null);
    }

    // ---------------------------------------------------------------- 服务端

    public static VersionedServer ReadServer(AppConfig cfg)
    {
        var stamp = ReadStampVersion(cfg.ServerDir);
        var game = UpdateChecker.ReadTargetVersion(cfg.GameConfigPath);
        var exe = ReadExeVersion(cfg.ServerExePath);

        var (version, source) =
            !string.IsNullOrWhiteSpace(stamp) ? (stamp, SourceStamp) :
            !string.IsNullOrWhiteSpace(game) ? (game, SourceGameConfig) :
            !string.IsNullOrWhiteSpace(exe) ? (exe, SourceExe) :
            (null, SourceNone);

        return new VersionedServer(
            version, source, game, exe,
            version is null ? "读不到服务端版本（stamp / gameconfig / exe 都没有）" : null);
    }

    /// <summary>安装戳：<c>.laplacehub-server.json</c> 的 version（由工作台安装/接管时写入）。</summary>
    public static string? ReadStampVersion(string? serverDir)
    {
        if (string.IsNullOrWhiteSpace(serverDir)) return null;
        var file = Path.Combine(serverDir, ".laplacehub-server.json");
        if (!File.Exists(file)) return null;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            return doc.RootElement.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString()
                : null;
        }
        catch { return null; }
    }

    static string? ReadExeVersion(string? exe)
    {
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return null;
        try
        {
            var v = FileVersionInfo.GetVersionInfo(exe).FileVersion;
            return string.IsNullOrWhiteSpace(v) ? null : v;
        }
        catch { return null; }
    }

    // ---------------------------------------------------------------- 状态解释

    /// <summary>把「本机 / 目标」比较成人话，供 UI 与日志复用。</summary>
    public static string Describe(string? local, string? target)
    {
        if (string.IsNullOrWhiteSpace(local) && string.IsNullOrWhiteSpace(target)) return "版本未知";
        if (string.IsNullOrWhiteSpace(local)) return $"未安装（目标 {target}）";
        if (string.IsNullOrWhiteSpace(target)) return $"本机 {local}（目标未知）";

        var cmp = Compare(local, target);
        return cmp switch
        {
            < 0 => $"需更新：{local} → {target}",
            > 0 => $"本机较新：{local} > {target}",
            _ => $"已是最新：{local}"
        };
    }

    public static int Compare(string a, string b)
    {
        if (Version.TryParse(a, out var va) && Version.TryParse(b, out var vb)) return va.CompareTo(vb);
        return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
