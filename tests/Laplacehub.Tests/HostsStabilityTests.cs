using Laplacehub.Core;

namespace Laplacehub.Tests;

public class HostsStabilityTests
{
    const string Lobby = "global-lobby.nikke-kr.com";

    [Fact]
    public void BrokenBlockNeverConsumesUnrelatedLines()
    {
        Assert.Throws<InvalidDataException>(() =>
            HostsManager.StripBlock([HostsManager.MarkerBegin, "10.0.0.1 local"]));
    }

    [Fact]
    public void EmptyOfficialBlockHasNoMappings()
    {
        var block = HostsManager.BuildOfficialBlock([Lobby], _ => null);
        Assert.DoesNotContain(block, l => !string.IsNullOrWhiteSpace(l) && !l.StartsWith('#'));
    }

    [Fact]
    public void PrivateLoopbackCannotServeAsOfficialEntry()
    {
        Assert.Null(HostsManager.FindLobbyIp(["127.0.0.1 " + Lobby]));
    }

    [Fact]
    public void CdnOnlyCannotReplaceOfficialOrPrivate()
    {
        foreach (var old in new[] { HostsManager.BuildBlock(new AppConfig(), null),
            HostsManager.BuildOfficialBlock([Lobby], _ => "43.174.250.69") })
        {
            var result = HostsManager.PrepareOfficial(old, _ => "43.174.250.69", "", [CloudCdn.Host]);
            Assert.Null(result.Next);
            Assert.False(result.Wrote);
        }
    }

    [Fact]
    public void PrivatePreviewProtectsRoutesAndProxy()
    {
        var current = HostsManager.BuildBlock(new AppConfig(), "43.174.250.69");
        var pins = new Dictionary<string,string> { [CloudCdn.Host] = "43.174.12.42", [Lobby] = "43.174.250.69" };
        Assert.Null(HostsManager.PreviewPlan(current, pins, new Uri("http://localhost")));
        Assert.Null(HostsManager.PreviewPlan(current, new Dictionary<string,string>(), null));
        var next = HostsManager.PreviewPlan(current, pins, null);
        Assert.Equal(HostsManager.BuildBlock(new AppConfig(), "43.174.12.42", DateTime.Now).Skip(1), next!.Skip(1));
        Assert.Contains(current, x => x.Contains("43.174.250.69"));
    }

    [Fact]
    public void PartialResultsKeepPreviousRegionAndRespectExternalLobby()
    {
        var current = HostsManager.BuildOfficialBlock([Lobby, "jp-lobby.nikke-kr.com", CloudCdn.Host], _ => "43.174.250.69");
        var pins = new Dictionary<string,string> { [Lobby] = "43.174.12.42" };
        var next = HostsManager.PreviewPlan(current, pins, new Uri("http://localhost"));
        Assert.NotNull(next);
        Assert.Equal(2, HostsManager.CountLiveLobby(next));
        Assert.DoesNotContain(next, x => x.Contains(CloudCdn.Host));
        Assert.Contains(next, x => x.Contains("43.174.12.42"));
        Assert.Null(HostsManager.PreviewPlan(["43.174.250.69 " + Lobby], pins, null));
    }

    [Fact]
    public void RepeatedModeSwitchRestoresThirdPartyEntry()
    {
        List<string> old = ["43.174.250.69 " + Lobby, "# unrelated", ""];
        var cfg = new AppConfig { PrivateHosts = [Lobby] };
        var first = HostsManager.PreparePrivate(old, cfg, null, false);
        var again = HostsManager.PreparePrivate(first, cfg, null, false);
        Assert.Equal(first.Skip(1), again.Skip(1));
        var result = HostsManager.PrepareOfficial(again, _ => null, "", [Lobby]);
        Assert.Equal(old, result.Next);
    }

    [Fact]
    public void SameOfficialPinsNeedNoRewrite()
    {
        var current = HostsManager.BuildOfficialBlock([Lobby], _ => "43.174.250.69");
        Assert.Null(HostsManager.PreviewPlan(current, new Dictionary<string,string> { [Lobby] = "43.174.250.69" }, null));
    }

    [Fact]
    public void CancelledProbeDoesNotStartOrPublish()
    {
        using var scan = new CancellationTokenSource();
        scan.Cancel();
        Assert.Throws<OperationCanceledException>(() => HostPlanBuilder.Build(
            HostCatalog.IntlTargets, new AppConfig(), ct: scan.Token, saveCache: false));
    }
}
