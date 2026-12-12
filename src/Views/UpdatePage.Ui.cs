using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Laplacehub.Core;
using Laplacehub.Services;

namespace Laplacehub.Views;

public sealed partial class UpdatePage
{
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
}
