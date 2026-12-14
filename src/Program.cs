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

    static void Trace(string tag, string? detail = null)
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
        return sb.ToString();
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
            VelopackApp.Build().Run();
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
