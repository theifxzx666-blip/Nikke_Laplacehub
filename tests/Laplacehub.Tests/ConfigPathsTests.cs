using Laplacehub.Core;

namespace Laplacehub.Tests;

public class ConfigPathsTests
{
    [Fact]
    public void PortableReadCandidates_ExcludeSystemUserConfig()
    {
        Assert.Equal(new[] { "portable.json" }, ConfigPaths.ReadCandidates("portable.json", "system.json", true));
    }

    [Fact]
    public void InstalledReadCandidates_KeepLegacyFallback()
    {
        Assert.Equal(new[] { "primary.json", "fallback.json" }, ConfigPaths.ReadCandidates("primary.json", "fallback.json", false));
    }

    [Fact]
    public void ResolveDataDir_PortableFollowsExe()
    {
        Assert.Equal(@"C:\app", ConfigPaths.ResolveDataDir(@"C:\app", @"C:\Users\me\AppData\Roaming", portable: true));
        Assert.Equal(@"C:\Users\me\AppData\Roaming\Laplacehub",
            ConfigPaths.ResolveDataDir(@"C:\app", @"C:\Users\me\AppData\Roaming", portable: false));
    }

    [Fact]
    public void ResolveLogDir_PortableFollowsExe()
    {
        Assert.Equal(@"C:\app\logs", ConfigPaths.ResolveLogDir(@"C:\app", @"C:\Users\me\AppData\Local", portable: true));
        Assert.Equal(@"C:\Users\me\AppData\Local\Laplacehub\logs",
            ConfigPaths.ResolveLogDir(@"C:\app", @"C:\Users\me\AppData\Local", portable: false));
    }

    [Fact]
    public void IsPortable_ChecksMarker()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lph-paths-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Assert.False(ConfigPaths.IsPortable(dir));
            File.WriteAllText(Path.Combine(dir, ConfigPaths.PortableMarker), "");
            Assert.True(ConfigPaths.IsPortable(dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void AdoptLegacy_CopiesAndRenamesSource()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lph-adopt-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var old = Path.Combine(dir, "old.json");
            var target = Path.Combine(dir, "new", "Laplacehub.json");
            File.WriteAllText(old, """{"hello":"world"}""");

            var moved = ConfigPaths.AdoptLegacy(target, new[] { old });

            Assert.Equal(old, moved);
            Assert.True(File.Exists(target));
            Assert.False(File.Exists(old));
            Assert.True(Directory.GetFiles(dir, "old.json.migrated-*").Length == 1);
            Assert.Contains("hello", File.ReadAllText(target));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void AdoptLegacy_TargetWins_NoMigration()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lph-adopt2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var old = Path.Combine(dir, "old.json");
            var target = Path.Combine(dir, "Laplacehub.json");
            File.WriteAllText(old, "old");
            File.WriteAllText(target, "new");

            Assert.Null(ConfigPaths.AdoptLegacy(target, new[] { old }));
            Assert.Equal("new", File.ReadAllText(target));
            Assert.True(File.Exists(old));
        }
        finally { Directory.Delete(dir, true); }
    }
    [Fact]
    public void OfficialPaths_NormalizesParentAndNikkeLevel()
    {
        var parent = Path.Combine(Path.GetTempPath(), "lph-official-" + Guid.NewGuid().ToString("N"));
        var nikke = Path.Combine(parent, "NIKKE");
        Directory.CreateDirectory(Path.Combine(nikke, "sail_files"));
        File.WriteAllText(Path.Combine(nikke, "sail_files", "sail_version.dat"), "154.8.6");
        try
        {
            Assert.Equal(parent, Laplacehub.Core.OfficialPaths.Normalize(parent));
            Assert.Equal(parent, Laplacehub.Core.OfficialPaths.Normalize(nikke));
            Assert.False(Laplacehub.Core.OfficialPaths.IsValid(Path.GetTempPath()));
        }
        finally { Directory.Delete(parent, true); }
    }
}
