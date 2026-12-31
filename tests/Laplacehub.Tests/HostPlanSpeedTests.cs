using Laplacehub.Core;

namespace Laplacehub.Tests;

/// <summary>
/// 选优提速相关的两个基础设施测试：
///   ① <see cref="ProbeCache{T}"/>：TTL 命中 / 过期重测 / 并发合并 / 拒绝项不缓存；
///   ② <see cref="HostPlanProgress"/>：<c>[NN%] 文案</c> 的生成与解析（界面 / 日志共用）。
/// </summary>
public class HostPlanSpeedTests
{
    [Fact]
    public async Task ProbeCache_命中缓存不重复探测_过期后重测()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var cache = new ProbeCache<int>(TimeSpan.FromSeconds(60), () => now);
        var calls = 0;
        async Task<int> Probe()
        {
            calls++;
            await Task.Yield();
            return 42;
        }

        Assert.Equal(42, await cache.GetAsync("ip-a", Probe));
        Assert.Equal(42, await cache.GetAsync("ip-a", Probe));
        Assert.Equal(1, calls);

        now = now.AddSeconds(61);
        Assert.Equal(42, await cache.GetAsync("ip-a", Probe));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task ProbeCache_同一IP并发请求合并成一次真实探测()
    {
        var cache = new ProbeCache<int?>(TimeSpan.FromSeconds(60));
        var tcs = new TaskCompletionSource<int?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        Task<int?> Probe()
        {
            Interlocked.Increment(ref calls);
            return tcs.Task;
        }

        var tasks = Enumerable.Range(0, 8).Select(_ => cache.GetAsync("ip-shared", Probe)).ToArray();
        Assert.Equal(1, Volatile.Read(ref calls));

        tcs.SetResult(17);
        var values = await Task.WhenAll(tasks);
        Assert.All(values, v => Assert.Equal(17, v));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task ProbeCache_拒绝的结果不写入缓存()
    {
        var cache = new ProbeCache<int?>(TimeSpan.FromSeconds(60));
        var calls = 0;

        var first = await cache.GetAsync("ip-x", () => { calls++; return Task.FromResult<int?>(null); }, accept: _ => false);
        var second = await cache.GetAsync("ip-x", () => { calls++; return Task.FromResult<int?>(5); }, accept: _ => true);

        Assert.Null(first);
        Assert.Equal(5, second);
        Assert.Equal(2, calls);
        Assert.Equal(1, cache.Count);
    }

    [Fact]
    public void HostPlanProgress_格式化与解析往返()
    {
        var line = HostPlanProgress.Format(42, "[20/49] cloud.nikke-kr.com → 1.2.3.4 46 ms");

        Assert.Equal("[42%] [20/49] cloud.nikke-kr.com → 1.2.3.4 46 ms", line);
        Assert.True(HostPlanProgress.TryParse(line, out var pct, out var text));
        Assert.Equal(42, pct);
        Assert.Equal("[20/49] cloud.nikke-kr.com → 1.2.3.4 46 ms", text);
    }

    [Theory]
    [InlineData("[0%] start", 0)]
    [InlineData("[100%] done", 100)]
    [InlineData("[150%] clamp", 100)]
    public void HostPlanProgress_百分比夹在0到100(string line, int expected)
    {
        Assert.True(HostPlanProgress.TryParse(line, out var pct, out _));
        Assert.Equal(expected, pct);
    }

    [Theory]
    [InlineData("[2/17] jp-lobby.nikke-kr.com → 1.2.3.4")]
    [InlineData("[cloud.nikke-kr.com] 1/14 候选 1.2.3.4：测延迟…")]
    [InlineData("  cloud.nikke-kr.com 钉 IP")]
    [InlineData("")]
    [InlineData(null)]
    public void HostPlanProgress_老格式与非进度文案不误判(string? line)
    {
        Assert.False(HostPlanProgress.TryParse(line, out _, out _));
    }

    [Fact]
    public void 选优规模参数保持收敛_不会退回逐候选全量重测()
    {
        // 这些上限是 2026-12-31 提速的骨架：候选上限 16、每族预检后最多 6 个、域名并发 12
        Assert.Equal(16, HostPlanBuilder.MaxCandidates);
        Assert.Equal(6, HostPlanBuilder.MaxCheckPerFamily);
        Assert.Equal(12, HostPlanBuilder.PlanWorkers);
        Assert.Equal(24, HostPlanBuilder.PrepareWorkers);
        Assert.InRange(HostPlanBuilder.SpeedFinalTop, 1, HostPlanBuilder.SpeedPrecheckTop);
        Assert.True(HostPlanBuilder.SpeedPrecheckTop <= HostPlanBuilder.LatencyTopN);
    }
}
