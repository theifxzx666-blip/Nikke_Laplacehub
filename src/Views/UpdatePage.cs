using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Laplacehub.Core;
using Laplacehub.Services;

namespace Laplacehub.Views;

/// <summary>版更管理：左列表 4 组件 + 右面板（安装位置/状态/操作/日志）+ 底部统一下载管理器。</summary>
public sealed partial class UpdatePage : UserControl
{
    enum Comp { Self, Client, Server }

    sealed class Item
    {
        public Comp Key;
        public required Border Root;
        public required System.Windows.Shapes.Ellipse Dot;
        public required TextBlock Name;
        public required TextBlock Sub;
        public required TextBlock Right;
    }

    readonly List<Item> _items = [];
    readonly List<TextBlock> _logs = [];
    Comp _selected = Comp.Client;

    /// <summary>上次自动检测时间（进程级）：重复进出页面不重复打网络，手动刷新走「全部检查」。</summary>
    static DateTime _lastAutoCheck = DateTime.MinValue;

    /// <summary>上次检测完成时间（界面显示用，回答「这个结论是什么时候的」）。</summary>
    DateTime? _lastCheckAt;

    static Comp InitialComponent()
    {
        var args = Environment.GetCommandLineArgs();
        var i = Array.IndexOf(args, "--update-component");
        if (i < 0 || i + 1 >= args.Length) return Comp.Client;
        return args[i + 1].ToLowerInvariant() switch { "self" => Comp.Self, "server" => Comp.Server, _ => Comp.Client };
    }
    AppConfig _cfg = new();
    ClientState? _client;
    ServerPackageState? _serverPkg;
    ClientPatchStatus? _patch;
    CacheState? _cache;
    SelfUpdateCheckResult? _self;
    VelopackStatus? _velo;
    UpdateCheckResult? _server;
    TextBlock _bottomLog = null!;
    CheckBox _offline = null!;
    StackPanel _right = null!;

    public UpdatePage()
    {
        _cfg = ConfigStore.Load() ?? new AppConfig();
        _selected = InitialComponent();
        var root = new Grid { Margin = new Thickness(24, 20, 24, 18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var head = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = new StackPanel();
        title.Children.Add(new TextBlock { Text = "更新", FontSize = UiMetrics.F24, FontWeight = FontWeights.SemiBold });
        title.Children.Add(new TextBlock
        {
            Text = "左边选组件，右边看详情与操作。",
            FontSize = UiMetrics.F12, Opacity = 0.82, Margin = new Thickness(0, 4, 0, 0)
        });
        head.Children.Add(title);
        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var btnAll = new Wpf.Ui.Controls.Button { Content = "全部检查", Height = 32, Padding = new Thickness(14, 0, 14, 0) };
        btnAll.Click += async (_, _) => await CheckAllAsync(force: true);
        tools.Children.Add(btnAll);
        var btnLog = new Wpf.Ui.Controls.Button { Content = "打开更新日志", Height = 32, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(8, 0, 0, 0) };
        btnLog.Click += (_, _) => OpenLog();
        tools.Children.Add(btnLog);
        _offline = new CheckBox { Content = "离线模式", FontSize = UiMetrics.F12_5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        _offline.IsChecked = LauncherState.OfflineMode;
        _offline.Click += (_, _) =>
        {
            var c = ConfigStore.Load() ?? new AppConfig();
            c.OfflineMode = _offline.IsChecked == true;
            ConfigStore.Save(c);
            LauncherState.SetOffline(c.OfflineMode);
            // 离线↔在线切换后必须重新取清单：缓存里那份可能是切换前的
            ClientManager.ClearManifestCache();
            ServerCache.InvalidateProbe();
            RefreshPanel();
        };
        tools.Children.Add(_offline);
        Grid.SetColumn(tools, 1);
        head.Children.Add(tools);
        root.Children.Add(head);

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var listBorder = new Border
        {
            Background = (Brush)Application.Current.Resources["GlassStrong"],
            BorderBrush = (Brush)Application.Current.Resources["GlassBorder"],
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(UiMetrics.R10),
            Padding = new Thickness(6), Margin = new Thickness(0, 0, 12, 0)
        };
        var list = new StackPanel();
        listBorder.Child = list;
        body.Children.Add(listBorder);
        AddItem(list, Comp.Self, "Laplacehub", "工作台自身");
        AddItem(list, Comp.Client, "私服客户端", "NIKKEG");
        AddItem(list, Comp.Server, "EpinelPS 服务端", "EpinelPS");

        _right = new StackPanel();
        var rightBorder = new Border
        {
            Background = (Brush)Application.Current.Resources["GlassStrong"],
            BorderBrush = (Brush)Application.Current.Resources["GlassBorder"],
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(UiMetrics.R10),
            Padding = new Thickness(18, 16, 18, 12), Child = _right
        };
        Grid.SetColumn(rightBorder, 1);
        body.Children.Add(rightBorder);
        root.Children.Add(body);
        Grid.SetRow(body, 1);

        var dock = BuildDock();
        root.Children.Add(dock);
        Grid.SetRow(dock, 2);

        Content = root;

        JobManager.Changed += SyncDock;
        Unloaded += (_, _) => JobManager.Changed -= SyncDock;

        Loaded += async (_, _) =>
        {
            Select(_selected);
            SyncDock();
            StartDockDemo();
            // 进页面只自动跑一轮；切左列表不再触发检测（以前每次点组件都 CheckSelectedAsync，
            // 三类安装器被反复拉着测，网络与磁盘请求排成队）。
            // 60 秒内重复进出也不重测，用户想刷新点右上「全部检查」。
            if (DateTime.Now - _lastAutoCheck < TimeSpan.FromSeconds(60)) return;
            _lastAutoCheck = DateTime.Now;
            await CheckAllAsync(force: false);
        };
    }

    void AddItem(StackPanel list, Comp key, string name, string sub)
    {
        var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(Color.FromRgb(138, 143, 152)), VerticalAlignment = VerticalAlignment.Center };
        var nameTb = new TextBlock { Text = name, FontSize = UiMetrics.F12_5, FontWeight = FontWeights.SemiBold };
        var subTb = new TextBlock { Text = sub, FontSize = UiMetrics.F10_5, Opacity = 0.78, Margin = new Thickness(0, 2, 0, 0) };
        var right = new TextBlock { Text = "", FontSize = UiMetrics.F11, Opacity = 0.8, VerticalAlignment = VerticalAlignment.Center };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(nameTb);
        text.Children.Add(subTb);
        var grid = new Grid { Margin = new Thickness(10, 0, 8, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(dot);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);
        var border = new Border
        {
            Height = 52, CornerRadius = new CornerRadius(UiMetrics.R6), Padding = new Thickness(6, 0, 6, 0),
            Background = Brushes.Transparent, Child = grid, Cursor = System.Windows.Input.Cursors.Hand
        };
        border.MouseLeftButtonUp += (_, _) => Select(key);
        list.Children.Add(border);
        _items.Add(new Item { Key = key, Root = border, Dot = dot, Name = nameTb, Sub = subTb, Right = right });
    }

    void Select(Comp key)
    {
        _selected = key;
        foreach (var item in _items)
        {
            bool on = item.Key == key;
            item.Root.Background = on
                ? new SolidColorBrush(Color.FromArgb(0x24, 0x2E, 0x8B, 0xFF))
                : Brushes.Transparent;
            item.Root.BorderBrush = on
                ? new SolidColorBrush(Color.FromRgb(0x2E, 0x8B, 0xFF))
                : Brushes.Transparent;
            item.Root.BorderThickness = new Thickness(on ? 3 : 0, 0, 0, 0);
        }
        RefreshPanel();
    }

    /// <summary>
    /// 一轮全量检测。<paramref name="force"/>=true 时绕开 60 秒清单缓存
    /// （用户点「全部检查」必须看到当下值，不能是两分钟前那一份）。
    /// </summary>
    async Task CheckAllAsync(bool force)
    {
        await CheckClientAsync(verify: false, force);
        await CheckSelfAsync();
        await CheckServerAsync();
        _lastCheckAt = DateTime.Now;
        RefreshPanel();
    }

    void SetItemStatus(Comp key, string text, Color color)
    {
        var item = _items.FirstOrDefault(x => x.Key == key);
        if (item is null) return;
        item.Right.Text = text;
        item.Dot.Fill = StatusBrush(color);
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
        if (_selected == Comp.Client) BuildClient();
        else if (_selected == Comp.Self) BuildSelf();
        else if (_selected == Comp.Server) BuildServer();
    }

    void OpenLog()
    {
        var dir = Path.Combine(ConfigStore.DataDir, "logs");
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
    }
}
