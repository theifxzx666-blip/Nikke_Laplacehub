using System.Text.Json;
using Laplacehub.Core;

namespace Laplacehub.Tests;

public class ConfigMigratorTests
{
    [Fact]
    public void Migrate_V3_UpgradesAndKeepsUserValues()
    {
        const string v3 = """
        {
          "SchemaVersion": 3,
          "Root": "F:\\Game",
          "ClientRel": "NIKKEG",
          "ServerRel": "EpinelPS",
          "PrivateRoot": "F:\\Legacy",
          "ServerPort": 8443,
          "GmUser": "admin"
        }
        """;

        var m = ConfigMigrator.Migrate(v3);
        Assert.True(m.Changed);
        Assert.Equal(3, m.FromVersion);
        Assert.Equal(ConfigMigrator.CurrentVersion, m.ToVersion);

        using var doc = JsonDocument.Parse(m.Json);
        var root = doc.RootElement;
        Assert.Equal(ConfigMigrator.CurrentVersion, root.GetProperty("SchemaVersion").GetInt32());
        Assert.False(root.TryGetProperty("PrivateRoot", out _));
        Assert.Equal("F:\\Game", root.GetProperty("Root").GetString());
        Assert.Equal(8443, root.GetProperty("ServerPort").GetInt32());
        Assert.Equal("admin", root.GetProperty("GmUser").GetString());
        Assert.True(root.TryGetProperty("PrivateHosts", out _));   // 缺失字段补默认
    }

    [Fact]
    public void Migrate_CurrentVersion_IsNoOp()
    {
        var json = JsonSerializer.Serialize(new AppConfig());
        var m = ConfigMigrator.Migrate(json);
        Assert.False(m.Changed);
        Assert.Equal(m.FromVersion, m.ToVersion);
    }

    [Fact]
    public void Migrate_MissingVersion_TreatedAsV2()
    {
        var m = ConfigMigrator.Migrate("""{"Root":"C:\\Game"}""");
        Assert.True(m.Changed);
        Assert.Equal(2, m.FromVersion);
        Assert.Equal(ConfigMigrator.CurrentVersion, m.ToVersion);
    }

    [Fact]
    public void Migrate_InvalidJson_LeavesTextUntouched()
    {
        const string broken = "{ not json";
        var m = ConfigMigrator.Migrate(broken);
        Assert.False(m.Changed);
        Assert.Equal(broken, m.Json);
    }

    [Fact]
    public void Migrate_NullArray_IsRepaired()
    {
        var m = ConfigMigrator.Migrate("""{"SchemaVersion":3,"PrivateHosts":null,"LobbyCandidates":[]}""");
        Assert.True(m.Changed);
        using var doc = JsonDocument.Parse(m.Json);
        Assert.Equal(JsonValueKind.Array, doc.RootElement.GetProperty("PrivateHosts").ValueKind);
    }
    [Fact]
    public void Migrate_V4Cover_BecomesImageOrSystem()
    {
        var withImage = ConfigMigrator.Migrate(
            """{"SchemaVersion":4,"BackgroundMode":"cover","BackgroundImage":"C:\\bg.png"}""");
        using (var d = JsonDocument.Parse(withImage.Json))
        {
            Assert.Equal("image", d.RootElement.GetProperty("BackgroundMode").GetString());
            Assert.Equal("cover", d.RootElement.GetProperty("BackgroundFit").GetString());
        }

        var noImage = ConfigMigrator.Migrate("""{"SchemaVersion":4,"BackgroundMode":"cover"}""");
        using (var d = JsonDocument.Parse(noImage.Json))
            Assert.Equal("system", d.RootElement.GetProperty("BackgroundMode").GetString());
    }
}