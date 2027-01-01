using Laplacehub.Core;
using Laplacehub.Data;
using Laplacehub.Views;
using Laplacehub.Features.Arena;

namespace Laplacehub.Tests;

public class Resource155Tests
{
    [Fact]
    public void EmbeddedArenaHasAllFiles()
    {
        var files = typeof(ArenaAssets).Assembly.GetManifestResourceNames().Where(n => n.StartsWith("ArenaWeb/")).ToList();
        Assert.True(files.Count >= 492);
        foreach (var item in files)
        {
            using var data = ArenaAssets.Open(item[9..].Replace((char)92, '/'));
            Assert.True(data?.Length > 0, item);
        }
        Assert.True(ArenaAssets.Exists("index.html"));
        Assert.True(ArenaAssets.Exists("img/dorothy-goddess.png"));
        Assert.True(ArenaAssets.Exists("img/eyeri-art.png"));
        Assert.False(ArenaAssets.Exists("../gameconfig.json"));
    }

    [Fact]
    public void ResourceLookup()
    {
        Assert.Contains(GmResource.Find("卡池", "桃乐丝女神"), x => x.Id == 10101);
        Assert.Contains(GmResource.Find("活动", "FairyTales"), x => x.Id == 40129);
        Assert.Contains(GmResource.Find("消耗品", "raid rush"), x => x.Id == 9210014);
        Assert.Equal(966, JukeboxCatalog.Ids.Distinct().Count());
    }

    [Fact]
    public void NewPoolsAndCharacters()
    {
        Assert.Equal(179, GachaCatalog.Count);
        Assert.Equal(70161, GachaCatalog.Of(10101)?.EventId);
        Assert.Contains(447401, GachaCatalog.PickupTids(10101));
        Assert.Contains(235201, GachaCatalog.PickupTids(5));
        Assert.NotEmpty(GachaCatalog.PickupTids(2001));
        Assert.Equal(5191, CharacterBook.ProfileForTid(447401)?.NameCode);
        Assert.Equal(5192, CharacterBook.ProfileForTid(244001)?.NameCode);
        Assert.Equal("测试角色", GachaPage.BuildUps(new GachaDto { Id = 98765, PickupNames = ["测试角色"] }));
    }

    [Fact]
    public void EventSearchAndCommandSearch()
    {
        Assert.True(EventResources.Matches(40129, "FairyTales"));
        Assert.True(EventResources.Matches(250001, "raid rush"));
        Assert.True(new EventItemRow { Id=250001, SystemTypeName="68" }.CanEnable);
        Assert.False(new EventItemRow { Id=260001, SystemTypeName="71" }.CanEnable);
        Assert.Contains(CommandCatalog.All, c => CommandsView.Matches(c, "arena-final"));
        Assert.Contains(CommandCatalog.All, c => CommandsView.Matches(c, "itemId"));
    }
}
