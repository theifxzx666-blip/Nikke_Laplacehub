using System.IO.Compression;
using Laplacehub.Core;
using Laplacehub.Views;

namespace Laplacehub.Tests;

public class ExperienceTests
{
    static string Workspace() => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),
        "lh-experience-" + Guid.NewGuid().ToString("N"))).FullName;

    [Theory]
    [InlineData("Request finished HTTP/1.1 GET /sample - 503 0 - 12ms", LogLevel.Error)]
    [InlineData("Request finished HTTP/2 POST /sample - 401 - 10ms", LogLevel.Warning)]
    [InlineData("POST /sample: 200", LogLevel.Success)]
    [InlineData("crit: failure", LogLevel.Error)]
    [InlineData("Application started", LogLevel.Success)]
    [InlineData("dbug: EF", LogLevel.Debug)]
    public void ServerLevel(string line, LogLevel expected) =>
        Assert.Equal(expected, LogPanel.ParseServerLine(line).Level);

    [Theory]
    [InlineData("Authorization: Bearer privatevalue")]
    [InlineData("POST /?token=privatevalue&x=1")]
    [InlineData("{\"password\":\"privatevalue\"}")]
    [InlineData("Cookie: id=abc; session=privatevalue")]
    public void SecretsAreNotDisplayed(string line) =>
        Assert.DoesNotContain("privatevalue", LogPanel.ParseServerLine(line).Text);

    [Fact]
    public void RejectWrongOfflineVersion() =>
        Assert.Throws<InvalidDataException>(() => ClientManager.OfflinePatchManifest("154.8.6"));

    [Fact]
    public async Task EmbeddedPatchMustMatch()
    {
        var path = Path.Combine(Workspace(), "patch.zip");
        var artifact = new ClientArtifact { Size = 718730, Sha256 = new string('0',64) };
        Assert.False(await ClientManager.TryBundledPatchAsync(artifact, path, default));
        Assert.False(File.Exists(path));
        if (!typeof(ClientManager).Assembly.GetManifestResourceNames().Contains("ClientPatchArchive")) return;
        artifact = ClientManager.OfflinePatchManifest("155.6.11").Patches;
        Assert.True(await ClientManager.TryBundledPatchAsync(artifact, path, default));
        ClientManager.VerifyPatchArchive(path, artifact);
    }

    [Fact]
    public async Task ResumeStopsAtCorruptionOrPartialPart()
    {
        using var input = new MemoryStream("abcxyzab"u8.ToArray());
        var part = new ClientPart { Size = 3, Sha256 = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad" };
        Assert.True(await ClientManager.VerifyNextPartAsync(input, part, default));
        Assert.False(await ClientManager.VerifyNextPartAsync(input, part, default));
        Assert.Equal(3, input.Position);
        input.Position = 6;
        Assert.False(await ClientManager.VerifyNextPartAsync(input, part, default));
        Assert.Equal(6, input.Position);
    }

    [Fact]
    public void LongLogDoesNotBlockFollowingLines()
    {
        var path = Path.Combine(Workspace(), "large.log");
        File.WriteAllText(path, "start\n");
        var reader = new Laplacehub.Services.LogTail();
        Assert.Single(reader.ReadNew(path));
        File.AppendAllText(path, new string('x', 1100000) + "\nnext\n");
        Assert.Contains("1 MiB", Assert.Single(reader.ReadNew(path)));
        Assert.Equal("next", Assert.Single(reader.ReadNew(path)));
    }

    [Fact]
    public void NativeServerLogUsesFileTimestampAndLevel()
    {
        var dir = Workspace();
        File.WriteAllText(Path.Combine(dir, "missing-handlers.log"), "");
        var path = Path.Combine(dir, "app-20261231.log");
        File.WriteAllText(path, "2026-12-31 21:55:36,567 [21] DEBUG EpinelPS.Utils.Logging - sample\n");
        Assert.Equal(path, LogPanel.LatestServerLog(dir));
        var row = LogPanel.ParseServerLine(File.ReadLines(path).First());
        Assert.Equal(LogLevel.Debug, row.Level);
        Assert.Equal(new DateTime(2026,12,31,21,55,36,567), row.Time);
        Assert.Equal("sample", row.DisplayText);
    }

    [Fact]
    public void DiagnosticExportMasksOldConsoleLines()
    {
        var file = Path.Combine(Workspace(), "console.log");
        File.WriteAllText(file, "Authorization: Bearer privatevalue\nGET /api?token=privatevalue&test=1\n");
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
            DiagnosticsService.AddLogEntry(zip, file, "console.log", 1024, 128);
        memory.Position = 0;
        using var read = new ZipArchive(memory);
        using var reader = new StreamReader(read.Entries.Single().Open());
        var exported = reader.ReadToEnd();
        Assert.DoesNotContain("privatevalue", exported);
        Assert.Contains("&test=1", exported);
    }

    [Fact]
    public void InsufficientSpace() =>
        Assert.Throws<IOException>(() => ClientManager.RequireSpace(Workspace(), long.MaxValue, "test"));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InstallAndRecover(bool fail)
    {
        var folder = Workspace();
        var root = Directory.CreateDirectory(Path.Combine(folder, "client")).FullName;
        string FileAt(string name) => Path.Combine(root, name);
        foreach (var name in new[] { "existing", "retired", "config", "save" }) File.WriteAllText(FileAt(name), "old");
        var zip = Path.Combine(folder, "test.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            foreach (var name in new[] { "existing", "added" })
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write("new");
            }
        Task Install() => ClientInstall.ApplyAsync(root, zip, ["retired"], ["config"], () =>
        {
            File.WriteAllText(FileAt("config"), "changed");
            if (fail) throw new IOException("simulated");
            return Task.CompletedTask;
        }, default);
        if (fail) await Assert.ThrowsAsync<IOException>(Install);
        else await Install();
        Assert.Equal(fail ? "old" : "new", File.ReadAllText(FileAt("existing")));
        Assert.Equal(fail ? "old" : "changed", File.ReadAllText(FileAt("config")));
        Assert.Equal(fail, File.Exists(FileAt("retired")));
        Assert.Equal(!fail, File.Exists(FileAt("added")));
        Assert.Equal("old", File.ReadAllText(FileAt("save")));
    }
}
