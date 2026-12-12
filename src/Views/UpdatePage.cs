using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Laplacehub.Core;
using Laplacehub.Services;

namespace Laplacehub.Views;

/// <summary>版更管理：左列表 4 组件 + 右面板（安装位置/状态/进行中/操作/日志）。</summary>
public sealed class UpdatePage : UserControl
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
    SelfUpdateCheckResult? _self;
    VelopackStatus? _velo;
    UpdateCheckResult? _server;
    ProgressBar _progress = null!;
    TextBlock _progressText = null!;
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
        btnAll.Click += async (_, _) => await CheckAllAsync();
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
        Content = root;

        Loaded += async (_, _) =>
        {
            Select(_selected);
            await CheckSelectedAsync();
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
        border.MouseLeftButtonUp += async (_, _) =>
        {
            Select(key);
            await CheckSelectedAsync();
        };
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

    async Task CheckSelectedAsync()
    {
        if (_selected == Comp.Client) await CheckClientAsync(verify: false);
        else if (_selected == Comp.Self) await CheckSelfAsync();
        else if (_selected == Comp.Server) await CheckServerAsync();
    }

    async Task CheckAllAsync()
    {
        await CheckClientAsync(verify: false);
        await CheckSelfAsync();
        await CheckServerAsync();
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

    void RefreshPanel()
    {
        _right.Children.Clear();
        if (_selected == Comp.Client) BuildClient();
        else if (_selected == Comp.Self) BuildSelf();
        else if (_selected == Comp.Server) BuildServer();
    }

    void AddTitle(string title, string chip, Color chipColor)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        row.Children.Add(new TextBlock { Text = title, FontSize = UiMetrics.F18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var chipBorder = new Border
        {
            Margin = new Thickness(10, 0, 0, 0), Padding = new Thickness(8, 2, 8, 2), CornerRadius = new CornerRadius(UiMetrics.R10),
            Background = new SolidColorBrush(Color.FromArgb(0x22, chipColor.R, chipColor.G, chipColor.B)),
            Child = new TextBlock { Text = chip, FontSize = UiMetrics.F11, Foreground = StatusBrush(chipColor) }
        };
        row.Children.Add(chipBorder);
        _right.Children.Add(row);
    }

    void AddLabel(string text)
        => _right.Children.Add(new TextBlock { Text = text, FontSize = UiMetrics.F11, Opacity = 0.78, Margin = new Thickness(0, 8, 0, 4) });

    void AddPath(string path)
    {
        var b = new Border
        {
            Padding = new Thickness(10, 8, 10, 8), CornerRadius = new CornerRadius(UiMetrics.R6),
            Background = (Brush)Application.Current.FindResource("CardBackgroundFillColorDefaultBrush"),
            Child = new TextBlock { Text = path, FontFamily = new FontFamily("Consolas"), FontSize = UiMetrics.F11_5, TextWrapping = TextWrapping.Wrap }
        };
        _right.Children.Add(b);
    }

    void AddKv(params (string Key, string Value)[] pairs)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (k, v) in pairs)
        {
            var item = new StackPanel { Margin = new Thickness(0, 0, 26, 0) };
            item.Children.Add(new TextBlock { Text = k, FontSize = UiMetrics.F10_5, Opacity = 0.78 });
            item.Children.Add(new TextBlock { Text = v, FontSize = UiMetrics.F12, Margin = new Thickness(0, 2, 0, 0) });
            panel.Children.Add(item);
        }
        _right.Children.Add(panel);
    }

    void AddProgress(JobKind kind)
    {
        AddLabel("进行中");
        _progress = new ProgressBar { Height = 4, Minimum = 0, Maximum = 100, Value = 0, Margin = new Thickness(0, 2, 0, 3) };
        _right.Children.Add(_progress);

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _progressText = new TextBlock { Text = "就绪", FontSize = UiMetrics.F10_5, Opacity = 0.8, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(_progressText, 0);
        row.Children.Add(_progressText);

        var cancel = new Wpf.Ui.Controls.Button
        {
            Content = "取消",
            Height = 24,
            Padding = new Thickness(10, 0, 10, 0),
            Margin = new Thickness(8, 0, 0, 0),
            Appearance = Wpf.Ui.Controls.ControlAppearance.Secondary,
            IsEnabled = JobManager.IsRunning(kind)
        };
        cancel.Click += (_, _) => JobManager.Cancel(kind);
        Grid.SetColumn(cancel, 1);
        row.Children.Add(cancel);
        _right.Children.Add(row);

        // 运行状态变化时刷新「取消」按钮可用性（控件生命周期 = 当前面板）
        void Sync() => Post(() => cancel.IsEnabled = JobManager.IsRunning(kind));
        JobManager.Changed += Sync;
        Unloaded += (_, _) => JobManager.Changed -= Sync;
    }

    void AddLogLine(string text)
    {
        _bottomLog = new TextBlock { Text = text, FontFamily = new FontFamily("Consolas"), FontSize = UiMetrics.F11, Opacity = 0.7, Margin = new Thickness(0, 12, 0, 0) };
        _right.Children.Add(_bottomLog);
    }

    void AddButtons(params (string Text, bool Primary, Func<Task> Action)[] buttons)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
        foreach (var (text, primary, action) in buttons)
        {
            var b = new Wpf.Ui.Controls.Button
            {
                Content = text, Height = 34, Padding = new Thickness(16, 0, 16, 0),
                Margin = new Thickness(0, 0, 8, 0),
                Appearance = Wpf.Ui.Controls.ControlAppearance.Secondary
            };

            // 主按钮不再用 WPF-UI 的 Primary：它取系统强调色，本机强调色偏黑，
            // 浅色主题下会是一块黑砖。这里直接钉品牌蓝，与启动页主按钮同色。
            if (primary)
            {
                UiKit.ApplyAccent(b);
                b.BorderThickness = new Thickness(0);
            }

            b.Click += async (_, _) => await action();
            panel.Children.Add(b);
        }
        _right.Children.Add(panel);
    }

    /// <summary>
    /// 界面更新统一走这里。
    /// 下载器的 log/progress 回调是在线程池线程上触发的（内部一路 ConfigureAwait(false)），
    /// 直接改 TextBlock / ProgressBar 就是「调用线程无法访问此对象，因为另一个线程拥有该对象」
    /// —— 2026-12-12 反馈的安装失败就是它，异常还被当成「通道失败」吞掉，看起来像网络问题。
    /// </summary>
    void Post(Action action)
    {
        if (Dispatcher.CheckAccess()) action();
        else Dispatcher.BeginInvoke(action);
    }

    async Task VerifyServerPackageAsync()
    {
        var (ver, account, err) = await ServerPackageManager.VerifyAsync(_cfg, CancellationToken.None);
        AppServices.Dialog.Info(Window.GetWindow(this), "服务端程序", err is null ? $"文件完整，版本 {ver}。\r\n默认账号 {account}" : "校验失败：" + err);
    }

    async Task RunServerPackageAsync(string action)
    {
        if (_serverPkg?.Manifest is null) { await CheckServerAsync(); if (_serverPkg?.Manifest is null) return; }
        var m = _serverPkg!.Manifest!;
        var msg = action == "update" ? $"把服务端程序更新到 {m.Version}？会先备份现有目录，db.json 不覆盖。" : $"安装/重装服务端程序到 {ServerPackageManager.Root(_cfg)}？会先备份现有目录，db.json 不覆盖。";
        if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "服务端程序", msg)) return;

        if (!JobManager.TryStart(JobKind.Server, "安装/重装服务端", out var job))
        {
            AppServices.Log.Info("服务端任务已在运行，忽略本次点击", "job busy");
            return;
        }

        var bar = _progress;
        var txt = _progressText;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var lastProgress = DateTime.Now;
        var lastWarn = DateTime.MinValue;
        var watchdog = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        watchdog.Tick += (_, _) =>
        {
            if ((DateTime.Now - lastProgress).TotalSeconds <= 60) return;
            if ((DateTime.Now - lastWarn).TotalSeconds < 60) return;
            lastWarn = DateTime.Now;
            AppServices.Log.Info("UPD-0000 安装无进展（下载线程还在等网络）", "server install no progress");
        };
        watchdog.Start();
        var progress = new Progress<SelfUpdateProgress>(p => Post(() =>
        {
            lastProgress = DateTime.Now;
            job.Report(p);
            if (bar is not null) bar.Value = Math.Clamp(p.Fraction * 100, 0, 100);
            if (txt is not null)
            {
                var sec = Math.Max(0.1, sw.Elapsed.TotalSeconds);
                var speed = p.Received / 1048576.0 / sec;
                var channel = string.IsNullOrWhiteSpace(_cfg.SelfUpdatePreferredChannel) ? "自动" : _cfg.SelfUpdatePreferredChannel;
                txt.Text = $"已下 {p.Received / 1048576.0:0.0} / {(p.Total <= 0 ? 0 : p.Total / 1048576.0):0.0} MB · {speed:0.0} MB/s · 通道 {channel}";
            }
        }));
        try
        {
            job.SetStep("下载服务端包");
            await ServerPackageManager.InstallAsync(_cfg, m, progress, (level, code, prefix, message) =>
            {
                AppServices.Log.Info($"{code} {message}");
                Post(() =>
                {
                    if (_bottomLog is not null) _bottomLog.Text = $"[{code}] {message}";
                });
            }, job.Token);
            await CheckServerAsync();
            AppServices.Dialog.Info(Window.GetWindow(this), "服务端程序", $"服务端程序已安装 {m.Version}。\r\n默认账号 {m.DefaultAccount}");
        }
        catch (OperationCanceledException)
        {
            AppServices.Log.Warn("服务端安装已取消", "JOB-0100", "server install canceled");
        }
        catch (Exception ex)
        {
            AppServices.Log.Error("服务端程序安装失败：" + ex.Message, "LOG-0200", "server install failed");
            ServerPackageManager.RestoreLatestBackup(_cfg);
            AppServices.Dialog.Error(Window.GetWindow(this), "服务端程序", "安装失败：" + ex.Message + "\r\n\r\n已尝试还原上一次服务端备份；若仍无法启动，可点「导入服务端文件…」。");
        }
        finally
        {
            // 以前这个计时器不停：装完/失败后每 10 秒还往日志里刷「安装无进展」，
            // 反馈里的日志一大半都是它。
            watchdog.Stop();
            job.Dispose();
        }
    }

    void BuildGm()
    {
        AddTitle("GM 模块", "随主程序", Color.FromRgb(138, 143, 152));
        AddLabel("说明");
        _right.Children.Add(new TextBlock { Text = "GM 模块随 Laplacehub 主程序发布，没有独立版本。", FontSize = UiMetrics.F12, Opacity = 0.75 });
        AddLogLine("[UPD-0000] GM 模块随主程序，无需单独更新");
    }

    async Task CheckClientAsync(bool verify)
    {
        if (LauncherState.OfflineMode) { SetItemStatus(Comp.Client, "离线", Color.FromRgb(138, 143, 152)); return; }
        SetItemStatus(Comp.Client, "检查中…", Color.FromRgb(226, 184, 86));
        _client = await ClientManager.CheckAsync(_cfg, verify, CancellationToken.None);
        _patch = _client.Manifest is null ? null : await ClientPatcher.CheckAsync(_cfg, _client.Manifest, CancellationToken.None);
        var color = _client.Status switch
        {
            ClientStatus.InSync => Color.FromRgb(76, 200, 120),
            ClientStatus.UpdateAvailable => Color.FromRgb(226, 184, 86),
            ClientStatus.NeedsRepair => Color.FromRgb(226, 184, 86),
            ClientStatus.ClientNewer => Color.FromRgb(214, 84, 84),
            _ => Color.FromRgb(214, 84, 84)
        };
        SetItemStatus(Comp.Client, _client.Status switch
        {
            ClientStatus.InSync => "已是最新",
            ClientStatus.UpdateAvailable => "需更新",
            ClientStatus.NeedsRepair => "需修复",
            ClientStatus.ClientNewer => "过新",
            ClientStatus.Unknown => "检查失败",
            _ => "未安装"
        }, color);
        SetItemSub(Comp.Client, _client.LocalVersion ?? (_client.Status == ClientStatus.Unknown ? "未知" : "未安装"));
        RefreshPanel();
    }

    void BuildClient()
    {
        var st = _client;
        var chip = st?.Status switch
        {
            ClientStatus.InSync => ("已安装", Color.FromRgb(76, 200, 120)),
            ClientStatus.UpdateAvailable => ("需更新", Color.FromRgb(226, 184, 86)),
            ClientStatus.NeedsRepair => ("需修复", Color.FromRgb(226, 184, 86)),
            ClientStatus.ClientNewer => ("客户端过新", Color.FromRgb(214, 84, 84)),
            ClientStatus.Unknown => ("检查失败", Color.FromRgb(214, 84, 84)),
            _ => ("未安装", Color.FromRgb(214, 84, 84))
        };
        AddTitle("客户端", chip.Item1, chip.Item2);
        AddLabel("安装位置");
        AddPath(ClientManager.Root(_cfg));
        AddLabel("状态");
        AddKv(("当前", st?.LocalVersion ?? "—"),
              ("目标", st?.TargetVersion ?? "—"),
              ("清单", st is null ? "—" : st.Files is null ? "未校验" : $"{st.TotalFiles - st.IssueCount}/{st.TotalFiles}"),
              ("启动器", LauncherVersion()));
        AddProgress(JobKind.Client);
        AddLogLine(st?.Error is { Length: > 0 } err ? "[UPD-5000] " + err
            : st is null ? "[UPD-5000] 等待检查"
            : st.Status == ClientStatus.UpdateAvailable ? "[UPD-5020] 发现新版本，按 delta/base 选择更新"
            : st.Status == ClientStatus.NeedsRepair ? $"[UPD-5020] 校验发现 {st.IssueCount} 个缺/坏文件"
            : st.Status == ClientStatus.ClientNewer ? $"[UPD-5020] 本地 {st.LocalVersion} 比私服新，多半是官服启动器带上来的，回滚才能进"
            : "[UPD-0000] 客户端状态正常");

        if (st is not null)
        {
            var btns = new List<(string, bool, Func<Task>)>();
            if (st.Status == ClientStatus.Unknown)
                btns.Add(("重试检查", true, () => CheckClientAsync(false)));
            else if (st.Status == ClientStatus.NotInstalled)
                btns.Add(("安装客户端 · 约 830 MB", true, () => RunClientAsync("install")));
            else if (st.Status == ClientStatus.UpdateAvailable)
            {
                btns.Add(("更新 · 约 36 MB", true, () => RunClientAsync("update")));
                btns.Add(("校验并修复", false, () => RunClientAsync("verify")));
            }
            else if (st.Status == ClientStatus.NeedsRepair)
            {
                btns.Add(($"修复 · {st.IssueCount} 个文件", true, () => RunClientAsync("repair")));
                btns.Add(("校验并修复", false, () => RunClientAsync("verify")));
            }
            else if (st.Status == ClientStatus.ClientNewer)
                btns.Add(($"回滚到 {st.TargetVersion} · 整包", true, () => RunClientAsync("rollback")));
            else
                btns.Add(("校验并修复", true, () => RunClientAsync("verify")));
            AddButtons(btns.ToArray());
        }

        _right.Children.Add(new Border { Height = 1, Margin = new Thickness(0, 18, 0, 10), Background = (Brush)Application.Current.Resources["GlassBorder"], Opacity = 0.5 });
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(new TextBlock { Text = "客户端补丁", FontSize = UiMetrics.F14, FontWeight = FontWeights.SemiBold });
        var installed = st is { Status: ClientStatus.InSync or ClientStatus.UpdateAvailable or ClientStatus.NeedsRepair or ClientStatus.ClientNewer };
        var status = new TextBlock { Text = installed ? (_patch is null ? "待检查" : "可操作") : "客户端未安装，无法打补丁", FontSize = UiMetrics.F11, Opacity = 0.55, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(status, 1);
        head.Children.Add(status);
        _right.Children.Add(head);

        if (!installed)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            foreach (var text in new[] { "一键打补丁", "还原原文件" })
            {
                panel.Children.Add(new Wpf.Ui.Controls.Button { Content = text, Height = 30, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 8, 0), IsEnabled = false, Opacity = 0.45 });
            }
            _right.Children.Add(panel);
            return;
        }

        if (_patch is null)
        {
            AddLogLine("[UPD-5000] 补丁状态未加载");
        }
        else
        {
            AddPatchLine("证书 CA（游戏 + 启动器）", _patch, _patch.CaApplied ? "已应用" : "未应用", _patch.CaApplied);
            AddPatchLine("启动器 0.0.6.841", _patch, _patch.LauncherApplied ? "已应用" : "未应用", _patch.LauncherApplied);
            var sodium = ClientPatcher.DescribeSodium(_patch.SodiumSize);
            AddPatchLine("sodium 加密库（必需）", _patch, _patch.SodiumApplied ? "已应用" : sodium + " · 未配对", _patch.SodiumApplied);
            if (!_patch.SodiumApplied)
                AddLogLine("[UPD-6003] sodium 未配对：客户端能握手，但登录后第一批加密包会全部 500。点「一键打补丁」即可");
            if (_patch.Error is { Length: > 0 } pe) AddLogLine("[UPD-5000] 补丁包：" + pe);
        }
        AddButtons(("一键打补丁", true, RunPatchAsync), ("还原原文件", false, RestorePatchAsync));
    }
    string LauncherVersion()
    {
        var p = Path.Combine(ClientManager.Root(_cfg), "Launcher", "nikke_launcher.exe");
        try { return FileVersionInfo.GetVersionInfo(p).FileVersion ?? "—"; }
        catch { return "—"; }
    }

    async Task RunClientAsync(string action)
    {
        if (_client?.Manifest is null) return;
        var st = _client;
        if (action == "verify")
        {
            st = await ClientManager.CheckAsync(_cfg, true, CancellationToken.None);
            _client = st;
            if (st.Status == ClientStatus.NeedsRepair && st.IssueCount > 0)
            {
                if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "校验", $"发现 {st.IssueCount} 个缺/坏文件，修复？")) return;
                await RunClientCoreAsync("repair");
            }
            else AppServices.Dialog.Info(Window.GetWindow(this), "校验", "校验通过，没有缺/坏文件。");
            return;
        }
        if (action == "install" || action == "update" || action == "repair" || action == "rollback")
        {
            var msg = action switch
            {
                "install" => "安装私服客户端到 " + ClientManager.Root(_cfg) + "？",
                "update" => "更新客户端到 " + st.TargetVersion + "？",
                "rollback" => $"把客户端回滚到 {st.TargetVersion}？本地被官服更新过的文件会被覆盖。",
                _ => $"修复 {st.IssueCount} 个文件？"
            };
            if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "私服客户端", msg)) return;
            await RunClientCoreAsync(action);
        }
    }

    async Task RunClientCoreAsync(string action)
    {
        _client ??= await ClientManager.CheckAsync(_cfg, false, CancellationToken.None);
        if (_client?.Manifest is null) return;

        if (!JobManager.TryStart(JobKind.Client, "客户端 " + action, out var job))
        {
            AppServices.Log.Info("客户端任务已在运行，忽略本次点击", "job busy");
            return;
        }

        var bar = _progress;
        var txt = _progressText;
        var progress = new Progress<SelfUpdateProgress>(p => Post(() =>
        {
            job.Report(p);
            if (bar is not null) bar.Value = Math.Clamp(p.Fraction * 100, 0, 100);
            if (txt is not null)
                txt.Text = $"{p.Received / 1048576.0:0.0} / {(p.Total <= 0 ? 0 : p.Total / 1048576.0):0.0} MB";
        }));
        Action<LauncherLogLevel, string, string, string> log = (level, code, prefix, message) =>
        {
            AppServices.Log.Info($"{code} {message}");
            Post(() =>
            {
                if (_bottomLog is not null) _bottomLog.Text = $"[{code}] {message}";
            });
        };
        try
        {
            job.SetStep(action == "install" ? "下载并解压客户端" : action == "update" ? "更新客户端" : action == "rollback" ? "回滚客户端" : "修复客户端");
            if (action == "install" || action == "rollback") await ClientManager.InstallAsync(_cfg, _client.Manifest, progress, log, job.Token);
            else if (action == "update") await ClientManager.UpdateAsync(_cfg, _client, progress, log, job.Token);
            else await ClientManager.RepairAsync(_cfg, _client, progress, log, job.Token);
            await CheckClientAsync(true);
        }
        catch (OperationCanceledException)
        {
            AppServices.Log.Warn("客户端操作已取消", "JOB-0100", "client job canceled");
        }
        catch (Exception ex)
        {
            AppServices.Log.Error("客户端操作失败：" + ex.Message);
            Post(() =>
            {
                if (_bottomLog is not null) _bottomLog.Text = "[UPD-5000] " + ex.Message;
            });
        }
        finally
        {
            job.Dispose();
        }
    }

    async Task CheckSelfAsync()
    {
        if (LauncherState.OfflineMode) { SetItemStatus(Comp.Self, "离线", Color.FromRgb(138, 143, 152)); return; }
        SetItemStatus(Comp.Self, "检查中…", Color.FromRgb(226, 184, 86));

        // B11-P3：安装版走 Velopack，便携/单文件继续走旧自更新
        if (VelopackUpdateService.IsInstalled())
        {
            _velo = await VelopackUpdateService.CheckAsync();
            if (_velo.Error is { } verr)
            {
                SetItemStatus(Comp.Self, "检查失败", Color.FromRgb(214, 84, 84));
                AppServices.Log.Warn("Velopack 检查失败：" + verr);
            }
            else
            {
                SetItemStatus(Comp.Self, _velo.HasUpdate ? "有新版本" : "已是最新",
                    _velo.HasUpdate ? Color.FromRgb(226, 184, 86) : Color.FromRgb(76, 200, 120));
                SetItemSub(Comp.Self, _velo.Current ?? SelfUpdateChecker.CurrentVersion);
            }
            RefreshPanel();
            return;
        }

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            _self = await SelfUpdateChecker.CheckAsync(SelfUpdateChecker.DefaultManifestUrl, SelfUpdateChecker.CurrentVersion, cts.Token);
            SetItemStatus(Comp.Self, _self.HasUpdate ? "有新版本" : "已是最新",
                _self.HasUpdate ? Color.FromRgb(226, 184, 86) : Color.FromRgb(76, 200, 120));
            SetItemSub(Comp.Self, SelfUpdateChecker.CurrentVersion);
        }
        catch (Exception ex)
        {
            if (ex.Message.Contains("404", StringComparison.Ordinal))
            {
                SetItemStatus(Comp.Self, "尚未发布新版本", Color.FromRgb(138, 143, 152));
                AppServices.Log.Info("尚无已发布版本", "no published manager release");
            }
            else
            {
                SetItemStatus(Comp.Self, "检查失败", Color.FromRgb(214, 84, 84));
                var local = SelfUpdateChecker.LoadLocalManifest();
                AppServices.Log.Warn("工作台检查失败：" + ex.Message +
                    (local is null ? "（包里也没有 manifest.json）" : $"（包内清单 v{local.Version}）"));
            }
        }
        RefreshPanel();
    }

    void BuildSelf()
    {
        if (VelopackUpdateService.IsInstalled())
        {
            BuildSelfVelopack();
            return;
        }

        var chip = _self is null ? ("未检查", Color.FromRgb(138, 143, 152))
            : _self.HasUpdate ? ("有新版本", Color.FromRgb(226, 184, 86))
            : ("已是最新", Color.FromRgb(76, 200, 120));
        AddTitle("Laplacehub", chip.Item1, chip.Item2);
        AddLabel("安装位置");
        AddPath(AppContext.BaseDirectory);
        AddLabel("状态");
        var localManifest = SelfUpdateChecker.LoadLocalManifest();
        var verify = SelfUpdateChecker.VerifyPackage();
        AddKv(("当前", SelfUpdateChecker.CurrentVersion),
              ("目标", _self?.LatestVersion ?? "—"),
              ("包内清单", localManifest is null ? "无" : "v" + localManifest.Version),
              ("自检", verify.Ok ? "通过" : "异常"));
        AddProgress(JobKind.Self);
        AddLogLine(_self is null ? "[UPD-7001] 等待检查" : $"[UPD-0000] 工作台当前 {_self.CurrentVersion}，最新 {_self.LatestVersion}");
        AddLogLine(verify.Ok ? "[UPD-0000] " + verify.Message : "[UPD-0004] " + verify.Message);
        if (_self?.HasUpdate == true)
            AddButtons(("立即更新", true, RunSelfUpdateAsync), ("校验并修复", false, () => RunSelfRollbackAsync()));
        else
            AddButtons(("重新检查", true, CheckSelfAsync), ("回滚上一版本", false, () => RunSelfRollbackAsync()));
    }

    /// <summary>B11-P3：安装版（Velopack）的状态卡。</summary>
    void BuildSelfVelopack()
    {
        var s = _velo;
        var chip = s is null ? ("未检查", Color.FromRgb(138, 143, 152))
            : s.HasUpdate ? ("有新版本", Color.FromRgb(226, 184, 86))
            : s.Error is not null ? ("检查失败", Color.FromRgb(214, 84, 84))
            : ("已是最新", Color.FromRgb(76, 200, 120));

        AddTitle("Laplacehub", chip.Item1, chip.Item2);
        AddLabel("安装位置");
        AddPath(AppContext.BaseDirectory);
        AddLabel("状态");
        AddKv(("安装方式", "Velopack（安装版）"),
              ("当前", s?.Current ?? SelfUpdateChecker.CurrentVersion),
              ("目标", s?.Latest ?? "—"),
              ("更新源", VelopackUpdateService.Repo));
        AddProgress(JobKind.Self);
        AddLogLine(s?.Error is { } err ? "[UPD-7002] " + err
            : s is null ? "[UPD-7001] 等待检查"
            : $"[UPD-0000] 安装版 {s.Current}，最新 {s.Latest}");
        if (s?.HasUpdate == true)
            AddButtons(("安装更新", true, RunVelopackUpdateAsync), ("重新检查", false, CheckSelfAsync));
        else
            AddButtons(("重新检查", true, CheckSelfAsync));
    }

    /// <summary>B11-P3：下载并应用 Velopack 更新，完成后自动重启。</summary>
    async Task RunVelopackUpdateAsync()
    {
        if (_velo?.HasUpdate != true || LauncherState.OfflineMode) return;
        if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "Laplacehub", $"安装更新到 v{_velo.Latest}？下载完成后会自动重启。")) return;

        if (!JobManager.TryStart(JobKind.Self, "Velopack 更新", out var job))
        {
            AppServices.Log.Info("更新已在运行", "job busy");
            return;
        }

        var bar = _progress;
        var txt = _progressText;
        try
        {
            job.SetStep("下载更新包");
            await VelopackUpdateService.DownloadAsync(p => Post(() =>
            {
                job.Report(p);
                if (bar is not null) bar.Value = p;
                if (txt is not null) txt.Text = $"下载更新 {p}%";
            }), job.Token);

            AppServices.Log.Success("Velopack 更新已下载，准备重启", "velopack update downloaded");
            VelopackUpdateService.ApplyAndRestart();
        }
        catch (OperationCanceledException)
        {
            AppServices.Log.Warn("Velopack 更新已取消", "JOB-0100", "velopack canceled");
        }
        catch (Exception ex)
        {
            AppServices.Log.Error("Velopack 更新失败：" + ex.Message);
            AppServices.Dialog.Error(Window.GetWindow(this), "更新失败", ex.Message);
        }
        finally
        {
            job.Dispose();
        }
    }
    async Task RunSelfUpdateAsync()
    {
        if (_self is null || !_self.HasUpdate || LauncherState.OfflineMode) return;
        if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "Laplacehub", $"更新到 v{_self.LatestVersion}？")) return;

        if (!JobManager.TryStart(JobKind.Self, "工作台自更新", out var job))
        {
            AppServices.Log.Info("工作台更新已在运行", "job busy");
            return;
        }

        var bar = _progress;
        var txt = _progressText;
        var progress = new Progress<SelfUpdateProgress>(p => Post(() =>
        {
            job.Report(p);
            if (bar is not null) bar.Value = Math.Clamp(p.Fraction * 100, 0, 100);
            if (txt is not null) txt.Text = $"{p.Received / 1048576.0:0.0} / {(p.Total <= 0 ? 0 : p.Total / 1048576.0):0.0} MB";
        }));
        try
        {
            job.SetStep("下载更新包");
            var zip = await SelfUpdateDownloader.DownloadAsync(_self.Asset, _self.LatestVersion, progress,
                (level, code, prefix, message) => AppServices.Log.Info($"{code} {message}"), job.Token);
            var updater = SelfUpdateLauncher.PrepareUpdater();
            SelfUpdateLauncher.StartApplyUpdate(updater, zip, AppContext.BaseDirectory, Environment.ProcessId, _self.CurrentVersion);
            Application.Current.Shutdown();
        }
        catch (OperationCanceledException)
        {
            AppServices.Log.Warn("工作台更新已取消", "JOB-0100", "self update canceled");
        }
        catch (Exception ex)
        {
            AppServices.Log.Error("自更新失败：" + ex.Message);
            AppServices.Dialog.Error(Window.GetWindow(this), "更新失败", "UPD-7000\r\n" + ex.Message);
        }
        finally
        {
            job.Dispose();
        }
    }

    async Task RunSelfRollbackAsync()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "backup");
        if (!Directory.Exists(dir)) { AppServices.Dialog.Info(Window.GetWindow(this), "回滚", "没有可用备份。"); return; }
        var pick = Directory.GetDirectories(dir).Where(d => File.Exists(Path.Combine(d, "Laplacehub.exe"))).OrderByDescending(d => d).FirstOrDefault();
        if (pick is null) { AppServices.Dialog.Info(Window.GetWindow(this), "回滚", "backup 里没有带 Laplacehub.exe 的备份。"); return; }
        var target = Path.GetFileName(pick).Split('-')[0];
        if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "回滚", $"回滚到 v{target}？", danger: true)) return;
        var updater = SelfUpdateLauncher.PrepareUpdater();
        SelfUpdateLauncher.StartRollback(updater, pick, AppContext.BaseDirectory, Environment.ProcessId, target);
        Application.Current.Shutdown();
    }

    async Task CheckServerAsync()
    {
        if (LauncherState.OfflineMode) { SetItemStatus(Comp.Server, "离线", Color.FromRgb(138, 143, 152)); return; }
        SetItemStatus(Comp.Server, "检查中…", Color.FromRgb(226, 184, 86));
        _serverPkg = await ServerPackageManager.CheckAsync(_cfg, CancellationToken.None);
        SetItemStatus(Comp.Server, _serverPkg.Status switch
        {
            ServerPackageStatus.Installed => "已安装",
            ServerPackageStatus.UpdateAvailable => "可更新",
            ServerPackageStatus.Unknown => "检查失败",
            _ => "未安装"
        }, _serverPkg.Status switch
        {
            ServerPackageStatus.Installed => Color.FromRgb(76, 200, 120),
            ServerPackageStatus.Unknown => Color.FromRgb(214, 84, 84),
            _ => Color.FromRgb(226, 184, 86)
        });
        SetItemSub(Comp.Server, _serverPkg.LocalVersion ?? _serverPkg.TargetVersion);

        if (_serverPkg.Status == ServerPackageStatus.Unknown)
        {
            AppServices.Log.Warn("服务端包检查失败：" + _serverPkg.Error, "UPD-5011", "server package check failed");
            RefreshPanel();
            return;
        }

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            _server = null;
            for (var attempt = 0; attempt < 2 && _server is null; attempt++)
            {
                try { _server = await UpdateChecker.CheckAsync(_cfg, cts.Token); }
                catch when (attempt == 0) { await Task.Delay(2000); }
            }
            if (_server is null) throw new TimeoutException("25 秒未返回");
            SetItemStatus(Comp.Server, _server.HasUpdate ? "可更新" : "已是最新",
                _server.HasUpdate ? Color.FromRgb(226, 184, 86) : Color.FromRgb(76, 200, 120));
            SetItemSub(Comp.Server, _server?.CurrentVersion ?? VersionService.ReadServer(_cfg).Version ?? "—");
        }
        catch (Exception ex)
        {
            SetItemStatus(Comp.Server, "检查失败", Color.FromRgb(214, 84, 84));
            AppServices.Log.Info("上游版本读取超时（可点检查重试）：" + ex.Message, "UPD-0001");
        }
        RefreshPanel();
    }

    void BuildServer()
    {
        var pkg = _serverPkg;
        var exe = _cfg.ServerExePath;
        var installed = exe is not null && File.Exists(exe);
        var managed = pkg?.Managed == true;
        var versioned = VersionService.ReadServer(_cfg);

        // 只在「确实装过、且包信息读到了」时自动接管；检查失败时不要写一个 "?" 进去
        if (installed && !managed && pkg is { Status: not ServerPackageStatus.Unknown })
        {
            try
            {
                ServerPackageManager.MarkManaged(_cfg, pkg.LocalVersion ?? versioned.Version ?? "?", pkg.Manifest?.DefaultAccount ?? "");
                AppServices.Log.Info("已自动接管现有服务端", "UPD-0000");
                managed = true;
            }
            catch (Exception ex) { LogService.Current?.Warn("自动接管服务端失败：" + ex.Message); }
        }
        var installState = !installed ? "未安装" : managed ? "由工作台安装（已自动接管）" : "外部安装（可接管）";
        AddTitle("EpinelPS 服务端", installState,
            !installed ? Color.FromRgb(214, 84, 84) : managed ? Color.FromRgb(76, 200, 120) : Color.FromRgb(226, 184, 86));
        AddLabel("安装位置");
        AddPath(_cfg.ServerDir ?? "未配置");
        AddLabel("安装状态");
        AddKv(("安装", installState),
              ("本机", _server?.CurrentVersion ?? pkg?.LocalVersion ?? versioned.Version ?? "—"),
              ("上游", _server?.UpstreamVersion ?? pkg?.TargetVersion ?? "—"));
        var (patchText, patchDir) = LocalPatchSet();
        AddLabel("版本");
        AddKv(("补丁集", patchText));
        AddProgress(JobKind.Server);
        AddLogLine(pkg?.Status == ServerPackageStatus.Unknown ? "[UPD-5011] " + (pkg.Error ?? "服务端包检查失败")
            : !installed ? "[UPD-5010] 未安装服务端程序"
            : managed ? $"[UPD-0000] 由工作台安装 {pkg?.LocalVersion ?? versioned.Version ?? "?"}"
            : "[UPD-5010] 检测到外部安装，可接管");
        if (pkg?.Manifest is { } m && !string.IsNullOrWhiteSpace(m.DefaultAccount))
            _right.Children.Add(new TextBlock { Text = $"默认账号 {m.DefaultAccount} / 密码 {m.DefaultPassword}", FontSize = UiMetrics.F11, Opacity = 0.6, Margin = new Thickness(0, 8, 0, 0) });

        var btns = new List<(string, bool, Func<Task>)>();
        if (!installed)
            btns.Add(("安装服务端 · 约 216 MB", true, () => RunServerPackageAsync("install")));
        else if (!managed)
        {
            btns.Add(("重新安装", true, () => RunServerPackageAsync("install")));
        }
        else
        {
            btns.Add(("校验文件", false, VerifyServerPackageAsync));
            btns.Add(("重新安装", true, () => RunServerPackageAsync("install")));
        }
        btns.Add(("检查更新", false, async () => await CheckServerAsync()));
        btns.Add(("开始更新", false, RunServerUpdateAsync));
        btns.Add(("导入服务端文件…", false, ImportServerFilesAsync));
        btns.Add(("清理静态缓存", false, ClearServerCacheAsync));
        btns.Add(("恢复缓存备份", false, RestoreServerCacheAsync));
        AddButtons(btns.ToArray());
        if (installed && !managed)
            _right.Children.Add(new TextBlock { Text = "只写一个标记文件，不下载、不改动现有服务端文件。", FontSize = UiMetrics.F11, Opacity = 0.55, Margin = new Thickness(0, 6, 0, 0) });
    }

    /// <summary>把最近一次 cache.bak-* 恢复回 cache。</summary>
    async Task RestoreServerCacheAsync()
    {
        if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "恢复缓存备份",
            "将停止服务端，并把最近一次 cache.bak-* 恢复为 cache。继续？", danger: true)) return;

        await Task.Run(() =>
        {
            var stopped = ServerProcess.Stop(_cfg.ServerDir);
            var restored = ServerCache.RestoreLatest(_cfg);
            if (restored is null)
                AppServices.Toast.Show("没有缓存备份", "找不到 cache.bak-*；只能联网重新下载");
            else
                AppServices.Toast.Show("缓存已恢复", $"已从 {Path.GetFileName(restored)} 恢复（停止服务端 {stopped} 个进程）");
        });

        await CheckServerAsync();
        RefreshPanel();
    }

    /// <summary>停服务端 → 备份 cache（静态数据）→ 下次启动由 EpinelPS 重新下载。</summary>
    async Task ClearServerCacheAsync()
    {
        var dir = ServerCache.CacheDir(_cfg);
        var (files, bytes) = ServerCache.Measure(_cfg);
        if (files == 0)
        {
            AppServices.Dialog.Info(Window.GetWindow(this), "清理静态缓存", "当前没有静态数据缓存，不需要清理。");
            return;
        }

        if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "清理静态缓存",
            $"将先停止服务端，把缓存改名备份（不删除）：\r\n{dir}\r\n\r\n共 {files} 个文件 / {bytes / 1048576.0:0.0} MB。\r\n下次「玩私服」会重新下载；失败可点「恢复缓存备份」。继续？",
            danger: true)) return;

        await Task.Run(() =>
        {
            var stopped = ServerProcess.Stop(_cfg.ServerDir);
            var (n, b, bak) = ServerCache.BackupAndClear(_cfg);
            AppServices.Log.Info($"已备份并清理服务端静态缓存：{n} 个文件 / {b / 1048576.0:0.0} MB（停止服务端 {stopped} 个进程，备份 {bak ?? "无"}）", "server cache cleared");
            AppServices.Toast.Show("静态缓存已备份并清理", $"{n} 个文件 / {b / 1048576.0:0.0} MB；点「玩私服」会重新下载，失败可用「恢复缓存备份」");
        });

        await CheckServerAsync();
        RefreshPanel();
    }
    /// <summary>B16：从旧安装/压缩包来源挑选必需文件，复制进服务端目录并校验。</summary>
    async Task ImportServerFilesAsync()
    {
        var dir = _cfg.ServerDir;
        if (string.IsNullOrWhiteSpace(dir)) { AppServices.Dialog.Info(Window.GetWindow(this), "导入服务端文件", "先在设置里指定工作目录"); return; }

        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择服务端必需文件（可多选）",
            Multiselect = true,
            Filter = "服务端文件|EpinelPS.exe;gamecommon.json;appsettings.json;appsettings.Development.json;log4net.config;sodium.dll|所有文件|*.*"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            Directory.CreateDirectory(dir);
            var copied = new List<string>();
            foreach (var src in dlg.FileNames)
            {
                var name = Path.GetFileName(src);
                if (name.Equals("gamecommon.json", StringComparison.OrdinalIgnoreCase))
                {
                    var err = ServerPreflight.ValidateGameCommon(src);
                    if (err is not null)
                    {
                        AppServices.Dialog.Error(Window.GetWindow(this), "导入服务端文件", "gamecommon.json 不可用：" + err);
                        return;
                    }
                }
                File.Copy(src, Path.Combine(dir, name), overwrite: true);
                copied.Add(name);
            }

            AppServices.Log.Info("已导入服务端文件：" + string.Join("、", copied), "server files imported");
            AppServices.Toast.Show("已导入服务端文件", string.Join("、", copied));
            await CheckServerAsync();
            RefreshPanel();
        }
        catch (Exception ex)
        {
            AppServices.Log.Error("导入服务端文件失败：" + ex.Message);
            AppServices.Dialog.Error(Window.GetWindow(this), "导入服务端文件", ex.Message);
        }
    }
    async Task MarkServerManagedAsync()
    {
        var pkg = _serverPkg;
        if (pkg?.Manifest is null) return;
        ServerPackageManager.MarkManaged(_cfg, pkg.LocalVersion ?? pkg.TargetVersion, pkg.Manifest.DefaultAccount);
        AppServices.Dialog.Info(Window.GetWindow(this), "服务端", "已标记为工作台管理，没有下载任何文件。");
        await CheckServerAsync();
    }
    async Task RunServerUpdateAsync()
    {
        if (LauncherState.OfflineMode)
        {
            AppServices.Dialog.Info(Window.GetWindow(this), "EpinelPS", "离线模式已开启，跳过更新。");
            return;
        }
        if (_server is null) await CheckServerAsync();
        if (_server is null) return;
        if (!_server.HasUpdate)
        {
            AppServices.Dialog.Info(Window.GetWindow(this), "EpinelPS", "当前已是最新，无需更新。");
            return;
        }

        var dry = _cfg.UpdateDryRun;
        var msg = dry
            ? $"演练模式：只跑七步流程、不写盘。\n\n上游 {_server.UpstreamVersion}，当前 {_server.CurrentVersion ?? "?"}。继续？"
            : $"将把服务端更新到 {_server.UpstreamVersion}（会先备份现有部署）。继续？";
        if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "EpinelPS 更新", msg, danger: true)) return;

        var pipeline = new UpdatePipeline(_cfg, _server, dry,
            entry => AppServices.Log.Info($"{entry.Code} {entry.Message}"),
            p => Dispatcher.BeginInvoke(() =>
            {
                if (_progress is not null) _progress.Value = Math.Clamp(p.OverallPercent, 0, 100);
                if (_progressText is not null) _progressText.Text = p.Detail;
            }));
        try
        {
            var result = await pipeline.RunAsync(CancellationToken.None);
            AppServices.Log.Success($"服务端更新：{result.Outcome}");
            AppServices.Dialog.Info(Window.GetWindow(this), "EpinelPS", $"更新结束：{result.Outcome}");
            await CheckServerAsync();
        }
        catch (Exception ex)
        {
            AppServices.Log.Error("服务端更新失败：" + ex.Message);
            AppServices.Dialog.Error(Window.GetWindow(this), "更新失败", "UPD-3001\r\n" + ex.Message);
        }
    }
    void AddPatchLine(string label, ClientPatchStatus? patch, string status, bool? ok = null)
    {
        var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new TextBlock { Text = label, FontSize = UiMetrics.F12, VerticalAlignment = VerticalAlignment.Center };
        var color = ok == true ? Color.FromRgb(76, 200, 120) : ok == false ? Color.FromRgb(226, 184, 86) : Color.FromRgb(138, 143, 152);
        var icon = new TextBlock { Text = ok == true ? "✔ " : ok == false ? "○ " : "○ ", Foreground = StatusBrush(color), FontSize = UiMetrics.F12, VerticalAlignment = VerticalAlignment.Center };
        var text = new StackPanel { Orientation = Orientation.Horizontal };
        text.Children.Add(icon);
        text.Children.Add(left);
        row.Children.Add(text);
        var right = new TextBlock { Text = status, FontSize = UiMetrics.F11, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(right, 1);
        row.Children.Add(right);
        _right.Children.Add(row);
    }

    async Task RefreshPatchAsync()
    {
        if (_client?.Manifest is null) return;
        _patch = await ClientPatcher.CheckAsync(_cfg, _client.Manifest, CancellationToken.None);
        RefreshPanel();
    }

    async Task RunPatchAsync()
    {
        if (_client?.Manifest is null) return;
        if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "补丁", "对当前客户端应用证书 CA 与 841 启动器补丁？")) return;
        try
        {
            var before = _patch;
            await ClientManager.ApplyPatchesOnlyAsync(_cfg, _client.Manifest, (level, code, prefix, message) => AppServices.Log.Info($"{code} {message}"), CancellationToken.None);
            _patch = await ClientPatcher.CheckAsync(_cfg, _client.Manifest, CancellationToken.None);
            int n = 0; if (before?.CaApplied != true && _patch.CaApplied) n++; if (before?.LauncherApplied != true && _patch.LauncherApplied) n++;
            AppServices.Dialog.Info(Window.GetWindow(this), "补丁", $"已应用 {n} 项补丁。");
            RefreshPanel();
        }
        catch (Exception ex)
        {
            AppServices.Dialog.Error(Window.GetWindow(this), "补丁", "打补丁失败：" + ex.Message);
        }
    }

    async Task RestorePatchAsync()
    {
        if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "还原原文件", "把启动器和两个 pem 的最新 .bak-* 还原回去？", danger: true)) return;
        try
        {
            var n = await ClientManager.RestorePatchesAsync(_cfg);
            AppServices.Dialog.Info(Window.GetWindow(this), "还原原文件", $"已还原 {n} 个文件。");
            await RefreshPatchAsync();
        }
        catch (Exception ex)
        {
            AppServices.Dialog.Error(Window.GetWindow(this), "还原原文件", "还原失败：" + ex.Message);
        }
    }

    (string Text, string Dir) LocalPatchSet()
    {
        var candidates = new List<string>();
        if (_cfg.PrivateRoot is not null) candidates.Add(Path.Combine(_cfg.PrivateRoot, "双服切换", "补丁"));
        if (_cfg.ServerDir is not null) candidates.Add(Path.Combine(_cfg.ServerDir, "..", "双服切换", "补丁"));
        var dir = candidates.FirstOrDefault(Directory.Exists) ?? (candidates.Count > 0 ? candidates[0] : "");
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return ("未找到", dir);
        var patches = Directory.GetFiles(dir, "*.patch").OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        if (patches.Count == 0) return ("0 个", dir);
        var last = Path.GetFileName(patches[^1]);
        return ($"01~{patches.Count:00} · {patches.Count} 个（最后：{last}）", dir);
    }

    void OpenLog()
    {
        var dir = Path.Combine(ConfigStore.DataDir, "logs");
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
    }
}