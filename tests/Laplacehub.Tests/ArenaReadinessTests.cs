using System.Text.Json;
using Laplacehub.Features.Arena;

namespace Laplacehub.Tests;

public class ArenaReadinessTests
{
    [Theory]
    [InlineData("{", false)]
    [InlineData("{\"lockId\":\"invalid\"}", false)]
    [InlineData("[]", false)]
    [InlineData("{\"lockId\":\"01234567-89ab-cdef-0123-456789abcdef\"}", true)]
    public void InvalidFinalConfigurationIsNotReady(string configuration, bool ready)
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "arena-read-" + Guid.NewGuid().ToString("N"))).FullName;
        var db = Path.Combine(root, "db.json");
        File.WriteAllText(db, """{"Users":[{"ID":1,"Characters":[],"SynchroSlots":[],"SynchroDeviceUpgraded":true,"SynchroDeviceLevel":400}]}""");
        File.WriteAllText(Path.Combine(root, "arena-final-1.json"), configuration);
        var before = File.ReadAllBytes(db);
        var result = JsonSerializer.SerializeToElement(new ArenaStore(db, 1).Read());
        Assert.Equal(ready, result.GetProperty("finalConfigured").GetBoolean());
        Assert.True(result.GetProperty("finalAutoSettle").GetBoolean());
        Assert.False(result.GetProperty("finalResult").GetBoolean());
        if (!ready) Assert.Equal(JsonValueKind.Null, result.GetProperty("finalLockId").ValueKind);
        Assert.Equal(before, File.ReadAllBytes(db));
        Assert.Equal(configuration, File.ReadAllText(Path.Combine(root, "arena-final-1.json")));
    }
}
