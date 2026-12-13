using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Laplacehub.Core;

/// <summary>一次更新检查的结果。</summary>
public sealed record UpdateCheckResult(
    string? CurrentVersion,
    string UpstreamVersion,
    string CommitTitle,
    DateTimeOffset? CommitDate,
    string CommitSha,
    bool HasUpdate)
{
    public string CommitDateText => CommitDate is null
        ? "未知"
        : CommitDate.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm");

    public string CommitShortSha => CommitSha.Length > 7 ? CommitSha[..7] : CommitSha;
}

public sealed class UpdateCheckException : Exception
{
    public string Code { get; }

    public UpdateCheckException(string code, string message) : base(message) => Code = code;
}

/// <summary>
/// GitHub 更新检查：最新提交 + main 分支的 gameconfig.json。
/// 只读网络，不写任何游戏文件。
/// </summary>
public static class UpdateChecker
{
    public const string CommitsUrl = "https://api.github.com/repos/EpinelPS/EpinelPS/commits?per_page=1";
    public const string GameConfigUrl = "https://raw.githubusercontent.com/EpinelPS/EpinelPS/main/EpinelPS/gameconfig.json";
    public const string GameConfigApiUrl = "https://api.github.com/repos/EpinelPS/EpinelPS/contents/EpinelPS/gameconfig.json?ref=main";

    // 出口走 NetProxy（UP-02）：国内直连 api.github.com / raw.githubusercontent.com 常年超时，
    // 用户开了代理软件却检查不到更新，就是因为这里原来是一台裸 HttpClient。
    static readonly HttpClient Http = new(NetProxy.Handler()) { Timeout = TimeSpan.FromSeconds(25) };

    static readonly JsonDocumentOptions JsonOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    /// <summary>
    /// 被 GitHub 限流后的静默期。匿名 api.github.com 按<b>出口 IP</b> 计 60 次/小时，
    /// 共享代理出口会一次打满；而调用方（VersionWatch / 版更页）失败后还会再试一次，
    /// 等于自己把额度烧得更快 —— 12-13 那台机器三分钟内连撞 5 次 403。
    /// 冷却期内直接抛 UPD-0003，不再发请求。
    /// </summary>
    static DateTimeOffset _coolDownUntil;
    static string? _coolDownReason;

    /// <summary>当前是否处于限流冷却期（界面据此显示「上游暂缓」而不是「检查失败」）。</summary>
    public static bool InCooldown => DateTimeOffset.UtcNow < _coolDownUntil;

    static UpdateChecker()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("NikkeWorkbench/1.14");
        // raw.githubusercontent.com 在部分网络/提权进程下会因 ALPN h2 被中间设备 reset；
        // 固定 HTTP/1.1 更稳。
        Http.DefaultRequestVersion = HttpVersion.Version11;
        Http.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
    }

    /// <summary>读本地 gameconfig.json 的 TargetVersion；读不到返回 null。</summary>
    public static string? ReadTargetVersion(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path), JsonOptions);
            return doc.RootElement.TryGetProperty("TargetVersion", out var v)
                ? v.GetString()
                : null;
        }
        catch
        {
            return null;
        }
    }

    public static async Task<UpdateCheckResult> CheckAsync(AppConfig cfg, CancellationToken ct = default)
    {
        if (ConfigStore.Load()?.OfflineMode == true)
            throw new UpdateCheckException("UPD-OFFLINE", "离线模式已开启，跳过检查");

        if (InCooldown)
            throw new UpdateCheckException("UPD-0003",
                $"{_coolDownReason}，{_coolDownUntil.ToLocalTime():HH:mm} 后自动重试");

        var current = ReadTargetVersion(cfg.GameConfigPath);

        // 1) 最新提交
        string title;
        DateTimeOffset? date = null;
        string sha;

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, CommitsUrl);
            req.Headers.Accept.ParseAdd("application/vnd.github+json");

            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);

            if (!resp.IsSuccessStatusCode)
            {
                var code = (int)resp.StatusCode;
                if (code == 403 && body.Contains("rate limit", StringComparison.OrdinalIgnoreCase))
                {
                    _coolDownUntil = DateTimeOffset.UtcNow.AddMinutes(10);
                    _coolDownReason = "GitHub 匿名接口限流（403）";
                    throw new UpdateCheckException("UPD-0003",
                        $"{_coolDownReason}：{Shorten(body)}");
                }

                throw new UpdateCheckException("UPD-0001",
                    $"GitHub 提交接口返回 {code}：{Shorten(body)}");
            }

            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
                throw new UpdateCheckException("UPD-0001", "GitHub 提交接口返回空列表");

            var first = doc.RootElement[0];
            sha = first.TryGetProperty("sha", out var s) ? s.GetString() ?? "" : "";

            var commit = first.GetProperty("commit");
            var message = commit.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
            title = message.Replace("\r", "").Split('\n')[0].Trim();
            if (title.Length == 0) title = "(无提交标题)";

            string? dateText = null;
            if (commit.TryGetProperty("author", out var author) &&
                author.TryGetProperty("date", out var ad))
                dateText = ad.GetString();
            if (dateText is null && commit.TryGetProperty("committer", out var committer) &&
                committer.TryGetProperty("date", out var cd))
                dateText = cd.GetString();

            if (dateText is not null &&
                DateTimeOffset.TryParse(dateText, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var parsed))
                date = parsed;
        }
        catch (UpdateCheckException) { throw; }
        catch (Exception ex)
        {
            throw new UpdateCheckException("UPD-0001", "查 GitHub 提交失败：" + Describe(ex));
        }

        // 2) main 分支的 gameconfig.json
        string upstream;
        try
        {
            var body = await FetchUpstreamConfigAsync(ct);

            using var doc = JsonDocument.Parse(body, JsonOptions);
            if (!doc.RootElement.TryGetProperty("TargetVersion", out var v) ||
                string.IsNullOrWhiteSpace(v.GetString()))
                throw new UpdateCheckException("UPD-0001", "上游 gameconfig.json 里没有 TargetVersion");

            upstream = v.GetString()!.Trim();
        }
        catch (UpdateCheckException) { throw; }
        catch (Exception ex)
        {
            throw new UpdateCheckException("UPD-0001", "读上游版本失败：" + Describe(ex));
        }

        var hasUpdate = IsNewer(upstream, current);
        _coolDownUntil = default;   // 这轮通了就解除冷却
        return new UpdateCheckResult(current, upstream, title, date, sha, hasUpdate);
    }

    /// <summary>
    /// 先走 raw.githubusercontent.com；部分网络/提权进程会被中间设备 reset，
    /// 这时退到 contents API（同一份文件，base64），避免检查直接失败。
    /// </summary>
    static async Task<string> FetchUpstreamConfigAsync(CancellationToken ct)
    {
        Exception? rawError = null;

        try
        {
            // 带个时间戳绕开 raw 的 CDN 缓存（同一个资源，不影响内容）
            var url = GameConfigUrl + "?t=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            using var resp = await Http.GetAsync(url, ct);
            if (resp.IsSuccessStatusCode)
                return await resp.Content.ReadAsStringAsync(ct);

            rawError = new Exception($"raw 返回 {(int)resp.StatusCode}");
        }
        catch (Exception ex)
        {
            rawError = ex;
        }

        using var req = new HttpRequestMessage(HttpMethod.Get, GameConfigApiUrl);
        req.Headers.Accept.ParseAdd("application/vnd.github+json");

        using var apiResp = await Http.SendAsync(req, ct);
        var apiBody = await apiResp.Content.ReadAsStringAsync(ct);

        if (!apiResp.IsSuccessStatusCode)
        {
            // raw 也可能被中间设备挡掉，这里是最后一条路：同样按住限流冷却，别反复撞。
            if ((int)apiResp.StatusCode == 403)
            {
                _coolDownUntil = DateTimeOffset.UtcNow.AddMinutes(10);
                _coolDownReason = "GitHub 匿名接口限流（403）";
            }

            throw new UpdateCheckException("UPD-0001",
                $"上游 gameconfig 读取失败（raw：{Describe(rawError)}；API {(int)apiResp.StatusCode}）");
        }

        using var doc = JsonDocument.Parse(apiBody);
        if (!doc.RootElement.TryGetProperty("content", out var content) ||
            content.GetString() is null)
            throw new UpdateCheckException("UPD-0001", "contents API 返回里没有 content");

        var base64 = content.GetString()!.Replace("\n", "").Replace("\r", "");
        try
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(base64));
        }
        catch (Exception ex)
        {
            throw new UpdateCheckException("UPD-0001", "contents API base64 解码失败：" + ex.Message);
        }
    }

    static string Describe(Exception? ex)
    {
        if (ex is null) return "(无)";

        var sb = new StringBuilder(ex.Message);
        for (var inner = ex.InnerException; inner is not null; inner = inner.InnerException)
            sb.Append(" | ").Append(inner.Message);

        return sb.ToString();
    }

    /// <summary>upstream 是否比 current 新。current 缺失时视为有更新。</summary>
    public static bool IsNewer(string? upstream, string? current)
    {
        if (string.IsNullOrWhiteSpace(upstream)) return false;
        if (string.IsNullOrWhiteSpace(current)) return true;

        var a = ExtractVersion(upstream);
        var b = ExtractVersion(current);
        if (a is not null && b is not null) return a > b;

        return !string.Equals(upstream.Trim(), current.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    public static bool VersionsEqual(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;

        var va = ExtractVersion(a);
        var vb = ExtractVersion(b);
        if (va is not null && vb is not null) return va == vb;

        return string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    static Version? ExtractVersion(string s)
    {
        var m = Regex.Match(s, @"\d+(?:\.\d+){1,3}");
        return m.Success && Version.TryParse(m.Value, out var v) ? v : null;
    }

    static string Shorten(string s)
    {
        s = s.Replace("\r", "").Replace("\n", " ").Trim();
        return s.Length <= 180 ? s : s[..180] + "…";
    }
}
