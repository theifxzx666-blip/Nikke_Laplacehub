using System.Net.Http;
using System.Net.Sockets;
using Laplacehub.Core;

namespace Laplacehub.Tests;

/// <summary>
/// UP-02：更新检查的出口解析与失败解释。
/// 这几条钉住的是「为什么开了代理却还是报错」——解析优先级必须固定，且本机端口探测不能把直连判成代理。
/// </summary>
public class NetProxyTests
{
    [Fact]
    public void Resolve_ConfiguredWins_OverEnvAndPorts()
    {
        var (proxy, source) = NetProxy.Resolve(
            "http://127.0.0.1:7897",
            "http://10.0.0.1:8080",
            null,
            _ => true);

        Assert.NotNull(proxy);
        Assert.Equal("127.0.0.1", proxy!.Host);
        Assert.Equal(7897, proxy.Port);
        Assert.Equal("配置", source);
    }

    [Fact]
    public void Resolve_HostPortWithoutScheme_GetsHttpPrefix()
    {
        var (proxy, source) = NetProxy.Resolve("127.0.0.1:10809", null, null, _ => false);

        Assert.NotNull(proxy);
        Assert.Equal(Uri.UriSchemeHttp, proxy!.Scheme);
        Assert.Equal(10809, proxy.Port);
        Assert.Equal("配置", source);
    }

    [Fact]
    public void Resolve_EnvUsed_WhenConfigEmpty()
    {
        var (proxy, source) = NetProxy.Resolve("  ", "http://127.0.0.1:7890", null, _ => true);

        Assert.NotNull(proxy);
        Assert.Equal(7890, proxy!.Port);
        Assert.Equal("环境变量", source);
    }

    [Fact]
    public void Resolve_LoopbackProbe_UsedLast_AndReportsSource()
    {
        var (proxy, source) = NetProxy.Resolve(null, null, null, port => port == 7890);

        Assert.NotNull(proxy);
        Assert.Equal(7890, proxy!.Port);
        Assert.Equal("本机代理", source);
    }

    [Fact]
    public void Resolve_NothingAvailable_IsDirect()
    {
        var (proxy, source) = NetProxy.Resolve(null, null, "not a uri", _ => false);

        Assert.Null(proxy);
        Assert.Equal("直连", source);
    }

    [Theory]
    [InlineData(SocketError.TimedOut, "超时")]
    [InlineData(SocketError.ConnectionReset, "连接被重置")]
    [InlineData(SocketError.HostNotFound, "域名解析失败")]
    public void Explain_MapsSocketError_ToReadableReason(SocketError error, string expected)
    {
        var ex = new HttpRequestException("outer", new SocketException((int)error));
        Assert.Equal(expected, NetDiagnostics.Explain(ex));
    }

    [Fact]
    public void Advice_ProxyWorks_TellsUserToRetry()
    {
        var channels = new List<NetChannel>
        {
            new("直连 github.com", false, "超时", 6000),
            new("代理 127.0.0.1:7897（本机代理）", true, "200（0.4s）", 400)
        };

        Assert.Contains("代理通道可用", NetDiagnostics.Advice(channels));
    }

    [Fact]
    public void Advice_AllChannelsFail_PointsAtProxySoftware()
    {
        var channels = new List<NetChannel>
        {
            new("直连 github.com", false, "超时", 6000),
            new("镜像 ghfast", false, "连接被重置", 6000)
        };

        Assert.Contains("代理软件", NetDiagnostics.Advice(channels));
    }

    [Fact]
    public void Format_MarksOkAndFail()
    {
        var lines = NetDiagnostics.Format(new List<NetChannel>
        {
            new("直连 github.com", false, "超时", 6000),
            new("镜像 ghfast", true, "200（0.3s）", 300)
        });

        Assert.Contains("✘ 超时", lines[0]);
        Assert.Contains("✔ 200", lines[1]);
    }

    // ---------------------------------------------------------------- 大包下载：通道级出口

    [Theory]
    [InlineData("github.com", false)]
    [InlineData("objects.githubusercontent.com", false)]
    [InlineData("ghfast.top", true)]
    [InlineData("gh-proxy.com", true)]
    [InlineData("ghproxy.net", true)]
    [InlineData("gitee.com", true)]
    [InlineData("cdn.jsdelivr.net", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("localhost", true)]
    [InlineData("192.168.1.20", true)]
    [InlineData("10.0.0.5", true)]
    [InlineData("172.20.3.4", true)]
    [InlineData("8.8.8.8", false)]
    public void IsBypassHost_DomesticMirrorAndPrivateGoDirect(string host, bool bypass) =>
        Assert.Equal(bypass, NetProxy.IsBypassHost(host));

    [Fact]
    public void IsBypassHost_SubdomainOfMirrorBypasses()
    {
        Assert.True(NetProxy.IsBypassHost("cn.ghfast.top"));
        Assert.True(NetProxy.IsBypassHost("a.b.gh-proxy.com"));
    }

    [Fact]
    public void IsBypassHost_CustomListAndWildcardEntry()
    {
        Assert.True(NetProxy.IsBypassHost("mirror.example.com", ["mirror.example.com"]));
        Assert.True(NetProxy.IsBypassHost("x.mirror.example.com", ["*.mirror.example.com"]));
        Assert.False(NetProxy.IsBypassHost("other.example.com", ["mirror.example.com"]));
    }

    [Fact]
    public void IsBypassHost_EmptyHostIsDirect()
    {
        Assert.True(NetProxy.IsBypassHost(""));
        Assert.True(NetProxy.IsBypassHost(null));
    }
}
