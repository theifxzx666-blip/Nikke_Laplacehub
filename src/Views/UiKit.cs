using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Laplacehub.Views;

/// <summary>
/// 主色按钮统一模板：底色始终是主色，文字始终白色。
/// 系统/主题模板在悬停时会改 Foreground，蓝底上白字一变就看不见了——这里锁死。
/// </summary>
public static class UiKit
{
    public static ControlTemplate AccentTemplate()
    {
        var tpl = new ControlTemplate(typeof(Button));

        var bd = new FrameworkElementFactory(typeof(Border));
        bd.Name = "Bd";
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(UiMetrics.R8));
        bd.SetValue(Border.BackgroundProperty,
            Application.Current.TryFindResource("AccentFillColorDefaultBrush") ?? Brushes.DodgerBlue);
        bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        // 关键：文字颜色写死在模板里，不跟随主题的悬停前景色
        cp.SetValue(System.Windows.Documents.TextElement.ForegroundProperty, Brushes.White);
        bd.AppendChild(cp);
        tpl.VisualTree = bd;

        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty,
            Application.Current.TryFindResource("AccentFillColorSecondaryBrush") ?? Brushes.DodgerBlue, "Bd"));
        tpl.Triggers.Add(hover);

        var pressed = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(Border.BackgroundProperty,
            Application.Current.TryFindResource("AccentFillColorTertiaryBrush") ?? Brushes.DodgerBlue, "Bd"));
        tpl.Triggers.Add(pressed);

        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45, "Bd"));
        tpl.Triggers.Add(disabled);

        return tpl;
    }

    public static void ApplyAccent(Button b)
    {
        b.Foreground = Brushes.White;
        b.BorderThickness = new Thickness(0);
        b.Template = AccentTemplate();
        b.Cursor = System.Windows.Input.Cursors.Hand;
    }
}
