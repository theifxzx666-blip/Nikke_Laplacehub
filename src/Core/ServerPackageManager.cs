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

        // 各镜像同时读取，保留清单顺序作为同版本时的优先级。
        var results = await Task.WhenAll(urls.Select(async url =>
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            try
            {
                var text = SelfUpdateChecker.TryLocalPath(url, out var path)
                    ? await File.ReadAllTextAsync(path, timeout.Token).ConfigureAwait(false)
                    : await Http.GetStringAsync(url, timeout.Token).ConfigureAwait(false);
                var m = JsonSerializer.Deserialize<ServerManifest>(RemoteTextLoader.StripBom(text), JsonOpt)
                    ?? throw new InvalidDataException("服务端清单为空");
                if (string.IsNullOrWhiteSpace(m.Version)) throw new InvalidDataException("清单版本为空");
                return (Manifest: m, Error: (Exception?)null);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                return (Manifest: (ServerManifest?)null, Error: (Exception?)ex);
            }
        })).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        ServerManifest? best = null;
        foreach (var (manifest, _) in results)
            if (manifest != null && (best == null || CompareVersion(manifest.Version, best.Version) > 0)) best = manifest;
        if (best != null) return best;
        var last = results.Last().Error;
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
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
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

        ct.ThrowIfCancellationRequested();
        var target = Root(cfg);
        if (string.IsNullOrWhiteSpace(target) || string.IsNullOrWhiteSpace(cfg.Root) ||
            Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar).Equals(Path.GetFullPath(cfg.Root).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            throw new EnvException("服务端必须配置独立目录");
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fffffff");
        void Report(ServerFeaturePatches.State row) => log?.Invoke(LauncherLogLevel.Normal, "UPD-2100", "..",
            $"[服务端补丁] {row.Patch.Id} {row.Patch.Name} · {row.Status} · {row.Detail}");

        if (cfg.ServerRel?.Contains(".bak-", StringComparison.OrdinalIgnoreCase) == true)
            throw new EnvException("服务端目录指向历史备份，请先在设置中选取正式服务端目录");

        var stage = target + ".incoming-" + stamp;
        var backup = target + ".bak-" + stamp;
        log?.Invoke(LauncherLogLevel.Normal, "UPD-5010", "..", $"服务端 {m.Version} 暂存 {stage} → {target}");
        await Task.Run(() => ZipFile.ExtractToDirectory(zip, stage), ct).ConfigureAwait(false);
        var source = File.Exists(Path.Combine(stage, "EpinelPS", "EpinelPS.exe")) ? Path.Combine(stage, "EpinelPS") : stage;
        var exe = Path.Combine(source, "EpinelPS.exe");
        if (!File.Exists(exe) || new FileInfo(exe).Length == 0)
            throw new InvalidDataException("UPD-2100 服务端包没有有效的 EpinelPS.exe，未覆盖 " + target);
        WriteStamp(source, m);
        if (verifyFeatures)
        {
            bool Check()
            {
                using var input = File.OpenRead(exe);
                var states = ServerFeaturePatches.Inspect(input);
                foreach (var row in states) Report(row);
                return states.All(row => row.Status != "缺少探针");
            }
            if (!Check())
            {
                if (cfg.OfflineMode || localZip != null)
                    throw new EnvException("UPD-2100 本地服务端包缺少功能探针，未改动旧版本");
                log?.Invoke(LauncherLogLevel.Normal, "UPD-2100", "..", "基础包缺少功能补丁，正在为暂存版本补齐");
                var patch = await FeaturePatchPackage.DownloadAsync(progress ?? new Progress<SelfUpdateProgress>(), ct).ConfigureAwait(false);
                var staged = new AppConfig { Root = Path.GetDirectoryName(source), ServerRel = Path.GetFileName(source) };
                var message = FeaturePatchPackage.Apply(staged, patch, Report, ct);
                log?.Invoke(LauncherLogLevel.Success, "UPD-2100", "OK", message);
                if (!Check()) throw new EnvException("UPD-2100 暂存程序补丁复核未通过");
            }
        }

        ct.ThrowIfCancellationRequested();
        if (ProcessScanner.FindClients(cfg).Count != 0) throw new EnvException("请先退出游戏后再覆盖服务端");
        if (Directory.Exists(target)) ServerProcess.Stop(target);
        if (ServerHost.FindRunning(cfg) is { } running)
            throw new IOException($"服务端进程未退出，无法覆盖 {target} · PID {running.Id}");
        var previous = Directory.Exists(target) ? target : null;
        if (previous != null)
        {
            var keep = EffectiveKeep(m.KeepExisting.Concat(BuiltInKeep), IsEmptyDbFile(Path.Combine(previous, "epinelps.db")));
            keep.RemoveAll(n => string.Equals(n, "EpinelPS.exe", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(n, ".laplacehub-server.json", StringComparison.OrdinalIgnoreCase));
            RestoreKept(previous, source, keep);
        }
        ct.ThrowIfCancellationRequested();
        log?.Invoke(LauncherLogLevel.Normal, "UPD-5010", "..", $"切换服务端 {target}，原目录备份 {backup}");
        SwapServer(source, target, backup, m.Version);
        log?.Invoke(LauncherLogLevel.Success, "UPD-5010", "OK", $"已复核 {target} · {m.Version}");
    }

    internal static void SwapServer(string source, string target, string backup, string version)
    {
        var moved = false;
        var installed = false;
        try
        {
            if (Directory.Exists(target)) { Directory.Move(target, backup); moved = true; }
            Directory.Move(source, target);
            installed = true;
            if (!File.Exists(Path.Combine(target, "EpinelPS.exe")) || VersionService.ReadStampVersion(target) != version)
                throw new InvalidDataException("服务端安装后版本复核失败");
        }
        catch (Exception ex)
        {
            try
            {
                if (installed) Directory.Move(target, source);
                if (moved) Directory.Move(backup, target);
            }
            catch (Exception restore)
            {
                throw new IOException($"覆盖 {target} 失败：{ex.Message}；回退失败：{restore.Message}；请保留 {backup}", ex);
            }
            throw ClientInstall.Failure(target + (moved ? "（已恢复本次备份）" : "（未覆盖）"), ex);
        }
    }

    /// <summary>0 字节 = 只被 SQLite 摸过、没建过表的空壳（启动失败会留下这种东西）。</summary>
    public static bool IsEmptyDbFile(string path) =>
        File.Exists(path) && new FileInfo(path).Length == 0;

    /// <summary>
    /// 重装时要从备份里拿回来的文件名。去重后按需剔掉 epinelps.db ——
    /// 空壳留着会让包内种子库复制不进去（避免空库阻止包内种子库进入）。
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