using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using Laplacehub.Services;

namespace Laplacehub.Core;

public sealed class ServerManifest
{
    public int Schema { get; set; }
    public string Product { get; set; } = "";
    public string Version { get; set; } = "";
    public long TotalSize { get; set; }
    public string Sha256 { get; set; } = "";
    public string ExtractTo { get; set; } = @"server\EpinelPS";
    public string DefaultAccount { get; set; } = "";
    public string DefaultPassword { get; set; } = "";
    public List<string> KeepExisting { get; set; } = new();
    public List<ClientPart> Parts { get; set; } = new();
    public List<string> Mirrors { get; set; } = new();

    /// <summary>
    /// 下载源改写规则（主源 → 备用源）。此前 <see cref="Mirrors"/> 是死字段——分卷安装只传 Parts，
    /// 从不读镜像；现在由 <see cref="MirrorRules"/> 展开，逐卷生效。
    /// </summary>
    public List<MirrorRule> MirrorRules { get; set; } = new();
}

public enum ServerPackageStatus { NotInstalled, Installed, UpdateAvailable, Unknown }

public sealed record ServerPackageState(
    ServerPackageStatus Status,
    string? LocalVersion,
    string TargetVersion,
    string? Error,
    ServerManifest? Manifest,
    bool Managed);

/// <summary>私服服务端整包安装/重装；下载复用 ClientManager 的分卷下载+整包校验。</summary>
public static class ServerPackageManager
{
    /// <summary>重装/更新时必须保留的本机文件（B16）。除 manifest 的 keepExisting 外，这些永远从备份还原。</summary>
    public static readonly string[] BuiltInKeep =
    {
        "db.json", "epinelps.db",
        "gamecommon.json", "appsettings.json", "appsettings.Development.json",
        "log4net.config", "site.pfx", "serverselectorsettings.json",
        "myCA.pem", "myCA.pfx"
    };

    static readonly HttpClient Http = new(NetProxy.Handler()) { Timeout = TimeSpan.FromMinutes(30) };
    static readonly JsonSerializerOptions JsonOpt = new() { PropertyNameCaseInsensitive = true };

    /// <summary>服务端目录；没配置时返回空串（不再兜底到某台机器的盘符）。</summary>
    public static string Root(AppConfig cfg) => cfg.ServerDir ?? "";

    public static async Task<ServerManifest> LoadManifestAsync(AppConfig cfg, CancellationToken ct)
    {
        var urls = MirrorRules.Urls(cfg.ServerManifestUrl, cfg.ServerManifestUrls);
        if (urls.Count == 0) throw new InvalidOperationException("ServerManifestUrl 未配置");

        // 多个源逐个试：Gitee raw 副本在前，GitHub 兜底。任何一个 404/超时都只换下一条，
        // 不能像以前那样一条源失败就把整页判成「服务端状态未知」。
        Exception? last = null;
        ServerManifest? best = null;
        foreach (var url in urls)
        {
            string text;
            try
            {
                if (SelfUpdateChecker.TryLocalPath(url, out var path)) text = await System.IO.File.ReadAllTextAsync(path, ct);
                else
                {
                    using var resp = await Http.GetAsync(url, ct);
                    resp.EnsureSuccessStatusCode();
                    text = await resp.Content.ReadAsStringAsync(ct);
                }

                // Gitee raw 副本可能带 BOM；JsonSerializer 见到 U+FEFF 会直接报错
                var m = JsonSerializer.Deserialize<ServerManifest>(RemoteTextLoader.StripBom(text), JsonOpt)
                        ?? throw new InvalidOperationException("server-manifest.json 解析失败");

                // 同客户端：镜像副本可能滞后，取版本高的那份，避免「Gitee 副本没更新 → 显示已装最新」
                if (best is null || CompareVersion(m.Version, best.Version) > 0) best = m;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { last = ex; }
        }

        if (best is not null) return best;
        throw new InvalidOperationException($"server-manifest.json 获取失败（{urls.Count} 个源都不可用）：{last?.Message}", last);
    }

    public static async Task<ServerPackageState> CheckAsync(AppConfig cfg, CancellationToken ct)
    {
        try
        {
            var m = await LoadManifestAsync(cfg, ct);

            if (!PathService.IsConfigured(cfg) || cfg.ServerDir is null)
                return new ServerPackageState(ServerPackageStatus.Unknown, null, m.Version, PathService.RequireRootMessage, m, false);

            // 服务端版本按 stamp → gameconfig → exe 取，不再拿客户端那份 TargetVersion 顶替
            var versioned = VersionService.ReadServer(cfg);
            var local = versioned.Version;
            var exe = cfg.ServerExePath;
            var managed = File.Exists(Path.Combine(Root(cfg), ".laplacehub-server.json"));
            if (exe is null || !File.Exists(exe))
                return new ServerPackageState(ServerPackageStatus.NotInstalled, local, m.Version, versioned.Error, m, managed);

            var status = string.Equals(local, m.Version, StringComparison.OrdinalIgnoreCase)
                ? ServerPackageStatus.Installed : ServerPackageStatus.UpdateAvailable;
            return new ServerPackageState(status, local, m.Version, null, m, managed);
        }
        catch (Exception ex)
        {
            // 清单拉不到 ≠ 没安装：如实标记 Unknown，界面显示错误而不是「未安装」
            return new ServerPackageState(ServerPackageStatus.Unknown, null, "?", ex.Message, null, false);
        }
    }

    public static void MarkManaged(AppConfig cfg, string version, string account)
    {
        var target = Root(cfg);
        Directory.CreateDirectory(target);
        WriteStamp(target, new ServerManifest { Version = version, DefaultAccount = account });
    }

    public static async Task<(string? Version, string? Account, string? Error)> VerifyAsync(AppConfig cfg, CancellationToken ct)
    {
        try
        {
            var m = await LoadManifestAsync(cfg, ct);
            var exe = cfg.ServerExePath;
            if (exe is null || !File.Exists(exe)) return (null, m.DefaultAccount, "缺少 EpinelPS.exe");
            var target = VersionService.ReadServer(cfg).Version;
            if (string.IsNullOrWhiteSpace(target)) return (null, m.DefaultAccount, "gameconfig.json / 安装戳 都读不到版本");
            return (target, m.DefaultAccount, null);
        }
        catch (Exception ex) { return (null, null, ex.Message); }
    }

    /// <summary>安装失败且目标目录没有 EpinelPS.exe 时，把最近一次 .bak-* 备份还原回正式目录。</summary>
    public static void RestoreLatestBackup(AppConfig cfg)
    {
        var target = Root(cfg);
        if (string.IsNullOrWhiteSpace(target)) return;
        if (File.Exists(Path.Combine(target, "EpinelPS.exe"))) return;

        var parent = Path.GetDirectoryName(target);
        if (string.IsNullOrWhiteSpace(parent) || !Directory.Exists(parent)) return;

        var pattern = Path.GetFileName(target) + ".bak-*";
        var bak = Directory.GetDirectories(parent, pattern)
            .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        if (bak is null) return;

        try
        {
            if (Directory.Exists(target)) Directory.Delete(target, true);
            Directory.Move(bak, target);
            LogService.Current?.Info("服务端安装失败，已还原备份：" + target, "server backup restored");
        }
        catch (Exception ex) { LogService.Current?.Warn("还原服务端备份失败：" + ex.Message); }
    }
    public static async Task InstallAsync(AppConfig cfg, ServerManifest m, IProgress<SelfUpdateProgress>? progress,
        Action<LauncherLogLevel, string, string, string>? log, CancellationToken ct, string? localZip = null, bool verifyFeatures = false)
    {
        var zip = localZip ?? await ClientManager.DownloadPartsAsync(new ClientArtifact
        {
            Size = m.TotalSize,
            Sha256 = m.Sha256,
            Parts = m.Parts
        }, "server-" + m.Version, log, progress, ct, m.MirrorRules);

        using var keepPackageOpen = File.OpenRead(zip);
        if (localZip is not null &&
            (string.IsNullOrWhiteSpace(m.Sha256) || !string.Equals(
                SelfUpdateDownloader.Sha256File(zip), m.Sha256, StringComparison.OrdinalIgnoreCase)))
            throw new EnvException("UPD-2100 本地 ZIP 与当前服务端发布清单的 SHA-256 不一致");

        if (verifyFeatures)
            await Task.Run(() => ServerFeaturePatches.VerifyPackage(zip, row =>
                log?.Invoke(LauncherLogLevel.Normal, "UPD-2100", "..",
                    $"[服务端补丁] {row.Patch.Id} {row.Patch.Name} · 包内预检 {row.Status} · {row.Detail}")), ct);
        ct.ThrowIfCancellationRequested();

        var target = Root(cfg);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");

        // 配置历史遗留：ServerRel 指向 EpinelPS.bak-*；先停服务端、恢复成 EpinelPS 再装，
        // 否则会往备份目录里再套一层备份，重装永远失败（文件被运行中的 EpinelPS 占用）。
        if (cfg.Root is not null && cfg.ServerRel?.Contains(".bak-", StringComparison.OrdinalIgnoreCase) == true)
        {
            var fixedDir = Path.Combine(cfg.Root, "EpinelPS");
            var stopped = ServerProcess.Stop(target);
            if (stopped > 0) log?.Invoke(LauncherLogLevel.Normal, "UPD-5010", "..", $"已停止运行中的服务端（{stopped} 个进程）");
            try
            {
                if (!Directory.Exists(fixedDir) && Directory.Exists(target)) Directory.Move(target, fixedDir);
                cfg.ServerRel = "EpinelPS";
                ConfigStore.Save(cfg);
                target = fixedDir;
                log?.Invoke(LauncherLogLevel.Success, "UPD-5010", "OK", "服务端目录已从备份恢复为 EpinelPS");
            }
            catch (Exception ex)
            {
                log?.Invoke(LauncherLogLevel.Warn, "UPD-5010", "WRN", "服务端目录无法从备份恢复：" + ex.Message);
            }
        }

        // 目标目录不存在但旁边有备份：先把最近备份放回来，保证 db.json 能被 BuiltInKeep 保留
        if (cfg.Root is not null && !Directory.Exists(target))
        {
            var nearest = Directory.Exists(cfg.Root)
                ? Directory.GetDirectories(cfg.Root, "EpinelPS.bak-*").OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase).FirstOrDefault()
                : null;
            if (nearest is not null)
            {
                try { Directory.Move(nearest, target); log?.Invoke(LauncherLogLevel.Normal, "UPD-5010", "..", "已把最近的服务端备份放回 EpinelPS"); }
                catch { /* ignore: 还原失败就按全新安装处理 */ }
            }
        }

        ServerProcess.Stop(target);
        string? bak = null;

        // 0 字节的 epinelps.db 不是存档，是服务端启动崩过、SQLite 在「库不存在」时开出来的空壳。
        // 它在 BuiltInKeep 里，若照常保留，新包带的种子库永远进不来 —— 崩过的机器点「修复」也起不来。
        // 判据只认「文件在且长度 0」：真有内容的库（启动成功过）一律保留。
        var emptyDb = Path.Combine(target, "epinelps.db");
        var dropEmptyDb = IsEmptyDbFile(emptyDb);
        if (dropEmptyDb)
            log?.Invoke(LauncherLogLevel.Warn, "UPD-5010", "WRN",
                "现有 epinelps.db 是 0 字节空壳（上次启动失败留下的），将换成包内的种子库");

        if (Directory.Exists(target))
        {
            bak = target + ".bak-" + stamp;
            log?.Invoke(LauncherLogLevel.Normal, "UPD-5010", "..", "备份现有服务端 → " + bak);
            await Task.Run(() => BackupDir(target, bak), ct);
        }

        var stage = Path.Combine(Path.GetTempPath(), "Laplacehub-update", "server-extract-" + m.Version);
        if (Directory.Exists(stage)) Directory.Delete(stage, true);
        await Task.Run(() => ExtractZip(zip, stage), ct);
        var source = Directory.Exists(Path.Combine(stage, "EpinelPS")) &&
                     File.Exists(Path.Combine(stage, "EpinelPS", "EpinelPS.exe"))
            ? Path.Combine(stage, "EpinelPS")
            : stage;

        Directory.CreateDirectory(target);

        // 备份是把整个目录移走的，移完之后 target 里已经什么都没有了。
        // 所以保留文件必须在覆盖前从备份里放回来，否则名单形同虚设 —— 存档/密钥会被包里的空档覆盖。
        var keep = EffectiveKeep(m.KeepExisting.Concat(BuiltInKeep), dropEmptyDb);
        if (bak is not null && keep.Count > 0)
            await Task.Run(() => RestoreKept(bak, target, keep), ct);

        await Task.Run(() => CopyDirOverlay(source, target, keep), ct);
        WriteStamp(target, m);
        try { Directory.Delete(stage, true); } catch (Exception ex) { LogService.Current?.Warn("清理暂存目录失败：" + ex.Message); }
    }


    /// <summary>0 字节 = 只被 SQLite 摸过、没建过表的空壳（启动失败会留下这种东西）。</summary>
    public static bool IsEmptyDbFile(string path) =>
        File.Exists(path) && new FileInfo(path).Length == 0;

    /// <summary>
    /// 重装时要从备份里拿回来的文件名。去重后按需剔掉 epinelps.db ——
    /// 空壳留着会让包内种子库复制不进去（CopyDirOverlay 见目标已存在且名单里有它就跳过）。
    /// </summary>
    public static List<string> EffectiveKeep(IEnumerable<string> names, bool dropEmptyDb)
    {
        return names
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Where(n => !(dropEmptyDb && string.Equals(n, "epinelps.db", StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
    /// <summary>按文件名把备份里要保留的文件放回目标目录（保持相对层级）。</summary>
    static void RestoreKept(string backup, string target, List<string> keep)
    {
        if (!Directory.Exists(backup) || keep.Count == 0) return;
        foreach (var file in Directory.EnumerateFiles(backup, "*", SearchOption.AllDirectories))
        {
            if (!keep.Any(k => string.Equals(Path.GetFileName(file), k, StringComparison.OrdinalIgnoreCase)))
                continue;
            var dest = Path.Combine(target, Path.GetRelativePath(backup, file));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, true);
        }
    }

    static void CopyDirOverlay(string source, string target, List<string> keepExisting)
    {
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(source, file);
            var dest = Path.Combine(target, rel);
            if (keepExisting.Any(k => string.Equals(Path.GetFileName(dest), k, StringComparison.OrdinalIgnoreCase)) &&
                File.Exists(dest)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, true);
        }
    }

    static void BackupDir(string target, string bak)
    {
        try
        {
            Directory.Move(target, bak);
            return;
        }
        catch
        {
            // 跨盘/被占用才退回复制；目标保留，后面的覆盖会合并
        }
        CopyDir(target, bak);
    }

    static void ExtractZip(string zip, string stage)
    {
        Directory.CreateDirectory(stage);
        using var archive = ZipFile.OpenRead(zip);
        var count = 0;
        foreach (var entry in archive.Entries)
        {
            var dest = Path.Combine(stage, entry.FullName);
            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(dest);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            entry.ExtractToFile(dest, true);
            if (++count % 50 == 0) Thread.Yield();
        }
    }
    static void CopyDir(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, dir)));
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var dest = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, true);
        }
    }

    /// <summary>清单版本比较：能解析成 Version 就按版本，否则退回字符串比较（"?" 等异常值不会抛）。</summary>
    static int CompareVersion(string a, string b)
    {
        if (Version.TryParse(a, out var va) && Version.TryParse(b, out var vb)) return va.CompareTo(vb);
        return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
    }

    static void WriteStamp(string target, ServerManifest m)
    {
        try
        {
            File.WriteAllText(Path.Combine(target, ".laplacehub-server.json"),
                JsonSerializer.Serialize(new
                {
                    schema = 1,
                    version = m.Version,
                    installedAt = DateTimeOffset.Now,
                    account = m.DefaultAccount
                }, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) { LogService.Current?.Warn("写入服务端版本戳失败：" + ex.Message); }
    }
}