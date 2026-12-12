using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;

namespace Laplacehub.Views;

/// <summary>
/// 关于 / 赞助（单窗）。
/// 窗口方案：WindowStyle=None + WindowChrome（自绘标题栏、可拖拽），**不开 AllowsTransparency**
/// —— 分层窗口在部分显卡上会在四边留黑线，这里用不透明窗口换干净边缘。
/// 视觉跟着主界面：卡片底 + 顶部微光 + 分节标签 + 圆角内容块。
/// </summary>
public static class AboutDialogs
{
    public const string Developer = "1E-6";
    public const string Guild = "嗷润吉";

    static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    static bool Light
    {
        get
        {
            try { return Wpf.Ui.Appearance.ApplicationThemeManager.GetAppTheme() == Wpf.Ui.Appearance.ApplicationTheme.Light; }
            catch { return false; }
        }
    }

    static Color BgColor => Light ? Color.FromRgb(0xF7, 0xF8, 0xFA) : Color.FromRgb(0x1B, 0x1E, 0x25);

    public static void ShowAbout(Window owner)
    {
        var dlg = new Window
        {
            Title = "关于 Laplacehub",
            Owner = owner,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.None,
            Background = new SolidColorBrush(BgColor),
            FontFamily = new FontFamily("Microsoft YaHei UI"),
            UseLayoutRounding = true,
        };

        WindowChrome.SetWindowChrome(dlg, new WindowChrome
        {
            CaptionHeight = 44,
            ResizeBorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(UiMetrics.R0),
            GlassFrameThickness = new Thickness(0),
            UseAeroCaptionButtons = false,
        });

        var root = new DockPanel();

        // ── 自绘标题栏
        var titleBar = new Grid { Height = 44, Background = Brushes.Transparent };
        titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleText = new TextBlock
        {
            Text = "关于 Laplacehub",
            FontSize = UiMetrics.F12_5,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(18, 0, 0, 0),
            Foreground = Res("TextFillColorSecondaryBrush")
        };
        Grid.SetColumn(titleText, 0);
        DockPanel.SetDock(titleBar, Dock.Top);
        root.Children.Add(titleBar);

        // ── 内容
        var body = new StackPanel { Margin = new Thickness(24, 4, 24, 22) };

        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(Icon("Resources/author_1e6.png", 64, 16, new Thickness(0, 0, 16, 0)));

        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock
        {
            Text = "Laplacehub",
            FontSize = UiMetrics.F22,
            FontWeight = FontWeights.SemiBold,
            Foreground = Res("TextFillColorPrimaryBrush")
        });
        titles.Children.Add(new TextBlock
        {
            Text = $"v{Core.SelfUpdateChecker.CurrentVersion} · NIKKE 双端启动器 · GM 控制台",
            FontSize = UiMetrics.F11_5,
            Margin = new Thickness(0, 4, 0, 0),
            Foreground = Res("TextFillColorSecondaryBrush")
        });

        var chips = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        chips.Children.Add(Chip("Resources/author_1e6.png", $"作者 {Developer}", new Thickness(0, 0, 8, 0)));
        chips.Children.Add(Chip("Resources/guild_aorunji.jpg", $"公会 {Guild}", new Thickness(0)));
        titles.Children.Add(chips);
        head.Children.Add(titles);
        body.Children.Add(head);

        body.Children.Add(Divider(new Thickness(0, 20, 0, 16)));

        body.Children.Add(new TextBlock
        {
            Text = "赞助开发者",
            FontSize = UiMetrics.F11,
            Margin = new Thickness(0, 0, 0, 8),
            Foreground = Res("TextFillColorSecondaryBrush")
        });
        body.Children.Add(new TextBlock
        {
            Text = "开发不易，赞助开发者吃个烧鹅腿～",
            FontSize = UiMetrics.F15,
            FontWeight = FontWeights.SemiBold,
            Foreground = Res("TextFillColorPrimaryBrush")
        });
        body.Children.Add(new TextBlock
        {
            Text = "纯自愿，不影响任何功能 · 扫码后请以实际收款页为准",
            FontSize = UiMetrics.F11,
            Margin = new Thickness(0, 4, 0, 14),
            Foreground = Res("TextFillColorSecondaryBrush")
        });

        var qrRow = new StackPanel { Orientation = Orientation.Horizontal };
        qrRow.Children.Add(QrCard("Resources/sponsor_wx.jpg", "微信支付", Color.FromRgb(0x07, 0xC1, 0x60), new Thickness(0, 0, 14, 0)));
        qrRow.Children.Add(QrCard("Resources/sponsor_ali.jpg", "支付宝", Color.FromRgb(0x16, 0x7F, 0xFF), new Thickness(0)));
        body.Children.Add(qrRow);

        body.Children.Add(Divider(new Thickness(0, 20, 0, 12)));

        var footer = new Grid();
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var note = new TextBlock
        {
            Text = "个人非商业作品 · 仅本机私服环境使用",
            FontSize = UiMetrics.F11,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Res("TextFillColorSecondaryBrush")
        };
        Grid.SetColumn(note, 0);

        // 主色按钮：默认样式一悬停就会被系统模板改回灰底，这里用自绘模板锁住颜色
        var close = new Button
        {
            Content = "关闭",
            MinWidth = 88,
            Height = 32,
            Padding = new Thickness(18, 0, 18, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            Foreground = Brushes.White,
            Cursor = System.Windows.Input.Cursors.Hand,
            Template = UiKit.AccentTemplate()
        };
        close.Click += (_, _) => dlg.Close();
        Grid.SetColumn(close, 1);

        footer.Children.Add(note);
        footer.Children.Add(close);
        body.Children.Add(footer);

        // 顶部微光：让纯色底有一点层次，不是死平
        var glow = new Border
        {
            Height = 120,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
            Background = new LinearGradientBrush(
                Light ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(22, 255, 255, 255),
                Colors.Transparent, 90)
        };

        var layer = new Grid();
        layer.Children.Add(glow);
        layer.Children.Add(body);
        root.Children.Add(layer);

        dlg.Content = root;
        dlg.ShowDialog();
    }

    public static void ShowSponsor(Window owner) => ShowAbout(owner);

    /// <summary>主色按钮模板：悬停/按下只变亮度，不变底色，圆角 8。</summary>
    static ControlTemplate AccentButtonTemplate()
    {
        var tpl = new ControlTemplate(typeof(Button));
        var bd = new FrameworkElementFactory(typeof(Border));
        bd.Name = "Bd";
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(UiMetrics.R8));
        bd.SetValue(Border.BackgroundProperty, Application.Current.FindResource("AccentFillColorDefaultBrush"));
        bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        bd.AppendChild(cp);
        tpl.VisualTree = bd;

        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, Application.Current.FindResource("AccentFillColorSecondaryBrush"), "Bd"));
        tpl.Triggers.Add(hover);

        var pressed = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(Border.BackgroundProperty, Application.Current.FindResource("AccentFillColorTertiaryBrush"), "Bd"));
        tpl.Triggers.Add(pressed);

        return tpl;
    }

    static UIElement QrCard(string rel, string caption, Color captionColor, Thickness margin)
    {
        var card = new StackPanel { Margin = margin };
        card.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(UiMetrics.R12),
            ClipToBounds = true,
            Background = Brushes.White,
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(28, 0, 0, 0)),
            Padding = new Thickness(8),
            Child = new Image
            {
                Source = Load(rel),
                Width = 200,
                Height = 200,
                Stretch = Stretch.Uniform
            }
        });
        card.Children.Add(new TextBlock
        {
            Text = caption,
            FontSize = UiMetrics.F12,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 9, 0, 0),
            Foreground = new SolidColorBrush(captionColor)
        });
        return card;
    }

    static BitmapImage Load(string rel)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.UriSource = new Uri("pack://application:,,,/Laplacehub;component/" + rel, UriKind.Absolute);
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.EndInit();
        return bmp;
    }

    static UIElement Icon(string rel, double size, double radius, Thickness margin) => new Border
    {
        Width = size,
        Height = size,
        CornerRadius = new CornerRadius(radius),
        ClipToBounds = true,
        Margin = margin,
        BorderThickness = new Thickness(1),
        BorderBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
        Child = new Image { Source = Load(rel), Stretch = Stretch.UniformToFill }
    };

    static UIElement Chip(string rel, string text, Thickness margin) => new Border
    {
        CornerRadius = new CornerRadius(UiMetrics.R11),
        Padding = new Thickness(7, 4, 10, 4),
        Margin = margin,
        Background = Res("SubtleFillColorSecondaryBrush"),
        Child = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                new Border
                {
                    Width = 18,
                    Height = 18,
                    CornerRadius = new CornerRadius(UiMetrics.R5),
                    ClipToBounds = true,
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new Image { Source = Load(rel), Stretch = Stretch.UniformToFill }
                },
                new TextBlock
                {
                    Text = text,
                    FontSize = UiMetrics.F11,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Res("TextFillColorPrimaryBrush")
                }
            }
        }
    };

    static UIElement Divider(Thickness margin) => new Border
    {
        Height = 1,
        Margin = margin,
        Background = Res("DividerStrokeColorDefaultBrush")
    };
}
