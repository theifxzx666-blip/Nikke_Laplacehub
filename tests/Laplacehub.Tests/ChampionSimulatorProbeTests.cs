using System.Net;
using System.Net.Sockets;
using Laplacehub.Features.Arena;

namespace Laplacehub.Tests;

public sealed class ChampionSimulatorProbeTests
{
    [Fact]
    public void IsListeningIsFalseForUnusedPort()
    {
        Assert.False(ChampionSimulatorProbe.IsListening("127.0.0.1", 59999));
    }

    [Fact]
    public void IsListeningSeesLoopbackListenerWithoutConnecting()
    {
        // 拿一个临时端口起监听：探针只查系统监听表 → 必须为 true，且不会把连接用掉。
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        try
        {
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            Assert.True(ChampionSimulatorProbe.IsListening("127.0.0.1", port));
            // 如果探针真去 connect，这个计数会 +1；这里断言没有消耗连接。
            Assert.False(probe.Pending());
        }
        finally
        {
            probe.Stop();
        }
    }
}
