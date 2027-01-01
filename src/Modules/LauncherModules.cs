using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Laplacehub.Core;
using Wpf.Ui.Controls;

namespace Laplacehub.Modules;

public sealed class LaunchModule : IFeatureModule
{
    public string Id => "launch";
    public string Title => "启动";
    public SymbolRegular Icon => SymbolRegular.Home24;
    public int Order => 0;
    public bool RequiresLogin => false;
    public FrameworkElement CreateView() => new Views.LaunchPage();
}

public sealed class GachaModule : IFeatureModule
{
    public string Id => "gacha";
    public string Title => "卡池配置";
    public SymbolRegular Icon => SymbolRegular.Gift24;
    public int Order => 5;
    public bool RequiresLogin => false;
    public FrameworkElement CreateView() => new Views.GachaPage();
}


public sealed class UpdateModule : IFeatureModule
{
    public string Id => "update";
    public string Title => "安装与更新";
    public SymbolRegular Icon => SymbolRegular.ArrowSync24;
    public int Order => 1;
    public bool RequiresLogin => false;
    public FrameworkElement CreateView() => new Views.UpdatePage();
}

/// <summary>玩家数据管理：直接改本地存档，对标参考 GM 的那一页。</summary>
public sealed class PlayerDataModule : IFeatureModule
{
    public string Id => "playerdata";
    public string Title => "玩家数据";
    public SymbolRegular Icon => SymbolRegular.Person24;
    public int Order => 15;
    public bool RequiresLogin => false;
    public FrameworkElement CreateView() => new Views.PlayerDataPage();
}

internal sealed class PlaceholderView : UserControl
{
    public PlaceholderView(string title, string desc)
    {
        var panel = new StackPanel { Margin = new Thickness(28, 24, 28, 24) };
        panel.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = title,
            FontSize = UiMetrics.F22,
            FontWeight = FontWeights.SemiBold
        });
        panel.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = desc,
            FontSize = UiMetrics.F13,
            Opacity = 0.72,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 18)
        });
        panel.Children.Add(new Border
        {
            Background = (Brush)Application.Current.Resources["GlassStrong"],
            BorderBrush = (Brush)Application.Current.Resources["GlassBorder"],
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(UiMetrics.R10),
            Padding = new Thickness(16, 14, 16, 14),
            Child = new System.Windows.Controls.TextBlock
            {
                Text = "占位页 · P1 只做外壳与左栏分组，内容在 P2/P3 填充。",
                FontSize = UiMetrics.F12,
                Opacity = 0.72
            }
        });
        Content = panel;
    }
}
