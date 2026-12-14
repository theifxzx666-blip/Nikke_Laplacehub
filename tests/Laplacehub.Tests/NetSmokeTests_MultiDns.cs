using Laplacehub.Core;
using Xunit.Abstractions;

namespace Laplacehub.Tests;

/// <summary>真实网络冒烟：设 LH_NET_SMOKE=1 才跑（dotnet test --filter FullyQualifiedName~NetSmoke）。</summary>
public class MultiDnsNetSmokeTests(ITestOutputHelper o)
{
    [Fact]
    public async Task 多DNS合并_真实网络()
    {
        if (Environment.GetEnvironmentVariable("LH_NET_SMOKE") != "1") return;

        o.WriteLine($"HasLiveV6 = {MultiDns.HasLiveV6()}");

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = await MultiDns.ResolveAsync("cloud.nikke-kr.com");
        o.WriteLine($"cloud.nikke-kr.com: {r.Count} 个候选，耗时 {sw.ElapsedMilliseconds} ms");
        foreach (var ip in r) o.WriteLine("  " + ip);

        sw.Restart();
        var pools = await MultiDns.DiscoverV6EdgesAsync();
        o.WriteLine($"v6 池：CloudFront {pools.CloudFront.Count} 个 / EdgeOne {pools.EdgeOne.Count} 个，耗时 {sw.ElapsedMilliseconds} ms");
        foreach (var ip in pools.CloudFront) o.WriteLine("  [CF] " + ip);
        foreach (var ip in pools.EdgeOne) o.WriteLine("  [EO] " + ip);

        var v6for = MultiDns.V6PoolFor("cloud.nikke-kr.com", null, pools);
        o.WriteLine($"cloud 域名配到 v6 候选 {v6for.Count} 个");
    }
}
