namespace Laplacehub.Core;

/// <summary>存档里一个角色的养成快照（玩家数据页「单角色养成」用）。</summary>
public sealed record CharacterSnapshot(
    long Csn,
    int Tid,
    int NameCode,
    int Level,
    int UltimateLevel,
    int Skill1Lvl,
    int Skill2Lvl,
    int Grade,
    int? BondLv)
{
    public int OriginalRare => CharacterBook.BaseFor(Tid)?.OriginalRare ?? 0;

    public string Rarity => CharacterBook.RarityLabel(OriginalRare);
}

/// <summary>单角色养成一次写入的目标值。Tid / Grade 已由 <see cref="CharacterProgression.Resolve"/> 联动算好。</summary>
public sealed record CharacterEdit(
    int Tid,
    int Grade,
    int Level,
    int UltimateLevel,
    int Skill1Lvl,
    int Skill2Lvl,
    int? BondLv)
{
    public bool SameAs(CharacterSnapshot s) =>
        s.Tid == Tid && s.Grade == Grade && s.Level == Level &&
        s.UltimateLevel == UltimateLevel && s.Skill1Lvl == Skill1Lvl && s.Skill2Lvl == Skill2Lvl &&
        (BondLv is null || s.BondLv == BondLv);
}

/// <summary>
/// 单角色养成的合法性规则（纯逻辑，可单测）。
/// 范围与服务端 <c>AdminCommands</c> 对齐：等级 1–999、技能 0–10、核心突破按 155 表档位、
/// 好感上限照 <c>UserModel.GetMaxAttractiveLevel</c>。
/// </summary>
public static class CharacterProgression
{
    public const int MinLevel = 1;
    public const int MaxLevel = 999;
    public const int MinSkill = 1;
    public const int MaxSkill = 10;
    public const int MinBond = 1;

    public static IReadOnlyList<CharacterVariant> GradeVariants(CharacterSnapshot s) =>
        CharacterBook.ProfileForTid(s.Tid)?.Variants ?? Array.Empty<CharacterVariant>();

    /// <summary>按当前 Tid 取好感上限；查不到登记表时退回服务端命令的通用上限 30。</summary>
    public static int BondCap(CharacterSnapshot s, int gradeCoreId)
    {
        var profile = CharacterBook.ProfileForTid(s.Tid) ?? CharacterBook.ProfileForNameCode(s.NameCode);
        return profile?.BondCap(gradeCoreId) ?? 30;
    }

    /// <summary>
    /// 校验并生成写入值。失败时 Error 是给用户看的中文原因。
    /// 核心突破档位不在该角色变体表里一律拒绝（不能凭空造 Tid）。
    /// </summary>
    public static (bool Ok, string Error, CharacterEdit? Edit) Resolve(
        CharacterSnapshot cur, int level, int ultimate, int skill1, int skill2, int gradeCoreId, int? bondLv)
    {
        if (level < MinLevel || level > MaxLevel)
            return (false, $"等级要在 {MinLevel}~{MaxLevel} 之间", null);
        if (ultimate < MinSkill || ultimate > MaxSkill)
            return (false, $"爆裂技能等级要在 {MinSkill}~{MaxSkill} 之间", null);
        if (skill1 < MinSkill || skill1 > MaxSkill)
            return (false, $"技能 1 等级要在 {MinSkill}~{MaxSkill} 之间", null);
        if (skill2 < MinSkill || skill2 > MaxSkill)
            return (false, $"技能 2 等级要在 {MinSkill}~{MaxSkill} 之间", null);

        var tid = cur.Tid;
        var grade = cur.Grade;
        var profile = CharacterBook.ProfileForTid(cur.Tid) ?? CharacterBook.ProfileForNameCode(cur.NameCode);
        if (profile is not null && profile.Variants.Count > 0)
        {
            var variant = profile.Variants.FirstOrDefault(v => v.GradeCoreId == gradeCoreId);
            if (variant is null)
                return (false, $"核心突破档位 {gradeCoreId} 不在该角色可选范围（{string.Join(" / ", profile.Variants.Select(v => v.GradeCoreId))}）", null);
            tid = variant.Tid;
            grade = variant.GradeCoreId;
        }
        else if (gradeCoreId != cur.Grade)
        {
            return (false, $"Tid {cur.Tid} 没有登记核心突破档位，只能保持 Grade {cur.Grade}", null);
        }

        if (bondLv is { } bl)
        {
            var cap = BondCap(cur, grade);
            if (bl < MinBond || bl > cap)
                return (false, $"好感等级要在 {MinBond}~{cap} 之间（该角色当前突破档上限 {cap}）", null);
        }

        return (true, "", new CharacterEdit(tid, grade, level, ultimate, skill1, skill2, bondLv));
    }
}
