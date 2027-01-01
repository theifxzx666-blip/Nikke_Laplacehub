using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Laplacehub.Services;

namespace Laplacehub.Core;

/// <summary>
/// 服务端宿主：拉起 EpinelPS，接管 stdout/stderr，增量写日志文件。
///
/// 为什么不用 Process.Start 起一个黑框：
///   1) 黑框一闪而过时看不到报错，用户只能干等 90 秒超时；
///   2) 控制台窗口被误关，服务就没了，界面还显示「运行中」。
///
/// 为什么不用 cmd /c "echo N| EpinelPS.exe"：
///   多转一手 cmd 之后，服务端的输出会挂在 cmd 的管道上，拿到的顺序和编码都不可靠。
///   这里直接起进程、重定向三条流，启动时往 stdin 写一个 N，兼容旧服务端的
///   Continue (Y/N)? 检查，stdout 一路进面板和日志文件。
/// </summary>
public sealed class ServerHost
{
    public static ServerHost Shared { get; } = new();

    /// <summary>控制台颜色转义（Spectre/ANSI）在自定义面板里画不出来，先剥掉。</summary>
    static readonly Regex Ansi = new(@"\x1B\[[0-9;?]*[ -/]*[@-~]", RegexOptions.Compiled);

    readonly object _gate = new();

    Process? _proc;
    ServerLogWriter? _writer;
    int _pid;
    bool _running;
    bool _owned;
    bool _exitReported;

    /// <summary>服务端每来一行（已去掉 ANSI 和行尾）。在线程池线程上触发。</summary>
    public event Action<string>? LineReceived;

    /// <summary>服务端退出，参数是退出码（拿不到就是 null）。在线程池线程上触发。</summary>
    public event Action<int?>? Exited;

    /// <summary>运行状态变化，界面用来刷新状态卡。</summary>
    public event Action? StateChanged;

    public bool OwnedRunning
    {
        get { lock (_gate) return _owned && _running; }
    }

    public int Pid
    {
        get { lock (_gate) return _pid; }
    }

    /// <summary>最近一次由本工具拉起的服务端退出码（没退出过 / 拿不到为 null）。</summary>
    public int? LastExitCode { get; private set; }

    public string? LogFile
    {
        get { lock (_gate) return _writer?.CurrentFile; }
    }

    /// <summary>
    /// 启动服务端。已经由本工具拉起且还在跑时直接返回原 PID。
    /// 抛 EnvException 表示起不来；调用方负责等端口。
    /// </summary>
    public int Start(AppConfig cfg)
    {
        var exe = cfg.ServerExePath;
        if (exe is null || !File.Exists(exe))
            throw new EnvException($"找不到私服服务端：{exe}");

        lock (_gate)
        {
            if (_owned && _running) return _pid;
        }

        var dir = Path.GetDirectoryName(exe)!;
        var logDir = ConfigStore.LogDir;

        var psi = new ProcessStartInfo
        {
            FileName = exe,
            WorkingDirectory = dir,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            // EpinelPS 是 .NET 程序，重定向后按 UTF-8 输出；中文日志才不会变问号
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        p.OutputDataReceived += (_, e) => { if (e.Data is not null) Emit(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data is not null) Emit(e.Data); };
        p.Exited += (_, _) => OnExited(p);

        if (!p.Start())
            throw new EnvException("服务端进程没有启动起来。");

        lock (_gate)
        {
            _proc = p;
            _pid = p.Id;
            _running = true;
            _owned = true;
            _exitReported = false;
            LastExitCode = null;

            _writer?.Dispose();
            _writer = new ServerLogWriter(logDir, cfg.ServerLogMaxMB);
            _writer.Write($"===== 工作台接管服务端输出 {DateTime.Now:yyyy-MM-dd HH:mm:ss}（PID {_pid}）=====");
        }

        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        // 旧服务端会问 Continue (Y/N)?；服务端已经改成默认不检查更新了，
        // 这一句就算没人读也只是躺在 stdin 缓冲区里，不会影响运行。
        try
        {
            p.StandardInput.WriteLine("N");
            p.StandardInput.Flush();
        }
        catch { /* stdin 被服务端关掉不算错误 */ }

        // 极快失败（比如 443 被占）时 Exited 可能在 _proc 赋值之前就触发，
        // 那样事件会被 ReferenceEquals 挡掉，这里补一次判活。
        try
        {
            if (p.HasExited) OnExited(p);
        }
        catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }

        StateChanged?.Invoke();
        LogService.Current?.Info($"SRV-0001 服务端已启动 PID {_pid}（{dir}）", "server started");
        return _pid;
    }

    void Emit(string raw)
    {
        var line = DiagnosticsService.CleanLog(Ansi.Replace(raw, "").TrimEnd());

        ServerLogWriter? writer;
        lock (_gate) writer = _writer;

        try { writer?.Write(line); } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
        LineReceived?.Invoke(line);
    }

    void OnExited(Process p)
    {
        int? code = null;
        try { code = p.ExitCode; } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }

        ServerLogWriter? writer;
        lock (_gate)
        {
            // 只认当前这一棵进程；重启后旧进程的退出事件要忽略
            if (_exitReported || !ReferenceEquals(p, _proc)) return;
            _exitReported = true;
            _running = false;
            LastExitCode = code;
            writer = _writer;
            _writer = null;
        }

        try { writer?.Dispose(); } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }

        // 主动结束（「一键结束」/ 装包前停服 / 关工作台）也会让 ExitCode = -1。
        // 以前一律 Warn，日志里就变成「服务端已退出（exit -1）」满天飞，真正的崩溃反而看不见。
        var byUs = (DateTime.Now - ServerProcess.LastStopAt).TotalSeconds < 10;

        if (byUs)
            LogService.Current?.Info(
                $"服务端已停止（按请求结束，exit {code?.ToString() ?? "?"}）", "server stopped on request");
        else
            LogService.Current?.Warn(
                code is null ? "SRV-0002 服务端已退出（未拿到退出码）" : $"SRV-0002 服务端已退出（exit {code}）",
                "SRV-0002", "server exited");
        Exited?.Invoke(code);
        StateChanged?.Invoke();
    }

    /// <summary>只停自己拉起的那一个。外部启动的服务端不碰。</summary>
    public void StopOwned(int timeoutMs = 5000)
    {
        Process? p;
        lock (_gate) p = _owned ? _proc : null;
        if (p is null) return;

        try
        {
            if (!p.HasExited)
            {
                ServerProcess.MarkStopRequested();
                p.Kill(entireProcessTree: true);
            }
            p.WaitForExit(timeoutMs);
        }
        catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
    }

    /// <summary>按完整路径找正在运行的 EpinelPS（不管是本工具还是 bat 拉起的）。</summary>
    public static ProcInfo? FindRunning(AppConfig cfg)
    {
        var exe = cfg.ServerExePath;
        if (exe is null) return null;

        var name = Path.GetFileNameWithoutExtension(exe);
        if (string.IsNullOrEmpty(name)) return null;

        foreach (var p in Process.GetProcessesByName(name))
        {
            try
            {
                var path = p.MainModule?.FileName;
                if (!string.IsNullOrEmpty(path)
                    && string.Equals(path, exe, StringComparison.OrdinalIgnoreCase))
                    return new ProcInfo(p.Id, p.ProcessName, path);
            }
            catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
            finally { p.Dispose(); }
        }
        return null;
    }
}
