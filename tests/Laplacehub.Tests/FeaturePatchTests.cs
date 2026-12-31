using System.Text;
using Laplacehub.Core;

namespace Laplacehub.Tests;

public sealed class FeaturePatchTests
{
    [Fact]
    public void LockRouteMissingMakesCompositePatchIncomplete()
    {
        using var binary = new MemoryStream(Encoding.UTF8.GetBytes("ArenaHelper ShopProductWhitelist unlockoption"));
        var row = ServerFeaturePatches.Inspect(binary).Single(s => s.Patch.Id == "09");
        Assert.Equal("缺少探针", row.Status);
        Assert.Contains("/inventory/equipment/unlockoption", row.Detail);
    }

    [Fact]
    public void LockRouteCanSpanProbeBufferBoundary()
    {
        using var binary = new MemoryStream();
        binary.Write(Encoding.UTF8.GetBytes("ArenaHelper ShopProductWhitelist"));
        binary.Position = (1 << 20) - 7;
        binary.Write(Encoding.UTF8.GetBytes("/inventory/equipment/unlockoption"));
        binary.Position = 0;
        var states = ServerFeaturePatches.Inspect(binary);
        Assert.Equal(ServerFeaturePatches.Catalog.Length, states.Length);
        Assert.Equal("探针通过", states.Single(s => s.Patch.Id == "09").Status);
        Assert.Equal("待实测", states.Single(s => s.Patch.Id == "03").Status);
    }

    [Fact]
    public void StaticData155PackMarkersRequiredForPatch16()
    {
        using var binary = new MemoryStream();
        binary.Write(Encoding.Unicode.GetBytes("qa-261231-12c"));
        binary.Position = 0;
        var partial = ServerFeaturePatches.Inspect(binary).Single(s => s.Patch.Id == "16");
        Assert.Equal("缺少探针", partial.Status);
        Assert.Contains("DispatchUnlockField155", partial.Detail);

        binary.Write(Encoding.UTF8.GetBytes(" DispatchUnlockField155"));
        binary.Position = 0;
        var full = ServerFeaturePatches.Inspect(binary).Single(s => s.Patch.Id == "16");
        Assert.Equal("探针通过", full.Status);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(150, 300, 0.5)]
    [InlineData(301, 300, 1)]
    public void FractionTracksWholeArchive(long received, long total, double expected) =>
        Assert.Equal(expected, ClientManager.Fraction(received, total));
}
