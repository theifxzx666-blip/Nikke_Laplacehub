using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Laplacehub.Services;

namespace Laplacehub.Views;

/// <summary>
/// 应用内对话框：替代 MessageBox，配色/圆角/按钮跟工作台一致（深色玻璃卡 + 蓝色主按钮）。
/// MessageBox 是系统白底老样式，在深色界面里跳出来很突兀。
///
/// 页面不要直接用，走 <c>AppServices.Dialog</c>（IDialogService）；这里只是默认实现。
/// </summary>
public sealed class AppDialog : Window
{
    AppDialog(string title, string message, string yes, string? no, bool danger)
    {
        Title = title;
        Width = 460;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;

        var card = new Border
        {
            CornerRadius = new CornerRadius(UiMetrics.R12),
            BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect
            {
                BlurRadius = 24,
                ShadowDepth = 6,
                Opacity = 0.75,
                Color = Colors.Black
            }
        };

        // 弹窗底色跟随主题：浅色下不能沿用深色玻璃卡，否则弹出来像一块黑板
        card.SetResourceReference(Border.BackgroundProperty, "DialogBg");
        card.SetResourceReference(Border.BorderBrushProperty, "CardBorder");

        var root = new Grid { Margin = new Thickness(20, 16, 20, 16) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        var dot = new System.Windows.Shapes.Ellipse
        {
            Width = 10,
            Height = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, danger ? "StatusBadBrush" : "AccentBrush");
        var titleText = new TextBlock
        {
            Text = title,
            FontSize = UiMetrics.F15,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        titleText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        head.Children.Add(dot);
        head.Children.Add(titleText);
        root.Children.Add(head);

        var body = new TextBlock
        {
            Text = message,
            FontSize = UiMetrics.F12_5,
            LineHeight = 20,
            TextWrapping = TextWrapping.Wrap
        };
        body.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        Grid.SetRow(body, 1);
        root.Children.Add(body);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0)
        };

        if (no is not null)
        {
            // 和系统 MessageBox 一致：肯定在左、否定在右；肯定按钮用主题蓝
            buttons.Children.Add(MakeButton(yes, true, () => { DialogResult = true; Close(); }));
            buttons.Children.Add(MakeButton(no, false, () => { DialogResult = false; Close(); }));
        }
        else
        {
            buttons.Children.Add(MakeButton(yes, true, () => { DialogResult = true; Close(); }));
        }

        Grid.SetRow(buttons, 2);
        root.Children.Add(buttons);

        card.Child = root;
        Content = card;

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        };

        Loaded += (_, _) =>
        {
            // 诊断：LH_DIALOG_SHOT=<png> 时把对话框本身拍下来再退出，用于验收配色
            var shot = Environment.GetEnvironmentVariable("LH_DIALOG_SHOT");
            if (string.IsNullOrWhiteSpace(shot)) return;
            Dispatcher.BeginInvoke(async () =>
            {
                await Task.Delay(600);
                try
                {
                    var dpi = VisualTreeHelper.GetDpi(this);
                    var bmp = new RenderTargetBitmap(
                        Math.Max(1, (int)(ActualWidth * dpi.DpiScaleX)),
                        Math.Max(1, (int)(ActualHeight * dpi.DpiScaleY)),
                        96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
                    bmp.Render(this);
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(bmp));
                    using var fs = File.Create(shot);
                    enc.Save(fs);
                }
                catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }
                Application.Current?.Shutdown();
            });
        };
    }

    static Button MakeButton(string text, bool primary, Action click)
    {
        var b = new Button
        {
            Content = text,
            MinWidth = 88,
            Height = 32,
            Padding = new Thickness(16, 0, 16, 0),
            FontSize = UiMetrics.F12_5,
            Margin = new Thickness(8, 0, 0, 0),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            IsDefault = primary
        };
        if (primary)
        {
            Laplacehub.Views.UiKit.ApplyAccent(b);
            b.BorderBrush = Brushes.Transparent;

        }
        else
        {
            b.Background = Brushes.Transparent;
            b.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
            b.SetResourceReference(Control.BorderBrushProperty, "CardBorder");
        }
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>确认框：是 / 否。</summary>
    public static bool Confirm(Window? owner, string title, string message, string yes = "是", string no = "否", bool danger = false)
    {
        var dlg = new AppDialog(title, message, yes, no, danger);
        if (owner is not null && owner.IsLoaded) dlg.Owner = owner;
        return dlg.ShowDialog() == true;
    }

    /// <summary>提示框：一个按钮。</summary>
    public static void Info(Window? owner, string title, string message, string ok = "知道了")
    {
        var dlg = new AppDialog(title, message, ok, null, false);
        if (owner is not null && owner.IsLoaded) dlg.Owner = owner;
        dlg.ShowDialog();
    }

    /// <summary>错误框：红色圆点 + 一个按钮。</summary>
    public static void Error(Window? owner, string title, string message, string ok = "知道了")
    {
        var dlg = new AppDialog(title, message, ok, null, true);
        if (owner is not null && owner.IsLoaded) dlg.Owner = owner;
        dlg.ShowDialog();
    }
}