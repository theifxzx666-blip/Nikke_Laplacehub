namespace Laplacehub.Core;

/// <summary>
/// 一个 GM 命令参数的元数据。顺序与 <c>ParameterDescriptor</c> 的 index 一致，
/// 最终拼成 p2 的空格分隔串（服务端 <c>RunCmdRequest.ToArgs()</c> 就是这么拆的）。
/// </summary>
public sealed record GmParam(
    int Index,
    string Key,
    string Label,
    string Hint = "",
    bool Optional = false,
    string Default = "")
{
    public string Display => string.IsNullOrWhiteSpace(Hint) ? Label : $"{Label}  ({Hint})";
}

/// <summary>一条 GM 命令的完整元数据，驱动 UI 表单自动生成。</summary>
public sealed record GmCommand(
    string Name,
    string Title,
    string Description,
    string Category,
    bool NeedsUser,
    GmParam[] Params,
    bool Dangerous = false,
    bool PipeDelimited = false,
    string Note = "")
{
    /// <summary>把参数字典拼成 p2。缺省项按顺序补空串。</summary>
    public string BuildP2(IReadOnlyDictionary<string, string> values)
    {
        if (Params.Length == 0) return "";

        var parts = new string[Params.Length];
        foreach (var p in Params)
            parts[p.Index] = values.TryGetValue(p.Key, out var v) ? (v ?? "") : "";

        // send-mail 走管道分隔：senderId|title|content|validDays|attachments
        return PipeDelimited
            ? string.Join("|", parts)
            : string.Join(" ", parts).Trim();
    }
}
