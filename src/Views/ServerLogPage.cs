using System.Windows;
using System.Windows.Controls;
using Laplacehub.Core;

namespace Laplacehub.Views;

/// <summary>
/// 「服务端日志」页：和启动页共用同一个 <see cref="LogPanel"/>，只是给它整页高度。
/// 三个 Tab（运行 / 服务端 / 操作记录）与导出按钮都在控件里，这里只负责摆位。
/// </summary>
public sealed class ServerLogPage : UserControl
{
    public ServerLogPage()
    {
        var root = new Grid { Margin = new Thickness(24, 20, 24, 18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = "日志", FontSize = UiMetrics.F22, FontWeight = FontWeights.SemiBold });
        stack.Children.Add(new TextBlock
        {
            Text = "运行日志 = 工作台自己写的；服务端日志 = console.log 的最后 200 行；操作记录 = 每次「玩私服 / 玩官服 / 体检 / 导出」的结果。",
            FontSize = UiMetrics.F12,
            Opacity = 0.86,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 12)
        });
        root.Children.Add(stack);

        var card = new Border
        {
            CornerRadius = new CornerRadius(UiMetrics.R10),
            Background = TryFindResource("GlassPanel") as System.Windows.Media.Brush,
            BorderBrush = TryFindResource("GlassBorder") as System.Windows.Media.Brush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16, 12, 16, 12),
            Child = new LogPanel()
        };
        Grid.SetRow(card, 1);
        root.Children.Add(card);

        Content = root;
    }
}
