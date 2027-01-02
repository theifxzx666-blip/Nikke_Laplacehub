using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Laplacehub.Core;
using Laplacehub.Services;

namespace Laplacehub.Views;

/// <summary>
/// 版更管理：左列表 3 个组件（各一行 pill）+ 右面板四节（结论 / 关键数据 / 操作 / 详情）+ 底部统一下载管理器。
/// 版式依据 `核心目录/方案_版更看板改版_v1_20261213.md`，原型件 `核心目录/原型_版更看板_v1_20261213.html`。
/// </summary>
public sealed partial class UpdatePage : UserControl
{
    enum Comp { Self, Client, Server, Patches }

    sealed class Item
    {
        public Comp Key;
        public required Border Root;
        public required Wpf.Ui.Controls.SymbolIcon Icon;
        public required TextBlock Name;
        public required TextBlock Sub;
        public required Border Pill;
        public required TextBlock PillText;
    }

    readonly List<Item> _items = [];
    Comp _selected = Comp.Client;

    /// <summary>上次自动检测时间（进程级）：重复进出页面不重复打网络，手动刷新走「全部检查」。</summary>
    bool _checking, _attempted;

    /// <summary>上次检测完成时间（界面显示用，回答「这个结论是什么时候的」）。</summary>
    DateTime? _lastCheckAt;

    static Comp InitialComponent()
    {
        var args = Environment.GetCommandLineArgs();
        var i = Array.IndexOf(args, "--update-component");
        if (i < 0 || i + 1 >= args.Length) return Comp.Client;
        return args[i + 1].ToLowerInvariant() switch { "self" => Comp.Self, "server" => Comp.Server, "patches" => Comp.Patches, _ => Comp.Client };
    }
    AppConfig _cfg = new();
    ClientState? _client;
    ServerPackageState? _serverPkg;
    ClientPatchStatus? _patch;
    CacheState? _cache;
    SelfUpdateCheckResult? _self;
    VelopackStatus? _velo;
    UpdateCheckResult? _server;

    /// <summary>
    /// 上游（GitHub API）没读到时的一句话原因。与「包状态」分开存：上游读不到只说明
    /// 「最新提交/最新版本」这条信息缺了，不代表本机安装与服务端包检查失败。
    /// </summary>
    string? _serverUpstreamNote;
    TextBlock _bottomLog = null!;
    Border _offlineBar = null!;
    TextBlock _offlineText = null!;
    TextBlock _checkedAt = null!;
    bool _wasOffline;
    StackPanel _right = null!;

    public UpdatePage()
    {
        _cfg = ConfigStore.Load() ?? new AppConfig();
        _selected = InitialComponent();
        var root = new Grid { Margin = (Thickness)Application.Current.FindResource("PagePadding") };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // ── Header（UV-01：只留「标题 + 副标题 + 全部检查」；日志入口下放到 §4，离线开关下放到设置页）──
        var head = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var title = new StackPanel();
        title.Children.Add(new ContentControl { Content = "安装与更新", Height = 66, Tag = FindResource("Lap18"), Style = (Style)Application.Current.FindResource("LapHero") });
        head.Children.Add(title);

        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _checkedAt = new TextBlock
        {
            Text = "", FontSize = UiMetrics.F11, Opacity = 0.6,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0)
        };
        _checkedAt.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiaryBrush");
        tools.Children.Add(_checkedAt);

        var updateAll = new Wpf.Ui.Controls.Button
        {
            Content = "一键更新私服", Height = 32, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 8, 0)
        };
        updateAll.Click += async (_, _) => await RunPrivateUpdateAsync();
        tools.Children.Add(updateAll);
        var btnAll = new Wpf.Ui.Controls.Button
        {
            Content = "全部检查", Height = 32, Padding = new Thickness(16, 0, 16, 0), FontSize = UiMetrics.F12_5
        };
        UiKit.ApplyAccent(btnAll);
        btnAll.Click += async (_, _) =>
        {
            btnAll.IsEnabled = false;
            btnAll.Content = "检查中…";
            btnAll.ToolTip = "正在检查版本与补丁";
            try { await CheckAllAsync(force: true); }
            finally
            {
                btnAll.Content = "全部检查";
                btnAll.IsEnabled = true;
                btnAll.ToolTip = null;
            }
        };
        var downloads = new Button { Content = "下载管理", Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(12, 4, 12, 4) };
        downloads.Click += (_, _) => LauncherState.RequestPage("downloads");
        tools.Children.Add(downloads);
        tools.Children.Add(btnAll);
        Grid.SetColumn(tools, 1);
        head.Children.Add(tools);
        root.Children.Add(head);

        // ── 离线 InfoBar（只在离线时出现，替代原来 header 里的勾选框）──
        _offlineBar = BuildOfflineBar();
        Grid.SetRow(_offlineBar, 1);
        root.Children.Add(_offlineBar);

        // ── 左列表 + 右面板 ──
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var listBorder = new Border
        {
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(UiMetrics.R12),
            Padding = new Thickness(6), Margin = new Thickness(0, 0, 12, 0)
        };
        listBorder.SetResourceReference(Border.BackgroundProperty, "GlassStrong");
        listBorder.SetResourceReference(Border.BorderBrushProperty, "GlassBorder");

        var list = new StackPanel();
        listBorder.Child = list;
        body.Children.Add(listBorder);
        AddItem(list, Comp.Self, "Laplacehub", Wpf.Ui.Controls.SymbolRegular.AppGeneric24);
        AddItem(list, Comp.Client, "私服客户端", Wpf.Ui.Controls.SymbolRegular.Games24);
        AddItem(list, Comp.Server, "EpinelPS 服务端", Wpf.Ui.Controls.SymbolRegular.Server24);

        AddItem(list, Comp.Patches, "功能补丁", Wpf.Ui.Controls.SymbolRegular.Server24);

        var rightScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 4, 0)
        };
        rightScroll.Loaded += (_, _) =>
        {
            rightScroll.ApplyTemplate();
            if (rightScroll.Template.FindName("PART_VerticalScrollBar", rightScroll) is System.Windows.Controls.Primitives.ScrollBar bar)
            {
                bar.MinWidth = 0;
                bar.Width = 6;
            }
        };
        _right = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        rightScroll.Content = _right;
        var rightBorder = new Border
        {
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(UiMetrics.R12),
            Padding = new Thickness(18, 16, 10, 12), Child = rightScroll
        };
        rightBorder.SetResourceReference(Border.BackgroundProperty, "GlassStrong");
        rightBorder.SetResourceReference(Border.BorderBrushProperty, "GlassBorder");
        Grid.SetColumn(rightBorder, 1);
        body.Children.Add(rightBorder);
        root.Children.Add(body);
        Grid.SetRow(body, 2);

        var dock = BuildDock();
        root.Children.Add(dock);
        Grid.SetRow(dock, 3);

        Content = root;

        _right.SizeChanged += (_, _) => FitStatColumns();
        Unloaded += (_, _) =>
        {
            JobManager.Changed -= SyncDock;
            LauncherState.Changed -= OnLauncherStateChanged;
        };

        Loaded += async (_, _) =>
        {
            JobManager.Changed -= SyncDock;
            JobManager.Changed += SyncDock;
            LauncherState.Changed -= OnLauncherStateChanged;
            LauncherState.Changed += OnLauncherStateChanged;
            ReloadUpdateConfig();
            Select(_selected);
            SyncDock();
            SyncOfflineBar();
            _wasOffline = LauncherState.OfflineMode;
            StartDockDemo();
            await EnsureCheckedAsync();
        };
    }

    /// <summary>离线提示条：只在 LauncherState.OfflineMode 为真时可见，右侧给「去设置关闭」。</summary>
    Border BuildOfflineBar()
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        row.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 8, Height = 8, Fill = StatusBrush(Color.FromRgb(226, 184, 86)),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0)
        });

        _offlineText = new TextBlock
        {
            Text = "离线模式已开启，三个组件都不会联网检查。", FontSize = UiMetrics.F12,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(_offlineText, 1);
        row.Children.Add(_offlineText);

        var go = MakeGhostButton("去设置关闭", () => { LauncherState.RequestPage("settings"); return Task.CompletedTask; });
        Grid.SetColumn(go, 2);
        row.Children.Add(go);

        var bar = new Border
        {
            CornerRadius = new CornerRadius(UiMetrics.R8), BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 8, 8, 8), Margin = new Thickness(0, 0, 0, 12),
            Background = new SolidColorBrush(Color.FromArgb(0x1F, 0xE2, 0xB8, 0x56)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0xE2, 0xB8, 0x56)),
            Visibility = Visibility.Collapsed, Child = row
        };
        return bar;
    }

    void SyncOfflineBar()
    {
        if (_offlineBar is null) return;
        var offline = LauncherState.OfflineMode;
        _offlineBar.Visibility = offline ? Visibility.Visible : Visibility.Collapsed;
        if (!offline) return;
        _offlineText.Text = _lastCheckAt is { } at
            ? $"离线模式已开启，三个组件都不会联网检查（上次检测 {at:HH:mm:ss}）。"
            : "离线模式已开启，三个组件都不会联网检查。";
    }

    void OnLauncherStateChanged()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(OnLauncherStateChanged); return; }
        SyncOfflineBar();
        if (_wasOffline == LauncherState.OfflineMode) return;
        _wasOffline = LauncherState.OfflineMode;
        RefreshPanel();
    }

    /// <summary>离线态就地关闭：写配置 → 清缓存 → 等待手动检查（「去设置」之外的第二条路）。</summary>
    Task DisableOfflineAsync()
    {
        var cfg = ConfigStore.Load() ?? new AppConfig();
        cfg.OfflineMode = false;
        ConfigStore.Save(cfg);
        LauncherState.SetOffline(false);
        ClientManager.ClearManifestCache();
        ServerCache.InvalidateProbe();
        if (Window.GetWindow(this) is ShellWindow shell) shell.SyncOfflineToggle(false);
        AppServices.Log.Info("离线模式已关闭（版更页）");
        _checkedAt.Text = "已联网，点击全部检查刷新";
        return Task.CompletedTask;
    }

    void AddItem(StackPanel list, Comp key, string name, Wpf.Ui.Controls.SymbolRegular symbol)
    {
        var icon = new Wpf.Ui.Controls.SymbolIcon
        {
            Symbol = symbol, FontSize = UiMetrics.F18, Width = 20,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        icon.SetResourceReference(Control.ForegroundProperty, "TextSecondaryBrush");

        var nameTb = new TextBlock
        {
            Text = name, FontSize = UiMetrics.F12_5, FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis
        };
        var subTb = new TextBlock
        {
            Text = "", FontSize = UiMetrics.F11, Opacity = 0.75, Margin = new Thickness(0, 2, 0, 0),
            TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis
        };
        subTb.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiaryBrush");
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(nameTb);
        text.Children.Add(subTb);

        var pillText = new TextBlock { Text = "待检查", FontSize = UiMetrics.F11, VerticalAlignment = VerticalAlignment.Center };
        var pill = new Border
        {
            CornerRadius = new CornerRadius(UiMetrics.R6), BorderThickness = new Thickness(1),
            Padding = new Thickness(7, 1, 7, 1), VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.FromArgb(0x24, 0x8A, 0x8F, 0x98)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, 0x8A, 0x8F, 0x98)),
            Child = pillText
        };

        var grid = new Grid { Margin = new Thickness(10, 0, 8, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(icon);
        Grid.SetColumn(text, 1);
        text.Margin = new Thickness(10, 0, 8, 0);
        grid.Children.Add(text);
        Grid.SetColumn(pill, 2);
        grid.Children.Add(pill);

        var border = new Border
        {
            Height = 64, CornerRadius = new CornerRadius(UiMetrics.R8), Padding = new Thickness(4, 0, 4, 0),
            Background = Brushes.Transparent, BorderThickness = new Thickness(1),
            BorderBrush = Brushes.Transparent, Child = grid, Cursor = System.Windows.Input.Cursors.Hand,
            Margin = new Thickness(0, 1, 0, 1)
        };
        border.MouseLeftButtonUp += (_, _) => Select(key);
        list.Children.Add(border);
        _items.Add(new Item { Key = key, Root = border, Icon = icon, Name = nameTb, Sub = subTb, Pill = pill, PillText = pillText });
    }

    void Select(Comp key)
    {
        _selected = key;
        foreach (var item in _items)
        {
            bool on = item.Key == key;
            if (on)
            {
                // 选中态：1px 主色描边 + 8% 蓝底（与面板卡片同一套语言，不再用 3px 左蓝条）
                item.Root.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
                item.Root.Background = new SolidColorBrush(Color.FromArgb(0x14, 0x2E, 0x8B, 0xFF));
                item.Icon.SetResourceReference(Control.ForegroundProperty, "AccentBrush");
            }
            else
            {
                item.Root.BorderBrush = Brushes.Transparent;
                item.Root.Background = Brushes.Transparent;
                item.Icon.SetResourceReference(Control.ForegroundProperty, "TextSecondaryBrush");
            }
        }
        RefreshPanel();
    }

    /// <summary>
    /// 一轮全量检测。<paramref name="force"/>=true 时绕开 60 秒清单缓存
    /// （用户点「全部检查」必须看到当下值，不能是两分钟前那一份）。
    /// 2026-12-14 反馈「检测逻辑很混乱」：检测期间没有任何过程反馈，三个组件各查各的、
    /// 结果散在三个面板里 —— 现在头部实时显示「正在检查哪一项」，结束后写一条汇总。
    /// </summary>
    bool ReloadUpdateConfig()
    {
        var latest = ConfigStore.Load() ?? new AppConfig();
        var pathsChanged = latest.ClientRoot != _cfg.ClientRoot || latest.ServerDir != _cfg.ServerDir;
        _cfg = latest;
        if (!pathsChanged) return false;

        _client = null;
        _patch = null;
        _serverPkg = null;
        _server = null;
        _cache = null;
        _serverUpstreamNote = null;
        _lastCheckAt = null;
        _attempted = false;
        _featureStates = null;
        _featureRevision = null;
        _checkedAt.Text = "路径已变更";
        return true;
    }

    internal Task EnsureCheckedAsync() =>
        (_attempted && !ReloadUpdateConfig()) || LauncherState.OfflineMode
            ? Task.CompletedTask : CheckAllAsync(false);

    async Task RunPrivateUpdateAsync()
    {
        ReloadUpdateConfig();
        var owner = Window.GetWindow(this);
        var cfg = _cfg;
        if (LauncherState.OfflineMode || !PathService.IsConfigured(cfg))
        {
            AppServices.Dialog.Info(owner, "一键更新私服", "请先联网并配置私服路径。");
            return;
        }
        if (!AppServices.Dialog.Confirm(owner, "一键更新私服",
            $"客户端：{cfg.ClientRoot}\n服务端：{cfg.ServerDir}\n\n请先退出游戏和启动器。将按需安装或更新双端，保留存档，补齐并复核补丁。需要更换服务端时会先停服。", "开始更新", "取消")) return;
        if (!JobManager.TryStart(JobKind.UpdateAll, "一键更新私服", out var job, download: true))
        {
            AppServices.Dialog.Info(owner, "任务进行中", $"请等待「{job.Title}」完成。");
            return;
        }
        var progress = new Progress<string>(message =>
        {
            AppServices.Log.Info("[一键更新] " + message);
            if (_bottomLog != null) _bottomLog.Text = message;
        });
        using var route = job.RouteDownload();
        try
        {
            await LauncherState.StartupEnvironment.WaitAsync(job.Token);
            await Task.Run(() => PrivateUpdate.RunAsync(cfg, job, progress), job.Token);
            AppServices.Dialog.Info(owner, "更新完成", "客户端、服务端及补丁均已复核，可前往启动管理。");
        }
        catch (OperationCanceledException) when (job.Canceled)
        {
            AppServices.Log.Warn($"一键更新已取消 · {job.Step}，重试时复用已校验包和下载断点");
        }
        catch (Exception ex)
        {
            job.Fail();
            AppServices.Log.Error($"一键更新失败 · {job.Step} · {ex}", "UPD-5010");
            AppServices.Dialog.Error(owner, "一键更新未完成", $"{job.Step}\n{ex.Message}");
        }
        finally
        {
            job.Dispose();
            ServerCache.InvalidateProbe();
            _attempted = false;
            if (!job.Canceled && !job.Failed) await CheckAllAsync(false);
            RefreshPanel();
        }
    }

    async Task CheckAllAsync(bool force)
    {
        if (_checking || JobManager.IsRunning(JobKind.UpdateAll)) return;
        _attempted = _checking = true;
        try
        {
            _checkedAt.Text = "等待环境检测…";
            await LauncherState.StartupEnvironment;
            if (!LauncherState.OfflineMode) await RunChecksAsync(force);
        }
        catch (Exception ex)
        {
            _checkedAt.Text = "检查失败，请点击全部检查";
            AppServices.Log.Error(ex.Message, "UPD-7001", "update check failed");
        }
        finally { _checking = false; }
    }

    async Task RunChecksAsync(bool force)
    {
        force |= ReloadUpdateConfig();
        var watch = Stopwatch.StartNew();
        var count = force || _cfg.SelfUpdateAutoCheck ? 4 : 3;
        var completed = 0;
        var failed = 0;
        _checkedAt.Text = $"并行检查 0/{count}";
        async Task Check(string name, Task task)
        {
            try { await task; }
            catch (Exception ex) { failed++; AppServices.Log.Error($"{name}检查失败：{ex.Message}", "UPD-7001"); }
            _checkedAt.Text = $"已检查 {++completed}/{count}";
            AppServices.Log.Info($"{name}检查结束 · {watch.ElapsedMilliseconds} ms");
        }
        var tasks = new List<Task>
        {
            Check("客户端", CheckClientAsync(false, force)),
            Check("服务端", CheckServerAsync()),
            Check("服务端补丁", CheckFeaturesAsync())
        };
        if (count == 4) tasks.Add(Check("工作台", CheckSelfAsync()));
        await Task.WhenAll(tasks);
        _attempted = failed == 0 && _client?.Status != ClientStatus.Unknown && _serverPkg?.Status != ServerPackageStatus.Unknown;
        _lastCheckAt = DateTime.Now;
        _checkedAt.Text = $"{_lastCheckAt:HH:mm:ss} {(_attempted ? "已检查" : "部分检查失败")} · {watch.Elapsed.TotalSeconds:0.0}s";
        SyncOfflineBar();
        RefreshPanel();

        // 汇总一行：三个组件的结论放一起，用户不用点开三个面板各看一遍
        try
        {
            var clientText = _client is null ? "未检测" : _client.Status switch
            {
                ClientStatus.NotInstalled => "未安装",
                ClientStatus.Unknown => "检查失败",
                ClientStatus.UpdateAvailable => $"可更新 {_client.LocalVersion}→{_client.TargetVersion}",
                ClientStatus.ClientNewer => "客户端过新",
                ClientStatus.NeedsRepair => "需修复",
                _ => "一致"
            };
            var selfText = _items.First(x => x.Key == Comp.Self).PillText.Text;
            var serverText = _items.First(x => x.Key == Comp.Server).PillText.Text;
            AppServices.Log.Info($"版更检测汇总：客户端 {clientText} · 工作台 {selfText} · 服务端 {serverText}", "update check summary");
        }
        catch { /* 汇总失败不影响检测 */ }
    }

    void SetItemStatus(Comp key, string text, Color color)
    {
        var item = _items.FirstOrDefault(x => x.Key == key);
        if (item is null) return;
        // 260 宽的列表放不下「外部安装（可接管）」，这里统一走短文案；面板 §1 仍用全称。
        item.PillText.Text = StatusPresenter.ShortChip(text);
        item.PillText.Foreground = StatusBrush(color);
        item.Pill.Background = new SolidColorBrush(Color.FromArgb(0x24, color.R, color.G, color.B));
        item.Pill.BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, color.R, color.G, color.B));
    }

    /// <summary>
    /// 状态色统一入口：深色主题直接用原色，浅色主题把这几个「深色专用亮色」压暗，
    /// 否则白底上的亮绿/亮黄只有 2:1 左右的对比，看着像没上色。
    /// </summary>
    static Brush StatusBrush(Color c)
    {
        if (ThemeService.IsDark) return new SolidColorBrush(c);

        var (r, g, b) = (c.R, c.G, c.B);
        return new SolidColorBrush(
            r > 200 && g < 120 && b < 120 ? Color.FromRgb(179, 38, 30) :      // 红
            r > 200 && g > 150 ? Color.FromRgb(138, 91, 0) :                  // 黄
            g > 150 ? Color.FromRgb(26, 127, 69) :                            // 绿
            Color.FromRgb(107, 114, 128));                                    // 灰
    }

    void SetItemSub(Comp key, string text)
    {
        var item = _items.FirstOrDefault(x => x.Key == key);
        if (item is not null) item.Sub.Text = text;
    }

    /// <summary>StatusPresenter 的色调 → WPF Color（映射本身在 Core，这里只做类型转换）。</summary>
    static Color C(StatusTone tone) => Color.FromRgb(tone.R, tone.G, tone.B);

    void RefreshPanel()
    {
        _right.Children.Clear();
        _statGrids.Clear();
        _logHost = null;
        if (_selected == Comp.Client) BuildClient();
        else if (_selected == Comp.Self) BuildSelf();
        else if (_selected == Comp.Server) BuildServer();
        else BuildFeaturePatches();
        FitStatColumns();
    }

    /// <summary>
    /// 该组件此刻能不能操作。自己跑任务 → 自己禁用；客户端在跑 → 服务端也不许动
    /// （客户端整包替换会覆盖 NIKKEGame，服务端更新要动同一批路由文件）。
    /// </summary>
    bool TryBusy(Comp key, out string reason)
    {
        reason = "";
        if (JobManager.IsRunning(JobKind.UpdateAll))
        {
            reason = "一键更新私服进行中；进度见下载管理。";
            return true;
        }
        if (JobManager.IsRunning(JobKind.Self))
        {
            reason = "工作台正在更新，完成后才能操作本组件；进度见底部。";
            return true;
        }
        if (JobManager.IsRunning(JobKind.Client))
        {
            reason = key == Comp.Client
                ? "客户端正在更新，完成后才能操作本组件；进度见底部。"
                : "私服客户端正在更新，完成后才能操作本组件；进度见底部。";
            return true;
        }
        if (JobManager.IsRunning(JobKind.Server))
        {
            reason = "服务端正在更新，完成后才能操作本组件；进度见底部。";
            return true;
        }
        return false;
    }

    void OpenLog()
    {
        var dir = Path.Combine(ConfigStore.DataDir, "logs");
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
    }
}
