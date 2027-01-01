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
    AppConfig? _buildingConfig;
    AppConfig CurrentConfig => _buildingConfig ?? ConfigStore.Load() ?? new AppConfig();
    readonly DispatcherTimer _timer;

    TextBlock _serverValue = null!, _serverHint = null!;
    TextBlock _portValue = null!, _portHint = null!;
    TextBlock _clientValue = null!, _clientHint = null!;
    TextBlock _launcherValue = null!, _launcherHint = null!;
    Ellipse _serverDot = null!, _portDot = null!, _clientDot = null!, _launcherDot = null!;
    Button _playPrivate = null!, _playOfficial = null!, _check = null!;
    TextBlock _clientGateHint = null!, _patchHint = null!;
    Border? _envBar;
    TextBlock _envMsg = null!;
    bool _clientMismatch, _clientMissing, _clientForce;
    bool _envDismissed;
    string? _clientLocal, _clientTarget;
    LogPanel _logPanel = null!;
    CheckBox _withClient = null!;
    CheckBox _speedPick = null!;
    CheckBox _aceHook = null!;
    Border _busyPanel = null!;
    TextBlock _busyText = null!;
    ProgressBar _busyBar = null!;

    public LaunchPage()
    {
        _buildingConfig = CurrentConfig;
        BuildUi();
        _buildingConfig = null;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += (_, _) => { if (IsVisible && !JobManager.IsRunning(JobKind.Launch)) RefreshStatus(); };
        Loaded += (_, _) => { RefreshStatus(); _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
    }

    void BuildUi()
    {
        var root = new Grid { Margin = (Thickness)Application.Current.FindResource("PagePadding") };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(94) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var title = new Button { Style = (Style)Application.Current.FindResource("LapCover"), ToolTip = "查看国际服排期（北京时间）" };
        title.Click += (_, _) => LauncherState.RequestPage("calendar");
        void RefreshCover()
        {
            var now = DateTimeOffset.UtcNow;
            var period = OfficialSchedule.Cover(now);
            title.Content = period?.Title ?? "英雄，准备出击！";
            title.Tag = period == null ? "暂无新排期    /    查看日历  →" :
                $"{period.Kind}  ·  {period.Status(now)}    /    {(period.Live(now) ? period.End : period.Start).ToOffset(TimeSpan.FromHours(8)):MM.dd HH:mm} {(period.Live(now) ? "结束" : "开启")}    ›  官服日历";
        }
        RefreshCover();
        OfficialSchedule.Watch(this, RefreshCover);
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
        var barTitle = new TextBlock { Text = "启动前请检查以下项目", FontSize = UiMetrics.F12_5, FontWeight = FontWeights.SemiBold };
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
        ((StackPanel)((Grid)client.Child).Children[1]).Children.Add(_patchHint);
        var launcher = Card("启动器版本", out _launcherValue, out _launcherHint, out _launcherDot);
        Grid.SetColumn(server, 0); Grid.SetColumn(port, 1);
        Grid.SetColumn(client, 2); Grid.SetColumn(launcher, 3);
        cards.Children.Add(server); cards.Children.Add(port);
        cards.Children.Add(client); cards.Children.Add(launcher);
        Grid.SetRow(cards, 1);
        root.Children.Add(cards);

        _playPrivate = ActionButton("私服出击   ▶", true);
        _playPrivate.Click += async (_, _) => await RunEnv("玩私服", true);
        _playOfficial = ActionButton("启动官服", false);
        _playOfficial.Click += async (_, _) => await RunEnv("玩官服", false);
        _check = UiKit.IconButton("一键体检", "M2,12 L7,12 10,6 14,18 17,12 22,12");
        _check.Click += (_, _) =>
        {
            new CheckReportWindow(CurrentConfig) { Owner = Window.GetWindow(this) }.ShowDialog();
        };
        _playPrivate.Margin = new Thickness(0, 0, 8, 0);
        _playOfficial.Margin = new Thickness(0, 0, 8, 0);

        _withClient = new CheckBox
        {
            Content = "同时启动客户端",
            IsChecked = CurrentConfig.LaunchClientWithServer,
            FontSize = UiMetrics.F12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 2, 12, 2)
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
            Margin = new Thickness(0, 2, 12, 2),
            ToolTip = "启动前把线路完整实测一遍（延迟+证书+吞吐，可能多等几十秒）。\n不勾选时优先使用缓存结果。\n首次安装客户端后会自动在后台预热一次。"
        };
        _speedPick.Checked += (_, _) => SaveSpeedPick(true);
        _speedPick.Unchecked += (_, _) => SaveSpeedPick(false);

        _aceHook = new CheckBox
        {
            Content = "去除 ACE",
            IsChecked = CurrentConfig.AceHookEnabled,
            FontSize = UiMetrics.F12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 2, 12, 2),
            ToolTip = "私服客户端启动后自动注入 ACE 桩（不改磁盘文件）。\n关掉后按原样加载 ACE；官服启动不受影响。"
        };
        _aceHook.Checked += (_, _) => SaveAceHook(true);
        _aceHook.Unchecked += (_, _) => SaveAceHook(false);

        var toggles = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        toggles.Children.Add(_withClient);
        toggles.Children.Add(_speedPick);
        toggles.Children.Add(_aceHook);

        var openHosts = GhostButton("Hosts 管理", () => new HostsWindow { Owner = Window.GetWindow(this) }.ShowDialog());
        var openClient = GhostButton("打开客户端目录", () => OpenFolder(CurrentConfig.ClientRoot));
        var openData = GhostButton("打开数据目录", () => OpenFolder(ConfigStore.DataDir));
        var resources = GhostButton("检查竞技场资源", () => { });
        resources.Click += async (_, _) =>
        {
            if (_repair != null) { _repair.Cancel(); return; }
            var target = ClientResourceState.StorePath(CurrentConfig);
            var owner = Window.GetWindow(this);
            try
            {
                resources.IsEnabled = false;
                var check = await Task.Run(() => ResourceRepair.Read(target));
                if (target == null || check.GameStore == null || !check.Different || !check.LeagueMissing)
                {
                    AppServices.Dialog.Info(owner,"竞技场资源",check.LeagueMissing
                        ? "联赛界面资源缺失，未找到可同步的另一套资源。请先用游戏启动器校验资源。"
                        : "最近的游戏日志未发现冠军联赛资源缺失。未改动资源。");
                    return;
                }
                var source = check.GameStore;
                var bytes = await Task.Run(() => ResourceRepair.Check(source,target));
                if (!AppServices.Dialog.Confirm(owner,"同步冠军联赛资源",
                    $"检测到联赛资源缺失，两个目录的核心索引不一致。请核对两个游戏版本相同。\n\n来源：{source}\n目标：{target}\n\n复制并校验整库（{bytes / 1073741824d:0.00} GB），原库保留为同级备份。完成前请勿启动游戏。取消后暂存文件会保留。继续？",danger:true)) return;
                if (!JobManager.TryStart(JobKind.Client,"同步竞技场资源",out var job)) return;
                using var owned = job;
                using var scope = job.RouteDownload();
                using var cancel = new CancellationTokenSource();
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(job.Token,cancel.Token);
                _repair = cancel;
                resources.IsEnabled = true;
                resources.Content = "取消同步";
                job.SetStep("复制并校验资源");
                try
                {
                    var progress = new Progress<int>(pct => { if (_repair == cancel) { job.Report(pct); resources.Content = $"取消同步 · {pct}%"; } });
                    var backup = await Task.Run(() => ResourceRepair.CopyAndSwap(source,target,progress,linked.Token));
                    AppServices.Dialog.Info(owner,"资源同步完成","请重新进入冠军联赛验证。旧库备份位于：\n" + backup);
                }
                catch (OperationCanceledException) { job.Cancel(); }
                catch (Exception ex) { job.Failed = true; AppServices.Log.Error(ex.Message); throw; }
            }
            catch (Exception ex) { AppServices.Dialog.Error(owner,"竞技场资源",ex.Message); }
            finally { _repair = null; resources.Content = "检查竞技场资源"; resources.IsEnabled = true; }
        };
        var maintenance = new WrapPanel();
        foreach (var control in new[] { resources, openHosts, openClient, openData })
        {
            control.Margin = new Thickness(0, 0, 8, 4);
            maintenance.Children.Add(control);
        }

        var optionsButton = UiKit.IconButton("启动选项",
            "M3,6 L8,6 M12,6 L21,6 M3,12 L13,12 M17,12 L21,12 M3,18 L6,18 M10,18 L21,18 M8,4 L8,8 12,8 12,4 Z M13,10 L13,14 17,14 17,10 Z M6,16 L6,20 10,20 10,16 Z");
        var maintenanceButton = UiKit.IconButton("运行维护",
            "M3,8 L21,8 21,20 3,20 Z M8,8 L8,4 16,4 16,8 M3,13 L10,13 M14,13 L21,13 M10,11 L14,11 14,15 10,15 Z");

        var console = UiKit.IconButton("显示服务端窗口",
            "M4,5 L20,5 20,19 4,19 Z M7,9 L10,12 7,15 M13,15 L17,15");
        void UpdateConsole()
        {
            UiKit.SetIconExpanded(console, CurrentConfig.ServerShowConsole);
            console.ToolTip = CurrentConfig.ServerShowConsole
                ? "显示服务端窗口已开启。接口日志请看「服务端文件」，关闭后下次启动还可采集控制台。"
                : "工作台将实时采集 EpinelPS 日志。开启独立窗口后，控制台输出仅显示在该窗口。";
        }
        console.Click += (_, _) => { SaveShowConsole(!CurrentConfig.ServerShowConsole); UpdateConsole(); };
        UpdateConsole();
        var stop = UiKit.IconButton("一键结束",
            "M12,3 L12,12 M6.35,5.35 A8,8 0 1 0 17.65,5.35", danger: true);
        stop.Click += (_, _) => (Window.GetWindow(this) as ShellWindow)?.KillAllProcesses();

        var optionsPanel = CreateInlinePanel(optionsButton, toggles);
        var maintenancePanel = CreateInlinePanel(maintenanceButton, maintenance);
        optionsButton.Click += (_, _) => TogglePanel(optionsPanel, maintenancePanel);
        maintenanceButton.Click += (_, _) => TogglePanel(maintenancePanel, optionsPanel);
        Unloaded += (_, _) => { optionsPanel.Visibility = maintenancePanel.Visibility = Visibility.Collapsed; };

        var primary = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        primary.Children.Add(_playPrivate);
        primary.Children.Add(_playOfficial);
        var install = GhostButton("安装与更新", () => LauncherState.RequestPage("update"));
        install.ToolTip = "检查客户端、服务端和工作台版本，安装缺少的组件";
        install.Height = _playOfficial.Height;
        install.Margin = new Thickness(8, 0, 10, 0);
        install.BorderThickness = new Thickness(0);

        var toolbar = new DockPanel();
        var shortcuts = UiKit.IconGroup(optionsButton, maintenanceButton, _check, console, stop);
        DockPanel.SetDock(shortcuts, Dock.Right);
        toolbar.Children.Add(shortcuts);
        DockPanel.SetDock(install, Dock.Right);
        toolbar.Children.Add(install);
        toolbar.Children.Add(primary);

        var groups = new StackPanel();
        var heading = new TextBlock { Text = "出击准备   /   LAUNCH", Margin = new Thickness(0, 0, 0, 8) };
        heading.Style = (Style)FindResource("LhSubtitle");
        var ribbon = new DockPanel { Margin = new Thickness(0,0,0,6) };
        heading.Margin = new Thickness(0);
        heading.Foreground = (Brush)FindResource("LapGold");
        heading.FontStyle = FontStyles.Italic;
        var badge = new Border { Background = (Brush)FindResource("LapInk"), Padding = new Thickness(10,2,16,2), Child = heading };
        ribbon.Children.Add(badge);
        ribbon.Children.Add(new Border { Background = (Brush)FindResource("LapStripes"), Height = 9,
            Opacity = 0.32, Margin = new Thickness(8,0,0,0) });
        groups.Children.Add(ribbon);
        groups.Children.Add(toolbar);
        groups.Children.Add(optionsPanel);
        groups.Children.Add(maintenancePanel);
        var actions = ActionPanel(groups);
        actions.Visibility = Visibility.Visible;
        actions.Margin = new Thickness(0, 10, 0, 10);
        LauncherState.Changed += () => Dispatcher.BeginInvoke(RefreshEnvBadge);
        RefreshEnvBadge();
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
        var logSurface = new Grid();
        logCard.Child = null;
        logSurface.Children.Add(new Image { Source = (ImageSource)FindResource("Lap15"), MaxHeight = 165, Opacity = 0.09,
            VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Right, IsHitTestVisible = false });
        logSurface.Children.Add(_logPanel);
        logCard.Child = logSurface;
        logCard.SetResourceReference(Border.BackgroundProperty, "CardBg");
        logCard.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
        Grid.SetRow(logCard, 3);
        root.Children.Add(logCard);

        Content = root;
    }

    CancellationTokenSource? _repair;

    Border Card(string title, out TextBlock value, out TextBlock hint, out Ellipse dot)
    {
        var border = new Border
        {
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(0, 0, 10, 0)
        };
        border.CornerRadius = new CornerRadius(3);
        border.BorderThickness = new Thickness(3, 1, 1, 1);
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
        var face = new Grid { ClipToBounds = true };
        var streak = new Border { Width = 42, Height = 9, Opacity = 0.38, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        streak.SetResourceReference(Border.BackgroundProperty, "LapStripes");
        face.Children.Add(streak);
        face.Children.Add(stack);
        border.Child = face;
        return border;
    }

    static void TogglePanel(Border panel, Border other)
    {
        other.Visibility = Visibility.Collapsed;
        panel.Visibility = panel.IsVisible ? Visibility.Collapsed : Visibility.Visible;
    }

    static Border CreateInlinePanel(Button target, UIElement content)
    {
        var panel = ActionPanel(content);
        panel.IsVisibleChanged += (_, _) => UiKit.SetIconExpanded(target, panel.IsVisible);
        return panel;
    }

    static Border ActionPanel(UIElement content)
    {
        var panel = new Border
        {
            Child = content, Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(12, 8, 12, 8),
            CornerRadius = new CornerRadius(UiMetrics.R8), BorderThickness = new Thickness(1)
        };
        panel.SetResourceReference(Border.BackgroundProperty, "CardBg");
        panel.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
        return panel;
    }

    Button ActionButton(string text, bool primary)
    {
        var b = new Button
        {
            Content = text,
            Height = 42,
            MinWidth = 125,
            Padding = new Thickness(18, 0, 18, 0),
            FontSize = UiMetrics.F13,
            FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal,
            BorderThickness = new Thickness(1)
        };

        if (primary)
        {
            b.FontStyle = FontStyles.Italic;
            b.FontWeight = FontWeights.Black;
            b.SetResourceReference(Control.BackgroundProperty, "LapGold");
            b.SetResourceReference(Control.BorderBrushProperty, "LapGold");
            b.SetResourceReference(Control.ForegroundProperty, "LapInk");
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

    void SaveAceHook(bool value)
    {
        var cfg = CurrentConfig;
        cfg.AceHookEnabled = value;
        ConfigStore.Save(cfg);
        AppServices.Log.Info("启动时去除 ACE：" + (value ? "开（私服客户端起来后自动注入）" : "关"));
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

            _serverValue.Text = ownerIsServer ? "运行中" : owner is null ? "未启动" : "端口被占用";
            _serverHint.Text = ownerIsServer ? $"{(ServerHost.Shared.OwnedRunning ? "工作台启动" : "独立进程")} · PID {owner!.Value.Pid}"
                : owner is not null ? "请在一键体检中查看占用程序"
                : File.Exists(cfg.ServerExePath) ? "玩私服时自动启动" : "请先在安装与更新中安装服务端";
            Paint(_serverDot, ownerIsServer ? "StatusOkBrush" : owner is null ? "StatusIdleBrush" : "StatusWarnBrush");

            _portValue.Text = owner is null ? "空闲" : owner.Value.Name;
            _portHint.Text = owner is null ? $"{cfg.ServerPort} 暂未监听" : $"PID {owner.Value.Pid}";
            Paint(_portDot, owner is null ? "StatusIdleBrush" : "StatusOkBrush");

            _clientValue.Text = client.Version ?? "未识别";
            _clientHint.Text = client.Version is null ? "检查安装位置或安装客户端" : "客户端文件已读取";
            _clientValue.ToolTip = client.File ?? client.Error;
            Paint(_clientDot, client.Version is null ? "StatusIdleBrush" : "StatusOkBrush");

            _launcherValue.Text = launcher.LauncherVersion ?? "未识别";
            _launcherHint.Text = launcher.Mismatched
                ? $"版本不一致 · 服务端 {launcher.ServerVersionName ?? launcher.ServerVersionId ?? "?"}"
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
            var compatVersion = CurrentConfig.EffectiveCompatibility.GameVersion;
            var compatLocal = !string.IsNullOrWhiteSpace(compatVersion) &&
                string.Equals(st.LocalVersion, compatVersion, StringComparison.OrdinalIgnoreCase);
            _clientMissing = st.Status == ClientStatus.NotInstalled;
            _clientMismatch = !_clientMissing && st.VersionMismatch && !compatLocal;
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
        var report = LauncherState.EnvReport;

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
        new CheckReportWindow(CurrentConfig) { Owner = Window.GetWindow(this) }.ShowDialog();
        _envDismissed = false;   // 体检完再刷一次，让状态与结果对齐
        RefreshStatus();
    }

    /// <summary>状态点着色走主题资源（StatusOk/Warn/Bad/Idle），切深浅色自动跟着换。</summary>
    static void Paint(Ellipse dot, string key) => dot.SetResourceReference(Shape.FillProperty, key);

    async Task RunEnv(string name, bool privateMode)
    {
        if (!_initialStatusReady) return;
        var cfg = CurrentConfig;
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
            AppServices.Log.Info($"任务「{job.Title}」正在运行，忽略本次「{name}」", "launch busy");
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
            if (privateMode)
            {
                await LauncherState.StartupEnvironment;
                job.SetStep("核验私服补丁");
                await Task.Run(() => PrivatePatchCheck.RunAsync(cfg, job, progress), job.Token);
                job.Token.ThrowIfCancellationRequested();
            }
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
            await RefreshEnvReportAsync();
        }
    }

    /// <summary>
    /// 切换后再采一次环境快照：启动时那次要么采在官服基线（hosts/证书本来就缺），
    /// 要么是切走前的旧状态，不重采横幅会一直挂着「环境检查未通过」。
    /// </summary>
    async Task RefreshEnvReportAsync()
    {
        try
        {
            var cfg = CurrentConfig;
            var report = await Task.Run(() => EnvCheckService.RunAsync(cfg));
            LauncherState.SetEnvReport(report);
        }
        catch (Exception ex) { AppServices.Log.Warn("环境检查刷新失败：" + ex.Message); }
    }

    /// <summary>显示启动进度（不确定态进度条 + 状态文案）。</summary>
    void ShowBusy(string message)
    {
        // 勾了「启动前测速」就把预期讲在前面：接下来先是一段逐候选推进的实测，
        // 不讲的话用户对着不确定态进度条只会得出「卡住了」的结论。
        if (CurrentConfig.LaunchSpeedPick)
            message = "启动前测速已开启：先实测线路（带百分比进度；不勾选可跳过，平时走 12h 缓存零等待）…";
        _busyText.Text = message;
        _busyBar.IsIndeterminate = true;
        _busyPanel.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// 把测速进度消息反映到 busy 面板：文案实时更新，能解析出百分比时切确定态进度条。
    /// 当前格式（<see cref="Core.HostPlanProgress"/>）：<c>[42%] 文案</c> —— 覆盖准备/探测全程；
    /// 兼容老格式：域名级 <c>[2/17] jp-lobby → …</c>、候选级 <c>[cloud…] 5/16 候选 …</c>。
    /// </summary>
    void UpdateBusyProgress(string msg)
    {
        if (Core.HostPlanProgress.TryParse(msg, out var percent, out var text))
        {
            _busyText.Text = $"{percent}% · {text}";
            _busyBar.Maximum = 100;
            _busyBar.Value = percent;
            _busyBar.IsIndeterminate = false;
            return;
        }

        _busyText.Text = msg;

        var dom = System.Text.RegularExpressions.Regex.Match(msg, @"^\[(\d+)/(\d+)\]");
        if (dom.Success)
        {
            _busyBar.Maximum = int.Parse(dom.Groups[2].Value);
            _busyBar.Value = int.Parse(dom.Groups[1].Value);
            _busyBar.IsIndeterminate = false;
            return;
        }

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
