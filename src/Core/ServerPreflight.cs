using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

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

    /// <summary>打开 Kestrel 的请求行日志时用的分类名。</summary>
    public const string RequestLogCategory = "Microsoft.AspNetCore.Hosting.Diagnostics";

    /// <summary>
    /// 服务端包里 appsettings.json 把 <c>Microsoft.AspNetCore</c> 压到了 Warning，
    /// 顺带把 Kestrel 的「Request starting / Request finished」也压掉了。
    ///
    /// <b>实测提醒（2026-12-13，v1.40.11 上线后）：EpinelPS 0.152 的文件日志由它自己的
    /// <c>EpinelPS.Utils.Logging</c> 写，Kestrel 的请求行根本不进这个文件 —— 改 appsettings 只对
    /// 控制台/stdout 那一侧可能有效，<c>logs\app-*.log</c> 里仍然搜不到 Request starting。</b>
    /// 所以别再把它当成「接口级可见性」的保证：真正能看的判据是服务端自己打的
    /// <c>POST /v1/&lt;接口&gt;: 200</c> 与 <c>Game is requesting …</c>，以及客户端 Player.log。
    /// 这里保留写入（对未来的 build / 控制台捕获仍可能有用），但不承诺效果。
    ///
    /// 幂等：已经是 Information 就什么都不写。
    /// </summary>
    public static string EnsureRequestLog(string? serverDir)
    {
        if (string.IsNullOrWhiteSpace(serverDir) || !Directory.Exists(serverDir))
            return "服务端目录不存在，跳过";

        var path = Path.Combine(serverDir, "appsettings.json");
        if (!File.Exists(path)) return "没有 appsettings.json，跳过";

        try
        {
            var root = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? [];
            var logging = root["Logging"] as JsonObject;
            if (logging is null) { logging = []; root["Logging"] = logging; }
            var levels = logging["LogLevel"] as JsonObject;
            if (levels is null) { levels = []; logging["LogLevel"] = levels; }

            if (levels[RequestLogCategory] is JsonValue v &&
                string.Equals(v.ToString(), "Information", StringComparison.OrdinalIgnoreCase))
                return "请求日志已开启";

            levels[RequestLogCategory] = "Information";

            var text = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            // 保 LF/CRLF 无关：appsettings 只给 .NET 读，统一 LF 即可。
            File.WriteAllText(path, text + "\n", new UTF8Encoding(false));
            return "已开启请求行日志（" + RequestLogCategory + " = Information）";
        }
        catch (Exception ex)
        {
            // 不能因为日志配置把服务端启动挡住。
            return "请求日志开启失败（不影响启动）：" + ex.Message;
        }
    }

    /// <summary>诊断包里报告这一项的实际状态：客户端到底打了哪个接口，全靠它。</summary>
    /// <summary>
    /// 诊断包里报告这一项的实际状态。<b>只报告配置值</b>，别加说明文字 ——
    /// 这段是给机器读的（测试也比对原文），「改了 appsettings 也不一定有 Request starting」
    /// 这件事写在 README.txt 的 hints 里。
    /// </summary>
    public static string RequestLogState(string? serverDir)
    {
        if (string.IsNullOrWhiteSpace(serverDir)) return "服务端目录未设置";

        var path = Path.Combine(serverDir, "appsettings.json");
        if (!File.Exists(path)) return "缺少 appsettings.json";

        try
        {
            var root = JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
            var level = root?["Logging"]?["LogLevel"]?[RequestLogCategory]?.ToString()
                        ?? root?["Logging"]?["LogLevel"]?["Microsoft.AspNetCore"]?.ToString();
            return level is null
                ? "未配置（Kestrel 请求行默认 Information，但没有显式放开时以 Microsoft.AspNetCore 为准）"
                : level;
        }
        catch (Exception ex)
        {
            return "读取失败：" + ex.Message;
        }
    }
}
