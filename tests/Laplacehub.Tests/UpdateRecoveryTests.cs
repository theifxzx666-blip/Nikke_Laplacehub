using System.IO.Compression;
using System.Text.Json;
using System.Net;
using System.Net.Sockets;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Laplacehub.Core;

namespace Laplacehub.Tests;

public class UpdateRecoveryTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InterruptedPackageRetriedWithRange(bool honorRange)
    {
        using var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = timeout.Token;
        var bytes = RandomNumberGenerator.GetBytes(8192);
        var asset = new SelfUpdateAsset { Url = $"http://127.0.0.1:{((IPEndPoint)tcp.LocalEndpoint).Port}/file",
            Size = bytes.Length, Sha256 = Convert.ToHexString(SHA256.HashData(bytes)), Os = "win-x64" };
        var version = Guid.NewGuid().ToString("N");
        var task = SelfUpdateDownloader.DownloadAsync(asset, version, null, null, ct);
        var resumed = false;
        for (int i = 0; i < 2; i++)
        {
            using var socket = await tcp.AcceptTcpClientAsync(ct);
            using var stream = socket.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            while (await reader.ReadLineAsync(ct) is { Length: > 0 } line)
                if (i == 1 && line.Equals("Range: bytes=2048-", StringComparison.OrdinalIgnoreCase)) resumed = true;
            var partial = i == 1 && honorRange && resumed;
            var head = partial ? "206 Partial Content\r\nContent-Range: bytes 2048-8191/8192\r\nContent-Length: 6144"
                : "200 OK\r\nContent-Length: 8192";
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {head}\r\nConnection: close\r\n\r\n"), ct);
            await stream.WriteAsync(i == 0 ? bytes[..2048] : partial ? bytes[2048..] : bytes, ct);
        }
        var path = await task;
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.True(resumed);
        tcp.Stop();
        Assert.Equal(path, await SelfUpdateDownloader.DownloadAsync(asset, version, null, null, ct));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InvalidRangeOrChangedValidatorRestartsWithoutAppending(bool hasHash)
    {
        using var tmp = new TempDir();
        var part = tmp.MakeFile("download.part", "OLD");
        File.WriteAllText(part + ".etag", "\"old\"");
        var requests = 0;
        using var http = new HttpClient(new ResponseHandler(request =>
        {
            requests++;
            if (requests == 1)
            {
                Assert.Equal(3, request.Headers.Range!.Ranges.Single().From);
                var partial = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new StringContent("DEF") };
                partial.Content.Headers.ContentRange = new ContentRangeHeaderValue(hasHash ? 4 : 3, hasHash ? 6 : 5, hasHash ? 7 : 6);
                partial.Headers.ETag = new EntityTagHeaderValue("\"changed\"");
                return partial;
            }
            Assert.Null(request.Headers.Range);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("ABCDEF") };
        }));
        await ResumeDownload.ReceiveAsync(http, () => new HttpRequestMessage(HttpMethod.Get, "https://example.invalid/package"),
            part, 6, hasHash, (_, _, _) => { }, default);
        Assert.Equal(2, requests);
        Assert.Equal("ABCDEF", File.ReadAllText(part));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("W/\"old\"")]
    public async Task UnhashedPartialRequiresStrongValidator(string? etag)
    {
        using var tmp = new TempDir();
        var part = tmp.MakeFile("download.part", "OLD");
        if (etag != null) File.WriteAllText(part + ".etag", etag);
        using var http = new HttpClient(new ResponseHandler(request =>
        {
            Assert.Null(request.Headers.Range);
            Assert.Null(request.Headers.IfRange);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("ABCDEF") };
        }));
        await ResumeDownload.ReceiveAsync(http, () => new HttpRequestMessage(HttpMethod.Get, "https://example.invalid/package"),
            part, 0, false, (_, _, _) => { }, default);
        Assert.Equal("ABCDEF", File.ReadAllText(part));
    }

    sealed class ResponseHandler(Func<HttpRequestMessage,HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }

    [Theory]
    [InlineData(FileShare.None)]
    [InlineData(FileShare.Read)]
    public async Task RollbackReadOnlyAndLockedTargets(FileShare share)
    {
        using var tmp = new TempDir();
        var root = tmp.MakeDir("client");
        var path = tmp.MakeFile("client/a.exe", "old");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        var busy = tmp.MakeFile("client/busy.dat", "untouched");
        var package = Zip(tmp, "locked.zip", new() { ["a.exe"] = "new"u8.ToArray(), ["busy.dat"] = "changed"u8.ToArray() });
        var archive = new Uri(package.Url).LocalPath;
        using (File.Open(busy, FileMode.Open, FileAccess.Read, share))
        {
            var error = await Assert.ThrowsAsync<IOException>(() => ClientInstall.ApplyAsync(root, archive, [], [], () => Task.CompletedTask, default));
            Assert.Contains("文件被占用", error.Message);
            Assert.Contains(Path.GetFullPath(busy), error.Message);
        }
        Assert.Equal("old", File.ReadAllText(path));
        Assert.True(File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly));
        Assert.Equal("untouched", File.ReadAllText(busy));
        foreach (var file in Directory.GetFiles(tmp.Path, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
    }

    [Fact]
    public void ServerFailureUsesOnlyCurrentBackup()
    {
        using var tmp = new TempDir();
        var previous = tmp.MakeFile("EpinelPS/db.json", "mine");
        var target = Path.GetDirectoryName(previous)!;
        var stage = tmp.MakeDir("stage");
        var backup = Path.Combine(tmp.Path, "same-operation");
        var unrelated = tmp.MakeFile("EpinelPS.bak-999/db.json", "other");
        Assert.Throws<IOException>(() => ServerPackageManager.SwapServer(stage, target, backup, "1.0"));
        Assert.Equal("mine", File.ReadAllText(previous));
        Assert.Equal("other", File.ReadAllText(unrelated));
        Assert.False(Directory.Exists(backup));
    }

    [Theory]
    [InlineData("client")]
    [InlineData("client/official")]
    [InlineData("server/official")]
    public async Task OfficialOverlapBlocksUpdateBeforeFetchingManifests(string relative)
    {
        using var tmp = new TempDir();
        var cfg = new AppConfig { Root = tmp.Path, ClientRel = "client", ServerRel = "server",
            OfficialRoot = Path.GetFullPath(Path.Combine(tmp.Path, relative)) };
        using var job = new JobHandle(JobKind.UpdateAll, "overlap");
        var error = await Assert.ThrowsAsync<EnvException>(() => PrivateUpdate.RunAsync(cfg, job, new Progress<string>()));
        Assert.Contains("不得覆盖官服", error.Message);
        Assert.Empty(Directory.GetFileSystemEntries(tmp.Path));
    }

    [Fact]
    public void DifferentManifestTargetsBlockWrites()
    {
        var client = new ClientState(ClientStatus.UpdateAvailable, "1.0", "2.0", new ClientManifest(), null, [], null);
        var server = new ServerPackageState(ServerPackageStatus.Installed, "1.0", "1.0", null, new ServerManifest(), true);
        Assert.Throws<EnvException>(() => PrivateUpdate.Validate(client, server));
        Assert.Throws<EnvException>(() => PrivateUpdate.Validate(client, server with { TargetVersion = "2.0", LocalVersion = "3.0" }));
    }

    [Fact]
    public async Task PartsReusedAfterSecondVolumeUnavailable()
    {
        using var tmp = new TempDir();
        var a = tmp.MakeFile("a", "AAA");
        var b = tmp.MakeFile("b", "BBB");
        ClientPart Part(string file) => new() { Url = new Uri(file).AbsoluteUri, Size = 3, Sha256 = UpdateFileOps.Sha256File(file) };
        var artifact = new ClientArtifact { Parts = [Part(a), Part(b)], Size = 6,
            Sha256 = Convert.ToHexString(SHA256.HashData("AAABBB"u8)) };
        var tag = Guid.NewGuid().ToString("N");
        File.Move(b, b + ".hold");
        await Assert.ThrowsAsync<SelfUpdateException>(() => ClientManager.DownloadPartsAsync(artifact, tag, null, null, default));
        File.Move(a, a + ".hold");
        File.Move(b + ".hold", b);
        var result = await ClientManager.DownloadPartsAsync(artifact, tag, null, null, default);
        Assert.Equal("AAABBB", File.ReadAllText(result));
    }

    static ClientArtifact Zip(TempDir tmp, string name, Dictionary<string, byte[]> files)
    {
        var file = Path.Combine(tmp.Path, name);
        using (var archive = ZipFile.Open(file, ZipArchiveMode.Create))
            foreach (var (path, bytes) in files)
            {
                using var output = archive.CreateEntry(path).Open();
                output.Write(bytes);
            }
        return new ClientArtifact { Url = new Uri(file).AbsoluteUri, Size = new FileInfo(file).Length,
            Sha256 = UpdateFileOps.Sha256File(file) };
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExistingClientAndServerUpdatedWithSavePreserved(bool corruptServer)
    {
        using var tmp = new TempDir();
        var cfg = new AppConfig { Root = tmp.Path, ClientRel = "client", ServerRel = "server", ClientManifestUrls = [], ServerManifestUrls = [] };
        var version = tmp.MakeFile("client/sail_files/sail_version.dat", "NIKKE.PC_Offcial_GL_155.6.10");
        tmp.MakeFile("server/EpinelPS.exe", "old");
        tmp.MakeFile("server/.laplacehub-server.json", "{\"version\":\"155.6.10\"}");
        var db = tmp.MakeFile("server/db.json", "mine");
        var m = new ClientManifest { Version = "155.6.11",
            Base = Zip(tmp, "client.zip", new()
            {
                ["sail_files/sail_version.dat"] = "NIKKE.PC_Offcial_GL_155.6.11"u8.ToArray(),
                ["Launcher/nikke_launcher.exe"] = "fixture-launcher"u8.ToArray(),
                ["Launcher/intl_service/intl_cacert.pem"] = "official"u8.ToArray(),
                ["Launcher/cacert.pem"] = "official"u8.ToArray(),
                ["NIKKE/game/nikke_Data/Plugins/x86_64/intl_cacert.pem"] = "official"u8.ToArray()
            }),
            Patches = Zip(tmp, "patch.zip", new()
            {
                ["myCA.pem"] = "fixture"u8.ToArray(), ["Launcher/nikke_launcher.exe"] = "new launcher"u8.ToArray()
            })
        };
        var markers = ServerFeaturePatches.Catalog.SelectMany(p => p.Markers)
            .SelectMany(k => (k.Unicode ? Encoding.Unicode : Encoding.UTF8).GetBytes(k.Text)).ToArray();
        var files = new Dictionary<string,byte[]> { ["EpinelPS/db.json"] = "seed"u8.ToArray() };
        if (!corruptServer) files["EpinelPS/EpinelPS.exe"] = markers;
        var bundle = Zip(tmp, "server.zip", files);
        var serverManifest = new ServerManifest { Version = m.Version, Sha256 = bundle.Sha256, TotalSize = bundle.Size,
            Parts = [new ClientPart { Url = bundle.Url, Size = bundle.Size, Sha256 = bundle.Sha256 }] };
        cfg.ClientManifestUrl = new Uri(tmp.MakeFile("client.json", JsonSerializer.Serialize(m))).AbsoluteUri;
        cfg.ServerManifestUrl = new Uri(tmp.MakeFile("server.json", JsonSerializer.Serialize(serverManifest))).AbsoluteUri;
        using var job = new JobHandle(JobKind.UpdateAll, "test");
        if (corruptServer)
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => PrivateUpdate.RunAsync(cfg, job, new Progress<string>()));
            Assert.Contains("155.6.10", File.ReadAllText(version));
            Assert.Equal("mine", File.ReadAllText(db));
            Assert.Equal("old", File.ReadAllText(cfg.ServerExePath!));
            return;
        }
        await PrivateUpdate.RunAsync(cfg, job, new Progress<string>());
        Assert.Equal(100, job.Percent);
        Assert.Contains("155.6.11", File.ReadAllText(version));
        Assert.Equal(m.Version, VersionService.ReadServer(cfg).Version);
        Assert.Equal("mine", File.ReadAllText(db));
        Assert.Equal(markers, File.ReadAllBytes(cfg.ServerExePath!));
    }
}
