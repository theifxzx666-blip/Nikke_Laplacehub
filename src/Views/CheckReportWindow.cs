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
    readonly ProgressBar _loading = new() { Height = 4, Margin = new Thickness(0, 7, 12, 0), IsIndeterminate = true };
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
    bool _closed, _repairing;
    JobHandle? _checkJob, _scanJob;

    static Brush Th(string key, Brush fallback)
    {
        try { return (Brush)(Application.Current?.TryFindResource(key) ?? fallback); }
        catch { return fallback; }
    }

    public CheckReportWindow(AppConfig cfg)
    {
        _cfg = cfg;
        Title = "一键体检 · Laplacehub";
        Closing += (_, e) => e.Cancel = _repairing;
        Closed += (_, _) =>
        {
            _closed = true;
            _checkJob?.Cancel();
            _scanJob?.Cancel();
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
        var status = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        status.Children.Add(_repairState);
        status.Children.Add(_loading);
        barGrid.Children.Add(status);

        _fixLauncher = RepairButton("修复启动器", false);
        _fixLauncher.Click += (_, _) =>
        {
            var (ok, msg) = VersionRepair.FixLauncher(_cfg);
            Report("修复启动器版本", ok, msg, "UPD-6002");
            if (ok) { _fixLauncher.IsEnabled = false; _fixLauncher.Content = "启动器版本已修"; }
        };
        Grid.SetColumn(_fixLauncher, 1);
        barGrid.Children.Add(_fixLauncher);

        _fixPack = RepairButton("补齐静态表", false);
        _fixPack.Click += (_, _) =>
        {
            var (ok, msg) = VersionRepair.EnsureStaticPack(_cfg);
            Report("补静态表", ok, msg, "UPD-5001");
            if (ok) { _fixPack.IsEnabled = false; _fixPack.Content = "静态表已补"; }
        };
        Grid.SetColumn(_fixPack, 2);
        barGrid.Children.Add(_fixPack);

        _fixAll = RepairButton("一键修复环境", false);
        _fixAll.Click += async (_, _) => await RepairEnvironmentAsync();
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
        var goPatch = RepairButton("客户端补丁", true);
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
        var login = RepairButton("登录排障 ▾", true);
        login.Margin = new Thickness(0, 0, 8, 0);
        login.ToolTip = "遇到 Login failed 时，先退出游戏、启动器和服务端，再选择清理工具";
        var menu = new ContextMenu { PlacementTarget = login, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var name in LoginRecovery.Tools.Keys)
        {
            var item = new MenuItem { Header = Path.GetFileNameWithoutExtension(name) };
            item.Click += async (_, _) => await RunRecoveryAsync(name);
            menu.Items.Add(item);
        }
        login.Click += (_, _) => menu.IsOpen = true;
        actions.Children.Add(login);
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

    async Task RepairEnvironmentAsync()
    {
        var cfg = ConfigStore.Load() ?? _cfg;
        _repairing = true;
        _fixAll.IsEnabled = _fixLauncher.IsEnabled = _fixPack.IsEnabled =
            _scanPaths.IsEnabled = _rerun.IsEnabled = _close.IsEnabled = false;
        _repairState.Text = "正在修复环境，若弹出管理员授权窗口，请先处理授权…";
        string result;
        try
        {
            result = await Task.Run(() =>
            {
                var before = EnvController.Check(cfg);
                if (before.HostsBlock && before.CaInstalled) return "hosts 与证书已就绪，本次无需修复";
                if (!Elevation.IsElevated())
                {
                    if (!Elevation.RunElevated("--env-fix all"))
                        throw new InvalidOperationException("管理员授权取消、执行失败或等待超时，请重新体检确认当前状态");
                }
                else
                {
                    if (!before.HostsBlock)
                        HostsManager.Enable(cfg, CloudCdn.Resolve(cfg)?.Ip, NetProxy.Current().Proxy is not null);
                    if (!before.CaInstalled) CertManager.Install(cfg);
                }
                var after = EnvController.Check(cfg);
                if (!after.HostsBlock || !after.CaInstalled)
                    throw new InvalidOperationException($"复核未通过：hosts {(after.HostsBlock ? "就绪" : "缺失")}，证书 {(after.CaInstalled ? "就绪" : "缺失")}");
                return !before.HostsBlock && !before.CaInstalled ? "本次修复了 hosts 与证书"
                    : before.HostsBlock ? "本次修复了证书" : "本次修复了 hosts";
            });
            if (result.Contains("无需修复")) AppServices.Log.Info(result);
            else Report("修复环境", true, result, "ENV-0000");
        }
        catch (Exception ex)
        {
            result = ex.Message;
            Report("修复环境", false, result, "ENV-0000");
        }
        try
        {
            await ReloadAsync();
            LauncherState.SetEnvReport(await Task.Run(() => EnvCheckService.RunAsync(cfg)));
            _repairState.Text = result;
        }
        finally { _repairing = false; _close.IsEnabled = _scanPaths.IsEnabled = true; }
    }

    async Task RunRecoveryAsync(string name)
    {
        if (_repairing || _scanJob is not null || _checkJob is not null)
        {
            AppServices.Dialog.Info(this, "登录排障", "请等待体检或修复结束。");
            return;
        }
        var path = Path.Combine(_cfg.Root ?? "", "无法链接服务器，系统错误用这里", name);
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path))
        {
            var picker = new Microsoft.Win32.OpenFileDialog { Title = "选择原始工具 " + name, Filter = "清理工具|" + name };
            if (picker.ShowDialog(this) != true) return;
            path = picker.FileName;
        }
        if (!JobManager.TryStart(JobKind.Launch, "登录排障", out var job))
        {
            AppServices.Dialog.Info(this, "登录排障", "请等待启动或安装结束。");
            return;
        }
        using var owned = job;
        try
        {
            LoginRecovery.RequireStopped();
            using var file = File.OpenRead(path);
            LoginRecovery.Verify(name, file);
            if (!AppServices.Dialog.Confirm(this, "运行外部清理工具",
                $"即将运行 {path}。清理范围未经验证，可能清除登录状态或缓存且无法恢复。继续？", danger: true)) return;
            LoginRecovery.RequireStopped();
            _repairing = true;
            IsEnabled = false;
            _repairState.Text = "等待清理工具退出…";
            using var tool = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path)
                { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path)! })
                ?? throw new InvalidOperationException("清理工具未启动");
            await tool.WaitForExitAsync();
            _repairState.Text = $"{name} 已退出（代码 {tool.ExitCode}），请重新登录验证";
            AppServices.Log.Info(_repairState.Text);
        }
        catch (Exception ex)
        {
            _repairState.Text = "登录排障未完成";
            AppServices.Dialog.Error(this, "登录排障", ex.Message);
        }
        finally { IsEnabled = true; _repairing = false; }
    }

    async Task ReloadAsync()
    {
        if (_closed || _scanJob is not null || !JobManager.TryStart(JobKind.EnvCheck, "一键体检", out var job)) return;
        using var ownedJob = job;
        _checkJob = job;
        _loading.Visibility = Visibility.Visible;
        try
        {
            _repairState.Text = "正在等待启动环境检测…";
            await LauncherState.StartupEnvironment;
            if (!_closed) await RunCheckAsync(job);
        }
        finally { _loading.Visibility = Visibility.Collapsed; _checkJob = null; _scanPaths.IsEnabled = !_repairing; }
    }

    async Task RunCheckAsync(JobHandle job)
    {
        using var scope = LogScope.Begin("check.report");
        _cfg = ConfigStore.Load() ?? _cfg;
        _rows.Clear();
        _rows.Add(new Row("检查中…", "…", "正在读取环境、进程与补丁状态"));
        _repairState.Text = "1 / 2   读取路径、进程和环境配置…";
        _rerun.IsEnabled = _scanPaths.IsEnabled = false;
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
        _repairState.Text = "2 / 2   核对证书、启动器和加密库…";
        _rows[0] = new Row("客户端补丁", "核验中", "正在读取补丁清单并核对本地文件");
        scope.Step("patch");
        string patchState = "超时", patchDetail = "10 秒没返回（可能网络慢）";
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(job.Token);
            cts.CancelAfter(TimeSpan.FromSeconds(10));
            if (_cfg.OfflineMode) throw new InvalidOperationException("离线模式未联网核验");
            var patch = await ClientPatcher.CheckAsync(_cfg, null, cts.Token);
            if (patch.Error is not null) throw new InvalidDataException(patch.Error);
            var miss = ClientPatcher.Missing(patch);
            if (miss.Count == 0) { patchState = "已应用"; patchDetail = $"证书 CA、启动器 {AppConfig.CompatibilityRecord.Default().LauncherVersion}、sodium 加密库均已应用"; }
            else { patchState = "缺失"; patchDetail = $"⚠ 缺 {miss.Count} 项：{string.Join("、", miss)}"; }
        }
        catch (OperationCanceledException) { patchDetail = "10 秒没返回（网络或文件被占用）"; }
        catch (Exception ex) { patchState = "检查失败"; patchDetail = ex.Message; }

        if (_closed) { scope.End(false, error: "体检未完成，窗口已关闭"); return; }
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

        _repairState.Text = !snap.PrivateClientOk || !snap.Env.ServerOk
            ? "先扫描安装路径。尚未安装的组件可到「安装与更新」下载。"
            : !probe.LauncherOk || !probe.StaticOk ? "请先修复启动器或补齐静态表，再重新体检。"
            : !snap.Env.HostsBlock || !snap.Env.CaInstalled ? "官服模式可保留当前状态。需要使用私服时再修复环境。"
            : riskCount > 0 ? $"请查看表格中的 {riskCount} 项风险。" : "启动器、静态表与私服环境已就绪。";
        _fixLauncher.Content = probe.LauncherOk ? "启动器版本正常" : "修复启动器";
        _fixLauncher.IsEnabled = !probe.LauncherOk;
        _fixPack.Content = probe.StaticOk ? "静态表完好" : "补齐静态表";
        _fixPack.IsEnabled = !probe.StaticOk;

        _fixAll.IsEnabled = !snap.Env.HostsBlock || !snap.Env.CaInstalled;
        _rerun.IsEnabled = true;

        job.Report(100);

        OpLog.Add("一键体检", true, $"安全项 {snap.Audit.Count} 条，风险 {riskCount} 条");
        scope.End(true);
    }

    /// <summary>扫描各盘，把客户端/服务端/官服一次补齐；扫描期间禁用按钮，回来后重新体检。</summary>
    async Task ScanAndAdoptAsync()
    {
        if (_checkJob is not null || _repairing) return;
        if (!JobManager.TryStart(JobKind.Check, "扫描并补全路径", out var job))
        {
            _repairState.Text = "已有扫描在运行，等它结束再试";
            return;
        }

        _scanJob = job;
        _fixAll.IsEnabled = _fixLauncher.IsEnabled = _fixPack.IsEnabled = _rerun.IsEnabled = false;
        _scanPaths.IsEnabled = false;
        _repairState.Text = "正在扫描各磁盘…（关闭窗口可取消）";
        try
        {
            var hits = await Task.Run(() => PathService.Scan(2, 3500, job.Token), job.Token);
            job.Token.ThrowIfCancellationRequested();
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
            _scanJob = null;
            job.Dispose();
            await ReloadAsync();
        }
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
        Height = 32,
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
