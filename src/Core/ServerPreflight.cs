using System.Text.Json;

namespace Laplacehub.Core;

/// <summary>
/// EpinelPS 启动前必需文件（B16）。缺 gamecommon.json 时 EpinelPS 0.152 会直接退出，
/// 缺 sodium.dll / log4net.config 会在运行期才炸，所以统一在启动前拦下来。
/// </summary>
public static class ServerPreflight
{
    public static readonly string[] RequiredFiles =
    {
        "EpinelPS.exe",
        "gameconfig.json",
        "gamecommon.json",
        "appsettings.json",
        "log4net.config",
        "sodium.dll"
    };

    /// <summary>返回缺失的文件名（按 RequiredFiles 顺序）；目录不存在则全部缺失。</summary>
    public static IReadOnlyList<string> Missing(string? serverDir)
    {
        if (string.IsNullOrWhiteSpace(serverDir) || !Directory.Exists(serverDir))
            return RequiredFiles;

        return RequiredFiles
            .Where(f => !File.Exists(Path.Combine(serverDir, f)))
            .ToArray();
    }

    /// <summary>gamecommon.json 必须是含 SmallNumber 的 JSON；返回错误文案，合法则为 null。</summary>
    public static string? ValidateGameCommon(string path)
    {
        try
        {
            if (!File.Exists(path)) return "文件不存在";
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (!doc.RootElement.TryGetProperty("SmallNumber", out var v) ||
                v.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(v.GetString()))
                return "缺少 SmallNumber 字段（不是 EpinelPS 的 gamecommon.json）";
            return null;
        }
        catch (Exception ex)
        {
            return "不是合法 JSON：" + ex.Message;
        }
    }

    /// <summary>给用户看的修复指引（用于弹窗/日志）。</summary>
    public static string Guidance(string serverDir) =>
        $"服务端目录：{serverDir}\r\n" +
        "处理办法（任选其一）：\r\n" +
        "  1. 版更管理 → EpinelPS 服务端 → 导入服务端文件…（选 gamecommon.json 等）；\r\n" +
        "  2. 版更管理 → EpinelPS 服务端 → 重新安装（新包已包含这些文件，db.json 会保留）；\r\n" +
        "  3. 从旧的能正常跑的 EpinelPS 目录复制 gamecommon.json 过来。";
}
