using System;
using System.Collections.Generic;
using System.Linq;

namespace Laplacehub.Core;

/// <summary>
/// 清单里的「下载源改写规则」：一处声明，把主源前缀换成备用源前缀。
///
/// 为什么不用前缀式镜像：ghfast / gh-proxy 只代理 <c>github.com</c> 的链接，对 Gitee 直链无意义；
/// 而客户端整包 830 MB 在 Gitee 上必须切 9 卷，服务端 216 MB 切 3 卷，分卷要逐卷换源。
/// 规则式（From → To）能让 base / files / patches / parts 全部条目自动获得备用源，换版本只改 tag。
/// </summary>
public sealed class MirrorRule
{
    /// <summary>主源前缀，例如 <c>https://gitee.com/kabosu666/nikke_-epine-ips/releases/download/154.8.6/</c>。</summary>
    public string From { get; set; } = "";

    /// <summary>备用源前缀，例如 <c>https://github.com/theifxzx666-blip/Nikke_Laplacehub/releases/download/server-154.8.6/</c>。</summary>
    public string To { get; set; } = "";
}

/// <summary>
/// 把单条 URL 展开成「按优先级排列的候选源」：**主源在前**，规则展开的备用源其次，前缀式镜像最后。
///
/// 顺序为什么是主源优先：清单里主源就写 Gitee（国内直连、免代理），GitHub 退到第二位；
/// 只有主源 403/429/超时才切下一条，不会出现「国内用户先被推去连 GitHub」。
/// 纯函数，不碰网络，可单测。
/// </summary>
public static class MirrorRules
{
    /// <summary>规则命中则返回改写后的 URL，未命中返回空串（不抛异常，未知源按「没有备用源」处理）。</summary>
    public static string Apply(MirrorRule rule, string url)
    {
        if (rule is null || string.IsNullOrWhiteSpace(url)) return "";
        if (string.IsNullOrWhiteSpace(rule.From) || string.IsNullOrWhiteSpace(rule.To)) return "";
        if (!url.StartsWith(rule.From, StringComparison.OrdinalIgnoreCase)) return "";
        var tail = url[rule.From.Length..].TrimStart('/');
        return rule.To.TrimEnd('/') + "/" + tail;
    }

    /// <summary>
    /// 候选源列表：主 URL → 规则展开 → 前缀式镜像（<c>prefix + "/" + url</c>）。去重且保持顺序。
    /// </summary>
    public static List<string> Candidates(string url, IEnumerable<MirrorRule>? rules, IEnumerable<string>? prefixes = null)
    {
        var list = new List<string>();

        void Add(string? candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate)) return;
            var value = candidate.Trim();
            if (list.Any(x => string.Equals(x, value, StringComparison.OrdinalIgnoreCase))) return;
            list.Add(value);
        }

        Add(url);
        foreach (var rule in rules ?? Array.Empty<MirrorRule>()) Add(Apply(rule, url));

        foreach (var direct in list.ToArray())
        {
            // 只代理 GitHub，保留直连顺序，避免嵌套代理。
            if (!Uri.TryCreate(direct, UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttps || uri.Host != "github.com") continue;
            foreach (var prefix in prefixes ?? Array.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(prefix)) continue;
                Add(prefix.Trim().TrimEnd('/') + "/" + direct);
            }
        }

        return list;
    }

    /// <summary>
    /// 清单自身的候选地址：**优先镜像（国内 raw）→ 主地址**。
    ///
    /// 顺序为什么是镜像优先：主地址是 GitHub Release 资产，国内无代理用户连「检查更新」都点不动；
    /// Gitee raw 是免费、可原子更新的副本。任何一条 404/超时只换下一条。
    /// 主地址是 <c>file://</c>（沙箱 / 离线演练）时不掺镜像，否则测试会先去打网络。
    /// </summary>
    public static List<string> Urls(string? primary, IEnumerable<string>? mirrors)
    {
        var list = new List<string>();
        void Add(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            var url = value.Trim();
            if (list.Any(x => string.Equals(x, url, StringComparison.OrdinalIgnoreCase))) return;
            list.Add(url);
        }

        var isLocal = !string.IsNullOrWhiteSpace(primary) &&
                      primary.Trim().StartsWith("file:", StringComparison.OrdinalIgnoreCase);

        if (!isLocal)
            foreach (var url in mirrors ?? Array.Empty<string>()) Add(url);

        Add(primary);
        return list;
    }
}
