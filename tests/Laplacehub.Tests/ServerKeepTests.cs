using Laplacehub.Core;

namespace Laplacehub.Tests;

/// <summary>
/// 重装服务端时的保留规则。12-13 的新机崩过一次后，目录里留下一个 0 字节的
/// epinelps.db；它当时在 BuiltInKeep 里，会把新包内的种子库挡在门外，
/// 于是「修复」按多少次都起不来。
/// </summary>
public class ServerKeepTests
{
    static string NewDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lph-keep-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void EmptyDb_CountsAsShell()
    {
        var dir = NewDir();
        try
        {
            var p = Path.Combine(dir, "epinelps.db");
            File.WriteAllBytes(p, Array.Empty<byte>());
            Assert.True(ServerPackageManager.IsEmptyDbFile(p));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void DbWithContent_IsNotShell()
    {
        var dir = NewDir();
        try
        {
            var p = Path.Combine(dir, "epinelps.db");
            File.WriteAllBytes(p, new byte[] { 0x53, 0x51, 0x4C, 0x69 });  // "SQLi"
            Assert.False(ServerPackageManager.IsEmptyDbFile(p));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void MissingDb_IsNotShell()
    {
        var dir = NewDir();
        try { Assert.False(ServerPackageManager.IsEmptyDbFile(Path.Combine(dir, "nope.db"))); }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void EmptyShell_DroppedFromKeep_SoSeedCanLand()
    {
        var keep = ServerPackageManager.EffectiveKeep(
            new[] { "db.json", "epinelps.db", "site.pfx" }, dropEmptyDb: true);

        Assert.DoesNotContain("epinelps.db", keep, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("db.json", keep);
        Assert.Contains("site.pfx", keep);
    }

    [Fact]
    public void RealDb_StaysInKeep()
    {
        var keep = ServerPackageManager.EffectiveKeep(
            new[] { "db.json", "epinelps.db" }, dropEmptyDb: false);

        Assert.Contains("epinelps.db", keep, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void Keep_DedupedCaseInsensitively()
    {
        var keep = ServerPackageManager.EffectiveKeep(
            new[] { "db.json", "DB.JSON", "site.pfx", " " }, dropEmptyDb: false);

        Assert.Equal(2, keep.Count);
    }
}
