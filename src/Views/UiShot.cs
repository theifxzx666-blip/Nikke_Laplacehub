using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Laplacehub.Views;

/// <summary>
/// 窗口截图验收：环境变量 LH_WINDOW_SHOT=&lt;png路径&gt; 时，把窗口渲染成 PNG 后退出进程。
/// 供 `Laplacehub.exe --ui hosts|login` 用 —— 深浅色排版问题截图一眼就能看出来，
/// 不需要真机逐个窗口点开。HostsWindow 有内嵌同款逻辑（要等选优结果），别重复接入。
/// </summary>
public static class UiShot
{
    public static async void Arm(Window window, int delayMs = 700)
    {
        var shot = Environment.GetEnvironmentVariable("LH_WINDOW_SHOT");
        if (string.IsNullOrWhiteSpace(shot)) return;
        await Task.Delay(delayMs);
        try
        {
            Dump(window, shot + ".dump.txt");
            var dpi = VisualTreeHelper.GetDpi(window);
            var bmp = new RenderTargetBitmap(
                Math.Max(1, (int)(window.ActualWidth * dpi.DpiScaleX)),
                Math.Max(1, (int)(window.ActualHeight * dpi.DpiScaleY)),
                dpi.DpiScaleX * 96, dpi.DpiScaleY * 96, PixelFormats.Pbgra32);
            bmp.Render(window);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var fs = File.Create(shot);
            enc.Save(fs);
        }
        catch { /* 验收失败不影响正常使用 */ }

        try { Application.Current.Shutdown(0); } catch { /* ignore */ }
    }

    /// <summary>
    /// 截图模式下的主题资源体检：把关键刷子的实际解析值写进 <c>&lt;png&gt;.dump.txt</c>，
    /// 用于定位「深色下白框白按钮」这类资源解析问题，不碰正常使用路径。
    /// </summary>
    private static void Dump(Window window, string path)
    {
        try
        {
            string[] keys =
            [
                "TextControlBackground", "TextControlForeground", "TextControlPlaceholderForeground",
                "AccentFillColorDefaultBrush", "TextFillColorPrimaryBrush", "TextFillColorSecondaryBrush",
            ];
            var lines = new List<string>
            {
                $"IsDark={Services.ThemeService.IsDark}",
                $"window.Background={window.Background}",
                $"appTheme={Wpf.Ui.Appearance.ApplicationThemeManager.GetAppTheme()}",
                "merged:"
            };
            foreach (var md in Application.Current.Resources.MergedDictionaries)
                lines.Add($"  {md.Source}");

            foreach (var k in keys)
            {
                var v = window.TryFindResource(k);
                lines.Add($"{k} = {v?.GetType().Name ?? "<MISSING>"} {(v is System.Windows.Media.Brush b ? b.ToString() : v)}");
            }
            File.WriteAllLines(path, lines);
        }
        catch { /* 验收诊断失败不影响截图 */ }
    }
}
