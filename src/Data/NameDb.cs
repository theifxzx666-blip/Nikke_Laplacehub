using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Laplacehub;

/// <summary>
/// 服务端 <c>searchGameData</c> 只回内部 localkey（如 <c>Item:MaterialName_0001</c>、
/// <c>Character:102（stage 1）</c>），不做翻译。本类用客户端自带本地化表
/// （saus/raw 的 Locale_*.lsc 解密导出）建成的字典把 key 还原成中文/英文名。
/// </summary>
public sealed class NameDb
{
    private static readonly Regex CharStage = new(@"^([A-Za-z_]+:)?(\d+)（stage\s*\d+）$", RegexOptions.Compiled);

    private readonly Dictionary<string, string[]> _map;

    /// <summary>角色 Tid → (中文, 英文)。Tid 是存档里 Characters[].Tid 的数值，
    /// 与 localkey 的「角色编号」不是一回事（如 Tid 201003 ↔ Character:10 拉毗）。</summary>
    private Dictionary<string, string[]> _tids = [];

    private NameDb(Dictionary<string, string[]> map) => _map = map;

    public static NameDb Load()
    {
        var asm = Assembly.GetExecutingAssembly();
        var name = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("gm_names.json", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("未找到内置名称字典资源 gm_names.json");

        NameDb db;
        using (var s = asm.GetManifestResourceStream(name)!)
            db = FromJson(s);

        var tidName = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("gm_char_tids.json", StringComparison.OrdinalIgnoreCase));
        if (tidName != null)
        {
            using var ts = asm.GetManifestResourceStream(tidName)!;
            db._tids = JsonSerializer.Deserialize<Dictionary<string, string[]>>(ts) ?? [];
        }

        return db;
    }

    /// <summary>角色 Tid 数（诊断用）。</summary>
    public int TidCount => _tids.Count;

    /// <summary>用存档里的角色 Tid 取中文名。取不到返回空串。</summary>
    public (string Zh, string En) CharacterByTid(int tid)
    {
        if (_tids.TryGetValue(tid.ToString(), out var hit))
            return (hit[0], hit.Length > 1 ? hit[1] : "");
        return ("", "");
    }

    /// <summary>从任意流读取字典（供校验程序复用同一套解析规则）。</summary>
    public static NameDb FromJson(Stream s)
    {
        var map = JsonSerializer.Deserialize<Dictionary<string, string[]>>(s)
                  ?? throw new InvalidOperationException("名称字典解析失败");
        return new NameDb(map);
    }

    public int Count => _map.Count;

    /// <summary>把服务端返回的 name 还原成 (中文, 英文)。解析不到时 zh 回原串。</summary>
    public (string Zh, string En) Resolve(string raw)
    {
        raw ??= "";
        if (_map.TryGetValue(raw, out var hit))
            return (hit[0], hit.Length > 1 ? hit[1] : "");

        var m = CharStage.Match(raw);
        if (m.Success)
        {
            var num = m.Groups[2].Value;
            foreach (var k in new[] { "Character:" + num, num + "_name" })
                if (_map.TryGetValue(k, out hit))
                    return (hit[0], hit.Length > 1 ? hit[1] : "");
        }

        int idx = raw.IndexOf(':');
        if (idx >= 0 && idx + 1 < raw.Length)
        {
            var tail = raw[(idx + 1)..];
            if (_map.TryGetValue(tail, out hit))
                return (hit[0], hit.Length > 1 ? hit[1] : "");
        }

        // 服务端有时直接给中文（如「拉毗：小红帽（stage 1）」），这里反查英文名，
        // 否则「英文名」列整列空白。查不到就老实留空，不编。
        var (baseZh, suffix) = SplitStageSuffix(raw);
        if (ByZh.TryGetValue(baseZh, out var reverseEn) && !string.IsNullOrWhiteSpace(reverseEn))
            return (raw, string.IsNullOrEmpty(suffix) ? reverseEn : reverseEn + " " + suffix);

        return (raw, "");
    }

    /// <summary>中文 → 英文 反查表（懒建）。只收有英文、且英文与中文不同的词条。</summary>
    Dictionary<string, string>? _byZh;

    Dictionary<string, string> ByZh
    {
        get
        {
            if (_byZh is not null) return _byZh;
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in _map)
            {
                if (kv.Value.Length < 2) continue;
                var zh = kv.Value[0];
                var en = kv.Value[1];
                if (string.IsNullOrWhiteSpace(zh) || string.IsNullOrWhiteSpace(en)) continue;
                if (string.Equals(zh, en, StringComparison.OrdinalIgnoreCase)) continue;
                map.TryAdd(zh, en);
            }
            _byZh = map;
            return map;
        }
    }

    /// <summary>「名字（stage 1）」拆成 (名字, （stage 1）)；没有后缀就原样返回。</summary>
    static (string Base, string Suffix) SplitStageSuffix(string raw)
    {
        var idx = raw.LastIndexOf('\uFF08');
        if (idx > 0 && raw.EndsWith("\uFF09", StringComparison.Ordinal))
            return (raw[..idx], raw[idx..]);
        return (raw, "");
    }
}

/// <summary>检索结果行：ID + 可直接显示的中/英文名 + 服务端原始名。</summary>
public sealed record CatalogRow(int Id, string Zh, string En, string Raw)
{
    public bool Matches(string q)
    {
        if (string.IsNullOrWhiteSpace(q)) return true;
        q = q.Trim();
        return Zh.Contains(q, StringComparison.OrdinalIgnoreCase)
               || En.Contains(q, StringComparison.OrdinalIgnoreCase)
               || Raw.Contains(q, StringComparison.OrdinalIgnoreCase)
               || Id.ToString().Contains(q, StringComparison.Ordinal);
    }
}
