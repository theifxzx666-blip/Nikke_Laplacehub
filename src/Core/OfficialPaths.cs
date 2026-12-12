namespace Laplacehub.Core;

/// <summary>
/// 官服目录归一化：用户可能选到 NIKKE 这一层、它的上一级、或 game 目录。
/// 统一返回「包含 NIKKE 子目录的那一层」（OfficialRoot 的约定），找不到返回 null。
/// </summary>
public static class OfficialPaths
{
    public static string? Normalize(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return null;

        var d = dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        // 选到 parent（里面有 NIKKE\sail_files）→ 直接用
        if (File.Exists(Path.Combine(d, @"NIKKE\sail_files\sail_version.dat"))) return d;

        // 选到 NIKKE 自己（里面有 sail_files 或 Launcher）→ 用父目录
        if (File.Exists(Path.Combine(d, @"sail_files\sail_version.dat")) ||
            File.Exists(Path.Combine(d, @"Launcher\nikke_launcher.exe")))
        {
            return Path.GetDirectoryName(d);
        }

        // 选到 NIKKE 的上一级但结构略不同：只要有 NIKKE 目录就认
        if (Directory.Exists(Path.Combine(d, "NIKKE"))) return d;

        return null;
    }

    public static bool IsValid(string? dir) => Normalize(dir) is not null;
}
