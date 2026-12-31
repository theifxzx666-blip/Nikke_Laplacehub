using System.Diagnostics;
using System.Net.Sockets;
using Laplacehub.Services;

namespace Laplacehub.Core;

public enum ServerWaitResult { Ready, Exited, Timeout, Canceled }

public sealed record ProcInfo(int Id, string Name, string Path);

/// <summary>
/// 按完整安装路径识别进程，不按 exe 文件名 —— 否则会误伤另一个客户端。
/// 另外只把真正的游戏进程算“客户端”：私服包根目录里常混着第三方启动器
/// （双端共存启动器、妮姬启动QAQ、ServerSelector 之类），它们也躺在同一个目录下，
/// 但关掉它们没有任何意义，不该拦用户。
/// </summary>
public static class ProcessScanner
{
    /// <summary>
    /// 只认真正的游戏进程。tbs_browser / intl_service / version_service / assistant
    /// 都是启动器的子进程，启动器一关它们自己就退 —— 以前把它们算进来，
    /// 结果是「明明只开着 QQ，却说你游戏没关」。宁可少拦，不能拦死。
    /// </summary>
    static readonly HashSet<string> ClientNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "nikke",
        "nikke_launcher"
    };

    /// <summary>
    /// 永远不算客户端：
    /// crashpad_handler 是 CEF/Electron 通用的崩溃上报进程（启动器、UU、QQ 都在用同一个名字，
    /// 也常在启动器退出后变成孤儿）；GameViewer* 是网易 UU 加速器组件。
    /// 把它们算成「要关的客户端」，用户就会遇到「明明全关了还被拦」。
    /// </summary>
    static readonly HashSet<string> Noise = new(StringComparer.OrdinalIgnoreCase)
    {
        "crashpad_handler",
        "gameviewer", "gameviewerservice", "gameviewerserver",
        "gameviewerhealthd", "gameviewer_healthd"
    };

    /// <summary>进程名是否属于游戏客户端。</summary>
    public static bool IsClient(string processName) =>
        ClientNames.Contains(processName) && !Noise.Contains(processName);

    /// <summary>
    /// 判断路径是否在某个根目录**内部**。必须带分隔符边界 ——
    /// 否则 root=`D:\Game\Nikke` 会把 `D:\Game\Nikke_Local\...` 也算进去。
    /// </summary>
    public static bool InRoot(string path, string? root)
    {
        if (string.IsNullOrWhiteSpace(root) || string.IsNullOrEmpty(path)) return false;

        var r = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (path.Equals(r, StringComparison.OrdinalIgnoreCase)) return true;

        return path.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    public static bool InRoots(string path, string[] roots) =>
        roots.Any(r => InRoot(path, r));

    /// <summary>
    /// 真正需要用户关的进程。启动器在跑时 intl_service / tbs_browser 都是它的子进程，
    /// 关掉主进程它们自己就退了；全列出来用户会以为要关九个。
    /// 状态行和拦截弹窗都走这一套，避免一处说 9 个、一处说 1 个。
    /// </summary>
    public static List<ProcInfo> MustClose(IEnumerable<ProcInfo> clients)
    {
        var list = clients.ToList();
        var hasLauncher = list.Any(p => p.Name.Equals("nikke_launcher", StringComparison.OrdinalIgnoreCase));
        if (!hasLauncher) return list;

        var main = list.Where(p => p.Name.Equals("nikke_launcher", StringComparison.OrdinalIgnoreCase)
                                   || p.Name.Equals("nikke", StringComparison.OrdinalIgnoreCase)).ToList();
        return main.Count > 0 ? main : list;
    }

    /// <summary>只挑客户端：先按进程名过滤，避免对几百个无关进程访问 MainModule。</summary>
    public static List<ProcInfo> FindClients(AppConfig cfg)
    {
        var roots = cfg.Roots;
        var result = new List<ProcInfo>();
        if (roots.Length == 0) return result;

        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (!IsClient(p.ProcessName)) continue; // 名字都不沾边，不用碰 MainModule

                var path = p.MainModule?.FileName;
                if (!string.IsNullOrEmpty(path) && InRoots(path, roots))
                    result.Add(new ProcInfo(p.Id, p.ProcessName, path));
            }
            catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
            finally { p.Dispose(); }
        }
        return result;
    }

    public static List<ProcInfo> Find(AppConfig cfg)
    {
        var roots = cfg.Roots;
        var result = new List<ProcInfo>();
        if (roots.Length == 0) return result;

        foreach (var p in Process.GetProcesses())
        {
            try
            {
                var path = p.MainModule?.FileName;
                if (!string.IsNullOrEmpty(path) && InRoots(path, roots))
                {
                    result.Add(new ProcInfo(p.Id, p.ProcessName, path));
                }
            }
            catch { /* 系统进程拿不到 MainModule，跳过 */ }
            finally { p.Dispose(); }
        }
        return result;
    }

    public static bool IsRunning(AppConfig cfg, string exePath) =>
        Find(cfg).Any(p => string.Equals(p.Path, exePath, StringComparison.OrdinalIgnoreCase));
}

public static class ServerRunner
{
    public static bool IsPortOpen(int port, int timeoutMs = 700)
    {
        using var client = new TcpClient();
        try
        {
            var ar = client.BeginConnect("127.0.0.1", port, null, null);
            return ar.AsyncWaitHandle.WaitOne(timeoutMs) && client.Connected;
        }
        catch { return false; }
    }

    public static bool WaitPort(int port, int timeoutSec, CancellationToken ct = default)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSec);
        while (DateTime.UtcNow < deadline)
        {
            if (ct.IsCancellationRequested) return false;
            if (IsPortOpen(port)) return true;
            Thread.Sleep(600);
        }
        return false;
    }

    /// <summary>
    /// 等端口就绪，但**同时盯进程**：服务端一退出就立刻返回 Exited（带退出码），不再空等满超时。
    /// 这是「点玩私服像没反应」的根治点：以前服务端秒退也要等 90 秒。
    /// </summary>
    public static ServerWaitResult WaitPortOrExit(AppConfig cfg, int timeoutSec, CancellationToken ct = default, int? processId = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSec);
        while (DateTime.UtcNow < deadline)
        {
            if (ct.IsCancellationRequested) return ServerWaitResult.Canceled;
            if (IsPortOpen(cfg.ServerPort)) return ServerWaitResult.Ready;

            if (processId is int pid)
            {
                // 以本次启动/复用的 PID 为准。独立控制台窗口（WMI 拉起）不归
                // ServerHost 所有，不能用它上一次留下的 LastExitCode 判死。
                if (!IsProcessAlive(pid)) return ServerWaitResult.Exited;
            }
            else
            {
                var host = ServerHost.Shared;
                if (!host.OwnedRunning && host.LastExitCode is not null) return ServerWaitResult.Exited;
            }

            Thread.Sleep(300);
        }
        return ServerWaitResult.Timeout;
    }

    static bool IsProcessAlive(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>服务端控制台日志的最后几行，用于失败提示（用户不用自己去翻目录）。</summary>
    public static string TailServerOutput(int lines = 6)
    {
        try
        {
            var file = Path.Combine(ConfigStore.LogDir, "console.log");
            if (!File.Exists(file)) return "(没有服务端输出)";

            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(fs);
            var all = new List<string>();
            while (reader.ReadLine() is { } line) all.Add(line);
            return all.Count == 0
                ? "(没有服务端输出)"
                : string.Join(Environment.NewLine, all.Skip(Math.Max(0, all.Count - lines)));
        }
        catch (Exception ex) { return "(读取服务端输出失败：" + ex.Message + ")"; }
    }

    /// <summary>
    /// 启动服务并返回 PID。已存在同路径进程时直接复用。
    /// capture=true 时由 ServerHost 接管输出（界面用）；false 走老的独立控制台窗口
    /// （命令行/批处理用 —— CLI 进程启动完就退出，管子一断服务端下次写 stdout 会炸）。
    /// </summary>
    public static int Start(AppConfig cfg, out bool reused, Action<string>? log = null, bool capture = true)
    {
        var exe = cfg.ServerExePath;
        if (exe is null || !File.Exists(exe))
            throw new FileNotFoundException($"找不到私服服务端：{exe}");

        var existing = ServerHost.FindRunning(cfg);
        if (existing is not null)
        {
            reused = true;
            if (!ServerHost.Shared.OwnedRunning)
                log?.Invoke("  服务端不是工作台拉起的，输出接不进面板（进程还在，不影响玩）");
            return existing.Id;
        }

        reused = false;

        if (!capture)
        {
            // 控制台程序给独立窗口：CLI 进程退出后它自己活着，输出也不经过我们的管道
            return ProcessLauncher.Start(exe, Path.GetDirectoryName(exe), newConsole: true);
        }

        return ServerHost.Shared.Start(cfg);
    }

    public static int Stop(AppConfig cfg)
    {
        var exe = cfg.ServerExePath;
        if (exe is null) return 0;

        var killed = 0;
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (string.Equals(p.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase))
                {
                    p.Kill(true);
                    p.WaitForExit(5000);
                    killed++;
                }
            }
            catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
            finally { p.Dispose(); }
        }
        return killed;
    }

    /// <summary>启动客户端启动器。主入口缺失时用备用入口（官服有 miniloader 兜底）。</summary>
    public static void StartClient(AppConfig cfg, bool official)
    {
        // 官服的 miniloader 兜底已经收进 ResolveOfficial，这里不再单独判一次
        var exe = official ? LauncherFinder.ResolveOfficial(cfg) : LauncherFinder.Resolve(cfg);

        if (exe is null || !File.Exists(exe))
            throw new FileNotFoundException($"找不到启动器：{exe}");

        if (official)
        {
            ProcessLauncher.Start(exe, Path.GetDirectoryName(exe), newConsole: false);
            return;
        }

        // 私服：935 启动器每次启动都会用内嵌官服 CA 包重写 Launcher\cacert.pem，
        // 信任链只认这个文件，所以启动前把私服 CA 补进去并锁住（详见 ClientGuard 顶部注释）。
        ClientGuard.ReleaseCacert();
        var drift = ClientGuard.Probe(cfg);
        if (drift.Any) ClientGuard.Repair(cfg);
        var held = ClientGuard.HoldCacert(cfg);

        var pid = ProcessLauncher.Start(exe, Path.GetDirectoryName(exe), newConsole: false);

        // 锁必须活到启动器退出为止（它随时可能重写 cacert.pem）；进程没了就放手，
        // 否则文件一直被占着，用户手动更新/修复会写不进去。
        if (held) _ = Task.Run(() =>
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                p.WaitForExit();
            }
            catch (Exception ex) { LogService.Current?.Warn("等待启动器退出失败：" + ex.Message); }
            finally { ClientGuard.ReleaseCacert(); }
        });
    }
}
