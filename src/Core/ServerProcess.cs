using System.Diagnostics;

namespace Laplacehub.Core;

/// <summary>服务端进程的安装前清理：重装/还原目录前必须先把 EpinelPS.exe 停掉，否则文件被占用。</summary>
public static class ServerProcess
{
    /// <summary>结束 EpinelPS 进程；传 dir 时只结束该目录下的。返回结束的进程数。</summary>
    public static int Stop(string? dir = null)
    {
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
