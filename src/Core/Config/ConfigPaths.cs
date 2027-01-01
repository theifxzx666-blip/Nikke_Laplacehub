namespace Laplacehub.Core;

/// <summary>
/// 数据/配置/日志目录的解析规则（B11-P1）。
/// 默认：配置在 `%APPDATA%\Laplacehub`，日志在 `%LOCALAPPDATA%\Laplacehub\logs`；
/// 存在 `portable.txt` 时两者都跟随 exe 目录（便携模式）。
/// 纯函数便于单测；真实路径由 <see cref="ConfigStore"/> 注入。
/// </summary>
public static class ConfigPaths
{
    public const string PortableMarker = "portable.txt";
    public const string ConfigFileName = "Laplacehub.json";

    public static bool IsPortable(string exeDir) =>
        File.Exists(Path.Combine(exeDir, PortableMarker));

    public static string ResolveDataDir(string exeDir, string appDataDir, bool portable) =>
        portable ? exeDir : Path.Combine(appDataDir, "Laplacehub");

    public static string ResolveLogDir(string exeDir, string localAppDataDir, bool portable) =>
        portable ? Path.Combine(exeDir, "logs") : Path.Combine(localAppDataDir, "Laplacehub", "logs");

    public static string[] ReadCandidates(string primary, string fallback, bool portable) =>
        portable ? [primary] : [primary, fallback];

    /// <summary>
    /// 把第一个存在的旧配置搬到目标位置，并把旧文件改名为 `*.migrated-&lt;时间&gt;` 留档。
    /// 目标已存在则不做事；返回被迁移的源路径（没有则为 null）。
    /// </summary>
    public static string? AdoptLegacy(string target, IEnumerable<string> candidates)
    {
        if (File.Exists(target)) return null;

        foreach (var old in candidates)
        {
            if (string.IsNullOrWhiteSpace(old) || !File.Exists(old)) continue;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(old, target, overwrite: false);

                var backup = old + ".migrated-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                try { File.Move(old, backup); }
                catch { /* ignore: 旧文件被占用时保留原样，新配置已写好 */ }

                return old;
            }
            catch
            {
                // 换下一个候选；迁移失败不阻断启动
            }
        }
        return null;
    }
}
