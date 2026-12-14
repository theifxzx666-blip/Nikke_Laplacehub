using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Laplacehub.Core;
using Laplacehub.Services;

namespace Laplacehub.Views;

/// <summary>
/// 一键体检：只读检查 + 两个「修复」动作（启动器版本 / 静态表 pack）。
///
/// 2026-12-12 反馈「点一键体检整个客户端卡死、进程一直占着」：这里以前在构造函数里
/// 同步等异步（<c>ClientPatcher.CheckAsync(...).GetAwaiter().GetResult()</c>），
/// 它在 UI 线程上等一个「要回 UI 线程才能续」的任务 —— 标准的同步等异步死锁，
/// 窗口永远不出来，进程还抱着单实例锁，于是再点就提示「已经启动了一个」。
/// 现在窗口先出来，检查放后台线程跑，结果回来再填表。
/// </summary>
public sealed class CheckReportWindow : Window
{
    AppConfig _cfg;
    readonly ObservableCollection<Row> _rows = new();
    readonly TextBlock _repairState = new()
    {
        FontSize = UiMetrics.F11_5,
        Opacity = 0.75,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis
    };
    readonly TextBlock _sub;
    readonly Wpf.Ui.Controls.Button _fixLauncher;
    readonly Wpf.Ui.Controls.Button _fixPack;
    readonly Wpf.Ui.Controls.Button _fixAll;
    readonly Wpf.Ui.Controls.Button _scanPaths;
    readonly Wpf.Ui.Controls.Button _rerun;
    readonly Wpf.Ui.Controls.Button _close;
    VersionRepair.Status? _probe;

    /// <summary>窗口已关闭（= 本次体检被取消）。异步段结束后据此不再记「成功」。</summary>
    bool _closed;

    static Brush Th(string key, Brush fallback)
    {
        try { return (Brush)(Application.Current?.TryFindResource(key) ?? fallback); }
        catch { return fallback; }
    }

    public CheckReportWindow(AppConfig cfg)
    {
        _cfg = cfg;
        Title = "一键体检 · Laplacehub";
        Closed += (_, _) =>
        {
            // 关窗 = 取消（JobKind.Check/EnvCheck 是共享作业槽）。记账要一起停：
            // 12-13 那台机器上「一键体检」被取消后，check.report 仍跑完并写了 OpLog「成功」，
            // 于是 jobs.json 说 Canceled/0%，ops.json 说 成功 —— 两处自相矛盾。
            _closed = true;
            JobManager.Cancel(JobKind.EnvCheck);
            JobManager.Cancel(JobKind.Check);
        };
        Width = 780;
        Height = 680;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        // 主题化：以前这里写死 ApplicationBackgroundBrush + 深色兜底，
        // 浅色主题下就是一扇「深色孤岛」，切主题也不跟。改成资源引用，跟主窗口同一套语义色。
        SetResourceReference(Control.BackgroundProperty, "WindowBg");
        SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");

        var root = new Grid { Margin = new Thickness(18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 0) };
        var mark = new Image
        {
            Source = new System.Windows.Media.Imaging.BitmapImage(
                new Uri("pack://application:,,,/Laplacehub;component/Resources/laplacehub_mark.png")),
            Width = 28,
            Height = 28
        };
        RenderOptions.SetBitmapScalingMode(mark, BitmapScalingMode.HighQuality);

        var markBox = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(UiMetrics.R8),
            BorderThickness = new Thickness(1), ClipToBounds = true,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
            Child = mark
        };
        markBox.SetResourceReference(Border.BorderBrushProperty, "GlassBorder");
        titleRow.Children.Add(markBox);
        var title = new TextBlock { Text = "一键体检", FontSize = UiMetrics.F20, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        titleRow.Children.Add(title);
        _sub = new TextBlock
        {
            Text = $"环境：{cfg.PrivateRoot ?? "未配置"} · 只读检查，不改 hosts/证书/配置",
            FontSize = UiMetrics.F11,
            Opacity = 0.85,
            Margin = new Thickness(0, 4, 0, 12),
            TextWrapping = TextWrapping.Wrap
        };
        var head = new StackPanel();
        head.Children.Add(titleRow);
        head.Children.Add(_sub);
        root.Children.Add(head);

        var grid = new DataGrid
        {
            AutoGenerateColumns = false,
            IsReadOnly = true,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            BorderThickness = new Thickness(0),
            FontSize = UiMetrics.F12,
            ItemsSource = _rows
        };
        grid.SetResourceReference(Control.BackgroundProperty, "CardBg");
        grid.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
        grid.SetResourceReference(DataGrid.RowBackgroundProperty, "CardBg");
        grid.SetResourceReference(DataGrid.AlternatingRowBackgroundProperty, "CardBg");
        grid.SetResourceReference(Control.BorderBrushProperty, "CardBorder");
        grid.Columns.Add(new DataGridTextColumn { Header = "检查项", Binding = new System.Windows.Data.Binding("Item"), Width = 170 });
        grid.Columns.Add(new DataGridTextColumn { Header = "状态", Binding = new System.Windows.Data.Binding("State"), Width = 90 });
        grid.Columns.Add(new DataGridTextColumn { Header = "说明", Binding = new System.Windows.Data.Binding("Detail"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        Grid.SetRow(grid, 1);
        root.Children.Add(grid);

        // ── 修复条：只在「能修」的时候给按钮，点了就地修，不用再记另一个页面 ──
        var bar = new Border
        {
            Margin = new Thickness(0, 10, 0, 0),
            Padding = new Thickness(12, 8, 12, 8),
            CornerRadius = new CornerRadius(UiMetrics.R8),
            BorderThickness = new Thickness(1)
        };
        bar.SetResourceReference(Border.BackgroundProperty, "CardBg");
        bar.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
        var barGrid = new Grid();
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < 3; i++)
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _repairState.Text = "正在检查…";
        barGrid.Children.Add(_repairState);

        _fixLauncher = RepairButton("修复：启动器版本", false);
        _fixLauncher.Click += (_, _) =>
        {
            var (ok, msg) = VersionRepair.FixLauncher(_cfg);
            Report("修复启动器版本", ok, msg, "UPD-6002");
            if (ok) { _fixLauncher.IsEnabled = false; _fixLauncher.Content = "启动器版本已修"; }
        };
        Grid.SetColumn(_fixLauncher, 1);
        barGrid.Children.Add(_fixLauncher);

        _fixPack = RepairButton("修复：补 StaticData.pack", false);
        _fixPack.Click += (_, _) =>
        {
            var (ok, msg) = VersionRepair.EnsureStaticPack(_cfg);
            Report("补静态表", ok, msg, "UPD-5001");
            if (ok) { _fixPack.IsEnabled = false; _fixPack.Content = "静态表已补"; }
        };
        Grid.SetColumn(_fixPack, 2);
        barGrid.Children.Add(_fixPack);

        _fixAll = RepairButton("一键修复环境", false);
        _fixAll.Click += (_, _) =>
        {
            try
            {
                if (!Elevation.IsElevated())
                {
                    if (!Elevation.RunElevated("--env-fix all")) { AppServices.Log.Warn("提权被取消或失败，保持待处理"); return; }
                }
                else
                {
                    HostsManager.Enable(_cfg, CloudCdn.Resolve(_cfg)?.Ip,
                        NetProxy.Current().Proxy is not null); CertManager.Install(_cfg);
                }
                Report("一键修复", true, "hosts / 证书已修复，正在重新自检", "ENV-0000");
                _ = ReloadAsync();
            }
            catch (Exception ex) { AppServices.Log.Warn("一键修复失败：" + ex.Message); }
        };
        Grid.SetColumn(_fixAll, 3);
        barGrid.Children.Add(_fixAll);

        bar.Child = barGrid;
        Grid.SetRow(bar, 2);
        root.Children.Add(bar);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        var goPatch = RepairButton("去修复客户端补丁", true);
        goPatch.Margin = new Thickness(0, 0, 8, 0);
        goPatch.Click += (_, _) => LauncherState.RequestPage("update");
        _scanPaths = RepairButton("扫描并补全路径", true);
        _scanPaths.Margin = new Thickness(0, 0, 8, 0);
        _scanPaths.Click += (_, _) => _ = ScanAndAdoptAsync();
        _rerun = RepairButton("重新体检", true);
        _rerun.Margin = new Thickness(0, 0, 8, 0);
        _rerun.Click += (_, _) => _ = ReloadAsync();
        _close = RepairButton("关闭", true);
        _close.Margin = new Thickness(0);
        _close.Click += (_, _) => Close();
        actions.Children.Add(goPatch);
        actions.Children.Add(_scanPaths);
        actions.Children.Add(_rerun);
        actions.Children.Add(_close);
        Grid.SetRow(actions, 3);
        root.Children.Add(actions);

        Content = root;

        Loaded += (_, _) => _ = ReloadAsync();
        MaybeScreenshot();
    }

    // ───────────────────────────── 检查 ─────────────────────────────

    async Task ReloadAsync()
    {
        var scope = LogScope.Begin("check.report");
        _cfg = ConfigStore.Load() ?? _cfg;
        _rows.Clear();
        _rows.Add(new Row("检查中…", "…", "正在读取环境、进程与补丁状态"));
        _repairState.Text = "正在检查…";
        _rerun.IsEnabled = false;
        _fixAll.IsEnabled = false;
        _fixLauncher.IsEnabled = false;
        _fixPack.IsEnabled = false;

        // 同步部分（枚举进程 / 读 hosts / 扫目录）放后台，别占 UI 线程
        Snapshot snap;
        try
        {
            scope.Step("snapshot");
            snap = await Task.Run(() => TakeSnapshot(_cfg));
        }
        catch (Exception ex)
        {
            scope.Fail("ENV-0000", ex);
            _rows.Clear();
            _rows.Add(new Row("检查", "失败", ex.Message));
            _repairState.Text = "检查失败：" + ex.Message;
            _rerun.IsEnabled = true;
            return;
        }

        // 异步部分：补丁状态（要读包里清单，可能走网络）单独给超时，超时如实说「没查完」
        scope.Step("patch");
        string patchState = "超时", patchDetail = "10 秒没返回（可能网络慢）";
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var patch = await ClientPatcher.CheckAsync(_cfg, null, cts.Token);
            var miss = ClientPatcher.Missing(patch);
            if (miss.Count == 0) { patchState = "已应用"; patchDetail = "证书 CA、启动器 841、sodium 加密库均已应用"; }
            else { patchState = "缺失"; patchDetail = $"⚠ 缺 {miss.Count} 项：{string.Join("、", miss)}"; }
        }
        catch (OperationCanceledException) { patchDetail = "10 秒没返回（网络或文件被占用）"; }
        catch (Exception ex) { patchState = "检查失败"; patchDetail = ex.Message; }

        var probe = snap.Probe;
        _probe = probe;

        _rows.Clear();
        _rows.Add(new Row("官服目录", snap.Env.OfficialRootOk ? "正常" : "缺失", _cfg.OfficialRoot ?? "未配置"));
        _rows.Add(new Row("私服客户端", snap.PrivateClientOk ? "正常" : "缺失", _cfg.ClientRoot ?? "未配置"));
        _rows.Add(new Row("服务端文件", snap.Env.ServerOk ? "正常" : "缺失", _cfg.ServerExePath ?? "未配置"));
        _rows.Add(new Row("服务端进程", snap.Server is null ? "未运行" : "运行中",
            snap.Server is null ? "点玩私服拉起" : $"PID {snap.Server.Id}"));
        _rows.Add(new Row("端口 " + _cfg.ServerPort, snap.Port is null ? "空闲" : snap.Port.Value.Name,
            snap.Port is null ? "没有监听" : $"PID {snap.Port.Value.Pid}"));
        _rows.Add(new Row("hosts 私服区块", snap.Env.HostsBlock ? "存在" : "无", snap.Env.HostsBlock ? "指向本机" : "官服基线"));
        _rows.Add(new Row("私服根证书", snap.Env.CaInstalled ? "已安装" : "未安装", _cfg.CaThumbprint ?? "未记录指纹"));
        _rows.Add(new Row("客户端版本", snap.Client.Version ?? "读不到", snap.Client.File ?? snap.Client.Error ?? ""));
        _rows.Add(new Row("客户端补丁", patchState, patchDetail));
        _rows.Add(new Row("启动器版本", snap.Launcher.LauncherVersion ?? "读不到",
            snap.Launcher.Mismatched ? "与服务端对不上" : snap.Launcher.Matched ? "与服务端一致" : (snap.Launcher.Error ?? "未比对")));
        _rows.Add(new Row("启动器写入版本", probe.LauncherOk ? "一致" : "不一致",
            probe.LauncherOk ? probe.WantedLauncher : $"exe {probe.ActualLauncher} ≠ 写入 {probe.WantedLauncher}"));
        _rows.Add(new Row("静态表 pack", probe.StaticOk ? "就绪" : "缺失",
            string.IsNullOrWhiteSpace(probe.StaticPackPath) ? (probe.GameConfigError ?? "gameconfig 未配置") : probe.StaticPackPath));

        foreach (var a in snap.Audit)
            _rows.Add(new Row(a.Item, a.State == "风险" ? "风险 ⚠" : a.State, a.Detail));

        var riskCount = snap.Audit.Count(a => a.State == "风险");
        _sub.Text = $"环境：{_cfg.PrivateRoot ?? "未配置"} · 只读检查，不改 hosts/证书/配置 · 安全项 {snap.Audit.Count} 条，风险 {riskCount} 条";

        _repairState.Text = probe.LauncherOk && probe.StaticOk
            ? "启动器版本与静态表都正常，没有需要修的东西"
            : "下面两项可原地修复（会先备份 / 只动对应文件）";
        _fixLauncher.Content = probe.LauncherOk ? "启动器版本正常" : "修复：启动器版本 → 0.841";
        _fixLauncher.IsEnabled = !probe.LauncherOk;
        _fixPack.Content = probe.StaticOk ? "静态表完好" : "修复：补 StaticData.pack";
        _fixPack.IsEnabled = !probe.StaticOk;

        _fixAll.IsEnabled = true;
        _rerun.IsEnabled = true;

        if (_closed) { scope.End(false); return; }   // 关窗即取消：不写「成功」

        OpLog.Add("一键体检", true, $"安全项 {snap.Audit.Count} 条，风险 {riskCount} 条");
        scope.End(true);
    }

    /// <summary>扫描各盘，把客户端/服务端/官服一次补齐；扫描期间禁用按钮，回来后重新体检。</summary>
    async Task ScanAndAdoptAsync()
    {
        if (!JobManager.TryStart(JobKind.Check, "扫描并补全路径", out var job))
        {
            _repairState.Text = "已有扫描在运行，等它结束再试";
            return;
        }

        _scanPaths.IsEnabled = false;
        _repairState.Text = "正在扫描各磁盘…（关闭窗口可取消）";
        try
        {
            var hits = await Task.Run(() => PathService.Scan(2, 3500, job.Token), job.Token);
            if (hits.Count == 0)
            {
                _repairState.Text = "没扫到客户端或 EpinelPS，可用「设置 → 文件路径」手动选";
                return;
            }

            var notes = new List<string>();
            foreach (var kind in new[] { PathKind.Client, PathKind.Server, PathKind.Official })
            {
                var hit = hits.FirstOrDefault(h => h.Kind == kind);
                if (hit is null) continue;
                if (PathService.Adopt(hit, out var note)) notes.Add(note);
            }

            _repairState.Text = notes.Count == 0 ? "扫描完成，路径没有变化" : string.Join("；", notes);
            AppServices.Log.Info("体检：路径扫描 — " + _repairState.Text, "paths scanned");
            OpLog.Add("扫描路径", true, _repairState.Text);
        }
        catch (OperationCanceledException)
        {
            _repairState.Text = "扫描已取消";
        }
        catch (Exception ex)
        {
            AppServices.Log.Warn("扫描路径失败：" + ex.Message, "PATHS-0001", "path scan failed");
        }
        finally
        {
            _scanPaths.IsEnabled = true;
            job.Dispose();
        }

        await ReloadAsync();
    }

    sealed record Snapshot(
        EnvStatus Env,
        (int Pid, string Name)? Port,
        ClientVersionInfo Client,
        LauncherVersionInfo Launcher,
        ProcInfo? Server,
        VersionRepair.Status Probe,
        List<AuditRow> Audit,
        bool PrivateClientOk);

    static Snapshot TakeSnapshot(AppConfig cfg)
    {
        var env = EnvController.Check(cfg);
        var port = NetInfo.ListenerOwner(cfg.ServerPort);
        var server = ServerHost.FindRunning(cfg);
        var client = WorkbenchProbe.ReadClientVersion(cfg);
        var launcher = WorkbenchProbe.CheckLauncher(cfg);
        var probe = VersionRepair.Probe(cfg);
        var audit = SecurityAudit.Run(cfg);
        var clientOk = cfg.ClientRoot is not null && Directory.Exists(cfg.ClientRoot);
        return new Snapshot(env, port, client, launcher, server, probe, audit, clientOk);
    }

    void Report(string action, bool ok, string message, string code)
    {
        _repairState.Text = message;
        if (ok)
        {
            AppServices.Log.Success($"{action}：{message}", $"{action} ok");
            OpLog.Add(action, true, message);
        }
        else
        {
            AppServices.Log.Error($"{action} 失败：{message}", code, $"{action} failed");
            OpLog.Add(action, false, message);
        }
    }

    /// <summary>按钮走 WPF-UI 的 Secondary：颜色由主题模板负责，深浅两套都不会出现黑字白底。</summary>
    static Wpf.Ui.Controls.Button RepairButton(string text, bool enabled) => new()
    {
        Content = text,
        Height = 28,
        Padding = new Thickness(12, 0, 12, 0),
        FontSize = UiMetrics.F11_5,
        Margin = new Thickness(8, 0, 0, 0),
        IsEnabled = enabled,
        Appearance = Wpf.Ui.Controls.ControlAppearance.Secondary
    };

    void MaybeScreenshot()
    {
        var shot = Environment.GetEnvironmentVariable("LH_WINDOW_SHOT");
        if (string.IsNullOrWhiteSpace(shot)) return;
        Loaded += async (_, _) =>
        {
            // 等检查跑完再截图，否则截到的是「检查中…」
            for (var i = 0; i < 40 && _rerun.IsEnabled == false; i++)
                await Task.Delay(250);
            await Task.Delay(300);
            try
            {
                var dpi = VisualTreeHelper.GetDpi(this);
                var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(
                    Math.Max(1, (int)(ActualWidth * dpi.DpiScaleX)),
                    Math.Max(1, (int)(ActualHeight * dpi.DpiScaleY)),
                    96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
                bmp.Render(this);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                using var fs = File.Create(shot);
                enc.Save(fs);
            }
            catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }
            Application.Current?.Shutdown();
        };
    }

    public sealed record Row(string Item, string State, string Detail);
}
