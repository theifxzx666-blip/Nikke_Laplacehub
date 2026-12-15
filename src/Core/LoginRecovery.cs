using System.Diagnostics;
using System.Security.Cryptography;

namespace Laplacehub.Core;

internal static class LoginRecovery
{
    internal static readonly IReadOnlyDictionary<string, string> Tools = new Dictionary<string, string>
    {
        ["1清理缓存.exe"] = "E3C4ED3CF972D46DD300DDB2BCA2D0F5A13970AC9D61FF70136EA5FDF78A0B16",
        ["2清理登陆信息.exe"] = "C8C5E91218937D2E01132F0E6AA18AF9F9B8B5AD895F63F2EC543E21C4993B3E"
    };

    internal static void Verify(string name, Stream file)
    {
        if (!Tools.TryGetValue(name, out var expected) || Convert.ToHexString(SHA256.HashData(file)) != expected)
            throw new InvalidDataException("清理工具与登记的原文件不一致，已阻止执行");
    }

    internal static bool Blocks(string name) => ProcessScanner.IsClient(name) ||
        name.Equals("EpinelPS", StringComparison.OrdinalIgnoreCase);

    internal static void RequireStopped()
    {
        var processes = Process.GetProcesses();
        try
        {
            if (processes.Any(p => Blocks(p.ProcessName)))
                throw new InvalidOperationException("请先退出游戏、启动器和 EpinelPS 服务端。");
        }
        finally { foreach (var p in processes) p.Dispose(); }
    }
}
