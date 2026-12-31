using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;

namespace Laplacehub.Core;

internal static class FeaturePatchPackage
{
    internal const string ManifestUrl = "https://gitee.com/kabosu666/nikke_-patch/raw/master/manifests/feature-patch-manifest.json";
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    sealed record Channel(int Schema, string Url, long Size, string Sha256);
    internal sealed record Metadata(int Schema, string ServerVersion, string Revision, long ExeSize, string ExeSha256);

    internal static async Task<string> DownloadAsync(IProgress<SelfUpdateProgress> progress, CancellationToken ct)
    {
        var json = await Http.GetStringAsync(ManifestUrl, ct);
        var channel = JsonSerializer.Deserialize<Channel>(RemoteTextLoader.StripBom(json), Json)
            ?? throw new InvalidDataException("功能补丁清单为空");
        if (channel.Schema != 1 || !ValidHash(channel.Sha256) || channel.Size <= 0 ||
            !Uri.TryCreate(channel.Url, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.Host != "gitee.com" ||
            !uri.AbsolutePath.StartsWith("/kabosu666/nikke_-patch/releases/download/", StringComparison.Ordinal))
            throw new InvalidDataException("功能补丁清单格式或下载地址无效");
        return await SelfUpdateDownloader.DownloadAsync(new SelfUpdateAsset
        {
            Os = "win-x64", Url = channel.Url, Size = channel.Size, Sha256 = channel.Sha256
        }, "feature-" + channel.Sha256, progress, null, ct);
    }

    static bool ValidHash(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);

    internal static Metadata ReadMetadata(ZipArchive zip)
    {
        if (zip.Entries.Count != 2 || zip.GetEntry("feature-patch.json") is not { Length: > 0 and <= 65536 } entry ||
            zip.GetEntry("EpinelPS.exe") is not { Length: > 0 } exe)
            throw new InvalidDataException("请选用包含补丁清单和 EpinelPS.exe 的独立功能补丁 ZIP");
        using var metadata = entry.Open();
        var result = JsonSerializer.Deserialize<Metadata>(metadata, Json);
        if (result is null || result.Schema != 1 || string.IsNullOrWhiteSpace(result.ServerVersion) ||
            string.IsNullOrWhiteSpace(result.Revision) || !ValidHash(result.ExeSha256) ||
            result.ExeSize != exe.Length || result.ExeSize > 512L * 1024 * 1024)
            throw new InvalidDataException("功能补丁内部清单无效");
        return result;
    }

    static string ReceiptPath(string target) => Path.Combine(Path.GetDirectoryName(target)!, ".laplacehub-feature-patch.json");

    internal static string? MatchingRevision(string target)
    {
        try
        {
            var file = ReceiptPath(target);
            if (!File.Exists(file)) return null;
            var receipt = JsonSerializer.Deserialize<Metadata>(File.ReadAllText(file), Json);
            return receipt is { Schema: 1 } && ValidHash(receipt.ExeSha256) &&
                string.Equals(SelfUpdateDownloader.Sha256File(target), receipt.ExeSha256, StringComparison.OrdinalIgnoreCase)
                ? receipt.Revision : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (JsonException) { return null; }
    }

    static string RecordResult(string target, Metadata metadata, string message)
    {
        try
        {
            var path = ReceiptPath(target);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(metadata, Json));
            File.Move(temp, path, overwrite: true);
            return message;
        }
        catch (IOException ex) { return message + "；应用记录未写入：" + ex.Message; }
        catch (UnauthorizedAccessException ex) { return message + "；应用记录未写入：" + ex.Message; }
    }

    internal static string Apply(AppConfig cfg, string zipPath, Action<ServerFeaturePatches.State> report, CancellationToken ct)
    {
        var target = cfg.ServerExePath;
        if (target is null || !File.Exists(target))
            throw new InvalidOperationException("请先配置并安装基础服务端");
        using var zip = ZipFile.OpenRead(zipPath);
        var metadata = ReadMetadata(zip);
        if (!string.Equals(VersionService.ReadServer(cfg).Version, metadata.ServerVersion, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"此补丁适用于服务端 {metadata.ServerVersion}");
        ServerFeaturePatches.VerifyPackage(zipPath, report);
        ct.ThrowIfCancellationRequested();
        if (string.Equals(SelfUpdateDownloader.Sha256File(target), metadata.ExeSha256, StringComparison.OrdinalIgnoreCase))
            return RecordResult(target, metadata, $"{metadata.Revision} 已应用");

        var root = Path.GetDirectoryName(target)!;
        var staged = Path.Combine(root, "backup", "feature-patches", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staged);
        var replacement = Path.Combine(staged, "incoming.exe");
        using (var source = zip.GetEntry("EpinelPS.exe")!.Open())
        using (var dest = File.Create(replacement)) source.CopyTo(dest);
        if (!string.Equals(SelfUpdateDownloader.Sha256File(replacement), metadata.ExeSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("服务端程序摘要不符");
        ct.ThrowIfCancellationRequested();
        if (ServerHost.FindRunning(cfg) is not null)
            throw new InvalidOperationException("请先退出此工作空间的 EpinelPS，再应用补丁");
        var backup = Path.Combine(staged, "EpinelPS.exe.bak");
        File.Replace(replacement, target, backup);
        if (!string.Equals(SelfUpdateDownloader.Sha256File(target), metadata.ExeSha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Replace(backup, target, Path.Combine(staged, "failed.exe"));
            throw new IOException("应用后摘要不符，已恢复旧程序");
        }
        return RecordResult(target, metadata, $"已应用 {metadata.Revision}，旧程序备份于 {backup}");
    }
}
