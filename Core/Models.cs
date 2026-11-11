namespace NikkeGm.Core;

/// <summary>服务端用户。<see cref="Id"/> 是存档里的数字 ID，也是所有 GM 命令的 p1。</summary>
public sealed record GameUser(ulong Id, string Nickname)
{
    public string Display => string.IsNullOrWhiteSpace(Nickname) ? Id.ToString() : $"{Nickname}  ·  {Id}";
}

/// <summary>searchGameData 的原始命中项。</summary>
public sealed record SearchHit(int Id, string Name);

/// <summary>
/// 一条游戏数据（道具/角色/皮肤…）的展示项。
/// <see cref="Raw"/> 是服务端回的 localkey 原文，<see cref="Zh"/>/<see cref="En"/> 是本地化表还原结果。
/// </summary>
public sealed record CatalogItem(int Id, string Zh, string En, string Raw)
{
    public string Display => string.IsNullOrWhiteSpace(Zh) ? Raw : Zh;

    /// <summary>是否成功汉化。未命中字典的条目在 UI 上标记，方便后续补表。</summary>
    public bool IsLocalized => !string.IsNullOrWhiteSpace(Zh) && !string.Equals(Zh, Raw, StringComparison.Ordinal);

    public bool Matches(string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        return Zh.Contains(query, StringComparison.OrdinalIgnoreCase)
            || En.Contains(query, StringComparison.OrdinalIgnoreCase)
            || Raw.Contains(query, StringComparison.OrdinalIgnoreCase)
            || Id.ToString().Contains(query, StringComparison.Ordinal);
    }
}

public enum LogLevel { Info, Success, Warning, Error }

public sealed record LogEntry(DateTime Time, LogLevel Level, string Text)
{
    public string TimeText => Time.ToString("HH:mm:ss");
}
