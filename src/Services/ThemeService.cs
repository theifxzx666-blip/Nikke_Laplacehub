using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace Laplacehub.Services;

/// <summary>
/// 主题与毛玻璃配色。深/浅色切换时，除了让 WPF-UI 换掉控件样式，
/// 还要把面板用的半透明玻璃刷子换成对应色系，否则浅色主题下白字白底看不清。
/// </summary>
public static class ThemeService
{
    /// <summary>纯色背景的默认值（v5 配置与 GmSettings 共用）。</summary>
    public const string DefaultSolidBackground = "#1B1B1F";

    // 日志/状态/单人突袭的固定色（页面不再各自写 hex）
    public const string LogNormal = "#DDE1E6";
    public const string LogOk = "#45B076";
    public const string LogWarn = "#E0A030";
    public const string LogBad = "#D9534F";
    public const string ConvInfo = "#C9C9D1";
    public const string ConvOk = "#6BE39A";
    public const string ConvWarn = "#F0C674";
    public const string ConvBad = "#FF8A8A";
    public const string SoloClear = "#4CC38A";
    public const string SoloOpen = "#E0A458";
    public const string SoloClosed = "#8A8A8A";
    public const string Dark = "Dark";
    public const string Light = "Light";
    public const string System = "System";

    /// <summary>当前生效的模式（Dark / Light / System）。</summary>
    public static string Current { get; private set; } = Dark;

    /// <summary>当前实际是深色还是浅色（System 模式下由注册表决定）。</summary>
    public static bool IsDark { get; private set; } = true;

    public static void Apply(string? mode)
    {
        // 忽略大小写与首尾空白：配置/环境变量里 "light"、"LIGHT" 都要认
        string t = mode?.Trim() ?? "";
        string m = string.Equals(t, Light, StringComparison.OrdinalIgnoreCase) ? Light
                 : string.Equals(t, System, StringComparison.OrdinalIgnoreCase) ? System
                 : Dark;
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
    /// 玻璃层 + 语义色配色。
    /// 深色：深底 + 白字，靠白色叠加建立层次；
    /// 浅色：不能用同一套「白色叠加」逻辑（叠完还是白，卡片与页面糊成一片），
    /// 必须改成「页面底浅灰 + 面板白 + 卡片微灰 + 实色描边」的常规浅色分层。
    /// 文字与状态色同样分两套：浅色下深主题的亮绿/亮黄在白底上对比度不足，要压暗一档。
    /// </summary>
    private static void ApplyGlass(bool dark)
    {
        if (Application.Current is null) return;

        var res = Application.Current.Resources;
        res["GlassPanel"] = Brush(dark ? "#E61A1D24" : "#FAFFFFFF");
        res["GlassStrong"] = Brush(dark ? "#DA242831" : "#DDF5F6F8");
        res["GlassBorder"] = Brush(dark ? "#33FFFFFF" : "#E2E5EA");
        res["GlassHover"] = Brush(dark ? "#3DFFFFFF" : "#F0F2F5");

        // 页面内空隙的底色（Mica 透出壁纸时压一层，保证正文对比度）
        res["WindowScrim"] = Brush(dark ? "#D915171B" : "#EEF0F3");

        // 标题栏：深色保持透明（Mica/背景图透出更有质感）；浅色必须实色，
        // 否则暗色背景图会透到标题栏，把灰字全吞掉
        res["TitleBarBg"] = Brush(dark ? "#66131720" : "#82F7F8FA");

        // 卡片：浅色下用微灰底 + 实色描边，与白色面板拉开一层
        res["CardBg"] = Brush(dark ? "#DB242831" : "#E4F4F6F9");
        res["CardBorder"] = Brush(dark ? "#33FFFFFF" : "#E1E5EA");

        // 应用内弹窗（AppDialog / 标题卡）：深色是深玻璃，浅色是实白卡
        res["DialogBg"] = Brush(dark ? "#F21A1D23" : "#FFFFFF");

        // 独立窗口的整窗底色（一键体检 / 首次运行）：必须实色——这些窗口没有 Mica，
        // 半透明会直接透出桌面或黑底，看起来像另一个软件。
        res["WindowBg"] = Brush(dark ? "#1B1D24" : "#F2F4F7");

        // 警示横幅（环境检查未通过）：深色下用低饱和暖色叠层，浅色下必须给实色浅黄，
        // 半透明黄压在白底上会糊成脏灰
        res["WarnBannerBg"] = Brush(dark ? "#33E2B856" : "#FFF8E6");
        res["WarnBannerBorder"] = Brush(dark ? "#66E2B856" : "#F0DCA8");

        // 文字三级。浅色下不再靠 Opacity 压次要文字——白底上二次衰减会直接糊掉
        res["TextPrimaryBrush"] = Brush(dark ? "#D6D9DE" : "#1B1E23");
        res["TextSecondaryBrush"] = Brush(dark ? "#B0B8C3" : "#434B56");
        res["TextTertiaryBrush"] = Brush(dark ? "#9DA6B3" : "#596473");

        // 状态色：浅色下统一压暗，白底上才够对比
        res["StatusOkBrush"] = Brush(dark ? "#4CC878" : "#1A7F45");
        res["StatusWarnBrush"] = Brush(dark ? "#E2B856" : "#8A5B00");
        res["StatusBadBrush"] = Brush(dark ? "#D65454" : "#B3261E");
        res["StatusIdleBrush"] = Brush(dark ? "#8A8F98" : "#6B7280");
        res["AccentBrush"] = Brush(dark ? "#0078D4" : "#0F6CBD");
        // 强调色淡底：标题栏「离线模式」这类开关态图标按钮的选中底。
        // 深色下白字压在透明蓝上会发灰，所以深浅用不同 alpha
        res["AccentSoft"] = Brush(dark ? "#3D2E7DD1" : "#240F6CBD");

        // 日志级别专用（比状态色更亮/更深一档，小字号也要能扫）
        res["LogInfoBrush"] = Brush(dark ? "#DDE1E6" : "#3A4048");
        res["LogSuccessBrush"] = Brush(dark ? "#62C98C" : "#18794E");
        res["LogWarningBrush"] = Brush(dark ? "#E2B856" : "#8A5B00");
        res["LogErrorBrush"] = Brush(dark ? "#E88A86" : "#B3261E");

        // 系统强调色可能是黑/灰，WPF-UI 的 Primary 按钮会跟着变成一块黑砖。
        // 统一钉成品牌蓝，和启动页「玩私服」同色。
        res["AccentFillColorDefaultBrush"] = Brush(dark ? "#2E7DD1" : "#0F6CBD");
        res["AccentFillColorSecondaryBrush"] = Brush(dark ? "#3A8BDF" : "#115EA3");
        res["AccentFillColorTertiaryBrush"] = Brush(dark ? "#266DB8" : "#0C5394");
        res["AccentTextFillColorPrimaryBrush"] = Brush("#FFFFFF");

        // Appearance="Primary" 的 ui:Button 走的是 AccentButton* 系列（4.3 源码 Button.xaml
        // PRIMARY trigger），同样跟随系统强调色——只覆盖上面的 FillColor 系列按钮仍是灰砖。
        res["AccentButtonBackground"] = Brush(dark ? "#2E7DD1" : "#0F6CBD");
        res["AccentButtonBackgroundPointerOver"] = Brush(dark ? "#3A8BDF" : "#115EA3");
        res["AccentButtonBackgroundPressed"] = Brush(dark ? "#266DB8" : "#0C5394");
        res["AccentButtonForeground"] = Brush("#FFFFFF");
        res["AccentButtonForegroundPointerOver"] = Brush("#FFFFFF");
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
