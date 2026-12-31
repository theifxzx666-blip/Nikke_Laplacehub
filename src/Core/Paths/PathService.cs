using System.IO;

namespace Laplacehub.Core;

/// <summary>
/// 路径唯一入口：解析 → 扫描 → 落盘 → 通知。
///
/// 以前向导、设置页、启动自愈、体检各写各的路径，谁都能改配置，谁都不通知别人；
/// 这里把它们收成一处。页面/服务只允许从这里取路径与触发扫描，不再自己拼。
/// （P0 阶段的实现仍是静态服务；I4 接 Hosting 后改为注入实例，接口不变。）
/// </summary>
public static class PathService
{
    /// <summary>路径发生变化（落盘之后触发），供 Shell/启动页/体检刷新。</summary>
    public static event Action? Changed;

    public static AppConfig? Load()
    {
        try { return ConfigStore.Load(); } catch { return null; }
    }

    public static bool IsConfigured(AppConfig? cfg) =>
        cfg is not null && !string.IsNullOrWhiteSpace(cfg.Root) && Directory.Exists(cfg.Root);

    public static bool ClientConfigured(AppConfig cfg) =>
        cfg.ClientRoot is not null && File.Exists(Path.Combine(cfg.ClientRoot, @"sail_files\sail_version.dat"));

    public static bool ServerConfigured(AppConfig cfg) =>
        cfg.ServerExePath is not null && File.Exists(cfg.ServerExePath);

    public static bool OfficialConfigured(AppConfig cfg) =>
        cfg.OfficialRoot is not null && Directory.Exists(cfg.OfficialRoot);

    /// <summary>扫描候选（同步、有界；调用方负责放到后台线程）。</summary>
    public static List<PathHit> Scan(int maxDepth = 2, int maxDirs = 3500, CancellationToken ct = default)
        => PathProbe.Scan(maxDepth, maxDirs, ct);

    /// <summary>
    /// 把一个扫描结果并入配置（纯函数，不落盘，便于测试）。
    /// 规则：工作目录为空就用候选的父目录；客户端/服务端互相在附近时顺手补全；官服只写 OfficialRoot。
    /// </summary>
    public static (AppConfig Config, bool Changed) Apply(AppConfig cfg, PathHit hit)
    {
        var changed = false;

        if (hit.Kind == PathKind.Official)
        {
            if (!string.Equals(cfg.OfficialRoot, hit.Dir, StringComparison.OrdinalIgnoreCase))
            {
                cfg.OfficialRoot = hit.Dir;
                changed = true;
            }
            return (cfg, changed);
        }

        if (string.IsNullOrWhiteSpace(cfg.Root) || !Directory.Exists(cfg.Root))
        {
            var root = Path.GetDirectoryName(hit.Dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (!string.IsNullOrWhiteSpace(root))
            {
                cfg.Root = root;
                changed = true;
            }
        }

        var client = hit.Kind == PathKind.Client ? hit.Dir : null;
        var server = hit.Kind == PathKind.Server ? hit.Dir : null;

        if (client is null && !ClientConfigured(cfg))
            client = PathProbe.FindClientNear(server ?? cfg.ServerDir);
        if (server is null && !ServerConfigured(cfg))
            server = PathProbe.FindServerNear(client ?? cfg.ClientRoot);

        if (!string.IsNullOrWhiteSpace(cfg.Root))
        {
            var (cl, sv) = RootResolver.RelFromDirs(cfg.Root, client ?? cfg.ClientRel, server ?? cfg.ServerRel);
            if (cl != cfg.ClientRel) { cfg.ClientRel = cl; changed = true; }
            if (sv != cfg.ServerRel) { cfg.ServerRel = sv; changed = true; }
        }

        return (cfg, changed);
    }

    /// <summary>采纳一个候选并落盘；返回是否真的改了。</summary>
    public static bool Adopt(PathHit hit, out string note)
    {
        var cfg = Load() ?? new AppConfig();
        var (updated, changed) = Apply(cfg, hit);

        if (!changed)
        {
            note = $"{hit.Label} 已经是 {hit.Dir}，没有改动";
            return false;
        }

        if (!Save(updated, out var error))
        {
            note = error;
            return false;
        }

        note = $"{hit.Label} → {hit.Dir}（工作目录 {updated.Root}）";
        return true;
    }

    public static bool AdoptOfficial(string dir, out string note)
        => Adopt(new PathHit(PathKind.Official, dir, null, null), out note);

    /// <summary>
    /// 启动自愈：已配置工作目录但客户端/服务端/官服有一项不在原位时，扫一次并补写。
    /// 正常机器 3 次文件判断即返回；返回 null 表示无需修复。
    /// </summary>
    public static string? EnsureConfigured()
    {
        var cfg = Load();
        if (cfg?.Root is null || !Directory.Exists(cfg.Root)) return null;
        if (ClientConfigured(cfg) && ServerConfigured(cfg)) return null;
        var before = (cfg.ClientRel, cfg.ServerRel, cfg.OfficialRoot);
        ResolveWorkspace(cfg, searchOtherRoots: true);
        if (before == (cfg.ClientRel, cfg.ServerRel, cfg.OfficialRoot)) return null;
        return Save(cfg, out var error) ? "已更新工作空间内的安装路径" : throw new IOException(error);
    }

    public static void ResolveWorkspace(AppConfig cfg, bool searchOtherRoots = false)
    {
        var root = cfg.Root ?? throw new ArgumentException("请先选择工作空间");
        var hits = PathProbe.Scan(2, 3000, preferredRoots: [root], includeDrives: false);
        string? Unique(PathKind kind)
        {
            var paths = hits.Where(h => h.Kind == kind).Select(h => h.Dir).Take(2).ToArray();
            return paths.Length == 1 ? paths[0] : null;
        }

        var localClient = Unique(PathKind.Client);
        var localServer = Unique(PathKind.Server);
        var localOfficial = Unique(PathKind.Official);
        if (searchOtherRoots && ((!ClientConfigured(cfg) && localClient is null) ||
                                 (!ServerConfigured(cfg) && localServer is null)))
            hits = Scan();
        var client = ClientConfigured(cfg) ? cfg.ClientRoot : localClient ?? Unique(PathKind.Client);
        var server = ServerConfigured(cfg) ? cfg.ServerDir : localServer ?? Unique(PathKind.Server);
        (cfg.ClientRel, cfg.ServerRel) = RootResolver.RelFromDirs(root,
            client ?? cfg.ClientRel, server ?? cfg.ServerRel);
        var official = localOfficial ?? Unique(PathKind.Official);
        if (cfg.OfficialRoot is null || !Directory.Exists(cfg.OfficialRoot))
            cfg.OfficialRoot = official ?? cfg.OfficialRoot ?? Path.Combine(root, "official");
    }

    public static bool Save(AppConfig cfg, out string error)
    {
        error = "";
        if (string.IsNullOrWhiteSpace(cfg.Root))
        {
            error = "工作目录为空，无法保存";
            return false;
        }

        try
        {
            RootResolver.EnsureDirs(cfg.Root);
            var v = RootResolver.Validate(cfg.Root);
            if (!v.Ok)
            {
                error = "工作目录不可写：" + v.Error;
                return false;
            }

            ConfigStore.SetRoot(cfg.Root);
            RootResolver.Remember(cfg.Root);
            ConfigStore.Save(cfg);
            Changed?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            error = "保存路径失败：" + ex.Message;
            return false;
        }
    }

    /// <summary>需要工作目录又没配时，给出可直接展示给用户的一句话。</summary>
    public static string RequireRootMessage =>
        "还没有设置工作目录：请到「设置 → 文件路径」选择，或重新运行首次引导。";
}
