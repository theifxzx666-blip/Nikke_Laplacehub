using System.IO;
using Laplacehub.Services;

namespace Laplacehub.Core;

public enum PathKind { Client, Server, Official }

/// <summary>扫描到的候选目录。<see cref="Kind"/> 决定它是什么，<see cref="Dir"/> 是可以直接写进配置的那一层。</summary>
public sealed record PathHit(PathKind Kind, string Dir, string? Version, string? Detail)
{
    public string Label => Kind switch
    {
        PathKind.Client => "私服客户端",
        PathKind.Server => "EpinelPS 服务端",
        _ => "官服客户端"
    };
}

/// <summary>
/// 换机器时的路径探测：不写死 F:\[Game]\Nikke_Local 这类本机路径，
/// 启动时按「标志文件」在各盘找一遍，找到就填进配置。
///
/// 只认标志文件，不认目录名 —— 旧包叫 NIKKEG、新包叫 NIKKE、改名塞进自建目录、
/// 甚至客户端和服务端平铺在同一层，都要能认出来。这是 2026-12-12 反馈的核心：
/// 「历史装过私服 + EpinelPS，工作台说找不到」。
/// </summary>
public static class PathProbe
{
    /// <summary>客户端标志：有它才算一份完整的客户端。</summary>
    const string ClientMark = @"sail_files\sail_version.dat";

    /// <summary>服务端标志：exe 或「配置 + 存档」两者同时存在（有的包 exe 被改名）。</summary>
    const string ServerExe = "EpinelPS.exe";
    const string ServerConfig = "gameconfig.json";
    const string ServerDb = "db.json";

    static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows", "Program Files", "Program Files (x86)", "ProgramData", "$Recycle.Bin",
        "System Volume Information", "Users", "AppData", "Recovery", "PerfLogs",
        "$WinREAgent", "MSOCache", "Config.Msi", "Windows.old", "node_modules", ".git",
        "packages", "Microsoft", "NVIDIA", "AMD", "Intel", "Temp", "tmp",
        "[AI]Workbuddy", ".pnpm-store",
        // WinXP 时代的兼容 junction：不是真目录，钻进去只会 AccessDenied（2026-12-14 反馈）
        "Documents and Settings", "Application Data", "Local Settings",
        "My Documents", "Cookies", "NetHood", "PrintHood", "Recent", "SendTo",
        "Templates", "Start Menu", "desktop.ini"
    };

    // ---------------------------------------------------------------- 单点判定

    public static bool IsClientDir(string dir) => Exists(Path.Combine(dir, ClientMark));

    public static bool IsServerDir(string dir) =>
        Exists(Path.Combine(dir, ServerExe)) ||
        (Exists(Path.Combine(dir, ServerConfig)) && Exists(Path.Combine(dir, ServerDb)));

    /// <summary>判断一份客户端到底是私服还是官服：旁边/父级有没有 EpinelPS，目录名带不带 NIKKEG。</summary>
    public static bool LooksPrivate(string clientDir)
    {
        var name = Path.GetFileName(clientDir.TrimEnd(Path.DirectorySeparatorChar));
        if (name.Contains("NIKKEG", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("private", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("私服", StringComparison.OrdinalIgnoreCase))
            return true;

        var parent = Path.GetDirectoryName(clientDir);
        if (parent is not null)
        {
            if (IsServerDir(parent)) return true;
            foreach (var sub in SafeDirs(parent, 40))
                if (IsServerDir(sub)) return true;
            if (IsServerDir(Path.Combine(parent, "EpinelPS"))) return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- 扫描

    /// <summary>
    /// 扫各固定盘：先看盘根，再按层往下（默认 2 层）。
    /// 有界：最多 <paramref name="maxDirs"/> 个目录，跳过系统/缓存目录，网络盘不扫。
    /// <paramref name="preferredRoots"/>（2026-12-14）是用户配置/记忆过的目录：
    /// 它们先扫、且允许更深两层 —— 用户的装法千奇百怪，全盘浅扫常常够不着，
    /// 而「重新扫描」在最该扫的地方（自己配的目录）反而只扫两层，等于没扫。
    /// </summary>
    public static List<PathHit> Scan(int maxDepth = 2, int maxDirs = 4000, CancellationToken ct = default,
        IEnumerable<string>? preferredRoots = null, bool includeDrives = true)
    {
        var hits = new List<PathHit>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visited = 0;

        var starts = new List<(string Dir, int Depth)>();
        if (preferredRoots is not null)
            foreach (var p in preferredRoots)
                if (!string.IsNullOrWhiteSpace(p) && Directory.Exists(p))
                    starts.Add((p, maxDepth + 2));
        if (includeDrives)
            foreach (var start in CandidateRoots())
                starts.Add((start, maxDepth));

        foreach (var (start, budget) in starts)
        {
            if (ct.IsCancellationRequested) break;
            var queue = new Queue<(string Dir, int Depth)>();
            queue.Enqueue((start, 0));

            while (queue.Count > 0 && visited < maxDirs)
            {
                if (ct.IsCancellationRequested) break;
                var (dir, depth) = queue.Dequeue();
                visited++;

                AddHits(dir, hits, seen);

                if (depth >= budget) continue;
                foreach (var sub in SafeDirs(dir, 400))
                {
                    if (IsBackupName(sub) || Skip.Contains(Path.GetFileName(sub))) continue;
                    queue.Enqueue((sub, depth + 1));
                }
            }
        }

        // 客户端和服务端在同一个父目录下的，排前面（最可能是用户真正想选的那一对）
        return hits
            .OrderByDescending(h => SameParentScore(h, hits))
            .ThenBy(h => h.Dir.Length)
            .ToList();
    }

    static int SameParentScore(PathHit hit, List<PathHit> all)
    {
        if (hit.Kind == PathKind.Server) return 0;
        var parent = Path.GetDirectoryName(hit.Dir.TrimEnd(Path.DirectorySeparatorChar));
        if (parent is null) return 0;
        return all.Any(h => h.Kind == PathKind.Server && string.Equals(h.Dir, parent, StringComparison.OrdinalIgnoreCase)) ? 2 : 0;
    }

    static void AddHits(string dir, List<PathHit> hits, HashSet<string> seen)
    {
        if (!seen.Add(dir)) return;

        // 备份目录不是可用的安装（EpinelPS.bak-20261211-235437 这种），列出来只会让人点错
        var name = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar));
        if (name.Contains(".bak-", StringComparison.OrdinalIgnoreCase) ||
            name.Contains(".old-", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("backup", StringComparison.OrdinalIgnoreCase))
            return;

        if (IsServerDir(dir))
            hits.Add(new PathHit(PathKind.Server, dir, null, "EpinelPS"));

        if (IsClientDir(dir))
        {
            var version = WorkbenchProbe.ReadClientVersion(Path.Combine(dir, ClientMark)).Version;
            var official = dir.Split(Path.DirectorySeparatorChar).Any(part =>
                part.Equals("official", StringComparison.OrdinalIgnoreCase) || part.Contains("官服"));
            var kind = !official && LooksPrivate(dir) ? PathKind.Client : PathKind.Official;
            hits.Add(new PathHit(kind, dir, version, version is null ? null : "v" + version));
        }
    }

    static IEnumerable<string> CandidateRoots()
    {
        foreach (var d in DriveInfo.GetDrives())
        {
            bool usable;
            try { usable = d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable; }
            catch { usable = false; }
            if (!usable) continue;
            yield return d.RootDirectory.FullName;
        }
    }

    static IEnumerable<string> SafeDirs(string path, int cap)
    {
        var list = new List<string>();
        try
        {
            foreach (var d in Directory.EnumerateDirectories(path))
            {
                if (list.Count >= cap) break;
                // junction / 符号链接不进队列：Documents and Settings 这类兼容跳转
                // 指回 Users，既会 AccessDenied 刷日志，也可能成环把扫描拖死。
                try
                {
                    if ((new DirectoryInfo(d).Attributes & FileAttributes.ReparsePoint) != 0) continue;
                }
                catch { continue; }
                list.Add(d);
            }
        }
        catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }
        return list;
    }

    static bool Exists(string path)
    {
        try { return File.Exists(path); } catch { return false; }
    }

    // ---------------------------------------------------------------- 兼容旧调用

    /// <summary>
    /// 启动期用的轻量探测：只看盘根和它的第一层，不递归。
    /// 找到客户端就返回客户端那一层（旧版本这里返回的是客户端父目录，见 <see cref="RootResolver"/>）。
    /// </summary>
    public static (string? Private, string? Official) Detect()
    {
        string? priv = null, offi = null;

        foreach (var drive in CandidateRoots())
        {
            foreach (var dir in OneLevel(drive))
            {
                if (!IsClientDir(dir)) continue;
                var isPrivate = LooksPrivate(dir);
                if (isPrivate && priv is null) priv = dir;
                else if (!isPrivate && offi is null) offi = dir;
            }
            if (priv is not null && offi is not null) break;
        }

        // 客户端没找到但服务端找到了：把服务端那一层交出去，至少别让用户空手
        if (priv is null)
        {
            foreach (var drive in CandidateRoots())
            {
                foreach (var dir in OneLevel(drive))
                {
                    if (!IsServerDir(dir)) continue;
                    priv = dir;
                    break;
                }
                if (priv is not null) break;
            }
        }

        return (priv, offi);
    }

    static IEnumerable<string> OneLevel(string root)
    {
        yield return root;
        foreach (var d in SafeDirs(root, 600)) yield return d;
    }

    /// <summary>给一段路径找它自己、父级或同级里的客户端目录（含 sail_files 的那一层）。</summary>
    public static string? FindClientNear(string? serverDir)
    {
        if (string.IsNullOrWhiteSpace(serverDir)) return null;
        var dir = serverDir.TrimEnd(Path.DirectorySeparatorChar);
        if (IsClientDir(dir)) return dir;

        var parent = Path.GetDirectoryName(dir);
        if (parent is null) return null;
        if (IsClientDir(parent)) return parent;

        var candidates = SafeDirs(parent, 60).Where(IsClientDir).ToList();
        if (candidates.Count == 0)
        {
            // 也允许客户端在服务端下面一层（少见，但旧包出现过）
            return SafeDirs(dir, 40).FirstOrDefault(IsClientDir);
        }

        // NIKKEG / NIKKE 优先，其余按路径长度取最近
        return candidates.FirstOrDefault(d => Path.GetFileName(d).Contains("NIKKE", StringComparison.OrdinalIgnoreCase))
               ?? candidates.OrderBy(d => d.Length).First();
    }

    /// <summary>给一段路径找它自己或父级里的 EpinelPS 目录（客户端旁边通常就是）。</summary>
    public static string? FindServerNear(string? clientDir)
    {
        if (string.IsNullOrWhiteSpace(clientDir)) return null;
        var dir = clientDir.TrimEnd(Path.DirectorySeparatorChar);
        if (IsServerDir(dir)) return dir;

        var parent = Path.GetDirectoryName(dir);
        if (parent is null) return null;
        if (IsServerDir(parent)) return parent;

        foreach (var sub in SafeDirs(parent, 60))
            if (!IsBackupName(sub) && IsServerDir(sub)) return sub;
        return null;
    }

    /// <summary>EpinelPS.bak-* / *.old-* / backup 都不是可用的服务端目录。</summary>
    static bool IsBackupName(string path)
    {
        var name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar));
        return name.Contains(".bak-", StringComparison.OrdinalIgnoreCase)
            || name.Contains(".old-", StringComparison.OrdinalIgnoreCase)
            || name.Equals("backup", StringComparison.OrdinalIgnoreCase);
    }
}