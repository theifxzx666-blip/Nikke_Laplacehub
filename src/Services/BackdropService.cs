using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Wpf.Ui.Controls;

namespace Laplacehub.Services;

/// <summary>
/// 窗口背景层。FluentWindow 的 Mica 由 DWM 提供，窗口自身必须是透明的；
/// 但 Mica 在 Windows 10、远程桌面会话、部分虚拟机、以及系统关闭「透明效果」时
/// 根本拿不到 —— 此时透明窗口的客户区会退化成纯白，而深色主题的文字是浅色，
/// 于是整窗一片白、什么也看不见。
///
/// 这里统一做「先探测系统能力，再决定毛玻璃还是实色兜底」，所有窗口都走 <see cref="Apply"/>。
/// </summary>
public static class BackdropService
{
    private const int SM_REMOTESESSION = 0x1000;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    private static bool? _probe;

    /// <summary>调试开关：<c>--force-solid</c> 时强制走实色分支，用于在支持 Mica 的机器上验证兜底样式。</summary>
    public static bool ForceSolid { get; set; }

    /// <summary>当前设备能否真正显示出 Mica。</summary>
    public static bool MicaUsable => !ForceSolid && (_probe ??= Probe());

    /// <summary>Windows 10 上 WPF-UI 走 Acrylic 兜底；探测一次缓存。</summary>
    public static bool AcrylicUsable => !ForceSolid && (_acrylicProbe ??= ProbeAcrylic());

    static bool? _acrylicProbe;

    static bool ProbeAcrylic()
    {
        try
        {
            if (GetSystemMetrics(SM_REMOTESESSION) != 0) return false;
            using (var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                if (key?.GetValue("EnableTransparency") is int v && v == 0) return false;
            }
            return WindowBackdrop.IsSupported(WindowBackdropType.Acrylic);
        }
        catch { return false; }
    }

    /// <summary>首选背景类型：Mica → Acrylic → None（实色）。</summary>
    public static WindowBackdropType Preferred =>
        MicaUsable ? WindowBackdropType.Mica :
        AcrylicUsable ? WindowBackdropType.Acrylic :
        WindowBackdropType.None;

    private static bool Probe()
    {
        try
        {
            // Mica 从 Windows 11（build 22000）才有
            if (Environment.OSVersion.Version.Build < 22000) return false;

            // 远程桌面里 DWM 不提供 Mica，调用成功但显示为白色
            if (GetSystemMetrics(SM_REMOTESESSION) != 0) return false;

            // 系统设置关掉「透明效果」时 Mica 不生效
            using (var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                if (key?.GetValue("EnableTransparency") is int v && v == 0) return false;
            }

            return WindowBackdrop.IsSupported(WindowBackdropType.Mica);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>与当前主题匹配的不透明底色，backdrop 不可用时用它铺满窗口。</summary>
    public static SolidColorBrush SolidFill()
    {
        var color = ThemeService.IsDark
            ? Color.FromRgb(0x14, 0x14, 0x18)
            : Color.FromRgb(0xF3, 0xF3, 0xF3);

        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>
    /// 设置窗口背景：能用 Mica 就透明 + Mica，否则实色。
    /// 自定义图片 / 纯色背景的窗口不要调这个方法（它们本来就该是不透明底）。
    /// </summary>
    public static void Apply(FluentWindow window)
    {
        var mode = Preferred;
        if (mode != WindowBackdropType.None)
        {
            window.WindowBackdropType = mode;
            window.Background = Brushes.Transparent;
            return;
        }

        window.WindowBackdropType = WindowBackdropType.None;
        window.Background = SolidFill();
    }

    /// <summary>一行描述当前设备的背景能力，写进日志便于远程排障。</summary>
    public static string Describe()
    {
        string remote = GetSystemMetrics(SM_REMOTESESSION) != 0 ? "yes" : "no";
        return $"build={Environment.OSVersion.Version.Build} remote={remote} " +
               $"mica={Supported(WindowBackdropType.Mica)} acrylic={Supported(WindowBackdropType.Acrylic)} " +
               $"{(ForceSolid ? "[force-solid] " : "")}→ {Preferred switch { WindowBackdropType.Mica => "Mica", WindowBackdropType.Acrylic => "Acrylic", _ => "实色兜底" }}";
    }

    private static string Supported(WindowBackdropType type)
    {
        try { return WindowBackdrop.IsSupported(type) ? "yes" : "no"; }
        catch { return "err"; }
    }
}
