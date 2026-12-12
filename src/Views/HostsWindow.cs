using System.Diagnostics;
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

        // ── 底部提示 ──
        var hint = new TextBlock
        {
            Text = "提示：私服/官服区块由启动器维护（# >>> NIKKE-PRIVATE-BEGIN 之类）。手改这两段会让一键切换认不出来，改区块建议用「玩私服 / 玩官服」。",
            FontSize = UiMetrics.F11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0)
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiaryBrush");
        Grid.SetRow(hint, 3);
        root.Children.Add(hint);

        card.Child = root;
        Content = card;

        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        Loaded += (_, _) =>
        {
            Reload();

            // 诊断：LH_WINDOW_SHOT=<png> 时把本窗口拍下来再退出，用于验收排版
            var shot = Environment.GetEnvironmentVariable("LH_WINDOW_SHOT");
            if (string.IsNullOrWhiteSpace(shot)) return;
            Dispatcher.BeginInvoke(async () =>
            {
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
            });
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
            AppServices.Log.Error("读取 hosts 失败：" + ex.Message, "HOST-1001", "failed to read hosts");
        }
    }

    void BackupNow()
    {
        try
        {
            var path = HostsManager.Backup("_ui");
            AppServices.Log.Success("hosts 已备份：" + Path.GetFileName(path), "hosts backed up");
            OpLog.Add("备份 hosts", true, Path.GetFileName(path));
            _state.Text = "已备份 → " + Path.GetFileName(path);
        }
        catch (Exception ex)
        {
            AppServices.Log.Error("备份 hosts 失败：" + ex.Message, "HOST-1002", "hosts backup failed");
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
            AppServices.Log.Success($"hosts 已保存（备份 {Path.GetFileName(msg)}）", "hosts saved");
            OpLog.Add("保存 hosts", true, Path.GetFileName(msg));
            _state.Text = "已保存 · 备份 " + Path.GetFileName(msg) + " · DNS 已刷新";
            Reload();
        }
        else
        {
            AppServices.Log.Error(msg, "HOST-1003", "hosts save failed");
            OpLog.Add("保存 hosts", false, msg);
            _state.Text = msg;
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
