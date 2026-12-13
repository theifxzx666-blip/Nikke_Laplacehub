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

    static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(60);
    static (Uri? Proxy, string Source)? _cached;
    static DateTime _cachedAt = DateTime.MinValue;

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

        public Uri? GetProxy(Uri destination) => Current().Proxy;

        public bool IsBypassed(Uri host) => host.IsLoopback;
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
    }
}
