using System.Net.Http;
using Velopack.Sources;

namespace Laplacehub.Core;

/// <summary>
/// Velopack 的下载器替换件：走 <see cref="NetProxy"/> 解析出来的出口。
///
/// 起因（2026-12-13 反馈「更新检查每次报错」）：<c>GithubSource</c> 内部自建 <c>HttpClient</c>，
/// 既不吃系统代理也不吃环境变量，本机直连 <c>github.com:443</c> 直接超时。
/// 把它换掉是唯一能真正修好检查的路子——全局改 <c>HttpClient.DefaultProxy</c> 会波及本地管理接口。
/// </summary>
internal sealed class ProxiedFileDownloader : IFileDownloader, IDisposable
{
    readonly HttpClient _http;

    public ProxiedFileDownloader()
    {
        _http = new HttpClient(NetProxy.Handler())
        {
            // 超时按 Velopack 每次调用传进来的 timeout 逐请求控制，这里不设总超时（大包下载动辄几分钟）。
            Timeout = Timeout.InfiniteTimeSpan
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Laplacehub-Velopack/1.0");
    }

    public async Task DownloadFile(string url, string filePath, Action<int> progress,
        IDictionary<string, string>? headers = null, double timeout = 30, CancellationToken cancelToken = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancelToken);
        cts.CancelAfter(TimeSpan.FromSeconds(timeout));

        var part = filePath + ".part";
        var lastPct = -1;
        await ResumeDownload.ReceiveAsync(_http, () => Build(url, headers), part, 0, false, (_, got, total) =>
        {
            if (total <= 0) return;
            var pct = (int)(got * 100 / total);
            if (pct == lastPct) return;
            lastPct = pct;
            progress?.Invoke(pct);
        }, cts.Token).ConfigureAwait(false);
        File.Move(part, filePath, overwrite: true);
        progress?.Invoke(100);
    }

    public async Task<byte[]> DownloadBytes(string url, IDictionary<string, string>? headers = null, double timeout = 30)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeout));
        using var request = Build(url, headers);
        using var resp = await _http.SendAsync(request, cts.Token);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsByteArrayAsync(cts.Token);
    }

    public async Task<string> DownloadString(string url, IDictionary<string, string>? headers = null, double timeout = 30)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeout));
        using var request = Build(url, headers);
        using var resp = await _http.SendAsync(request, cts.Token);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync(cts.Token);
    }

    static HttpRequestMessage Build(string url, IDictionary<string, string>? headers)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (headers is null) return request;
        foreach (var (key, value) in headers) request.Headers.TryAddWithoutValidation(key, value);
        return request;
    }

    public void Dispose() => _http.Dispose();
}
