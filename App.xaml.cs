using System.Windows;
using System.Windows.Threading;
using NikkeGm.Core;
using NikkeGm.Services;
using NikkeGm.Views;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace NikkeGm;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) => TryLog("AppDomain", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) => TryLog("Task", args.Exception);

        // 离线自检：不开界面、不联网，验证核心逻辑并写报告
        if (e.Args.Contains("--selftest", StringComparer.OrdinalIgnoreCase))
        {
            int code = SelfTest.Run(null);
            Environment.ExitCode = code;
            Shutdown();
            return;
        }

        // 调试开关：强制走「实色兜底」分支，用于在支持 Mica 的机器上验证兜底样式
        if (e.Args.Contains("--force-solid", StringComparer.OrdinalIgnoreCase))
            BackdropService.ForceSolid = true;

        try
        {
            AppServices.Init();
            ThemeService.Apply(AppServices.Settings.Theme);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show("初始化失败：\n" + ex.Message, "NIKKE GM", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            Shutdown();
            return;
        }

        // 快捷登录：能自动登录就不弹窗。
        // --skip-login 仅用于开发期在没有服务端时查看界面，正常启动不会走到。
        bool skipLogin = e.Args.Contains("--skip-login", StringComparer.OrdinalIgnoreCase);

        bool ok = skipLogin;
        string autoMessage = "";
        if (!skipLogin)
        {
            var (autoOk, autoMsg) = await LoginWindow.TryAutoLoginAsync();
            ok = autoOk;
            autoMessage = autoMsg;
        }

        if (!ok && !skipLogin)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ok = LoginWindow.ShowAndLogin(null, autoMessage);
        }

        if (!ok)
        {
            Shutdown();
            return;
        }

        ShutdownMode = ShutdownMode.OnMainWindowClose;

        var shell = new ShellWindow();
        MainWindow = shell;
        shell.Show();

        AppServices.Log.Info($"就绪 · {AppServices.Names.Count} 条名称字典");
        AppServices.Log.Info("背景：" + BackdropService.Describe());

        // 预载入：后台静默进行，不阻塞界面；已有缓存时零网络请求
        if (AppServices.Settings.AutoPreload)
            _ = shell.PreloadAsync();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        TryLog("Dispatcher", e.Exception);
        AppServices.Log?.Error("未处理异常：" + e.Exception.Message);
        e.Handled = true;
    }

    private static void TryLog(string source, Exception? ex)
    {
        try
        {
            string dir = SettingsStore.Dir;
            Directory.CreateDirectory(dir);
            File.AppendAllText(
                Path.Combine(dir, "error.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {source}: {ex}\r\n\r\n");
        }
        catch
        {
            // 日志失败不影响程序
        }
    }
}
