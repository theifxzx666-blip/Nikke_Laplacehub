using System.Diagnostics;
using System.Net.Http;
using System.Net.Sockets;

namespace Laplacehub.Core;

/// <summary>一条网络通道的实测结论。<c>Detail</c> 是给用户看的（超时 / 连接被重置 / 200）。</summary>
public sealed record NetChannel(string Name, bool Ok, string Detail, long ElapsedMs);

/// <summary>
/// 更新检查失败时的分通道诊断（UP-02）。
///
/// 需求原话：「更新检查失败时显示『直连超时 / 镜像 1 失败 / 镜像 2 失败』的分通道结论 + 一条建议，
/// 不再只给一句『每次都错误』」。所以这里只做两件事：**每条通道单独测**、**给一句能执行的话**。
/// 诊断只在失败时跑（成功路径零成本），全部并行、单条 6 秒封顶——最长 6 秒出结论。
/// </summary>
public static class NetDiagnostics
{
    static readonly TimeSpan PerChannelTimeout = TimeSpan.FromSeconds(6);

    /// <summary>被诊断的通道。直连 GitHub 两组、本机代理一组、国内镜像两组。</summary>
    static readonly (string Name, string Url)[] DirectTargets =
    [
        ("直连 github.com", "https://github.com/"),
        ("直连 api.github.com", "https://api.github.com/rate_limit"),
        ("镜像 ghfast", "https://ghfast.top/"),
        ("镜像 gh-proxy", "https://gh-proxy.com/")
    ];

    /// <summary>并行探测所有通道；不抛异常，失败也返回一条带原因的结果。</summary>
    public static async Task<IReadOnlyList<NetChannel>> ProbeAsync(CancellationToken ct)
    {
        using var direct = new HttpClient(NetProxy.DirectHandler()) { Timeout = PerChannelTimeout };
        direct.DefaultRequestHeaders.UserAgent.ParseAdd("Laplacehub-Diag/1.0");

        // hero 通道：本机代理若能解析出来，单独测一条「经代理访问 api.github.com」——
        // 这正是 Velopack 检查要走的出口，通不通直接回答「开了代理能不能好」。
        var (proxy, source) = NetProxy.Current();
        var proxied = proxy is null ? null : new HttpClient(NetProxy.Handler()) { Timeout = PerChannelTimeout };
        if (proxied is not null) proxied.DefaultRequestHeaders.UserAgent.ParseAdd("Laplacehub-Diag/1.0");

        try
        {
            var tasks = new List<Task<NetChannel>>();
            foreach (var (name, url) in DirectTargets) tasks.Add(ProbeOneAsync(direct, name, url, ct));

            if (proxied is not null && proxy is not null)
            {
                tasks.Insert(2, ProbeOneAsync(proxied, $"代理 {proxy.Host}:{proxy.Port}（{source}）",
                    "https://api.github.com/rate_limit", ct));
            }

            await Task.WhenAll(tasks).ConfigureAwait(false);
            return tasks.Select(t => t.Result).ToList();
        }
        finally
        {
            proxied?.Dispose();
        }
    }

    static async Task<NetChannel> ProbeOneAsync(HttpClient http, string name, string url, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(PerChannelTimeout);
            using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token)
                .ConfigureAwait(false);
            sw.Stop();
            // 能拿到状态码就算「通」：403/404 是对方在正常应答，不是网络问题。
            return new NetChannel(name, true, $"{(int)resp.StatusCode}（{sw.Elapsed.TotalSeconds:0.0}s）",
                (long)sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new NetChannel(name, false, Explain(ex), (long)sw.ElapsedMilliseconds);
        }
    }

    /// <summary>把异常翻成一句人话。链式找 SocketException——HttpRequestException 只包一层没用的外壳。</summary>
    public static string Explain(Exception ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
        {
            if (e is SocketException socket)
            {
                return socket.SocketErrorCode switch
                {
                    SocketError.TimedOut => "超时",
                    SocketError.ConnectionReset => "连接被重置",
                    SocketError.ConnectionRefused => "连接被拒绝",
                    SocketError.HostNotFound or SocketError.NoData => "域名解析失败",
                    SocketError.NetworkUnreachable or SocketError.HostUnreachable => "网络不可达",
                    _ => "网络错误 " + socket.SocketErrorCode
                };
            }
            if (e is TaskCanceledException or OperationCanceledException) return "超时";
        }

        var message = ex.Message.Trim();
        return message.Length <= 40 ? message : message[..40] + "…";
    }

    /// <summary>面板里逐行展示的文本：<c>直连 github.com — ✘ 超时（6.0s）</c>。</summary>
    public static IReadOnlyList<string> Format(IReadOnlyList<NetChannel> channels) =>
        channels.Select(c => $"{c.Name} — {(c.Ok ? "✔" : "✘")} {c.Detail}").ToList();

    /// <summary>
    /// 一句话建议，按「最可能修好的动作」排序取第一条。空列表（没测）给通用建议。
    /// </summary>
    public static string Advice(IReadOnlyList<NetChannel> channels)
    {
        if (channels.Count == 0) return "稍后点「重新检查」；连续失败请看日志或导出诊断包。";

        var proxy = channels.FirstOrDefault(c => c.Name.StartsWith("代理", StringComparison.Ordinal));
        var apiOk = channels.Any(c => c.Name.Contains("api.github.com", StringComparison.Ordinal) && c.Ok);
        var webOk = channels.Any(c => c.Name == "直连 github.com" && c.Ok);
        var mirrorOk = channels.Any(c => c.Name.StartsWith("镜像", StringComparison.Ordinal) && c.Ok);

        if (proxy is { Ok: true })
            return "代理通道可用：保持代理软件运行，点「重新检查」即可。";
        if (proxy is { Ok: false })
            return proxy.Detail.Contains("拒绝", StringComparison.Ordinal)
                ? "代理地址连不上（连接被拒绝）：核对设置里的代理端口，或关掉代理走直连后点「重新检查」。"
                : "代理端口在监听但握手失败：把代理软件切到「规则 / 全局」模式后点「重新检查」。";
        // github.com 与 api.github.com 在国内经常一个通一个不通：发布包走 github.com，检查走 api —— 这种「半通」最迷惑人。
        if (apiOk && !webOk)
            return "api 通、github.com 不通（常见于发布包被拦）：开启代理后点「重新检查」；只是在查版本的话可以再试一次。";
        if (mirrorOk && !apiOk)
            return "只有镜像可通：开启代理后点「重新检查」；或在设置「数据与缓存」填代理地址。";
        if (apiOk)
            return "网络本身可通（多半是仓库或发布状态异常）：稍后点「重新检查」；仍失败请看日志。";
        return "直连、代理、镜像都不通：确认代理软件在运行且处于「规则 / 全局」模式，或换网络后点「重新检查」。";
    }
}
