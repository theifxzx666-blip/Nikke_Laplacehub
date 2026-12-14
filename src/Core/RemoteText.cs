using System.Net;
using System.Net.Http;

namespace Laplacehub.Core;

/// <summary>一次远程文本读取的结果，带「这份东西是什么时候的」。</summary>
public sealed record RemoteText(
    string Text,
    string Url,
    string? ETag,
    DateTimeOffset? LastModified,
    DateTimeOffset FetchedAt,
    bool FromCache)
{
    /// <summary>远端文件的修改时间（GitHub release 资产＝上传时间），读不到给「未知」。</summary>
    public string LastModifiedText => LastModified is { } t
        ? t.ToLocalTime().ToString("MM-dd HH:mm")
        : "未知";

    public string FetchedAtText => FetchedAt.ToLocalTime().ToString("HH:mm:ss");
}

/// <summary>
/// 远程 JSON / 文本的统一读取口。
///
/// 三件事必须一起做，少一件就会出现「资源传完了，工作台还看不到」：
///   ① 按 URL 走 <see cref="TimedCache{T}"/>：60 秒内重复进页面不再打网络；
///   ② URL 尾上加时间戳：raw.githubusercontent 前面挂着 CDN，不带戳会命中十几分钟前的副本；
///   ③ 缓存过期后带 <c>If-None-Match</c>：内容真没变就 304，省一次全量下载。
///
/// 注意 <c>force</c>（用户点「全部检查」）会跳过 ①②，直接拿当下的内容——
/// 用户手动刷新时看到的必须是新值，不能是缓存。
/// </summary>
public static class RemoteTextLoader
{
    /// <summary>
    /// 去掉 JSON 文本开头的 BOM。
    ///
    /// Gitee raw 上的副本可能是带 BOM 写出的（本地交付文件就是这么存的），而
    /// <c>HttpContent.ReadAsStringAsync</c> 会不会吃掉 BOM 取决于运行时版本——
    /// <c>JsonSerializer</c> 见到 U+FEFF 则会直接抛 <c>JsonException</c>。
    /// 与其赌运行时行为，不如统一在解析前削掉。
    /// </summary>
    public static string StripBom(string? text) =>
        string.IsNullOrEmpty(text) ? "" : text.TrimStart('\uFEFF');

    /// <summary>给 http(s) URL 加时间戳；本地 file:// 与非法 URL 原样返回。</summary>
    public static string WithCacheBuster(string url, DateTimeOffset now)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return url;
        if (uri.Scheme is not ("http" or "https")) return url;

        var sep = string.IsNullOrEmpty(uri.Query) ? "?" : "&";
        return url + sep + "t=" + now.ToUnixTimeSeconds();
    }

    public static async Task<RemoteText> FetchAsync(
        HttpClient http,
        string url,
        TimedCache<RemoteText> cache,
        bool force,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(url)) throw new InvalidOperationException("远程地址为空");

        var now = DateTimeOffset.Now;

        // 本地沙箱（file://）不缓存：读盘本来就快，且测试会反复改同一个文件
        if (SelfUpdateChecker.TryLocalPath(url, out var local))
        {
            var text = await File.ReadAllTextAsync(local, ct).ConfigureAwait(false);
            DateTimeOffset? mtime = null;
            try { mtime = File.GetLastWriteTimeUtc(local); } catch { /* ignore: 时间戳拿不到不影响内容 */ }
            return new RemoteText(text, url, null, mtime, now, false);
        }

        if (!force && cache.TryGetFresh(url, out var fresh) && fresh is not null)
            return fresh with { FromCache = true };

        var stale = cache.GetAny(url);
        var busted = WithCacheBuster(url, DateTimeOffset.UtcNow);

        using var req = new HttpRequestMessage(HttpMethod.Get, busted);
        req.Headers.TryAddWithoutValidation("Cache-Control", "no-cache");
        if (!force && stale?.ETag is { Length: > 0 } tag)
            req.Headers.TryAddWithoutValidation("If-None-Match", tag);

        using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);

        if (resp.StatusCode == HttpStatusCode.NotModified && stale is not null)
        {
            cache.Touch(url);
            return stale with { FetchedAt = now, FromCache = true };
        }

        if (!resp.IsSuccessStatusCode)
            throw new HttpRequestException(
                $"{(int)resp.StatusCode} {resp.ReasonPhrase}：{Shorten(url)}", null, resp.StatusCode);

        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var result = new RemoteText(
            body,
            url,
            resp.Headers.ETag?.Tag,
            resp.Content.Headers.LastModified ?? resp.Headers.Date,
            now,
            false);
        cache.Put(url, result);
        return result;
    }

    static string Shorten(string url)
    {
        var cut = url.IndexOf('?');
        var bare = cut > 0 ? url[..cut] : url;
        return bare.Length <= 96 ? bare : "…" + bare[^96..];
    }
}
