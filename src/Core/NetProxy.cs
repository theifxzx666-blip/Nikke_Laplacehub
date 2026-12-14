using System.Net;
using System.Net.Http;
using Laplacehub.Services;

namespace Laplacehub.Core;

/// <summary>
/// 更新 / 清单请求的代理出口（UP-02 的配套件）。
///
/// 为什么需要它：Velopack 的 <c>GithubSource</c> 自建 <c>HttpClient</c>，既不读系统代理也不读环境变量，
/// 在国内网络下直连 <c>github.com:443</c> 就是 20 秒超时——这正是「Laplacehub 更新检查每次报错」的根因
/// （运行日志 <c>error.log</c> 里的 <c>AggregateException … github.com:443</c>）。
///
/// 解析优先级（固定，不读系统 WinINET 设置）：
///   1. 配置 <see cref="AppConfig.ProxyUrl"/>（用户显式指定，最高优先）；
///   2. 环境变量 <c>HTTPS_PROXY</c> / <c>HTTP_PROXY</c> / <c>ALL_PROXY</c>；
///   3. 本机 <c>127.0.0.1</c> 常见代理端口在监听（Clash / V2Ray 默认口，仅回环、不外扫）。
/// 解析结果缓存 60 秒，设置页保存后调 <see cref="Invalidate"/> 立即生效。
/// </summary>
public static class NetProxy
{
    /// <summary>常见本机代理端口（Clash 7897/7890、V2RayN 10809、通用 1080）。只探回环地址。</summary>
    static readonly int[] LoopbackPorts = [7897, 7890, 10809, 1080];

    /// <summary>
    /// 内置的「不走代理」宿主：国内镜像与本地开发域名。
    ///
    /// 为什么要单独列：客户端整包 830 MB、服务端包 216 MB，走 ghfast / gh-proxy 这类国内镜像时
    /// 再套一层代理等于把国内流量绕到境外再回来——速度反而掉一个数量级。所以出口按**每个请求的宿主**
    /// 决定：github.com 走代理，镜像直连。
    /// </summary>
    static readonly string[] DomesticHosts =
    [
        "ghfast.top", "gh-proxy.com", "ghproxy.net", "hub.gitmirror.com",
        "mirror.ghproxy.com", "gh.api.99988866.xyz", "gitclone.com",
        "gitee.com", "gitee.io", "jsdelivr.net",
        // Gitee 的 raw 会 302 到 raw.giteeusercontent.com（带签名、短时效），
        // 发行版附件会 302 到 foruda.gitee.com（已被上面的 gitee.com 子域规则覆盖）。
        // 少了这条，配了代理的机器就是「首页直连、真正下数据又被代理接管」。
        "giteeusercontent.com"
    ];

    static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(60);
    static (Uri? Proxy, string Source)? _cached;
    static DateTime _cachedAt = DateTime.MinValue;

    static IReadOnlyCollection<string>? _extraBypass;
    static DateTime _extraAt = DateTime.MinValue;

    /// <summary>
    /// 系统代理（WinINET）是否真的开着 —— 只给「cloud 要不要钉 IP」这一个判据用。
    ///
    /// 为什么不能复用 <see cref="Current"/>：它把「回环端口在监听」也算成有代理，因为工作台自己的
    /// HttpClient 可以显式指定出口；但**游戏客户端不是 HttpClient**，它只认 WinINET 的系统代理开关，
    /// 既不读 <c>HTTPS_PROXY</c> 环境变量，也不认工作台的 <see cref="AppConfig.ProxyUrl"/>。
    /// 2026-12-14 23:0x 的实况：用户关掉 Clash 的「系统代理」后 Clash 进程仍常驻、7897 仍在监听，
    /// <see cref="Current"/> 继续报「本机代理」→ cloud 不钉 IP → 客户端只能靠 DNS 拿 CDN 地址，
    /// 一旦 DNS 缓存里有旧的黑洞记录就 <c>GetVersionAsync failed</c> → 弹「系统错误」。
    ///
    /// 判据：<c>ProxyEnable = 1</c> 或配了 <c>AutoConfigURL</c>（PAC）才算走代理；TUN 模式虽然也是
    /// 系统代理关闭状态，但它在 IP 层劫持，钉不钉 IP 都照样进隧道，所以按本判据钉 IP 不会让 TUN 白开。
    /// </summary>
    public static bool SystemProxyEnabled()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
            if (key is null) return false;

            if (key.GetValue("ProxyEnable") is int enabled && enabled != 0) return true;

            var pac = key.GetValue("AutoConfigURL") as string;
            return !string.IsNullOrWhiteSpace(pac);
        }
        catch (Exception ex)
        {
            // 读不到注册表时按「没开系统代理」处理：宁可钉 IP（可验证、可回滚），
            // 也不要把 cloud 交给一条可能被劫持的 DNS。
            LogService.Current?.Warn($"读取系统代理开关失败：{ex.Message}", "NET-0101", "system proxy read failed");
            return false;
        }
    }

    /// <summary>当前生效的出口；<c>Proxy</c> 为 null 表示直连。</summary>
    public static (Uri? Proxy, string Source) Current()
    {
        if (_cached is { } hit && DateTime.UtcNow - _cachedAt < CacheTtl) return hit;

        var cfg = ConfigStore.Load();
        var resolved = Resolve(
            cfg?.ProxyUrl,
            Environment.GetEnvironmentVariable("HTTPS_PROXY"),
            Environment.GetEnvironmentVariable("HTTP_PROXY"),
            IsPortOpen);

        _cached = resolved;
        _cachedAt = DateTime.UtcNow;
        return resolved;
    }

    /// <summary>
    /// 纯解析（可单测）：配置 → 环境变量 → 本机端口。任一环节能解析出合法 <c>http(s)</c> 地址即采用。
    /// </summary>
    public static (Uri? Proxy, string Source) Resolve(
        string? configured, string? envHttps, string? envHttp, Func<int, bool> isPortOpen)
    {
        if (TryUri(configured) is { } a) return (a, "配置");
        if (TryUri(envHttps) is { } b) return (b, "环境变量");
        if (TryUri(envHttp) is { } c) return (c, "环境变量");

        if (isPortOpen is not null)
        {
            foreach (var port in LoopbackPorts)
            {
                try
                {
                    if (isPortOpen(port)) return (new Uri($"http://127.0.0.1:{port}"), "本机代理");
                }
                catch (Exception ex)
                {
                    // 单个端口探测异常不该影响其它候选；记下来方便排查「为什么没走代理」。
                    LogService.Current?.Warn($"探测本机代理端口 {port} 失败：{ex.Message}", "NET-0100", "proxy probe failed");
                }
            }
        }

        return (null, "直连");
    }

    static Uri? TryUri(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim();
        // 允许用户只填 host:port
        if (!t.Contains("://", StringComparison.Ordinal)) t = "http://" + t;
        if (!Uri.TryCreate(t, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;
        return uri;
    }

    /// <summary>回环端口是否在监听；250ms 内没连上就算不通（不能拖慢启动与检查）。</summary>
    static bool IsPortOpen(int port)
    {
        try
        {
            using var client = new System.Net.Sockets.TcpClient();
            var task = client.ConnectAsync(IPAddress.Loopback, port);
            return task.Wait(TimeSpan.FromMilliseconds(250)) && client.Connected;
        }
        catch (Exception)
        {
            // 连不上就是没开：探测失败与「端口关闭」对调用方等价，不区分。
            return false;
        }
    }

    /// <summary>
    /// 给更新相关请求用的 handler。本地回环必须绕过代理，否则服务端管理接口会被代理绕一圈。
    ///
    /// 代理用 <see cref="DynamicWebProxy"/> 延时取值：请求发生那一刻才问 <see cref="Current"/>，
    /// 所以用户中途改配置 / 开关代理软件不必重建 <c>HttpClient</c>，也不需要重启工作台。
    /// </summary>
    public static SocketsHttpHandler Handler() => Handler(useProxy: true);

    /// <summary>诊断用：显式要一个「不走代理」的 handler 去测直连。</summary>
    public static SocketsHttpHandler DirectHandler() => Handler(useProxy: false);

    static SocketsHttpHandler Handler(bool useProxy)
    {
        // 回环地址由 DynamicWebProxy.IsBypassed 放行，不依赖 BypassProxyOnLocal（那是 WebProxy 的开关）。
        var handler = new SocketsHttpHandler { UseProxy = useProxy };
        if (!useProxy) return handler;
        handler.Proxy = new DynamicWebProxy();
        handler.UseProxy = true;
        return handler;
    }

    /// <summary>每次请求现查出口的代理：<c>GetProxy</c> 返回 null 时 HttpClient 自动直连。</summary>
    sealed class DynamicWebProxy : IWebProxy
    {
        public ICredentials? Credentials { get; set; }

        public Uri? GetProxy(Uri destination) => IsBypassed(destination) ? null : Current().Proxy;

        public bool IsBypassed(Uri host) => host.IsLoopback || IsBypassHost(host.Host, ExtraBypassHosts());
    }

    /// <summary>
    /// 这个宿主该不该绕过代理：回环 / 内网 / <c>localhost</c> / <c>*.local</c> / 国内镜像 / 配置里的额外名单。
    /// 纯函数，可单测（不读配置、不探端口）。
    /// </summary>
    public static bool IsBypassHost(string? host, IEnumerable<string>? extra = null)
    {
        if (string.IsNullOrWhiteSpace(host)) return true;
        host = host.Trim().TrimEnd('.');

        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase)) return true;

        if (IPAddress.TryParse(host, out var ip)) return IsPrivate(ip);

        if (Matches(host, DomesticHosts)) return true;
        return extra is not null && Matches(host, extra);
    }

    static bool Matches(string host, IEnumerable<string> candidates)
    {
        foreach (var c in candidates)
        {
            if (string.IsNullOrWhiteSpace(c)) continue;
            var rule = c.Trim().TrimStart('*').TrimStart('.').TrimEnd('.').ToLowerInvariant();
            if (rule.Length == 0) continue;
            if (string.Equals(host, rule, StringComparison.OrdinalIgnoreCase)) return true;
            if (host.EndsWith("." + rule, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    static bool IsPrivate(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6UniqueLocal) return true;
        if (ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        return b[0] switch
        {
            10 => true,
            172 => b[1] is >= 16 and <= 31,
            192 => b[1] == 168,
            169 => b[1] == 254,          // link-local
            100 => b[1] is >= 64 and <= 127, // CGNAT
            _ => b[0] == 127
        };
    }

    /// <summary>配置里额外声明的绕过名单（<see cref="AppConfig.ProxyBypassHosts"/> + 镜像模板的宿主）。</summary>
    static IReadOnlyCollection<string> ExtraBypassHosts()
    {
        if (_extraBypass is { } hit && DateTime.UtcNow - _extraAt < CacheTtl) return hit;

        var set = new List<string>();
        var cfg = ConfigStore.Load();
        foreach (var h in cfg?.ProxyBypassHosts ?? Array.Empty<string>())
            if (!string.IsNullOrWhiteSpace(h)) set.Add(h.Trim());

        // 用户自加的镜像模板（如 https://my-mirror.example/）也算镜像：模板里产生的 URL 就是它的宿主。
        foreach (var t in cfg?.SelfUpdateMirrorTemplates ?? Array.Empty<string>())
        {
            var probe = t.Replace("{url}", "x", StringComparison.OrdinalIgnoreCase);
            if (Uri.TryCreate(probe, UriKind.Absolute, out var u) && !string.IsNullOrEmpty(u.Host))
                set.Add(u.Host);
        }

        _extraBypass = set;
        _extraAt = DateTime.UtcNow;
        return set;
    }

    /// <summary>
    /// 某个 URL 实际会走哪条出口，给日志与面板用：
    /// <c>直连（国内镜像）</c> / <c>经代理 127.0.0.1:7897（本机代理）</c> / <c>直连</c>。
    /// </summary>
    public static string DescribeRoute(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return "直连";
        if (IsBypassHost(uri.Host, ExtraBypassHosts()))
            return Matches(uri.Host, DomesticHosts) ? "直连（国内镜像，免代理）" : "直连";
        var (proxy, source) = Current();
        return proxy is null ? "直连" : $"经代理 {proxy.Host}:{proxy.Port}（{source}）";
    }

    /// <summary>面板与日志用的一句话：<c>代理 127.0.0.1:7897（本机代理）</c> 或 <c>直连</c>。</summary>
    public static string Describe()
    {
        var (proxy, source) = Current();
        return proxy is null ? "直连" : $"代理 {proxy.Host}:{proxy.Port}（{source}）";
    }

    /// <summary>设置页保存代理或切换网络后调用，让下一次检查重新解析。</summary>
    public static void Invalidate()
    {
        _cached = null;
        _cachedAt = DateTime.MinValue;
        _extraBypass = null;
        _extraAt = DateTime.MinValue;
    }
}
