using Laplacehub.Core;

namespace Laplacehub.Tests;

public class StatusPresenterTests
{
    [Theory]
    [InlineData(ClientStatus.InSync, "已是最新")]
    [InlineData(ClientStatus.UpdateAvailable, "需更新")]
    [InlineData(ClientStatus.NeedsRepair, "需修复")]
    [InlineData(ClientStatus.ClientNewer, "过新")]
    [InlineData(ClientStatus.Unknown, "检查失败")]
    [InlineData(ClientStatus.NotInstalled, "未安装")]
    public void ClientListItem_AllStatuses_HaveText(ClientStatus status, string expected)
        => Assert.Equal(expected, StatusPresenter.ClientListItem(status).Text);

    [Fact]
    public void ClientPanelChip_InSync_SaysInstalled()
    {
        // 列表里 InSync 是「已是最新」，面板 chip 是「已安装」——两处口径故意不同
        Assert.Equal("已安装", StatusPresenter.ClientPanelChip(ClientStatus.InSync).Text);
        Assert.Equal(StatusTone.Ok, StatusPresenter.ClientPanelChip(ClientStatus.InSync).Tone);
    }

    [Fact]
    public void ClientPanelChip_Null_IsNotInstalled()
        => Assert.Equal("未安装", StatusPresenter.ClientPanelChip(null).Text);

    [Theory]
    [InlineData(ClientStatus.InSync, true)]
    [InlineData(ClientStatus.UpdateAvailable, true)]
    [InlineData(ClientStatus.NeedsRepair, true)]
    [InlineData(ClientStatus.ClientNewer, true)]
    [InlineData(ClientStatus.Unknown, false)]
    [InlineData(ClientStatus.NotInstalled, false)]
    public void IsClientInstalled_OnlyCountsRealInstallations(ClientStatus status, bool expected)
        => Assert.Equal(expected, StatusPresenter.IsClientInstalled(status));

    [Fact]
    public void ClientActions_ClientNewer_OffersRollbackOnly()
    {
        // 回归防御：客户端比私服新时唯一出路是回滚，给「校验」会让人以为能修好
        var acts = StatusPresenter.ClientActions(ClientStatus.ClientNewer, 0, "154.8.6");
        Assert.Single(acts);
        Assert.Equal("rollback", acts[0].Key);
        Assert.Contains("154.8.6", acts[0].Text);
        Assert.True(acts[0].Primary);
    }

    [Fact]
    public void ClientActions_NeedsRepair_CountsIssuesAndOnlyOneEntry()
    {
        // UV-04：重复入口合并——「修复 N 个文件」本身就会先校验，不再同时摆「校验并修复」。
        var acts = StatusPresenter.ClientActions(ClientStatus.NeedsRepair, 7, "154.8.6");
        Assert.Single(acts);
        Assert.Equal("repair", acts[0].Key);
        Assert.Contains("7", acts[0].Text);
        Assert.True(acts[0].Primary);
        Assert.DoesNotContain(acts, a => a.Key == "verify");
    }

    [Fact]
    public void ClientActions_Unknown_OffersRetry()
    {
        var acts = StatusPresenter.ClientActions(ClientStatus.Unknown, 0, "154.8.6");
        Assert.Single(acts);
        Assert.Equal(StatusPresenter.KeyRetry, acts[0].Key);
    }

    [Theory]
    [InlineData(ClientStatus.InSync)]
    [InlineData(ClientStatus.NotInstalled)]
    public void ClientActions_EveryStatus_GivesAtLeastOneAction(ClientStatus status)
        => Assert.NotEmpty(StatusPresenter.ClientActions(status, 0, "154.8.6"));

    [Fact]
    public void ServerPackage_NotInstalled_IsWarningNotError()
    {
        // 服务端没装是「可装」，不是故障；客户端没装才是红的
        Assert.Equal(StatusTone.Warn, StatusPresenter.ServerPackage(ServerPackageStatus.NotInstalled).Tone);
        Assert.Equal(StatusTone.Bad, StatusPresenter.ClientListItem(ClientStatus.NotInstalled).Tone);
    }

    [Fact]
    public void ServerPackage_Unknown_IsBad()
        => Assert.Equal(StatusTone.Bad, StatusPresenter.ServerPackage(ServerPackageStatus.Unknown).Tone);

    [Fact]
    public void ServerInstallState_ThreeStates()
    {
        Assert.Equal("未安装", StatusPresenter.ServerInstallState(false, false).Text);
        Assert.Contains("自动接管", StatusPresenter.ServerInstallState(true, true).Text);
        Assert.Contains("可接管", StatusPresenter.ServerInstallState(true, false).Text);
    }

    [Fact]
    public void ServerUpstream_MapsToChip()
    {
        Assert.Equal("可更新", StatusPresenter.ServerUpstream(true).Text);
        Assert.Equal("已是最新", StatusPresenter.ServerUpstream(false).Text);
    }

    static ClientState State(ClientStatus status, params string[] issues) => new(
        status,
        "154.8.6",
        "154.8.6",
        null,
        null,
        issues.Select(i => new ClientIssue(i, "missing")).ToList(),
        null);

    [Fact]
    public void EmptyWorkspaceReportsMissingClient()
    {
        var st = State(ClientStatus.NotInstalled) with { Error = "没有 sail_version.dat" };
        Assert.Contains("未安装", StatusPresenter.ClientLogLine(st));
    }

    [Fact]
    public void ClientLogLine_ErrorWins()
    {
        var st = State(ClientStatus.NeedsRepair) with { Error = "清单下载失败" };
        var line = StatusPresenter.ClientLogLine(st);
        Assert.StartsWith("[UPD-5000]", line);
        Assert.Contains("清单下载失败", line);
    }

    [Fact]
    public void ClientLogLine_Null_IsWaiting()
        => Assert.Contains("等待检查", StatusPresenter.ClientLogLine(null));

    [Fact]
    public void ClientLogLine_NeedsRepair_MentionsCount()
    {
        var line = StatusPresenter.ClientLogLine(State(ClientStatus.NeedsRepair, "a", "b", "c"));
        Assert.Contains("3", line);
    }
}
