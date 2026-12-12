using System.Security.Cryptography;

namespace Laplacehub.Core;

/// <summary>
/// 纯文件工具：不引用 HttpClient、不碰配置、不依赖 UI。
/// updater 分支（--apply-update / --apply-rollback）只能调用这里的方法，
/// 一旦引到 SelfUpdateDownloader 就会把它的静态构造函数（HttpClient）拉起来，
/// 在配置尚未初始化的裸进程里会抛 TypeInitializationException。
/// </summary>
public static class UpdateFileOps
{
    public static string Sha256File(string path)
    {
        using var sha = SHA256.Create();
        using var fs = File.OpenRead(path);
        var hash = sha.ComputeHash(fs);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
