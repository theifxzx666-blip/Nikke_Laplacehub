namespace Laplacehub.Data;

internal sealed record GmResource(string Category, int Id, string Name, string Key)
{
    static readonly Lazy<GmResource[]> All = new(() =>
    {
        var assembly = typeof(GmResource).Assembly;
        using var stream = assembly.GetManifestResourceStream(assembly.GetManifestResourceNames()
            .Single(n => n.EndsWith(".gm_index.json", StringComparison.Ordinal)))!;
        return System.Text.Json.JsonSerializer.Deserialize<GmResource[]>(stream)!;
    });

    internal Core.Period? Period => Category switch
    {
        "卡池" => Core.OfficialSchedule.Pool(Id),
        "活动" => Core.OfficialSchedule.Event(Id),
        "皮肤" when Id == 30076 => Core.OfficialSchedule.Event(160048),
        "角色" when Id is >= 447401 and <= 447411 => Core.OfficialSchedule.Event(70161),
        "备用躯体" when Id == 5100474 => Core.OfficialSchedule.Event(70161),
        "消耗品" when Id == 9210014 => Core.OfficialSchedule.Event(250001),
        "名片" or "音乐主题" when Key.Contains("fairytalesend", StringComparison.OrdinalIgnoreCase) => Core.OfficialSchedule.Event(40129),
        _ => null
    };
    public string DisplayName => Period is { } period && Category is "卡池" or "活动"
        ? $"{period.Status(DateTimeOffset.UtcNow)}  /  {period.Title}" : Name;
    public string? Command => Category switch
    {
        "角色" => "add-character",
        "装备" or "材料" or "消耗品" or "备用躯体" or "魔方" => "add-item",
        _ => null
    };
    public string Action => Command switch { "add-character" => "填入发角色", "add-item" => "填入发道具", _ => "复制 ID" };
    internal static IReadOnlyList<GmResource> Rows => All.Value;
    static string Compact(string s) => new(s.Where(char.IsLetterOrDigit).ToArray());
    readonly string _search = Compact($"{Category} {Name} {Key} {Id}");
    internal static IEnumerable<GmResource> Find(string category, string query)
    {
        var now = DateTimeOffset.UtcNow;
        string q = Compact(query);
        return Rows.Where(r => (category == "" || r.Category == category) &&
            (r._search.Contains(q, StringComparison.OrdinalIgnoreCase) || (r.Period is { } p && Compact(p.Title).Contains(q, StringComparison.OrdinalIgnoreCase))))
            .OrderBy(r => r.Id.ToString() == q ? -1 : Core.OfficialSchedule.Rank(r.Period, now))
            .ThenBy(r => r.Category is "卡池" or "活动" ? 0 : 1);
    }
}
