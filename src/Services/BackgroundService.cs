using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace Laplacehub.Services;

/// <summary>
/// 自定义背景图。图片导入后复制到配置目录，避免原文件被移动/删除导致背景丢失；
/// 大图在解码阶段就限制宽度，避免 4K 原图常驻内存。
///
/// I5 起模糊改成「加载时算一次 + 缓存」：不再给 Image 挂实时 BlurEffect（每帧采样，必卡）。
/// </summary>
public sealed class BackgroundService
{
    private const int MaxDecodeWidth = 2560;

    /// <summary>预模糊解码宽度：先缩到 640，再高斯模糊，最后铺满窗口。</summary>
    private const int BlurDecodeWidth = 640;

    public static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Laplacehub", "backgrounds");

    public static string CacheDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Laplacehub", "cache");

    /// <summary>导入一张背景图，返回复制后的本地路径。</summary>
    public string Import(string sourcePath)
    {
        Directory.CreateDirectory(Dir);

        string ext = Path.GetExtension(sourcePath).ToLowerInvariant();
        if (ext is not (".jpg" or ".jpeg" or ".png" or ".bmp" or ".webp" or ".gif"))
            ext = ".png";

        string dest = Path.Combine(Dir, $"bg-{DateTime.Now:yyyyMMddHHmmss}{ext}");
        File.Copy(sourcePath, dest, overwrite: true);
        return dest;
    }

    /// <summary>加载背景图。文件不存在或损坏时返回 null，调用方应回退到纯色/系统背景。</summary>
    public ImageSource? Load(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;

        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;   // 读完即释放文件句柄
            bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.DecodePixelWidth = MaxDecodeWidth;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 加载「预模糊」背景：先缩到 640 宽，再高斯模糊，渲染成位图并缓存到
    /// <c>%LOCALAPPDATA%\Laplacehub\cache\blur-&lt;hash&gt;.png</c>。换图/改半径才会重算。
    /// 任何一步失败都退回原图，不阻断启动。
    /// </summary>
    public ImageSource? LoadBlurred(string? path, double radius = 18)
    {
        var original = Load(path);
        if (original is null || string.IsNullOrWhiteSpace(path)) return original;

        try
        {
            var info = new FileInfo(path);
            var key = $"{path}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{radius:0.0}";
            var hash = Convert.ToHexString(
                System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(key)))[..12].ToLowerInvariant();

            Directory.CreateDirectory(CacheDir);
            var cache = Path.Combine(CacheDir, $"blur-{hash}.png");
            if (File.Exists(cache) && LoadBitmap(cache) is { } cached) return cached;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.DecodePixelWidth = BlurDecodeWidth;
            bmp.EndInit();
            bmp.Freeze();

            var visual = new DrawingVisual
            {
                Effect = new BlurEffect { Radius = Math.Clamp(radius, 0, 40), KernelType = KernelType.Gaussian }
            };
            using (var dc = visual.RenderOpen())
                dc.DrawImage(bmp, new Rect(0, 0, bmp.PixelWidth, bmp.PixelHeight));

            var rtb = new RenderTargetBitmap(bmp.PixelWidth, bmp.PixelHeight, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(visual);
            rtb.Freeze();

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = File.Create(cache)) encoder.Save(fs);

            return rtb;
        }
        catch
        {
            return original;
        }
    }

    static ImageSource? LoadBitmap(string path)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    public void DeleteIfUnused(string? path, string current)
    {
        if (string.IsNullOrWhiteSpace(path) || path == current) return;
        try
        {
            if (File.Exists(path) && path.StartsWith(Dir, StringComparison.OrdinalIgnoreCase))
                File.Delete(path);
        }
        catch
        {
            // 删不掉就算了，不影响使用
        }
    }
}
