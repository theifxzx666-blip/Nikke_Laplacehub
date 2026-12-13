using System.Diagnostics;

namespace Laplacehub.Core;

/// <summary>服务端进程的安装前清理：重装/还原目录前必须先把 EpinelPS.exe 停掉，否则文件被占用。</summary>
public static class ServerProcess
{
    /// <summary>结束 EpinelPS 进程；传 dir 时只结束该目录下的。返回结束的进程数。</summary>
    /// <summary>
    /// 最近一次「我们自己动手停服务端」的时间。
    /// 退出码 -1 在 Windows 上既可能是崩溃也可能是被 Kill —— 有这条时间戳，
    /// <see cref="ServerHost"/> 就能把「按请求停止」记成信息，而不是每次关服都刷一条警告。
    /// </summary>
    public static DateTime LastStopAt { get; private set; }

    /// <summary>由 <c>ServerHost.StopOwned</c> 这类「自己手里的进程」调用，只打时间戳不杀进程。</summary>
    public static void MarkStopRequested() => LastStopAt = DateTime.Now;

    public static int Stop(string? dir = null)
    {
        LastStopAt = DateTime.Now;
        var killed = 0;
        foreach (var p in Process.GetProcessesByName("EpinelPS"))
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    var path = p.MainModule?.FileName;
                    if (path is null || !path.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                        continue;
                }
                p.Kill(entireProcessTree: true);
                p.WaitForExit(4000);
                killed++;
            }
            catch { /* ignore: 进程已退出或没有权限 */ }
            finally { try { p.Dispose(); } catch { /* ignore */ } }
        }
        return killed;
    }
}
