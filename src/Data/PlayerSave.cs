using System.Text.Json;
using System.Text.Json.Nodes;
using Laplacehub.Data;
using Laplacehub.Services;

namespace Laplacehub.Core;

/// <summary>存档里一个账号的可编辑快照（玩家数据管理页用）。</summary>
public sealed class PlayerSnapshot
{
    public required int Index { get; init; }
    public required ulong Id { get; init; }
    public required string Nickname { get; init; }
    public required int UserLevel { get; init; }
    public required long UserExp { get; init; }
    public required int SynchroLevel { get; init; }
    public required int LastNormalStageCleared { get; init; }
    public required Dictionary<string, long> Currency { get; init; }

    /// <summary>6034030 → 34 章 30 关（前缀 6 = 普通难度）。</summary>
    public static (int Chapter, int Stage) Decode(int value) => (value / 1000 % 1000, value % 1000);

    public static int Encode(int chapter, int stage) => 6_000_000 + Math.Clamp(chapter, 1, 999) * 1000 + Math.Clamp(stage, 1, 999);

    public string StageText
    {
        get
        {
            var (c, s) = Decode(LastNormalStageCleared);
            return $"{c} 章 {s} 关";
        }
    }
}

/// <summary>
/// 直接读写 EpinelPS 的存档 db.json（本地文件），和参考的 GM 一样不绕服务端接口。
/// 写之前一定先 <see cref="BackupService.BackupDb"/>，写完让客户端重登才会生效。
/// </summary>
public static class PlayerSave
{
    /// <summary>玩家资源里允许编辑的字段（顺序即界面顺序）。</summary>
    public static readonly string[] EditableCurrency =
    [
        "ContentStamina", "CharCustomizeTicket", "SilverMileageTicket", "GoldMileageTicket",
        "CharacterExp", "CharacterExp2", "Gold", "FreeCash", "ChargeCash", "DissolutionPoint",
        "CharPremiumTicket", "SimulationRoomPoint"
    ];

    static JsonNode? Load(string path, out string error)
    {
        error = "";
        try
        {
            return JsonNode.Parse(File.ReadAllText(path));
        }
        catch (Exception ex)
        {
            error = "读取存档失败：" + ex.Message;
            return null;
        }
    }

    public static List<(ulong Id, string Nickname)> ListUsers(AppConfig cfg)
    {
        var list = new List<(ulong, string)>();
        var path = cfg.DbPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return list;

        var root = Load(path, out _);
        if (root?["Users"] is not JsonArray users) return list;

        foreach (var u in users)
        {
            if (u is null) continue;
            var id = (ulong)(u["ID"]?.GetValue<long>() ?? 0);
            list.Add((id, u["Nickname"]?.GetValue<string>() ?? ""));
        }
        return list;
    }

    /// <summary>按 ID 读一个账号；找不到返回 null 并给中文错误。</summary>
    public static PlayerSnapshot? Read(AppConfig cfg, ulong userId, out string error)
    {
        error = "";
        var path = cfg.DbPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            error = "找不到存档：" + (path ?? "(未配置)");
            return null;
        }

        var root = Load(path, out error);
        if (root is null) return null;
        if (root["Users"] is not JsonArray users)
        {
            error = "存档结构不对：没有 Users 数组";
            return null;
        }

        for (var i = 0; i < users.Count; i++)
        {
            var u = users[i];
            if (u is null) continue;
            if ((ulong)(u["ID"]?.GetValue<long>() ?? 0) != userId) continue;

            var currency = new Dictionary<string, long>();
            if (u["Currency"] is JsonObject cur)
                foreach (var kv in cur)
                    if (kv.Value is not null)
                        try { currency[kv.Key] = kv.Value.GetValue<long>(); } catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }

            return new PlayerSnapshot
            {
                Index = i,
                Id = userId,
                Nickname = u["Nickname"]?.GetValue<string>() ?? "",
                UserLevel = u["userPointData"]?["UserLevel"]?.GetValue<int>() ?? 0,
                UserExp = u["userPointData"]?["ExperiencePoint"]?.GetValue<long>() ?? 0,
                SynchroLevel = u["SynchroDeviceLevel"]?.GetValue<int>() ?? 0,
                LastNormalStageCleared = u["LastNormalStageCleared"]?.GetValue<int>() ?? 0,
                Currency = currency
            };
        }

        error = $"存档里没有 ID={userId} 的账号";
        return null;
    }

    /// <summary>
    /// 开放全部音乐：把客户端点唱机的全部曲目 id 写进 WallpaperJukeboxList。
    /// 只动音乐列表，不动 MapJson / FieldInfoNew —— 地图上的遗失物不会被标成已拾取（参考 GM 的说明一致）。
    /// </summary>
    public static (bool Ok, string Message) UnlockAllMusic(AppConfig cfg, ulong userId)
    {
        var ids = JukeboxCatalog.Ids;
        if (ids.Length == 0)
            return (false, "内置曲目清单为空，无法开放音乐");

        var (ok, msg) = Update(cfg, userId, u =>
        {
            var list = new JsonArray();
            for (var i = 0; i < ids.Length; i++)
                list.Add(new JsonObject { ["Order"] = i, ["JukeboxListTableId"] = ids[i] });
            u["WallpaperJukeboxList"] = list;
        });

        return ok ? (true, $"已开放 {ids.Length} 首（备份 {msg}）") : (false, msg);
    }
    /// <summary>读「抽卡模式」开关（存档里的 sickpulls）。找不到账号返回 null。</summary>
    public static bool? ReadSickPull(AppConfig cfg, ulong userId)
    {
        var path = cfg.DbPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;

        var root = Load(path, out _);
        if (root?["Users"] is not JsonArray users) return null;

        foreach (var u in users)
        {
            if (u is null) continue;
            if ((ulong)(u["ID"]?.GetValue<long>() ?? 0) != userId) continue;
            return u["sickpulls"]?.GetValue<bool>() ?? false;
        }
        return null;
    }

    /// <summary>写「抽卡模式」开关。写前备份，写完需要客户端重登才生效。</summary>
    public static (bool Ok, string Message) SetSickPull(AppConfig cfg, ulong userId, bool on)
    {
        var (ok, msg) = Update(cfg, userId, u => u["sickpulls"] = on);
        return ok ? (true, $"抽卡模式已{(on ? "开启" : "关闭")}（备份 {msg}）") : (false, msg);
    }
    /// <summary>
    /// 改档：先备份，再在副本上改、写临时文件、原子替换。
    /// <paramref name="mutate"/> 拿到的就是这个账号的 JsonObject，字段名与 db.json 完全一致。
    /// </summary>
    public static (bool Ok, string Message) Update(AppConfig cfg, ulong userId, Action<JsonObject> mutate)
    {
        var path = cfg.DbPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return (false, "找不到存档：" + (path ?? "(未配置)"));

        string backup;
        try { backup = BackupService.BackupDb(cfg); }
        catch (Exception ex) { return (false, "备份失败，已放弃写入：" + ex.Message); }

        try
        {
            var root = Load(path, out var err) ?? throw new InvalidOperationException(err);
            if (root["Users"] is not JsonArray users) return (false, "存档结构不对：没有 Users 数组");

            JsonObject? target = null;
            foreach (var u in users)
                if (u is not null && (ulong)(u["ID"]?.GetValue<long>() ?? 0) == userId) { target = u as JsonObject; break; }

            if (target is null) return (false, $"存档里没有 ID={userId} 的账号");

            mutate(target);

            var tmp = path + ".writing";
            File.WriteAllText(tmp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, path, overwrite: true);

            return (true, Path.GetFileName(backup));
        }
        catch (Exception ex)
        {
            return (false, "写入失败（备份仍在，可手工回滚）：" + ex.Message);
        }
    }
}