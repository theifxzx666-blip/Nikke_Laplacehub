using System.Windows;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using Laplacehub.Core;
using Laplacehub.Data;
using Laplacehub.Services;
using Wpf.Ui.Controls;

namespace Laplacehub.Views;

public partial class ShellWindow : FluentWindow
{
    private readonly List<NavItem> _nav;
    private readonly Dictionary<string, System.Windows.Controls.Button> _navButtons = new();
    private readonly Dictionary<string, (Border Host, RotateTransform Arrow, ToggleButton Header)> _groupViews = new();
    private NavItem? _selectedNav;
    private UpdatePage? _updates;
    private readonly Dictionary<string, FrameworkElement> _pageCache = [];

    public ShellWindow()
    {
        InitializeComponent();
        UpdateThemeIcon();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += SystemThemeChanged;
        Closed += (_, _) => Microsoft.Win32.SystemEvents.UserPreferenceChanged -= SystemThemeChanged;

        // 铭牌版本号读程序集，别再和 csproj 里手写的号脱节
        EditionText.Text = "v" + SelfUpdateChecker.CurrentVersion;

        WpfUiDialogService.Attach(RootContentDialogHost);
        ToastService.Attach(RootSnackbar);

        // 实测：本机 150% 缩放下 SystemParameters.WorkArea 返回的是物理像素而非 DIP，
        // 直接当 DIP 用会让窗口宽度超出屏幕、右侧按钮被切。
        // 必须在窗口句柄建立后（此时 TransformToDevice 可用）按实际缩放比换算一次。
        SourceInitialized += (_, _) => FitToScreen();

        // F5 全局刷新。放在 PreviewKeyDown 而非 InputBindings：输入框/表格里聚焦时也能触发
        PreviewKeyDown += OnPreviewKeyDown;

        _nav = FeatureRegistry.Discover().Select(m => new NavItem(m)).ToList();
        LauncherState.Changed += () => Dispatcher.BeginInvoke(() =>
        {
            RefreshSessionUi();
            ApplyGates();
            ChkOffline.IsChecked = LauncherState.OfflineMode;
            // 服务端就绪且还没登录 → 用已存的账密自动连一次（用户先登录了客户端也能接上）
            if (!LauncherState.ServerReady) _autoConnectTried = false;
            else if (!_autoConnectTried && !AppServices.Session.IsLoggedIn) _ = AutoConnectOnStartupAsync();
        });
        LauncherState.AutoConnectRequested += () => Dispatcher.BeginInvoke(async () => await TryAutoConnectAsync());
        LauncherState.PageRequested += id => Dispatcher.BeginInvoke(() =>
        {
            var target = _nav.FirstOrDefault(n => n.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (target is not null) ShowPage(target);
        });
        BuildNavGroups();
        MaybeScreenshot();

        LogList.ItemsSource = AppServices.Log.Entries;
        AppServices.Log.Added += OnLogAdded;
        AppServices.Session.Changed += OnSessionChanged;


        ApplyBackground();
        RefreshSessionUi();
        var cfgOffline = ConfigStore.Load();
        ChkOffline.IsChecked = cfgOffline?.OfflineMode == true;
        LauncherState.SetOffline(cfgOffline?.OfflineMode == true);
        if (!string.IsNullOrWhiteSpace(App.UpdatedFrom))
            AppServices.Log.Success($"已更新 v{App.UpdatedFrom} → v{SelfUpdateChecker.CurrentVersion}");
        if (!string.IsNullOrWhiteSpace(App.RolledBackTo))
            AppServices.Log.Success($"已回滚到 v{App.RolledBackTo}");

        // 冷启动固定回「启动」页；--page 只给截图/诊断用。
        var launch = _nav.FirstOrDefault(n => n.Id.Equals("launch", StringComparison.OrdinalIgnoreCase)) ?? _nav.FirstOrDefault();
        if (launch is not null) ShowPage(launch);
        SelectPageFromArgs();
        ApplyGates();

        Loaded += (_, _) =>
        {
            UpdateCacheStatus();
            if (_refreshOnce) _ = RunRefreshOnceAsync();
            _ = AutoConnectOnStartupAsync();
            RefreshEnvUi();

            if (LauncherState.TakePendingNotice() is { } notice)
                AppServices.Toast.Show(notice.Title, notice.Message);

            // 诊断：--dialog-demo 弹出「确认更新」对话框，配合 LH_DIALOG_SHOT 截图验收配色
            if (Environment.GetCommandLineArgs().Any(a => a.Equals("--hosts-demo", StringComparison.OrdinalIgnoreCase)))
                Dispatcher.BeginInvoke(() => new HostsWindow { Owner = this }.ShowDialog());

            if (Environment.GetCommandLineArgs().Any(a => a.Equals("--check-demo", StringComparison.OrdinalIgnoreCase)))
                Dispatcher.BeginInvoke(() => new CheckReportWindow(ConfigStore.Load() ?? new AppConfig()) { Owner = this }.ShowDialog());

            if (Environment.GetCommandLineArgs().Any(a => a.Equals("--dialog-demo", StringComparison.OrdinalIgnoreCase)))
                Dispatcher.BeginInvoke(() => AppServices.Dialog.Confirm(this, "确认更新",
                    "Laplacehub 将更新到 v1.20.0\n\n更新包：58.9 MB\n更新会关闭并重启工作台，游戏不受影响。\n安装目录：" + AppContext.BaseDirectory));

        };
    }

    /// <summary>启动时自动登录只尝试一次：没有存凭据、服务端没起、或已经登录过都直接跳过。</summary>
    private bool _autoConnectTried;

    internal Task StartChecksAsync() => LauncherState.OfflineMode
        ? Task.CompletedTask : (_updates ??= new UpdatePage()).EnsureCheckedAsync();

    private async Task AutoConnectOnStartupAsync()
    {
        if (_autoConnectTried || AppServices.Session.IsLoggedIn) return;

        var cfg = ConfigStore.Load();
        if (cfg is null || string.IsNullOrWhiteSpace(cfg.GmUser) || string.IsNullOrWhiteSpace(cfg.GmPassword))
            return;

        // 先占位再等：Loaded 和 ServerReady 变化会同时叫到这里，不先置位就会连两次
        _autoConnectTried = true;

        // 服务端起监听有先后：最多等 15 秒。不能只看 ServerReady —— 直接 --page 进别页时启动页没 Loaded，
        // 那个标志永远不会置位；这里补端口探测，端口有人听就当作服务端在跑。
        for (var i = 0; i < 15 && !LauncherState.ServerReady && NetInfo.ListenerOwner(cfg.ServerPort) is null; i++)
            await Task.Delay(1000);

        var portAlive = NetInfo.ListenerOwner(cfg.ServerPort) is not null;
        if ((!LauncherState.ServerReady && !portAlive) || AppServices.Session.IsLoggedIn) return;
        AppServices.Log.Info("检测到已保存的 GM 凭据，自动连接服务端", "auto-connect with saved credentials");
        await TryAutoConnectAsync();
    }

    /// <summary>调试用：<c>--refresh-once</c> 启动 1.5 秒后自动点一次刷新，便于截图核对效果。</summary>
    private readonly bool _refreshOnce = Environment.GetCommandLineArgs()
        .Any(a => a.Equals("--refresh-once", StringComparison.OrdinalIgnoreCase));

    private async Task RunRefreshOnceAsync()
    {
        await Task.Delay(1500);
        string summary;
        try
        {
            summary = await RefreshAllAsync();
        }
        catch (Exception ex)
        {
            summary = "REFRESH_FAILED " + ex;
            AppServices.Log.Error("自动刷新异常：" + ex.Message);
        }

        // 把结果落到文件，方便无人值守验证（界面上抓不到就走这里）
        try
        {
            string dir = ConfigStore.DataDir;
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "refresh-once.txt"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {summary}");
        }
        catch { /* 写不进去不影响主流程 */ }
    }

    /// <summary>开发期用：<c>--page &lt;模块 Id&gt;</c> 直接打开指定页（例如 gears），方便截图核对。</summary>
    private void SelectPageFromArgs()
    {
        var args = Environment.GetCommandLineArgs();
        int i = Array.FindIndex(args, a => a.Equals("--page", StringComparison.OrdinalIgnoreCase));
        if (i < 0 || i + 1 >= args.Length) return;

        var item = _nav.FirstOrDefault(n => n.Id.Equals(args[i + 1], StringComparison.OrdinalIgnoreCase));
        if (item is not null) ShowPage(item);
    }

    /// <summary>把窗口限制在工作区内并居中。</summary>
    private void FitToScreen()
    {
        // SystemParameters.WorkArea 在 WPF 中已经是 DIP，与 Width/Height 同单位，不能再除缩放比。
        // （早期版本错误地除以 TransformToDevice.M11，导致 150% 缩放下窗口只有工作区的 65%。）
        var wa = SystemParameters.WorkArea;
        double areaW = wa.Width > 0 ? wa.Width : 1280;
        double areaH = wa.Height > 0 ? wa.Height : 800;

        Width = Math.Min(1340, areaW - 24);
        Height = Math.Min(880, areaH - 24);

        Left = Math.Max(0, wa.Left + (areaW - Width) / 2);
        Top = Math.Max(0, wa.Top + (areaH - Height) / 2);
    }

    // ───────────────────────────── 会话 ─────────────────────────────

    private void OnSessionChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => { RefreshSessionUi(); ApplyGates(); });
            return;
        }
        RefreshSessionUi();
        ApplyGates();
    }

    private void RefreshSessionUi()
    {
        var s = AppServices.Session;
        SessionMascot.SetResourceReference(System.Windows.Controls.Image.SourceProperty,
            s.IsLoggedIn ? "Lap02" : LauncherState.ServerReady ? "Lap01" : "Lap09");

        if (s.IsLoggedIn)
        {
            ConnState.Text = $"已连接 · {s.Users.Count} 个用户";
            // 连上了就不需要再教「先启动服务端」——这行只在没连上时才有信息量
            ConnHint.Visibility = Visibility.Collapsed;
            ConnDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "StatusOkBrush");
        }
        else if (LauncherState.GmConnecting)
        {
            ConnState.Text = "连接中…";
            ConnHint.Text = "正在连接 GM";
            ConnHint.Visibility = Visibility.Visible;
            ConnDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "StatusWarnBrush");
        }
        else if (!string.IsNullOrWhiteSpace(LauncherState.GmError))
        {
            ConnState.Text = "连接失败";
            ConnHint.Text = "连接失败：" + LauncherState.GmError;
            ConnHint.Visibility = Visibility.Visible;
            ConnDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "StatusWarnBrush");
        }
        else
        {
            ConnState.Text = "未连接";
            ConnHint.Text = LauncherState.ServerReady ? "服务端已就绪 · 点击此行登录 GM" : "启动私服后，点击这里登录管理账号";
            ConnHint.Visibility = Visibility.Visible;
            ConnDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "StatusBadBrush");
        }

        BtnReconnect.IsEnabled = s.IsLoggedIn && s.CurrentUser is not null;
        BtnAccount.ToolTip = s.IsLoggedIn
            ? $"账号与存档 · {s.CurrentUser?.Display ?? "未选目标用户"}"
            : "登录 GM";

        RefreshAccountMenu();
        ApplyGates();
    }

    // ───────────────────────────── 账号菜单 ─────────────────────────────

    /// <summary>
    /// 标题栏头像下拉：目标账号切换 / 重新登录 / 退出账号。
    /// 以前这几件事摊在标题栏右侧（一个 190px 下拉 + 两个按钮），把常用图标挤到了右边，
    /// 现在统一收进头像菜单，标题栏只留图标。
    /// </summary>
    private void RefreshAccountMenu()
    {
        if (AccountMenu is null) return;
        AccountMenu.Children.Clear();
        var s = AppServices.Session;

        if (!s.IsLoggedIn)
        {
            AccountMenu.Children.Add(MenuCaption("尚未登录"));
            AccountMenu.Children.Add(MenuRow("登录 GM…", SymbolRegular.Person24, () =>
            {
                AccountPopup.IsOpen = false;
                ShowLogin();
            }));
            AccountMenu.Children.Add(MenuDivider());
            AccountMenu.Children.Add(MenuRow("设置…", SymbolRegular.Settings24, OpenSettings, enabled: true, openFirst: true));
            return;
        }

        AccountMenu.Children.Add(MenuCaption($"目标账号 · {s.Users.Count} 个存档"));
        foreach (var user in s.Users)
        {
            var current = s.CurrentUser is not null && user.Id == s.CurrentUser.Id;
            AccountMenu.Children.Add(MenuRow(user.Display,
                current ? SymbolRegular.CheckmarkCircle24 : SymbolRegular.Person24,
                () => SetTargetUser(user),
                highlight: current, openFirst: true));
        }

        AccountMenu.Children.Add(MenuDivider());
        AccountMenu.Children.Add(MenuRow("重新登录 GM…", SymbolRegular.ArrowSync24, () =>
        {
            AccountPopup.IsOpen = false;
            ShowLogin();
        }));
        AccountMenu.Children.Add(MenuRow("让游戏重新登录", SymbolRegular.DesktopSync24, async () =>
        {
            AccountPopup.IsOpen = false;
            await ForceReconnectAsync();
        }));
        AccountMenu.Children.Add(MenuRow("退出账号", SymbolRegular.SignOut24, () =>
        {
            AccountPopup.IsOpen = false;
            AppServices.Session.Invalidate();
            RefreshSessionUi();
        }, danger: true));
    }

    private void BtnAccount_Click(object sender, RoutedEventArgs e)
    {
        RefreshAccountMenu();
        AccountPopup.IsOpen = !AccountPopup.IsOpen;
    }

    private void SetTargetUser(GameUser? user)
    {
        AccountPopup.IsOpen = false;
        AppServices.Session.SetCurrentUser(user);
        AppServices.SaveSettings();
        AppServices.Log.Info(user is null ? "已取消目标用户" : $"目标用户切换为 {user.Display}");
        RefreshSessionUi();
    }

    private System.Windows.Controls.TextBlock MenuCaption(string text)
    {
        var tb = new System.Windows.Controls.TextBlock
        {
            Text = text,
            FontSize = UiMetrics.F10_5,
            Margin = new Thickness(8, 4, 8, 4),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        // 菜单是常驻控件（不随页面重建），取一次值切主题就不变了 → 走资源引用
        tb.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextTertiaryBrush");
        return tb;
    }

    private Border MenuDivider()
    {
        var bd = new Border { Height = 1, Margin = new Thickness(4, 5, 4, 5) };
        bd.SetResourceReference(Border.BackgroundProperty, "GlassBorder");
        return bd;
    }

    private System.Windows.Controls.Button MenuRow(string text, SymbolRegular icon, Action act,
        bool danger = false, bool highlight = false, bool enabled = true, bool openFirst = false)
    {
        var content = new DockPanel { LastChildFill = true };
        var glyph = new SymbolIcon { Symbol = icon, FontSize = UiMetrics.F14, VerticalAlignment = VerticalAlignment.Center };
        glyph.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty,
            danger ? "StatusBadBrush" : highlight ? "AccentBrush" : "TextSecondaryBrush");
        content.Children.Add(glyph);

        var label = new System.Windows.Controls.TextBlock
        {
            Text = text,
            FontSize = UiMetrics.F12_5,
            Margin = new Thickness(9, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = text
        };
        if (danger) label.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "StatusBadBrush");
        content.Children.Add(label);

        var button = new System.Windows.Controls.Button
        {
            Style = (Style)FindResource("MenuRowButton"),
            Content = content,
            IsEnabled = enabled,
            ToolTip = text
        };
        if (highlight) button.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "AccentSoft");
        button.Click += (_, _) =>
        {
            if (openFirst) AccountPopup.IsOpen = false;
            act();
        };
        return button;
    }

    private void ThemeMenu_Click(object sender, RoutedEventArgs e) =>
        ApplyThemePreference(ThemeService.IsDark ? ThemeService.Light : ThemeService.Dark);

    internal void ApplyThemePreference(string mode)
    {
        AppServices.Settings.Theme = mode;
        ThemeService.Apply(mode);
        AppServices.SaveSettings();
        UpdateThemeIcon();
        ApplyBackground();
        RebuildPagesForTheme();
        if (PageHost.Content is SettingsView settings) settings.SyncThemeSelection(mode);
    }

    private void UpdateThemeIcon()
    {
        ThemeGlyph.Data = Geometry.Parse(ThemeService.IsDark
            ? "M14,10 A6,6 0 1 1 6,2 A6,6 0 0 0 14,10"
            : "M8,4 A4,4 0 1 1 8,12 A4,4 0 1 1 8,4 M8,0 L8,2 M8,14 L8,16 M0,8 L2,8 M14,8 L16,8 M2,2 L3.5,3.5 M12.5,12.5 L14,14 M2,14 L3.5,12.5 M12.5,3.5 L14,2");
    }

    private void SystemThemeChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category is not (Microsoft.Win32.UserPreferenceCategory.General or Microsoft.Win32.UserPreferenceCategory.Color)) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (AppServices.Settings.Theme != ThemeService.System) return;
            ThemeService.Apply(ThemeService.System);
            UpdateThemeIcon();
            ApplyBackground();
            RebuildPagesForTheme();
        });
    }

    private void OpenSettings()
    {
        var target = _nav.FirstOrDefault(n => n.Id.Equals("settings", StringComparison.OrdinalIgnoreCase));
        if (target is not null) ShowPage(target);
    }

    private void BtnAbout_Click(object sender, RoutedEventArgs e) => AboutDialogs.ShowAbout(this);

    private void BtnSettings_Click(object sender, RoutedEventArgs e) => OpenSettings();


    /// <summary>
    /// 让目标账号的客户端退回标题界面（会话失效），重新登录后会重新拉取数据。
    /// 固定用「会话失效」这一种方式：客户端对 kicked-session 的反应就是回标题，另两种只会重试不刷新。
    /// </summary>
    private async void BtnReconnect_Click(object sender, RoutedEventArgs e) => await ForceReconnectAsync();

    /// <summary>
    /// 让目标账号的客户端退回标题界面（会话失效），重新登录后会重新拉取数据。
    /// 固定用「会话失效」这一种方式：客户端对 kicked-session 的反应就是回标题，另两种只会重试不刷新。
    /// 标题栏图标与头像菜单里的「刷新客户端数据」都走这里。
    /// </summary>
    private async Task ForceReconnectAsync()
    {
        if (AppServices.Session.CurrentUser is null)
        {
            AppServices.Log.Warn("请先在标题栏头像菜单里选择目标用户");
            AppServices.Toast.Error("刷新客户端数据失败", "请先选择目标用户");
            return;
        }

        if (!BtnReconnect.IsEnabled) return;
        var user = AppServices.Session.CurrentUser;
        if (!AppServices.Dialog.Confirm(this, "让游戏重新登录",
            $"目标玩家：{user.Display}\n游戏将返回标题界面，未保存的战斗进度可能丢失。仅刷新工作台请取消并按 F5。继续？", danger:true)
            || AppServices.Session.CurrentUser?.Id != user.Id) return;
        BtnReconnect.IsEnabled = false;
        try
        {
            bool ok = await AppServices.Session.ForceReconnectAsync(10, "alert");
            if (ok)
                AppServices.Toast.Show("刷新客户端数据已发送", "请求已送达服务端，重新登录游戏后检查数据");
            else
                AppServices.Toast.Error("刷新客户端数据失败", "请查看底部日志中的服务端返回原因");
        }
        finally { BtnReconnect.IsEnabled = true; }
    }

    private async void BtnRefreshAll_Click(object sender, RoutedEventArgs e) => await RefreshAllAsync();

    private async void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.F5) return;
        e.Handled = true;
        if (e.KeyboardDevice.Modifiers.HasFlag(ModifierKeys.Control))
        {
            if (AppServices.Session.IsLoggedIn) await PreloadAsync(forceRefresh: true);
            else AppServices.Log.Warn("刷新资源目录需要先登录 GM。");
        }
        await RefreshAllAsync();
    }

    private Task<string>? _refreshTask;
    private async Task<string> RefreshAllAsync()
    {
        if (_refreshTask != null) return await _refreshTask;
        BtnRefreshAll.IsEnabled = false;
        try { return await (_refreshTask = RefreshCoreAsync()); }
        catch (Exception ex)
        {
            AppServices.Log.Error("工作台刷新失败：" + ex.Message);
            return "刷新失败";
        }
        finally { _refreshTask = null; BtnRefreshAll.IsEnabled = true; }
    }

    private async Task<string> RefreshCoreAsync()
    {
        var log = AppServices.Log;
        var session = AppServices.Session;
        var previous = session.CurrentUser?.Id;

        string userPart;
        if (session.IsLoggedIn)
        {
            try
            {
                await session.ReloadUsersAsync();
                userPart = $"{session.Users.Count} 个用户";
            }
            catch (Exception ex)
            {
                log.Warn("刷新用户失败：" + ex.Message);
                userPart = "用户列表刷新失败";
            }
        }
        else
        {
            userPart = "未登录";
        }

        // 存档：每次刷新都按「服务端优先」重新核对（不扫盘，便宜）；被旧路径带偏就纠回来
        string dbPart;
        var resolvedDb = ArchiveDbResolver.Resolve(ConfigStore.Load(), AppServices.Settings.DbPath);
        if (resolvedDb.Found && AppServices.ApplyArchiveDb(resolvedDb))
        {
            var corrected = resolvedDb.Note is { Length: > 0 };
            dbPart = corrected ? "存档路径已纠正" : "已重新定位存档";
            if (corrected)
                AppServices.Toast.Show("存档路径已纠正", resolvedDb.Note!);
        }
        else if (AppServices.Archive.DbPath is not null && File.Exists(AppServices.Archive.DbPath))
        {
            dbPart = "存档路径无变化";
        }
        else
        {
            dbPart = "存档未找到";
        }

        if (previous != session.CurrentUser?.Id && _selectedNav is { } current)
        {
            _pageCache.Clear();
            ShowPage(current);
        }
        else if (PageHost.Content is PlayerDataPage player) player.RefreshPlayer();
        else if (PageHost.Content is CatalogPickerView picker) await picker.RefreshCatalogAsync();
        else if (PageHost.Content is EventsView events) await events.RefreshIfCleanAsync();
        else if (PageHost.Content is GachaPage pools) await pools.RefreshIfCleanAsync();
        else if (PageHost.Content is Features.Museum.MuseumPage museum) await museum.RefreshIfCleanAsync();
        else if (_selectedNav is { } selected && selected.Id is "archive" or "soloraid")
        {
            _pageCache.Remove(selected.Id);
            ShowPage(selected);
        }
        UpdateCacheStatus();

        string summary = $"工作台已刷新 · {userPart} · {dbPart}";
        if (userPart == "用户列表刷新失败") log.Warn(summary); else log.Success(summary);
        return summary;
    }

    /// <summary>
    /// 切主题后重建页面。纯 C# 搭的页面构造时用 <c>FindResource/TryFindResource</c>
    /// 取到的是刷子「对象引用」，<see cref="ThemeService.Apply"/> 换掉的是资源字典里的新对象，
    /// 页面手里的旧对象不会跟着变 —— 结果就是浅色卡片 + 深色文字（或反过来）。
    /// 页面已改用 <c>SetResourceReference</c> 兜底；这里再重建一次，丢掉页面临时状态换「一定对」。
    /// 有任务在跑时不重建：版更页持有下载管理器，重建会让正在看的进度条消失。
    /// </summary>
    public void RebuildPagesForTheme()
    {
        if (JobManager.RunningCount > 0)
        {
            AppServices.Log.Info("主题已切换；有任务在跑，页面保留（颜色由资源引用即时更新）", "UI-0201");
            return;
        }

        _pageCache.Clear();

        // 当前就在设置页时不能重建它：这个调用是从设置页的单选事件里发出来的，
        // 重建等于在事件处理过程中把触发者自己换掉。设置页是 XAML + DynamicResource，
        // 本来就会跟着主题走，跳过它、只把缓存清掉（下次进入重建）即可。
        if (_selectedNav is { } nav && !nav.Id.Equals("settings", StringComparison.OrdinalIgnoreCase))
            ShowPage(nav);
    }

    private void ShowLogin()
    {
        if (!LoginWindow.ShowAndLogin(this)) return;
        RefreshSessionUi();
        ApplyGates();
        UpdateCacheStatus();
    }

    /// <summary>启动时跑一次环境检查并刷侧栏；失败也给出「点此体检」，不要一直卡在“检查中”。</summary>
    void RefreshEnvUi()
    {
        if (EnvState is null) return;
        var r = LauncherState.EnvReport;
        if (r is null)
        {
            // 自检没回来（超时/异常）也不要一直卡在「检查中」，给个可点的兜底文案
            EnvState.Text = "未检测";
            EnvState.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "StatusWarnBrush");
            TodoRow.ToolTip = "环境检查未完成，点此重新体检";
            return;
        }
        // 侧栏宽度只够放结论，问题明细在体检窗口里；这里保持「一个数字」不啰嗦
        EnvState.Text = r.AllOk ? "无" : $"{r.IssueCount} 项";
        EnvState.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty,
            r.AllOk ? "TextSecondaryBrush" : "StatusWarnBrush");
        TodoRow.ToolTip = r.AllOk
            ? "环境正常，点此查看体检详情"
            : $"{r.IssueCount} 项待处理，点此打开一键体检逐项修复";
    }

    private void EnvState_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (LauncherState.EnvReport is null) return;
        new CheckReportWindow(ConfigStore.Load() ?? new AppConfig()) { Owner = this }.ShowDialog();
        RefreshEnvUi();
    }

    /// <summary>
    /// 侧栏「连接状态」行：没连上时点一下直接呼出 GM 登录窗（2026-12-14 反馈）。
    /// 已连接时点了不动作 —— 那时候该走头像菜单（切账号 / 退出）。
    /// </summary>
    private void ConnRow_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (AppServices.Session.IsLoggedIn || LauncherState.GmConnecting) return;
        ShowLogin();
    }

    /// <summary>
    /// 设置页改了离线开关后回灌标题栏那枚按钮（两处是同一个配置，不能各显示各的）。
    /// 只赋 IsChecked 不会触发 Click，不会反过来再写一次配置。
    /// </summary>
    public void SyncOfflineToggle(bool offline) => ChkOffline.IsChecked = offline;

    private void ChkOffline_Click(object sender, RoutedEventArgs e)
    {
        var cfg = ConfigStore.Load() ?? new AppConfig();
        cfg.OfflineMode = ChkOffline.IsChecked == true;
        ConfigStore.Save(cfg);
        LauncherState.SetOffline(cfg.OfflineMode);
        AppServices.Log.Info(cfg.OfflineMode ? "离线模式已开启：跳过所有联网检查" : "离线模式已关闭");
    }

    /// <summary>
    /// 一键结束：彻底关掉私服客户端、启动器和 EpinelPS 服务端。
    /// 测试时反复改数据要清场，省得一个个去任务管理器里点。
    /// </summary>
    public void KillAllProcesses()
    {
        if (!AppServices.Dialog.Confirm(this, "一键结束", "结束 NIKKE 客户端、启动器与 EpinelPS 服务端进程？", danger: true)) return;
        string[] targets = ["NIKKE", "nikke", "nikke_launcher", "Launcher", "EpinelPS"];
        List<string> killed = [];

        foreach (string name in targets)
        {
            foreach (System.Diagnostics.Process process in System.Diagnostics.Process.GetProcessesByName(name))
            {
                try
                {
                    process.Kill(true);
                    killed.Add(name);
                }
                catch
                {
                    // 有些进程没权限或已经退出，忽略
                }
            }
        }

        string summary = killed.Count == 0 ? "没有找到需要结束的进程" : "已结束：" + string.Join("、", killed.Distinct());
        AppServices.Log.Info(summary, "kill all processes");
        AppServices.Dialog.Info(this, "一键结束", summary);
    }
    private async Task TryAutoConnectAsync()
    {
        if (AppServices.Session.IsLoggedIn) return;
        var cfg = ConfigStore.Load();
        if (cfg is null || string.IsNullOrWhiteSpace(cfg.GmUser) || string.IsNullOrWhiteSpace(cfg.GmPassword))
        {
            LauncherState.SetGmError(null);
            return;
        }

        LauncherState.SetGmConnecting(true);
        LauncherState.SetGmError(null);
        try
        {
            var raw = ProtectedData.Unprotect(Convert.FromBase64String(cfg.GmPassword), null, DataProtectionScope.CurrentUser);
            var pwd = Encoding.UTF8.GetString(raw);
            var baseUrl = string.IsNullOrWhiteSpace(AppServices.Settings.BaseUrl) ? "https://localhost" : AppServices.Settings.BaseUrl;
            var (ok, msg) = await AppServices.Session.LoginAsync(baseUrl, cfg.GmUser, pwd, AppServices.Settings.LastUserId);
            if (!ok) LauncherState.SetGmError(string.IsNullOrWhiteSpace(msg) ? "登录失败" : msg);
            else { AppServices.SaveSettings(); AppServices.Log.Success("已连接 GM"); }
        }
        catch (Exception ex)
        {
            LauncherState.SetGmError(ex.Message);
        }
        finally
        {
            LauncherState.SetGmConnecting(false);
        }
    }

    // ───────────────────────────── 导航 ─────────────────────────────

    private void BuildNavGroups()
    {
        NavStack.Children.Clear();
        _navButtons.Clear();
        _groupViews.Clear();

        var defs = new (string Key, string Title, string[] Ids)[]
        {
            ("launcher", "启动器", new[] { "launch", "calendar", "update", "downloads" }),
            ("players", "玩家与发放", new[] { "playerdata", "characters", "items", "gears" }),
            ("config", "活动与招募", new[] { "events", "gacha" }),
            ("competition", "竞技与突袭", new[] { "arena", "soloraid", "museum", "union" }),
            ("tools", "工具", new[] { "commands", "archive", "ace" })
        };

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var def in defs)
        {
            var items = _nav.Where(n => def.Ids.Contains(n.Id, StringComparer.OrdinalIgnoreCase))
                .OrderBy(n => Array.FindIndex(def.Ids, id => id.Equals(n.Id, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            foreach (var item in items) used.Add(item.Id);
            if (items.Count > 0) AddGroup(def.Key, def.Title, items);
        }

        var leftovers = _nav.Where(n => !used.Contains(n.Id) && n.Id != "settings").ToList();
        if (leftovers.Count > 0) AddGroup("other", "其他", leftovers);
    }

    private void ApplyGates()
    {
        var server = LauncherState.ServerReady;
        var logged = AppServices.Session.IsLoggedIn;
        var enabled = server && logged;
        foreach (var id in new[] { "items", "characters", "gears", "arena", "events", "soloraid", "museum", "union", "gacha", "commands", "archive" })
        {
            if (_navButtons.TryGetValue(id, out var button))
            {
                button.IsEnabled = enabled;
                button.Opacity = enabled ? 1 : 0.45;
                button.ToolTip = !server ? "先启动服务端" : !logged ? "先登录 GM" : null;
            }
        }
    }

    private void AddGroup(string key, string title, List<NavItem> items)
    {
        var collapseAll = Environment.GetCommandLineArgs()
            .Any(a => a.Equals("--collapse-all", StringComparison.OrdinalIgnoreCase));
        var collapsed = collapseAll || AppServices.Settings.CollapsedGroups
            .Contains(key, StringComparer.OrdinalIgnoreCase);
        var expanded = !collapsed;

        var header = new ToggleButton
        {
            IsChecked = expanded,
            Height = 28,
            Margin = new Thickness(0, 4, 0, 2),
            Padding = new Thickness(7, 0, 6, 0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Cursor = Cursors.Hand
        };

        var titleText = new System.Windows.Controls.TextBlock
        {
            Text = title,
            FontSize = UiMetrics.F12,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        // 分组标题是纯 C# 建的，TextBlock 默认前景是黑色；深色主题下等于消失。
        // 走资源引用而不是取一次值时，切主题后跟着变，不用重建侧栏。
        titleText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextPrimaryBrush");
        // 箭头单独浮在右侧，不做按钮内容的一部分：
        // 之前塞进按钮 Grid 里，按钮模板不拉伸内容时箭头就贴着文字，看起来像「启动器▾」连在一起。
        var arrow = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 0 1 L 4 5 L 8 1"),
            StrokeThickness = 1.3,
            Width = 8,
            Height = 6,
            Stretch = Stretch.None,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
            IsHitTestVisible = false,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new RotateTransform(expanded ? 0 : -90)
        };
        // 侧栏只在启动时建一次，切主题不会重建 → 描边也必须是资源引用
        arrow.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "TextFillColorSecondaryBrush");
        var headerRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0) };
        headerRow.Children.Add(arrow);
        headerRow.Children.Add(titleText);
        header.Content = headerRow;

        // ToggleButton 的默认模板会画一个方框指示器（截图里那个空方块），
        // 换成只渲染文字的极简模板。
        var plainTemplate = new ControlTemplate(typeof(ToggleButton));
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        plainTemplate.VisualTree = border;
        header.Template = plainTemplate;
        header.Focusable = false;

        var headerHost = new Grid();
        headerHost.Children.Add(header);

        var itemPanel = new StackPanel();
        foreach (var item in items)
        {
            var button = new System.Windows.Controls.Button
            {
                Height = 34,
                // 比分组行右移约一个字（F13 ≈ 13px）：点开的分组要能看出「这些是它的子项」。
                // 行尾留 0 是为了悬停底色仍然吃满可点区域，缩进只让内容右移。
                Margin = new Thickness(2, 1, 2, 1),
                Padding = new Thickness(20, 0, 8, 0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Tag = item,
                ToolTip = item.Title
            };
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            var iconSlot = new Grid { Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Center };
            if (item.Id == "calendar")
            {
                var calendar = new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M3 5 H21 V21 H3 Z M3 10 H21 M8 3 V7 M16 3 V7 M8 14 H10 M14 14 H16 M8 17 H10"),
                    Width = 16, Height = 16, Stretch = Stretch.Uniform, StrokeThickness = 1.6,
                    StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
                };
                calendar.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,
                    new System.Windows.Data.Binding("Foreground") { Source = iconSlot, Path = new PropertyPath(System.Windows.Documents.TextElement.ForegroundProperty) });
                iconSlot.Children.Add(calendar);
            }
            else iconSlot.Children.Add(new SymbolIcon
            {
                Symbol = item.Icon, FontSize = UiMetrics.F16,
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
            });
            content.Children.Add(iconSlot);
            var itemText = new System.Windows.Controls.TextBlock
            {
                Text = item.Title,
                FontSize = UiMetrics.F13,
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            itemText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextPrimaryBrush");
            content.Children.Add(itemText);
            button.Template = (ControlTemplate)FindResource("NavRowTemplate");
            button.Content = content;
            button.Click += (_, _) => ShowPage(item);
            _navButtons[item.Id] = button;
            itemPanel.Children.Add(button);
        }

        var host = new Border
        {
            Child = itemPanel,
            ClipToBounds = true,
            Height = expanded ? double.NaN : 0,
            Background = Brushes.Transparent
        };

        var rotation = (RotateTransform)arrow.RenderTransform;
        header.Click += (_, _) =>
        {
            var expand = header.IsChecked == true;
            var current = host.ActualHeight;
            host.BeginAnimation(HeightProperty, null);
            host.Height = current;

            host.Height = double.NaN;
            host.Measure(new Size(Math.Max(1, host.ActualWidth), double.PositiveInfinity));
            var target = expand ? host.DesiredSize.Height : 0;
            host.Height = current;

            var anim = new DoubleAnimation(current, target, TimeSpan.FromMilliseconds(120))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
                FillBehavior = FillBehavior.Stop
            };
            anim.Completed += (_, _) => host.Height = expand ? double.NaN : 0;
            host.BeginAnimation(HeightProperty, anim);

            var angle = expand ? 0 : -90;
            rotation.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(angle, TimeSpan.FromMilliseconds(120))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
                    FillBehavior = FillBehavior.Stop
                });
            rotation.Angle = angle;

            var groups = AppServices.Settings.CollapsedGroups;
            groups.RemoveAll(g => g.Equals(key, StringComparison.OrdinalIgnoreCase));
            if (!expand) groups.Add(key);
            AppServices.SaveSettings();
        };

        var group = new StackPanel();
        group.Children.Add(headerHost);
        group.Children.Add(host);
        NavStack.Children.Add(group);
        _groupViews[key] = (host, rotation, header);
    }

    private void ShowPage(NavItem item)
    {
        _selectedNav = item;
        foreach (var (id, button) in _navButtons)
        {
            var selected = id.Equals(item.Id, StringComparison.OrdinalIgnoreCase);
            if (selected) button.SetResourceReference(BackgroundProperty, "LapInk");
            else button.Background = Brushes.Transparent;
            // 内容是自己拼的 StackPanel，Button.Foreground 不会传下去；
            // 选中态要改到 TextBlock 自己的资源引用上，否则「选中了但字没变」。
            if (button.Content is StackPanel contentRow &&
                contentRow.Children.OfType<System.Windows.Controls.TextBlock>().FirstOrDefault() is { } label)
            {
                label.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty,
                    selected ? "LapGold" : "TextPrimaryBrush");
                label.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
                contentRow.Children.OfType<Grid>().FirstOrDefault()?.SetResourceReference(
                    System.Windows.Documents.TextElement.ForegroundProperty, selected ? "LapGold" : "TextPrimaryBrush");
            }
            button.ClearValue(ForegroundProperty);
        }

        if (!_pageCache.TryGetValue(item.Id, out var view))
        {
            try
            {
                view = item.Id == "update" ? (_updates ??= new UpdatePage()) : item.Module.CreateView();
                _pageCache[item.Id] = view;
            }
            catch (Exception ex)
            {
                AppServices.Log.Error($"打开「{item.Title}」失败：{ex.Message}");
                return;
            }
        }

        PageHost.Content = view;
    }

    private void MaybeScreenshot()
    {
        var args = Environment.GetCommandLineArgs();
        int i = Array.FindIndex(args, a => a.Equals("--shot", StringComparison.OrdinalIgnoreCase));
        if (i < 0 || i + 1 >= args.Length) return;
        var path = args[i + 1];

        Loaded += async (_, _) =>
        {
            var delay = int.TryParse(Environment.GetEnvironmentVariable("LH_SHOT_DELAY"), out var d) ? Math.Clamp(d, 200, 60000) : 1500;
            await Task.Delay(delay);
            try
            {
                var dpi = VisualTreeHelper.GetDpi(this);
                var bmp = new RenderTargetBitmap(
                    Math.Max(1, (int)(ActualWidth * dpi.DpiScaleX)),
                    Math.Max(1, (int)(ActualHeight * dpi.DpiScaleY)),
                    96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
                bmp.Render(this);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                using var fs = File.Create(path);
                enc.Save(fs);
            }
            catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }
            Application.Current.Shutdown();
        };
    }
    // ───────────────────────────── 日志 ─────────────────────────────

    private void OnLogAdded(LogEntry entry)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnLogAdded(entry));
            return;
        }
        LastLog.Text = $"{entry.TimeText}  {entry.Text}";
        LastLog.ToolTip = LastLog.Text;
        if (LogToggle.IsChecked == true) LogPanel.StickyScroll(LogList);
    }

    /// <summary>日志抽屉的展开/折叠：表头本身就是开关，箭头跟着转，不再有一个远离日志的独立按钮。</summary>
    private void LogToggle_Changed(object sender, RoutedEventArgs e)
    {
        bool expand = LogToggle.IsChecked == true;
        LogList.Visibility = expand ? Visibility.Visible : Visibility.Collapsed;
        if (LogArrowTurn is not null) LogArrowTurn.Angle = expand ? 0 : -90;

        if (expand && LogList.Items.Count > 0)
            LogList.ScrollIntoView(LogList.Items[^1]);
    }

    private void BtnClearLog_Click(object sender, RoutedEventArgs e) => AppServices.Log.Clear();

    // ───────────────────────────── 缓存状态 ─────────────────────────────

    /// <summary>
    /// 预载入全部游戏数据。已有缓存且未过期时不会发网络请求。
    /// 并发限制为 3，避免把服务端打满。
    /// </summary>
    public async Task PreloadAsync(bool forceRefresh = false)
    {
        if (!AppServices.Session.IsLoggedIn) return;

        var types = Data.GameDataTypes.All.Select(x => x.Type).ToList();
        using var gate = new SemaphoreSlim(3);

        var tasks = types.Select(async type =>
        {
            await gate.WaitAsync();
            try
            {
                await AppServices.Catalog.GetAsync(AppServices.Session.Api, type, forceRefresh);
            }
            catch (Exception ex)
            {
                AppServices.Log.Warn($"预载入 {Data.GameDataTypes.TitleOf(type)} 失败：{ex.Message}");
            }
            finally
            {
                gate.Release();
                UpdateCacheStatus();
            }
        });

        await Task.WhenAll(tasks);
        UpdateCacheStatus();
    }

    /// <summary>刷新侧栏缓存摘要（预载入完成后调用）。侧栏只有 150px 宽，文案要短。</summary>
    public void UpdateCacheStatus()
    {
        int total = 0, loaded = 0;
        DateTime? latest = null;

        foreach (var (type, _) in Data.GameDataTypes.All)
        {
            total++;
            int n = AppServices.Catalog.CachedCount(type);
            if (n <= 0) continue;
            loaded++;
            var at = AppServices.Catalog.CachedAt(type);
            if (at is not null && (latest is null || at > latest)) latest = at;
        }

        CacheStatus.Text = loaded == 0
            ? "缓存：未载入"
            : $"缓存 {loaded}/{total} · {(latest is null ? "已就绪" : Ago(latest.Value))}";
        CacheStatus.ToolTip = loaded == 0
            ? "尚未预载入游戏数据；首次进入页面时逐项拉取"
            : $"{loaded}/{total} 类游戏数据已缓存，最近一次 {Ago(latest ?? DateTime.Now)}";
    }

    private static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        if (d.TotalMinutes < 1) return "刚刚";
        if (d.TotalHours < 1) return $"{(int)d.TotalMinutes} 分钟前";
        if (d.TotalDays < 1) return $"{(int)d.TotalHours} 小时前";
        return $"{(int)d.TotalDays} 天前";
    }

    // ───────────────────────────── 背景 ─────────────────────────────

    /// <summary>
    /// 拖动背景滑块时的实时预览：只改 <c>BlurEffect.Radius</c> 与遮罩透明度，不重算缓存。
    /// 正式值由停手后的 <see cref="ApplyBackground"/> 落定（那里会把实时模糊归零、换成预渲染图）。
    /// </summary>
    internal ImageSource? BackgroundPreviewSource => BgImage.Visibility == Visibility.Visible ? BgImage.Source : null;
    internal static double BackgroundTintOpacity(double dim) => ThemeService.IsDark
        ? Math.Clamp(dim, 0, 80) / 100.0 * 0.8
        : 0.18 + Math.Clamp(dim, 0, 80) / 100.0 * 0.48;

    public void PreviewBackground(double blur, double dim)
    {
        var s = AppServices.Settings;
        if (s.BackgroundMode != "image" || BgImage.Visibility != Visibility.Visible) return;

        BgBlur.Radius = Math.Clamp(blur, 0, 40);
        BgTint.Opacity = BackgroundTintOpacity(dim);
    }

    /// <summary>按设置应用背景：系统 Mica / 自定义图片 + 模糊 + 暗化 / 纯色。</summary>
    public void ApplyBackground()
    {
        var s = AppServices.Settings;
        bool dark = ThemeService.IsDark;

        PageSurface.SetResourceReference(Border.BackgroundProperty, "GlassPanel");
        switch (s.BackgroundMode)
        {
            case "image":
            {
                BgScrim.Visibility = Visibility.Collapsed;
                var img = AppServices.Background.LoadBlurred(s.BackgroundImage, Math.Clamp(s.BackgroundBlur, 0, 40));
                if (img is null)
                {
                    // 图读不到就退回系统背景（拿不到 Mica 时是实色），不让窗口变全白
                    BgImage.Visibility = Visibility.Collapsed;
                    BgTint.Opacity = 0;
                    BackdropService.Apply(this);
                    return;
                }

                // 顺序：先落实色底，再撤 Mica。反过来的话中间有一帧「无 Mica + 无底色」，
                // Win11 上就是闪一下大片白（2026-12-13 反馈的「深色大片白色」）。
                Background = new SolidColorBrush(dark
                    ? Color.FromRgb(0x14, 0x14, 0x18)
                    : Color.FromRgb(0xF3, 0xF3, 0xF3));
                WindowBackdropType = WindowBackdropType.None;

                PageSurface.Background = new SolidColorBrush(dark
                    ? Color.FromArgb(152, 20, 24, 32) : Color.FromArgb(170, 250, 252, 255));
                BgImage.Source = img;
                BgImage.Visibility = Visibility.Visible;
                BgBlur.Radius = 0;   // 模糊已在 BackgroundService 里预渲染并缓存，这里不再实时采样

                // 浅色下以前是「图压到 0.22 + 白遮罩 0.55 起」——叠完就是纯白，等于没设背景图
                // （2026-12-13 反馈「浅色模式背景图不显示」）。改成图保持可辨的 0.85，
                // 由白遮罩控制文字对比度：dim=0 → 0.35，dim=80 → 0.71。
                BgImage.Opacity = 1;
                BgTint.Fill = dark ? Brushes.Black : Brushes.White;
                BgTint.Opacity = BackgroundTintOpacity(s.BackgroundDim);
                break;
            }

            case "solid":
            {
                BgImage.Visibility = Visibility.Collapsed;
                BgTint.Opacity = 0;
                BgScrim.Visibility = Visibility.Collapsed;
                var solid = SafeBrush(s.BackgroundColor);
                // 浅色主题配深色纯底同样会割裂：深底在浅色下改用页面浅灰
                Background = !dark && IsDarkBrush(solid)
                    ? (Brush)FindResource("WindowScrim")
                    : solid;
                WindowBackdropType = WindowBackdropType.None;   // 先落底色再撤 Mica，避免闪白
                break;
            }

            default: // system
            {
                BgImage.Visibility = Visibility.Collapsed;
                BgTint.Opacity = 0;
                BgScrim.Visibility = Visibility.Visible;

                // Mica 拿不到（Win10 / 远程桌面 / 关了透明效果）时必须自己落一层实色底。
                // 以前只调 BackdropService 和 Scrim 透明度：窗口是透明的、Scrim 又降到 0.45，
                // 露出来的就是桌面或纯白 —— Win11 深色下表现为「大片白底 + 白字」。
                if (BackdropService.MicaUsable)
                {
                    BackdropService.Apply(this);
                    BgScrim.Opacity = 0.45;   // 能透出毛玻璃质感，同时保住正文对比度
                }
                else
                {
                    Background = TryFindResource("WindowScrim") as Brush
                                 ?? new SolidColorBrush(dark ? Color.FromRgb(0x15, 0x17, 0x1B) : Color.FromRgb(0xEE, 0xF0, 0xF3));
                    WindowBackdropType = WindowBackdropType.None;
                    BgScrim.Opacity = 1;
                }
                break;
            }
        }
    }

    static bool IsDarkBrush(Brush b)
    {
        if (b is not SolidColorBrush { Color: var c }) return false;
        return 0.299 * c.R + 0.587 * c.G + 0.114 * c.B < 110;
    }

    private static Brush SafeBrush(string hex)
    {
        try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }
        catch { return new SolidColorBrush(Color.FromRgb(0x1B, 0x1B, 0x1F)); }
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr hwnd, out NativeWindowRect rect);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, bool redraw);

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int ellipseWidth, int ellipseHeight);

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    static extern bool DeleteObject(IntPtr obj);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct NativeWindowRect
    {
        public int Left, Top, Right, Bottom;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            int round = 2; // DWMWCP_ROUND
            if (DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int)) == 0) return;
        }

        // Win10 没有 DWM 圆角，使用窗口区域裁切，保留现有窗口样式与背景。
        bool queued = false;
        bool rounded = false;
        bool closed = false;
        void RefreshCorners()
        {
            if (queued || closed) return;
            queued = true;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, new Action(() =>
            {
                queued = false;
                if (closed || WindowState == WindowState.Minimized) return;
                if (WindowState == WindowState.Maximized)
                {
                    if (rounded && SetWindowRgn(hwnd, IntPtr.Zero, true) != 0) rounded = false;
                    return;
                }

                if (!GetWindowRect(hwnd, out var rect) || rect.Right <= rect.Left || rect.Bottom <= rect.Top) return;
                var dpi = VisualTreeHelper.GetDpi(this);
                var region = CreateRoundRectRgn(0, 0, rect.Right - rect.Left + 1, rect.Bottom - rect.Top + 1,
                    (int)Math.Round(24 * dpi.DpiScaleX), (int)Math.Round(24 * dpi.DpiScaleY));
                if (region == IntPtr.Zero) return;
                if (SetWindowRgn(hwnd, region, true) != 0) rounded = true; // 系统接管区域句柄
                else DeleteObject(region);
            }));
        }

        Loaded += (_, _) => RefreshCorners();
        SizeChanged += (_, _) => RefreshCorners();
        StateChanged += (_, _) => RefreshCorners();
        DpiChanged += (_, _) => RefreshCorners();
        Closed += (_, _) => closed = true;
        RefreshCorners();
    }
}

