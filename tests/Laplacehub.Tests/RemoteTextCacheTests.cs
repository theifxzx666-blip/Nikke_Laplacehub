using Laplacehub.Core;

namespace Laplacehub.Tests;

/// <summary>OPT-02：清单缓存与绕缓存的判定逻辑，全是纯函数，不碰网络。</summary>
public class RemoteTextCacheTests
{
    static DateTimeOffset T0 => new(2026, 12, 13, 12, 0, 0, TimeSpan.FromHours(8));

    [Fact]
    public void WithCacheBuster_AppendsTimestamp()
    {
        var url = RemoteTextLoader.WithCacheBuster("https://example.com/a.json", T0);
        Assert.StartsWith("https://example.com/a.json?t=", url);
        Assert.EndsWith(T0.ToUnixTimeSeconds().ToString(), url);
    }

    [Fact]
    public void WithCacheBuster_KeepsExistingQuery()
    {
        var url = RemoteTextLoader.WithCacheBuster("https://example.com/a.json?x=1", T0);
        Assert.Contains("?x=1&t=", url);
    }

    [Theory]
    [InlineData("file:///C:/tmp/a.json")]
    [InlineData("not-a-url")]
    [InlineData("")]
    public void WithCacheBuster_LeavesLocalOrInvalidUntouched(string url)
        => Assert.Equal(url, RemoteTextLoader.WithCacheBuster(url, T0));

    [Fact]
    public void TimedCache_ServesWithinTtl()
    {
        var now = T0;
        var cache = new TimedCache<string>(TimeSpan.FromSeconds(60), () => now);
        cache.Put("k", "v1");

        now = T0.AddSeconds(59);
        Assert.True(cache.TryGetFresh("k", out var hit));
        Assert.Equal("v1", hit);

        now = T0.AddSeconds(61);
        Assert.False(cache.TryGetFresh("k", out _));
        // 过期但还在：ETag 条件请求要用它
        Assert.Equal("v1", cache.GetAny("k"));
    }

    [Fact]
    public void TimedCache_KeysAreIsolated()
    {
        var cache = new TimedCache<string>(TimeSpan.FromSeconds(60), () => T0);
        cache.Put("a", "1");
        Assert.False(cache.TryGetFresh("b", out _));
    }

    [Fact]
    public void TimedCache_TouchRefreshesWindow()
    {
        var now = T0;
        var cache = new TimedCache<string>(TimeSpan.FromSeconds(60), () => now);
        cache.Put("k", "v");

        now = T0.AddSeconds(50);
        cache.Touch("k");
        now = T0.AddSeconds(100);
        Assert.True(cache.TryGetFresh("k", out _));
    }

    [Fact]
    public void RemoteText_FormatsMetadata()
    {
        // 用本地时区构造，避免测试依赖 CI 机器的时区
        var offset = TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 13, 11, 4, 0));
        var meta = new RemoteText("{}", "https://example.com/a.json", "\"abc\"",
            new DateTimeOffset(new DateTime(2026, 12, 13, 11, 4, 0), offset),
            new DateTimeOffset(new DateTime(2026, 12, 13, 12, 0, 0), offset),
            FromCache: true);
        Assert.Equal("12-13 11:04", meta.LastModifiedText);
        Assert.Equal("12:00:00", meta.FetchedAtText);
        Assert.True(meta.FromCache);
    }
}
