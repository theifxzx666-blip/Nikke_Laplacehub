using System.Reflection;
using System.Text.Json;

namespace Laplacehub.Data;

/// <summary>
/// 卡池目录：内嵌 <c>Resources\gacha_catalog.json</c>（客户端 GachaTypeTable + GachaListProbTable 抽出来的一张瘦表）。
/// </summary>
public static class GachaCatalog
{
    public sealed record Kind(string Type, int EventId, int PickupGroup);

    static Dictionary<int, Kind>? _types;
    static readonly Dictionary<int, int[]> Choices = [];
    static Dictionary<int, int[]>? _pickups;

    static void Ensure()
    {
        if (_types is not null) return;

        _types = [];
        _pickups = [];

        var asm = Assembly.GetExecutingAssembly();
        var name = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("gacha_catalog.json", StringComparison.OrdinalIgnoreCase));
        if (name is null) return;

        using var s = asm.GetManifestResourceStream(name)!;
        using var doc = JsonDocument.Parse(s);
        var root = doc.RootElement;

        if (root.TryGetProperty("types", out var types))
            foreach (var p in types.EnumerateObject())
            {
                var v = p.Value;
                _types[int.Parse(p.Name)] = new Kind(
                    v.TryGetProperty("t", out var t) ? t.GetString() ?? "" : "",
                    v.TryGetProperty("e", out var e) ? e.GetInt32() : 0,
                    v.TryGetProperty("p", out var g) ? g.GetInt32() : 0);
            }

        foreach (var p in root.GetProperty("choices").EnumerateObject())
            Choices[int.Parse(p.Name)] = p.Value.EnumerateArray().Select(x => x.GetInt32()).ToArray();

        if (root.TryGetProperty("pickups", out var picks))
            foreach (var p in picks.EnumerateObject())
            {
                var list = new List<int>();
                foreach (var x in p.Value.EnumerateArray()) list.Add(x.GetInt32());
                _pickups[int.Parse(p.Name)] = list.ToArray();
            }
    }

    public static int Count
    {
        get { Ensure(); return _types?.Count ?? 0; }
    }

    public static Kind? Of(int gachaId)
    {
        Ensure();
        return _types!.TryGetValue(gachaId, out var k) ? k : null;
    }

    /// <summary>该卡池的 UP 角色 Tid（可能为空）。</summary>
    public static int[] PickupTids(int gachaId)
    {
        Ensure();
        var k = Of(gachaId);
        if (k is null || k.PickupGroup == 0) return Choices.GetValueOrDefault(gachaId, []);
        return _pickups!.TryGetValue(k.PickupGroup, out var tids) ? tids : [];
    }

    /// <summary>把 GachaType 的内部枚举翻成人话。</summary>
    public static string TypeLabel(string type) => type switch
    {
        "GachaStepup" => "阶段招募",
        "GachaGuaranteed" => "保底招募",
        "GachaPremium" => "高级招募",
        "GachaPickup" => "限定招募",
        "GachaEvent" => "活动招募",
        "GachaSelectup" => "自选招募",
        "GachaFriend" => "友情招募",
        "GachaTutorial" => "教程招募",
        "GachaCharge" => "付费招募",
        "GachaFree" => "免费招募",
        "GachaBeginner" => "新手招募",
        "" => "未知",
        _ => type
    };
}
