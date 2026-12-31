namespace Laplacehub.Core;

/// <summary>
/// 客户端「补丁库」状态。<c>com.shiftup.patch</c> 是资源实体的落盘位置 ——
/// 这个包自带的 <c>NIKKE\game</c> 只有引擎和最小资源（约 1.1 GB），
/// 完整资源（约 27.7 GB）是首次进入时由补丁库从官方 CDN 边下边插的。
///
/// 2026-12-13 那台机器上，用户看到进度页停着不动、磁盘不见涨（其实在涨），
/// 差点当成故障去重启客户端。重启一次就要重跑规划、重下，等于白等两小时。
/// 所以在「玩私服」时把这件事说清楚，比事后解释有用。
/// </summary>
public static class ClientResourceState
{
    /// <summary>首次安装要下载的量级（字节）。2026-12-13 实测 downloadBytes=29,797,761,783。</summary>
    public const long FirstRunBytes = 29_797_761_783;

    public sealed record State(
        string? StorePath,
        bool Found,
        long Bytes,
        int Files,
        long FreeBytes,
        string Verdict);

    /// <summary>
    /// 找补丁库。客户端根的布局有好几种（Unity 可能直接在 ClientRoot 下，
    /// 也可能在 NIKKE 子目录旁边），逐个试，找不到就返回 null 而不是瞎猜。
    /// </summary>
    public static string? StorePath(AppConfig cfg)
    {
        var candidates = new List<string>();
        void Add(string? root)
        {
            if (string.IsNullOrWhiteSpace(root)) return;
            candidates.Add(Path.Combine(root, "Unity", "com_proximabeta_NIKKE", "com.shiftup.patch"));
            candidates.Add(Path.Combine(root, "NIKKE", "Unity", "com_proximabeta_NIKKE", "com.shiftup.patch"));
        }

        Add(ClientManager.Root(cfg));
        Add(cfg.PrivateRoot);

        return candidates.FirstOrDefault(Directory.Exists);
    }

    /// <summary>
    /// 竞技场 Hook 的 PatchSession 会按 Application.persistentDataPath 找
    /// <c>com_proximabeta\NIKKE\com.shiftup.patch</c>；这里把它软链到真正的补丁库。
    /// 只替换「空目录」或已指向同一目标的 junction，不碰用户已有实数据。
    /// </summary>
    public static (bool Ok, string Message) EnsureLocalLowLink(AppConfig cfg)
    {
        var store = StorePath(cfg);
        if (string.IsNullOrWhiteSpace(store))
            return (false, "未找到补丁库，跳过 LocalLow 软链");

        var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(user))
            return (false, "拿不到 UserProfile，跳过 LocalLow 软链");

        var local = Path.Combine(user, "AppData", "LocalLow", "com_proximabeta", "NIKKE", "com.shiftup.patch");
        try
        {
            var parent = Path.GetDirectoryName(local)!;
            Directory.CreateDirectory(parent);
            var di = new DirectoryInfo(local);
            if (di.Exists)
            {
                if (di.LinkTarget is not null)
                {
                    if (string.Equals(Path.GetFullPath(di.LinkTarget).TrimEnd('\\'), Path.GetFullPath(store).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                        return (true, "LocalLow 补丁库软链已就绪");
                }
                else if (Directory.EnumerateFileSystemEntries(local).Any())
                {
                    return (false, "LocalLow 补丁库目录非空且不是软链，未改动：" + local);
                }
                else
                {
                    Directory.Delete(local, recursive: false);
                }
            }

            var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe",
                $"/c mklink /J \"{local}\" \"{store}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = parent
            };
            using var p = System.Diagnostics.Process.Start(psi);
            if (p is null) return (false, "创建 LocalLow 软链失败：无法启动 mklink");
            p.WaitForExit(5000);
            if (!Directory.Exists(local))
                return (false, "创建 LocalLow 软链失败：" + (p.StandardError.ReadToEnd().Trim()));
            return (true, "已把 LocalLow 补丁库软链到真实资源目录");
        }
        catch (Exception ex)
        {
            return (false, "LocalLow 软链失败：" + ex.Message);
        }
    }

    public static State Probe(AppConfig cfg)
    {
        var path = StorePath(cfg);
        if (path is null)
            return new State(null, false, 0, 0, 0, "没找到补丁库（客户端可能还没初始化过一次）");

        long bytes = 0;
        var files = 0;
        try
        {
            foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                try { bytes += new FileInfo(f).Length; files++; }
                catch { /* ignore: 正在写入的文件读不到大小，跳过 */ }

                // 满装后目录里可能上万个小文件；这条只用来判断「空 / 半满 / 满」，
                // 数到 20000 就够定性了，不值得为它把界面卡住。
                if (files >= 20_000) break;
            }
        }
        catch { /* ignore: 目录枚举失败按 0 处理，不影响主流程 */ }

        long free = 0;
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (!string.IsNullOrWhiteSpace(root)) free = new DriveInfo(root).AvailableFreeSpace;
        }
        catch { /* ignore: 网络盘/权限不足时拿不到剩余空间 */ }

        var verdict = bytes == 0
            ? $"首次进入会从官方 CDN 下载约 {FirstRunBytes / 1024d / 1024 / 1024:0.#} GB 资源，进度页会停留很久（约 1~2 小时），期间别关客户端"
            : $"已有 {bytes / 1024d / 1024 / 1024:0.##} GB 资源（{files} 个文件）";

        return new State(path, true, bytes, files, free, verdict);
    }

    /// <summary>
    /// 给「玩私服」日志用的提示行。没事就返回 null，避免每次点都刷一句废话。
    /// 磁盘不够是硬故障：下载 28 GB + 就地插入 28 GB，需要约 60 GB 余量。
    /// </summary>
    public static string? Notice(AppConfig cfg)
    {
        if (ClientManager.Root(cfg).Length == 0) return null;

        var s = Probe(cfg);
        if (!s.Found) return null;

        var parts = new List<string>();
        if (s.Bytes == 0)
            parts.Add(s.Verdict);
        else if (s.Bytes < FirstRunBytes / 2)
            parts.Add($"资源只下了 {s.Bytes / 1024d / 1024 / 1024:0.##} GB（完整约 28 GB），客户端会自动续传，别手动删目录");

        if (s.FreeBytes > 0 && s.FreeBytes < 60L * 1024 * 1024 * 1024)
            parts.Add($"该磁盘只剩 {s.FreeBytes / 1024d / 1024 / 1024:0.#} GB，首次安装同时要放下载包和就地插入（约需 60 GB），先腾空间");

        return parts.Count == 0 ? null : string.Join("；", parts);
    }
}
