using System.IO;

namespace Laplacehub.Core;

public sealed record RootResolution(string? Root, string? Candidate, string Source, string ClientRel, string ServerRel);

/// <summary>根目录解析：CLI/env → 便携 → 记忆 → 配置/旧布局 → 扫描候选 → null（首次向导）。</summary>
public static class RootResolver
{
    public const string RootFileName = "root.txt";

    public const string DefaultClientRel = @"client\NIKKEG";
    public const string DefaultServerRel = @"server\EpinelPS";

    public static string RememberFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Laplacehub", RootFileName);

    public static (bool Ok, string Error) Validate(string? root)
    {
        if (string.IsNullOrWhiteSpace(root)) return (false, "路径为空");
        try
        {
            if (!Directory.Exists(root)) return (false, "目录不存在");
            var probe = Path.Combine(root, ".wprobe-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "probe");
            File.Delete(probe);
            Directory.CreateDirectory(Path.Combine(root, "data"));
            return (true, "");
        }
        catch (Exception ex)
        {
            return (false, "不能写入：" + ex.Message);
        }
    }

    public static RootResolution Resolve(AppConfig? cfg = null)
    {
        var args = Environment.GetCommandLineArgs();
        var ri = Array.FindIndex(args, a => a.Equals("--root", StringComparison.OrdinalIgnoreCase));
        if (ri >= 0 && ri + 1 < args.Length)
        {
            if (Validate(args[ri + 1]).Ok) return New(args[ri + 1], "cli");
            LogBad("cli", args[ri + 1]);
        }

        var env = Environment.GetEnvironmentVariable("LAPLACEHUB_HOME");
        if (!string.IsNullOrWhiteSpace(env))
        {
            if (Validate(env).Ok) return New(env, "env");
            LogBad("env", env);
        }

        var exe = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        if (File.Exists(Path.Combine(exe, "portable.txt")) || Directory.Exists(Path.Combine(exe, "data")))
        {
            if (Validate(exe).Ok) return New(exe, "portable");
            LogBad("portable", exe);
        }

        try
        {
            if (File.Exists(RememberFile))
            {
                var remembered = File.ReadAllText(RememberFile).Trim().Trim('"');
                if (Validate(remembered).Ok) return New(remembered, "remembered");
                LogBad("remembered", remembered);
                try { File.Move(RememberFile, RememberFile + ".bad-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), true); } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
            }
        }
        catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }

        if (cfg is not null)
        {
            if (!string.IsNullOrWhiteSpace(cfg.Root))
            {
                if (Validate(cfg.Root).Ok)
                    return new RootResolution(cfg.Root, null, "config", cfg.ClientRel, cfg.ServerRel);
                LogBad("config", cfg.Root);
            }
            if (!string.IsNullOrWhiteSpace(cfg.LegacyPrivateRoot))
            {
                var (root, client, server) = DeriveOld(cfg.LegacyPrivateRoot);
                if (Validate(root).Ok) return new RootResolution(root, null, "legacy", client, server);
                LogBad("legacy", root);
            }
        }

        // 扫描只做「盘根 + 第一层」，不递归：启动期不能为了找路径把盘翻一遍。
        var (priv, _) = PathProbe.Detect();
        if (!string.IsNullOrWhiteSpace(priv))
        {
            var (root, clientRel, serverRel) = Compose(priv, PathProbe.FindServerNear(priv));
            return new RootResolution(null, root, "scan", clientRel, serverRel);
        }

        return new RootResolution(null, null, "none", DefaultClientRel, DefaultServerRel);
    }

    static RootResolution New(string root, string source) =>
        new(root, null, source, DefaultClientRel, DefaultServerRel);

    /// <summary>
    /// 从扫到的一个目录推「工作目录 + 客户端 + 服务端」。
    /// 传进来的是客户端就取它的父目录当工作目录；只扫到服务端就用服务端的父目录。
    /// </summary>
    public static (string Root, string ClientRel, string ServerRel) Compose(string anchorDir, string? otherDir)
    {
        var anchor = anchorDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (PathProbe.IsClientDir(anchor))
        {
            var root = Path.GetDirectoryName(anchor) ?? anchor;
            var server = otherDir ?? PathProbe.FindServerNear(anchor);
            return (root, Normalize(root, anchor, DefaultClientRel), Normalize(root, server, DefaultServerRel));
        }

        var serverRoot = Path.GetDirectoryName(anchor) ?? anchor;
        // 注意：不能拿 FindServerNear 当客户端用 —— 它对自己会返回自己
        var client = otherDir ?? PathProbe.FindClientNear(anchor);
        return (serverRoot, Normalize(serverRoot, client, DefaultClientRel), Normalize(serverRoot, anchor, DefaultServerRel));
    }

    /// <summary>
    /// 从「客户端目录 + 服务端目录 + 工作目录」算出一组相对路径。
    /// 在根目录下的存相对路径（整体搬走不坏），在根目录外的存绝对路径
    /// （<see cref="Path.Combine(string,string)"/> 遇到绝对路径会直接采用它）。
    /// </summary>
    public static (string ClientRel, string ServerRel) RelFromDirs(string root, string? clientDir, string? serverDir)
    {
        var client = Normalize(root, clientDir, DefaultClientRel);
        var server = Normalize(root, serverDir, DefaultServerRel);
        return (client, server);
    }

    public static string Normalize(string root, string? dir, string fallback)
    {
        if (string.IsNullOrWhiteSpace(dir)) return fallback;
        var full = dir.Trim().Trim('"').TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (full.Length == 0) return fallback;

        var rootFull = root.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (full.Length > rootFull.Length &&
            full.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return full[(rootFull.Length + 1)..];
        return full;
    }

    /// <summary>根目录建议值：客户端/服务端都在同一个父目录时就用它，否则用用户主目录下 Laplacehub。</summary>
    public static string SuggestRoot(string? clientDir, string? serverDir)
    {
        if (!string.IsNullOrWhiteSpace(clientDir) && !string.IsNullOrWhiteSpace(serverDir))
        {
            var a = Path.GetDirectoryName(clientDir.TrimEnd(Path.DirectorySeparatorChar));
            var b = Path.GetDirectoryName(serverDir.TrimEnd(Path.DirectorySeparatorChar));
            if (a is not null && b is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
                return a;
        }
        if (!string.IsNullOrWhiteSpace(clientDir))
            return Path.GetDirectoryName(clientDir.TrimEnd(Path.DirectorySeparatorChar))
                   ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Laplacehub");

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Laplacehub");
    }

    /// <summary>
    /// 旧布局推导。旧版本只有 PrivateRoot，客户端固定 NIKKEG、服务端固定 EpinelPS；
    /// 现在按标志文件判，改名/平铺的目录也能对上。
    /// </summary>
    public static (string Root, string ClientRel, string ServerRel) DeriveOld(string old)
    {
        old = old.TrimEnd(Path.DirectorySeparatorChar);

        if (PathProbe.IsClientDir(old))
        {
            var parent = Path.GetDirectoryName(old) ?? old;
            var server = PathProbe.FindServerNear(old);
            return (parent, Path.GetFileName(old), Normalize(parent, server, "EpinelPS"));
        }

        // 传进来的是父目录：下面找客户端
        var clientDir = Path.Combine(old, "NIKKEG");
        if (!PathProbe.IsClientDir(clientDir))
        {
            try
            {
                clientDir = Directory.EnumerateDirectories(old)
                    .FirstOrDefault(PathProbe.IsClientDir) ?? clientDir;
            }
            catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
        }

        if (PathProbe.IsClientDir(clientDir))
        {
            var server = PathProbe.FindServerNear(clientDir);
            return (old, Path.GetFileName(clientDir), Normalize(old, server, "EpinelPS"));
        }

        return (old, "NIKKEG", "EpinelPS");
    }

    public static void EnsureDirs(string root)
    {
        foreach (var dir in new[] { "data", "client", "server", "cache" })
            Directory.CreateDirectory(Path.Combine(root, dir));
    }

    public static void Remember(string root)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(RememberFile)!);
            File.WriteAllText(RememberFile, root);
        }
        catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
    }

    /// <summary>目录按相对/绝对两种写法解析回完整路径，供设置页显示。</summary>
    public static string? Absolute(string? root, string? rel) =>
        string.IsNullOrWhiteSpace(rel) ? null
        : Path.IsPathRooted(rel) ? rel
        : string.IsNullOrWhiteSpace(root) ? rel
        : Path.Combine(root, rel);

    static void LogBad(string source, string? root)
    {
        try
        {
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "laplacehub-root-invalid.log"),
                $"{DateTime.Now:O} source={source} root={root} reason={Validate(root).Error}\r\n");
        }
        catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
    }
}
