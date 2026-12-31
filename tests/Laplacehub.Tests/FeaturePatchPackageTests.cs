using System.IO;
using System.IO.Compression;
using System.Text;
using Laplacehub.Core;

namespace Laplacehub.Tests;

public sealed class FeaturePatchPackageTests
{
    [Fact]
    public void ReadsIndependentPackageMetadata()
    {
        using var memory = new MemoryStream();
        using (var writable = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(writable, "feature-patch.json", "{\"schema\":1,\"serverVersion\":\"154.8.6\",\"revision\":\"test\",\"exeSize\":3,\"exeSha256\":\"" + new string('a', 64) + "\"}");
            Add(writable, "EpinelPS.exe", "exe");
        }
        memory.Position = 0;
        using var zip = new ZipArchive(memory, ZipArchiveMode.Read);
        Assert.Equal("154.8.6", FeaturePatchPackage.ReadMetadata(zip).ServerVersion);
    }

    [Fact]
    public void RejectsWholeServerArchive()
    {
        using var memory = new MemoryStream();
        using var zip = new ZipArchive(memory, ZipArchiveMode.Update, leaveOpen: true);
        Add(zip, "EpinelPS.exe", "exe");
        Add(zip, "db.json", "{}");
        Assert.Throws<InvalidDataException>(() => FeaturePatchPackage.ReadMetadata(zip));
    }

    [Fact]
    public void ReplacesOnlyServerProgramAndRetainsBackup()
    {
        var root = Path.Combine(Path.GetTempPath(), "lh-feature-test", Guid.NewGuid().ToString("N"));
        var cfg = new AppConfig { Root = root, ServerRel = "EpinelPS" };
        var server = cfg.ServerDir!;
        Directory.CreateDirectory(server);
        ServerPackageManager.MarkManaged(cfg, "154.8.6", "");
        var target = Path.Combine(server, "EpinelPS.exe");
        var save = Path.Combine(server, "db.json");
        File.WriteAllText(target, "before");
        File.WriteAllText(save, "save fixture");

        var bytes = ServerFeaturePatches.Catalog.SelectMany(p => p.Markers)
            .SelectMany(m => (m.Unicode ? Encoding.Unicode : Encoding.UTF8).GetBytes(m.Text)).ToArray();
        var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        var path = Path.Combine(root, "patch.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            Add(zip, "feature-patch.json", System.Text.Json.JsonSerializer.Serialize(new
            {
                schema = 1, serverVersion = "154.8.6", revision = "test", exeSize = bytes.Length, exeSha256 = digest
            }));
            using var program = zip.CreateEntry("EpinelPS.exe").Open();
            program.Write(bytes);
        }

        var reports = new List<ServerFeaturePatches.State>();
        Assert.Contains("已应用", FeaturePatchPackage.Apply(cfg, path, reports.Add, CancellationToken.None));
        Assert.Equal(bytes, File.ReadAllBytes(target));
        Assert.Equal("save fixture", File.ReadAllText(save));
        Assert.Equal("before", File.ReadAllText(Directory.GetFiles(server, "EpinelPS.exe.bak", SearchOption.AllDirectories).Single()));
        Assert.Equal(ServerFeaturePatches.Catalog.Length, reports.Count);
        Assert.Equal("test", FeaturePatchPackage.MatchingRevision(target));
        File.WriteAllText(target, "changed after apply");
        Assert.Null(FeaturePatchPackage.MatchingRevision(target));
    }

    static void Add(ZipArchive zip, string name, string text)
    {
        using var entry = zip.CreateEntry(name).Open();
        entry.Write(Encoding.UTF8.GetBytes(text));
    }
}
