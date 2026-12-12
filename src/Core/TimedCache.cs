namespace Laplacehub.Core;

/// <summary>
/// 带 TTL 的进程内缓存：同一个 key 在 <c>ttl</c> 内只取一次。
///
/// 存在理由（OPT-02）：进版更页会连着拉两份清单（client-manifest / client-files），
/// 来回切页面又各拉一遍。GitHub 那边的 CDN 本身还有 5 分钟级缓存，
/// 于是出现「资源传完了，工作台看过半小时前那一版」——这里显式拿「刚取过就复用」
/// 换掉一次网络往返，同时把「这次是缓存还是新取的」暴露给界面，用户能自己判断。
///
/// 时钟可注入：TTL 边界要能单测，不能靠 Thread.Sleep。
/// </summary>
public sealed class TimedCache<T> where T : class
{
    readonly Dictionary<string, (T Value, DateTimeOffset At)> _map = new(StringComparer.Ordinal);
    readonly object _gate = new();
    readonly TimeSpan _ttl;
    readonly Func<DateTimeOffset> _clock;

    public TimedCache(TimeSpan ttl, Func<DateTimeOffset>? clock = null)
    {
        _ttl = ttl;
        _clock = clock ?? (() => DateTimeOffset.Now);
    }

    public TimeSpan Ttl => _ttl;

    /// <summary>取一个仍在 TTL 内的值。</summary>
    public bool TryGetFresh(string key, out T? value)
    {
        lock (_gate)
        {
            if (_map.TryGetValue(key, out var hit) && _clock() - hit.At < _ttl)
            {
                value = hit.Value;
                return true;
            }
        }

        value = null;
        return false;
    }

    /// <summary>取过期但还在的值（用于 ETag 条件请求：变了就 200，没变就 304）。</summary>
    public T? GetAny(string key)
    {
        lock (_gate) return _map.TryGetValue(key, out var hit) ? hit.Value : null;
    }

    public void Put(string key, T value)
    {
        lock (_gate) _map[key] = (value, _clock());
    }

    /// <summary>只刷新时间戳（304 时用：内容没变，但「刚确认过」）。</summary>
    public void Touch(string key)
    {
        lock (_gate)
        {
            if (_map.TryGetValue(key, out var hit)) _map[key] = (hit.Value, _clock());
        }
    }

    public void Clear()
    {
        lock (_gate) _map.Clear();
    }

    public int Count
    {
        get { lock (_gate) return _map.Count; }
    }
}
