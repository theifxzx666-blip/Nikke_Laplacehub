namespace Laplacehub.Core;

/// <summary>服务端 /adminapi/soloraid 的返回，对应单人突袭配置页。</summary>
public sealed class SoloRaidConfigDto
{
    public ulong UserId { get; set; }
    public int RaidId { get; set; }
    /// <summary>服务端当前生效的期次（0 = 自动取最新）。</summary>
    public int CurrentRaidId { get; set; }
    public List<SoloRaidSeasonDto> Raids { get; set; } = [];
    public int MaxLevel { get; set; }
    public int LastClearLevel { get; set; }
    public List<SoloRaidLevelDto> Levels { get; set; } = [];

    /// <summary>这期 boss 的怪物 Id。</summary>
    public long BossMonsterId { get; set; }
    /// <summary>这期 boss 的原始名字 key。</summary>
    public string BossName { get; set; } = "";
    /// <summary>这期 boss 的属性（代码），如「燃烧」「水冷」。</summary>
    public string BossElementText { get; set; } = "";
    /// <summary>boss 属性的原始 ElementId（100001 起，对应五种代码）。</summary>
    public List<int> BossElements { get; set; } = [];

    /// <summary>解析后的中文属性；优先用 ElementId，回退到服务端文本。</summary>
    public string ElementText =>
        BossElements.Count > 0
            ? ElementCode.FromIds(BossElements)
            : ElementCode.FromRaw(BossElementText);
}

/// <summary>一期单人突袭。</summary>
public sealed class SoloRaidSeasonDto
{
    public int RaidId { get; set; }
    public int Index { get; set; }
    public int MaxLevel { get; set; }
    public bool IsCurrent { get; set; }

    public long BossMonsterId { get; set; }
    public string BossName { get; set; } = "";
    public string BossElementText { get; set; } = "";

    /// <summary>清洗后的 boss 名：优先查本地化表翻中文，查不到就退回清洗过的英文代号。</summary>
    public string BossDisplay => BossText.Resolve(BossName);

    /// <summary>中文属性（代码）：先从名字里的 [H.S.T.A.] 之类后缀推，推不出再看服务端文本。</summary>
    public string ElementText => ElementCode.FromBossName(BossName, BossElementText);

    /// <summary>下拉框里显示的文本：第 N 期 · boss · 代码 · N 档。</summary>
    public string Display
    {
        get
        {
            var parts = new List<string> { $"第 {Index} 期" };

            string boss = BossDisplay;
            if (boss.Length > 0) parts.Add(boss);

            string element = ElementText;
            if (element.Length > 0) parts.Add(element);

            parts.Add($"{MaxLevel} 档");

            return string.Join(" · ", parts) + (IsCurrent ? "（当前）" : "");
        }
    }
}

public sealed class SoloRaidLevelDto
{
    public int Level { get; set; }
    public bool IsClear { get; set; }
    public bool IsOpen { get; set; }
    public int Status { get; set; }
    public long Hp { get; set; }
    public long TotalDamage { get; set; }
    public int JoinCount { get; set; }
}

/// <summary>一行难度在 UI 上的展示形态。</summary>
public sealed class SoloRaidLevelRow
{
    public int Level { get; init; }
    public bool IsClear { get; init; }
    public bool IsOpen { get; init; }
    public long Hp { get; init; }
    public long TotalDamage { get; init; }

    /// <summary>
    /// 单人突袭一共 8 档：1~7 是常规难度，第 8 档是挑战模式。
    /// 只有满 8 档的期次才存在挑战模式，7 档的旧期次全部按常规处理。
    /// </summary>
    public bool IsChallenge { get; init; }

    public string LevelText => $"第 {Level} 档";

    /// <summary>难度类型：常规难度 / 挑战模式。</summary>
    public string KindText => IsChallenge ? "挑战模式" : "常规难度";

    public string StateText => IsClear ? "已通关" : IsOpen ? "进行中" : "未开放";

    /// <summary>状态色：已通关绿、进行中橙、未开放灰。</summary>
    public System.Windows.Media.Brush StateColor { get; init; } = System.Windows.Media.Brushes.Gray;

    public string HpText => IsClear ? "—" : Hp > 0 ? Hp.ToString("N0") : "—";

    public string DamageText => TotalDamage > 0 ? TotalDamage.ToString("N0") : "—";

    /// <summary>悬停说明，避免把「挑战模式」当成普通难度。</summary>
    public string Tip => IsChallenge
        ? $"第 {Level} 档 · 挑战模式（通关第 7 档后开放，不参与常规进度计数）"
        : $"第 {Level} 档 · 常规难度";
}

/// <summary>boss 名字清洗：服务端没有本地化表，返回的是 Monster:Boss_XXX 这类原始 key。</summary>
public static class BossText
{
    private static Dictionary<string, string>? _map;

    /// <summary>客户端 Locale_*.lss 里导出的 name 映射（打包进 exe）。</summary>
    private static Dictionary<string, string> Map => _map ??= LoadMap();

    /// <summary>
    /// 语言包里还没有的 boss（国服尚未上线的内容），人工补名。
    /// 只补确认过的，别凭猜。
    /// </summary>
    private static readonly Dictionary<string, string> Extra = new(StringComparer.OrdinalIgnoreCase)
    {
        ["4520140121_name"] = "奥图露亚",
        ["4520060131_name"] = "胜利女神",
    };

    private static Dictionary<string, string> LoadMap()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var asm = typeof(BossText).Assembly;
            using var stream = asm.GetManifestResourceStream("Laplacehub.name_map.json");
            if (stream is null) return map;

            using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
            var raw = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(reader.ReadToEnd());
            if (raw is not null)
                foreach (var kv in raw)
                    if (!string.IsNullOrWhiteSpace(kv.Value)) map[kv.Key] = kv.Value;
        }
        catch { /* 映射表缺失时退回英文代号，不影响功能 */ }
        return map;
    }

    /// <summary>把原始名字 key 解析成完整中文（可能带 [P.S.I.D.] 这类代码后缀）。</summary>
    public static string ResolveFull(string? raw)
    {
        string cleaned = CleanBossName(raw);
        if (string.IsNullOrWhiteSpace(raw)) return cleaned;

        string trimmed = raw.Trim();
        int firstColon = trimmed.IndexOf(':');
        string keyOnly = firstColon >= 0 && firstColon < trimmed.Length - 1
            ? trimmed[(firstColon + 1)..]
            : trimmed;

        // 0) 人工补名（语言包里缺的新 boss）
        if (Extra.TryGetValue(keyOnly, out var patched)) return patched;

        var map = Map;
        if (map.Count == 0) return cleaned;

        // 1) 原始 key 直接命中（MonsterTable.NameLocalkey，例如 1510010121_name）
        if (map.TryGetValue(trimmed, out var direct)) return direct;

        // 2) 去掉 "Locale_Xxx:" / "Monster:" 前缀后命中
        string body = keyOnly;
        if (map.TryGetValue(body, out var bodyHit)) return bodyHit;

        // 3) 后缀命中：td_fortheking_monster_name_chatterbox ← chatterbox
        foreach (var probe in new[] { body, cleaned })
        {
            if (string.IsNullOrWhiteSpace(probe)) continue;
            string suffix = "_" + probe.Replace(' ', '_');
            foreach (var kv in map)
                if (kv.Key.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    return kv.Value;
        }

        return cleaned;
    }

    /// <summary>把原始名字 key 解析成中文；解析不到返回空串（避免把 1510010121_name 这种串显示给用户）。</summary>
    public static string Resolve(string? raw)
    {
        string full = ResolveFull(raw);
        if (string.IsNullOrWhiteSpace(full)) return "";

        // 名字里带 [P.S.I.D.] 这样的代码后缀时，名字部分单独拿出来
        string name = full;
        int bracket = name.IndexOf('[');
        if (bracket > 0) name = name[..bracket];
        name = name.Trim();

        // 没翻出中文（还是 1510010121 name 这种）就当作未知
        return LooksLikeKey(name) ? "" : name;
    }

    /// <summary>判断一个名字是不是没被翻译的原始 key（纯数字 + name 之类）。</summary>
    private static bool LooksLikeKey(string s)
    {
        if (s.Length == 0) return true;
        if (s.EndsWith(" name", StringComparison.OrdinalIgnoreCase) ||
            s.EndsWith("_name", StringComparison.OrdinalIgnoreCase)) return true;

        // 至少含一个 CJK 字符才算翻译成功
        foreach (char c in s)
            if (c >= 0x4E00 && c <= 0x9FFF) return false;

        return true;
    }

    public static string CleanBossName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";

        string s = raw.Trim();

        // Monster:Boss_xxx / Monster:boss_xxx
        int colon = s.IndexOf(':');
        if (colon >= 0 && colon < s.Length - 1) s = s[(colon + 1)..];

        s = s.Replace("Boss_", "", StringComparison.OrdinalIgnoreCase)
             .Replace("Monster_", "", StringComparison.OrdinalIgnoreCase);

        // 下划线转空格，便于阅读
        s = s.Replace('_', ' ').Trim();

        return s;
    }
}

/// <summary>
/// boss 的「代码」（优越代码）解析。
///
/// <para>数据来源是客户端 Locale_System.lss：</para>
/// <list type="bullet">
/// <item>ELEMENT_NAME_FIRE = 燃烧 / ELEMENT_CODE_NAME_FIRE = H.S.T.A.</item>
/// <item>ELEMENT_NAME_WARTER = 水冷 / CODE = P.S.I.D.</item>
/// <item>ELEMENT_NAME_WIND = 风压 / CODE = A.N.M.I.</item>
/// <item>ELEMENT_NAME_ELECTRONIC = 电击 / CODE = Z.E.U.S.</item>
/// <item>ELEMENT_NAME_IRON = 铁甲 / CODE = D.M.T.R.</item>
/// </list>
/// <para>
/// MonsterTable.ElementId 存的是 ElementTable 的主键（100001~500001），
/// 顺序正好对应 燃烧 / 水冷 / 风压 / 电击 / 铁甲；
/// 怪物 Id 末两位也一一对应：11=H.S.T.A. 21=P.S.I.D. 31=A.N.M.I. 41=Z.E.U.S. 51=D.M.T.R.
/// </para>
/// </summary>
public static class ElementCode
{
    /// <summary>ElementTable.Id → 中文属性。</summary>
    private static readonly Dictionary<int, string> ById = new()
    {
        [100001] = "燃烧",
        [200001] = "水冷",
        [300001] = "风压",
        [400001] = "电击",
        [500001] = "铁甲",
        // 旧版 AttackType 枚举（服务端早期用过的值），保底兼容
        [4] = "燃烧",
        [5] = "水冷",
        [6] = "风压",
        [7] = "铁甲",
        [8] = "电击",
    };

    /// <summary>代码名（游戏内 CODE：XXX）→ 中文属性。</summary>
    private static readonly Dictionary<string, string> ByCodeName = new(StringComparer.OrdinalIgnoreCase)
    {
        ["H.S.T.A."] = "燃烧",
        ["P.S.I.D."] = "水冷",
        ["A.N.M.I."] = "风压",
        ["Z.E.U.S."] = "电击",
        ["D.M.T.R."] = "铁甲",
    };

    /// <summary>多个 ElementId → 「水冷」；多个用 / 分隔。</summary>
    public static string FromIds(IEnumerable<int> ids)
    {
        var names = ids
            .Select(id => ById.TryGetValue(id, out var n) ? n : null)
            .Where(n => n is not null)
            .Distinct()
            .ToList();

        return names.Count == 0 ? "" : string.Join("/", names);
    }

    /// <summary>服务端给的文本（可能是 200001 这种 id，也可能是「燃烧」）。</summary>
    public static string FromRaw(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";

        var parts = raw.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => int.TryParse(p, out int id)
                ? ById.TryGetValue(id, out var n) ? n : ""
                : ByCodeName.TryGetValue(p, out var cn) ? cn : p)
            .Where(p => p.Length > 0)
            .Distinct();

        return string.Join("/", parts);
    }

    /// <summary>从 boss 名字里的 [H.S.T.A.] 后缀推属性，推不出再用服务端文本。</summary>
    public static string FromBossName(string? rawName, string? fallbackRaw)
    {
        string full = BossText.ResolveFull(rawName);

        int open = full.IndexOf('[');
        int close = full.LastIndexOf(']');
        if (open >= 0 && close > open)
        {
            string code = full[(open + 1)..close].Trim();
            if (ByCodeName.TryGetValue(code, out var name)) return name;
            if (code.Length > 0) return code;
        }

        return FromRaw(fallbackRaw);
    }
}
