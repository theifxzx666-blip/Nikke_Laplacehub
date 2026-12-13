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
/// 内置数据来自社区工具 nikke-hosts-tool（2026-11-20 验证）与本项目 2026-12 实测，
/// 只作起点 —— 真正用哪个由 <see cref="HostPlanBuilder"/> 在本机实测定。
/// </summary>
public static class HostCatalog
{
    /// <summary>资源域名：要测真实吞吐（决定能不能进游戏）。</summary>
    public const string RoleCdn = "cdn";

    /// <summary>网关域名：大厅/匹配。按延迟 + 证书选。</summary>
    public const string RoleGateway = "gateway";

    /// <summary>主域名：只做入口跳转，按延迟 + 证书选。</summary>
    public const string RoleMain = "main";

    /// <summary>
    /// 国际服的「要走公网」的域名。私服场景下这些会被改写成 127.0.0.1，
    /// 只有切官服、或者只是想优化官方线路时才用得上它们。
    /// </summary>
    public static IReadOnlyList<(string Domain, string Role)> IntlTargets { get; } = new[]
    {
        ("cloud.nikke-kr.com", RoleCdn),
        ("cos-dev.nikke-kr.com", RoleCdn),
        ("nikke-jp.com", RoleMain),
        ("nikke-kr.com", RoleMain),
        ("nikke-en.com", RoleMain),
        ("jp-lobby.nikke-kr.com", RoleGateway),
        ("jp-match.nikke-kr.com", RoleGateway),
        ("kr-lobby.nikke-kr.com", RoleGateway),
        ("kr-match.nikke-kr.com", RoleGateway),
        ("global-lobby.nikke-kr.com", RoleGateway),
        ("global-match.nikke-kr.com", RoleGateway),
        ("sea-lobby.nikke-kr.com", RoleGateway),
        ("sea-match.nikke-kr.com", RoleGateway),
        ("hmt-lobby.nikke-kr.com", RoleGateway),
        ("hmt-match.nikke-kr.com", RoleGateway),
        ("us-lobby.nikke-kr.com", RoleGateway),
        ("us-match.nikke-kr.com", RoleGateway),
    };

    /// <summary>
    /// 内置候选。顺序无关紧要 —— 全靠实测排序，这里只决定「测哪些」。
    ///
    /// 2026-12-13 的教训：<c>43.174.108.150</c> 当天上午 185 KB/s、晚上 142 KB/s，
    /// 而同一份文件走 CloudFront 能到 6 MB/s。它保留在池子里当兜底，但不再当默认首选。
    /// </summary>
    static readonly Dictionary<string, string[]> Seeds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["cloud.nikke-kr.com"] = new[]
        {
            "108.156.144.16", "108.156.144.26", "108.156.144.59", "108.156.144.62",
            "43.174.108.150", "43.174.12.42"
        },
        ["cos-dev.nikke-kr.com"] = new[] { "43.174.196.205", "43.152.186.225", "43.174.250.69" },
        ["nikke-jp.com"] = new[] { "43.174.12.42", "43.132.85.192", "43.174.75.53", "175.99.198.179", "43.152.182.96" },
        ["nikke-kr.com"] = new[] { "43.174.12.42", "43.132.85.192", "175.99.198.179", "43.152.182.96" },
        ["nikke-en.com"] = new[] { "43.174.12.42", "43.132.65.38", "43.132.85.192", "175.99.198.179" },
        ["jp-lobby.nikke-kr.com"] = new[] { "43.174.250.69", "43.174.196.205", "43.152.186.163" },
        ["jp-match.nikke-kr.com"] = new[] { "43.174.250.69", "43.174.196.205", "43.152.43.101" },
        ["us-lobby.nikke-kr.com"] = new[] { "43.174.196.205", "43.152.186.225", "43.174.250.69" },
        ["us-match.nikke-kr.com"] = new[] { "43.174.196.205", "43.152.186.225", "43.174.250.69" },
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
        "/pck/latest-659.txt",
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
