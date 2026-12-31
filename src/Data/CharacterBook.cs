using System.Reflection;
using System.Text.Json;

namespace Laplacehub.Core;

/// <summary>一个角色 Tid 在 155 静态表 <c>CharacterTable</c> 里的登记信息。</summary>
public sealed class CharacterBase
{
    public int Tid { get; init; }
    public int NameCode { get; init; }
    public int GradeCoreId { get; init; }
    public int OriginalRare { get; init; }
    public int Corporation { get; init; }
    public int CorporationSubType { get; init; }
    public bool Visible { get; init; }
}

/// <summary>某个突破档位对应的 Tid（核心突破改档要同时改 Tid 与 Grade）。</summary>
public sealed record CharacterVariant(int GradeCoreId, int Tid);

/// <summary>同一 NameCode 下的角色族：稀有度 / 阵营 / 可选突破档位。</summary>
public sealed class CharacterProfile
{
    public int NameCode { get; init; }
    public int OriginalRare { get; init; }
    public int Corporation { get; init; }
    public int CorporationSubType { get; init; }
    public IReadOnlyList<CharacterVariant> Variants { get; init; } = Array.Empty<CharacterVariant>();

    /// <summary>朝圣者（PILGRIM=4）或超规格（OVERSPEC=1）：满 3 星后好感上限 40（其余 30）。</summary>
    public bool IsPilgrimOrOverspec => Corporation == 4 || CorporationSubType == 1;

    /// <summary>
    /// 好感等级上限，照抄服务端 <c>UserModel.GetMaxAttractiveLevel</c>：
    /// <c>cap = 10 + min(stars, 2) * 10</c>，朝圣者/超规格满 3 星抬到 40。
    /// <c>stars = min(Grade, 3)</c>：SSR 的 GradeCoreId 1..11 就是突破档，SR 101..103、R 201 直接 ≥3。
    /// </summary>
    public int BondCap(int gradeCoreId)
    {
        var stars = Math.Min(Math.Max(gradeCoreId, 0), 3);
        var cap = 10 + Math.Min(stars, 2) * 10;
        if (IsPilgrimOrOverspec && stars >= 3) cap = 40;
        return cap;
    }
}

/// <summary>
/// 角色突破变体表（由 155 客户端 <c>CharacterTable</c> 生成，内嵌 <c>character_grades.json</c>）。
/// 服务端没有「改单个角色」的管理指令，所以单角色养成直接改 db.json：
/// 改核心突破必须知道「NameCode + GradeCoreId → 新 Tid」的映射，这张表就是干这个的。
/// </summary>
public static class CharacterBook
{
    static readonly Dictionary<int, CharacterBase> Tids = new();
    static readonly Dictionary<int, CharacterProfile> Profiles = new();
    static readonly object Sync = new();
    static bool _loaded;

    /// <summary>规则：同 NameCode + GradeCoreId 下优先选 IsVisible 的 Tid，再选 Id 最小的。</summary>
    static void EnsureLoaded()
    {
        if (_loaded) return;
        lock (Sync)
        {
            if (_loaded) return;

            var asm = Assembly.GetExecutingAssembly();
            var name = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("character_grades.json", StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("未找到内置资源 character_grades.json");
            using var s = asm.GetManifestResourceStream(name)!;
            using var doc = JsonDocument.Parse(s);
            var tids = doc.RootElement.GetProperty("tids");

            var groups = new Dictionary<int, List<CharacterBase>>();
            foreach (var prop in tids.EnumerateObject())
            {
                if (!int.TryParse(prop.Name, out var tid)) continue;
                var a = prop.Value;
                if (a.ValueKind != JsonValueKind.Array || a.GetArrayLength() < 6) continue;
                var b = new CharacterBase
                {
                    Tid = tid,
                    NameCode = a[0].GetInt32(),
                    GradeCoreId = a[1].GetInt32(),
                    OriginalRare = a[2].GetInt32(),
                    Corporation = a[3].GetInt32(),
                    CorporationSubType = a[4].GetInt32(),
                    Visible = a[5].GetInt32() != 0
                };
                Tids[tid] = b;
                if (!groups.TryGetValue(b.NameCode, out var list)) groups[b.NameCode] = list = new List<CharacterBase>();
                list.Add(b);
            }

            foreach (var (nameCode, list) in groups)
            {
                var variants = list
                    .GroupBy(b => b.GradeCoreId)
                    .Select(g => g.OrderByDescending(b => b.Visible).ThenBy(b => b.Tid).First())
                    .OrderBy(b => b.GradeCoreId)
                    .Select(b => new CharacterVariant(b.GradeCoreId, b.Tid))
                    .ToArray();

                var head = list.FirstOrDefault(b => b.Visible) ?? list[0];
                Profiles[nameCode] = new CharacterProfile
                {
                    NameCode = nameCode,
                    OriginalRare = head.OriginalRare,
                    Corporation = head.Corporation,
                    CorporationSubType = head.CorporationSubType,
                    Variants = variants
                };
            }

            _loaded = true;
        }
    }

    public static CharacterBase? BaseFor(int tid)
    {
        EnsureLoaded();
        return Tids.TryGetValue(tid, out var b) ? b : null;
    }

    public static CharacterProfile? ProfileForNameCode(int nameCode)
    {
        EnsureLoaded();
        return Profiles.TryGetValue(nameCode, out var p) ? p : null;
    }

    public static CharacterProfile? ProfileForTid(int tid)
    {
        var b = BaseFor(tid);
        return b is null ? null : ProfileForNameCode(b.NameCode);
    }

    public static int Count { get { EnsureLoaded(); return Tids.Count; } }

    public static string RarityLabel(int originalRare) => originalRare switch
    {
        3 => "SSR",
        2 => "SR",
        1 => "R",
        _ => "?"
    };

    /// <summary>突破档位在界面上的说法：SSR 1..11 显示「突破 0..10」，SR 101..103 显示「突破 0..2」。</summary>
    public static string VariantLabel(CharacterVariant variant, int variantCount)
    {
        var g = variant.GradeCoreId;
        if (variantCount > 1 && g is >= 1 and <= 11) return $"突破 {g - 1}（Grade {g}）";
        if (variantCount > 1 && g is >= 101 and <= 103) return $"突破 {g - 101}（Grade {g}）";
        return $"Grade {g}";
    }
}
