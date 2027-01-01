namespace Laplacehub.Core;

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

public enum LogLevel { Info, Success, Warning, Error, Debug }

/// <summary>
/// 一条日志。四个字段对应工作台日志表的四列：时间 / 级别 / 错误码 / 说明。
/// <paramref name="Code"/> 只在警告与错误上强制要求（如 <c>UPD-6002</c>、<c>ENV-0001</c>），
/// <paramref name="TextEn"/> 是给外部排查用的英文说明，中文留给人看。
/// </summary>
public sealed record LogEntry(DateTime Time, LogLevel Level, string Text, string? Code = null, string? TextEn = null)
{
    /// <summary>表格里的时间列。default = 这一行没有时间戳（服务端 stdout 的响应体续行），显示空。</summary>
    public string TimeText => Time == default ? "" : Time.ToString("HH:mm:ss");

    public string DisplayText => Time == default ? Text :
        Text.StartsWith(TimeText + " ", StringComparison.Ordinal) ? Text[(TimeText.Length + 1)..] :
        System.Text.RegularExpressions.Regex.Replace(Text,
            @"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d,\d{3} \[\d+\] \w+\s+EpinelPS\.Utils\.Logging - ", "");

    public string CodeText => string.IsNullOrWhiteSpace(Code) ? (Level == LogLevel.Error ? "无原码" : "—") : Code;

    public string TextEnText => string.IsNullOrWhiteSpace(TextEn) ? "" : TextEn;

    public string LevelText => Level switch
    {
        LogLevel.Success => "成功",
        LogLevel.Warning => "警告",
        LogLevel.Error => "错误",
        LogLevel.Debug => "调试",
        _ => "信息"
    };
}
