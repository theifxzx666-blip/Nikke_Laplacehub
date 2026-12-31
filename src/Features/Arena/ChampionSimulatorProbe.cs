using System.Net;
using System.Net.NetworkInformation;

namespace Laplacehub.Features.Arena;

/// <summary>
/// 冠军决赛原生模拟器健康检查。EpinelPS 的 ChampionArenaSimClient 固定连
/// 127.0.0.1:12345；端口不通时 GM 命令会失败，先在这里给出明确提示。
///
/// ⚠️ 不能用 TcpClient.ConnectAsync 做探活：客户端里的 ChampionArenaSimulatorRunner
/// 的 Server 是"接受一个连接 → 读一帧 → 回一帧"的单线程循环，探测连接连上就断会让它
/// 读到 0 长度、把循环弄死，后面的真实请求就永远等不到回包（2026-12-24 实测踩过，
/// 表现为 "冠军模拟器不可用（127.0.0.1:12345）：IOException: 无法从传输连接读取数据"）。
/// 这里只读系统的 TCP 监听表，不产生任何连接。
/// </summary>
internal static class ChampionSimulatorProbe
{
    internal static bool IsListening(string host = "127.0.0.1", int port = 12345)
    {
        try
        {
            var listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
            foreach (var ep in listeners)
            {
                if (ep.Port != port) continue;
                if (IPAddress.IsLoopback(ep.Address) || ep.Address.Equals(IPAddress.Any) || ep.Address.Equals(IPAddress.IPv6Any))
                    return true;
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    internal static async Task<bool> WaitListeningAsync(int timeoutMs = 20000, string host = "127.0.0.1", int port = 12345)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        do
        {
            if (IsListening(host, port)) return true;
            if (Environment.TickCount64 >= deadline) break;
            await Task.Delay(500);
        } while (true);
        return IsListening(host, port);
    }
}
