using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NikkeGm.Services;

/// <summary>
/// 自定义背景图。图片导入后复制到配置目录，避免原文件被移动/删除导致背景丢失；
/// 大图在解码阶段就限制宽度，避免 4K 原图常驻内存。
/// </summary>
public sealed class BackgroundService
{
    private const int MaxDecodeWidth = 2560;

    public static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NikkeGm", "backgrounds");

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
