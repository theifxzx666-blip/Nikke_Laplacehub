namespace Laplacehub;

/// <summary>
/// 装备「改造选项」（T10 词条）的静态表。
///
/// 分类与数值**原样取自服务端源码** Controllers/AdminPanel/UsersController.cs 的
/// _overloadOptions 字段（9 类 x 15 级），不是估算。
/// ID 规律：7000501 = EleDmg 第 1 级 ... 7001315 = Def 第 15 级。
/// 类别中文名取自客户端 Locale_System（STAT_ATK / STAT_DEF / MAX_AMMO /
/// SIMULATIONROOM_BUFF_PARAMETER_AccuracyCircle 等）与装备改造界面的措辞。
/// </summary>
public static class GearCatalog
{
    public sealed record Category(string Key, int BaseId, string Cn, string En, double[] Values)
    {
        /// <summary>第 level 级（1~15）的选项 ID。</summary>
        public int IdAt(int level) => BaseId + level - 1;

        /// <summary>该类的最大等级。</summary>
        public int MaxLevel => Values.Length;
    }

    public static readonly Category[] Categories =
    [
        new("EleDmg", 7000501, "优代码伤害", "Elemental Damage", [9.54, 10.94, 12.34, 13.75, 15.15, 16.55, 17.95, 19.35, 20.75, 22.15, 23.56, 24.96, 26.36, 27.76, 29.16]),
        new("Hit", 7000601, "命中率", "Hit Rate", [4.77, 5.47, 6.18, 6.88, 7.59, 8.29, 9, 9.7, 10.4, 11.11, 11.81, 12.52, 13.22, 13.93, 14.63]),
        new("Ammo", 7000701, "最大装弹数", "Max Ammo", [27.84, 31.95, 36.06, 40.17, 44.28, 48.39, 52.5, 56.6, 60.71, 64.82, 68.93, 73.04, 77.15, 81.26, 85.37]),
        new("Atk", 7000801, "攻击力", "Attack", [4.77, 5.47, 6.18, 6.88, 7.59, 8.29, 9, 9.7, 10.4, 11.11, 11.81, 12.52, 13.22, 13.93, 14.63]),
        new("ChgDmg", 7000901, "全蓄力伤害", "Charge Damage", [4.77, 5.47, 6.18, 6.88, 7.59, 8.29, 9, 9.7, 10.4, 11.11, 11.81, 12.52, 13.22, 13.93, 14.63]),
        new("ChgSpd", 7001001, "蓄力速度", "Charge Speed", [1.98, 2.28, 2.57, 2.86, 3.16, 3.45, 3.75, 4.04, 4.33, 4.63, 4.92, 5.21, 5.51, 5.8, 6.09]),
        new("Crit", 7001101, "暴击率", "Crit Rate", [2.3, 2.64, 2.98, 3.32, 3.66, 4, 4.35, 4.69, 5.03, 5.37, 5.71, 6.05, 6.39, 6.73, 7.07]),
        new("CritDmg", 7001201, "暴击伤害", "Crit Damage", [6.64, 7.62, 8.6, 9.58, 10.56, 11.54, 12.52, 13.5, 14.48, 15.46, 16.44, 17.42, 18.4, 19.38, 20.36]),
        new("Def", 7001301, "防御力", "Defense", [4.77, 5.47, 6.18, 6.88, 7.59, 8.29, 9, 9.7, 10.4, 11.11, 11.81, 12.52, 13.22, 13.93, 14.63]),
    ];

    private static readonly Dictionary<int, (Category Cat, int Lv)> ById = BuildIndex();

    private static Dictionary<int, (Category, int)> BuildIndex()
    {
        var m = new Dictionary<int, (Category, int)>();
        foreach (var c in Categories)
            for (int lv = 1; lv <= c.MaxLevel; lv++)
                m[c.IdAt(lv)] = (c, lv);
        return m;
    }

    /// <summary>把选项 ID 翻成「类别 + 数值」，0 返回「（空）」。</summary>
    public static string Describe(int optionId)
    {
        if (optionId == 0) return "（空）";
        if (!ById.TryGetValue(optionId, out var hit)) return "未知(" + optionId + ")";
        return hit.Cat.Cn + " " + hit.Cat.Values[hit.Lv - 1].ToString("0.##") + "%";
    }

    /// <summary>选项 ID 对应的类别键（EleDmg/Atk/...），未知返回 null。</summary>
    public static string? KeyOf(int optionId) =>
        ById.TryGetValue(optionId, out var hit) ? hit.Cat.Key : null;

    /// <summary>装备部位：ItemType 第 2 位（31=头 32=身 33=臂 34=腿）。</summary>
    public static string SlotOf(int itemType)
    {
        string s = itemType.ToString();
        if (s.Length < 2) return "未知";
        return s[1] switch
        {
            '1' => "头部",
            '2' => "身体",
            '3' => "臂部",
            '4' => "腿部",
            _ => "未知"
        };
    }

    /// <summary>
    /// 装备阶级。ItemType 格式 = 3 + 部位(1) + 职业(1) + 稀有度(2) + 01，
    /// 稀有度 01~09 = T1~T9，10 = T10（即已改造）。
    /// </summary>
    public static string TierOf(int itemType)
    {
        string s = itemType.ToString();
        if (s.Length < 6) return "-";
        return s.Substring(3, 2) switch
        {
            "01" => "T1", "02" => "T2", "03" => "T3", "04" => "T4", "05" => "T5",
            "06" => "T6", "07" => "T7", "08" => "T8", "09" => "T9", "10" => "T10",
            _ => "?"
        };
    }

    /// <summary>职业位：第 3 位，1=火力 2=防御 3=辅助。</summary>
    public static string ClassOf(int itemType)
    {
        string s = itemType.ToString();
        if (s.Length < 3) return "-";
        return s[2] switch
        {
            '1' => "火力",
            '2' => "防御",
            '3' => "辅助",
            _ => "-"
        };
    }

    /// <summary>是否为装备 ItemType（7 位、3 开头、部位位 1~4）。</summary>
    public static bool IsEquipment(int itemType)
    {
        string s = itemType.ToString();
        return s.Length == 7 && s[0] == '3' && s[1] >= '1' && s[1] <= '4';
    }
}
