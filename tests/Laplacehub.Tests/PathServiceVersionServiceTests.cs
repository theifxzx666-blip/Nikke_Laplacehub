using System.Text;
using Laplacehub.Core;

namespace Laplacehub.Tests;

public class VersionServiceTests
{
    [Fact]
    public void ReadClientRoot_Utf16_ReturnsVersion()
    {
        using var tmp = new TempDir();
        Directory.CreateDirectory(System.IO.Path.Combine(tmp.Path, "sail_files"));
        File.WriteAllBytes(System.IO.Path.Combine(tmp.Path, "sail_files", "sail_version.dat"),
            Encoding.Unicode.GetBytes("NIKKE.PC_Offcial_GL_153.6.10"));

        var v = VersionService.ReadClientRoot(tmp.Path);
        Assert.Equal("153.6.10", v.Version);
        Assert.Equal(VersionService.SourceSailVersion, v.Source);
        Assert.Null(v.Error);
    }

    [Fact]
    public void ReadClientRoot_MissingRoot_ReturnsError()
    {
        var v = VersionService.ReadClientRoot(null);
        Assert.Null(v.Version);
        Assert.Equal(VersionService.SourceNone, v.Source);
        Assert.False(string.IsNullOrWhiteSpace(v.Error));
    }

    [Fact]
    public void ReadServer_StampWins()
    {
        using var tmp = new TempDir();
        var server = tmp.MakeDir("EpinelPS");
        File.WriteAllText(System.IO.Path.Combine(server, "EpinelPS.exe"), "x");
        File.WriteAllText(System.IO.Path.Combine(server, "gameconfig.json"), """{"TargetVersion":"153.6.10"}""");
        File.WriteAllText(System.IO.Path.Combine(server, ".laplacehub-server.json"), """{"version":"154.8.6"}""");

        var cfg = new AppConfig { Root = tmp.Path, ServerRel = "EpinelPS" };
        var v = VersionService.ReadServer(cfg);
        Assert.Equal("154.8.6", v.Version);
        Assert.Equal(VersionService.SourceStamp, v.Source);
        Assert.Equal("153.6.10", v.GameVersion);   // 原始来源仍保留，便于解释
    }

    [Fact]
    public void ReadServer_GameConfigFallback()
    {
        using var tmp = new TempDir();
        var server = tmp.MakeDir("EpinelPS");
        File.WriteAllText(System.IO.Path.Combine(server, "EpinelPS.exe"), "x");
        File.WriteAllText(System.IO.Path.Combine(server, "gameconfig.json"), """{"TargetVersion":"153.6.10"}""");

        var cfg = new AppConfig { Root = tmp.Path, ServerRel = "EpinelPS" };
        var v = VersionService.ReadServer(cfg);
        Assert.Equal("153.6.10", v.Version);
        Assert.Equal(VersionService.SourceGameConfig, v.Source);
    }

    [Fact]
    public void ReadServer_NoSources_ReturnsError()
    {
        using var tmp = new TempDir();
        var cfg = new AppConfig { Root = tmp.Path, ServerRel = "EpinelPS" };
        var v = VersionService.ReadServer(cfg);
        Assert.Null(v.Version);
        Assert.Equal(VersionService.SourceNone, v.Source);
        Assert.False(string.IsNullOrWhiteSpace(v.Error));
    }

    [Theory]
    [InlineData("153.6.10", "154.8.6", "需更新")]
    [InlineData("155.0.0", "154.8.6", "较新")]
    [InlineData("154.8.6", "154.8.6", "最新")]
    public void Describe_ExplainsState(string local, string target, string expect)
        => Assert.Contains(expect, VersionService.Describe(local, target));

    [Fact]
    public void Describe_NotInstalled()
        => Assert.Contains("未安装", VersionService.Describe(null, "154.8.6"));
}

public class PathServiceTests
{
    static string MakeClient(TempDir tmp, string name = "NIKKEG")
    {
        var dir = tmp.MakeDir(name);
        Directory.CreateDirectory(System.IO.Path.Combine(dir, "sail_files"));
        File.WriteAllText(System.IO.Path.Combine(dir, "sail_files", "sail_version.dat"), "x");
        return dir;
    }

    static string MakeServer(TempDir tmp, string name = "EpinelPS")
    {
        var dir = tmp.MakeDir(name);
        File.WriteAllText(System.IO.Path.Combine(dir, "EpinelPS.exe"), "x");
        return dir;
    }

    [Fact]
    public void Apply_ClientHit_SetsRootAndClientRel()
    {
        using var tmp = new TempDir();
        var client = MakeClient(tmp);
        var cfg = new AppConfig();

        var (updated, changed) = PathService.Apply(cfg, new PathHit(PathKind.Client, client, "154.8.6", null));

        Assert.True(changed);
        Assert.Equal(tmp.Path, updated.Root);
        Assert.Equal("NIKKEG", updated.ClientRel);
    }

    [Fact]
    public void Apply_ServerHit_FindsClientSibling()
    {
        using var tmp = new TempDir();
        var client = MakeClient(tmp);
        var server = MakeServer(tmp);
        var cfg = new AppConfig();

        var (updated, changed) = PathService.Apply(cfg, new PathHit(PathKind.Server, server, null, null));

        Assert.True(changed);
        Assert.Equal("EpinelPS", updated.ServerRel);
        Assert.Equal("NIKKEG", updated.ClientRel);
        Assert.Equal(tmp.Path, updated.Root);
    }

    [Fact]
    public void Apply_OfficialHit_OnlySetsOfficialRoot()
    {
        using var tmp = new TempDir();
        var official = tmp.MakeDir("official");
        var cfg = new AppConfig { Root = tmp.Path };

        var (updated, changed) = PathService.Apply(cfg, new PathHit(PathKind.Official, official, "154.8.6", null));

        Assert.True(changed);
        Assert.Equal(official, updated.OfficialRoot);
        Assert.Equal(tmp.Path, updated.Root);
    }

    [Fact]
    public void Apply_SameClient_NoChange()
    {
        using var tmp = new TempDir();
        var client = MakeClient(tmp);
        var cfg = new AppConfig { Root = tmp.Path, ClientRel = "NIKKEG" };

        var (_, changed) = PathService.Apply(cfg, new PathHit(PathKind.Client, client, "154.8.6", null));
        Assert.False(changed);
    }

    [Fact]
    public void IsConfigured_FalseWithoutRoot()
    {
        Assert.False(PathService.IsConfigured(new AppConfig()));
        Assert.False(PathService.IsConfigured(null));
    }

    [Fact]
    public void ClientConfigured_RequiresSailVersion()
    {
        using var tmp = new TempDir();
        var cfg = new AppConfig { Root = tmp.Path, ClientRel = "NIKKEG" };
        Assert.False(PathService.ClientConfigured(cfg));
        MakeClient(tmp);
        Assert.True(PathService.ClientConfigured(cfg));
    }
}
