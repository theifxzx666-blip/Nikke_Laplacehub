using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Laplacehub.Core;

/// <summary>一次配置迁移的结果（纯字符串处理，便于单测）。</summary>
public sealed record ConfigMigration(string Json, int FromVersion, int ToVersion, bool Changed, List<string> Notes);

/// <summary>
/// 配置 schema 迁移器：v2/v3 → v4。
///
/// 只做「安全、可逆、可解释」的三件事：
///   1. 版本号升到 4，并记录原版本；
///   2. 补齐新字段的默认值（缺失时用 AppConfig 的默认值），不覆盖已有值；
///   3. 清掉已知废弃字段（PrivateRoot），保留未知字段（不静默丢用户数据）。
/// 迁移前的原文由调用方备份为 `*.v{old}.json`。
/// </summary>
public static class ConfigMigrator
{
    public const int CurrentVersion = 5;

    static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    public static ConfigMigration Migrate(string? json)
    {
        var notes = new List<string>();
        if (string.IsNullOrWhiteSpace(json))
            return new ConfigMigration(json ?? "", 0, CurrentVersion, false, notes);

        JsonObject? root;
        try { root = JsonNode.Parse(json) as JsonObject; }
        catch { return new ConfigMigration(json, 0, CurrentVersion, false, notes); }
        if (root is null) return new ConfigMigration(json, 0, CurrentVersion, false, notes);

        var from = 2;
        if (root.TryGetPropertyValue("SchemaVersion", out var v) && v is not null)
        {
            try { from = v.GetValue<int>(); } catch { from = 2; /* 旧配置可能写成字符串 */ }
        }

        if (from >= CurrentVersion)
            return new ConfigMigration(json, from, from, false, notes);

        // ① 版本
        root["SchemaVersion"] = CurrentVersion;

        // ② 清废弃字段（旧 PrivateRoot 已在 v3 迁移成 Root/ClientRel/ServerRel）
        if (root.Remove("PrivateRoot")) notes.Add("已移除废弃字段 PrivateRoot");

        // ③ 补默认值：缺失才补，已有值一律不动
        var defaults = JsonSerializer.SerializeToNode(new AppConfig())!.AsObject();
        foreach (var kv in defaults)
        {
            if (!root.ContainsKey(kv.Key))
            {
                root[kv.Key] = kv.Value?.DeepClone();
                notes.Add("补默认值：" + kv.Key);
            }
        }

        // 数组字段不允许 null（旧配置手改过会出现）
        foreach (var key in new[] { "PrivateHosts", "LobbyCandidates", "ExcludedDomains", "SelfUpdateMirrorTemplates" })
        {
            if (root[key] is null)
            {
                root[key] = defaults[key]?.DeepClone();
                notes.Add("修复空数组：" + key);
            }
        }

        // v5：旧 BackgroundMode（cover）拆成「模式 + 填充」；settings.json 的导入在 SettingsStore 里做
        if (from < 5)
        {
            string? mode = null;
            try { mode = root["BackgroundMode"]?.GetValue<string>(); } catch { /* ignore: 非字符串按默认处理 */ }
            if (string.Equals(mode, "cover", StringComparison.OrdinalIgnoreCase))
            {
                var hasImage = false;
                try { hasImage = !string.IsNullOrWhiteSpace(root["BackgroundImage"]?.GetValue<string>()); } catch { /* ignore */ }
                root["BackgroundMode"] = hasImage ? "image" : "system";
                root["BackgroundFit"] = "cover";
                notes.Add("背景模式 cover → " + (hasImage ? "image" : "system"));
            }
        }

        notes.Insert(0, $"schema {from} → {CurrentVersion}");
        return new ConfigMigration(root.ToJsonString(Options), from, CurrentVersion, true, notes);
    }
}
