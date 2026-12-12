using Laplacehub.Core;

namespace Laplacehub.Tests;

public class ServerPreflightTests
{
    static string NewDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lph-preflight-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void Missing_EmptyDir_ReturnsAllRequired()
    {
        var dir = NewDir();
        try { Assert.Equal(ServerPreflight.RequiredFiles, ServerPreflight.Missing(dir)); }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Missing_CompleteDir_ReturnsEmpty()
    {
        var dir = NewDir();
        try
        {
            foreach (var f in ServerPreflight.RequiredFiles)
                File.WriteAllText(Path.Combine(dir, f), f == "gamecommon.json" ? """{"SmallNumber":"abc"}""" : "x");
            Assert.Empty(ServerPreflight.Missing(dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Missing_ReportsOnlyAbsentFiles()
    {
        var dir = NewDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "EpinelPS.exe"), "x");
            File.WriteAllText(Path.Combine(dir, "gamecommon.json"), """{"SmallNumber":"abc"}""");
            var missing = ServerPreflight.Missing(dir);
            Assert.DoesNotContain("EpinelPS.exe", missing);
            Assert.DoesNotContain("gamecommon.json", missing);
            Assert.Contains("sodium.dll", missing);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void ValidateGameCommon_ChecksSmallNumber()
    {
        var dir = NewDir();
        try
        {
            var good = Path.Combine(dir, "good.json");
            File.WriteAllText(good, """{"SmallNumber":"abc"}""");
            Assert.Null(ServerPreflight.ValidateGameCommon(good));

            var bad = Path.Combine(dir, "bad.json");
            File.WriteAllText(bad, """{"foo":1}""");
            Assert.NotNull(ServerPreflight.ValidateGameCommon(bad));

            var broken = Path.Combine(dir, "broken.json");
            File.WriteAllText(broken, "{oops");
            Assert.NotNull(ServerPreflight.ValidateGameCommon(broken));
        }
        finally { Directory.Delete(dir, true); }
    }
    [Fact]
    public void BuiltInKeep_ProtectsServerFiles()
    {
        foreach (var name in new[] { "db.json", "epinelps.db", "gamecommon.json", "appsettings.json", "log4net.config", "site.pfx" })
            Assert.Contains(name, Laplacehub.Core.ServerPackageManager.BuiltInKeep);
    }
}