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
    Button _planButton = new();
    readonly TextBlock _state = new() { FontSize = UiMetrics.F11_5, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _path = new() { FontSize = UiMetrics.F11, Opacity = 0.78, TextTrimming = TextTrimming.CharacterEllipsis };

    public HostsWindow()
    {
        Title = "Hosts 文件管理";
        Width = 860;
        Height = 620;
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
        tools.Children.Add(Button("重新载入", false, Reload));
        tools.Children.Add(Button("打开所在目录", false, OpenFolder));
        _planButton = Button("测速选优", false, () => _ = RunPlanAsync());
        tools.Children.Add(_planButton);
        tools.Children.Add(Button("保存并刷新 DNS", true, SaveAll));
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
        statusGrid.Children.Add(_path);
        Grid.SetColumn(_state, 1);
        statusGrid.Children.Add(_state);
        status.Child = statusGrid;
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
        _plan.MaxHeight = 150;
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
            Text = "提示：私服/官服区块由启动器维护（# >>> NIKKE-PRIVATE-BEGIN 之类）。手改这两段会让一键切换认不出来，改区块建议用「玩私服 / 玩官服」。",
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

    void Reload()
    {
        try
        {
            _editor.Text = string.Join(Environment.NewLine, HostsManager.ReadLines());
            var (hasPrivate, lines, lobby) = HostsManager.Describe();
            _state.Text = $"{(hasPrivate ? "私服区块：已启用" : "私服区块：无")} · 共 {lines} 行 · 生效 lobby {lobby} 条";
        }
        catch (Exception ex)
        {
            _state.Text = "读取失败：" + ex.Message;
            LogService.Current?.Error("读取 hosts 失败：" + ex.Message, "HOST-1001", "failed to read hosts");
        }
    }

    void BackupNow()
    {
        try
        {
            var path = HostsManager.Backup("_ui");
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
        var (ok, msg) = HostsManager.SaveRaw(lines, "_ui");

        if (ok)
        {
            LogService.Current?.Success($"hosts 已保存（备份 {Path.GetFileName(msg)}）", "hosts saved");
            OpLog.Add("保存 hosts", true, Path.GetFileName(msg));
            _state.Text = "已保存 · 备份 " + Path.GetFileName(msg) + " · DNS 已刷新";
            Reload();
        }
        else
        {
            LogService.Current?.Error(msg, "HOST-1003", "hosts save failed");
            OpLog.Add("保存 hosts", false, msg);
            _state.Text = msg;
        }
    }

    /// <summary>
    /// 按本机网络给每个域名挑节点，结果打到下面的只读框里，<b>并直接写入 hosts</b>。
    ///
    /// 2026-12-13 起「测了不写」改掉了：选优不落盘等于白测，用户点按钮就是要把本机 hosts
    /// 换成实测最优。按 hosts 当前模式写 —— 私服区块还在 → 只把 cloud 行换成实测最优
    /// （<see cref="HostsManager.Enable"/> 会整块重写、备份、刷新 DNS）；
    /// 没有私服区块 → 写官服区块，每个域名各写各的实测 IP（overwrite：按钮语义就是覆盖）。
    /// 有代理时资源 CDN 不钉，与「玩私服 / 玩官服」的行为一致。
    /// </summary>
    async Task RunPlanAsync()
    {
        _planButton.IsEnabled = false;
        _plan.Visibility = Visibility.Visible;
        _bar.Visibility = Visibility.Visible;
        _bar.Maximum = 100;
        _bar.Value = 0;
        _plan.Text = "正在测速…\r\n\r\n流程：快速 TCP 预检 → 证书校验 → 完整延迟 / 网关稳定性 / 资源域名测速（256KB 粗测 → 2MB 正式）。\r\n本次为强制重测，不走 12 小时缓存；测完直接写入 hosts。";
        _plan.ScrollToEnd();
        _state.Text = "测速中…";

        try
        {
            var cfg = ConfigStore.Load() ?? new AppConfig();
            var log = new List<string>();
            var total = HostCatalog.IntlTargets.Count;

            // 实时日志：log 回调来自后台线程，统一通过 Dispatcher 回 UI；
            // 只保留尾部 42 行，文本框里往上滚会顶掉开头（完整日志在诊断包 host-plan.json）。
            void AppendLive(string line)
            {
                _plan.Dispatcher.InvokeAsync(() =>
                {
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
                if (HostPlanProgress.TryParse(p, out var pct, out var text))
                {
                    _bar.Value = pct;
                    AppendLive($"{pct}% · {text}");
                    return;
                }
                AppendLive(p);
            });

            var plan = await Task.Run(() => HostPlanBuilder.Build(
                HostCatalog.IntlTargets, cfg,
                s => { lock (log) log.Add(s); AppendLive(s); },
                withSpeed: true,
                allowCache: false,
                progress: progress));

            _bar.Value = _bar.Maximum;

            var sb = new StringBuilder();
            sb.AppendLine($"选优结果（强制重测）· {plan.At:MM-dd HH:mm} · {plan.Verdict}");
            sb.AppendLine();
            sb.AppendLine($"{"域名",-30}{"最优 IP",-40}{"延迟",-8}{"速度",-11}{"证书"}");
            foreach (var p in plan.Picks)
            {
                var best = p.Best;
                var speed = best?.Kbps is { } k ? $"{k / 1024.0:N1} MB/s" : "-";
                var ms = best?.LatencyMs is { } v ? v + "ms" : "-";
                sb.AppendLine($"{p.Domain,-30}{best?.Ip ?? "无可用",-40}{ms,-8}{speed,-11}{best?.CertText ?? "-"}");

                // 淘汰掉的也列出前三个 —— 「为什么没选它」比「选了谁」更能定位问题
                foreach (var r in p.Rows.Where(r => !r.Usable).Take(3))
                {
                    var rms = r.LatencyMs is { } m ? m + "ms" : "-";
                    sb.AppendLine($"{"",-30}{r.Ip,-40}{rms,-8}{"-",-11}{r.CertText} {r.Note}");
                }
            }

            lock (log)
            {
                if (log.Count > 0)
                {
                    sb.AppendLine();
                    foreach (var l in log.Take(6)) sb.AppendLine(l.Trim());
                }
            }

            // 择优落盘：写入失败不影响结果展示，单独 try。
            string writeNote;
            try
            {
                var (hasPrivate, _, _) = HostsManager.Describe();
                if (hasPrivate)
                {
                    var byProxy = NetProxy.Current().Proxy is not null;
                    var cloudIp = byProxy ? null : plan.IpOf(CloudCdn.Host);
                    // 代理模式要把区块外残留的生效 cloud 钉行一并注释（# op_game 等），
                    // 否则「不钉、走代理」的设计被那行旧映射整个架空 —— cloud 仍被钉死在直连上。
                    var bak = HostsManager.Enable(cfg, cloudIp, byProxy);
                    writeNote = cloudIp is null
                        ? $"√ 已写入私服区块（检测到代理，{CloudCdn.Host} 不钉，流量走代理）"
                        : $"√ 已写入私服区块，{CloudCdn.Host} → {cloudIp}（备份 {Path.GetFileName(bak)}）";
                }
                else
                {
                    var (bak, wrote, detail) = HostsManager.EnableOfficial(cfg, plan, overwrite: true);
                    writeNote = wrote
                        ? $"√ 已写入官服区块：{detail}（备份 {Path.GetFileName(bak)}）"
                        : "官服区块未写入：" + detail;
                }
                Reload();
            }
            catch (Exception wex)
            {
                writeNote = "× 写入 hosts 失败：" + wex.Message.Split("\r\n")[0].Trim()
                            + "（测速结果仍有效，请以管理员身份运行后再点一次）";
            }
            sb.AppendLine();
            sb.AppendLine(writeNote);

            // 说清楚这份数据是什么：测的是**裸线路**。开了加速器的人看到 0.3 MB/s 会以为没救，
            // 实际他走代理可能是 5 MB/s —— 而且「玩私服」在检测到代理时本来就不钉 IP。
            var (proxy, proxySource) = NetProxy.Current();
            if (proxy is not null)
            {
                sb.AppendLine();
                sb.AppendLine($"注意：检测到本机代理（{proxySource}）。上表是【不走代理】的直连速度，");
                sb.AppendLine("      你实际用加速器/代理会快得多。点「玩私服」时它会自动不钉 IP，让流量走代理。");
            }

            _plan.Text = sb.ToString();
            _state.Text = plan.Verdict;
            LogService.Current?.Info("hosts 选优完成：" + plan.Verdict, "host plan");
        }
        catch (Exception ex)
        {
            _plan.Text = "测速失败：" + ex.Message;
            _state.Text = "测速失败";
            LogService.Current?.Error("hosts 选优失败：" + ex.Message, "HS-1001", "host plan failed");
        }
        finally
        {
            _planButton.IsEnabled = true;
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
