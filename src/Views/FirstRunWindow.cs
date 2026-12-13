using System.Windows;
using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Laplacehub.Core;
using Laplacehub.Services;

namespace Laplacehub.Views;

/// <summary>
/// 首次启动引导：选工作目录，并且允许单独指定「私服客户端目录 / EpinelPS 服务端目录」。
///
/// 2026-12-12 反馈的两件事都在这里收口：
///   ① 点「下一步」程序直接没了 —— 向导窗是进程里第一个窗口，WPF 会把它当成 MainWindow，
///      关掉它就触发 OnMainWindowClose 关整个程序。现在向导期间用 OnExplicitShutdown，
///      见 <see cref="App"/>。这里只是普通 Window，不自定义 TitleBar。
///   ② 旧机器上私服客户端和 EpinelPS 都装着，工作台说找不到 —— 打开就后台扫描，
///      扫到的客户端/服务端直接点一下就能填；扫不到也能自己浏览选。
/// </summary>
public sealed class FirstRunWindow : Window
{
    /// <summary>解析出来的工作目录（存 data / logs / backup）。</summary>
    public string Root { get; private set; } = "";

    /// <summary>用户选的私服客户端目录（含 sail_files 的那一层）；空表示按默认 client\NIKKEG 派生。</summary>
    public string ClientDir { get; private set; } = "";

    /// <summary>用户选的 EpinelPS 服务端目录（含 EpinelPS.exe 的那一层）。</summary>
    public string ServerDir { get; private set; } = "";

    /// <summary>官服客户端目录（可空）。以前向导只能设私服，官服永远落不了盘。</summary>
    public string OfficialDir { get; private set; } = "";

    readonly TextBox _root;
    readonly TextBox _client;
    readonly TextBox _server;
    readonly TextBox _official;
    readonly TextBlock _scanState;
    readonly StackPanel _scanList = new();
    readonly CancellationTokenSource _scanCts = new();
    bool _rootTouched;
    bool _closed;

    public FirstRunWindow(Core.RootResolution? candidate)
    {
        Title = "首次启动 · 设置路径";
        Width = 660;
        Height = 680;
        WindowStyle = WindowStyle.None;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome
        {
            CaptionHeight = 44,
            ResizeBorderThickness = new Thickness(0),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(UiMetrics.R8)
        });
        Background = new SolidColorBrush(Color.FromRgb(32, 34, 39));
        if (Application.Current.TryFindResource("TextFillColorPrimaryBrush") is Brush fg) Foreground = fg;
        if (Application.Current.TryFindResource("ApplicationBackgroundBrush") is Brush bg) Background = bg;

        var surface = new Border
        {
            CornerRadius = new CornerRadius(UiMetrics.R8),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
            ClipToBounds = true
        };
        var outer = new Grid();
        outer.Children.Add(new Border
        {
            Height = 90,
            VerticalAlignment = VerticalAlignment.Top,
            Background = new LinearGradientBrush(Color.FromArgb(90, 46, 125, 209), Color.FromArgb(0, 46, 125, 209), 90)
        });

        var titleBar = new Grid { Height = 44, Margin = new Thickness(24, 0, 16, 0), VerticalAlignment = VerticalAlignment.Top };
        titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleBar.Children.Add(new TextBlock
        {
            Text = "首次启动 · 设置路径",
            FontSize = UiMetrics.F12, Opacity = 0.8, VerticalAlignment = VerticalAlignment.Center
        });
        var close = new Button { Content = "×", Width = 28, Height = 28, Background = Brushes.Transparent, BorderThickness = new Thickness(0), FontSize = UiMetrics.F16 };
        close.Click += (_, _) => DialogResult = false;
        Grid.SetColumn(close, 1);
        titleBar.Children.Add(close);
        titleBar.MouseLeftButtonDown += (_, _) => { try { DragMove(); } catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); } };
        outer.Children.Add(titleBar);

        var panel = new StackPanel { Margin = new Thickness(24, 52, 24, 18) };
        panel.Children.Add(new TextBlock { Text = "先认一下路径", FontSize = UiMetrics.F22, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBlock
        {
            Text = "工作台按标志文件自动找客户端与服务端；找不到就点「选取」自己指定。配置与日志默认在 %APPDATA%\\Laplacehub，便携模式（exe 旁有 portable.txt）跟随 exe。",
            FontSize = UiMetrics.F12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 10)
        });

        // ── 自动检测 ──
        panel.Children.Add(Label("自动检测"));
        _scanState = new TextBlock { Text = "正在扫描各磁盘…", FontSize = UiMetrics.F11, Opacity = 0.6, Margin = new Thickness(0, 2, 0, 4) };
        panel.Children.Add(_scanState);
        var scanBox = new Border
        {
            CornerRadius = new CornerRadius(UiMetrics.R6),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
            Padding = new Thickness(8, 6, 8, 6),
            MaxHeight = 132
        };
        scanBox.Child = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = _scanList
        };
        panel.Children.Add(scanBox);

        // ── 手动指定 ──
        panel.Children.Add(Label("目录"));
        _client = PathRow(panel, "私服客户端", out var clientBrowse);
        clientBrowse.Click += (_, _) => PickFolder(_client, "选择私服客户端目录（含 sail_files 的那一层）");
        _server = PathRow(panel, "服务端目录", out var serverBrowse);
        serverBrowse.Click += (_, _) => PickFolder(_server, "选择 EpinelPS 服务端目录（含 EpinelPS.exe）");
        _official = PathRow(panel, "官服客户端", out var officialBrowse);
        officialBrowse.Click += (_, _) => PickFolder(_official, "选择官服客户端目录（含 NIKKE\\sail_files 的那一层，可留空）");

        _root = PathRow(panel, "工作目录", out var rootBrowse);
        rootBrowse.Click += (_, _) => PickFolder(_root, "选择工作目录（放数据与缓存；配置与日志默认在 %APPDATA%\\Laplacehub）");
        _root.TextChanged += (_, _) =>
        {
            if (_root.IsKeyboardFocusWithin) _rootTouched = true;
        };
        _client.TextChanged += (_, _) => { if (!_rootTouched) SyncSuggestedRoot(); };
        _server.TextChanged += (_, _) => { if (!_rootTouched) SyncSuggestedRoot(); };

        // 初值：命令行/记忆里的候选，或者扫出来的
        if (candidate?.Candidate is { Length: > 0 } cand && Directory.Exists(cand))
        {
            _client.Text = cand;
        }
        _root.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Laplacehub");

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0)
        };
        var cancel = new Button { Content = "退出", Height = 32, Width = 84, Margin = new Thickness(0, 0, 8, 0) };
        cancel.Click += (_, _) => DialogResult = false;
        var ok = new Button { Content = "下一步", Height = 32, Width = 96, IsDefault = true };
        if (Application.Current.TryFindResource("TextFillColorPrimaryBrush") is Brush ofg) ok.Foreground = ofg;
        UiKit.ApplyAccent(ok);
        ok.Click += (_, _) => TryFinish();
        actions.Children.Add(cancel);
        actions.Children.Add(ok);
        panel.Children.Add(actions);

        outer.Children.Add(panel);
        surface.Child = outer;
        Content = surface;

        Loaded += (_, _) =>
        {
            _client.Focus();
            _client.SelectAll();
            _ = ScanAsync();
        };
        Closed += (_, _) => { _closed = true; try { _scanCts.Cancel(); } catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); } };
    }

    static TextBlock Label(string text) => new()
    {
        Text = text,
        FontSize = UiMetrics.F11_5,
        Opacity = 0.85,
        Margin = new Thickness(0, 10, 0, 2)
    };

    TextBox PathRow(Panel panel, string caption, out Button browse)
    {
        var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new TextBlock
        {
            Text = caption,
            FontSize = UiMetrics.F12,
            VerticalAlignment = VerticalAlignment.Center
        });
        var box = new TextBox
        {
            Height = 34,
            FontSize = UiMetrics.F12_5,
            Padding = new Thickness(8, 0, 8, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        box.TextChanged += (_, _) => box.ToolTip = box.Text;
        Grid.SetColumn(box, 1);
        grid.Children.Add(box);
        browse = new Button { Content = "选取…", Height = 34, Width = 76, Margin = new Thickness(8, 0, 0, 0) };
        Grid.SetColumn(browse, 2);
        grid.Children.Add(browse);
        panel.Children.Add(grid);
        return box;
    }

    void PickFolder(TextBox target, string title)
    {
        var dlg = new OpenFolderDialog { Title = title };
        if (!string.IsNullOrWhiteSpace(target.Text) && Directory.Exists(target.Text.Trim()))
            dlg.InitialDirectory = target.Text.Trim();
        if (dlg.ShowDialog() == true) target.Text = dlg.FolderName;
    }

    void SyncSuggestedRoot()
    {
        var suggested = Core.RootResolver.SuggestRoot(Blank(_client.Text), Blank(_server.Text));
        if (!string.Equals(_root.Text.Trim(), suggested, StringComparison.OrdinalIgnoreCase))
            _root.Text = suggested;
    }

    static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    async Task ScanAsync()
    {
        bool timedOut = false;
        List<Core.PathHit> hits;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(_scanCts.Token);
            cts.CancelAfter(TimeSpan.FromSeconds(25));
            hits = await Task.Run(() => Core.PathProbe.Scan(2, 3500, cts.Token), cts.Token);
        }
        catch (OperationCanceledException)
        {
            // 盘大、文件多的机器 12 秒根本扫不完（2026-12-14 反馈「没有正常完成扫描」）：
            // 放宽到 25 秒，超时就明说，不再当成「没扫到」。
            timedOut = true;
            hits = new List<Core.PathHit>();
        }
        catch (Exception)
        {
            hits = new List<Core.PathHit>();
        }

        if (_closed) return;
        try
        {
            _scanList.Children.Clear();
            if (hits.Count == 0)
            {
                _scanState.Text = timedOut
                    ? "扫描超时（磁盘文件较多）——不影响使用，下面手动选取一次即可。"
                    : "没扫到客户端或 EpinelPS（旧包可能装在别的盘或改名了）——下面手动选取一次即可。";
                return;
            }

            _scanState.Text = $"扫到 {hits.Count} 项，点一下即可填入：";
            foreach (var hit in hits.Take(12))
                _scanList.Children.Add(HitButton(hit));

            // 客户端、服务端各自动填一个（用户还没手填的情况下）
            var bestClient = hits.FirstOrDefault(h => h.Kind == Core.PathKind.Client);
            var bestServer = hits.FirstOrDefault(h => h.Kind == Core.PathKind.Server);
            var bestOfficial = hits.FirstOrDefault(h => h.Kind == Core.PathKind.Official);
            if (bestClient is not null && Blank(_client.Text) is null) _client.Text = bestClient.Dir;
            if (bestServer is not null && Blank(_server.Text) is null) _server.Text = bestServer.Dir;
            if (bestOfficial is not null && Blank(_official.Text) is null) _official.Text = bestOfficial.Dir;
            if (bestClient is not null && Blank(_server.Text) is null)
            {
                var near = Core.PathProbe.FindServerNear(bestClient.Dir);
                if (near is not null) _server.Text = near;
            }
        }
        catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }
    }

    Button HitButton(Core.PathHit hit)
    {
        var text = $"{hit.Label} · {hit.Dir}" + (string.IsNullOrWhiteSpace(hit.Detail) ? "" : $"  ({hit.Detail})");
        var b = new Button
        {
            Content = text,
            Height = 28,
            Margin = new Thickness(0, 1, 0, 1),
            Padding = new Thickness(8, 0, 8, 0),
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
            FontSize = UiMetrics.F11_5,
            ToolTip = hit.Dir
        };
        b.Click += (_, _) =>
        {
            if (hit.Kind == Core.PathKind.Server) _server.Text = hit.Dir;
            else if (hit.Kind == Core.PathKind.Official) _official.Text = hit.Dir;
            else
            {
                _client.Text = hit.Dir;
                var near = Core.PathProbe.FindServerNear(hit.Dir);
                if (near is not null) _server.Text = near;
            }
        };
        return b;
    }

    void TryFinish()
    {
        var root = _root.Text.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(root))
        {
            AppServices.Dialog.Info(this, "设置路径", "工作目录不能为空。");
            return;
        }

        try { Directory.CreateDirectory(root); }
        catch (Exception ex)
        {
            AppServices.Dialog.Info(this, "设置路径", "这个目录不能创建，请换一个。\r\n\r\n" + ex.Message);
            return;
        }

        var v = Core.RootResolver.Validate(root);
        if (!v.Ok)
        {
            AppServices.Dialog.Info(this, "设置路径", "这个目录不能写入，请换一个。\r\n\r\n" + v.Error);
            return;
        }

        var client = Blank(_client.Text);
        if (client is not null && !Directory.Exists(client))
        {
            AppServices.Dialog.Info(this, "设置路径", "私服客户端目录不存在：" + client);
            return;
        }

        var server = Blank(_server.Text);
        if (server is not null && Directory.Exists(server) && !Core.PathProbe.IsServerDir(server))
        {
            if (!AppServices.Dialog.Confirm(this, "服务端目录",
                "这个目录里没有 EpinelPS.exe（也没有 gameconfig.json + db.json）。\r\n\r\n仍然使用这个目录吗？")) return;
        }

        try { Core.RootResolver.EnsureDirs(root); }
        catch (Exception ex)
        {
            AppServices.Dialog.Info(this, "设置路径", "创建目录失败，请换一个。\r\n\r\n" + ex.Message);
            return;
        }

        Root = root;
        ClientDir = client ?? "";
        ServerDir = server ?? "";
        OfficialDir = Blank(_official.Text) ?? "";
        DialogResult = true;
    }
}