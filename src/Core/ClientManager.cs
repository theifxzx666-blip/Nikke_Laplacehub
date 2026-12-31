using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using Laplacehub.Services;

namespace Laplacehub.Core;

public sealed class ClientArtifact
{
    public string Url { get; set; } = "";
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";
    /// <summary>分卷下载（国内源单文件有上限时用）：按顺序下载后拼接，再按整包 Sha256 校验。</summary>
    public List<ClientPart> Parts { get; set; } = new();
}

public sealed class ClientPart
{
    public string Url { get; set; } = "";
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";
}

public sealed class ClientDelta
{
    public string From { get; set; } = "";
    public string Url { get; set; } = "";
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";
    public List<string> Deleted { get; set; } = new();
}

public sealed class ClientManifest
{
    public int Schema { get; set; }
    public string Product { get; set; } = "";
    public string Version { get; set; } = "";
    public ClientArtifact Base { get; set; } = new();
    public ClientArtifact Files { get; set; } = new();
    public ClientArtifact Patches { get; set; } = new();
    public List<ClientDelta> Deltas { get; set; } = new();
    public List<string> Mirrors { get; set; } = new();

    /// <summary>
    /// 下载源改写规则（主源 → 备用源）。主源写 Gitee，规则里指回 GitHub；
    /// base / files / patches / 每一个分卷都按它展开候选源，见 <see cref="MirrorRules"/>。
    /// </summary>
    public List<MirrorRule> MirrorRules { get; set; } = new();

    /// <summary>
    /// 这份清单是怎么取到的（ETag / 远端修改时间 / 是否命中缓存）。
    /// 不进 JSON：它是读取过程的副产物，不是清单内容。
    /// 界面拿它回答「你看的是哪一版、什么时候的」，比只显示版本号更能定位「传了但看不到」。
    /// </summary>
    [JsonIgnore]
    public RemoteText? Remote { get; set; }
}

public sealed class ClientFileEntry
{
    public string Path { get; set; } = "";
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";
}

public sealed class ClientFilesDoc
{
    public int Schema { get; set; }
    public string Product { get; set; } = "";
    public string Version { get; set; } = "";
    public string Root { get; set; } = "";
    public int TotalFiles { get; set; }
    public long TotalSize { get; set; }
    public List<ClientFileEntry> Files { get; set; } = new();
}

public enum ClientStatus { NotInstalled, UpdateAvailable, ClientNewer, InSync, NeedsRepair, Unknown }

public sealed record ClientIssue(string Path, string Reason);

public sealed record ClientPatchStatus(bool CaApplied, bool LauncherApplied, bool SodiumApplied, long SodiumSize, string? Error);

public sealed record ClientState(
    ClientStatus Status,
    string? LocalVersion,
    string TargetVersion,
    ClientManifest? Manifest,
    ClientFilesDoc? Files,
    List<ClientIssue> Issues,
    string? Error)
{
    public int TotalFiles => Files?.Files.Count ?? 0;
    public int IssueCount => Issues.Count;
    public bool NeedsUpdate => Status is ClientStatus.UpdateAvailable or ClientStatus.NotInstalled;
    public bool VersionMismatch => LocalVersion is null ||
        !string.Equals(LocalVersion, TargetVersion, StringComparison.OrdinalIgnoreCase);
}

/// <summary>私服客户端安装/增量/修复。下载复用 SelfUpdateDownloader 的通道选择与断点续传。</summary>
public static class ClientManager
{
    // 出口按宿主决定：GitHub 走代理、国内镜像直连（NetProxy.DynamicWebProxy 每请求现查）。
    static readonly HttpClient Http = new(NetProxy.Handler()) { Timeout = TimeSpan.FromMinutes(30) };
    static readonly JsonSerializerOptions JsonOpt = new() { PropertyNameCaseInsensitive = true };

    /// <summary>客户端根；没配置时返回空串（不再兜底到某台机器的盘符），调用方先用 <see cref="PathService.IsConfigured"/> 判断。</summary>
    public static string Root(AppConfig cfg) => cfg.ClientRoot ?? "";

    /// <summary>
    /// 清单/文件清单的 60 秒进程内缓存（OPT-02）。
    /// 两份清单在同一个字典里，按 URL 区分；「全部检查」用 force 绕开它。
    /// </summary>
    static readonly TimedCache<RemoteText> TextCache = new(TimeSpan.FromSeconds(60));

    /// <summary>清空清单缓存（切服、改配置、手动刷新用）。</summary>
    public static void ClearManifestCache() => TextCache.Clear();

    public static async Task<ClientManifest> LoadManifestAsync(AppConfig cfg, CancellationToken ct, bool force = false)
    {
        var urls = MirrorRules.Urls(cfg.ClientManifestUrl, cfg.ClientManifestUrls);
        if (urls.Count == 0) throw new InvalidOperationException("ClientManifestUrl 未配置");

        Exception? last = null;
        ClientManifest? best = null;
        var sources = 0;
        foreach (var url in urls)
        {
            try
            {
                var remote = await RemoteTextLoader.FetchAsync(Http, url, TextCache, force, ct).ConfigureAwait(false);
                var m = JsonSerializer.Deserialize<ClientManifest>(RemoteTextLoader.StripBom(remote.Text), JsonOpt)
                        ?? throw new InvalidOperationException("client-manifest.json 解析失败");
                m.Remote = remote;
                ResolveRelative(m, url);
                sources++;

                // 「先成功即返回」会踩一个坑：Gitee 副本没跟着发版更新时，界面会信旧版本说「已是最新」。
                // 所以多源都取，按版本号取最高的那份；同版本保留先拿到的那份。
                if (best is null || Compare(m.Version, best.Version) > 0) best = m;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                // 一个源 404（清单还没推到这个镜像）或超时，都只该换下一条，不该让整页「检查失败」
                last = ex;
            }
        }

        if (best is not null) return best;
        throw new InvalidOperationException($"清单获取失败（{urls.Count} 个源都不可用）：{last?.Message}", last);
    }

    static void ResolveRelative(ClientManifest m, string baseUrl)
    {
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var root)) return;
        string Resolve(string u) => string.IsNullOrWhiteSpace(u) || Uri.TryCreate(u, UriKind.Absolute, out _)
            ? u : new Uri(root, u).ToString();
        m.Base.Url = Resolve(m.Base.Url);
        m.Files.Url = Resolve(m.Files.Url);
        m.Patches.Url = Resolve(m.Patches.Url);
        foreach (var d in m.Deltas) d.Url = Resolve(d.Url);
    }

    public static async Task<ClientFilesDoc> LoadFilesAsync(ClientManifest m, CancellationToken ct, bool force = false)
    {
        var remote = await RemoteTextLoader.FetchAsync(Http, m.Files.Url, TextCache, force, ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize<ClientFilesDoc>(RemoteTextLoader.StripBom(remote.Text), JsonOpt)
               ?? throw new InvalidOperationException("client-files.json 解析失败");
    }

    /// <summary>读客户端版本；解析统一走 <see cref="VersionService"/>（UTF-8 / UTF-16LE / 偏移三种都试）。</summary>
    public static string? ReadLocalVersion(string root) => VersionService.ReadClientRoot(root).Version;

    public static async Task<ClientState> CheckAsync(AppConfig cfg, bool verify, CancellationToken ct, bool force = false)
    {
        try
        {
            var manifest = await LoadManifestAsync(cfg, ct, force);
            // 客户端目标版本以「客户端清单」为准；gameconfig 的 TargetVersion 是服务端对游戏版本的口径，
            // 拿它当客户端目标会让「153 客户端 + 153 服务端」显示成已是最新（CHG-10 修正）。
            var target = manifest.Version;

            if (!PathService.IsConfigured(cfg) || cfg.ClientRoot is null)
                return new ClientState(ClientStatus.Unknown, null, target, manifest, null, [], PathService.RequireRootMessage);

            var root = cfg.ClientRoot;
            var client = VersionService.ReadClientRoot(root);
            var local = client.Version;

            if (local is null)
                return new ClientState(PathProbe.IsClientDir(root) ? ClientStatus.Unknown : ClientStatus.NotInstalled, null, target, manifest, null, [], client.Error);

            if (Compare(local, target) < 0)
                return new ClientState(ClientStatus.UpdateAvailable, local, target, manifest, null, [], null);
            if (Compare(local, target) > 0)
                return new ClientState(ClientStatus.ClientNewer, local, target, manifest, null, [], null);

            if (!verify)
                return new ClientState(ClientStatus.InSync, local, target, manifest, null, [], null);

            var files = await LoadFilesAsync(manifest, ct, force);
            var issues = await VerifyAsync(root, files, ct);
            return new ClientState(issues.Count > 0 ? ClientStatus.NeedsRepair : ClientStatus.InSync,
                local, target, manifest, files, issues, null);
        }
        catch (Exception ex)
        {
            // 网络/解析失败不再冒充「需修复」，交给界面如实显示
            return new ClientState(ClientStatus.Unknown, ReadLocalVersion(Root(cfg)), "?", null, null, [], ex.Message);
        }
    }

    // 这几个文件安装后会被 patches 改写（追加 CA / 换启动器），
    // 清单里记的是改写前的哈希，校验时跳过，避免"装完就报损坏"。
    static readonly string[] PatchTouched =
    {
        "NIKKE/game/nikke_Data/Plugins/x86_64/intl_cacert.pem",
        "Launcher/cacert.pem",
        "Launcher/intl_service/intl_cacert.pem",
        "Launcher/nikke_launcher.exe",
        // 运行时会被游戏自己改写的文件（反作弊、崩溃收集），以及我们换过的 sodium：
        // 清单里记的是打包时的哈希，装完必然对不上，校验时跳过。
        "NIKKE/game/AntiCheatExpert/pld.dat",
        "NIKKE/game/wesight/crashsight_data/NIKKE.exe_crashsight_data_db",
        "NIKKE/game/nikke_Data/Plugins/x86_64/sodium.dll",
    };

    public static async Task<List<ClientIssue>> VerifyAsync(string root, ClientFilesDoc files, CancellationToken ct)
    {
        var issues = new List<ClientIssue>();
        foreach (var f in files.Files)
        {
            ct.ThrowIfCancellationRequested();
            if (PatchTouched.Any(p => string.Equals(p, f.Path.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)))
                continue;
            var path = Path.Combine(root, f.Path.Replace('/', '\\'));
            if (!File.Exists(path)) { issues.Add(new ClientIssue(f.Path, "缺")); continue; }
            var fi = new FileInfo(path);
            if (fi.Length != f.Size) { issues.Add(new ClientIssue(f.Path, "大小不符")); continue; }
            var sha = await Task.Run(() => SelfUpdateDownloader.Sha256File(path), ct);
            if (!string.Equals(sha, f.Sha256, StringComparison.OrdinalIgnoreCase))
                issues.Add(new ClientIssue(f.Path, "sha256 不符"));
        }
        return issues;
    }

    public static async Task InstallAsync(AppConfig cfg, ClientManifest m, IProgress<SelfUpdateProgress>? progress,
        Action<LauncherLogLevel, string, string, string>? log, CancellationToken ct)
    {
        var root = Root(cfg);
        var scope = LogScope.Begin("install.client", new { version = m.Version, root });
        try
        {
            log?.Invoke(LauncherLogLevel.Normal, "UPD-5000", "..", $"开始安装客户端 {m.Version} → {root}");
            var zip = await DownloadAsync(m.Base, "base-" + m.Version, m, progress, log, ct);
            log?.Invoke(LauncherLogLevel.Normal, "UPD-5002", "..",
                $"解压 {Path.GetFileName(zip)}（{new FileInfo(zip).Length / 1048576.0:0.0} MB）→ {root}");
            var sw = Stopwatch.StartNew();
            await Task.Run(() => ZipFile.ExtractToDirectory(zip, root, overwriteFiles: true), ct);
            log?.Invoke(LauncherLogLevel.Success, "UPD-5002", "OK", $"解压完成 {sw.Elapsed.TotalSeconds:0.0}s");
            scope.Step("extract", new { seconds = Math.Round(sw.Elapsed.TotalSeconds, 1) });

            await ApplyPatchesAsync(cfg, m, progress, log, ct);
            WriteStamp(root, m.Version, "install");
            log?.Invoke(LauncherLogLevel.Success, "UPD-5000", "OK", $"客户端安装完成 {m.Version}");

            // 首装预热：后台把线路完整实测一遍并缓存（不带吞吐的轻量选优挑不出快节点，
            // 用户反馈过「没优化导致下载资源非常慢」）。装完就在后台跑，第一次启动零等待。
            HostPlanBuilder.WarmUpInBackground(cfg, msg =>
                log?.Invoke(LauncherLogLevel.Normal, "UPD-5000", "..", msg));

            scope.End(true);
        }
        catch (Exception ex)
        {
            scope.Fail("UPD-5001", ex);
            throw;
        }
    }

    public static async Task UpdateAsync(AppConfig cfg, ClientState state, IProgress<SelfUpdateProgress>? progress,
        Action<LauncherLogLevel, string, string, string>? log, CancellationToken ct)
    {
        var m = state.Manifest ?? throw new InvalidOperationException("manifest 未加载");
        var root = Root(cfg);
        var delta = m.Deltas.FirstOrDefault(d =>
            string.Equals(d.From, state.LocalVersion, StringComparison.OrdinalIgnoreCase));
        var scope = LogScope.Begin("update.client", new { from = state.LocalVersion, to = m.Version, root });
        try
        {
            if (delta is not null)
            {
                log?.Invoke(LauncherLogLevel.Normal, "UPD-5020", "..", $"增量更新 {delta.From} → {m.Version}");
                var zip = await DownloadAsync(new ClientArtifact { Url = delta.Url, Size = delta.Size, Sha256 = delta.Sha256 },
                    "delta-" + delta.From + "-" + m.Version, m, progress, log, ct);
                var sw = Stopwatch.StartNew();
                await Task.Run(() => ZipFile.ExtractToDirectory(zip, root, overwriteFiles: true), ct);
                log?.Invoke(LauncherLogLevel.Success, "UPD-5002", "OK", $"增量解压完成 {sw.Elapsed.TotalSeconds:0.0}s");
                scope.Step("extract", new { mode = "delta" });
                foreach (var rel in delta.Deleted)
                {
                    var p = Path.Combine(root, rel.Replace('/', '\\'));
                    if (File.Exists(p)) { try { File.Delete(p); } catch (Exception ex) { LogService.Current?.Warn("删除增量残留失败：" + ex.Message); } }
                }
            }
            else
            {
                log?.Invoke(LauncherLogLevel.Normal, "UPD-5020", "..", $"整包更新 → {m.Version}（无匹配增量）");
                var zip = await DownloadAsync(m.Base, "base-" + m.Version, m, progress, log, ct);
                var sw = Stopwatch.StartNew();
                await Task.Run(() => ZipFile.ExtractToDirectory(zip, root, overwriteFiles: true), ct);
                log?.Invoke(LauncherLogLevel.Success, "UPD-5002", "OK", $"整包解压完成 {sw.Elapsed.TotalSeconds:0.0}s");
                scope.Step("extract", new { mode = "base" });
            }

            await ApplyPatchesAsync(cfg, m, progress, log, ct);
            WriteStamp(root, m.Version, delta is null ? "base" : "delta");
            scope.End(true);
            log?.Invoke(LauncherLogLevel.Success, "UPD-5000", "OK", $"客户端更新完成 {m.Version}");
        }
        catch (Exception ex)
        {
            scope.Fail("UPD-5001", ex);
            throw;
        }
    }

    public static async Task RepairAsync(AppConfig cfg, ClientState state, IProgress<SelfUpdateProgress>? progress,
        Action<LauncherLogLevel, string, string, string>? log, CancellationToken ct)
    {
        var m = state.Manifest ?? throw new InvalidOperationException("manifest 未加载");
        var root = Root(cfg);
        var scope = LogScope.Begin("repair.client", new { version = m.Version, issues = state.Issues.Count });
        try
        {
            log?.Invoke(LauncherLogLevel.Normal, "UPD-5030", "..", $"开始修复 {state.Issues.Count} 个文件");
            var zipPath = await DownloadAsync(m.Base, "base-" + m.Version, m, progress, log, ct);
            using var zip = ZipFile.OpenRead(zipPath);
            bool full = false;
            var repaired = 0;
            await Task.Run(() =>
            {
                foreach (var issue in state.Issues)
                {
                    var entry = zip.GetEntry(issue.Path.Replace('\\', '/'));
                    if (entry is null) { full = true; break; }
                    var target = Path.Combine(root, issue.Path.Replace('/', '\\'));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    entry.ExtractToFile(target, true);
                    repaired++;
                }
            }, ct);
            log?.Invoke(LauncherLogLevel.Success, "UPD-5030", "OK", full ? "包内缺条目，退回整包覆盖" : $"已修复 {repaired} 个文件");
            scope.Step("repair", new { repaired, full });
            if (full) await Task.Run(() => ZipFile.ExtractToDirectory(zipPath, root, overwriteFiles: true), ct);
            await ApplyPatchesAsync(cfg, m, progress, log, ct);
            WriteStamp(root, m.Version, "repair");
            scope.End(true);
        }
        catch (Exception ex)
        {
            scope.Fail("UPD-5001", ex);
            throw;
        }
    }

    static readonly SemaphoreSlim PatchDownload = new(1, 1);

    internal static async Task<string> DownloadPatchArchiveAsync(ClientManifest manifest, CancellationToken ct,
        IProgress<SelfUpdateProgress>? progress = null, Action<LauncherLogLevel, string, string, string>? log = null)
    {
        var hash = manifest.Patches.Sha256;
        if (hash.Length != 64 || !hash.All(Uri.IsHexDigit)) throw new InvalidDataException("补丁清单摘要无效");
        await PatchDownload.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var path = Path.Combine(Path.GetTempPath(), "Laplacehub-update", "client-patches-" + hash, manifest.Patches.Parts.Count > 0 ? "joined.zip" : "pkg.zip");
            if (File.Exists(path) && await Task.Run(() =>
                string.Equals(SelfUpdateDownloader.Sha256File(path), hash, StringComparison.OrdinalIgnoreCase), ct).ConfigureAwait(false))
                return path;
            return await DownloadAsync(manifest.Patches, "patches-" + hash, manifest, progress, log, ct).ConfigureAwait(false);
        }
        finally { PatchDownload.Release(); }
    }

    internal static void VerifyPatchArchive(string path, ClientArtifact expected)
    {
        if (expected.Sha256.Length != 64 ||
            !string.Equals(SelfUpdateDownloader.Sha256File(path), expected.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("补丁包与当前版本清单的 SHA-256 不一致，请重新下载对应版本。");
        using var zip = ZipFile.OpenRead(path);
        foreach (var name in new[] { "myCA.pem", "Launcher/nikke_launcher.exe" })
            if (zip.Entries.Count(e => e.FullName.Replace('\\', '/') == name && e.Length > 0) != 1)
                throw new InvalidDataException("补丁包缺少有效文件或存在重复项：" + name);
    }

    static async Task ApplyPatchesAsync(AppConfig cfg, ClientManifest m, IProgress<SelfUpdateProgress>? progress,
        Action<LauncherLogLevel, string, string, string>? log, CancellationToken ct, string? localArchive = null)
    {
        var root = Root(cfg);
        log?.Invoke(LauncherLogLevel.Normal, "UPD-6000", "..", $"读取补丁包（证书 CA / 启动器 {ClientGuard.PinnedLauncherVersion(cfg)}）");
        var zipPath = localArchive ?? await DownloadPatchArchiveAsync(m, ct, progress, log);
        using var archiveLock = File.OpenRead(zipPath);
        VerifyPatchArchive(zipPath, m.Patches);
        foreach (var target in new[] { @"Launcher\nikke_launcher.exe",
            @"NIKKE\game\nikke_Data\Plugins\x86_64\intl_cacert.pem" })
            if (!File.Exists(Path.Combine(root, target)))
                throw new FileNotFoundException("目标文件缺失，请核对客户端目录：" + Path.Combine(root, target));
        var temp = Path.Combine(Path.GetTempPath(), "Laplacehub-update", "verified", m.Patches.Sha256);
        ZipFile.ExtractToDirectory(zipPath, temp, overwriteFiles: true);

        var caPath = Path.Combine(temp, "myCA.pem");
        if (File.Exists(caPath))
        {
            var ca = File.ReadAllText(caPath).Trim().Replace("\r\n", "\n");
            if (ca.Length == 0) throw new InvalidDataException("补丁包内的证书为空");
            // 935 启动器校验 Launcher 目录完整性（改 exe / intl_service\intl_cacert.pem 都弹「文件校验失败 0.2」），
            // 私服 CA 走两处：游戏客户端 intl_cacert.pem + 启动器信任库 Launcher\cacert.pem
            // （后者启动时还会被启动器重写 → 运行时由 ClientGuard.HoldCacert 锁住，见其注释）。
            foreach (var rel in new[]
            {
                @"NIKKE\game\nikke_Data\Plugins\x86_64\intl_cacert.pem",
                @"Launcher\cacert.pem"
            })
            {
                var p = Path.Combine(root, rel);
                if (!File.Exists(p))
                {
                    log?.Invoke(LauncherLogLevel.Warn, "UPD-6001", "WRN", $"[证书] 证书文件不存在，跳过：{rel}");
                    continue;
                }
                var text = File.ReadAllText(p).Replace("\r\n", "\n");
                if (text.Contains(ca, StringComparison.Ordinal))
                {
                    log?.Invoke(LauncherLogLevel.Normal, "UPD-6001", "..", $"[证书] 证书已含 CA，跳过：{rel}");
                    continue;
                }
                Backup(root, p);
                File.AppendAllText(p, "\n" + ca + "\n");
                log?.Invoke(LauncherLogLevel.Success, "UPD-6001", "OK", $"[证书] 证书 CA 已追加：{rel}");
            }
        }

        var launcherSrc = Path.Combine(temp, "Launcher", "nikke_launcher.exe");
        var launcherDst = Path.Combine(root, "Launcher", "nikke_launcher.exe");
        if (File.Exists(launcherSrc) && File.Exists(launcherDst))
        {
            var ver = FileVersionInfo.GetVersionInfo(launcherDst).FileVersion ?? "";
            if (ClientGuard.LauncherMatchesAsset(cfg))
            {
                log?.Invoke(LauncherLogLevel.Normal, "UPD-6002", "..", $"[游戏客户端补丁] 启动器已是内置 {ver}，跳过替换");
            }
            else if (ClientGuard.IsPinned(ver, cfg))
            {
                // 版本对但字节不是内置版：用内置官服原版修回（CA 走 Launcher\cacert.pem，不动 exe）
                ClientGuard.Repair(cfg);
                log?.Invoke(LauncherLogLevel.Success, "UPD-6002", "OK", $"[游戏客户端补丁] 启动器 {ver} 已修回内置版");
            }
            else if (SelfUpdateDownloader.Sha256File(launcherDst) != SelfUpdateDownloader.Sha256File(launcherSrc))
            {
                Backup(root, launcherDst);
                File.Copy(launcherSrc, launcherDst, true);
                log?.Invoke(LauncherLogLevel.Success, "UPD-6002", "OK", $"[游戏客户端补丁] 启动器已替换（{ver} → {ClientGuard.PinnedLauncherVersion(cfg)}）");
            }
            else
            {
                log?.Invoke(LauncherLogLevel.Normal, "UPD-6002", "..", "[游戏客户端补丁] 启动器与补丁包一致，跳过替换");
            }
        }

        // 补丁包只含 CA 与启动器，不含 sodium。客户端「安装 / 校验并修复」会把官方原版
        // libsodium 放回去，而私服服务端用的是内置同一把 X25519 公钥的定制版 ——
        // 少了这一步就是「握手成功、登录后第一批加密包全部 MAC 校验失败」。
        var sodiumFix = ClientPatcher.EnsureSodium(cfg,
            msg => log?.Invoke(LauncherLogLevel.Normal, "UPD-6003", "..", msg.Trim()));
        if (sodiumFix.Ok)
            log?.Invoke(LauncherLogLevel.Success, "UPD-6003", "OK", "[游戏客户端补丁] sodium 加密库：" + sodiumFix.Message);
        else
            log?.Invoke(LauncherLogLevel.Warn, "UPD-6003", "WRN", "[游戏客户端补丁] sodium 加密库未就绪：" + sodiumFix.Message);
    }

    public static async Task<ClientPatchStatus> GetPatchStatusAsync(AppConfig cfg, ClientManifest m,
        Action<LauncherLogLevel, string, string, string>? log, CancellationToken ct, string? localArchive = null)
    {
        var root = Root(cfg);
        try
        {
            var zipPath = localArchive ?? await DownloadPatchArchiveAsync(m, ct, null, log);
            using var archiveLock = File.OpenRead(zipPath);
            VerifyPatchArchive(zipPath, m.Patches);
            using var archive = ZipFile.OpenRead(zipPath);
            using var reader = new StreamReader(archive.GetEntry("myCA.pem")!.Open());
            var caText = (await reader.ReadToEndAsync(ct)).Trim();
            bool caApplied = caText.Length > 0 &&
                CaContains(Path.Combine(root, @"NIKKE\game\nikke_Data\Plugins\x86_64\intl_cacert.pem"), caText) &&
                CaContains(Path.Combine(root, @"Launcher\cacert.pem"), caText);
            bool launcherApplied = ClientGuard.LauncherMatchesAsset(cfg);
            var launcher = Path.Combine(root, "Launcher", "nikke_launcher.exe");
            if (!launcherApplied && File.Exists(launcher))
            {
                var entry = archive.Entries.Single(e => e.FullName.Replace('\\', '/') == "Launcher/nikke_launcher.exe");
                using var expectedLauncher = entry.Open();
                var expectedHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(expectedLauncher));
                launcherApplied = string.Equals(expectedHash, SelfUpdateDownloader.Sha256File(launcher), StringComparison.OrdinalIgnoreCase);
            }
            var sodium = Path.Combine(root, @"NIKKE\game\nikke_Data\Plugins\x86_64\sodium.dll");
            // 一次读取拿全「体积 + sha16 + 公钥命中」，判据只看命中次数（尺寸只是构建差异）
            var fp = ClientPatcher.Probe(sodium);
            ClientPatcher.TraceOnce("PATCH-0001 " + fp.Line);
            return new ClientPatchStatus(caApplied, launcherApplied, ClientPatcher.IsSodiumPatched(sodium), fp.Size, null);
        }
        catch (Exception ex)
        {
            return new ClientPatchStatus(false, false, false, 0, ex.Message);
        }
    }

    public static async Task ApplyPatchesOnlyAsync(AppConfig cfg, ClientManifest m,
        Action<LauncherLogLevel, string, string, string>? log, CancellationToken ct, string? localArchive = null)
    {
        await ApplyPatchesAsync(cfg, m, null, log, ct, localArchive);
    }

    public static Task<int> RestorePatchesAsync(AppConfig cfg)
    {
        var root = Root(cfg);
        var files = new[]
        {
            Path.Combine(root, @"NIKKE\game\nikke_Data\Plugins\x86_64\intl_cacert.pem"),
            Path.Combine(root, @"Launcher\cacert.pem"),
            Path.Combine(root, @"Launcher\intl_service\intl_cacert.pem"),
            Path.Combine(root, "Launcher", "nikke_launcher.exe"),
            // sodium 也一起还原：私服补丁版留着，玩官服时按官方原版回滚才干净
            Path.Combine(root, @"NIKKE\game\nikke_Data\Plugins\x86_64\sodium.dll")
        };
        int restored = 0;
        foreach (var file in files)
        {
            var dir = Path.GetDirectoryName(file)!;
            if (!Directory.Exists(dir)) continue;
            var name = Path.GetFileName(file);
            var stored = PatchBackupDirectory(root, file);
            var bak = Directory.Exists(stored) ? Directory.GetFiles(stored, name + ".bak-*")
                .OrderByDescending(Path.GetFileName, StringComparer.Ordinal).FirstOrDefault() : null;
            bak ??= Directory.GetFiles(dir, name + ".bak-*").OrderByDescending(x => x).FirstOrDefault();
            if (bak is null) continue;
            File.Copy(bak, file, true);
            restored++;
        }
        return Task.FromResult(restored);
    }

    static bool CaContains(string path, string ca)
        => File.Exists(path) && File.ReadAllText(path).Replace("\r\n", "\n")
            .Contains(ca.Replace("\r\n", "\n"), StringComparison.Ordinal);

    static string PatchBackupDirectory(string root, string file) =>
        Path.Combine(root, "backup", "client-patches", Path.GetRelativePath(root, file));

    static void Backup(string root, string path)
    {
        if (!File.Exists(path)) return;
        var dir = PatchBackupDirectory(root, path);
        Directory.CreateDirectory(dir);
        var name = Path.GetFileName(path);
        var file = Path.Combine(dir, name + ".bak-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff"));
        File.Copy(path, file, overwrite: false);

        var old = Directory.EnumerateFiles(dir, name + ".bak-*")
            .OrderByDescending(Path.GetFileName, StringComparer.Ordinal).Skip(3);
        foreach (var item in old)
        {
            try
            {
                var recycle = Path.Combine(root, "回收站", "client-patches", Path.GetRelativePath(Path.Combine(root, "backup", "client-patches"), dir));
                Directory.CreateDirectory(recycle);
                File.Move(item, Path.Combine(recycle, Path.GetFileName(item)));
            }
            catch (IOException ex) { LogService.Current?.Warn("[游戏客户端补丁] 备份回收失败：" + ex.Message); }
            catch (UnauthorizedAccessException ex) { LogService.Current?.Warn("[游戏客户端补丁] 备份回收失败：" + ex.Message); }
        }
    }
    static void WriteStamp(string root, string version, string source)
    {
        try
        {
            var json = JsonSerializer.Serialize(new
            {
                schema = 1,
                version,
                installedAt = DateTimeOffset.Now,
                source
            }, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(Path.Combine(root, ".laplacehub-client.json"), json);
        }
        catch (Exception ex) { LogService.Current?.Warn("写入客户端版本戳失败：" + ex.Message); }
    }

    static async Task<string> DownloadAsync(ClientArtifact artifact, string tag, ClientManifest m,
        IProgress<SelfUpdateProgress>? progress,
        Action<LauncherLogLevel, string, string, string>? log, CancellationToken ct)
    {
        // 分卷：逐卷下载 → 顺序拼接 → 整包 sha256 校验
        if (artifact.Parts.Count > 0)
            return await DownloadPartsAsync(artifact, tag, log, progress, ct, m.MirrorRules);

        var asset = new SelfUpdateAsset
        {
            Os = "win-x64",
            Url = artifact.Url,
            Size = artifact.Size,
            Sha256 = artifact.Sha256
        };
        // 候选源 = 主源（Gitee）→ 规则展开（GitHub）→ 前缀镜像（ghfast / gh-proxy）；主源不重复塞进 Mirrors
        foreach (var url in MirrorRules.Candidates(artifact.Url, m.MirrorRules, m.Mirrors))
        {
            if (string.Equals(url, artifact.Url, StringComparison.OrdinalIgnoreCase)) continue;
            asset.Mirrors.Add(url);
        }
        return await SelfUpdateDownloader.DownloadAsync(asset, "client-" + tag, progress, log, ct);
    }


    public static async Task<string> DownloadPartsAsync(ClientArtifact artifact, string tag,
        Action<LauncherLogLevel, string, string, string>? log,
        IProgress<SelfUpdateProgress>? progress, CancellationToken ct,
        IReadOnlyList<MirrorRule>? rules = null)
    {
        var dir = Path.Combine(Path.GetTempPath(), "Laplacehub-update", "client-" + tag);
        Directory.CreateDirectory(dir);
        var joined = Path.Combine(dir, "joined.zip");
        if (File.Exists(joined)) File.Delete(joined);

        long done = 0;
        var total = artifact.Size > 0 ? artifact.Size : artifact.Parts.Sum(p => p.Size);

        using (var output = File.Create(joined))
        {
            for (var i = 0; i < artifact.Parts.Count; i++)
            {
                var part = artifact.Parts[i];
                var index = i;
                var tmp = Path.Combine(dir, $"part{index:D3}");
                if (File.Exists(tmp)) File.Delete(tmp);

                log?.Invoke(LauncherLogLevel.Normal, "UPD-7002", "..", $"第 {i + 1}/{artifact.Parts.Count} 卷 · {part.Size / 1048576.0:0.0} MB");
                var asset = new SelfUpdateAsset { Os = "win-x64", Url = part.Url, Size = part.Size, Sha256 = part.Sha256 };
                // 分卷同样要能吃备用源：Gitee 单仓附件 1 GB + 单文件 100 MB，主力必然在 Gitee，
                // 而 Gitee 挂掉/限流时只能靠规则展开的 GitHub 卷兜底（此前这里只传 Url，等于单点）
                foreach (var url in MirrorRules.Candidates(part.Url, rules))
                {
                    if (string.Equals(url, part.Url, StringComparison.OrdinalIgnoreCase)) continue;
                    asset.Mirrors.Add(url);
                }
                var completed = done;
                var cached = await SelfUpdateDownloader.DownloadAsync(asset, $"client-{tag}-p{index:D3}",
                    new PartProgress(progress, completed, total, part.Size), log, ct);

                using (var input = File.OpenRead(cached))
                    await input.CopyToAsync(output, ct);
                done += new FileInfo(cached).Length;
                progress?.Report(new SelfUpdateProgress(done, total, Fraction(done, total)));
                File.Delete(cached);
            }
        }

        var actual = SelfUpdateDownloader.Sha256File(joined);
        if (!string.IsNullOrWhiteSpace(artifact.Sha256) &&
            !string.Equals(actual, artifact.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new SelfUpdateException("UPD-7002", $"分卷拼接后校验失败：{actual[..12]}… ≠ {artifact.Sha256[..12]}…");

        log?.Invoke(LauncherLogLevel.Success, "UPD-7002", "OK", $"分卷下载完成（{artifact.Parts.Count} 卷，{done / 1048576.0:0.0} MB）");
        return joined;
    }
    internal static double Fraction(long received, long total) =>
        total > 0 ? Math.Clamp((double)received / total, 0, 1) : 0;

    sealed class PartProgress(IProgress<SelfUpdateProgress>? target, long done, long total, long size) : IProgress<SelfUpdateProgress>
    {
        long reported;
        public void Report(SelfUpdateProgress value)
        {
            reported = Math.Max(reported, Math.Clamp(value.Received, 0, size > 0 ? size : long.MaxValue));
            var received = done + reported;
            target?.Report(new SelfUpdateProgress(received, total, Fraction(received, total)));
        }
    }

    static int Compare(string a, string b)
    {
        if (Version.TryParse(a, out var va) && Version.TryParse(b, out var vb)) return va.CompareTo(vb);
        return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
    }
}