using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;

namespace Laplacehub.Core;

/// <summary>一条可下载的镜像通道（主 URL / manifest mirrors / 配置前缀模板）。</summary>
public sealed record SelfUpdateChannel(string Name, string Url);

/// <summary>一次 2 秒探测的结果。</summary>
public sealed record SelfUpdateProbe(string Name, string Url, double BytesPerSecond, bool Ok);

/// <summary>
/// 自更新镜像：候选 URL 构建 + 2 秒 Range 探测。
/// 只负责网络测速，不负责下载/替换；updater 分支不引用这里。
/// </summary>
public static class SelfUpdateMirrors
{
    const long ProbeBytes = 1024 * 1024;
    static readonly TimeSpan ProbeWindow = TimeSpan.FromSeconds(2);

    public static string NameFor(string url)
    {
        try
        {
            if (url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return "本地文件";
            var uri = new Uri(url);
            var host = uri.Host.ToLowerInvariant();
            return host switch
            {
                "github.com" => "github 直连",
                "ghfast.top" => "ghfast",
                "gh-proxy.com" => "gh-proxy",
                "ghproxy.net" => "ghproxy",
                "gitee.com" => "gitee 直连",
                "raw.giteeusercontent.com" => "gitee 直连",
                _ => host
            };
        }
        catch
        {
            return "通道";
        }
    }

    public static List<SelfUpdateChannel> Build(SelfUpdateAsset asset, AppConfig? cfg)
    {
        var list = new List<SelfUpdateChannel>();

        void Add(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            url = url.Trim();
            if (list.Any(c => string.Equals(c.Url, url, StringComparison.OrdinalIgnoreCase))) return;
            list.Add(new SelfUpdateChannel(NameFor(url), url));
        }

        Add(asset.Url);
        foreach (var mirror in asset.Mirrors ?? new List<string>()) Add(mirror);

        var primary = asset.Url;
        if (!string.IsNullOrWhiteSpace(primary) &&
            !primary.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var template in cfg?.SelfUpdateMirrorTemplates ?? Array.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(template)) continue;
                var t = template.Trim();
                var url = t.Contains("{url}", StringComparison.OrdinalIgnoreCase)
                    ? t.Replace("{url}", primary, StringComparison.OrdinalIgnoreCase)
                    : t.TrimEnd('/') + "/" + primary;
                Add(url);
            }
        }

        return list;
    }

    /// <summary>并发 2 秒 Range 探测；每个候选都打一行实测速度。</summary>
    public static async Task<List<SelfUpdateProbe>> ProbeAsync(
        IReadOnlyList<SelfUpdateChannel> channels,
        Action<LauncherLogLevel, string, string, string>? log,
        CancellationToken ct)
    {
        using var http = new HttpClient(NetProxy.Handler()) { Timeout = TimeSpan.FromSeconds(6) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Laplacehub-SelfUpdate/1.18");
        var tasks = channels.Select(c => ProbeOneAsync(http, c, log, ct)).ToArray();
        return (await Task.WhenAll(tasks).ConfigureAwait(false)).ToList();
    }

    static async Task<SelfUpdateProbe> ProbeOneAsync(
        HttpClient http, SelfUpdateChannel channel,
        Action<LauncherLogLevel, string, string, string>? log,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        long bytes = 0;
        var ok = false;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(ProbeWindow);
            using var req = new HttpRequestMessage(HttpMethod.Get, channel.Url);
            req.Headers.Range = new RangeHeaderValue(0, ProbeBytes - 1);
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token)
                .ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
            {
                await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
                var buffer = new byte[81920];
                while (bytes < ProbeBytes)
                {
                    var read = await stream.ReadAsync(buffer, cts.Token).ConfigureAwait(false);
                    if (read <= 0) break;
                    bytes += read;
                    if (sw.Elapsed >= ProbeWindow) break;
                }
                ok = bytes > 0;
            }
        }
        catch
        {
            // 探测失败按 0 计，不阻断后续候选
        }

        var seconds = Math.Max(0.05, sw.Elapsed.TotalSeconds);
        var bps = bytes / seconds;
        log?.Invoke(LauncherLogLevel.Normal, "UPD-7000", "..",
            $"通道 {channel.Name} 实测 {bps / 1024:0} KB/s");
        return new SelfUpdateProbe(channel.Name, channel.Url, bps, ok);
    }
}
