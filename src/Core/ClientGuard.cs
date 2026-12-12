using System.Diagnostics;
using System.Reflection;
using Laplacehub.Services;

namespace Laplacehub.Core;

/// <summary>
/// 客户端启动守护：官服启动器一升级（0.0.6.905 这类），私服这边多半被顺手打回原形——
/// 启动器 exe 被换成官服版、<c>intl_cacert.pem</c> 里的私服 CA 被盖掉、服务端 gameversion 的启动器版本被改写。
/// 三样坏一样就是黑屏 / 连不上 / 卡在登录。
///
/// 这里只做两件事：<see cref="Probe"/>（看）、<see cref="Repair"/>（就地修）。
/// 841 启动器和 CA 内置在 exe 里，断网也能修，不用先拉 830MB 的客户端包；
/// 客户端本体真被官服更新了，回滚走更新页的整包（ClientManager）。
/// </summary>
public static class ClientGuard
{
    public const string PinnedLauncherVersion = "0.0.6.841";

    const string LauncherAsset = "launcher-0.0.6.841.exe";
    const string CaAsset = "myCA.pem";

    static readonly string[] CaFiles =
    [
        @"NIKKE\game\nikke_Data\Plugins\x86_64\intl_cacert.pem",
        @"Launcher\intl_service\intl_cacert.pem"
    ];

    /// <summary>漂移探测结果；<see cref="Any"/> 为 false 时什么都不用做。</summary>
    public sealed record Drift(bool LauncherDrift, bool CaDrift, string LauncherVersion, int CaBroken)
    {
        public bool Any => LauncherDrift || CaDrift;
    }

    public static Drift Probe(AppConfig cfg)
    {
        var root = cfg.ClientRoot;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return new Drift(false, false, "", 0);

        var launcher = cfg.PrivateLauncherPath;
        var version = ReadFileVersion(launcher);
        var launcherDrift = launcher is null || !File.Exists(launcher) || !IsPinned(version);

        var ca = ReadTextAsset(CaAsset);
        var broken = 0;
        if (ca is not null)
        {
            foreach (var rel in CaFiles)
            {
                var p = Path.Combine(root, rel);
                if (File.Exists(p) && !File.ReadAllText(p).Contains(ca, StringComparison.Ordinal)) broken++;
            }
        }

        return new Drift(launcherDrift, broken > 0, version ?? "", broken);
    }

    /// <summary>把被官服换掉的启动器 / CA 就地修回来；返回「改了没有」+ 改了什么的说法。</summary>
    public static (bool Changed, string Message) Repair(AppConfig cfg)
    {
        var root = cfg.ClientRoot;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return (false, "客户端目录未定位，跳过启动器修复");

        var notes = new List<string>();

        var launcher = cfg.PrivateLauncherPath;
        if (launcher is not null && (!File.Exists(launcher) || !IsPinned(ReadFileVersion(launcher))))
        {
            using var asset = OpenAsset(LauncherAsset);
            if (asset is null) notes.Add("内置 841 启动器读不到，没能修");
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(launcher)!);
                Backup(launcher);
                using var fs = File.Create(launcher);
                asset.CopyTo(fs);
                notes.Add($"启动器已换回 {PinnedLauncherVersion}");
            }
        }

        var ca = ReadTextAsset(CaAsset);
        if (ca is null) notes.Add("内置 CA 读不到，没能补证书");
        else
        {
            foreach (var rel in CaFiles)
            {
                var p = Path.Combine(root, rel);
                if (!File.Exists(p)) continue;
                if (File.ReadAllText(p).Contains(ca, StringComparison.Ordinal)) continue;
                Backup(p);
                File.AppendAllText(p, "\r\n" + ca + "\r\n");
                notes.Add($"{Path.GetFileName(p)} 已补回私服 CA");
            }
        }

        return notes.Count == 0
            ? (false, "启动器与证书都正常，无需修复")
            : (true, string.Join("；", notes));
    }

    /// <summary>启动器是不是钉在 0.0.6.841（官服的 0.0.6.905 之类一律算漂移）。</summary>
    public static bool IsPinned(string? fileVersion) =>
        !string.IsNullOrWhiteSpace(fileVersion) &&
        fileVersion.Trim().Equals(PinnedLauncherVersion, StringComparison.OrdinalIgnoreCase);

    static string? ReadFileVersion(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try { return FileVersionInfo.GetVersionInfo(path).FileVersion; }
        catch (Exception ex)
        {
            LogService.Current?.Warn("读启动器版本失败：" + ex.Message);
            return null;
        }
    }

    static Stream? OpenAsset(string fileName)
    {
        var asm = Assembly.GetExecutingAssembly();
        var name = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("." + fileName, StringComparison.OrdinalIgnoreCase));
        return name is null ? null : asm.GetManifestResourceStream(name);
    }

    static string? ReadTextAsset(string fileName)
    {
        using var stream = OpenAsset(fileName);
        if (stream is null) return null;
        using var reader = new StreamReader(stream);
        var text = reader.ReadToEnd().Trim();
        return text.Length == 0 ? null : text;
    }

    static void Backup(string path)
    {
        if (!File.Exists(path)) return;
        var bak = path + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
        if (File.Exists(bak)) return;
        File.Copy(path, bak, true);
    }
}
