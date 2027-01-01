using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Laplacehub.Services;

namespace Laplacehub.Core;

/// <summary>客户端补丁唯一判定入口：证书 CA / 启动器版本 / sodium 加密库。</summary>
public static class ClientPatcher
{
    /// <summary>
    /// EpinelPS 服务端内置的 X25519 公钥（base64，与 <c>JsonDb.ServerPublicKey</c> 同一把）。
    /// 客户端 <c>sodium.dll</c> 必须内置同一把，否则两边算出的会话密钥不同 —— 表现为
    /// 「握手成功、第一批 gzip,enc 请求全部 MAC 校验失败」，客户端弹「系统错误」。
    /// </summary>
    public const string ServerPublicKeyBase64 = "04hFDd1e/BOEF2h4b0MdkX2h6W5REeqyW+0r9+eSeh0=";

    /// <summary>官方原版 libsodium 的体积（参考值，仅用于界面提示，不作判据）。</summary>
    public const long OfficialSodiumSize = 462848;
    /// <summary>私服补丁版 libsodium 的体积（参考值，仅用于界面提示，不作判据）。</summary>
    public const long PatchedSodiumSize = 358400;

    /// <summary>客户端 sodium.dll 相对路径。</summary>
    const string SodiumRel = @"NIKKE\game\nikke_Data\Plugins\x86_64\sodium.dll";

    /// <summary>代理 DLL 中嵌的竞技场类名，用来识别 Hook 版 sodium。</summary>
    const string HookMarker = "ChampionArenaSimulatorRunner";
    const string ProxyAsset = "sodium-hook-proxy.dll";
    const string OrigAsset = "sodium-hook-orig.dll";

    public static string SodiumPath(AppConfig cfg) => Path.Combine(ClientManager.Root(cfg), SodiumRel);

    public static async Task<ClientPatchStatus> CheckAsync(AppConfig cfg, ClientManifest? manifest, CancellationToken ct)
    {
        manifest ??= await ClientManager.LoadManifestAsync(cfg, ct);
        return await ClientManager.GetPatchStatusAsync(cfg, manifest, null, ct);
    }

    /// <summary>
    /// 判据不看尺寸（不同构建会变），只看「文件里能不能找到服务端公钥这 32 字节」。
    /// 官方原版 libsodium 里没有这把公钥，命中 0 次；私服补丁版命中 1 次。
    /// 竞技场 Hook 代理本身不含公钥，但它同目录/游戏根目录的 sodium_orig.dll 必须含公钥。
    /// </summary>
    public static bool IsSodiumPatched(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            var want = Convert.FromBase64String(ServerPublicKeyBase64);
            var bytes = File.ReadAllBytes(path);
            if (Contains(bytes, want)) return true;
            return Contains(bytes, Encoding.ASCII.GetBytes(HookMarker)) && HasPairedOriginal(path);
        }
        catch (Exception ex)
        {
            LogService.Current?.Warn("读 sodium.dll 失败：" + ex.Message);
            return false;
        }
    }

    public static bool IsHookSodium(string path)
    {
        try
        {
            return File.Exists(path) &&
                   Contains(File.ReadAllBytes(path), Encoding.ASCII.GetBytes(HookMarker));
        }
        catch { return false; }
    }

    static bool HasPairedOriginal(string sodiumPath)
    {
        try
        {
            var dir = Path.GetDirectoryName(sodiumPath);
            if (string.IsNullOrWhiteSpace(dir)) return false;
            var want = Convert.FromBase64String(ServerPublicKeyBase64);
            var candidates = new List<string> { Path.Combine(dir, "sodium_orig.dll") };
            var gameDir = Path.GetFullPath(Path.Combine(dir, "..", "..", ".."));
            candidates.Add(Path.Combine(gameDir, "sodium_orig.dll"));
            foreach (var c in candidates)
            {
                if (File.Exists(c) && Contains(File.ReadAllBytes(c), want)) return true;
            }
        }
        catch (Exception ex)
        {
            LogService.Current?.Warn("读 sodium_orig.dll 失败：" + ex.Message);
        }
        return false;
    }

    static byte[]? ReadAssetBytes(string fileName)
    {
        var asm = Assembly.GetExecutingAssembly();
        var name = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("." + fileName, StringComparison.OrdinalIgnoreCase));
        if (name is null) return null;
        using var stream = asm.GetManifestResourceStream(name);
        if (stream is null) return null;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// 一次 IO 拿全 sodium.dll 的身份：体积、sha16、公钥命中次数。
    /// 2026-12-12 那次排障卡了三小时，就是因为诊断包里只有「客户端版本号」，
    /// 没有这两个数 —— 两边 DLL 是不是同一把钥匙，肉眼和日志都看不出来。
    /// </summary>
    public static SodiumFingerprint Probe(string path)
    {
        try
        {
            if (!File.Exists(path)) return new SodiumFingerprint(path, false, 0, "-", 0, "缺失");

            var bytes = File.ReadAllBytes(path);
            int hits = CountOf(bytes, Convert.FromBase64String(ServerPublicKeyBase64));
            var sha = Convert.ToHexString(SHA256.HashData(bytes))[..16].ToLowerInvariant();
            var verdict = hits > 0 ? "私服配对版"
                : IsHookSodium(path) && HasPairedOriginal(path) ? "竞技场Hook版（配对）"
                : "官方原版/未配对";
            return new SodiumFingerprint(path, true, bytes.LongLength, sha, hits, verdict);
        }
        catch (Exception ex)
        {
            LogService.Current?.Warn("读 sodium.dll 失败：" + ex.Message);
            return new SodiumFingerprint(path, false, 0, "-", 0, "读取失败：" + ex.Message);
        }
    }

    /// <summary>同一份指纹只写一次日志：状态刷新很频繁，重复写会把日志冲掉。</summary>
    public static void TraceOnce(string line)
    {
        if (string.Equals(line, _lastTrace, StringComparison.Ordinal)) return;
        _lastTrace = line;
        // 只有「不配对」才值得警告，正常的指纹留 Info 便于对账
        if (line.Contains("pubkey_hits=0", StringComparison.Ordinal))
            LogService.Current?.Warn(line, "PATCH-0001", "client sodium fingerprint");
        else
            LogService.Current?.Info(line, "client sodium fingerprint");
    }

    static string? _lastTrace;

    static int CountOf(byte[] haystack, byte[] needle)
    {
        if (needle.Length == 0 || haystack.Length < needle.Length) return 0;
        int count = 0;
        for (int i = 0; i <= haystack.Length - needle.Length; i++)
        {
            if (haystack[i] != needle[0]) continue;
            int j = 1;
            while (j < needle.Length && haystack[i + j] == needle[j]) j++;
            if (j == needle.Length) count++;
        }
        return count;
    }

    public static bool SodiumPatched(AppConfig cfg) => IsSodiumPatched(SodiumPath(cfg));

    public static List<string> Missing(ClientPatchStatus status)
    {
        var list = new List<string>();
        if (!status.CaApplied) list.Add("证书 CA");
        if (!status.LauncherApplied) list.Add("启动器 " + AppConfig.CompatibilityRecord.Default().LauncherVersion);
        if (!status.SodiumApplied) list.Add("sodium 加密库");
        return list;
    }

    public static bool AllApplied(ClientPatchStatus status)
        => status.CaApplied && status.LauncherApplied && status.SodiumApplied;

    /// <summary>
    /// 把客户端 sodium.dll 换成与服务端配对的那份。
    /// 这一步以前没人做：客户端安装/「校验并修复」会把官方原版（462,848 B）放回去，
    /// 而补丁包里只有 CA 与启动器，于是登录后第一批加密包必然 MAC 失败。
    /// 来源优先级：服务端目录 → 程序自带 补丁\sodium.dll → 程序根目录。
    /// </summary>
    public static SodiumFixResult EnsureSodium(AppConfig cfg, Action<string>? log = null)
    {
        var dst = SodiumPath(cfg);

        if (cfg.AceHookEnabled)
        {
            // 主路径：acehook2 负责去 ACE + 进大厅后拉起冠军模拟；sodium 保持普通私服配对版。
            if (File.Exists(dst) && IsSodiumPatched(dst) && !IsHookSodium(dst))
            {
                log?.Invoke("  sodium 加密库已与服务端配对，跳过");
                return new SodiumFixResult(true, "已配对", null);
            }
            var plain = ResolvePlainSodium(cfg);
            if (plain is null)
                return new SodiumFixResult(false,
                    "找不到普通私服配对版 sodium（服务端目录 / 内置 sodium-hook-orig.dll 都没有）。", null);
            return InstallPlainSodium(dst, plain, log);
        }

        if (IsHookSodium(dst) && HasPairedOriginal(dst))
        {
            log?.Invoke("  sodium 竞技场 Hook 已就绪，跳过");
            return new SodiumFixResult(true, "竞技场 Hook 已就绪", null);
        }

        // 关闭 ACE 处理时保留旧路线：sodium 代理在进大厅后拉起 12345（不碰 ACE）。
        var proxy = ReadAssetBytes(ProxyAsset);
        var orig = proxy is not null ? ResolveOriginalSodium(cfg) : null;
        if (proxy is not null && orig is not null)
        {
            var hook = InstallHookSodium(dst, proxy, orig, log);
            if (hook.Ok) return hook;
            log?.Invoke("  Hook 代理没装上，退回普通 sodium：" + hook.Message);
        }

        if (IsSodiumPatched(dst))
        {
            log?.Invoke("  sodium 加密库已与服务端配对，跳过");
            return new SodiumFixResult(true, "已配对", null);
        }

        var src = FindSodiumSource(cfg);
        if (src is null)
        {
            var size = File.Exists(dst) ? new FileInfo(dst).Length : 0;
            var state = size == 0 ? "缺失" : $"{size:N0} B，官方原版";
            return new SodiumFixResult(false,
                $"客户端 sodium.dll {state}，且找不到可用的补丁版（服务端目录 / 补丁\\sodium.dll 都没有）。\r\n" +
                "缺它会「握手成功但登录后第一批加密包全 500」。", null);
        }

        string? bak = null;
        try
        {
            var dir = Path.GetDirectoryName(dst);
            if (dir is not null && !Directory.Exists(dir))
                return new SodiumFixResult(false, "客户端目录不存在：" + dir, null);

            if (File.Exists(dst))
            {
                bak = dst + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                if (!File.Exists(bak)) File.Copy(dst, bak, true);
            }

            File.Copy(src, dst, true);

            if (!IsSodiumPatched(dst))
                return new SodiumFixResult(false, $"复制完成但复核未通过（源：{src}）", bak);

            log?.Invoke($"  sodium 加密库已替换（{Path.GetFileName(Path.GetDirectoryName(src))}\\sodium.dll → 客户端）");
            if (bak is not null) log?.Invoke("  原文件已备份：" + Path.GetFileName(bak));
            return new SodiumFixResult(true, "已替换为与服务端配对的版本", bak);
        }
        catch (Exception ex)
        {
            LogService.Current?.Warn("替换 sodium.dll 失败：" + ex.Message);
            return new SodiumFixResult(false, "替换失败：" + ex.Message, bak);
        }
    }

    static byte[]? ResolvePlainSodium(AppConfig cfg)
    {
        var want = Convert.FromBase64String(ServerPublicKeyBase64);
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(cfg.ServerExePath))
        {
            var serverDir = Path.GetDirectoryName(cfg.ServerExePath);
            if (!string.IsNullOrWhiteSpace(serverDir))
                candidates.Add(Path.Combine(serverDir, "sodium.dll"));
        }
        candidates.Add(Path.Combine(AppContext.BaseDirectory, "补丁", "sodium.dll"));
        candidates.Add(Path.Combine(AppContext.BaseDirectory, "sodium.dll"));
        foreach (var c in candidates)
        {
            try
            {
                if (!File.Exists(c)) continue;
                var bytes = File.ReadAllBytes(c);
                if (Contains(bytes, want) && !Contains(bytes, Encoding.ASCII.GetBytes(HookMarker)))
                    return bytes;
            }
            catch (Exception ex) { LogService.Current?.Warn("读取本地配对库失败，继续检查备用来源：" + ex.Message); }
        }
        var embedded = ReadAssetBytes(OrigAsset);
        return embedded is not null && Contains(embedded, want) ? embedded : null;
    }

    static SodiumFixResult InstallPlainSodium(string dst, byte[] bytes, Action<string>? log)
    {
        string? bak = null;
        try
        {
            var dir = Path.GetDirectoryName(dst);
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                return new SodiumFixResult(false, "客户端目录不存在：" + dir, null);
            if (File.Exists(dst))
            {
                bak = dst + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                if (!File.Exists(bak)) File.Copy(dst, bak, true);
            }
            File.WriteAllBytes(dst, bytes);
            if (IsHookSodium(dst) || !IsSodiumPatched(dst))
                return new SodiumFixResult(false, "复制后复核未通过", bak);
            log?.Invoke("  sodium 加密库已改为普通私服配对版（ACE hook 负责冠军模拟器）");
            if (bak is not null) log?.Invoke("  原文件已备份：" + Path.GetFileName(bak));
            return new SodiumFixResult(true, "已改为普通私服配对版", bak);
        }
        catch (Exception ex)
        {
            LogService.Current?.Warn("替换 sodium.dll 失败：" + ex.Message);
            return new SodiumFixResult(false, "替换失败：" + ex.Message, bak);
        }
    }

    static byte[]? ResolveOriginalSodium(AppConfig cfg)
    {
        var want = Convert.FromBase64String(ServerPublicKeyBase64);
        var src = FindSodiumSource(cfg);
        if (src is not null)
        {
            try
            {
                var bytes = File.ReadAllBytes(src);
                if (Contains(bytes, want)) return bytes;
            }
            catch (Exception ex) { LogService.Current?.Warn("读取本地配对库失败，继续检查备用来源：" + ex.Message); }
        }
        var embedded = ReadAssetBytes(OrigAsset);
        return embedded is not null && Contains(embedded, want) ? embedded : null;
    }

    static SodiumFixResult InstallHookSodium(string dst, byte[] proxy, byte[] orig, Action<string>? log)
    {
        string? bak = null;
        try
        {
            var dir = Path.GetDirectoryName(dst);
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                return new SodiumFixResult(false, "客户端目录不存在：" + dir, null);

            if (File.Exists(dst))
            {
                bak = dst + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                if (!File.Exists(bak)) File.Copy(dst, bak, true);
            }
            File.WriteAllBytes(dst, proxy);

            var origPlugin = Path.Combine(dir, "sodium_orig.dll");
            if (File.Exists(origPlugin))
            {
                var ob = origPlugin + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                if (!File.Exists(ob)) File.Copy(origPlugin, ob, true);
            }
            File.WriteAllBytes(origPlugin, orig);

            var gameDir = Path.GetFullPath(Path.Combine(dir, "..", "..", ".."));
            var origRoot = Path.Combine(gameDir, "sodium_orig.dll");
            if (File.Exists(origRoot))
            {
                var ob = origRoot + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                if (!File.Exists(ob)) File.Copy(origRoot, ob, true);
            }
            File.WriteAllBytes(origRoot, orig);

            if (!IsHookSodium(dst) || !HasPairedOriginal(dst))
                return new SodiumFixResult(false, "安装后复核未通过", bak);

            log?.Invoke("  sodium 竞技场 Hook 已安装（代理 DLL + sodium_orig.dll）");
            if (bak is not null) log?.Invoke("  原文件已备份：" + Path.GetFileName(bak));
            return new SodiumFixResult(true, "已安装竞技场 Hook 代理", bak);
        }
        catch (Exception ex)
        {
            LogService.Current?.Warn("安装 sodium Hook 失败：" + ex.Message);
            return new SodiumFixResult(false, "Hook 安装失败：" + ex.Message, bak);
        }
    }

    static string? FindSodiumSource(AppConfig cfg)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(cfg.ServerExePath))
        {
            var serverDir = Path.GetDirectoryName(cfg.ServerExePath);
            if (!string.IsNullOrWhiteSpace(serverDir))
                candidates.Add(Path.Combine(serverDir, "sodium.dll"));
        }
        candidates.Add(Path.Combine(AppContext.BaseDirectory, "补丁", "sodium.dll"));
        candidates.Add(Path.Combine(AppContext.BaseDirectory, "sodium.dll"));

        foreach (var c in candidates)
            if (IsSodiumPatched(c)) return c;
        return null;
    }

    static bool Contains(byte[] haystack, byte[] needle)
    {
        if (needle.Length == 0 || haystack.Length < needle.Length) return false;
        for (int i = 0; i <= haystack.Length - needle.Length; i++)
        {
            if (haystack[i] != needle[0]) continue;
            int j = 1;
            while (j < needle.Length && haystack[i + j] == needle[j]) j++;
            if (j == needle.Length) return true;
        }
        return false;
    }

    /// <summary>界面用：sodium 三态描述。</summary>
    public static string DescribeSodium(long size)
        => size == 0 ? "未找到"
         : size == OfficialSodiumSize ? $"官方原版 {size:N0}"
         : size == PatchedSodiumSize ? $"补丁版 {size:N0}"
         : $"{size:N0} B";

    public static string SodiumSha16(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(fs))[..16].ToLowerInvariant();
        }
        catch { return "-"; }
    }
}

public sealed record SodiumFixResult(bool Ok, string Message, string? BackupPath);

/// <summary>sodium.dll 的完整身份。判定只认 <paramref name="PubKeyHits"/>，其余字段用于两边对账。</summary>
public sealed record SodiumFingerprint(string Path, bool Exists, long Size, string Sha16, int PubKeyHits, string Verdict)
{
    public string Line => $"sodium exists={Exists} size={Size} sha16={Sha16} pubkey_hits={PubKeyHits} verdict={Verdict}";
}
