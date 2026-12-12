using System.Text;
using System.Text.Json;
using Laplacehub.Core;
using Laplacehub.Services;

namespace Laplacehub.Tests;

public class VersionParsingTests
{
    [Fact]
    public void ReadClientVersion_Utf8_ExtractsVersion()
    {
        using var tmp = new TempDir();
        var file = System.IO.Path.Combine(tmp.Path, "sail_version.dat");
        File.WriteAllText(file, "NIKKE.PC_Offcial_GL_154.8.6", Encoding.UTF8);

        var info = WorkbenchProbe.ReadClientVersion(file);
        Assert.Equal("154.8.6", info.Version);
    }

    [Fact]
    public void ReadClientVersion_Utf16Le_ExtractsVersion()
    {
        using var tmp = new TempDir();
        var file = System.IO.Path.Combine(tmp.Path, "sail_version.dat");
        File.WriteAllBytes(file, Encoding.Unicode.GetBytes("NIKKE.PC_Offcial_GL_153.6.10"));

        var info = WorkbenchProbe.ReadClientVersion(file);
        Assert.Equal("153.6.10", info.Version);
    }

    [Fact]
    public void ReadClientVersion_MissingFile_ReturnsError()
    {
        var info = WorkbenchProbe.ReadClientVersion(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nope.dat"));
        Assert.Null(info.Version);
        Assert.NotNull(info.Error);
    }

    [Theory]
    [InlineData("154.8.6", 154, 8, 6)]
    [InlineData("v1.37.0", 1, 37, 0)]
    [InlineData("nikke_launcher_0.0.6.841", 0, 0, 6)]
    public void ParseVersion_ExtractsNumbers(string text, int major, int minor, int build)
    {
        var v = SelfUpdateChecker.ParseVersion(text);
        Assert.NotNull(v);
        Assert.Equal(major, v!.Major);
        Assert.Equal(minor, v.Minor);
        Assert.Equal(build, v.Build);
    }

    [Fact]
    public void ParseVersion_NoDigits_ReturnsNull()
        => Assert.Null(SelfUpdateChecker.ParseVersion("abc"));

    [Fact]
    public void IsNewer_ComparesVersions()
    {
        Assert.True(SelfUpdateChecker.IsNewer("154.8.6", "153.6.10"));
        Assert.False(SelfUpdateChecker.IsNewer("153.6.10", "154.8.6"));
        Assert.True(SelfUpdateChecker.IsNewer("154.8.6", null));
    }

    [Fact]
    public void IsLower_ComparesVersions()
        => Assert.True(SelfUpdateChecker.IsLower("153.6.10", "154.8.6"));
}

public class ManifestTests
{
    [Fact]
    public void ClientManifest_DeserializesPartsAndVersion()
    {
        const string json = """
        {
          "schema": 1,
          "product": "laplacehub-client",
          "version": "154.8.6",
          "base": {
            "url": "https://x/base.zip.001",
            "size": 869974620,
            "sha256": "AAAA",
            "parts": [
              { "url": "https://x/base.zip.001", "size": 99614720, "sha256": "P1" },
              { "url": "https://x/base.zip.002", "size": 99614720, "sha256": "P2" }
            ]
          },
          "files": { "url": "https://x/files.json", "sha256": "F" },
          "patches": { "url": "https://x/patches.zip", "size": 1, "sha256": "PA" },
          "deltas": [],
          "mirrors": [ "https://ghfast.top/" ]
        }
        """;

        var m = JsonSerializer.Deserialize<ClientManifest>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.NotNull(m);
        Assert.Equal("154.8.6", m!.Version);
        Assert.Equal(2, m.Base.Parts.Count);
        Assert.Equal("P2", m.Base.Parts[1].Sha256);
        Assert.Single(m.Mirrors);
    }

    [Fact]
    public void ServerManifest_DeserializesKeepExistingAndParts()
    {
        const string json = """
        {
          "schema": 1,
          "product": "epinelps",
          "version": "154.8.6",
          "totalSize": 215800000,
          "sha256": "S",
          "extractTo": "server\\EpinelPS",
          "defaultAccount": "acc",
          "keepExisting": [ "db.json" ],
          "parts": [ { "url": "https://x/pkg.zip", "size": 100, "sha256": "P" } ]
        }
        """;

        var m = JsonSerializer.Deserialize<ServerManifest>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.NotNull(m);
        Assert.Equal("154.8.6", m!.Version);
        Assert.Contains("db.json", m.KeepExisting);
        Assert.Single(m.Parts);
    }
}

public class LogFormatTests
{
    [Fact]
    public void FormatLine_IncludesCodeAndEnglish()
    {
        var e = new LogEntry(new DateTime(2026, 12, 12, 9, 30, 0), LogLevel.Warning, "服务端可更新", "UPD-6101", "server update available");
        var line = LogService.FormatLine(e);
        Assert.Contains("2026-12-12 09:30:00", line);
        Assert.Contains("[警告]", line);
        Assert.Contains("[UPD-6101]", line);
        Assert.Contains("服务端可更新", line);
        Assert.Contains("server update available", line);
    }

    [Fact]
    public void FormatLine_OmitsCodeWhenAbsent()
    {
        var e = new LogEntry(DateTime.Now, LogLevel.Info, "就绪");
        var line = LogService.FormatLine(e);
        Assert.DoesNotContain("[—]", line);
        Assert.Contains("就绪", line);
    }
}

public class AppConfigTests
{
    [Fact]
    public void ClientRoot_UsesAbsoluteRelAsIs()
    {
        var cfg = new AppConfig { Root = @"C:\Game", ClientRel = @"E:\Elsewhere\NIKKEG" };
        Assert.Equal(@"E:\Elsewhere\NIKKEG", cfg.ClientRoot);
    }

    [Fact]
    public void ServerExePath_CombinesRootAndRel()
    {
        var cfg = new AppConfig { Root = @"C:\Game", ServerRel = @"server\EpinelPS" };
        Assert.Equal(@"C:\Game\server\EpinelPS\EpinelPS.exe", cfg.ServerExePath);
    }

    [Fact]
    public void ClientRoot_NullWhenRootMissing()
    {
        var cfg = new AppConfig { Root = null };
        Assert.Null(cfg.ClientRoot);
    }

    [Fact]
    public void Validate_WritableTempDir_Ok()
    {
        using var tmp = new TempDir();
        var (ok, error) = RootResolver.Validate(tmp.Path);
        Assert.True(ok, error);
    }

    [Fact]
    public void Validate_MissingDir_Fails()
    {
        var (ok, _) = RootResolver.Validate(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "no-such-" + Guid.NewGuid().ToString("N")));
        Assert.False(ok);
    }
}
