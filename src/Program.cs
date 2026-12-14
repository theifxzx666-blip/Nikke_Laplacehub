using System;
using System.IO;
using System.Text;
using System.Windows;
using Velopack;

namespace Laplacehub;

/// <summary>
/// 入口（B11-P2）：Velopack 的安装/更新/卸载钩子必须在 WPF 初始化之前跑。
/// 非安装版（便携 exe）下 VelopackApp.Run() 是空操作，不影响现有便携用法。
///
/// CHG-82：换机器「双击完全没反应」的兜底。
/// 以前三处异常钩子都挂在 App.OnStartup 里 —— 一旦进程死在「Main → Velopack → WPF 初始化」
/// 这一段，钩子还没挂上、日志一行没有，用户侧看到的就是双击毫无反应，连报错都拿不到。
/// 现在：① boot 记录提前到 Main 第一行（无论成败先落盘）；② Velopack 与 App 构造包进 try/catch，
/// 失败弹 MessageBox 并写日志；③ 新增 --diag-info，免界面自检（换机器排障用）。
/// </summary>
public static class Program
{
    static string? _logFile;

    /// <summary>启动痕迹文件：优先 exe 同目录 logs\startup.log，不可写时退 %LOCALAPPDATA%，再退 %TEMP%。</summary>
    static string LogFile()
    {
        if (_logFile is not null) return _logFile;
        foreach (var dir in new[]
                 {
                     Path.Combine(AppContext.BaseDirectory, "logs"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Laplacehub", "logs"),
                     Path.Combine(Path.GetTempPath(), "Laplacehub-logs")
                 })
        {
            try
            {
                Directory.CreateDirectory(dir);
                var probe = Path.Combine(dir, ".w");
                File.WriteAllText(probe, "1");
                File.Delete(probe);
                return _logFile = Path.Combine(dir, "startup.log");
            }
            catch { /* 该目录不可写，换下一个 */ }
        }
        return _logFile = Path.Combine(Path.GetTempPath(), "laplacehub-startup.log");
    }

    internal static void Trace(string tag, string? detail = null)
    {
        try
        {
            var p = LogFile();
            try { if (File.Exists(p) && new FileInfo(p).Length > 512 * 1024) File.Delete(p); } catch { /* 轮转失败就继续追加 */ }
            File.AppendAllText(p,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {tag}{(detail is null ? "" : " · " + detail)}{Environment.NewLine}",
                Encoding.UTF8);
        }
        catch { /* 日志失败不影响启动（I2 统一标注） */ }
    }

    /// <summary>免界面自检正文：排障时让对方把 logs\diag.txt 发回来。</summary>
    static string Diag()
    {
        var sb = new StringBuilder();
        void Add(string k, string? v) => sb.AppendLine($"{k}: {v}");
        Add("time", DateTime.Now.ToString("O"));
        Add("version", typeof(Program).Assembly.GetName().Version?.ToString());
        Add("os", Environment.OSVersion.VersionString);
        Add("osBuild", Environment.OSVersion.Version.Build.ToString());
        Add("x64Process", Environment.Is64BitProcess.ToString());
        Add("x64OS", Environment.Is64BitOperatingSystem.ToString());
        Add("baseDir", AppContext.BaseDirectory);
        Add("exe", Environment.ProcessPath);
        Add("logFile", LogFile());
        Add("temp", Path.GetTempPath());
        Add("tempWritable", TryWrite(Path.GetTempPath()).ToString());
        Add("baseWritable", TryWrite(AppContext.BaseDirectory).ToString());
        Add("bundleExtractDir", Environment.GetEnvironmentVariable("DOTNET_BUNDLE_EXTRACT_BASE_DIR") ?? "(default)");
        Add("patchDirExists", Directory.Exists(Path.Combine(AppContext.BaseDirectory, "补丁")).ToString());
        Add("docsDirExists", Directory.Exists(Path.Combine(AppContext.BaseDirectory, "docs")).ToString());
        Add("filesInDir", Directory.Exists(AppContext.BaseDirectory)
            ? Directory.GetFiles(AppContext.BaseDirectory).Length.ToString() : "n/a");
        // CHG-84：「双击没反应」有一半是「单实例锁被一个没有窗口的残留进程占着」，
        // 光看文件齐不齐查不出来 —— 把同名进程和锁状态一起写进诊断。
        Add("sameNameProcs", SameName());
        Add("singleMutexFree", MutexFree().ToString());
        return sb.ToString();
    }

    static string SameName()
    {
        try
        {
            var me = Environment.ProcessId;
            var items = new List<string>();
            foreach (var p in System.Diagnostics.Process.GetProcessesByName("Laplacehub"))
            {
                try
                {
                    var mark = p.Id == me ? "(self)" : "";
                    var win = p.MainWindowHandle == IntPtr.Zero ? "no-window" : "windowed";
                    items.Add($"pid={p.Id}{mark} {win} start={p.StartTime:HH:mm:ss}");
                }
                catch { items.Add($"pid={p.Id} (已退出?)"); }
                finally { try { p.Dispose(); } catch { /* ignore */ } }
            }
            return items.Count == 0 ? "(none)" : string.Join(" | ", items);
        }
        catch (Exception ex) { return "err:" + ex.Message; }
    }

    static bool MutexFree()
    {
        try
        {
            if (Mutex.TryOpenExisting("Laplacehub.SingleInstance", out var m))
            {
                m.Dispose();
                return false;
            }
            return true;
        }
        catch { return true; }
    }

    static bool TryWrite(string dir)
    {
        try
        {
            var p = Path.Combine(dir, ".lh-probe");
            File.WriteAllText(p, "1");
            File.Delete(p);
            return true;
        }
        catch { return false; }
    }

    [STAThread]
    public static void Main(string[] args)
    {
        // 第一行就落盘：之后无论在哪一步死掉，都能确认「进程起来过、死在哪一段」
        Trace("boot", $"v{typeof(Program).Assembly.GetName().Version} pid={Environment.ProcessId} os={Environment.OSVersion.VersionString} dir={AppContext.BaseDirectory}");

        // Main 阶段的兜底（App.OnStartup 里那三处要更晚才挂得上）
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Trace("AppDomain", (e.ExceptionObject as Exception)?.ToString() ?? "(null)");
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Trace("Task", e.Exception.ToString());
            e.SetObserved();
        };

        // 免界面自检：Laplacehub.exe --diag-info → logs\diag.txt
        if (args.Length >= 1 && args[0].Equals("--diag-info", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var target = Path.Combine(Path.GetDirectoryName(LogFile())!, "diag.txt");
                File.WriteAllText(target, Diag(), Encoding.UTF8);
                Trace("diag-written", target);
            }
            catch (Exception ex) { Trace("diag-failed", ex.Message); }
            return;
        }

        try
        {
            // 分段留痕 + 超时护栏：1.40.15 上实测到 `VelopackApp.Build()` 在部分机器/发布产物上
            // 会长时间不返回（进程活着、CPU 0、界面永远不出来 —— 用户看到的就是「双击没反应」）。
            // 便携运行根本不需要 Velopack 钩子，所以最多等 8 秒：超时就记一条并继续起界面。
            var veloTask = Task.Run(() =>
            {
                var v = VelopackApp.Build();
                v.Run();
            });
            if (!veloTask.Wait(TimeSpan.FromSeconds(8)))
                Trace("velopack-timeout", "8s 内未返回，跳过 Velopack 钩子继续启动（便携模式不需要它）");
            else if (veloTask.IsFaulted)
                Trace("velopack-failed", veloTask.Exception?.GetBaseException().ToString());
            else
                Trace("velopack-ok");

            var app = new App();
            app.InitializeComponent();
            app.Run();
            Trace("exit-normal");
        }
        catch (Exception ex)
        {
            Trace("fatal", ex.ToString());
            try
            {
                MessageBox.Show(
                    "Laplacehub 启动失败：\r\n" + ex.Message + "\r\n\r\n日志：\r\n" + LogFile(),
                    "Laplacehub", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch { /* 连弹窗都失败时只剩日志（I2 统一标注） */ }
        }
    }
}
