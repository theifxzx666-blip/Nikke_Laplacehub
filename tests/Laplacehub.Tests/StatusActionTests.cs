using Laplacehub.Core;

namespace Laplacehub.Tests;

/// <summary>UI-03：按钮分组的硬约束——一个状态只能有一个主操作，其余必须降级。</summary>
public class StatusActionTests
{
    [Fact]
    public void ClientActions_NeverMoreThanOnePrimary()
    {
        foreach (var status in Enum.GetValues<ClientStatus>())
        {
            var acts = StatusPresenter.ClientActions(status, 3, "154.8.6");
            Assert.True(acts.Count(a => a.Primary) <= 1, $"{status} 出现了多个主按钮");
        }
    }

    [Fact]
    public void ClientActions_UpdateAvailable_PrimaryIsUpdate_VerifyIsRepair()
    {
        var acts = StatusPresenter.ClientActions(ClientStatus.UpdateAvailable, 0, "154.8.6");
        Assert.Equal("update", acts[0].Key);
        Assert.Equal(StatusActionKind.Primary, acts[0].Kind);
        Assert.Equal("verify", acts[1].Key);
        Assert.Equal(StatusActionKind.Repair, acts[1].Kind);
    }

    [Fact]
    public void ClientActions_InSync_NoPrimary_ButVerifyFirst()
    {
        // 已是最新时没有「该做的动作」：主位故意空着，校验与重新检查都是描边（≤2 描边）；
        // 低频与危险动作（回滚 / 重装 / 清缓存）才进「更多」菜单。
        var acts = StatusPresenter.ClientActions(ClientStatus.InSync, 0, "154.8.6");
        Assert.DoesNotContain(acts, a => a.Primary);
        Assert.Equal("verify", acts[0].Key);
        Assert.All(acts, a => Assert.Equal(StatusActionKind.Repair, a.Kind));
    }

    [Theory]
    [InlineData("外部安装（可接管）", "可接管")]
    [InlineData("由工作台安装（已自动接管）", "已安装")]
    [InlineData("尚未发布新版本", "未发布")]
    [InlineData("已是最新", "已是最新")]
    [InlineData("检查中…", "检查中…")]
    public void ShortChip_OnlyPressesLongFixedPills(string full, string shortText)
        => Assert.Equal(shortText, StatusPresenter.ShortChip(full));

    [Fact]
    public void ClientActions_NotInstalled_PrimaryIsInstall()
    {
        var acts = StatusPresenter.ClientActions(ClientStatus.NotInstalled, 0, "154.8.6");
        Assert.Single(acts);
        Assert.Equal(StatusActionKind.Primary, acts[0].Kind);
        Assert.Equal("install", acts[0].Key);
    }

    [Fact]
    public void CacheState_ReadyNeedsFilesAndBytes()
    {
        Assert.False(new CacheState(@"C:\x", true, 0, 0, false, null).Ready);
        Assert.False(new CacheState(@"C:\x", false, 0, 0, false, null).Ready);
        Assert.True(new CacheState(@"C:\x", true, 12, 4096, true, null).Ready);
        Assert.Equal("空目录", new CacheState(@"C:\x", true, 0, 0, false, null).SizeText);
        Assert.Equal("不存在", new CacheState(@"C:\x", false, 0, 0, false, null).SizeText);
    }
}
