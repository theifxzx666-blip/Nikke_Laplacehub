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
        var root = new Grid { Margin = (Thickness)Application.Current.FindResource("PagePadding") };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var stack = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        stack.Children.Add(new TextBlock { Text = "日志", Style = (Style)Application.Current.FindResource("LhH1") });

        root.Children.Add(stack);

        var card = new Border
        {
            CornerRadius = new CornerRadius(UiMetrics.R10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16, 12, 16, 12),
            Child = new LogPanel()
        };
        card.SetResourceReference(Border.BackgroundProperty, "GlassPanel");
        card.SetResourceReference(Border.BorderBrushProperty, "GlassBorder");
        Grid.SetRow(card, 1);
        root.Children.Add(card);

        Content = root;
    }
}
