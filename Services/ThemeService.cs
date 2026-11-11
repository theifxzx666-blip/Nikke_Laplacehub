using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace NikkeGm.Services;

/// <summary>
/// 主题与毛玻璃配色。深/浅色切换时，除了让 WPF-UI 换掉控件样式，
/// 还要把面板用的半透明玻璃刷子换成对应色系，否则浅色主题下白字白底看不清。
/// </summary>
public static class ThemeService
{
    public const string Dark = "Dark";
    public const string Light = "Light";
    public const string System = "System";

    /// <summary>当前生效的模式（Dark / Light / System）。</summary>
    public static string Current { get; private set; } = Dark;

    /// <summary>当前实际是深色还是浅色（System 模式下由注册表决定）。</summary>
    public static bool IsDark { get; private set; } = true;

    public static void Apply(string? mode)
    {
        string m = mode is Light or System ? mode : Dark;
        bool dark = m switch
        {
            Light => false,
            System => !OsPrefersLight(),
            _ => true
        };

        var theme = dark ? ApplicationTheme.Dark : ApplicationTheme.Light;

        // SolidFill 依赖 IsDark，必须先定下来再应用主题
        IsDark = dark;
        Current = m;

        // 这里传的 backdrop 会被套到所有窗口上：设备拿不到 Mica 时传 None，
        // 否则 WPF-UI 会把窗口设成「透明 + 不存在的 Mica」→ 整窗纯白。
        var backdrop = BackdropService.MicaUsable ? WindowBackdropType.Mica : WindowBackdropType.None;
        try
        {
            ApplicationThemeManager.Apply(theme, backdrop, true);
        }
        catch
        {
            // 换肤失败不阻塞使用
        }

        ApplyGlass(dark);
    }

    /// <summary>
    /// 玻璃层配色。
    /// 深色主题必须用「深色不透明底 + 白字」，浅色用「白色底 + 黑字」——
    /// 早期是半透明白（深色主题），在亮色壁纸/浅色 Mica 上会被冲成浅灰，
    /// 白字压在上面完全看不清，所以这里一律用高不透明度实色玻璃。
    /// </summary>
    private static void ApplyGlass(bool dark)
    {
        if (Application.Current is null) return;

        var res = Application.Current.Resources;
        res["GlassPanel"] = Brush(dark ? "#E61A1D24" : "#F5FFFFFF");
        res["GlassStrong"] = Brush(dark ? "#F0242831" : "#FFFFFFFF");
        res["GlassBorder"] = Brush(dark ? "#33FFFFFF" : "#1F000000");
        res["GlassHover"] = Brush(dark ? "#3DFFFFFF" : "#FFFFFFFF");

        // 页面内空隙的底色（Mica 透出壁纸时压一层，保证正文对比度）
        res["WindowScrim"] = Brush(dark ? "#D915171B" : "#D9F6F6F8");
    }

    private static SolidColorBrush Brush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    private static bool OsPrefersLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int v) return v == 1;
        }
        catch
        {
            // 读不到就当深色
        }
        return false;
    }
}
