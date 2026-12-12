using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Laplacehub.Core;
using Laplacehub.Services;

namespace Laplacehub.Views;

public sealed partial class UpdatePage
{
    /// <summary>一个可渲染的按钮：文案 + 语义分组 + 执行体。分组决定长什么样，见 <see cref="StatusActionKind"/>。</summary>
    readonly record struct ActionSpec(string Text, StatusActionKind Kind, Func<Task> Action, bool Danger);

    static ActionSpec Primary(string text, Func<Task> action) => new(text, StatusActionKind.Primary, action, false);
    static ActionSpec Repair(string text, Func<Task> action) => new(text, StatusActionKind.Repair, action, false);
    static ActionSpec Quiet(string text, Func<Task> action, bool danger = false) => new(text, StatusActionKind.Quiet, action, danger);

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
        => _right.Children.Add(new TextBlock { Text = text, FontSize = UiMetrics.F11, Opacity = 0.78, Margin = new Thickness(0, 10, 0, 4) });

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
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) };
        foreach (var (k, v) in pairs)
        {
            var item = new StackPanel { Margin = new Thickness(0, 0, 26, 0) };
            item.Children.Add(new TextBlock { Text = k, FontSize = UiMetrics.F10_5, Opacity = 0.78 });
            item.Children.Add(new TextBlock { Text = v, FontSize = UiMetrics.F12, Margin = new Thickness(0, 2, 0, 0) });
            panel.Children.Add(item);
        }
        _right.Children.Add(panel);
    }

    void AddLogLine(string text)
    {
        _bottomLog = new TextBlock { Text = text, FontFamily = new FontFamily("Consolas"), FontSize = UiMetrics.F11, Opacity = 0.7, Margin = new Thickness(0, 12, 0, 0) };
        _right.Children.Add(_bottomLog);
    }

    /// <summary>
    /// 按语义分组渲染按钮：主操作（实心主色，最多一个）+ 修复（描边）+ 低频/危险（文字按钮，单独一行）。
    /// 空组不占位，所以「已是最新」这种没有主操作的页面不会留一块空白。
    /// </summary>
    void AddActions(params ActionSpec[] specs)
    {
        var main = specs.Where(s => s.Kind == StatusActionKind.Primary).ToArray();
        var repair = specs.Where(s => s.Kind == StatusActionKind.Repair).ToArray();
        var quiet = specs.Where(s => s.Kind == StatusActionKind.Quiet).ToArray();

        if (main.Length + repair.Length > 0)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
            foreach (var spec in main.Concat(repair)) row.Children.Add(MakeSolidButton(spec));
            _right.Children.Add(row);
        }

        if (quiet.Length > 0)
        {
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(-8, main.Length + repair.Length > 0 ? 4 : 12, 0, 0)
            };
            foreach (var spec in quiet) row.Children.Add(MakeQuietButton(spec));
            _right.Children.Add(row);
        }
    }

    Wpf.Ui.Controls.Button MakeSolidButton(ActionSpec spec)
    {
        bool primary = spec.Kind == StatusActionKind.Primary;
        var b = new Wpf.Ui.Controls.Button
        {
            Content = spec.Text,
            Height = primary ? 36 : 34,
            Padding = new Thickness(primary ? 18 : 14, 0, primary ? 18 : 14, 0),
            Margin = new Thickness(0, 0, 8, 0),
            FontSize = primary ? UiMetrics.F13 : UiMetrics.F12_5,
            Appearance = Wpf.Ui.Controls.ControlAppearance.Secondary
        };

        // 主按钮不再用 WPF-UI 的 Primary：它取系统强调色，本机强调色偏黑，
        // 浅色主题下会是一块黑砖。这里直接钉品牌蓝，与启动页主按钮同色。
        if (primary)
        {
            UiKit.ApplyAccent(b);
            b.BorderThickness = new Thickness(0);
        }

        b.Click += async (_, _) => await spec.Action();
        return b;
    }

    /// <summary>文字按钮：无底色、无边框，只在悬停时浮一层淡底；危险项（重装/清缓存）用故障红。</summary>
    Wpf.Ui.Controls.Button MakeQuietButton(ActionSpec spec)
    {
        var b = new Wpf.Ui.Controls.Button
        {
            Content = spec.Text,
            Height = 28,
            Padding = new Thickness(10, 0, 10, 0),
            Margin = new Thickness(0, 0, 2, 0),
            FontSize = UiMetrics.F12,
            Appearance = Wpf.Ui.Controls.ControlAppearance.Transparent
        };
        if (spec.Danger) b.Foreground = StatusBrush(C(StatusTone.Bad));

        b.Click += async (_, _) => await spec.Action();
        return b;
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
}
