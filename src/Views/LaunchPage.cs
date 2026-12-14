using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Laplacehub.Core;
using Laplacehub.Services;

namespace Laplacehub.Views;

/// <summary>
/// 启动页：四格状态（服务端 / 端口 / 客户端 / 启动器）+ 双端按钮 + 日志三合一。
/// 日志区是整个页面唯一的滚动体：运行日志、服务端 console、操作记录各一个 Tab，
/// 不再把「最近日志」「上次操作结果」拆成两张卡。
/// </summary>
public sealed class LaunchPage : UserControl
{
    AppConfig CurrentConfig => ConfigStore.Load() ?? new AppConfig();
    readonly DispatcherTimer _timer;

    TextBlock _serverValue = null!, _serverHint = null!;
    TextBlock _portValue = null!, _portHint = null!;
    TextBlock _clientValue = null!, _clientHint = null!;
    TextBlock _launcherValue = null!, _launcherHint = null!;
    Ellipse _serverDot = null!, _portDot = null!, _clientDot = null!, _launcherDot = null!;
    Button _playPrivate = null!, _playOfficial = null!, _check = null!;
    TextBlock _clientGateHint = null!, _patchHint = null!;
    System.Windows.Shapes.Ellipse _envDot = null!;
    Border? _envBar;
    TextBlock _envMsg = null!;
    bool _clientMismatch, _clientMissing, _clientForce, _patchForce;
    bool _envDismissed;
    List<string> _patchMissing = new();
    string? _clientLocal, _clientTarget;
    LogPanel _logPanel = null!;
    CheckBox _withClient = null!;
    CheckBox _speedPick = null!;
    CheckBox _showConsole = null!;
    Border _busyPanel = null!;
    TextBlock _busyText = null!;
    ProgressBar _busyBar = null!;

    public LaunchPage()
    {
        BuildUi();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += (_, _) => RefreshStatus();
        Loaded += (_, _) => { RefreshStatus(); _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
    }

    void BuildUi()
    {
        var root = new Grid { Margin = new Thickness(24, 20, 24, 18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(104) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var title = new TextBlock { Text = "启动" };
        title.Style = (Style)Application.Current.FindResource("LhH1");
        var head = new StackPanel();
        head.Children.Add(title);
        root.Children.Add(head);


        _envBar = new Border
        {
            Margin = new Thickness(0, 0, 0, 10),
            Padding = new Thickness(14, 10, 8, 10),
            CornerRadius = new CornerRadius(UiMetrics.R8),
            BorderThickness = new Thickness(1),
            Visibility = Visibility.Collapsed
        };
        _envBar.SetResourceReference(Border.BackgroundProperty, "WarnBannerBg");
        _envBar.SetResourceReference(Border.BorderBrushProperty, "WarnBannerBorder");

        var barGrid = new Grid();
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var barIcon = new Wpf.Ui.Controls.SymbolIcon
        {
            Symbol = Wpf.Ui.Controls.SymbolRegular.Warning24,
            FontSize = UiMetrics.F16,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        };
        barIcon.SetResourceReference(Control.ForegroundProperty, "StatusWarnBrush");
        barGrid.Children.Add(barIcon);

        var barText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var barTitle = new TextBlock { Text = "环境检查未通过", FontSize = UiMetrics.F12_5, FontWeight = FontWeights.SemiBold };
        barTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        _envMsg = new TextBlock { FontSize = UiMetrics.F11_5, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap };
        _envMsg.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        barText.Children.Add(barTitle);
        barText.Children.Add(_envMsg);
        Grid.SetColumn(barText, 1);
        barGrid.Children.Add(barText);

        var barGo = new Wpf.Ui.Controls.Button
        {
            Content = "去处理", Height = 28, Padding = new Thickness(12, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0),
            ToolTip = "打开一键体检，逐项修复"
        };
        barGo.Click += (_, _) => OpenCheckReport();
        Grid.SetColumn(barGo, 2);
        barGrid.Children.Add(barGo);

        var barClose = new Wpf.Ui.Controls.Button
        {
            Content = "✕", Height = 28, Width = 28, Padding = new Thickness(0),
            Appearance = Wpf.Ui.Controls.ControlAppearance.Transparent,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0),
            ToolTip = "关闭（本次运行不再自动提示）"
        };
        // 状态栏每 2 秒刷新一次，以前 InfoBar 每次都被重新 IsOpen=true，关了又弹。
        // 自己画的关闭按钮直接记状态，刷新逻辑不再覆盖用户的选择。
        barClose.Click += (_, _) => { _envBar!.Visibility = Visibility.Collapsed; _envDismissed = true; };
        Grid.SetColumn(barClose, 3);
        barGrid.Children.Add(barClose);

        _envBar.Child = barGrid;
        head.Children.Add(_envBar);

        var cards = new Grid();
        for (var i = 0; i < 4; i++)
            cards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var server = Card("服务端", out _serverValue, out _serverHint, out _serverDot);
        var port = Card("端口 443", out _portValue, out _portHint, out _portDot);
        var client = Card("客户端版本", out _clientValue, out _clientHint, out _clientDot);
        _patchHint = new TextBlock { Text = "", FontSize = UiMetrics.F11, Margin = new Thickness(0, 1, 0, 0), TextWrapping = TextWrapping.Wrap, Cursor = System.Windows.Input.Cursors.Hand };
        _patchHint.MouseLeftButtonUp += (_, _) => LauncherState.RequestPage("update");
        ((StackPanel)client.Child).Children.Add(_patchHint);
        var launcher = Card("启动器版本", out _launcherValue, out _launcherHint, out _launcherDot);
        Grid.SetColumn(server, 0); Grid.SetColumn(port, 1);
        Grid.SetColumn(client, 2); Grid.SetColumn(launcher, 3);
        cards.Children.Add(server); cards.Children.Add(port);
        cards.Children.Add(client); cards.Children.Add(launcher);
        Grid.SetRow(cards, 1);
        root.Children.Add(cards);

        // ── 按钮行：左「双端启动 + 体检」，右「打开目录」 ──
        // 8 列：玩私服 / 玩官服 / 一键体检 / ★复选框 / 一键结束 / Hosts / 客户端目录 / 数据目录。
        // 之前只声明了 7 列，openData 的 Column=7 越界被折回第 6 列，
        // 两颗按钮叠在同一格里，文字就糊成一团「打开客户端目录 / 打开数据目录」重影。
        var actions = new Grid { Margin = new Thickness(0, 10, 0, 10) };
        for (var i = 0; i < 8; i++)
            actions.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = i == 3 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto
            });

        _playPrivate = ActionButton("玩私服", true);
        _playPrivate.Click += async (_, _) => await RunEnv("玩私服", true);
        _playOfficial = ActionButton("玩官服", false);
        _playOfficial.Click += async (_, _) => await RunEnv("玩官服", false);
        _check = ActionButton("一键体检", false);
        _check.Click += (_, _) =>
        {
            if (!JobManager.TryStart(JobKind.EnvCheck, "一键体检", out var job)) return;
            try { new CheckReportWindow(CurrentConfig) { Owner = Window.GetWindow(this) }.ShowDialog(); }
            finally { job.Dispose(); }
        };
        _playPrivate.Margin = new Thickness(0, 0, 8, 0);
        _playOfficial.Margin = new Thickness(0, 0, 8, 0);

        _withClient = new CheckBox
        {
            Content = "同时启动客户端",
            IsChecked = CurrentConfig.LaunchClientWithServer,
            FontSize = UiMetrics.F12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };
        _withClient.Checked += (_, _) => SaveWithClient(true);
        _withClient.Unchecked += (_, _) => SaveWithClient(false);

        // 主动方案：想拿最好线路时手动勾一次（完整实测带吞吐，愿意等），平时关着走缓存零等待。
        // 首装完成后会自动在后台预热一次，所以不需要常开。
        _speedPick = new CheckBox
        {
            Content = "启动前测速",
            IsChecked = CurrentConfig.LaunchSpeedPick,
            FontSize = UiMetrics.F12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(14, 0, 0, 0),
            ToolTip = "启动前把线路完整实测一遍（延迟+证书+吞吐，可能多等几十秒）。\n平时不勾：走 12 小时缓存，启动零等待。\n首次安装客户端后会自动在后台预热一次。"
        };
        _speedPick.Checked += (_, _) => SaveSpeedPick(true);
        _speedPick.Unchecked += (_, _) => SaveSpeedPick(false);

        // 2026-12-14 反馈：EpinelPS 之前固定隐藏窗口。想要自己盯服务端控制台的人给一个出口 ——
        // 勾上后走独立控制台启动（输出不接面板），默认隐藏、日志照旧接入「服务端日志」。
        _showConsole = new CheckBox
        {
            Content = "显示服务端窗口",
            IsChecked = CurrentConfig.ServerShowConsole,
            FontSize = UiMetrics.F12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(14, 0, 0, 0),
            ToolTip = "勾选：EpinelPS 以独立控制台窗口运行，日志不再接入「服务端日志」面板。\n不勾（默认）：窗口隐藏，stdout 实时进工作台服务端日志。"
        };
        _showConsole.Checked += (_, _) => SaveShowConsole(true);
        _showConsole.Unchecked += (_, _) => SaveShowConsole(false);

        var toggles = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        toggles.Children.Add(_withClient);
        toggles.Children.Add(_speedPick);
        toggles.Children.Add(_showConsole);

        var openHosts = GhostButton("Hosts 管理", () => new HostsWindow { Owner = Window.GetWindow(this) }.ShowDialog());
        var openClient = GhostButton("打开客户端目录", () => OpenFolder(CurrentConfig.ClientRoot));
        var openData = GhostButton("打开数据目录", () => OpenFolder(ConfigStore.DataDir));
        var killAll = GhostButton("一键结束", () => (Window.GetWindow(this) as ShellWindow)?.KillAllProcesses());
        killAll.Margin = new Thickness(8, 0, 0, 0);
        openClient.Margin = new Thickness(8, 0, 0, 0);
        openData.Margin = new Thickness(6, 0, 0, 0);

        Grid.SetColumn(_playPrivate, 0); Grid.SetColumn(_playOfficial, 1);
        Grid.SetColumn(_check, 2); Grid.SetColumn(toggles, 3);
        Grid.SetColumn(killAll, 4); Grid.SetColumn(openHosts, 5); Grid.SetColumn(openClient, 6); Grid.SetColumn(openData, 7);
        actions.Children.Add(_playPrivate); actions.Children.Add(_playOfficial);
        actions.Children.Add(_check); actions.Children.Add(toggles);
        _envDot = new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0,4,4,0), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        Paint(_envDot, "StatusWarnBrush");
        Grid.SetColumn(_envDot, 2); actions.Children.Add(_envDot);
        LauncherState.Changed += () => Dispatcher.BeginInvoke(RefreshEnvBadge);
        RefreshEnvBadge();
        actions.Children.Add(openHosts); actions.Children.Add(openClient); actions.Children.Add(openData); actions.Children.Add(killAll);
        Grid.SetRow(actions, 2);
        root.Children.Add(actions);

        // ── 启动进度条：切换环境 / 拉起服务端时显示，避免「点了没反应」 ──
        _busyPanel = new Border
        {
            CornerRadius = new CornerRadius(UiMetrics.R8),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 8, 12, 9),
            Margin = new Thickness(0, 0, 0, 10),
            Visibility = Visibility.Collapsed
        };
        _busyPanel.SetResourceReference(Border.BackgroundProperty, "CardBg");
        _busyPanel.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
        var busyStack = new StackPanel();
        _busyText = new TextBlock
        {
            Text = "正在启动…",
            FontSize = UiMetrics.F12,
            Margin = new Thickness(0, 0, 0, 7)
        };
        _busyBar = new ProgressBar
        {
            Height = 4,
            IsIndeterminate = true
        };
        _busyBar.SetResourceReference(Control.ForegroundProperty, "AccentBrush");
        _busyBar.SetResourceReference(Control.BackgroundProperty, "GlassStrong");
        busyStack.Children.Add(_busyText);
        busyStack.Children.Add(_busyBar);
        _busyPanel.Child = busyStack;
        Grid.SetRow(_busyPanel, 3);
        root.Children.Add(_busyPanel);

        var logCard = new Border
        {
            CornerRadius = new CornerRadius(UiMetrics.R10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 10, 14, 10),
            Child = (_logPanel = new LogPanel(compact: true))
        };
        logCard.SetResourceReference(Border.BackgroundProperty, "CardBg");
        logCard.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
        Grid.SetRow(logCard, 3);
        root.Children.Add(logCard);

        Content = root;
    }

    Border Card(string title, out TextBlock value, out TextBlock hint, out Ellipse dot)
    {
        var border = new Border
        {
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(0, 0, 10, 0)
        };
        // I5：卡片走 Token 样式（12 圆角 + 1px 细边 + CardBg，无阴影）
        border.Style = (Style)Application.Current.FindResource("LhCard");

        var stack = new StackPanel();
        var top = new StackPanel { Orientation = Orientation.Horizontal };
        dot = new Ellipse { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) };
        dot.SetResourceReference(Shape.FillProperty, "StatusIdleBrush");
        var cap = new TextBlock { Text = title, FontSize = UiMetrics.F11, VerticalAlignment = VerticalAlignment.Center };
        cap.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        top.Children.Add(dot); top.Children.Add(cap);
        value = new TextBlock { Text = "—", FontSize = UiMetrics.F15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) };
        hint = new TextBlock { Text = "", FontSize = UiMetrics.F10_5, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        stack.Children.Add(top); stack.Children.Add(value); stack.Children.Add(hint);
        border.Child = stack;
        return border;
    }

    Button ActionButton(string text, bool primary)
    {
        var b = new Button
        {
            Content = text,
            Height = 38,
            MinWidth = 104,
            Padding = new Thickness(18, 0, 18, 0),
            FontSize = UiMetrics.F13,
            FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal,
            BorderThickness = new Thickness(1)
        };

        if (primary)
        {
            UiKit.ApplyAccent(b);
        }
        else
        {
            b.SetResourceReference(Control.BackgroundProperty, "GlassStrong");
            b.SetResourceReference(Control.BorderBrushProperty, "GlassBorder");
            b.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
        }

        return b;
    }

    Button GhostButton(string text, Action click)
    {
        var b = new Button
        {
            Content = text,
            Height = 32,
            Padding = new Thickness(12, 0, 12, 0),
            FontSize = UiMetrics.F12,
            VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(1)
        };
        b.Click += (_, _) => click();
        return b;
    }

    static void OpenFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            AppServices.Log.Warn($"目录不存在：{path ?? "(未配置)"}", "ENV-0110", "folder not found");
            OpLog.Add("打开目录", false, path ?? "未配置");
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"\"{path}\"", UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppServices.Log.Error($"打开目录失败：{ex.Message}", "ENV-0111", "failed to open folder");
        }
    }

    void SaveWithClient(bool value)
    {
        var cfg = CurrentConfig;
        cfg.LaunchClientWithServer = value;
        ConfigStore.Save(cfg);
        AppServices.Log.Info("同时启动客户端：" + (value ? "开" : "关"));
    }

    void SaveSpeedPick(bool value)
    {
        var cfg = CurrentConfig;
        cfg.LaunchSpeedPick = value;
        ConfigStore.Save(cfg);
        AppServices.Log.Info("启动前测速：" + (value ? "开（本次启动会先完整实测线路）" : "关"));
    }

    void SaveShowConsole(bool value)
    {
        var cfg = CurrentConfig;
        cfg.ServerShowConsole = value;
        ConfigStore.Save(cfg);
        AppServices.Log.Info("显示服务端窗口：" + (value ? "开（下次启动以独立控制台运行，输出不接入面板）" : "关"));
    }

    bool _refreshingStatus;
    bool _initialStatusReady;

    async void RefreshStatus()
    {
        if (_refreshingStatus) return;
        _refreshingStatus = true;
        if (!_initialStatusReady)
        {
            _playPrivate.IsEnabled = false;
            _playOfficial.IsEnabled = false;
            _clientHint.Text = "正在检查启动环境…";
        }
        try
        {
            var stopped = LauncherState.SimulateStopped;
            var (cfg, owner, client, launcher) = await Task.Run(() =>
            {
                var config = CurrentConfig;
                return (config, stopped ? null : NetInfo.ListenerOwner(config.ServerPort),
                    WorkbenchProbe.ReadClientVersion(config), WorkbenchProbe.CheckLauncher(config));
            });
            _initialStatusReady = true;
            var serverName = cfg.ServerExePath is null ? null : System.IO.Path.GetFileNameWithoutExtension(cfg.ServerExePath);
            var ownerIsServer = owner is not null && (owner.Value.Name.Equals(serverName, StringComparison.OrdinalIgnoreCase) || owner.Value.Name.Equals("EpinelPS", StringComparison.OrdinalIgnoreCase));

            var serverReady = ownerIsServer;
            LauncherState.SetServerReady(serverReady);

            _serverValue.Text = !ownerIsServer ? "未运行" : $"运行中（外部启动，PID {owner!.Value.Pid}）";
            _serverHint.Text = !ownerIsServer ? "点「玩私服」会拉起" : "外部启动，仅状态可见";
            Paint(_serverDot, !ownerIsServer ? "StatusBadBrush" : "StatusOkBrush");

            _portValue.Text = owner is null ? "空闲" : owner.Value.Name;
            _portHint.Text = owner is null ? $"{cfg.ServerPort} 没有监听" : $"PID {owner.Value.Pid}";
            Paint(_portDot, owner is null ? "StatusIdleBrush" : "StatusOkBrush");

            _clientValue.Text = client.Version ?? "读不到";
            _clientHint.Text = client.Version is null ? (client.Error ?? "未读到") : "客户端文件已读取";
            _clientValue.ToolTip = client.File ?? client.Error;
            Paint(_clientDot, client.Version is null ? "StatusIdleBrush" : "StatusOkBrush");

            _launcherValue.Text = launcher.LauncherVersion ?? "读不到";
            _launcherHint.Text = launcher.Mismatched
                ? $"会对不上 · 服务端 {launcher.ServerVersionName ?? launcher.ServerVersionId ?? "?"}"
                : launcher.Matched ? "与服务端一致" : (launcher.Error ?? "未比对");
            Paint(_launcherDot, launcher.Mismatched ? "StatusWarnBrush"
                : launcher.LauncherVersion is null ? "StatusIdleBrush" : "StatusOkBrush");

            var launchBusy = JobManager.IsRunning(JobKind.Launch);
            _playOfficial.IsEnabled = !launchBusy;
            _check.IsEnabled = !launchBusy;
            _playPrivate.IsEnabled = !launchBusy;
        }
        catch (Exception ex)
        {
            _clientHint.Text = "检查失败，等待重试";
            AppServices.Log.Warn("启动状态检查失败：" + ex.Message);
        }
        finally { _refreshingStatus = false; }
    }

    async Task RefreshClientGateAsync()
    {
        try
        {
            var st = await ClientManager.CheckAsync(CurrentConfig, false, CancellationToken.None);
            _clientMissing = st.Status == ClientStatus.NotInstalled;
            _clientMismatch = !_clientMissing && st.VersionMismatch;
            _clientLocal = st.LocalVersion;
            _clientTarget = st.TargetVersion;
            _playPrivate.IsEnabled = !_clientMissing;
            if (_clientMismatch)
            {
                _playPrivate.SetResourceReference(Control.BackgroundProperty, "StatusWarnBrush");
                _playPrivate.Foreground = Brushes.Black;
            }
            else
            {
                UiKit.ApplyAccent(_playPrivate);
            }
            _clientGateHint.Text = _clientMissing
                ? $"客户端未安装，去更新页安装后启动。  " 
                : _clientMismatch
                    ? $"客户端 {st.LocalVersion ?? "?"} ≠ 服务端 {st.TargetVersion}，先更新客户端"
                    : "";
            if (_clientMissing)
            {
                var link = new Button { Content = "去安装", FontSize = UiMetrics.F11, Padding = new Thickness(0), Background = Brushes.Transparent, Foreground = new SolidColorBrush(Color.FromRgb(96, 165, 250)), BorderThickness = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand };
                link.Click += (_, _) => LauncherState.RequestPage("update");
                // 简单起见，把链接文本直接拼在提示里；点击整行提示也能跳。
                _clientGateHint.Text += "  [去安装]";
                _clientGateHint.Cursor = System.Windows.Input.Cursors.Hand;
                _clientGateHint.MouseLeftButtonUp += (_, _) => LauncherState.RequestPage("update");
            }
        }
        catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }
    }

    /// <summary>启动私服后看一眼游戏进程：启动器退出且没有游戏进程时，明确提示去重装客户端。</summary>
    async Task MonitorGameStartAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15));
            static bool Running(string name) => System.Diagnostics.Process.GetProcessesByName(name).Length > 0;

            var game = Running("NIKKE") || Running("nikke") || Running("game");
            if (game) return;

            if (Running("nikke_launcher") || Running("Launcher"))
                AppServices.Toast.Show("启动器已打开", "如果一直没进游戏，到版更页点「重装客户端 · 整包」");
            else
                AppServices.Toast.Error("游戏没有启动", "启动器已退出；请到版更页点「重装客户端 · 整包」后再试");
        }
        catch { /* ignore: 监视失败不影响主流程 */ }
    }
    void RefreshEnvBadge()
    {
        if (_envDot is null) return;
        var report = LauncherState.EnvReport;
        _envDot.Visibility = report is { AllOk: false } ? Visibility.Visible : Visibility.Collapsed;

        if (_envBar is null) return;

        var bad = report?.Items.Where(i => !i.Ok).ToArray() ?? [];
        if (bad.Length == 0)
        {
            _envBar.Visibility = Visibility.Collapsed;
            _envDismissed = false;   // 恢复正常了，下次真出问题再提示
            return;
        }

        if (_envDismissed) { _envBar.Visibility = Visibility.Collapsed; return; }

        // 「待处理：路径」这种栏目名用户看不出要干什么：换成一句人话 + 事件代码，
        // 代码能直接对到体检表里的行，也方便贴日志求助。
        _envMsg.Text = string.Join("，", bad.Select(i => $"{EnvReason(i)}（{i.DisplayCode}）"));
        _envBar.Visibility = Visibility.Visible;
    }

    /// <summary>体检项 → 人话。判据只认 Detail 里的固定措辞，改 EnvCheck 时要同步。</summary>
    static string EnvReason(EnvIssue i) => i.Key switch
    {
        "paths" => i.Detail.Contains("官服=无效") && i.Detail.Contains("私服=无效") ? "私服与官服目录都无效"
                 : i.Detail.Contains("官服=无效") ? "官服客户端目录无效"
                 : "私服目录无效",
        "server" => "服务端文件不全",
        "client" => "客户端未就绪",
        "hosts" => "私服 hosts 映射缺失",
        "cert" => "根证书未安装",
        "port" => "端口被占用",
        _ => i.Label
    };

    /// <summary>「去处理」：打开一键体检，里面每项都有对应的修复动作。</summary>
    void OpenCheckReport()
    {
        if (!JobManager.TryStart(JobKind.EnvCheck, "一键体检", out var job)) return;
        try { new CheckReportWindow(CurrentConfig) { Owner = Window.GetWindow(this) }.ShowDialog(); }
        finally { job.Dispose(); }
        _envDismissed = false;   // 体检完再刷一次，让状态与结果对齐
        RefreshStatus();
    }

    /// <summary>状态点着色走主题资源（StatusOk/Warn/Bad/Idle），切深浅色自动跟着换。</summary>
    static void Paint(Ellipse dot, string key) => dot.SetResourceReference(Shape.FillProperty, key);

    async Task RunEnv(string name, bool privateMode)
    {
        if (!_initialStatusReady) return;
        var cfg = CurrentConfig;
        if (privateMode && _patchMissing.Count > 0 && !_patchForce)
        {
            var dlg = new Window
            {
                Title = "客户端补丁未应用", Width = 470, Height = 230,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = Window.GetWindow(this), ResizeMode = ResizeMode.NoResize
            };
            var dp = new StackPanel { Margin = new Thickness(20) };
            dp.Children.Add(new TextBlock
            {
                Text = $"客户端补丁未应用（{string.Join("、", _patchMissing)}），进游戏可能连接失败。\n\n仍要启动，还是先去打补丁？",
                FontSize = UiMetrics.F13, TextWrapping = TextWrapping.Wrap
            });
            var bp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
            var go = new Button { Content = "去打补丁", Width = 100, Height = 32, Margin = new Thickness(0, 0, 8, 0) };
            go.Click += (_, _) => { LauncherState.RequestPage("update"); dlg.DialogResult = false; };
            var start = new Button { Content = "仍要启动", Width = 100, Height = 32 };
            start.Click += (_, _) => dlg.DialogResult = true;
            bp.Children.Add(go);
            bp.Children.Add(start);
            dp.Children.Add(bp);
            dlg.Content = dp;
            if (dlg.ShowDialog() != true) return;
            _patchForce = true;
        }
        // 客户端版本与服务端不一致：允许启动，但要用户明确确认一次
        if (privateMode && _clientMismatch && !_clientForce)
        {
            if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "客户端版本不一致",
                $"客户端 {_clientLocal ?? "?"} ≠ 服务端 {_clientTarget ?? "?"}。\n\n版本不一致可能导致进不去或运行报错，仍要启动吗？",
                danger: true)) return;
            _clientForce = true;
        }
        if (!JobManager.TryStart(JobKind.Launch, name, out var job))
        {
            AppServices.Log.Info($"已有启动任务在运行，忽略本次「{name}」", "launch busy");
            return;
        }

        _playPrivate.IsEnabled = false;
        _playOfficial.IsEnabled = false;
        ShowBusy(privateMode ? $"{name}：正在补齐环境并拉起服务端…" : $"{name}：正在切换 hosts / 证书…");
        var watch = Stopwatch.StartNew();
        AppServices.Log.Info($"{name}：开始", privateMode ? "switch to private server" : "switch to official server");

        // 测速进度逐候选上报（「cloud.nikke-kr.com 5/16 候选 …」）：
        // 完整实测一个候选最坏 20+ 秒、一次十几秒到几分钟，没反馈就是「卡住的错觉」。
        // Progress 必须在 UI 线程构造（见 HostsWindow.RunPlanAsync 的教训），消息同步写进运行日志。
        var progress = new Progress<string>(msg =>
        {
            UpdateBusyProgress(msg);
            AppServices.Log.Info(msg);
        });

        try
        {
            job.SetStep(privateMode ? "拉起服务端" : "切换官服环境");
            await Task.Run(() =>
            {
                if (privateMode)
                    EnvController.GoPrivate(cfg, Log, cfg.LaunchClientWithServer,
                        captureOutput: !cfg.ServerShowConsole,
                        forceSpeedPick: cfg.LaunchSpeedPick, progress: progress);
                else
                    EnvController.GoOfficial(cfg, Log, forceSpeedPick: cfg.LaunchSpeedPick,
                        progress: progress);
            });
            job.Report(100, "完成");
            AppServices.Log.Success($"{name}：完成", $"{name} finished");
            OpLog.Add(name, true, "环境切换完成", watch.Elapsed.TotalSeconds);
            RefreshStatus();
            if (privateMode)
            {
                LauncherState.RequestAutoConnect();
                _logPanel.SelectTab(1); // 启动私服后直接看服务端日志
                _ = MonitorGameStartAsync();
            }
        }
        catch (HostsPermissionException ex)
        {
            // 权限问题不甩异常原文：给结论 + 一键提权重试
            AppServices.Log.Error($"{name}：需要管理员权限（ENV-1001）", "ENV-1001", "hosts write denied");
            OpLog.Add(name, false, "需要管理员权限（ENV-1001）", watch.Elapsed.TotalSeconds);

            var ok = AppServices.Dialog.Confirm(Window.GetWindow(this), name + "需要管理员权限",
                ex.Message + "\r\n\r\n现在以管理员身份重试？",
                yes: "以管理员身份重试", no: "取消");
            if (ok)
            {
                AppServices.Log.Info("正在以管理员身份重试…");
                if (Elevation.RunElevated("--elevated-go-official"))
                {
                    AppServices.Log.Success("管理员进程已完成切换", "elevated go-official ok");
                    OpLog.Add(name, true, "已通过管理员进程完成", watch.Elapsed.TotalSeconds);
                    await Task.Delay(1200);
                }
                else
                {
                    AppServices.Log.Warn("提权被取消或失败（ENV-1003）", "elevation cancelled");
                }
            }
        }
        catch (Exception ex)
        {
            AppServices.Log.Error($"{name} 失败：{ex.Message}", "ENV-0001", "environment switch failed");
            OpLog.Add(name, false, ex.Message, watch.Elapsed.TotalSeconds);
            AppServices.Dialog.Error(Window.GetWindow(this), name + "失败", ex.Message);
        }
        finally
        {
            HideBusy();
            job.Dispose();
            _playPrivate.IsEnabled = true;
            _playOfficial.IsEnabled = true;
            RefreshStatus();
        }
    }

    /// <summary>显示启动进度（不确定态进度条 + 状态文案）。</summary>
    void ShowBusy(string message)
    {
        // 勾了「启动前测速」就把预期讲在前面：接下来先是一段逐候选推进的实测，
        // 不讲的话用户对着不确定态进度条只会得出「卡住了」的结论。
        if (CurrentConfig.LaunchSpeedPick)
            message = "启动前测速已开启：先逐候选实测线路（不勾选可跳过，平时走 12h 缓存零等待）…";
        _busyText.Text = message;
        _busyBar.IsIndeterminate = true;
        _busyPanel.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// 把测速进度消息反映到 busy 面板：文案实时更新，能解析出「n/total」时切确定态进度条。
    /// 两种消息格式（来自 <see cref="Core.HostPlanBuilder"/>）：
    ///   域名级  [2/17] jp-lobby.nikke-kr.com → …   —— 整个域名测完
    ///   候选级  [jp-lobby.nikke-kr.com] 5/16 候选 … —— 域名内第 5 个候选测完
    /// </summary>
    void UpdateBusyProgress(string msg)
    {
        _busyText.Text = msg;

        var dom = System.Text.RegularExpressions.Regex.Match(msg, @"^\[(\d+)/(\d+)\]");
        if (dom.Success)
        {
            _busyBar.Maximum = int.Parse(dom.Groups[2].Value);
            _busyBar.Value = int.Parse(dom.Groups[1].Value);
            _busyBar.IsIndeterminate = false;
            return;
        }

        // 候选级：私服只测 cloud 一个域名，n/N 就是整体进度；官服多域名并发时
        // 各域名的 n/N 会来回跳，但「在动」本身就是用户要的反馈。
        var cand = System.Text.RegularExpressions.Regex.Match(msg, @"^\[[^\]]+\] (\d+)/(\d+) ");
        if (cand.Success)
        {
            _busyBar.Maximum = int.Parse(cand.Groups[2].Value);
            _busyBar.Value = int.Parse(cand.Groups[1].Value);
            _busyBar.IsIndeterminate = false;
        }
    }

    void HideBusy() => _busyPanel.Visibility = Visibility.Collapsed;
    void Log(string message) => Dispatcher.BeginInvoke(() => AppServices.Log.Info(message));
}
