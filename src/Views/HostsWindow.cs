using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Laplacehub.Core;
using Laplacehub.Services;

namespace Laplacehub.Views;

/// <summary>
/// Hosts 文件管理：看、改、备份。风格与其他页面一致（深色卡 + 圆角 + 蓝色主按钮）。
///
/// 只写 hosts 文件本身，改完自动 <c>ipconfig /flushdns</c>；保存前一定先备份到
/// <c>data\backup\hosts_*.bak</c>。私服/官服区块的标记段仍由 <see cref="HostsManager"/> 维护，
/// 这里改的是整份文本，所以界面上会提示「手改区块会导致一键切换认不出来」。
/// </summary>
public sealed class HostsWindow : Window
{
    readonly TextBox _editor = new();
    readonly TextBox _plan = new();
    readonly ProgressBar _bar = new() { Height = 4, Minimum = 0, Maximum = 100, Visibility = Visibility.Collapsed };
    readonly Button _planButton, _apply, _save, _restore, _refresh;
    readonly ComboBox _backups = new() { Width = 305, Height = 30 };
    CancellationTokenSource? _scan;
    List<string>? _original, _preview;
    Uri? _proxy;
    bool Dirty => _original != null && _editor.Text != string.Join(Environment.NewLine, _original);
    readonly TextBlock _state = new() { FontSize = UiMetrics.F11_5, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _path = new() { FontSize = UiMetrics.F11, Opacity = 0.78, TextTrimming = TextTrimming.CharacterEllipsis };

    public HostsWindow()
    {
        Title = "Hosts 文件管理";
        Width = 1040;
        MinWidth = 920;
        MinHeight = 580;
        Height = 700;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        ShowInTaskbar = false;

        var card = new Border
        {
            CornerRadius = new CornerRadius(UiMetrics.R12),
            BorderThickness = new Thickness(1)
        };
        card.SetResourceReference(Border.BackgroundProperty, "DialogBg");
        card.SetResourceReference(Border.BorderBrushProperty, "CardBorder");

        var root = new Grid { Margin = new Thickness(20, 14, 20, 16) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // ── 标题 + 工具条 ──
        var head = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titles = new StackPanel();
        titles.Children.Add(new TextBlock
        {
            Text = "Hosts 文件管理",
            FontSize = UiMetrics.F16,
            FontWeight = FontWeights.SemiBold
        });
        ((TextBlock)titles.Children[0]).SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        titles.Children.Add(new TextBlock
        {
            Text = "只改本机 hosts；保存前自动备份，保存后自动刷新 DNS。",
            FontSize = UiMetrics.F11_5,
            Margin = new Thickness(0, 3, 0, 0)
        });
        ((TextBlock)titles.Children[1]).SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        head.Children.Add(titles);

        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        tools.Children.Add(Button("备份", false, BackupNow));
        _refresh = Button("重新载入", false, () => { if (CanDiscard()) Reload(); });
        tools.Children.Add(_refresh);
        tools.Children.Add(Button("打开所在目录", false, OpenFolder));
        _save = Button("保存并刷新 DNS", true, SaveAll);
        tools.Children.Add(_save);
        var close = Button("关闭", false, Close);
        tools.Children.Add(close);
        Grid.SetColumn(tools, 1);
        head.Children.Add(tools);
        root.Children.Add(head);

        // ── 状态行 ──
        var status = new Border
        {
            CornerRadius = new CornerRadius(UiMetrics.R8),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 0, 10)
        };
        status.SetResourceReference(Border.BackgroundProperty, "CardBg");
        status.SetResourceReference(Border.BorderBrushProperty, "CardBorder");
        var statusGrid = new Grid();
        statusGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        statusGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _path.Text = HostsManager.HostsPath;
        _path.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        _state.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        statusGrid.Children.Add(_path);
        Grid.SetColumn(_state, 1);
        statusGrid.Children.Add(_state);
        var actions = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        _planButton = Button("测速选优", false, () => _ = RunPlanAsync());
        _apply = Button("应用推荐", true, ApplyPlan);
        _apply.IsEnabled = false;
        var scans = new StackPanel { Orientation = Orientation.Horizontal, Children = { _planButton, _apply } };
        DockPanel.SetDock(scans, Dock.Right);
        actions.Children.Add(scans);
        _restore = Button("预览备份", false, PreviewBackup);
        actions.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { _backups, _restore } });
        status.Child = new StackPanel { Children = { statusGrid, actions } };
        _state.MaxWidth = 540;
        _state.TextWrapping = TextWrapping.Wrap;
        _editor.TextChanged += (_, _) => _apply.IsEnabled = !Dirty && _preview != null;
        Closing += (_, e) => { e.Cancel = !CanDiscard(); if (!e.Cancel) _scan?.Cancel(); };
        Grid.SetRow(status, 1);
        root.Children.Add(status);

        // ── 编辑器 ──
        _editor.FontFamily = new FontFamily("Consolas");
        _editor.FontSize = UiMetrics.F12_5;
        _editor.AcceptsReturn = true;
        _editor.AcceptsTab = true;
        _editor.TextWrapping = TextWrapping.NoWrap;
        _editor.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _editor.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        // 编辑器底/字/边跟主题：浅色下深色文本框会跟整窗割裂
        _editor.Background = ThemeService.IsDark
            ? new SolidColorBrush(Color.FromRgb(18, 21, 26))
            : Brushes.White;
        _editor.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
        _editor.SetResourceReference(Control.BorderBrushProperty, "CardBorder");
        _editor.BorderThickness = new Thickness(1);
        _editor.Padding = new Thickness(10, 8, 10, 8);
        var editorBox = new Border { CornerRadius = new CornerRadius(UiMetrics.R8), Child = _editor, ClipToBounds = true };
        Grid.SetRow(editorBox, 2);
        root.Children.Add(editorBox);

        // ── 选优结果（点「测速选优」才出现）──
        // 用只读文本框而不是表格：能选中复制，出了问题用户可以直接贴给客服/贴到反馈里。
        _plan.FontFamily = new FontFamily("Consolas");
        _plan.FontSize = UiMetrics.F11_5;
        _plan.IsReadOnly = true;
        _plan.TextWrapping = TextWrapping.NoWrap;
        _plan.MaxHeight = 210;
        _plan.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _plan.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        _plan.Background = ThemeService.IsDark ? new SolidColorBrush(Color.FromRgb(18, 21, 26)) : Brushes.White;
        _plan.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
        _plan.SetResourceReference(Control.BorderBrushProperty, "CardBorder");
        _plan.BorderThickness = new Thickness(1);
        _plan.Padding = new Thickness(8, 6, 8, 6);
        _plan.Margin = new Thickness(0, 10, 0, 0);
        _plan.Visibility = Visibility.Collapsed;
        // 进度条贴在结果框上方：测速时按「已完成域名数」推进，完成一条亮一格
        _bar.SetResourceReference(Control.ForegroundProperty, "AccentBrush");
        _bar.SetResourceReference(Control.BackgroundProperty, "GlassStrong");
        _bar.Margin = new Thickness(0, 10, 0, 6);
        var planStack = new StackPanel { Children = { _bar, _plan } };
        var planBox = new Border { CornerRadius = new CornerRadius(UiMetrics.R8), Child = planStack, ClipToBounds = true };
        Grid.SetRow(planBox, 3);
        root.Children.Add(planBox);

        // ── 底部提示 ──
        var hint = new TextBlock
        {
            Text = "测速不会修改 Hosts。私服只推荐资源 CDN，官服保留第三方入口。切换服务器请用「玩私服 / 玩官服」。备份预览需保存后才生效。",
            FontSize = UiMetrics.F11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0)
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiaryBrush");
        Grid.SetRow(hint, 4);
        root.Children.Add(hint);

        card.Child = root;
        Content = card;

        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        Loaded += async (_, _) =>
        {
            Reload();

            // 验收：LH_HOST_PLAN_AUTO=1 时先跑一次选优，好让截图里带上结果区
            if (Environment.GetEnvironmentVariable("LH_HOST_PLAN_AUTO") == "1")
                await RunPlanAsync();

            // 诊断：LH_WINDOW_SHOT=<png> 时把本窗口拍下来再退出，用于验收排版
            var shot = Environment.GetEnvironmentVariable("LH_WINDOW_SHOT");
            if (string.IsNullOrWhiteSpace(shot)) return;
            await Task.Delay(700);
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

    static Button Button(string text, bool primary, Action click)
    {
        var b = new Button
        {
            Content = text,
            MinWidth = 76,
            Height = 30,
            Padding = new Thickness(12, 0, 12, 0),
            FontSize = UiMetrics.F12,
            Margin = new Thickness(6, 0, 0, 0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand
        };
        if (primary)
        {
            Laplacehub.Views.UiKit.ApplyAccent(b);
            b.BorderBrush = Brushes.Transparent;

        }
        else
        {
            b.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
            b.SetResourceReference(Control.BorderBrushProperty, "CardBorder");
        }
        b.Click += (_, _) => click();
        return b;
    }

    bool CanDiscard() => !Dirty || AppDialog.Confirm(this, "放弃编辑？", "当前改动尚未保存。", "放弃", "返回");

    void ListBackups()
    {
        var dir = Path.Combine(ConfigStore.DataDir, "backup");
        _backups.ItemsSource = Directory.Exists(dir)
            ? Directory.GetFiles(dir, "hosts_*.bak").OrderByDescending(File.GetLastWriteTimeUtc).Select(Path.GetFileName).ToArray()
            : Array.Empty<string>();
        _backups.SelectedIndex = 0;
        _restore.IsEnabled = _backups.SelectedIndex >= 0 && _scan == null;
    }

    void PreviewBackup()
    {
        if (_backups.SelectedItem is not string name || !CanDiscard()) return;
        try
        {
            var text = File.ReadAllText(Path.Combine(ConfigStore.DataDir, "backup", name), Encoding.Latin1);
            _preview = null;
            _apply.IsEnabled = false;
            _plan.Visibility = Visibility.Collapsed;
            _editor.Text = text.ReplaceLineEndings(Environment.NewLine);
            _state.Text = $"预览 {name} · 保存后恢复整份文件";
        }
        catch (Exception ex) { _state.Text = "备份读取失败：" + ex.Message; }
    }

    void Reload()
    {
        _preview = null;
        _apply.IsEnabled = false;
        _plan.Visibility = Visibility.Collapsed;
        try
        {
            _original = HostsManager.ReadLines();
            _editor.Text = string.Join(Environment.NewLine, _original);
            _editor.IsReadOnly = false;
            _save.IsEnabled = _planButton.IsEnabled = true;
            var mode = HostsManager.HasBlock(_original) ? "私服" : HostsManager.HasOfficialBlock(_original) ? "官服" : "外部配置 / DNS";
            _state.Text = $"{mode} · {_original.Count} 行 · 非回环大厅 {HostsManager.CountLiveLobby(_original)} 条";
            ListBackups();
        }
        catch (Exception ex)
        {
            _original = null;
            _editor.IsReadOnly = true;
            _save.IsEnabled = _planButton.IsEnabled = false;
            _state.Text = "读取失败：" + ex.Message;
            LogService.Current?.Error("读取 hosts 失败：" + ex.Message, "HOST-1001", "failed to read hosts");
        }
    }

    void BackupNow()
    {
        try
        {
            var path = HostsManager.Backup("_ui");
            ListBackups();
            LogService.Current?.Success("hosts 已备份：" + Path.GetFileName(path), "hosts backed up");
            OpLog.Add("备份 hosts", true, Path.GetFileName(path));
            _state.Text = "已备份 → " + Path.GetFileName(path);
        }
        catch (Exception ex)
        {
            LogService.Current?.Error("备份 hosts 失败：" + ex.Message, "HOST-1002", "hosts backup failed");
            _state.Text = "备份失败：" + ex.Message;
        }
    }

    void SaveAll()
    {
        var text = _editor.Text;
        if (text.Contains('\0'))
        {
            _state.Text = "内容里含非法字符，未保存";
            return;
        }

        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        if (!Dirty) { _state.Text = "没有待保存的修改"; return; }
        if (AppDialog.Confirm(this, "保存整份 Hosts？", "将先备份当前文件，再保存编辑内容并刷新 DNS。", "确认保存", "取消"))
            Commit(lines, "_ui");
    }

    void ApplyPlan()
    {
        if (_preview == null || Dirty) return;
        if (!AppDialog.Confirm(this, "应用测速推荐？", "仅更新预览中的映射。写入前会备份当前 Hosts。", "备份并写入", "取消")) return;
        if (NetProxy.Current().Proxy != _proxy) { _state.Text = "代理已变化，请重新测速"; return; }
        Commit(_preview, "_plan");
    }

    void Commit(List<string> lines, string tag)
    {
        var (ok, msg) = HostsManager.SaveRaw(lines, tag, _original);

        if (ok)
        {
            LogService.Current?.Success($"hosts 已保存（备份 {Path.GetFileName(msg)}）", "hosts saved");
            OpLog.Add("保存 hosts", true, Path.GetFileName(msg));
            Reload();
            if (_original != null) _state.Text = "已保存 · 备份 " + Path.GetFileName(msg);
        }
        else
        {
            LogService.Current?.Error(msg, "HOST-1003", "hosts save failed");
            OpLog.Add("保存 hosts", false, msg);
            _state.Text = msg;
        }
    }

    /// <summary>测速产生预览，经确认后保存当前模式的映射。</summary>
    async Task RunPlanAsync()
    {
        if (_scan != null) { _scan.Cancel(); _planButton.Content = "取消中…"; return; }
        if (Dirty || _original == null) { _state.Text = "请先保存或重新载入"; return; }
        using var scan = new CancellationTokenSource();
        _scan = scan;
        _preview = null;
        _editor.IsReadOnly = true;
        _apply.IsEnabled = _refresh.IsEnabled = _save.IsEnabled = _restore.IsEnabled = false;
        _planButton.Content = "取消测速";
        _plan.Visibility = Visibility.Visible;
        _bar.Visibility = Visibility.Visible;
        _bar.Value = 0;
        _plan.Text = "正在检测直连延迟、TLS 证书与资源下载速度，完成后可核对推荐。\r\n";
        _plan.ScrollToEnd();
        _state.Text = "测速中…";

        try
        {
            var cfg = ConfigStore.Load() ?? new AppConfig();
            HostsManager.ValidateBlocks(_original);
            var isPrivate = HostsManager.HasBlock(_original);
            var targets = HostCatalog.IntlTargets.Where(t => isPrivate ? t.Domain == CloudCdn.Host : t.Role != HostCatalog.RoleMain).ToArray();
            _bar.Maximum = 100;
            _bar.IsIndeterminate = false;

            // 实时日志：log 回调来自后台线程，统一通过 Dispatcher 回 UI；
            // 只保留尾部 40 行，文本框里往上滚会顶掉开头。
            void AppendLive(string line)
            {
                _plan.Dispatcher.InvokeAsync(() =>
                {
                    if (_scan != scan || scan.IsCancellationRequested) return;
                    _plan.AppendText(line.TrimEnd() + "\r\n");
                    while (_plan.LineCount > 42) _plan.Text = _plan.Text[(_plan.Text.IndexOf('\n') + 1)..];
                    _plan.ScrollToEnd();
                });
            }

            // Progress 必须在 UI 线程构造 —— 写进 Task.Run 的 lambda 里构造时
            // SyncContext.Current 为 null，回调会直接在线程池线程跑，一碰控件就是
            // 「调用线程无法访问此对象」（2026-12-13 23:18 实测崩过一次）。
            var progress = new Progress<string>(p =>
            {
                if (_scan != scan || scan.IsCancellationRequested) return;
                if (HostPlanProgress.TryParse(p, out var pct, out var text))
                {
                    _bar.Value = pct;
                    AppendLive($"{pct}% · {text}");
                }
                else AppendLive(p);
            });

            var plan = await Task.Run(() => HostPlanBuilder.Build(
                targets, cfg,
                AppendLive,
                withSpeed: true,
                allowCache: false,
                progress: progress, ct: scan.Token, saveCache: false));
            scan.Token.ThrowIfCancellationRequested();

            _bar.IsIndeterminate = false;
            _bar.Value = _bar.Maximum;

            _proxy = NetProxy.Current().Proxy;
            _preview = HostsManager.PreviewPlan(_original, plan.Pins, _proxy);
            _apply.IsEnabled = _preview != null;
            var sb = new StringBuilder();
            sb.AppendLine($"{(isPrivate ? "私服资源" : "官服入口与资源")} · {plan.At:HH:mm} · {plan.Verdict}");
            if (_proxy != null) sb.AppendLine("代理已开启，直连测速仅作参考，不新增 cloud 映射。");
            string Ip(List<string> lines, string domain) => string.Join(", ", HostsManager.Mappings(lines)
                .Where(m => m.Domain.Equals(domain, StringComparison.OrdinalIgnoreCase)).Select(m => m.Ip).DefaultIfEmpty("DNS"));
            foreach (var p in plan.Picks)
            {
                var before = Ip(_original, p.Domain);
                var after = Ip(_preview ?? _original, p.Domain);
                var change = before == after ? "保留 " + before : $"{before} → {after}";
                sb.AppendLine($"{p.Domain,-30} {change,-36} {p.Summary}");
            }
            _plan.Text = sb.ToString();
            _plan.ScrollToHome();
            _state.Text = _preview == null ? "保留当前配置 · 无可安全应用的变更" : "待确认 · 尚未写入 Hosts";
            LogService.Current?.Info("hosts 选优完成：" + plan.Verdict, "host plan");
        }
        catch (OperationCanceledException) when (scan.IsCancellationRequested)
        {
            _state.Text = _plan.Text = "已取消测速，Hosts 未改动";
        }
        catch (Exception ex)
        {
            _plan.Text = "测速失败：" + ex.Message;
            _state.Text = "测速失败";
            LogService.Current?.Error("hosts 选优失败：" + ex.Message, "HS-1001", "host plan failed");
        }
        finally
        {
            _scan = null;
            _planButton.Content = "测速选优";
            _editor.IsReadOnly = false;
            _bar.Visibility = Visibility.Collapsed;
            _save.IsEnabled = _refresh.IsEnabled = true;
            _restore.IsEnabled = _backups.SelectedIndex >= 0;
        }
    }

    void OpenFolder()
    {
        var dir = Path.GetDirectoryName(HostsManager.HostsPath);
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return;
        try
        {
            Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"\"{dir}\"", UseShellExecute = true });
        }
        catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }
    }
}
