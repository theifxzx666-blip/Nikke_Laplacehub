namespace Laplacehub.Core;

/// <summary>
/// hosts 选优的「域名表 + 候选池」。
///
/// 为什么这件事不能靠「钉一个万能 IP」（2026-12-13 实测，两次「无法连线」都栽在这）：
///   · 同一个 IP 对不同域名不是同一台边缘节点。把 8 个 lobby 全写成 <c>43.174.250.69</c>，
///     日服可能 60 ms，北美就可能 300 ms 甚至被拒 —— 官方是按 Host 分流到不同机房的。
///   · 延迟低 ≠ 下载快。实测 <c>43.174.12.42</c> 延迟 64 ms 但只有 819 KB/s，
///     而 170 ms 的 <c>108.156.144.16</c> 能到 6.7 MB/s。**只有吞吐才代表能不能进游戏。**
///   · 证书 SAN 对得上 ≠ 能用。一批 <c>18.65.x</c> 节点的证书 2023-07 就过期了，
///     选它们游戏能启动、能选服、登录时抛 <c>UNITYTLS_X509VERIFY_FLAG_NOT_TRUSTED</c>。
///
/// 所以候选池是「按域名分组」的，选优也是「按域名独立」的。
/// 内置数据来自社区工具 nikke-hosts-tool（2026-11-20 验证）、nikke-hosts-studio（2026-12-23 验证）
/// 与本项目 2026-12 实测，只作起点 —— 真正用哪个由 <see cref="HostPlanBuilder"/> 在本机实测定。
///
/// 官方方案（2026-12-31 对齐 nikke-hosts-studio）：<b>不只网关和 CDN</b>。本机 DNS 把
/// <c>nikke-kr.com / nikke-en.com / nikke-jp.com</c> 污染成 127.0.0.1，把
/// <c>cloud / cos-dev / *-lobby / *-match</c> 污染成 0.0.0.1；官服登录还依赖账号（Level Infinite Pass）
/// 与论坛域名的直连。少钉任意一类，官服都可能「加载错误」。
/// </summary>
public static class HostCatalog
{
    /// <summary>资源域名：要测真实吞吐（决定能不能进游戏）。</summary>
    public const string RoleCdn = "cdn";

    /// <summary>网关域名：大厅/匹配。按延迟 + 稳定性 + 证书选。</summary>
    public const string RoleGateway = "gateway";

    /// <summary>主域名：官网 / 入口跳转，比延迟 + 证书。DNS 被污染成 127.0.0.1，必须钉。</summary>
    public const string RoleMain = "main";

    /// <summary>账号 / 登录 / SDK 依赖域名（Level Infinite Pass 体系）。</summary>
    public const string RoleAccount = "account";

    /// <summary>官方论坛（blablalink）与登录区服依赖域名。</summary>
    public const string RoleForum = "forum";

    /// <summary>
    /// 官服方案要钉的公网域名（对照 nikke-hosts-studio 的「核心 / 账号 / 官方论坛」全表，
    /// 不含 www.youtube.com：参考工具也不内置未经验证的视频域名）。
    /// 私服场景下其中一部分会被改写成 127.0.0.1（见 <see cref="AppConfig.DefaultHosts"/>）。
    /// </summary>
    public static IReadOnlyList<(string Domain, string Role)> IntlTargets { get; } = new[]
    {
        // ── 核心：主域名 / 资源下载 ──
        ("nikke-jp.com", RoleMain),
        ("nikke-kr.com", RoleMain),
        ("nikke-en.com", RoleMain),
        ("cloud.nikke-kr.com", RoleCdn),
        ("cos-dev.nikke-kr.com", RoleCdn),

        // ── 网关：大厅 / 匹配 ──
        ("global-lobby.nikke-kr.com", RoleGateway),
        ("global-match.nikke-kr.com", RoleGateway),
        ("jp-lobby.nikke-kr.com", RoleGateway),
        ("jp-match.nikke-kr.com", RoleGateway),
        ("us-lobby.nikke-kr.com", RoleGateway),
        ("us-match.nikke-kr.com", RoleGateway),
        ("kr-lobby.nikke-kr.com", RoleGateway),
        ("kr-match.nikke-kr.com", RoleGateway),
        ("sea-lobby.nikke-kr.com", RoleGateway),
        ("sea-match.nikke-kr.com", RoleGateway),
        ("hmt-lobby.nikke-kr.com", RoleGateway),
        ("hmt-match.nikke-kr.com", RoleGateway),

        // ── 账号：Level Infinite Pass / 登录 SDK 依赖 ──
        ("pass.levelinfinite.com", RoleAccount),
        ("api-pass.levelinfinite.com", RoleAccount),
        ("content.levelinfinite.com", RoleAccount),
        ("sg-act.playerinfinite.com", RoleAccount),
        ("account.levelinfinite.com", RoleAccount),
        ("li-sg.intlgame.com", RoleAccount),
        ("global.captcha.gtimg.com", RoleAccount),
        ("sg.captcha.qcloud.com", RoleAccount),
        ("openapi.smartlink.intlgame.com", RoleAccount),
        ("cdn-apac.onetrust.com", RoleAccount),
        ("geolocation.onetrust.com", RoleAccount),
        ("cdn.aihelp.net", RoleAccount),
        ("iegg.aihelp.net", RoleAccount),
        ("cdn-go.cn", RoleAccount),
        ("sg-dr.intlgame.com", RoleAccount),
        ("www.google-analytics.com", RoleAccount),
        ("www.googletagmanager.com", RoleAccount),

        // ── 官方论坛（blablalink）与登录区服 ──
        ("www.blablalink.com", RoleForum),
        ("api.blablalink.com", RoleForum),
        ("sg-cdn.blablalink.com", RoleForum),
        ("sg-tools-cdn.blablalink.com", RoleForum),
        ("sg-lipcommunity.playerinfinite.com", RoleForum),
        ("sg-lipcommunity-cdn.levelinfinite.com", RoleForum),
        ("sg-community.playerinfinite.com", RoleForum),
        ("sg-gpts.playerinfinite.com", RoleForum),
        ("common-web.intlgame.com", RoleForum),
        ("rumt-sg.com", RoleForum),
        ("na-report.playerinfinite.com", RoleForum),
        ("privacyportal-apac.onetrust.com", RoleForum),
        ("aws-na.intlgame.com", RoleForum),
        ("aws-na-dr.intlgame.com", RoleForum),
        ("sg.intlgame.com", RoleForum),
    };

    /// <summary>
    /// 内置候选。顺序无关紧要 —— 全靠实测排序，这里只决定「测哪些」。
    ///
    /// 2026-12-13 的教训：<c>43.174.108.150</c> 当天上午 185 KB/s、晚上 142 KB/s，
    /// 而同一份文件走 CloudFront 能到 6 MB/s。它保留在池子里当兜底，但不再当默认首选。
    /// 2026-12-31：补齐账号 / 论坛 / 主域名候选（来自 nikke-hosts-studio 2026-12-23 严格 TLS 验证）。
    /// </summary>
    static readonly Dictionary<string, string[]> Seeds = new(StringComparer.OrdinalIgnoreCase)
    {
        // ── 核心 ──
        ["cloud.nikke-kr.com"] = new[]
        {
            "108.156.144.16", "18.245.60.23", "108.156.144.26", "108.156.144.59", "108.156.144.62",
            "43.174.108.150", "43.174.12.42"
        },
        ["cos-dev.nikke-kr.com"] = new[] { "43.174.196.205", "43.152.186.225", "43.174.250.69" },
        ["nikke-jp.com"] = new[] { "43.174.12.42", "43.132.85.192", "43.174.75.53", "175.99.198.179", "43.152.182.96" },
        ["nikke-kr.com"] = new[] { "43.174.12.42", "43.132.85.192", "175.99.198.179", "43.152.182.96" },
        ["nikke-en.com"] = new[] { "43.174.12.42", "43.132.65.38", "43.132.85.192", "175.99.198.179" },

        // ── 网关 ──
        ["jp-lobby.nikke-kr.com"] = new[] { "43.174.250.69", "43.174.196.205", "43.152.186.163" },
        ["jp-match.nikke-kr.com"] = new[] { "43.174.250.69", "43.174.196.205", "43.152.43.101" },
        ["us-lobby.nikke-kr.com"] = new[] { "43.174.196.205", "43.152.186.225", "43.174.250.69" },
        ["us-match.nikke-kr.com"] = new[] { "43.174.196.205", "43.152.186.225", "43.174.250.69" },

        // ── 账号（Level Infinite Pass / 登录 SDK） ──
        ["pass.levelinfinite.com"] = new[] { "43.174.53.130", "43.146.23.116", "43.132.84.153" },
        ["api-pass.levelinfinite.com"] = new[] { "101.32.174.59" },
        ["content.levelinfinite.com"] = new[] { "150.109.28.70" },
        ["sg-act.playerinfinite.com"] = new[] { "43.134.152.232" },
        ["account.levelinfinite.com"] = new[] { "43.168.117.43", "43.175.119.223" },
        ["li-sg.intlgame.com"] = new[] { "43.174.76.9", "43.174.79.15", "43.152.182.46" },
        ["global.captcha.gtimg.com"] = new[] { "211.97.81.105", "211.97.84.124", "43.168.117.36", "43.168.117.39", "43.168.117.43" },
        ["sg.captcha.qcloud.com"] = new[] { "157.255.202.214", "157.255.219.116", "43.153.127.231", "43.159.158.221" },
        ["openapi.smartlink.intlgame.com"] = new[] { "34.160.93.202" },
        ["cdn-apac.onetrust.com"] = new[] { "104.18.32.137", "172.64.155.119" },
        ["geolocation.onetrust.com"] = new[] { "104.18.32.137", "172.64.155.119" },
        ["cdn.aihelp.net"] = new[] { "154.41.93.240", "104.18.62.4" },
        ["iegg.aihelp.net"] = new[] { "124.156.173.70", "169.53.40.82", "169.55.254.202", "169.61.195.139" },
        ["cdn-go.cn"] = new[] { "211.97.94.62", "211.97.94.102", "43.168.118.28" },
        ["sg-dr.intlgame.com"] = new[] { "101.32.113.182" },
        ["www.google-analytics.com"] = new[] { "58.254.137.225" },
        ["www.googletagmanager.com"] = new[] { "58.254.149.169", "58.254.149.233", "58.254.137.169", "58.254.137.233" },

        // ── 官方论坛（blablalink）与登录区服 ──
        ["www.blablalink.com"] = new[] { "43.174.32.193", "43.174.52.35", "43.152.14.167", "43.174.128.123" },
        ["api.blablalink.com"] = new[] { "101.32.174.59" },
        ["sg-cdn.blablalink.com"] = new[] { "43.174.32.193", "43.174.52.35", "43.152.14.167", "43.174.128.123" },
        ["sg-tools-cdn.blablalink.com"] = new[] { "43.174.32.193", "43.174.52.35", "43.152.14.167", "43.174.128.123" },
        ["sg-lipcommunity.playerinfinite.com"] = new[] { "43.174.32.193", "43.174.52.35", "43.152.14.167", "43.174.128.123" },
        ["sg-lipcommunity-cdn.levelinfinite.com"] = new[] { "43.174.32.193", "43.174.52.35", "43.152.14.167", "43.174.128.123" },
        ["sg-community.playerinfinite.com"] = new[] { "150.109.28.70" },
        ["sg-gpts.playerinfinite.com"] = new[] { "43.174.32.193", "43.174.52.35", "43.152.14.167", "43.174.128.123" },
        ["common-web.intlgame.com"] = new[] { "43.174.127.245", "43.168.147.110", "43.168.152.146", "43.168.156.73" },
        ["rumt-sg.com"] = new[] { "43.156.86.55" },
        ["na-report.playerinfinite.com"] = new[] { "43.159.190.215" },
        ["privacyportal-apac.onetrust.com"] = new[] { "104.18.32.137", "172.64.155.119" },
        ["aws-na.intlgame.com"] = new[] { "52.9.103.145", "18.144.119.195" },
        ["aws-na-dr.intlgame.com"] = new[] { "54.67.42.177", "52.8.75.212" },
        ["sg.intlgame.com"] = new[] { "43.153.253.165", "170.106.135.218" },
    };

    /// <summary>没单独列候选的网关域名，统一用这批（按 43.174 段优先 —— 这批证书续到 2027）。</summary>
    static readonly string[] GatewayFallback = { "43.174.250.69", "43.174.196.205", "43.152.186.225" };

    /// <summary>
    /// 测吞吐用的大文件。cloud 上 <c>latest-6xx.txt</c> 只有几百字节，测不出速度，
    /// 必须挑一个真包。这些路径都会经过「Range 1 KB 探活」验证，失效自动跳过。
    ///
    /// 注意：这**不是**游戏下载资源用的地址。客户端下资源走的是
    /// <c>sg-gamenative001-*.file.myqcloud.com</c>（腾讯云），那个域名不在 hosts 里、也改不到；
    /// 这里测的是「这台机器到 cloud 这个边缘节点能跑多快」，用来判断边缘节点好坏，够用。
    /// </summary>
    public static IReadOnlyList<string> SpeedPaths { get; } = new[]
    {
        "/prdenv/154-c1495893d5/staticdata/data/qa-261203-12b/588579/mpk/StaticData.pack",
        "/prdenv/154-b81bacd0d4/staticdata/data/qa-261203-12b/588579/mpk/StaticData.pack",
    };

    /// <summary>该域名的候选池：内置 + 用户在配置里追加的。去重保序。</summary>
    public static string[] SeedsFor(string domain, AppConfig? cfg = null)
    {
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(IEnumerable<string>? items)
        {
            if (items is null) return;
            foreach (var item in items)
            {
                var v = item?.Trim();
                if (string.IsNullOrEmpty(v)) continue;
                if (!CloudCdn.IsUsable(v)) continue;
                if (seen.Add(v)) list.Add(v);
            }
        }

        // 用户配置优先（他们知道自己那条线路哪个 IP 好）
        if (cfg?.HostSeeds is { Count: > 0 } custom &&
            custom.TryGetValue(domain, out var extra))
            Add(extra);

        if (Seeds.TryGetValue(domain, out var built)) Add(built);
        else if (domain.EndsWith("-lobby.nikke-kr.com", StringComparison.OrdinalIgnoreCase) ||
                 domain.EndsWith("-match.nikke-kr.com", StringComparison.OrdinalIgnoreCase))
            Add(GatewayFallback);

        return list.ToArray();
    }
}
