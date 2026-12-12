namespace Laplacehub.Data;

/// <summary>
/// 把「这次要改哪些字段」的意图落成 <see cref="GearEdit"/>。
///
/// <para>
/// 批量改词条时最容易出的问题是：弹窗里只有一个等级输入框，写回时却按它统一覆盖所有装备，
/// 于是「只改词条」变成了「顺手把所有装备的等级也改成一个值」。
/// 所以这里对没勾选的字段一律取**该装备自己的原值**。
/// </para>
/// </summary>
public static class GearEditPlanner
{
    /// <summary>单件的编辑计划：未启用的字段保留 <paramref name="src"/> 的原值。</summary>
    public static GearEdit Plan(
        GearRow src,
        bool useLevel, int level,
        bool useOpt1, int opt1,
        bool useOpt2, int opt2,
        bool useOpt3, int opt3)
        => new(
            src.Isn,
            useLevel ? level : src.Level,
            useOpt1 ? opt1 : src.Opt1,
            useOpt2 ? opt2 : src.Opt2,
            useOpt3 ? opt3 : src.Opt3);

    /// <summary>批量计划：同一组字段值应用到所有装备，未启用的字段各自保留原值。</summary>
    public static List<GearEdit> PlanAll(
        IEnumerable<GearRow> targets,
        bool useLevel, int level,
        bool useOpt1, int opt1,
        bool useOpt2, int opt2,
        bool useOpt3, int opt3)
        => targets
            .Select(t => Plan(t, useLevel, level, useOpt1, opt1, useOpt2, opt2, useOpt3, opt3))
            .ToList();

    /// <summary>清空三格词条（等级不动）。</summary>
    public static List<GearEdit> ClearOptions(IEnumerable<GearRow> targets)
        => targets.Select(t => new GearEdit(t.Isn, t.Level, 0, 0, 0)).ToList();
}
