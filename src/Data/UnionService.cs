using System.Text.Json;
using System.Text.Json.Nodes;

namespace Laplacehub.Data;

/// <summary>
/// 联盟（Union）+ 联盟射击场的存档侧操作。
///
/// 背景：客户端只有在「本次会话里调用过 /guild/create」之后才会初始化内部联盟结构，
/// 否则 ViewGuildInfo.OnUpdateUnionRaid 必空引用（联盟页打不开、进不了射击场）。
/// 因此服务端恒返回 gsn=0，客户端每次登录都会显示「创建联盟」，
/// 点一次创建由服务端幂等返回原联盟即可。这里的工具用于查看状态 / 清理脏数据。
/// </summary>
public sealed class UnionSnapshot
{
    public string DbPath { get; init; } = "";
    public bool HasUser { get; init; }
    public long BoundGsn { get; init; }
    public bool GuildExists { get; init; }
    public long Gsn { get; init; }
    public string Name { get; init; } = "";
    public int Grade { get; init; }
    public int Emblem { get; init; }
    public string Locale { get; init; } = "";
    public int MemberCount { get; init; }
    public int MyType { get; init; }
    public int ShootingRangeCount { get; init; }
    public string Error { get; init; } = "";

    public string MyRoleText => MyType switch
    {
        1 => "会长",
        2 => "管理员",
        3 => "成员",
        _ => "非成员"
    };
}

public static class UnionService
{
    private static readonly JsonDocumentOptions ReadOpt = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    public static UnionSnapshot Read(string? dbPath, ulong userId)
    {
        if (string.IsNullOrWhiteSpace(dbPath) || !File.Exists(dbPath))
            return new UnionSnapshot { Error = "存档不存在：" + dbPath };

        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(dbPath), ReadOpt);
            JsonElement root = doc.RootElement;

            long boundGsn = 0;
            bool hasUser = false;
            if (root.TryGetProperty("Users", out JsonElement users) && users.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement u in users.EnumerateArray())
                {
                    if (!u.TryGetProperty("ID", out JsonElement id) || !id.TryGetInt64(out long uid) || (ulong)uid != userId)
                        continue;

                    hasUser = true;
                    if (u.TryGetProperty("Guild", out JsonElement g) && g.ValueKind == JsonValueKind.Object &&
                        g.TryGetProperty("guildId", out JsonElement gid) && gid.ValueKind == JsonValueKind.Number)
                        boundGsn = gid.GetInt64();
                    break;
                }
            }

            int rangeCount = 0;
            if (root.TryGetProperty("ShootingRangeScores", out JsonElement scores) && scores.ValueKind == JsonValueKind.Array)
                rangeCount = scores.GetArrayLength();

            if (boundGsn <= 0)
            {
                return new UnionSnapshot
                {
                    DbPath = dbPath,
                    HasUser = hasUser,
                    BoundGsn = 0,
                    ShootingRangeCount = rangeCount
                };
            }

            if (root.TryGetProperty("Guilds", out JsonElement guilds) && guilds.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement g in guilds.EnumerateArray())
                {
                    if (!g.TryGetProperty("Gsn", out JsonElement gsn) || !gsn.TryGetInt64(out long gsnValue) || gsnValue != boundGsn)
                        continue;

                    int myType = 0;
                    int members = 0;
                    if (g.TryGetProperty("Members", out JsonElement mem) && mem.ValueKind == JsonValueKind.Array)
                    {
                        members = mem.GetArrayLength();
                        foreach (JsonElement m in mem.EnumerateArray())
                        {
                            if (m.TryGetProperty("Usn", out JsonElement usn) && usn.TryGetInt64(out long usnValue) && (ulong)usnValue == userId &&
                                m.TryGetProperty("Type", out JsonElement t) && t.TryGetInt32(out int typeValue))
                                myType = typeValue;
                        }
                    }

                    return new UnionSnapshot
                    {
                        DbPath = dbPath,
                        HasUser = hasUser,
                        BoundGsn = boundGsn,
                        GuildExists = true,
                        Gsn = gsnValue,
                        Name = g.TryGetProperty("Name", out JsonElement n) ? n.GetString() ?? "" : "",
                        Grade = g.TryGetProperty("Grade", out JsonElement gr) && gr.TryGetInt32(out int gradeValue) ? gradeValue : 0,
                        Emblem = g.TryGetProperty("Emblem", out JsonElement em) && em.TryGetInt32(out int emblemValue) ? emblemValue : 0,
                        Locale = g.TryGetProperty("Locale", out JsonElement lo) ? lo.GetString() ?? "" : "",
                        MemberCount = members,
                        MyType = myType,
                        ShootingRangeCount = rangeCount
                    };
                }
            }

            return new UnionSnapshot
            {
                DbPath = dbPath,
                HasUser = hasUser,
                BoundGsn = boundGsn,
                ShootingRangeCount = rangeCount,
                Error = $"存档里引用了联盟 {boundGsn}，但 Guilds 里找不到"
            };
        }
        catch (Exception ex)
        {
            return new UnionSnapshot { DbPath = dbPath, Error = "读取失败：" + ex.Message };
        }
    }

    /// <summary>只解绑（把用户的 guildId 置 0），联盟数据保留。</summary>
    public static (bool ok, string message) ResetBinding(string dbPath, ulong userId)
        => Mutate(dbPath, userId, clearGuilds: false);

    /// <summary>解绑 + 清空整个 Guilds 数组（数据不可恢复，调用方必须二次确认）。</summary>
    public static (bool ok, string message) ClearAll(string dbPath, ulong userId)
        => Mutate(dbPath, userId, clearGuilds: true);

    private static (bool ok, string message) Mutate(string dbPath, ulong userId, bool clearGuilds)
    {
        if (string.IsNullOrWhiteSpace(dbPath) || !File.Exists(dbPath))
            return (false, "存档不存在：" + dbPath);

        try
        {
            string text = File.ReadAllText(dbPath);
            JsonNode? root = JsonNode.Parse(text, documentOptions: ReadOpt);
            if (root is not JsonObject obj)
                return (false, "存档结构异常：根节点不是对象");

            if (obj["Users"] is not JsonArray users)
                return (false, "存档结构异常：找不到 Users 数组");

            bool touched = false;
            foreach (JsonNode? node in users)
            {
                if (node is not JsonObject user)
                    continue;
                if (!user.TryGetPropertyValue("ID", out JsonNode? idNode) || idNode is null)
                    continue;
                if (!ulong.TryParse(idNode.ToString(), out ulong uid) || uid != userId)
                    continue;

                if (user["Guild"] is not JsonObject guild)
                {
                    guild = new JsonObject();
                    user["Guild"] = guild;
                }
                guild["guildId"] = 0;
                guild["LeaveAt"] = 0;
                touched = true;
                break;
            }

            if (!touched)
                return (false, $"存档里找不到用户 {userId}");

            if (clearGuilds)
                obj["Guilds"] = new JsonArray();

            string backup = dbPath + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            File.Copy(dbPath, backup, overwrite: true);

            string output = obj.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(dbPath, output);

            string what = clearGuilds ? "已解绑并清空联盟数据" : "已解绑（联盟数据保留）";
            return (true, $"{what}；备份：{Path.GetFileName(backup)}");
        }
        catch (Exception ex)
        {
            return (false, "写入失败：" + ex.Message);
        }
    }
}
