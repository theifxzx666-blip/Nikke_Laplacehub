using System.IO.Compression;
using Laplacehub.Core;
using Laplacehub.Data;
using Laplacehub.Services;

namespace Laplacehub.Tests;

public class LaplaceExperienceTests
{
    static string Temp() => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "lap-" + Guid.NewGuid().ToString("N"))).FullName;

    [Theory]
    [InlineData("https://localhost", true)]
    [InlineData("https://127.0.0.1:443", true)]
    [InlineData("https://localhost.example.org", false)]
    [InlineData("https://example.org", false)]
    [InlineData("http://localhost", false)]
    public void SeedScope(string address, bool expected) => Assert.Equal(expected, StarterSave.Local(address));

    [Fact]
    public void OtherAccountNotDetected()
    {
        var path = Path.Combine(Temp(), "db.json");
        File.WriteAllText(path, """{"Users":[{"Username":"other","ID":966409623}]}""");
        Assert.Null(StarterSave.Read(path));
    }

    [Fact]
    public void SameNoteBackupsRemainDistinctAndCanRestore()
    {
        var dir = Temp();
        var path = Path.Combine(dir, "db.json");
        File.WriteAllText(path, """{"Users":[{"ID":1}]}""");
        var archives = new ArchiveService(new LogService());
        Assert.True(archives.Locate(path, scanDrives:false));
        var first = archives.Create("progress");
        var second = archives.Create("progress");
        Assert.NotEqual(first, second);
        File.WriteAllText(path, """{"Users":[{"ID":2}]}""");
        archives.Restore(archives.List().Single(x => x.Path == first));
        Assert.Contains("\"ID\":1", File.ReadAllText(path));
        Assert.Equal(3, archives.List().Count);
    }

    [Fact]
    public void UnexpectedFileRejectedBeforeRestore()
    {
        var dir = Temp();
        var path = Path.Combine(dir, "db.json");
        File.WriteAllText(path, """{"Users":[]}""");
        var archives = new ArchiveService(new LogService());
        archives.Locate(path, scanDrives:false);
        var zip = archives.Create();
        using (var data = ZipFile.Open(zip, ZipArchiveMode.Update))
            data.CreateEntry("unrelated.txt");
        Assert.Throws<InvalidDataException>(() => archives.Restore(archives.List().Single()));
        Assert.Single(archives.List());
        Assert.False(File.Exists(Path.Combine(dir, "unrelated.txt")));
    }

    [Fact]
    public async Task ParallelPartsAreOrderedAndReusableWithoutSource()
    {
        string dir = Temp();
        var artifact = new ClientArtifact();
        using var expected = new MemoryStream();
        foreach (int n in new[] { 131072, 2048, 913 })
        {
            string path = Path.Combine(dir, $"p{n}");
            var bytes = new byte[n];
            new Random(n).NextBytes(bytes);
            File.WriteAllBytes(path, bytes);
            expected.Write(bytes);
            artifact.Parts.Add(new ClientPart { Url = new Uri(path).AbsoluteUri, Size = n, Sha256 = SelfUpdateDownloader.Sha256File(path) });
        }
        artifact.Size = expected.Length;
        artifact.Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(expected.ToArray()));
        string tag = Guid.NewGuid().ToString("N");
        Task<string> Run() => ClientManager.DownloadPartsAsync(artifact, tag, null, null, default);
        var result = await Run();
        Assert.Equal(expected.ToArray(), File.ReadAllBytes(result));
        foreach (var part in artifact.Parts) part.Url += ".absent";
        Assert.Equal(result, await Run());
    }
}
