using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Diagnostics;
using System.Threading;
using System.Windows.Threading;
using Laplacehub.Core;
using Laplacehub.Services;
using Laplacehub.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace Laplacehub;

public partial class App : Application
{
    static Mutex? _singleMutex;
    static ServiceProvider? _services;
    public static string? UpdatedFrom { get; private set; }
    public static string? RolledBackTo { get; private set; }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _services?.Dispose(); } catch { /* ignore: 退出阶段释放失败忽略 */ }

        try
        {
            var cfg = ConfigStore.Load();
            if (cfg is { GmClearOnExit: true, GmPassword.Length: > 0 })
            {
                cfg.GmPassword = "";
                ConfigStore.Save(cfg);
            }
        }
        catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
        try { _singleMutex?.ReleaseMutex(); } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
        _singleMutex?.Dispose();
        base.OnExit(e);
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 关窗即退出这件事要等主窗口真的建好再开。首次向导也是进程里第一个窗口，
        // WPF 会把它认成 MainWindow —— 向导点「下一步」一关，整个程序跟着退出（2026-12-12 报的闪退）。
        // 所以在建 ShellWindow 之前一律用 OnExplicitShutdown，退出由代码显式调 Shutdown()。
        try { ShutdownMode = ShutdownMode.OnExplicitShutdown; } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }

        // 隐藏环境修复 CLI：一次 UAC 干完 hosts + 证书，然后直接退出。
        if (e.Args.Length >= 2 && e.Args[0].Equals("--env-fix", StringComparison.OrdinalIgnoreCase))
        {
            var mode = e.Args[1].ToLowerInvariant();
            var logPath = Path.Combine(Path.GetTempPath(), "laplacehub-envfix.log");
            try
            {
                var cfg = ConfigStore.Load() ?? new AppConfig();
                var lines = new List<string> { $"mode={mode}", $"elevated={Elevation.IsElevated()}", $"time={DateTime.Now:O}" };
                var status = EnvController.Check(cfg);
                if (mode is "hosts" || (mode == "all" && !status.HostsBlock)) lines.Add("hosts=" + HostsManager.Enable(cfg, CloudCdn.Resolve(cfg)?.Ip,
                    NetProxy.Current().Proxy is not null));
                if (mode is "cert" || (mode == "all" && !status.CaInstalled)) lines.Add("cert=" + CertManager.Install(cfg));
                lines.Add("ok=true");
                File.WriteAllLines(logPath, lines);
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                try { File.WriteAllLines(logPath, new[] { $"mode={mode}", "ok=false", ex.ToString() }); } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
                Environment.Exit(1);
            }
            return;
        }
        // 验收入口：直接打开某个窗口，配合 LH_WINDOW_SHOT 截图后自动退出。
        //   set LH_WINDOW_SHOT=%TEMP%\hosts.png && Laplacehub.exe --ui hosts
        //   set LH_WINDOW_SHOT=%TEMP%\player.png && Laplacehub.exe --ui player
        //   set LH_WINDOW_SHOT=%TEMP%\login.png && Laplacehub.exe --ui login
        //   LH_THEME=dark/light 指定主题；LH_FORCE_SOLID=1 模拟 Win10 实色兜底（Mica 机器上
        //   RenderTargetBitmap 抓不到 DWM 合成层，透明窗口截出来全是假白色，实色分支才截得真）。
        // 不开主界面、不加载业务，只为了看排版（卡片被压成缝这类问题截图一眼就能看出来）。
        // login/hosts 之外没有业务窗口可以独立打开 —— ShellWindow 依赖完整初始化，走正常启动。
        if (e.Args.Length >= 2 && e.Args[0].Equals("--ui", StringComparison.OrdinalIgnoreCase))
        {
            // 深色验收：LH_THEME=dark/light 可指定主题，缺省跟随配置（登录窗深色异常要在深色下看）。
            try
            {
                var theme = Environment.GetEnvironmentVariable("LH_THEME");
                if (string.IsNullOrWhiteSpace(theme)) theme = ThemeService.Dark;
                ThemeService.Apply(theme);
            }
            catch { /* 验收路径，主题失败不阻塞 */ }
            if (Environment.GetEnvironmentVariable("LH_FORCE_SOLID") == "1")
                BackdropService.ForceSolid = true;

            if (e.Args[1].Equals("workspace", StringComparison.OrdinalIgnoreCase))
            {
                var workspace = new Views.FirstRunWindow(null);
                Views.UiShot.Arm(workspace);
                workspace.ShowDialog();
                Shutdown();
                return;
            }

            // LoginWindow 等业务窗口要读设置/日志服务：无 DI 的轻初始化（与单测同路径）。
            try { AppServices.Init(); } catch { /* 验收路径失败不阻塞 */ }

            if (e.Args[1].Equals("ace", StringComparison.OrdinalIgnoreCase))
            {
                var aceWindow = new Window
                {
                    Title = "ACE 处理",
                    Width = 1100,
                    Height = 760,
                    Content = new Laplacehub.Views.AcePage()
                };
                aceWindow.Show();
                Laplacehub.Views.UiShot.Arm(aceWindow);
                return;
            }

            if (e.Args[1] is "downloads" or "downloads-empty" && ConfigStore.Portable &&
                ConfigStore.Load()?.OfflineMode == true && Environment.GetEnvironmentVariable("LH_WINDOW_SHOT") != null)
            {
                if (e.Args[1] == "downloads")
                {
                    foreach (var (kind, title, percent) in new[] { (JobKind.Self, "工作台更新", 100), (JobKind.Server, "服务端安装", 36), (JobKind.Client, "客户端更新", 72) })
                    {
                        if (!JobManager.TryStart(kind, title, out var task)) continue;
                        task.SetStep("版本清单核对完成");
                        task.SetStep(percent == 100 ? "已校验安装包" : "正在下载资源包");
                        task.Report(percent);
                        if (percent == 100) task.Dispose();
                    }
                }
                var preview = new Window { Width = 1070, Height = 750, Content = new Features.Downloads.DownloadsPage() };
                preview.SetResourceReference(Window.BackgroundProperty, "WindowBg");
                preview.Show();
                Views.UiShot.Arm(preview, 900);
                return;
            }

            if (e.Args[1] == "shell" && ConfigStore.Portable &&
                ConfigStore.Load()?.OfflineMode == true)
            {
                var demo = new ShellWindow();
                demo.Show();
                Views.UiShot.Arm(demo, 1500);
                return;
            }

            if (e.Args[1] == "arena-assets" && ConfigStore.Portable &&
                ConfigStore.Load()?.OfflineMode == true && Environment.GetEnvironmentVariable("LH_WINDOW_SHOT") is string report)
            {
                var browser = new Microsoft.Web.WebView2.Wpf.WebView2();
                var preview = new Window { Width = 960, Height = 680, Content = browser };
                preview.Loaded += async (_, _) =>
                {
                    try
                    {
                        var env = await Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(null,
                            Path.Combine(AppContext.BaseDirectory, "ArenaPreview"));
                        await browser.EnsureCoreWebView2Async(env);
                        var core = browser.CoreWebView2;
                        Features.Arena.ArenaAssets.Attach(core, env, "assets.example");
                        var done = new TaskCompletionSource<bool>();
                        core.NavigationCompleted += (_, result) => done.TrySetResult(result.IsSuccess);
                        core.Navigate("https://assets.example/index.html");
                        await done.Task.WaitAsync(TimeSpan.FromSeconds(12));
                        var result = await core.ExecuteScriptAsync("JSON.stringify([Object.keys(D).length, D['dorothy-goddess'].name, D.eyeri.name,document.styleSheets.length,typeof showArt])");
                        File.WriteAllText(report + ".txt", result);
                    }
                    catch (Exception ex) { File.WriteAllText(report + ".txt", ex.ToString()); }
                    finally { browser.Dispose(); Shutdown(); }
                };
                preview.Show();
                return;
            }

            if (e.Args[1] is "launch" or "archive" or "gm" or "events" or "resources" or "calendar" or "pools" or "museum")
            {
                var demo = new Window
                {
                    Title = "Laplacehub", Width = 1100, Height = 780,
                    Content = e.Args[1] == "museum" ? new Features.Museum.MuseumPage() : e.Args[1] == "calendar" ? new Features.Calendar.CalendarPage() : e.Args[1] == "pools" ? new Views.GachaPage() : e.Args[1] == "events" ? new Views.EventsView() : e.Args[1] is "gm" or "resources" ? new Views.CommandsView() : e.Args[1] == "launch" ? new Views.LaunchPage() : new Views.ArchiveView()
                };
                demo.SetResourceReference(Window.BackgroundProperty, "WindowBg");
                demo.Show();
                if (e.Args[1] == "resources" && demo.Content is Views.CommandsView gm)
                {
                    gm.Pages.SelectedIndex = 1;
                    gm.ResourceQuery.Text = "桃乐丝：女神";
                }
                Views.UiShot.Arm(demo, 1200);
                return;
            }

            if (e.Args[1].Equals("logs", StringComparison.OrdinalIgnoreCase))
            {
                var panel = new Views.LogPanel();
                panel.SelectTab(1);
                var preview = new Window { Title = "EpinelPS 日志", Width = 1040, Height = 540, Content = panel };
                preview.SetResourceReference(Window.BackgroundProperty, "GlassPanel");
                preview.Show();
                Views.UiShot.Arm(preview, 1800);
                return;
            }

            if (e.Args[1].Equals("player", StringComparison.OrdinalIgnoreCase))
            {
                // 玩家数据页（含单角色养成卡片）验收：Loaded 后会自动读取存档并选中首个账号，只读不写。
                var playerWindow = new Window
                {
                    Title = "玩家数据",
                    Width = 1180,
                    Height = 920,
                    Content = new Laplacehub.Views.PlayerDataPage()
                };
                playerWindow.Show();
                Laplacehub.Views.UiShot.Arm(playerWindow, 1500);
                return;
            }

            Window window = e.Args[1].ToLowerInvariant() switch
            {
                "hosts" => new Laplacehub.Views.HostsWindow(),
                "startup" => new StartupCard(),
                "login" => new Laplacehub.Views.LoginWindow(),
                _ => new Laplacehub.Views.HostsWindow()
            };
            window.Show();
            if (window is StartupCard startupDemo) { startupDemo.Enter.IsEnabled = true; startupDemo.ShowProgress(2); UiShot.Arm(startupDemo); }
            return;
        }

        // hosts 选优自检（HS-01 的验证入口）：把每个域名的候选表打出来，不写 hosts、不开界面。
        // 用户报「又卡在 4/7」时，一条命令就能分清是延迟高、证书不对、还是根本没有吞吐。
        //
        //   Laplacehub.exe --host-plan                只测 cloud
        //   Laplacehub.exe --host-plan --intl          测国际服全部域名（官服模式用）
        //   Laplacehub.exe --host-plan %TEMP%\hp.log   指定输出位置
        if (e.Args.Length >= 1 && e.Args[0].Equals("--host-plan", StringComparison.OrdinalIgnoreCase))
        {
            var outPath = e.Args.Skip(1).FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal))
                          ?? Path.Combine(Path.GetTempPath(), "laplacehub-hostplan.log");
            var lines = new List<string> { $"time={DateTime.Now:O}" };
            var code = 0;
            try
            {
                var cfg = ConfigStore.Load() ?? new AppConfig();
                var intl = e.Args.Any(a => a.Equals("--intl", StringComparison.OrdinalIgnoreCase));
                IReadOnlyList<(string Domain, string Role)> targets = intl
                    ? HostCatalog.IntlTargets
                    : new List<(string Domain, string Role)> { (CloudCdn.Host, HostCatalog.RoleCdn) };

                // 先跑一遍「点玩私服时实际会怎么做」：它是唯一会考虑代理的地方。
                // 输出的 source 有三种：picked（钉实测最优）/ proxy（不钉，走代理）/ hosts（沿用）。
                lines.Add("proxy=" + NetProxy.Describe());
                lines.Add("resolve=" + (CloudCdn.Resolve(cfg, s => lines.Add("resolve.log " + s)) is { } pin
                    ? $"source={pin.Source} ip={(pin.Ip.Length == 0 ? "(不写)" : pin.Ip)} {pin.Detail}"
                    : "null（探不到可用地址，只写 lobby 段）"));

                // CLI 是排障入口：必须看到本机此刻的真实线路，不认 12 小时缓存。
                var plan = HostPlanBuilder.Build(targets, cfg, s => lines.Add("log " + s), withSpeed: true,
                    allowCache: false);
                lines.Add("verdict=" + plan.Verdict);
                foreach (var p in plan.Picks)
                {
                    lines.Add($"[{p.Domain}] role={p.Role} best={p.Ip ?? "无"} {p.Summary}");
                    foreach (var r in p.Rows)
                    {
                        var speed = r.Kbps is { } k ? $"{k / 1024.0:N1} MB/s" : "-";
                        lines.Add($"    {r.Ip,-16} {(r.LatencyMs?.ToString() ?? "-"),-6} {r.CertText,-6} {r.Source,-10} {speed,-10} {r.Note}");
                    }
                }
                lines.Add("ok=true");
            }
            catch (Exception ex)
            {
                lines.Add("ok=false");
                lines.Add(ex.ToString());
                code = 1;
            }
            try { File.WriteAllLines(outPath, lines); } catch (Exception ex) { Console.WriteLine(ex); }
            Environment.Exit(code);
            return;
        }

        // 更新检查自检（UP-02 的验证入口）：解析代理出口 → 逐通道实测 → 跑一次真实检查 → 写文件后退出。
        // 不开界面、不联网（除非 --net-check 就是来联网的），排查「为什么更新检查报错」时一条命令出结论。
        if (e.Args.Length >= 1 && e.Args[0].Equals("--net-check", StringComparison.OrdinalIgnoreCase))
        {
            var outPath = e.Args.Length >= 2 && !e.Args[1].StartsWith("--", StringComparison.Ordinal)
                ? e.Args[1]
                : Path.Combine(Path.GetTempPath(), "laplacehub-netcheck.log");
            var lines = new List<string> { $"time={DateTime.Now:O}", "proxy=" + NetProxy.Describe() };
            // 大包下载按宿主分流：GitHub 走代理、国内镜像直连。三个样例各打一行，肉眼可核对。
            lines.Add("route github   =" + NetProxy.DescribeRoute(
                "https://github.com/theifxzx666-blip/Nikke_Laplacehub/releases/download/client-155.6.11/client-base-155.6.11.zip.001"));
            lines.Add("route ghfast   =" + NetProxy.DescribeRoute("https://ghfast.top/https://github.com/x/y.zip"));
            lines.Add("route mirror   =" + NetProxy.DescribeRoute("https://gh-proxy.com/https://github.com/x/y.zip"));
            var code = 0;
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                foreach (var channel in await NetDiagnostics.ProbeAsync(cts.Token))
                    lines.Add($"channel {channel.Name} {(channel.Ok ? "OK" : "FAIL")} {channel.Detail}");
                var status = await VelopackUpdateService.CheckAsync(cts.Token);
                lines.Add($"velopack installed={status.Installed} hasUpdate={status.HasUpdate} current={status.Current} latest={status.Latest}");
                if (status.Error is { } err) lines.Add("velopack.error=" + err);
                foreach (var line in status.Channels) lines.Add("velopack.channel " + line);
                if (status.Advice is { } advice) lines.Add("velopack.advice=" + advice);
                lines.Add("ok=true");
            }
            catch (Exception ex)
            {
                lines.Add("ok=false");
                lines.Add(ex.ToString());
                code = 1;
            }
            try { File.WriteAllLines(outPath, lines); } catch (Exception ex) { Console.WriteLine(ex); }
            Environment.Exit(code);
            return;
        }

        // 提权后重跑「玩官服」：UAC 进程里摘 hosts / 卸证书 / 拉起官方启动器，然后退出。
        // 主进程拿到 0 就当已切完；非 0 读 laplacehub-goofficial.log 里的正文再报错。
        if (Array.Exists(e.Args, a => a.Equals("--elevated-go-official", StringComparison.OrdinalIgnoreCase)))
        {
            var logPath = Path.Combine(Path.GetTempPath(), "laplacehub-goofficial.log");
            var lines = new List<string> { $"elevated={Elevation.IsElevated()}", $"time={DateTime.Now:O}" };
            try
            {
                var cfg = ConfigStore.Load() ?? new AppConfig();
                EnvController.GoOfficial(cfg, m => lines.Add(m));
                lines.Add("ok=true");
                File.WriteAllLines(logPath, lines);
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                lines.Add("ok=false");
                lines.Add(ex.ToString());
                try { File.WriteAllLines(logPath, lines); } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
                Environment.Exit(1);
            }
            return;
        }
        // updater 分支必须在配置/单实例之前；父进程退出后由这里完成替换。
        if (e.Args.Length >= 5 && e.Args[0].Equals("--apply-update", StringComparison.OrdinalIgnoreCase))
        {
            int code;
            try { code = SelfUpdater.ApplyUpdate(e.Args[1], e.Args[2], int.Parse(e.Args[3]), e.Args[4]); }
            catch (Exception ex) { code = 1; try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "Laplacehub-update", "updater-crash.log"), ex + "\r\n"); } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ } }
            Environment.Exit(code);
            return;
        }
        if (e.Args.Length >= 5 && e.Args[0].Equals("--apply-rollback", StringComparison.OrdinalIgnoreCase))
        {
            int code;
            try { code = SelfUpdater.ApplyRollback(e.Args[1], e.Args[2], int.Parse(e.Args[3]), e.Args[4]); }
            catch (Exception ex) { code = 1; try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "Laplacehub-update", "rollback-crash.log"), ex + "\r\n"); } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ } }
            Environment.Exit(code);
            return;
        }
        // 补丁自检：--patch-check / --patch-apply <installDir> [manifestUrl]
        if (e.Args.Length >= 2 &&
            (e.Args[0].Equals("--patch-check", StringComparison.OrdinalIgnoreCase) ||
             e.Args[0].Equals("--patch-apply", StringComparison.OrdinalIgnoreCase)))
        {
            int code;
            try
            {
                var mf = e.Args.Length >= 3 ? e.Args[2] : null;
                code = await PatchSmoke.RunAsync(e.Args[0].TrimStart('-'), e.Args[1], mf);
            }
            catch (Exception ex)
            {
                try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "laplacehub-patch-crash.log"), ex + Environment.NewLine); } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
                code = 3;
            }
            Environment.Exit(code);
            return;
        }
        // 无人值守导出诊断包：--diag-export <zipPath>（界面起不来时也能把现场留下）
        if (e.Args.Length >= 2 && e.Args[0].Equals("--diag-export", StringComparison.OrdinalIgnoreCase))
        {
            int code = 0;
            try
            {
                var zipPath = DiagnosticsService.Export(e.Args[1]);
                Console.WriteLine("diagnostics: " + zipPath);
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
                code = 1;
            }
            Environment.Exit(code);
            return;
        }
        // 沙箱自检：--client-smoke <manifestUrl> <installDir>
        if (e.Args.Length >= 3 && e.Args[0].Equals("--client-smoke", StringComparison.OrdinalIgnoreCase))
        {
            int code;
            try { code = await ClientSmoke.RunAsync(e.Args[1], e.Args[2]); }
            catch (Exception ex)
            {
                try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "laplacehub-smoke-crash.log"), ex + Environment.NewLine); } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
                Console.WriteLine(ex);
                code = 3;
            }
            Environment.Exit(code);
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            var ex = args.ExceptionObject as Exception;
            TryLog("AppDomain", ex);
            DiagnosticsService.WriteCrash("AppDomain", ex);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            // UP-01：未观察的 Task 异常以前会被 finalizer 重抛，落成 crash-*-Task.json，
            // 看起来像「工作台崩了」，实际只是某次网络请求的 Task 没人 await（Velopack 内部就有一条）。
            // 这里统一记日志并标记已观察：真正的崩溃仍由 Dispatcher / AppDomain 两条路兜。
            TryLog("Task", args.Exception);
            args.SetObserved();
            try
            {
                // 2026-12-14 反馈「大量报错日志」：一天 132 条全是同一句话 ——
                // 测速/探测的 TCP 连接被取消时，Socket 抛「由于线程退出或应用程序请求，
                // 已中止 I/O 操作」，没人 await 就落进这里。这类是良性噪音，静默计数即可；
                if (IsBenignTaskNoise(args.Exception))
                {
                        return;
                }

                // AggregateException.Message 永远是那句「A Task's exception(s) were not observed…」，
                // 一个字都不说哪个 Task 炸了 —— 12-13 的日志里有 10 条这种，等于白记。
                // 取 Flatten 后的第一条真实异常 + 栈顶，才能定位。
                LogService.Current?.Warn("未观察的 Task 异常（已忽略，不影响界面）：" + DescribeTaskException(args.Exception),
                    "LOG-TASK", "unobserved task exception");
            }
            catch (Exception ex)
            {
                // 日志本身失败时只能放弃：这条已经在异常处理路径里，再抛会打断进程。
                System.Diagnostics.Debug.WriteLine(ex);
            }
        };

        // 离线自检：不开界面、不联网，验证核心逻辑并写报告
        if (e.Args.Contains("--selftest", StringComparer.OrdinalIgnoreCase))
        {
            int code = SelfTest.Run(e.Args.Length == 2 ? e.Args[1] : null);
            Environment.ExitCode = code;
            Shutdown();
            return;
        }

        // 单实例 + 旧版进程保护；--selftest / --shot 是诊断路径，不抢正式实例。
        var diagnostic = e.Args.Contains("--selftest", StringComparer.OrdinalIgnoreCase)
            || e.Args.Contains("--shot", StringComparer.OrdinalIgnoreCase)
            || e.Args.Contains("--ui-check", StringComparer.OrdinalIgnoreCase)
            || e.Args.Contains("--dialog-demo", StringComparer.OrdinalIgnoreCase)
            || e.Args.Contains("--hosts-demo", StringComparer.OrdinalIgnoreCase)
            || e.Args.Contains("--check-demo", StringComparer.OrdinalIgnoreCase)
            || e.Args.Contains("--firstrun-demo", StringComparer.OrdinalIgnoreCase);
        if (!diagnostic)
        {
            if (Process.GetProcessesByName("NikkeDualClient").Length > 0)
            {
                NativeInfo("Laplacehub", "旧版工作台还开着，请先关闭。\r\n\r\n旧版进程名：NikkeDualClient.exe；关掉它再启动 Laplacehub。");
                Shutdown();
                return;
            }

            _singleMutex = new Mutex(true, SingleMutexName, out var created);
            if (!created)
            {
                // CHG-84（2026-12-14 二次反馈「双击毫无反应、管理员权限也一样」）：三条硬伤叠在一起，
                // 每一条都能造成「点了没反应」：
                // ① GetProcessesByName 把自己也算进 others，自身还没窗口时 target 就是自己；
                // ② 询问走 AppServices.Dialog（此刻未 Init，且是自绘无边框透明窗），弹不出来＝零反馈；
                // ③ Kill(entireProcessTree) 会把同名但正常的实例一起带走。
                // 现在：排除自身 → 有窗口就激活它并静默退出 → 真要询问用系统 MessageBox（默认「否」）
                // → 每一步都写 startup.log，绝不再静默退出。
                var me = Environment.ProcessId;
                var others = SameNameProcesses(me);
                Program.Trace("single", $"单实例锁已被占用 · 同名进程 {others.Length} 个（已排除自身 {me}）");

                var windowed = others.FirstOrDefault(HasVisibleWindow);
                if (windowed is not null)
                {
                    var ok = ActivateWindow(windowed);
                    Program.Trace("single", $"已有实例 PID {windowed.Id} 在运行，{(ok ? "已切到前台" : "激活窗口失败（前台锁）")}，本次启动直接退出");
                    Shutdown();
                    return;
                }

                if (others.Length == 0)
                {
                    // 锁被占但找不到同名进程：另一个用户会话 / 刚退出的残留句柄
                    Program.Trace("single", "锁被占用但无同名进程，尝试一次性重新抢锁");
                    if (!ReacquireMutex(6))
                    {
                        Program.Trace("single", "重新抢锁失败，提示用户后退出");
                        NativeInfo("Laplacehub",
                            "Laplacehub 已经在另一个会话里运行，或者上次退出时锁没释放。\r\n\r\n" +
                            "请稍等几秒再试；仍不行就注销/重启一次。");
                        Shutdown();
                        return;
                    }
                }
                else
                {
                    var text = $"Laplacehub 有一个没有窗口的进程（PID {string.Join("、", others.Select(p => p.Id))}）。\r\n\r\n" +
                               "这通常是上次异常退出留下的：它占着单实例锁，所以现在双击没有任何反应。\r\n" +
                               "结束它并继续启动吗？";
                    if (!NativeAsk("Laplacehub", text))
                    {
                        Program.Trace("single", "用户选择不结束旧进程，退出");
                        foreach (var p in others) { try { p.Dispose(); } catch { /* ignore */ } }
                        Shutdown();
                        return;
                    }

                    foreach (var p in others)
                    {
                        try
                        {
                            Program.Trace("single", $"结束旧进程 PID {p.Id}");
                            p.Kill(entireProcessTree: true);
                            p.WaitForExit(3000);
                        }
                        catch (Exception ex) { Program.Trace("single", $"结束 PID {p.Id} 失败：{ex.Message}"); }
                        finally { try { p.Dispose(); } catch { /* ignore */ } }
                    }

                    if (!ReacquireMutex(20))
                    {
                        Program.Trace("single", "旧进程已结束但锁仍被占用，退出");
                        NativeInfo("Laplacehub", "旧进程已经结束，但单实例锁还没有释放。\r\n请等两三秒再双击一次。");
                        Shutdown();
                        return;
                    }
                    Program.Trace("single", "已接管单实例锁，继续启动");
                }
            }
        }

        var fromArg = Array.FindIndex(e.Args, a => a.Equals("--updated-from", StringComparison.OrdinalIgnoreCase));
        if (fromArg >= 0 && fromArg + 1 < e.Args.Length) UpdatedFrom = e.Args[fromArg + 1];
        var rollbackArg = Array.FindIndex(e.Args, a => a.Equals("--rolled-back-to", StringComparison.OrdinalIgnoreCase));
        if (rollbackArg >= 0 && rollbackArg + 1 < e.Args.Length) RolledBackTo = e.Args[rollbackArg + 1];

        // 调试开关：强制走「实色兜底」分支，用于在支持 Mica 的机器上验证兜底样式
        if (e.Args.Contains("--force-solid", StringComparer.OrdinalIgnoreCase))
            BackdropService.ForceSolid = true;

        AppConfig? earlyCfg = null;
        try { earlyCfg = ConfigStore.Load(); } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }

        void SetupRoot(string root, string? clientDirOrRel, string? serverDirOrRel)
        {
            var v = RootResolver.Validate(root);
            if (!v.Ok) throw new InvalidOperationException("这个目录不能写入：" + v.Error);
            ConfigStore.SetRoot(root);
            RootResolver.EnsureDirs(root);
            if (!e.Args.Contains("--shot", StringComparer.OrdinalIgnoreCase)) RootResolver.Remember(root);

            // 用户选的是「客户端目录 / 服务端目录」；在根目录下的存相对路径，外面的存绝对路径
            var (clientRel, serverRel) = RootResolver.RelFromDirs(root, clientDirOrRel, serverDirOrRel);

            var c = ConfigStore.Load() ?? new AppConfig();
            c.Root = root;
            c.ClientRel = clientRel;
            c.ServerRel = serverRel;
            c.LegacyPrivateRoot = null;
            ConfigStore.Save(c);
        }

        for (var guard = 0; guard < 10; guard++)
        {
            var resolution = RootResolver.Resolve(earlyCfg);
            if (resolution.Root is not null)
            {
                try { SetupRoot(resolution.Root, resolution.ClientRel, resolution.ServerRel); break; }
                catch (Exception ex) { ShowStartupError(ex); earlyCfg = null; continue; }
            }

            // 向导期间 MainWindow 不能被 WPF 抢去：关它等于关程序
            MainWindow = null;
            var wizard = new Views.FirstRunWindow(resolution);
            if (wizard.ShowDialog() != true) { Shutdown(); return; }
            try
            {
                SetupRoot(wizard.Root,
                    string.IsNullOrWhiteSpace(wizard.ClientDir) ? null : wizard.ClientDir,
                    string.IsNullOrWhiteSpace(wizard.ServerDir) ? null : wizard.ServerDir);

                // 官服路径以前只能到设置页补，向导里选了就一起落盘（CHG-10）
                if (!string.IsNullOrWhiteSpace(wizard.OfficialDir))
                {
                    var c = ConfigStore.Load() ?? new AppConfig();
                    c.OfficialRoot = wizard.OfficialDir;
                    ConfigStore.Save(c);
                }
                break;
            }
            catch (Exception ex) { ShowStartupError(ex); }
        }

        ThemeService.Apply(ConfigStore.Load()?.ThemeMode);
        var splash = new StartupCard();
        splash.Show();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        void Mark(string step) => TryLog("startup", new Exception($"{sw.ElapsedMilliseconds}ms {step}"));

        try
        {
            Mark("init:start");
            string? repairNote = null;
            try { repairNote = await Task.Run(() => RepairMissingPaths()); }
            catch (Exception ex) { TryLog("startup.paths", ex); }
            Mark("init:paths");
            splash.ShowProgress(1);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            _services = BuildServices();
            AppServices.Bind(_services);
            AppServices.Init();
            Mark("init:done");
            if (repairNote is not null) AppServices.Log.Success(repairNote, "paths re-linked");
            ThemeService.Apply(AppServices.Settings.Theme);
            if (e.Args.Contains("--shot", StringComparer.OrdinalIgnoreCase))
            {
                AppServices.Log.Success("日志颜色演示：成功");
                AppServices.Log.Warn("日志颜色演示：警告");
                AppServices.Log.Error("日志颜色演示：错误");
            }

            async Task CheckEnvironmentAsync()
            {
                try
                {
                    var startupConfig = ConfigStore.Load() ?? new AppConfig();
                    LauncherState.SetEnvReport(await Task.Run(() => EnvCheckService.RunAsync(startupConfig, TimeSpan.FromSeconds(8))));
                }
                catch (Exception ex) { TryLog("startup.environment", ex); }
            }

            LauncherState.StartupEnvironment = CheckEnvironmentAsync();
            var shell = new ShellWindow();
            MainWindow = shell;
            splash.Enter.IsEnabled = true;
            async Task PrepareAsync()
            {
                try { await LauncherState.StartupEnvironment; }
                catch (Exception ex) { AppServices.Log.Warn("环境检测未完成：" + ex.Message); }
                if (splash.IsVisible) splash.ShowProgress(2);
                try { await shell.StartChecksAsync(); }
                catch (Exception ex) { AppServices.Log.Warn("启动版更检测失败：" + ex.Message); }
                if (splash.IsVisible) splash.ShowProgress(3);
            }
            var preparation = PrepareAsync();
            await Task.WhenAny(preparation, splash.EnterRequest.Task, Task.Delay(650));
            if (preparation.IsCompleted) await preparation;
            else AppServices.Log.Info("已提前进入，环境和版更检测将在后台继续");
            shell.Show();
            splash.Close();
            MetricsStore.Record("startup.ready", sw.Elapsed.TotalMilliseconds);
            try { MetricsStore.Record("startup.total", (DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds); }
            catch { /* ignore: 拿不到进程启动时间时跳过 */ }

            // 主窗口已经就位，现在才允许「关主窗=退出」
            try { ShutdownMode = ShutdownMode.OnMainWindowClose; } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }

            AppServices.Log.Info($"就绪 · {AppServices.Names.Count} 条名称字典");
            var pkg = SelfUpdateChecker.LoadLocalManifest();
            if (pkg is not null)
                AppServices.Log.Info($"包内清单：v{pkg.Version} · {pkg.Channel}" +
                    (pkg.PublishedAt is null ? "" : $" · {pkg.PublishedAt.Value.LocalDateTime:yyyy-MM-dd HH:mm}"),
                    "packaged manifest");
            if (AppServices.Settings.AutoPreload)
                _ = shell.PreloadAsync();
        }
        catch (Exception ex)
        {
            try { splash.Close(); } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
            ShowStartupError(ex);
            try { if (!Dispatcher.HasShutdownStarted) Shutdown(); } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
            return;
        }
    }

    /// <summary>
    /// 组合根：用 Microsoft.Extensions.DependencyInjection 建容器（+ Options 提供配置快照）。
    ///
    /// 为什么不用 IHost：WPF 已有 Application 生命周期，IHost 的通用宿主会多花约 1 秒做
    /// 配置源/日志/生命周期装配；这里只要 DI 与 Options，直接用 ServiceCollection 更轻。
    /// 服务仍是单例，具体实现类不变，只是「谁 new」从静态构造改成容器。
    /// </summary>
    static ServiceProvider BuildServices()
    {
        var services = new ServiceCollection();
        services.AddOptions();

        services.AddSingleton(_ => ConfigStore.Load() ?? new AppConfig());
        services.AddSingleton<IOptions<AppConfig>>(sp => Options.Create(sp.GetRequiredService<AppConfig>()));
        services.AddSingleton(_ => new LogService());
        services.AddSingleton(_ => NameDb.Load());
        services.AddSingleton(_ => SettingsStore.Load());
        services.AddSingleton(sp => new SessionService(sp.GetRequiredService<LogService>()));
        services.AddSingleton(sp =>
        {
            var settings = sp.GetRequiredService<GmSettings>();
            return new Laplacehub.Data.CatalogCache(
                sp.GetRequiredService<NameDb>(),
                sp.GetRequiredService<LogService>())
            {
                MaxAge = TimeSpan.FromDays(Math.Clamp(settings.CacheDays, 1, 365))
            };
        });
        services.AddSingleton(sp => new Laplacehub.Data.ArchiveService(sp.GetRequiredService<LogService>()));
        services.AddSingleton<Laplacehub.Services.BackgroundService>();
        services.AddSingleton<IDialogService, WpfUiDialogService>();
        services.AddSingleton<IToastService, ToastService>();

        return services.BuildServiceProvider();
    }

    const string SingleMutexName = "Laplacehub.SingleInstance";

    /// <summary>
    /// 同名进程（**排除自身**）。CHG-84：老逻辑直接 GetProcessesByName("Laplacehub")，
    /// 自己也在里面 —— 自身窗口还没创建时 MainWindowHandle 是 0，就被当成「卡死的旧实例」，
    /// 用户点「是」等于让程序杀掉自己；同时 Velopack 的 stub 与 current\Laplacehub.exe 同名，
    /// Kill(entireProcessTree) 会连正在正常运行的实例一起带走。
    /// </summary>
    static Process[] SameNameProcesses(int selfPid)
    {
        try
        {
            return Process.GetProcessesByName("Laplacehub")
                          .Where(p => { try { return p.Id != selfPid; } catch { return false; } })
                          .ToArray();
        }
        catch { return Array.Empty<Process>(); }
    }

    static bool HasVisibleWindow(Process p)
    {
        try { return p.MainWindowHandle != IntPtr.Zero; } catch { return false; }
    }

    /// <summary>把已有实例的窗口还原并切到前台：双击就应当「看得见」有反应。</summary>
    static bool ActivateWindow(Process p)
    {
        try
        {
            var h = p.MainWindowHandle;
            if (h == IntPtr.Zero) return false;
            ShowWindow(h, 9 /* SW_RESTORE */);
            return SetForegroundWindow(h);
        }
        catch { return false; }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr hWnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    /// <summary>
    /// 启动早期询问框：走系统 MessageBox，不用自绘透明窗 —— 此刻 AppServices 还没 Init、
    /// 主题资源也没载入，自绘窗在部分机器上会「弹不出来」，用户看到的就是双击毫无反应。
    /// 默认按钮固定为「否」，避免回车/失焦误杀正在运行的实例。
    /// </summary>
    static bool NativeAsk(string title, string text) =>
        System.Windows.MessageBox.Show(text, title, System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Warning, System.Windows.MessageBoxResult.No)
        == System.Windows.MessageBoxResult.Yes;

    static void NativeInfo(string title, string text) =>
        System.Windows.MessageBox.Show(text, title, System.Windows.MessageBoxButton.OK,
            System.Windows.MessageBoxImage.Information);

    /// <summary>抢锁重试：旧进程退出后内核对象释放有延迟。</summary>
    static bool ReacquireMutex(int tries)
    {
        for (var i = 0; i < tries; i++)
        {
            try
            {
                _singleMutex?.Dispose();
                _singleMutex = new Mutex(true, SingleMutexName, out var created);
                if (created) return true;
            }
            catch { /* 锁还没释放，继续等 */ }
            Thread.Sleep(150);
        }
        return false;
    }

    /// <summary>
    /// 客户端/服务端被挪走或换了包名时，交给 <see cref="PathService.EnsureConfigured"/> 扫描并写回。
    /// 只在「已配置根目录但目标文件不在了」时触发，正常机器一次文件判断就返回。
    /// </summary>
    static string? RepairMissingPaths() => PathService.EnsureConfigured();

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        TryLog("Dispatcher", e.Exception);
        DiagnosticsService.WriteCrash("Dispatcher", e.Exception);
        try { AppServices.Log?.Error("未处理异常：" + e.Exception.Message); } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
        e.Handled = true;
    }

    static void ShowStartupError(Exception ex)
    {
        DiagnosticsService.WriteCrash("startup", ex);
        var log = Path.Combine(Path.GetTempPath(), "laplacehub-startup-crash.log");
        try { File.WriteAllText(log, $"{DateTime.Now:O}\r\n{ex}\r\n"); } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
        try
        {
            Directory.CreateDirectory(ConfigStore.LogDir);
            File.AppendAllText(Path.Combine(ConfigStore.LogDir, "error.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] startup: {ex}\r\n\r\n");
        }
        catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
        AppServices.Dialog.Error(null, "Laplacehub", "启动失败：\r\n" + ex.Message + "\r\n\r\n日志：" + log);
    }


    /// <summary>
    /// TCP 探测被取消 / 套接字在挂起时被释放，都会抛「由于线程退出或应用程序请求，
    /// 已中止 I/O 操作」（OperationAborted）——这是主动取消的正常表现，不是故障。
    /// finalizer 路径上还会被包一层 AggregateException，所以要 Flatten 后逐条看。
    /// </summary>
    private static bool IsBenignTaskNoise(AggregateException? ex)
    {
        if (ex is null) return false;
        var inners = ex.Flatten().InnerExceptions;
        if (inners.Count == 0) return false;
        return inners.All(e =>
            e is OperationCanceledException ||
            (e is System.Net.Sockets.SocketException se &&
             (se.SocketErrorCode == System.Net.Sockets.SocketError.OperationAborted ||
              se.SocketErrorCode == System.Net.Sockets.SocketError.ConnectionAborted ||
              se.SocketErrorCode == System.Net.Sockets.SocketError.ConnectionReset)) ||
            e.Message.Contains("中止 I/O 操作", StringComparison.Ordinal));
    }

    /// <summary>
    /// 把 AggregateException 拆成一条能定位的说明：真实异常类型 + 消息 + 栈顶一行。
    /// 直接打 AggregateException.Message 只会得到「A Task's exception(s) were not observed…」。
    /// </summary>
    private static string DescribeTaskException(AggregateException? ex)
    {
        var inner = ex?.Flatten().InnerExceptions.FirstOrDefault() ?? (Exception?)ex;
        if (inner is null) return "未知异常";

        var line = (inner.StackTrace ?? "")
            .Split('\n')
            .Select(x => x.Trim())
            .FirstOrDefault(x => x.Length > 0) ?? "";

        var text = $"{inner.GetType().Name}: {inner.Message}";
        return line.Length > 0 ? text + " @" + line : text;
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
