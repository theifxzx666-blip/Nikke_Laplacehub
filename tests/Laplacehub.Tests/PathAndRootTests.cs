using Laplacehub.Core;

namespace Laplacehub.Tests;

/// <summary>临时目录夹具：每个用例一个干净目录，结束即删。</summary>
public sealed class TempDir : IDisposable
{
    public string Path { get; }

    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lph-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string MakeDir(params string[] parts)
    {
        var p = System.IO.Path.Combine(new[] { Path }.Concat(parts).ToArray());
        Directory.CreateDirectory(p);
        return p;
    }

    public string MakeFile(string relative, string content = "x")
    {
        var p = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(p)!);
        File.WriteAllText(p, content);
        return p;
    }

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); } catch { }
    }
}

public class RootResolverTests
{
    [Fact]
    public void Normalize_UnderRoot_ReturnsRelative()
    {
        var rel = RootResolver.Normalize(@"C:\Game", @"C:\Game\NIKKEG", "fallback");
        Assert.Equal("NIKKEG", rel);
    }

    [Fact]
    public void Normalize_OutsideRoot_ReturnsAbsolute()
    {
        var rel = RootResolver.Normalize(@"C:\Game", @"D:\Other\NIKKEG", "fallback");
        Assert.Equal(@"D:\Other\NIKKEG", rel);
    }

    [Fact]
    public void Normalize_RelativeInput_PassesThrough()
    {
        var rel = RootResolver.Normalize(@"C:\Game", @"client\NIKKEG", "fallback");
        Assert.Equal(@"client\NIKKEG", rel);
    }

    [Fact]
    public void Normalize_EmptyInput_UsesFallback()
    {
        Assert.Equal("fb", RootResolver.Normalize(@"C:\Game", "  ", "fb"));
    }

    [Fact]
    public void RelFromDirs_BothInsideRoot_AreRelative()
    {
        var (client, server) = RootResolver.RelFromDirs(@"C:\Game", @"C:\Game\NIKKEG", @"C:\Game\EpinelPS");
        Assert.Equal("NIKKEG", client);
        Assert.Equal("EpinelPS", server);
    }

    [Fact]
    public void RelFromDirs_ServerOutside_StaysAbsolute()
    {
        var (client, server) = RootResolver.RelFromDirs(@"C:\Game", @"C:\Game\NIKKEG", @"E:\Servers\EpinelPS");
        Assert.Equal("NIKKEG", client);
        Assert.Equal(@"E:\Servers\EpinelPS", server);
    }

    [Fact]
    public void Compose_FromClientDir_UsesParentAsRoot()
    {
        using var tmp = new TempDir();
        var client = tmp.MakeDir("NIKKEG");
        Directory.CreateDirectory(System.IO.Path.Combine(client, "sail_files"));
        File.WriteAllText(System.IO.Path.Combine(client, "sail_files", "sail_version.dat"), "x");
        var server = tmp.MakeDir("EpinelPS");
        File.WriteAllText(System.IO.Path.Combine(server, "EpinelPS.exe"), "x");

        var (root, clientRel, serverRel) = RootResolver.Compose(client, server);
        Assert.Equal(tmp.Path, root);
        Assert.Equal("NIKKEG", clientRel);
        Assert.Equal("EpinelPS", serverRel);
    }

    [Fact]
    public void Compose_FromServerDir_FindsNoClient_KeepsDefault()
    {
        using var tmp = new TempDir();
        var server = tmp.MakeDir("EpinelPS");
        File.WriteAllText(System.IO.Path.Combine(server, "EpinelPS.exe"), "x");

        var (root, clientRel, _) = RootResolver.Compose(server, null);
        Assert.Equal(tmp.Path, root);
        Assert.Equal(RootResolver.DefaultClientRel, clientRel);
    }
}

public class PathProbeTests
{
    [Fact]
    public void IsClientDir_TrueWhenSailVersionExists()
    {
        using var tmp = new TempDir();
        var dir = tmp.MakeDir("NIKKEG");
        Directory.CreateDirectory(System.IO.Path.Combine(dir, "sail_files"));
        File.WriteAllText(System.IO.Path.Combine(dir, "sail_files", "sail_version.dat"), "x");
        Assert.True(PathProbe.IsClientDir(dir));
    }

    [Fact]
    public void IsClientDir_FalseWhenMarkerMissing()
    {
        using var tmp = new TempDir();
        Assert.False(PathProbe.IsClientDir(tmp.MakeDir("NIKKEG")));
    }

    [Fact]
    public void IsServerDir_TrueForExe()
    {
        using var tmp = new TempDir();
        var dir = tmp.MakeDir("EpinelPS");
        File.WriteAllText(System.IO.Path.Combine(dir, "EpinelPS.exe"), "x");
        Assert.True(PathProbe.IsServerDir(dir));
    }

    [Fact]
    public void IsServerDir_TrueForConfigAndDb()
    {
        using var tmp = new TempDir();
        var dir = tmp.MakeDir("EpinelPS");
        File.WriteAllText(System.IO.Path.Combine(dir, "gameconfig.json"), "{}");
        File.WriteAllText(System.IO.Path.Combine(dir, "db.json"), "{}");
        Assert.True(PathProbe.IsServerDir(dir));
    }

    [Fact]
    public void IsServerDir_FalseWhenOnlyConfig()
    {
        using var tmp = new TempDir();
        var dir = tmp.MakeDir("EpinelPS");
        File.WriteAllText(System.IO.Path.Combine(dir, "gameconfig.json"), "{}");
        Assert.False(PathProbe.IsServerDir(dir));
    }

    [Fact]
    public void FindServerNear_FindsSibling()
    {
        using var tmp = new TempDir();
        var client = tmp.MakeDir("NIKKEG");
        var server = tmp.MakeDir("EpinelPS");
        File.WriteAllText(System.IO.Path.Combine(server, "EpinelPS.exe"), "x");
        Assert.Equal(server, PathProbe.FindServerNear(client));
    }

    [Fact]
    public void FindServerNear_FindsParent()
    {
        using var tmp = new TempDir();
        var parent = tmp.MakeDir("root");
        File.WriteAllText(System.IO.Path.Combine(parent, "EpinelPS.exe"), "x");
        var child = System.IO.Path.Combine(parent, "NIKKEG");
        Directory.CreateDirectory(child);
        Assert.Equal(parent, PathProbe.FindServerNear(child));
    }

    [Fact]
    public void FindServerNear_ReturnsNullWhenAbsent()
    {
        using var tmp = new TempDir();
        var client = tmp.MakeDir("NIKKEG");
        Assert.Null(PathProbe.FindServerNear(client));
    }

    [Fact]
    public void FindClientNear_FindsSibling()
    {
        using var tmp = new TempDir();
        var server = tmp.MakeDir("EpinelPS");
        File.WriteAllText(System.IO.Path.Combine(server, "EpinelPS.exe"), "x");
        var client = tmp.MakeDir("NIKKEG");
        Directory.CreateDirectory(System.IO.Path.Combine(client, "sail_files"));
        File.WriteAllText(System.IO.Path.Combine(client, "sail_files", "sail_version.dat"), "x");

        Assert.Equal(client, PathProbe.FindClientNear(server));
    }

    [Fact]
    public void FindClientNear_ReturnsNullWhenAbsent()
    {
        using var tmp = new TempDir();
        var server = tmp.MakeDir("EpinelPS");
        File.WriteAllText(System.IO.Path.Combine(server, "EpinelPS.exe"), "x");
        Assert.Null(PathProbe.FindClientNear(server));
    }

    [Fact]
    public void Compose_FromServerDir_FindsClientSibling()
    {
        using var tmp = new TempDir();
        var server = tmp.MakeDir("EpinelPS");
        File.WriteAllText(System.IO.Path.Combine(server, "EpinelPS.exe"), "x");
        var client = tmp.MakeDir("NIKKEG");
        Directory.CreateDirectory(System.IO.Path.Combine(client, "sail_files"));
        File.WriteAllText(System.IO.Path.Combine(client, "sail_files", "sail_version.dat"), "x");

        var (root, clientRel, serverRel) = RootResolver.Compose(server, null);
        Assert.Equal(tmp.Path, root);
        Assert.Equal("NIKKEG", clientRel);
        Assert.Equal("EpinelPS", serverRel);
    }

    [Fact]
    public void LooksPrivate_ByFolderName()
    {
        using var tmp = new TempDir();
        var nikkeg = tmp.MakeDir("NIKKEG");
        var nike = tmp.MakeDir("NIKKE");
        Assert.True(PathProbe.LooksPrivate(nikkeg));
        Assert.False(PathProbe.LooksPrivate(nike));
    }
    [Fact]
    public void Scan_CanceledToken_ReturnsEmpty()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var hits = Laplacehub.Core.PathProbe.Scan(2, 500, cts.Token);
        Assert.Empty(hits);
    }
    [Fact]
    public void FindServerNear_SkipsBackupDirs()
    {
        var root = Path.Combine(Path.GetTempPath(), "lph-near-" + Guid.NewGuid().ToString("N"));
        var client = Path.Combine(root, "NIKKEG");
        var bak = Path.Combine(root, "EpinelPS.bak-20261212-085222");
        Directory.CreateDirectory(client);
        Directory.CreateDirectory(bak);
        File.WriteAllText(Path.Combine(bak, "EpinelPS.exe"), "x");
        try
        {
            Assert.Null(Laplacehub.Core.PathProbe.FindServerNear(client));

            var real = Path.Combine(root, "EpinelPS");
            Directory.CreateDirectory(real);
            File.WriteAllText(Path.Combine(real, "EpinelPS.exe"), "x");
            Assert.Equal(real, Laplacehub.Core.PathProbe.FindServerNear(client));
        }
        finally { Directory.Delete(root, true); }
    }
}