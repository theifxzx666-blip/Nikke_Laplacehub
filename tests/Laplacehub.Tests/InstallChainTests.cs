using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Laplacehub.Core;

namespace Laplacehub.Tests;

/// <summary>安装链集成测试：本地回环 HTTP 供包 → ClientManager.InstallAsync → 校验文件与版本戳。</summary>
public class InstallChainTests
{
    [Fact]
    public async Task PatchArchiveReusesOnlyMatchingContent()
    {
        using var tmp = new TempDir();
        var zip = tmp.MakeFile("fixture.zip", Guid.NewGuid().ToString());
        var hash = SelfUpdateDownloader.Sha256File(zip);
        var dest = Path.Combine(Path.GetTempPath(), "Laplacehub-update", "client-patches-" + hash, "pkg.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.Copy(zip, dest);
        var manifest = new ClientManifest { Patches = new ClientArtifact { Sha256 = hash } };
        Assert.Equal(dest, await ClientManager.DownloadPatchArchiveAsync(manifest, CancellationToken.None));
        manifest.Patches.Sha256 = new string('.', 64);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            ClientManager.DownloadPatchArchiveAsync(manifest, CancellationToken.None));
    }

    [Fact]
    public async Task InstallAsync_DownloadsExtractsAndStamps()
    {
        using var server = new LoopbackServer();
        var baseZip = MakeZip(new Dictionary<string, string>
        {
            ["probe.txt"] = "hello-laplacehub",
            ["Launcher/nikke_launcher.exe"] = "test-old",
            ["Launcher/intl_service/intl_cacert.pem"] = "test",
            ["Launcher/cacert.pem"] = "official",
            ["NIKKE/game/nikke_Data/Plugins/x86_64/intl_cacert.pem"] = "test"
        });
        var patchesZip = MakeZip(new Dictionary<string, string>
        {
            ["myCA.pem"] = "fixture",
            ["Launcher/nikke_launcher.exe"] = "test-new"
        });
        server.Add("/base.zip", baseZip);
        server.Add("/patches.zip", patchesZip);
        server.Start();

        var dir = TempDir();
        try
        {
            var root = Path.Combine(dir, "root");
            var cfg = new AppConfig { Root = root, ClientRel = "NIKKE" };
            var m = new ClientManifest
            {
                Schema = 1,
                Product = "test",
                Version = "9.9.9",
                Base = Artifact(server, "/base.zip", baseZip),
                Patches = Artifact(server, "/patches.zip", patchesZip)
            };

            var logs = new System.Collections.Concurrent.ConcurrentQueue<(string Code, string Message)>();
            await ClientManager.InstallAsync(cfg, m, null,
                (_, code, _, message) => logs.Enqueue((code, message)), CancellationToken.None);

            Assert.True(File.Exists(Path.Combine(root, "NIKKE", "probe.txt")));
            Assert.Equal("hello-laplacehub", File.ReadAllText(Path.Combine(root, "NIKKE", "probe.txt")));

            // 935 启动器完整性校验：Launcher 目录下的 intl_cacert.pem 保持原样；
            // CA 追加到游戏客户端那份 + 启动器信任库 Launcher\cacert.pem
            Assert.Equal("test", File.ReadAllText(Path.Combine(cfg.ClientRoot!, "Launcher/intl_service/intl_cacert.pem")));
            Assert.Contains("fixture", File.ReadAllText(
                Path.Combine(cfg.ClientRoot!, "NIKKE/game/nikke_Data/Plugins/x86_64/intl_cacert.pem")));
            Assert.Contains("fixture", File.ReadAllText(
                Path.Combine(cfg.ClientRoot!, "Launcher/cacert.pem")));
            var stamp = Path.Combine(root, "NIKKE", ".laplacehub-client.json");
            Assert.True(File.Exists(stamp));
            Assert.Contains("9.9.9", File.ReadAllText(stamp));

            Assert.Contains(logs, l => l.Code == "UPD-5000" && l.Message.Contains("安装完成"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task LocalArchiveChecksTargetBeforeWriting()
    {
        using var tmp = new TempDir();
        var cfg = new AppConfig { Root = tmp.Path };
        var zip = Path.Combine(tmp.Path, "patch.zip");
        File.WriteAllBytes(zip, MakeZip(new Dictionary<string, string>
        {
            ["myCA.pem"] = "fixture",
            ["Launcher/nikke_launcher.exe"] = "test"
        }));
        var manifest = new ClientManifest { Patches = new ClientArtifact { Sha256 = SelfUpdateDownloader.Sha256File(zip) } };
        var target = tmp.MakeFile(@"client\NIKKEG\Launcher\nikke_launcher.exe", "unchanged");
        await Assert.ThrowsAsync<FileNotFoundException>(() =>
            ClientManager.ApplyPatchesOnlyAsync(cfg, manifest, null, CancellationToken.None, zip));
        Assert.Equal("unchanged", File.ReadAllText(target));
        var status = await ClientManager.GetPatchStatusAsync(cfg, manifest, null, CancellationToken.None, zip);
        Assert.False(ClientPatcher.AllApplied(status));
    }

    [Fact]
    public async Task InstallAsync_ShaMismatch_Throws()
    {
        using var server = new LoopbackServer();
        var baseZip = MakeZip(new Dictionary<string, string> { ["probe.txt"] = "x" });
        var patchesZip = MakeZip(new Dictionary<string, string>());
        server.Add("/base.zip", baseZip);
        server.Add("/patches.zip", patchesZip);
        server.Start();

        var dir = TempDir();
        try
        {
            var cfg = new AppConfig { Root = Path.Combine(dir, "root"), ClientRel = "NIKKE" };
            var bad = Artifact(server, "/base.zip", baseZip);
            bad.Sha256 = new string('0', 64);
            var m = new ClientManifest
            {
                Schema = 1, Version = "9.9.9", Base = bad,
                Patches = Artifact(server, "/patches.zip", patchesZip)
            };

            await Assert.ThrowsAnyAsync<Exception>(() =>
                ClientManager.InstallAsync(cfg, m, null, null, CancellationToken.None));
        }
        finally { Directory.Delete(dir, true); }
    }

    static ClientArtifact Artifact(LoopbackServer server, string path, byte[] bytes) => new()
    {
        Url = server.Url(path),
        Size = bytes.Length,
        Sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()
    };

    static byte[] MakeZip(Dictionary<string, string> files)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in files)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                w.Write(content);
            }
        }
        return ms.ToArray();
    }

    static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lph-install-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>极简回环 HTTP 服务（TcpListener，避免 HttpListener 的 URL ACL 要求）。</summary>
    sealed class LoopbackServer : IDisposable
    {
        readonly TcpListener _listener;
        readonly Dictionary<string, byte[]> _routes = new();
        readonly CancellationTokenSource _cts = new();
        readonly Task _loop;

        public LoopbackServer()
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            _loop = Task.Run(AcceptLoop);
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        public string Url(string path) => $"http://127.0.0.1:{Port}{path}";
        public void Add(string path, byte[] body) => _routes[path] = body;
        public void Start() { }

        async Task AcceptLoop()
        {
            while (!_cts.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await _listener.AcceptTcpClientAsync(_cts.Token); }
                catch { return; }

                _ = Task.Run(async () =>
                {
                    using (client)
                    using (var stream = client.GetStream())
                    {
                        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                        var requestLine = await reader.ReadLineAsync() ?? "";
                        string? line;
                        while ((line = await reader.ReadLineAsync()) is { Length: > 0 }) { }
                        if (line is null) return;

                        var path = requestLine.Split(' ').ElementAtOrDefault(1) ?? "/";
                        if (!_routes.TryGetValue(path, out var body))
                        {
                            var notFound = Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                            await stream.WriteAsync(notFound);
                            return;
                        }

                        var head = $"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
                        await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
                        await stream.WriteAsync(body);
                    }
                });
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            try { _listener.Stop(); } catch { }
            try { _loop.Wait(TimeSpan.FromSeconds(2)); } catch { }
        }
    }
}
