using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Laplacehub.Core;

/// <summary>客户端版本文件读出来的结果。</summary>
public sealed record ClientVersionInfo(string? Version, string? Token, string? File, string? Error);

/// <summary>启动器版本与服务端 gameversion.json 的一致性检查结果。</summary>
public sealed record LauncherVersionInfo(
    string? LauncherVersion,
    string? ServerVersionName,
    string? ServerVersionId,
    string? LauncherPath,
    string? GameVersionFile,
    string? Error)
{
    /// <summary>两边都读到了才算能比。读不到不当成「不一致」，免得误报黄点。</summary>
    public bool Comparable => !string.IsNullOrWhiteSpace(LauncherVersion)
                               && (!string.IsNullOrWhiteSpace(ServerVersionName)
                                   || !string.IsNullOrWhiteSpace(ServerVersionId));

    public bool Matched =>
        Comparable &&
        (Contains(ServerVersionName, LauncherVersion) ||
         string.Equals(ServerVersionId, LauncherVersion, StringComparison.OrdinalIgnoreCase));

    public bool Mismatched => Comparable && !Matched;

    static bool Contains(string? haystack, string? needle) =>
        !string.IsNullOrWhiteSpace(haystack) && !string.IsNullOrWhiteSpace(needle)
        && haystack.Contains(needle, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// 工作台顶部的两个版本读数。都只读文件，不改游戏目录里的任何东西。
/// </summary>
public static class WorkbenchProbe
{
    static readonly Regex VersionToken =
        new(@"NIKKE\.PC_Offcial_GL_[0-9A-Za-z._-]+", RegexOptions.Compiled);

    /// <summary>
    /// 从 sail_version.dat 里抠客户端版本。文件是 protobuf，版本号可能以
    /// ASCII、UTF-8 或 UTF-16LE 出现，三种都试；UTF-16 还要试奇偶两个起始偏移。
    /// </summary>
    public static ClientVersionInfo ReadClientVersion(AppConfig cfg) =>
        ReadClientVersion(cfg.SailVersionPath);

    /// <summary>从指定 sail_version.dat 读版本；官服客户端同步时也用它。</summary>
    public static ClientVersionInfo ReadClientVersion(string? file)
    {
        if (string.IsNullOrWhiteSpace(file) || !File.Exists(file))
            return new ClientVersionInfo(null, null, file, "没有 sail_version.dat");

        try
        {
            var bytes = File.ReadAllBytes(file);

            var candidates = new List<string>
            {
                Encoding.UTF8.GetString(bytes),
                Encoding.ASCII.GetString(bytes)
            };

            if (bytes.Length >= 2)
            {
                candidates.Add(Encoding.Unicode.GetString(bytes, 0, bytes.Length & ~1));
                if (bytes.Length > 2)
                    candidates.Add(Encoding.Unicode.GetString(bytes, 1, (bytes.Length - 1) & ~1));
            }

            foreach (var text in candidates)
            {
                var m = VersionToken.Match(text);
                if (!m.Success) continue;

                const string prefix = "NIKKE.PC_Offcial_GL_";
                var token = m.Value;
                var version = token.Length > prefix.Length ? token[prefix.Length..] : token;
                return new ClientVersionInfo(version, token, file, null);
            }

            return new ClientVersionInfo(null, null, file, "文件里没找到版本号");
        }
        catch (Exception ex)
        {
            return new ClientVersionInfo(null, null, file, ex.Message);
        }
    }

    /// <summary>读启动器 exe 的文件版本 + 服务端 gameversion.json 里的启动器版本。</summary>
    public static LauncherVersionInfo CheckLauncher(AppConfig cfg)
    {
        var launcher = LauncherFinder.Resolve(cfg);
        var gameVersion = cfg.GameVersionPath;

        string? launcherVersion = null;
        string? error = null;

        if (launcher is null)
        {
            error = "没找到私服启动器";
        }
        else
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(launcher);
                launcherVersion = !string.IsNullOrWhiteSpace(info.FileVersion)
                    ? info.FileVersion.Trim()
                    : info.ProductVersion?.Trim();
            }
            catch (Exception ex) { error = "读启动器版本失败：" + ex.Message; }
        }

        string? serverName = null;
        string? serverId = null;

        if (string.IsNullOrWhiteSpace(gameVersion) || !File.Exists(gameVersion))
            error ??= "没有 gameversion.json";
        else
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(gameVersion));
                if (doc.RootElement.TryGetProperty("launcher_version_info", out var lv)
                    && lv.ValueKind == JsonValueKind.Object)
                {
                    if (lv.TryGetProperty("version_name", out var n) && n.ValueKind == JsonValueKind.String)
                        serverName = n.GetString();
                    if (lv.TryGetProperty("version_id", out var id) && id.ValueKind == JsonValueKind.String)
                        serverId = id.GetString();
                }

                if (serverName is null && serverId is null)
                    error ??= "gameversion.json 里没有 launcher_version_info";
            }
            catch (Exception ex) { error ??= "读 gameversion.json 失败：" + ex.Message; }
        }

        return new LauncherVersionInfo(launcherVersion, serverName, serverId, launcher, gameVersion, error);
    }
}
