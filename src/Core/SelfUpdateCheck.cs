using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Laplacehub.Core;

/// <summary>manifest 里的一个资产。M2 只认 win-x64。</summary>
public sealed class SelfUpdateAsset
{
    public string Os { get; set; } = "";
    public string Url { get; set; } = "";
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";
    public string Entry { get; set; } = "Laplacehub.exe";
    public List<string> Mirrors { get; set; } = new();
}

/// <summary>发布 manifest（schema=1）。</summary>
public sealed class SelfUpdateManifest
{
    public int Schema { get; set; }
    public string Product { get; set; } = "";
    public string Channel { get; set; } = "";
    public string Version { get; set; } = "";
    public string MinVersion { get; set; } = "";
    public DateTimeOffset? PublishedAt { get; set; }
    public string Notes { get; set; } = "";
    /// <summary>只有包内清单会写 "package"；发布资产清单留空。</summary>
    public string Purpose { get; set; } = "";
    public List<SelfUpdateAsset> Assets { get; set; } = new();
}

public sealed record SelfUpdateCheckResult(
    SelfUpdateManifest Manifest,
    SelfUpdateAsset Asset,
    string CurrentVersion,
    string LatestVersion,
    bool HasUpdate,
    bool BelowMin)
{
    public bool IsSkipped(string? skippedVersion) =>
        !string.IsNullOrWhiteSpace(skippedVersion) &&
        string.Equals(skippedVersion.Trim(), LatestVersion.Trim(), StringComparison.OrdinalIgnoreCase);
}

public sealed class SelfUpdateException : Exception
{
    public string Code { get; }

    public SelfUpdateException(string code, string message) : base(message) => Code = code;
}

/// <summary>
/// 工作台自更新检查：拉 manifest、校验 schema、挑 win-x64 资产、比较版本。
/// 不负责下载/替换，那些在 SelfUpdater.cs。
/// </summary>
public static class SelfUpdateChecker
{
    public const string DefaultManifestUrl =
        "https://github.com/theifxzx666-blip/Nikke_Laplacehub/releases/latest/download/manifest.json";

    // 出口走 NetProxy：便携版的自更新清单同样在 GitHub 上，直连必超时（见 NetProxy 注释）。
    static readonly HttpClient Http = new(NetProxy.Handler()) { Timeout = TimeSpan.FromSeconds(30) };

    /// <summary>
    /// 包内清单：发布脚本会把 manifest.json 一起打进 zip，装好后就躺在 exe 旁边。
    /// 它回答的是「这个包是什么版本、exe 有没有被换过」，不用于下载
    /// （包里的 sha256 记的是 exe，不是 zip；下载校验仍以远端 manifest 为准）。
    /// </summary>
    public static string LocalManifestPath => Path.Combine(AppContext.BaseDirectory, "manifest.json");

    public static SelfUpdateManifest? LoadLocalManifest()
    {
        try
        {
            var path = LocalManifestPath;
            if (!File.Exists(path)) return null;
            var m = JsonSerializer.Deserialize<SelfUpdateManifest>(File.ReadAllText(path), JsonOptions);
            if (m is null || string.IsNullOrWhiteSpace(m.Version)) return null;
            if (!string.IsNullOrWhiteSpace(m.Product) &&
                !string.Equals(m.Product, "laplacehub", StringComparison.OrdinalIgnoreCase)) return null;
            return m;
        }
        catch { return null; }
    }

    /// <summary>离线自证：包内清单记的 exe sha256 和现在跑的 exe 是否一致。</summary>
    public static (bool Ok, string Message) VerifyPackage()
    {
        var m = LoadLocalManifest();
        if (m is null) return (false, "包里没有 manifest.json");

        if (!string.Equals(m.Version, CurrentVersion, StringComparison.OrdinalIgnoreCase))
            return (false, $"清单 v{m.Version} 与程序 v{CurrentVersion} 不同，无法校验。请完整解压同版包。");

        var exe = Path.Combine(AppContext.BaseDirectory, "Laplacehub.exe");
        if (!File.Exists(exe)) return (false, "找不到 Laplacehub.exe");

        var asset = m.Assets.FirstOrDefault(a => string.Equals(a.Os, "win-x64", StringComparison.OrdinalIgnoreCase));
        if (asset is null || string.IsNullOrWhiteSpace(asset.Sha256))
            return (true, $"包内清单 v{m.Version}（没记 exe 校验值）");

        var actual = SelfUpdateDownloader.Sha256File(exe);
        var ok = string.Equals(actual, asset.Sha256.Trim(), StringComparison.OrdinalIgnoreCase);
        return ok
            ? (true, $"包内清单 v{m.Version}，exe 校验通过")
            : (false, $"包内清单 v{m.Version}，但 exe 校验不符（可能被替换过）");
    }

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    static SelfUpdateChecker()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("Laplacehub-SelfUpdate/1.16");
        Http.DefaultRequestVersion = HttpVersion.Version11;
        Http.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
    }

    /// <summary>当前程序集版本，例如 1.16.0。</summary>
    public static string CurrentVersion
    {
        get
        {
            var asm = Assembly.GetEntryAssembly() ?? typeof(SelfUpdateChecker).Assembly;
            var v = asm.GetName().Version;
            if (v is null) return "0.0.0";
            return $"{v.Major}.{Math.Max(0, v.Minor)}.{Math.Max(0, v.Build)}";
        }
    }

    public static async Task<SelfUpdateCheckResult> CheckAsync(
        string? manifestUrl,
        string? currentVersion = null,
        CancellationToken ct = default)
    {
        var cfg = ConfigStore.Load();
        if (cfg?.OfflineMode == true)
            throw new SelfUpdateException("UPD-OFFLINE", "离线模式已开启，跳过检查");
        var manifest = await LoadAsync(manifestUrl, cfg?.SelfManifestUrls, ct).ConfigureAwait(false);

        if (manifest.Schema != 1)
            throw new SelfUpdateException("UPD-7001", $"manifest schema={manifest.Schema}，只支持 1");

        if (!string.IsNullOrWhiteSpace(manifest.Product) &&
            !string.Equals(manifest.Product, "laplacehub", StringComparison.OrdinalIgnoreCase))
            throw new SelfUpdateException("UPD-7001", $"manifest product={manifest.Product}，不是 laplacehub");

        if (string.IsNullOrWhiteSpace(manifest.Version))
            throw new SelfUpdateException("UPD-7001", "manifest 缺少 version");

        var asset = manifest.Assets.FirstOrDefault(a =>
            string.Equals(a.Os, "win-x64", StringComparison.OrdinalIgnoreCase));

        if (asset is null)
            throw new SelfUpdateException("UPD-7001", "manifest 里没有 win-x64 资产");

        if (string.IsNullOrWhiteSpace(asset.Url))
            throw new SelfUpdateException("UPD-7001", "win-x64 资产缺少 url");

        if (string.IsNullOrWhiteSpace(asset.Sha256) ||
            !Regex.IsMatch(asset.Sha256.Trim(), "^[0-9a-fA-F]{64}$"))
            throw new SelfUpdateException("UPD-7001", "win-x64 资产 sha256 不是 64 位十六进制");

        var current = string.IsNullOrWhiteSpace(currentVersion)
            ? CurrentVersion
            : currentVersion.Trim();

        var hasUpdate = IsNewer(manifest.Version, current);
        var belowMin = !string.IsNullOrWhiteSpace(manifest.MinVersion) &&
                       IsLower(current, manifest.MinVersion);

        return new SelfUpdateCheckResult(manifest, asset, current, manifest.Version, hasUpdate, belowMin);
    }

    /// <summary>
    /// manifest 自身的回退通道。镜像只代理「资产下载」不够——检查这一步先失败，后面全做不了。
    /// 这两条代理的是 GitHub 上的原始地址，内容与直连一致，所以只在「权威源全挂」时才轮到它们。
    /// </summary>
    static readonly string[] ManifestProxyPrefixes =
    {
        "https://ghfast.top/",
        "https://gh-proxy.com/",
    };

    /// <summary>单个源的最长等待。清单只有几 KB，5 秒拿不回来就等于这条源不可用。</summary>
    static readonly TimeSpan PerSourceTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// 已有可用清单后，再向权威源「抬版本」时的短超时。
    /// 国内无代理时 GitHub 直连必挂，这里不能按 5 秒等——等满就等于每次检查白加 5 秒。
    /// </summary>
    static readonly TimeSpan ReconcileTimeout = TimeSpan.FromSeconds(4);

    /// <summary>
    /// 拉自更新清单。顺序：<b>国内副本（Gitee raw）→ GitHub 权威地址 → 前缀式代理</b>。
    ///
    /// 为什么要换 Gitee 打头：这里的主地址是 <c>releases/latest/download/manifest.json</c>，
    /// 国内无代理用户连「检查更新」都点不动，而自更新页只给 15 秒总预算——
    /// 直连卡死时后面的代理根本轮不上，界面只会显示「检查失败」。
    ///
    /// 为什么副本在前还要照样问一次权威源：副本没跟着发版更新时，光看副本会一直说「已是最新」。
    /// 所以拿到副本后仍向权威源探一次，取<b>版本更高的那份</b>；这一探有短超时、失败也不报错。
    /// </summary>
    public static async Task<SelfUpdateManifest> LoadAsync(
        string? manifestUrl,
        IReadOnlyList<string>? alternates = null,
        CancellationToken ct = default)
    {
        var primary = string.IsNullOrWhiteSpace(manifestUrl) ? DefaultManifestUrl : manifestUrl.Trim();
        var isLocal = TryLocalPath(primary, out _);

        // 权威源一组：国内副本在前，原地址在后（顺序与 file:// 抑制镜像的规则都复用 MirrorRules.Urls）。
        var authoritative = MirrorRules.Urls(primary, alternates);

        var errors = new List<string>();
        SelfUpdateManifest? best = null;

        foreach (var url in authoritative)
        {
            var m = await TryFetchAsync(url, best, errors, ct).ConfigureAwait(false);
            if (m is not null && (best is null || IsNewer(m.Version, best.Version))) best = m;
        }

        // 权威源一条都没成，才轮到代理；已成的话代理只会拿到同样内容，白等两轮。
        if (best is null && !isLocal)
        {
            foreach (var prefix in ManifestProxyPrefixes)
            {
                var m = await TryFetchAsync(prefix + primary, null, errors, ct).ConfigureAwait(false);
                if (m is not null) { best = m; break; }
            }
        }

        if (best is not null) return best;

        // 全部 404 说明「这个版本还没发」，不是网络问题：调用方靠这句话把界面切成「尚未发布新版本」。
        var all404 = errors.Count > 0 && errors.All(e => e.Contains("404", StringComparison.Ordinal));
        var head = all404
            ? "manifest 获取失败（404：release / manifest 还没上传）"
            : "manifest 获取失败（直连与镜像通道都不可用）";
        throw new SelfUpdateException("UPD-7001", head + "：" + string.Join(" ｜ ", errors));
    }

    /// <summary>
    /// 取一份清单。<paramref name="best"/> 非空表示「已经有一份可用的了」，
    /// 此时只做抬版本探测：给短超时，失败只吞掉不记错（不该因为权威源连不上就否定已有结果）。
    /// </summary>
    static async Task<SelfUpdateManifest?> TryFetchAsync(
        string url, SelfUpdateManifest? best, List<string> errors, CancellationToken ct)
    {
        var reconcile = best is not null;
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(reconcile ? ReconcileTimeout : PerSourceTimeout);
        var token = budget.Token;

        try
        {
            string body;
            if (TryLocalPath(url, out var local))
            {
                body = await File.ReadAllTextAsync(local, token).ConfigureAwait(false);
            }
            else
            {
                using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseContentRead, token)
                    .ConfigureAwait(false);

                if (!resp.IsSuccessStatusCode)
                {
                    var hint = resp.StatusCode == HttpStatusCode.NotFound
                        ? "（404：release / manifest 还没上传）"
                        : "";
                    throw new SelfUpdateException("UPD-7001",
                        $"manifest 获取失败：HTTP {(int)resp.StatusCode}{hint}");
                }

                body = await resp.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            }

            return JsonSerializer.Deserialize<SelfUpdateManifest>(RemoteTextLoader.StripBom(body), JsonOptions)
                   ?? throw new JsonException("空 manifest");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // 到点没回来。抬版本探测直接放弃；本轮首次尝试则记一笔超时。
            if (!reconcile) errors.Add(Describe(url, $"超时（{PerSourceTimeout.TotalSeconds:0} 秒无响应）"));
        }
        catch (OperationCanceledException) { throw; }
        catch (SelfUpdateException ex)
        {
            if (!reconcile) errors.Add(Describe(url, ex.Message));
        }
        catch (JsonException ex)
        {
            if (!reconcile) errors.Add(Describe(url, "manifest 解析失败：" + ex.Message));
        }
        catch (Exception ex)
        {
            if (!reconcile) errors.Add(Describe(url, ex.Message));
        }

        return null;
    }

    static string Describe(string url, string message)
    {
        var tag = url.Contains("gitee.com") ? "gitee"
            : url.StartsWith(DefaultManifestUrl, StringComparison.OrdinalIgnoreCase) ? "直连"
            : url.Contains("ghfast.top") ? "ghfast"
            : url.Contains("gh-proxy.com") ? "gh-proxy"
            : "自定义";
        return $"{tag}: {message}";
    }

    public static bool IsNewer(string? candidate, string? current)
    {
        var a = ParseVersion(candidate);
        var b = ParseVersion(current);
        if (a is not null && b is not null) return a > b;
        return !string.IsNullOrWhiteSpace(candidate) &&
               !string.Equals(candidate.Trim(), current?.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsLower(string? current, string? min)
    {
        var a = ParseVersion(current);
        var b = ParseVersion(min);
        if (a is not null && b is not null) return a < b;
        return false;
    }

    public static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = Regex.Match(text, @"\d+(?:\.\d+){0,3}");
        if (!m.Success) return null;
        var parts = m.Value.Split('.').Select(p => int.TryParse(p, out var n) ? n : 0).ToArray();
        while (parts.Length < 4) parts = parts.Append(0).ToArray();
        return new Version(parts[0], parts[1], parts[2], parts[3]);
    }

    public static string? VersionFromExe(string exe)
    {
        try
        {
            var v = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).FileVersion;
            if (string.IsNullOrWhiteSpace(v)) return null;
            var parts = v.Split('.');
            return parts.Length >= 3 ? $"{parts[0]}.{parts[1]}.{parts[2]}" : v;
        }
        catch { return null; }
    }

    /// <summary>file:///C:/x 或直接 C:\x 或 \\server\x 都当本地文件。</summary>
    public static bool TryLocalPath(string url, out string path)
    {
        path = "";
        if (string.IsNullOrWhiteSpace(url)) return false;

        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.IsFile)
        {
            path = uri.LocalPath;
            return File.Exists(path);
        }

        if (!url.Contains("://") && File.Exists(url))
        {
            path = url;
            return true;
        }

        return false;
    }
}
