using System.Collections.Concurrent;

namespace Laplacehub.Core;

/// <summary>
/// 探测结果的 key 级缓存 + single-flight（参考 nikke-hosts-studio 的 <c>cachedTCPProbe</c>）。
///
/// 解决两个老问题：
///   ① 同一批边缘 IP 被多个域名共用（<c>43.174.250.69</c> 同时是 8 个网关域名的候选），
///      以前每个域名都单独测一遍 5 轮 TCP + 11 次稳定性，整轮选优要几分钟；
///   ② 并发请求同一 key 时合并成一次真实探测，不会同时打出多路连接。
///
/// 超过 <c>ttl</c> 的条目重新测；<c>accept</c> 返回 false 的结果不写入缓存
/// （例如调用方取消导致的假阴性，不能当「这个 IP 不通」缓存 3 分钟）。
/// </summary>
public sealed class ProbeCache<T>
{
    readonly ConcurrentDictionary<string, Entry> _cache = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<string, Lazy<Task<T>>> _flights = new(StringComparer.OrdinalIgnoreCase);
    readonly TimeSpan _ttl;
    readonly Func<DateTime> _clock;

    public ProbeCache(TimeSpan ttl, Func<DateTime>? clock = null)
    {
        _ttl = ttl;
        _clock = clock ?? (() => DateTime.UtcNow);
    }

    public int Count => _cache.Count;

    public async Task<T> GetAsync(string key, Func<Task<T>> probe, Func<T, bool>? accept = null)
    {
        if (_cache.TryGetValue(key, out var hit) && _clock() - hit.At < _ttl)
            return hit.Value;

        var lazy = _flights.GetOrAdd(key, _ => new Lazy<Task<T>>(() => RunAsync(key, probe, accept)));
        return await lazy.Value.ConfigureAwait(false);
    }

    async Task<T> RunAsync(string key, Func<Task<T>> probe, Func<T, bool>? accept)
    {
        try
        {
            var value = await probe().ConfigureAwait(false);
            if (accept is null || accept(value))
                _cache[key] = new Entry(_clock(), value);
            return value;
        }
        finally
        {
            _flights.TryRemove(key, out _);
        }
    }

    public void Clear()
    {
        _cache.Clear();
        _flights.Clear();
    }

    sealed record Entry(DateTime At, T Value);
}
