using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Laplacehub.Core;
using Laplacehub.Services;

namespace Laplacehub.Views;

public sealed class FirstRunWindow : Window
{
    /// <summary>解析出来的工作目录（存 data / logs / backup）。</summary>
    public string Root { get; private set; } = "";

    /// <summary>用户选的私服客户端目录（含 sail_files 的那一层）；空表示按默认 client\NIKKEG 派生。</summary>
    public string ClientDir { get; private set; } = "";

    /// <summary>用户选的 EpinelPS 服务端目录（含 EpinelPS.exe 的那一层）。</summary>
    public string ServerDir { get; private set; } = "";

    /// <summary>官服客户端目录（可空）。以前向导只能设私服，官服永远落不了盘。</summary>
    public string OfficialDir { get; private set; } = "";

    readonly TextBox _root;
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };

    public FirstRunWindow(Core.RootResolution? candidate)
    {
        Title = "首次启动 · 设置路径";
        Width = 660;
        SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome
        {
            CaptionHeight = 44,
            ResizeBorderThickness = new Thickness(0),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(UiMetrics.R8)
        });
        Background = new SolidColorBrush(Color.FromRgb(32, 34, 39));
        if (Application.Current.TryFindResource("TextFillColorPrimaryBrush") is Brush fg) Foreground = fg;
        if (Application.Current.TryFindResource("ApplicationBackgroundBrush") is Brush bg) Background = bg;

        var surface = new Border
        {
            CornerRadius = new CornerRadius(UiMetrics.R8),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
            ClipToBounds = true
        };
        var outer = new Grid();
        outer.SetResourceReference(Grid.BackgroundProperty, "WindowBg");
        outer.Children.Add(new Border
        {
            Height = 90,
            VerticalAlignment = VerticalAlignment.Top,
            Background = new LinearGradientBrush(Color.FromArgb(90, 46, 125, 209), Color.FromArgb(0, 46, 125, 209), 90)
        });

        var titleBar = new Grid { Height = 44, Margin = new Thickness(24, 0, 16, 0), VerticalAlignment = VerticalAlignment.Top };
        titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleBar.Children.Add(new TextBlock
        {
            Text = "首次启动 · 设置路径",
            FontSize = UiMetrics.F12, Opacity = 0.8, VerticalAlignment = VerticalAlignment.Center
        });
        var close = new Button { Content = "×", ToolTip = "关闭", Padding = new Thickness(0), Width = 32, Height = 32, Background = Brushes.Transparent, BorderThickness = new Thickness(0), FontSize = UiMetrics.F16 };
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        close.Click += (_, _) => DialogResult = false;
        Grid.SetColumn(close, 1);
        titleBar.Children.Add(close);
        titleBar.MouseLeftButtonDown += (_, _) => { try { DragMove(); } catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); } };
        outer.Children.Add(titleBar);

        var panel = new StackPanel { Margin = new Thickness(24, 52, 24, 18) };
        panel.Children.Add(new ContentControl { Content = "选择工作空间", Tag = TryFindResource("Lap12"), Style = TryFindResource("LapHero") as Style });
        panel.Children.Add(new TextBlock
        {
            Text = "已有私服时，请选择安装根目录，工作台会查找已有文件。\n首次使用时，请选择空目录，再到「安装与更新」安装缺少的组件。\n请勿选择官服游戏目录。",
            FontSize = UiMetrics.F12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 10)
        });

        _root = PathRow(panel, "工作空间", out var browse);
        browse.Click += (_, _) => PickFolder(_root, "选择工作空间");
        _root.Text = candidate?.Candidate ?? "";
        _status.Margin = new Thickness(0, 8, 0, 0);
        panel.Children.Add(_status);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0)
        };
        var cancel = new Button { Content = "退出", Height = 32, Width = 84, Margin = new Thickness(0, 0, 8, 0) };
        cancel.Click += (_, _) => DialogResult = false;
        var ok = new Button { Content = "下一步", Height = 32, Width = 96, IsDefault = true };
        if (Application.Current.TryFindResource("TextFillColorPrimaryBrush") is Brush ofg) ok.Foreground = ofg;
        UiKit.ApplyAccent(ok);
        ok.Click += async (_, _) => await TryFinish(panel);
        actions.Children.Add(cancel);
        actions.Children.Add(ok);
        panel.Children.Add(actions);

        outer.Children.Add(panel);
        surface.Child = outer;
        Content = surface;

        Loaded += (_, _) => _root.Focus();
    }

    TextBox PathRow(Panel panel, string caption, out Button browse)
    {
        var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new TextBlock
        {
            Text = caption,
            FontSize = UiMetrics.F12,
            VerticalAlignment = VerticalAlignment.Center
        });
        var box = new TextBox
        {
            MinHeight = 36,
            FontSize = UiMetrics.F12_5,
            Padding = new Thickness(8, 0, 8, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden
        };
        box.TextChanged += (_, _) => box.ToolTip = box.Text;
        Grid.SetColumn(box, 1);
        grid.Children.Add(box);
        browse = new Button { Content = "选取…", Height = 34, Width = 76, Margin = new Thickness(8, 0, 0, 0) };
        Grid.SetColumn(browse, 2);
        grid.Children.Add(browse);
        panel.Children.Add(grid);
        return box;
    }

    void PickFolder(TextBox target, string title)
    {
        var dlg = new OpenFolderDialog { Title = title };
        if (!string.IsNullOrWhiteSpace(target.Text) && Directory.Exists(target.Text.Trim()))
            dlg.InitialDirectory = target.Text.Trim();
        if (dlg.ShowDialog() == true) target.Text = dlg.FolderName;
    }

    async Task TryFinish(Panel panel)
    {
        var root = _root.Text.Trim().Trim('"');
        if (!Path.IsPathFullyQualified(root))
        {
            _status.Text = "请选择完整的工作空间路径。";
            return;
        }
        panel.IsEnabled = false;
        _status.Text = "正在检查工作空间内的客户端和服务端…";
        try
        {
            var cfg = await Task.Run(() =>
            {
                var full = Path.GetFullPath(root);
                Directory.CreateDirectory(full);
                var check = RootResolver.Validate(full);
                if (!check.Ok) throw new IOException(check.Error);
                var result = new AppConfig { Root = full };
                PathService.ResolveWorkspace(result);
                return result;
            });
            if (!IsVisible) return;
            Root = cfg.Root!;
            ClientDir = cfg.ClientRel;
            ServerDir = cfg.ServerRel;
            OfficialDir = cfg.OfficialRoot!;
            DialogResult = true;
        }
        catch (Exception ex) { _status.Text = "工作空间检查失败，" + ex.Message; }
        finally { panel.IsEnabled = true; }
    }
}
