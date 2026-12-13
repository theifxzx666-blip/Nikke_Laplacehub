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
        if (ConfigStore.Load()?.OfflineMode == true)
            throw new SelfUpdateException("UPD-OFFLINE", "离线模式已开启，跳过检查");
        var manifest = await LoadAsync(manifestUrl, ct).ConfigureAwait(false);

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

    /// <summary>manifest 自身的回退通道。镜像只代理「资产下载」不够——检查这一步先失败，后面全做不了。</summary>
    static readonly string[] ManifestProxyPrefixes =
    {
        "https://ghfast.top/",
        "https://gh-proxy.com/",
    };

    public static async Task<SelfUpdateManifest> LoadAsync(string? manifestUrl, CancellationToken ct = default)
    {
        var primary = string.IsNullOrWhiteSpace(manifestUrl) ? DefaultManifestUrl : manifestUrl.Trim();

        var candidates = new List<string> { primary };
        if (!TryLocalPath(primary, out _))
            foreach (var prefix in ManifestProxyPrefixes)
                candidates.Add(prefix + primary);

        var errors = new List<string>();
        foreach (var url in candidates)
        {
            try
            {
                string body;
                if (TryLocalPath(url, out var local))
                {
                    body = await File.ReadAllTextAsync(local, ct).ConfigureAwait(false);
                }
                else
                {
                    using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseContentRead, ct)
                        .ConfigureAwait(false);

                    if (!resp.IsSuccessStatusCode)
                    {
                        var hint = resp.StatusCode == HttpStatusCode.NotFound
                            ? "（404：release / manifest 还没上传）"
                            : "";
                        throw new SelfUpdateException("UPD-7001",
                            $"manifest 获取失败：HTTP {(int)resp.StatusCode}{hint}");
                    }

                    body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                }

                return JsonSerializer.Deserialize<SelfUpdateManifest>(body, JsonOptions)
                       ?? throw new JsonException("空 manifest");
            }
            catch (OperationCanceledException) { throw; }
            catch (SelfUpdateException ex)
            {
                // 404 是「版本没发」，不是网络问题，没必要再换通道试
                if (ex.Message.Contains("404")) throw;
                errors.Add(Describe(url, ex.Message));
            }
            catch (JsonException ex)
            {
                errors.Add(Describe(url, "manifest 解析失败：" + ex.Message));
            }
            catch (Exception ex)
            {
                errors.Add(Describe(url, ex.Message));
            }
        }

        throw new SelfUpdateException("UPD-7001",
            "manifest 获取失败（直连与镜像通道都不可用）：" + string.Join(" ｜ ", errors));
    }

    static string Describe(string url, string message)
    {
        var tag = url.StartsWith(DefaultManifestUrl, StringComparison.OrdinalIgnoreCase)
            ? "直连"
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
