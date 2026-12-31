using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Laplacehub.Core;
using Laplacehub.Services;

namespace Laplacehub.Views;

/// <summary>
/// 「ACE 处理」页：私服启动时去除 ACE 的开关、当前状态和手动注入入口。
/// 实现不碰磁盘上的 ACE-Base64.dll，只在私服 nikke.exe 启动后注入进程内 hook。
/// </summary>
public sealed class AcePage : UserControl
{
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(3) };
    readonly CheckBox _toggle = new();
    readonly TextBlock _hookValue = new(), _hookHint = new();
    readonly TextBlock _fileValue = new(), _fileHint = new();
    readonly TextBlock _clientValue = new(), _clientHint = new();
    readonly TextBlock _detail = new();
    readonly Ellipse _hookDot = new(), _fileDot = new(), _clientDot = new();
    readonly Button _inject = new();
    readonly Button _refresh = new();
    bool _loading;

    AppConfig CurrentConfig => ConfigStore.Load() ?? new AppConfig();

    public AcePage()
    {
        var root = new Grid { Margin = (Thickness)Application.Current.FindResource("PagePadding") };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var titles = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        titles.Children.Add(new TextBlock { Text = "ACE 处理", Style = (Style)Application.Current.FindResource("LhH1") });
        titles.Children.Add(new TextBlock
        {
            Text = "不修改磁盘上的 ACE-Base64.dll（游戏会校验文件和签名），只在私服客户端启动后注入进程内 hook。",
            FontSize = UiMetrics.F12,
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.78,
            Margin = new Thickness(0, 4, 0, 0)
        });
        root.Children.Add(titles);

        var cards = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        cards.Children.Add(Card("内嵌 hook", out _hookValue, out _hookHint, out _hookDot));
        cards.Children.Add(Card("ACE 文件", out _fileValue, out _fileHint, out _fileDot));
        cards.Children.Add(Card("私服客户端", out _clientValue, out _clientHint, out _clientDot));
        Grid.SetRow(cards, 1);
        root.Children.Add(cards);

        var switchCard = new Border
        {
            Padding = new Thickness(16, 14, 16, 14),
            Margin = new Thickness(0, 0, 0, 10)
        };
        switchCard.Style = (Style)Application.Current.FindResource("LhCard");
        var switchPanel = new StackPanel();
        _toggle.Content = "启动私服时自动去除 ACE";
        _toggle.FontSize = UiMetrics.F13;
        _toggle.ToolTip = "勾上后，点「玩私服」会在私服客户端启动时自动注入 hook；关掉则按原样加载 ACE。官服启动不注入。";
        _toggle.Checked += (_, _) => SaveToggle(true);
        _toggle.Unchecked += (_, _) => SaveToggle(false);
        switchPanel.Children.Add(_toggle);
        switchPanel.Children.Add(new TextBlock
        {
            Text = "回滚：取消勾选即可。磁盘上的 ACE 文件、客户端文件和注册表都不会被改动。",
            FontSize = UiMetrics.F11_5,
            Opacity = 0.72,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0)
        });
        switchCard.Child = switchPanel;

        var body = new StackPanel();
        body.Children.Add(switchCard);
        var actions = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };

        _inject.Content = "立即注入运行中的客户端";
        _inject.Height = 32;
        _inject.Padding = new Thickness(14, 0, 14, 0);
        _inject.FontSize = UiMetrics.F12;
        _inject.Margin = new Thickness(0, 0, 8, 4);
        _inject.Click += (_, _) => InjectNow();
        actions.Children.Add(_inject);

        _refresh.Content = "刷新状态";
        _refresh.Height = 32;
        _refresh.Padding = new Thickness(14, 0, 14, 0);
        _refresh.FontSize = UiMetrics.F12;
        _refresh.Margin = new Thickness(0, 0, 8, 4);
        _refresh.Click += (_, _) => RefreshStatus();
        actions.Children.Add(_refresh);

        var openLaunch = new Button
        {
            Content = "打开启动页",
            Height = 32,
            Padding = new Thickness(14, 0, 14, 0),
            FontSize = UiMetrics.F12,
            Margin = new Thickness(0, 0, 8, 4)
        };
        openLaunch.Click += (_, _) => LauncherState.RequestPage("launch");
        actions.Children.Add(openLaunch);

        body.Children.Add(actions);

        _detail.FontSize = UiMetrics.F11_5;
        _detail.Opacity = 0.72;
        _detail.TextWrapping = TextWrapping.Wrap;
        _detail.Margin = new Thickness(0, 0, 0, 10);
        body.Children.Add(_detail);

        var note = new Border
        {
            Padding = new Thickness(16, 12, 16, 12),
            Child = new TextBlock
            {
                Text = "工作原理：工作台在私服 nikke.exe 启动后注入 acehook2.dll，" +
                       "hook 住 LoadLibraryExW 并把 ACE 的内存导出换成无害桩，ACE 服务/驱动不会再被拉起。" +
                       "如果客户端已经启动且 ACE 已加载，立即注入只对之后的加载生效；推荐在启动前打开上面的开关，" +
                       "再点「玩私服」。官服启动不会注入。",
                FontSize = UiMetrics.F11_5,
                Opacity = 0.78,
                TextWrapping = TextWrapping.Wrap
            }
        };
        note.SetResourceReference(Border.BackgroundProperty, "GlassStrong");
        note.SetResourceReference(Border.BorderBrushProperty, "GlassBorder");
        note.BorderThickness = new Thickness(1);
        note.CornerRadius = new CornerRadius(UiMetrics.R8);
        body.Children.Add(note);

        Grid.SetRow(body, 2);
        root.Children.Add(body);
        Content = root;

        Loaded += (_, _) => { RefreshStatus(); _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
        _timer.Tick += (_, _) => RefreshStatus();
    }

    static Border Card(string title, out TextBlock value, out TextBlock hint, out Ellipse dot)
    {
        var border = new Border { Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 10, 10) };
        border.Style = (Style)Application.Current.FindResource("LhCard");
        var stack = new StackPanel();
        var top = new StackPanel { Orientation = Orientation.Horizontal };
        dot = new Ellipse { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) };
        dot.SetResourceReference(Shape.FillProperty, "StatusIdleBrush");
        var caption = new TextBlock { Text = title, FontSize = UiMetrics.F11, VerticalAlignment = VerticalAlignment.Center };
        caption.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        top.Children.Add(dot);
        top.Children.Add(caption);
        value = new TextBlock { Text = "—", FontSize = UiMetrics.F15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) };
        hint = new TextBlock { Text = "", FontSize = UiMetrics.F10_5, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        stack.Children.Add(top);
        stack.Children.Add(value);
        stack.Children.Add(hint);
        border.Child = stack;
        return border;
    }

    static void Paint(Ellipse dot, string key) => dot.SetResourceReference(Shape.FillProperty, key);

    void SaveToggle(bool value)
    {
        if (_loading) return;
        var cfg = CurrentConfig;
        cfg.AceHookEnabled = value;
        ConfigStore.Save(cfg);
        AppServices.Log.Info("ACE 处理：" + (value ? "启动私服时自动去除 ACE" : "已关闭，按原样加载 ACE"));
        RefreshStatus();
    }

    void RefreshStatus()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            var cfg = CurrentConfig;
            _toggle.IsChecked = cfg.AceHookEnabled;
            var st = AceBypass.Probe(cfg);

            _hookValue.Text = st.HookEmbedded ? "已内置 acehook2.dll" : "未内置 hook";
            _hookHint.Text = st.HookEmbedded ? "版本随工作台打包" : "请检查打包资源";
            Paint(_hookDot, st.HookEmbedded ? "StatusOkBrush" : "StatusBadBrush");

            _fileValue.Text = st.AceDllExists ? "ACE-Base64.dll 原件在位" : "ACE-Base64.dll 未找到";
            _fileHint.Text = st.AceDllExists ? "磁盘文件不改，游戏会校验" : "客户端目录可能未配置或文件缺失";
            Paint(_fileDot, st.AceDllExists ? "StatusOkBrush" : "StatusWarnBrush");

            _clientValue.Text = st.PrivateClientCount == 0
                ? "未运行"
                : $"运行中 · {st.PrivateClientCount} 个（已注入 {st.HookedClientCount}）";
            _clientHint.Text = st.PrivateClientCount == 0 ? "启动客户端后这里会更新" : "仅匹配当前私服客户端根目录";
            Paint(_clientDot, st.PrivateClientCount == 0 ? "StatusIdleBrush"
                : st.HookedClientCount >= st.PrivateClientCount ? "StatusOkBrush" : "StatusWarnBrush");

            _detail.Text = st.Detail + (st.DriverRunning || st.ServiceRunning
                ? "。ACE 驱动/服务仍在运行：如果本次已经先用原版启动，退出游戏后再通过「玩私服」启动即可。"
                : "。ACE 驱动/服务未运行。");

            _inject.IsEnabled = st.PrivateClientCount > 0 && st.HookedClientCount < st.PrivateClientCount;
        }
        finally
        {
            _loading = false;
        }
    }

    void InjectNow()
    {
        var cfg = CurrentConfig;
        var (ok, msg) = AceBypass.InjectRunning(cfg, m => AppServices.Log.Info(m));
        AppServices.Log.Info("ACE 处理：" + msg);
        RefreshStatus();
        if (!ok) AppServices.Dialog.Info(Window.GetWindow(this), "ACE 处理", msg);
    }
}
