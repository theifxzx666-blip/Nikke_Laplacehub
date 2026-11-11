using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NikkeGm.Core;
using NikkeGm.Services;
using Wpf.Ui.Controls;

namespace NikkeGm.Views;

public partial class ShellWindow : FluentWindow
{
    private readonly List<NavItem> _nav;
    private readonly Dictionary<string, FrameworkElement> _pageCache = [];
    private bool _syncingUserBox;

    public ShellWindow()
    {
        InitializeComponent();

        // 实测：本机 150% 缩放下 SystemParameters.WorkArea 返回的是物理像素而非 DIP，
        // 直接当 DIP 用会让窗口宽度超出屏幕、右侧按钮被切。
        // 必须在窗口句柄建立后（此时 TransformToDevice 可用）按实际缩放比换算一次。
        SourceInitialized += (_, _) => FitToScreen();

        // F5 全局刷新。放在 PreviewKeyDown 而非 InputBindings：输入框/表格里聚焦时也能触发
        PreviewKeyDown += OnPreviewKeyDown;

        _nav = FeatureRegistry.Discover().Select(m => new NavItem(m)).ToList();
        NavList.ItemsSource = _nav;
        NavList.SelectedIndex = 0;
        SelectPageFromArgs();

        LogList.ItemsSource = AppServices.Log.Entries;
        AppServices.Log.Added += OnLogAdded;
        AppServices.Session.Changed += OnSessionChanged;


        ApplyBackground();
        RefreshSessionUi();

        if (NavList.SelectedItem is NavItem first)
            ShowPage(first);

        Loaded += (_, _) =>
        {
            UpdateCacheStatus();
            if (_refreshOnce) _ = RunRefreshOnceAsync();
        };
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
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NikkeGm");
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

        int idx = _nav.FindIndex(n => n.Id.Equals(args[i + 1], StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) NavList.SelectedIndex = idx;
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
            Dispatcher.BeginInvoke(RefreshSessionUi);
            return;
        }
        RefreshSessionUi();
    }

    private void RefreshSessionUi()
    {
        var s = AppServices.Session;

        _syncingUserBox = true;
        UserBox.ItemsSource = null;
        UserBox.ItemsSource = s.Users;
        UserBox.SelectedItem = s.CurrentUser;
        UserBox.IsEnabled = s.IsLoggedIn;
        _syncingUserBox = false;

        // 用户名/UID 比下拉宽度长时鼠标悬停看全文，别让人猜被截掉的是什么
        UserBox.ToolTip = s.CurrentUser is null
            ? "选择目标用户（GM 命令的 p1）"
            : $"当前用户：{s.CurrentUser.Display}（点开切换）";

        ConnState.Text = s.IsLoggedIn
            ? $"已连接 · {s.Users.Count} 个用户"
            : "未连接";
        BtnLogin.Content = s.IsLoggedIn ? "重登" : "登录";
        BtnLogout.Visibility = s.IsLoggedIn ? Visibility.Visible : Visibility.Collapsed;
        BtnReconnect.Visibility = s.IsLoggedIn ? Visibility.Visible : Visibility.Collapsed;
        BtnReconnect.IsEnabled = s.CurrentUser is not null;
    }

    /// <summary>
    /// 让目标账号的客户端退回标题界面（会话失效），重新登录后会重新拉取数据。
    /// 固定用「会话失效」这一种方式：客户端对 kicked-session 的反应就是回标题，另两种只会重试不刷新。
    /// </summary>
    private async void BtnReconnect_Click(object sender, RoutedEventArgs e)
    {
        if (AppServices.Session.CurrentUser is null)
        {
            AppServices.Log.Warn("请先在右上角选择目标用户");
            return;
        }

        BtnReconnect.IsEnabled = false;
        try { await AppServices.Session.ForceReconnectAsync(10, "alert"); }
        finally { BtnReconnect.IsEnabled = true; }
    }

    private void UserBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingUserBox) return;

        var user = UserBox.SelectedItem as GameUser;
        AppServices.Session.SetCurrentUser(user);
        AppServices.SaveSettings();
        AppServices.Log.Info(user is null ? "已取消目标用户" : $"目标用户切换为 {user.Display}");
    }

    private async void BtnRefreshAll_Click(object sender, RoutedEventArgs e) => await RefreshAllAsync();

    private async void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.F5) return;
        e.Handled = true;
        await RefreshAllAsync();
    }

    /// <summary>
    /// 一键刷新：重拉用户列表 → 校正存档路径 → 丢弃所有页面缓存并重建当前页。
    ///
    /// <para>
    /// 之所以要重建页面而不是只发事件：各页数据都在 <c>Loaded</c> 里读，页面实例被
    /// <see cref="_pageCache"/> 缓存着，切回去不会再走 <c>Loaded</c>。想让它重新读盘，
    /// 只能把实例丢掉重建。代价是丢失页面临时状态（筛选、选中行），换取「看到的都是最新的」。
    /// </para>
    /// </summary>
    private async Task<string> RefreshAllAsync()
    {
        var log = AppServices.Log;
        var session = AppServices.Session;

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

        // 存档：现路径还有效就复用，失效才重新探测（避免每次刷新都去扫盘）
        string dbPart;
        string? cur = AppServices.Archive.DbPath;
        if (cur is not null && File.Exists(cur))
            dbPart = "存档路径无变化";
        else if (AppServices.Archive.Locate(
                     string.IsNullOrWhiteSpace(AppServices.Settings.DbPath) ? null : AppServices.Settings.DbPath,
                     scanDrives: false))
        {
            AppServices.Settings.DbPath = AppServices.Archive.DbPath!;
            AppServices.SaveSettings();
            dbPart = "已重新定位存档";
        }
        else
        {
            dbPart = "存档未找到";
        }

        RebuildAllPages();
        UpdateCacheStatus();

        string summary = $"已刷新 · {userPart} · {dbPart}";
        log.Success(summary);
        return summary;
    }

    /// <summary>丢弃全部页面实例，当前页立刻重建，其余页下次切入时重建。</summary>
    private void RebuildAllPages()
    {
        _pageCache.Clear();
        if (NavList.SelectedItem is NavItem item) ShowPage(item);
    }

    private void BtnLogin_Click(object sender, RoutedEventArgs e)
    {
        if (!LoginWindow.ShowAndLogin(this)) return;
        RefreshSessionUi();
        UpdateCacheStatus();
    }

    private void BtnLogout_Click(object sender, RoutedEventArgs e)
    {
        AppServices.Session.Invalidate();
        RefreshSessionUi();
    }

    // ───────────────────────────── 导航 ─────────────────────────────

    private void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NavList.SelectedItem is NavItem item)
            ShowPage(item);
    }

    private void ShowPage(NavItem item)
    {
        if (!_pageCache.TryGetValue(item.Id, out var view))
        {
            try
            {
                view = item.Module.CreateView();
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

    // ───────────────────────────── 日志 ─────────────────────────────

    private void OnLogAdded(LogEntry entry)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnLogAdded(entry));
            return;
        }
        LastLog.Text = $"{entry.TimeText}  {entry.Text}";
    }

    private void BtnToggleLog_Click(object sender, RoutedEventArgs e)
    {
        bool showing = LogList.Visibility == Visibility.Visible;
        LogList.Visibility = showing ? Visibility.Collapsed : Visibility.Visible;
        BtnToggleLog.Content = showing ? "显示日志" : "隐藏日志";

        if (!showing && LogList.Items.Count > 0)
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

    /// <summary>刷新顶部缓存状态文案（预载入完成后调用）。</summary>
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
            : $"缓存：{loaded}/{total} 类 · {(latest is null ? "" : Ago(latest.Value))}";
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

    /// <summary>按设置应用背景：系统 Mica / 自定义图片 + 模糊 + 暗化 / 纯色。</summary>
    public void ApplyBackground()
    {
        var s = AppServices.Settings;

        switch (s.BackgroundMode)
        {
            case "image":
            {
                BgScrim.Visibility = Visibility.Collapsed;
                var img = AppServices.Background.Load(s.BackgroundImage);
                if (img is null)
                {
                    // 图读不到就退回系统背景（拿不到 Mica 时是实色），不让窗口变全白
                    BgImage.Visibility = Visibility.Collapsed;
                    BgTint.Opacity = 0;
                    BackdropService.Apply(this);
                    return;
                }

                WindowBackdropType = WindowBackdropType.None;
                Background = new SolidColorBrush(ThemeService.IsDark
                    ? Color.FromRgb(0x14, 0x14, 0x18)
                    : Color.FromRgb(0xF3, 0xF3, 0xF3));

                BgImage.Source = img;
                BgImage.Visibility = Visibility.Visible;
                BgImage.Opacity = 0.9;
                BgBlur.Radius = Math.Clamp(s.BackgroundBlur, 0, 40);

                BgTint.Opacity = Math.Clamp(s.BackgroundDim, 0, 80) / 100.0;
                break;
            }

            case "solid":
            {
                WindowBackdropType = WindowBackdropType.None;
                BgImage.Visibility = Visibility.Collapsed;
                BgTint.Opacity = 0;
                BgScrim.Visibility = Visibility.Collapsed;
                Background = SafeBrush(s.BackgroundColor);
                break;
            }

            default: // system
            {
                BgImage.Visibility = Visibility.Collapsed;
                BgTint.Opacity = 0;
                BgScrim.Visibility = Visibility.Visible;
                BackdropService.Apply(this);
                break;
            }
        }
    }

    private static Brush SafeBrush(string hex)
    {
        try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }
        catch { return new SolidColorBrush(Color.FromRgb(0x1B, 0x1B, 0x1F)); }
    }
}
