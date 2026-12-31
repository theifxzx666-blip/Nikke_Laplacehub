using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using Laplacehub.Services;

namespace Laplacehub.Core;

/// <summary>
/// 客户端启动守护：官服启动器一升级（0.0.6.905 这类），私服这边多半被顺手打回原形——
/// 启动器 exe 被换成官服版、CA 被盖掉、服务端 gameversion 的启动器版本被改写。
/// 三样坏一样就是黑屏 / 连不上 / 卡在登录。
///
/// 935 启动器实测（2026-12-31）：
///  1) exe 带 Authenticode 签名，且启动时校验自身签名；改动 exe 任意字节（哪怕只换内嵌 CA 包）
///     就弹「文件校验失败 (0.2)：…\Launcher\nikke_launcher.exe」并在 5 秒后退出。→ exe 保持官服原样。
///  2) 启动器每次启动都会用内嵌 CA 包重写 <c>Launcher\cacert.pem</c>，之后 HTTP 信任链只认这个文件。
///     所以私服 CA 追加到 <c>Launcher\cacert.pem</c> 后，必须用「只许别人读」的句柄把它锁住
///     （<see cref="HoldCacert"/>），启动器重写失败就不会覆盖，握手走的就是带私服 CA 的那份。
///  3) <c>Launcher\intl_service\intl_cacert.pem</c> 同样在完整性校验里，一律不动。
/// 游戏客户端那份 <c>NIKKE\game\...\intl_cacert.pem</c> 仍按原样追加私服 CA。
///
/// 这里只做两件事：<see cref="Probe"/>（看）、<see cref="Repair"/>（就地修）。
/// 兼容记录里的启动器版本与 CA 内置在 exe 里，断网也能修，不用先拉 830MB 的客户端包；
/// 客户端本体真被官服更新了，回滚走更新页的整包（ClientManager）。
/// </summary>
public static class ClientGuard
{
    /// <summary>从兼容记录读取钉定的启动器版本（如 0.0.6.935）。</summary>
    public static string PinnedLauncherVersion(AppConfig cfg) => cfg.EffectiveCompatibility.LauncherVersion ?? "0.0.6.935";

    /// <summary>内置启动器资源文件名（兼容记录决定）。</summary>
    static string LauncherAsset(AppConfig cfg) => $"launcher-{PinnedLauncherVersion(cfg)}.exe";
    const string CaAsset = "myCA.pem";

    // 935 启动器会校验 Launcher 目录文件的签名/完整性：
    //  · nikke_launcher.exe、intl_service\intl_cacert.pem 一律保持官服原样；
    //  · Launcher\cacert.pem 是启动器自己的信任库，必须带私服 CA，且启动期间要被 HoldCacert 锁住防重写。
    static readonly string[] CaFiles =
    [
        @"NIKKE\game\nikke_Data\Plugins\x86_64\intl_cacert.pem",
        @"Launcher\cacert.pem"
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
        var launcherDrift = launcher is null || !LauncherMatchesAsset(cfg, launcher);

        var ca = NormalizeCa(ReadTextAsset(CaAsset));
        var broken = 0;
        if (ca is not null)
        {
            foreach (var rel in CaFiles)
            {
                var p = Path.Combine(root, rel);
                if (File.Exists(p) && !NormalizeCa(File.ReadAllText(p))!.Contains(ca, StringComparison.Ordinal))
                    broken++;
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
        if (launcher is not null && !LauncherMatchesAsset(cfg, launcher))
        {
            using var asset = OpenAsset(LauncherAsset(cfg));
            if (asset is null) notes.Add($"内置 {PinnedLauncherVersion(cfg)} 启动器读不到，没能修");
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(launcher)!);
                Backup(launcher);
                using var fs = File.Create(launcher);
                asset.CopyTo(fs);
                notes.Add($"启动器已换回 {PinnedLauncherVersion(cfg)}（含私服 CA）");
            }
        }

        var ca = NormalizeCa(ReadTextAsset(CaAsset));
        if (ca is null) notes.Add("内置 CA 读不到，没能补证书");
        else
        {
            foreach (var rel in CaFiles)
            {
                var p = Path.Combine(root, rel);
                if (!File.Exists(p)) continue;
                if (NormalizeCa(File.ReadAllText(p))!.Contains(ca, StringComparison.Ordinal)) continue;
                Backup(p);
                File.AppendAllText(p, "\n" + ca + "\n");
                notes.Add($"{Path.GetFileName(p)} 已补回私服 CA");
            }
        }

        return notes.Count == 0
            ? (false, "启动器与证书都正常，无需修复")
            : (true, string.Join("；", notes));
    }

    static FileStream? _cacertHold;

    /// <summary>
    /// 锁住 <c>Launcher\cacert.pem</c>：句柄以「只共享读」打开，别的进程写/删都会被拒绝。
    /// 935 启动器启动时会用内嵌官服 CA 包重写这个文件，锁住后它写不进去，HTTP 信任链继续用盘上这份
    /// （= 官服 CA + 私服 CA）。返回 false 表示没锁上（文件不存在或已被占用），不影响启动流程。
    /// </summary>
    public static bool HoldCacert(AppConfig cfg)
    {
        ReleaseCacert();
        var root = cfg.ClientRoot;
        if (string.IsNullOrWhiteSpace(root)) return false;
        var path = Path.Combine(root, @"Launcher\cacert.pem");
        if (!File.Exists(path)) return false;
        try
        {
            _cacertHold = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return true;
        }
        catch (Exception ex)
        {
            LogService.Current?.Warn("锁 cacert.pem 失败：" + ex.Message);
            return false;
        }
    }

    public static void ReleaseCacert()
    {
        try { _cacertHold?.Dispose(); } catch (Exception ex) { LogService.Current?.Warn("释放 cacert.pem 锁失败：" + ex.Message); }
        _cacertHold = null;
    }

    /// <summary>启动器是不是钉在兼容记录里的版本（官服的 0.0.6.905 之类一律算漂移）。</summary>
    public static bool IsPinned(string? fileVersion, AppConfig cfg) =>
        !string.IsNullOrWhiteSpace(fileVersion) &&
        fileVersion.Trim().Equals(PinnedLauncherVersion(cfg), StringComparison.OrdinalIgnoreCase);

    /// <summary>当前客户端启动器是否就是内置的补丁版（版本号一致 + 字节与内置资产一致）。</summary>
    public static bool LauncherMatchesAsset(AppConfig cfg) => LauncherMatchesAsset(cfg, cfg.PrivateLauncherPath);

    static bool LauncherMatchesAsset(AppConfig cfg, string? launcher)
    {
        if (string.IsNullOrWhiteSpace(launcher) || !File.Exists(launcher)) return false;
        if (!IsPinned(ReadFileVersion(launcher), cfg)) return false;
        using var asset = OpenAsset(LauncherAsset(cfg));
        if (asset is null) return true;
        try
        {
            using var actual = File.OpenRead(launcher);
            return SHA256.HashData(asset).AsSpan().SequenceEqual(SHA256.HashData(actual));
        }
        catch (Exception ex)
        {
            LogService.Current?.Warn("读启动器摘要失败：" + ex.Message);
            return false;
        }
    }

    static string? NormalizeCa(string? text) => text?.Replace("\r\n", "\n");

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
