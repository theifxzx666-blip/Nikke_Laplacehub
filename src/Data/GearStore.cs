using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Laplacehub.Services;

namespace Laplacehub;

/// <summary>
/// 一件装备在存档里的完整视图。
/// 数据源是 db.json：本体在 <c>user.Items</c>，词条在 <c>user.EquipmentAwakenings</c>，
/// 两者用 <see cref="Isn"/> 关联（服务端 <c>UsersController.UpdateGear</c> 就是这么对的）。
/// </summary>
public sealed record GearRow(
    long Isn,
    int ItemType,
    int Level,
    long Csn,
    int Position,
    int Opt1,
    int Opt2,
    int Opt3,
    bool HasAwakening)
{
    public string Slot => GearCatalog.SlotOf(ItemType);
    public string Tier => GearCatalog.TierOf(ItemType);
    public string Class => GearCatalog.ClassOf(ItemType);

    /// <summary>是否已穿在某个角色身上（Csn > 0）。</summary>
    public bool IsEquipped => Csn > 0;
}

/// <summary>编辑器里对单件装备的改动请求。</summary>
public sealed record GearEdit(long Isn, int Level, int Opt1, int Opt2, int Opt3);

/// <summary>
/// db.json 里装备数据的读与写。
///
/// <para>
/// **为什么不用接口**：服务端 <c>adminapi</c> 没有任何改装备的命令（只有角色等级/技能/核心那几条），
/// <c>admin/Users/ModifyGear</c> 走的是 cookie + antiforgery 的表单认证，外部程序调用很脆。
/// 所以这里直接改 db.json，再让服务端执行 <c>reload-db</c> 把内存换掉 —— 全程不重启服务端。
/// </para>
/// <para>
/// 写入用 <see cref="JsonNode"/> 只动目标字段，其余节点原样保留（服务端是 Newtonsoft 反序列化，
/// 对字段名大小写不敏感，所以保留原顺序与命名最安全）。落盘走「临时文件 + 原子替换」，
/// 并在替换前把原文件复制到 <c>_gm-backup</c> 目录。
/// </para>
/// </summary>
public static class GearStore
{
    private const int KeepBackups = 12;
    private const string BackupDirName = "_gm-backup";

    // ───────────────────────────── 读 ─────────────────────────────

    /// <summary>读某个用户身上的全部装备。解析失败时返回空表并把原因写进 error。</summary>
    public static List<GearRow> ReadGears(string dbPath, ulong userId, out string? error)
    {
        var rows = new List<GearRow>();
        error = null;

        string text;
        try { text = ReadTextWithRetry(dbPath); }
        catch (Exception ex) { error = "读取 db.json 失败：" + ex.Message; return rows; }

        try
        {
            using var doc = JsonDocument.Parse(text);
            var users = doc.RootElement.GetProperty("Users");
            JsonElement? me = null;
            foreach (var u in users.EnumerateArray())
                if (u.TryGetProperty("ID", out var id) && id.TryGetUInt64(out ulong uid) && uid == userId) { me = u; break; }

            if (me == null) { error = $"存档里没有 ID={userId} 的用户"; return rows; }
            var user = me.Value;

            // Isn → 三个词条 ID
            var options = new Dictionary<long, (int A, int B, int C)>();
            if (user.TryGetProperty("EquipmentAwakenings", out var aws) && aws.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in aws.EnumerateArray())
                {
                    if (!a.TryGetProperty("Isn", out var isnEl) || !isnEl.TryGetInt64(out long isn)) continue;
                    if (!a.TryGetProperty("Option", out var opt)) continue;
                    options[isn] = (
                        opt.TryGetProperty("Option1Id", out var o1) && o1.TryGetInt32(out int v1) ? v1 : 0,
                        opt.TryGetProperty("Option2Id", out var o2) && o2.TryGetInt32(out int v2) ? v2 : 0,
                        opt.TryGetProperty("Option3Id", out var o3) && o3.TryGetInt32(out int v3) ? v3 : 0);
                }
            }

            if (!user.TryGetProperty("Items", out var items) || items.ValueKind != JsonValueKind.Array)
            {
                error = "存档里没有 Items 字段";
                return rows;
            }

            foreach (var it in items.EnumerateArray())
            {
                if (!it.TryGetProperty("ItemType", out var typeEl) || !typeEl.TryGetInt32(out int itemType)) continue;
                if (!GearCatalog.IsEquipment(itemType)) continue;
                if (!it.TryGetProperty("Isn", out var isnE) || !isnE.TryGetInt64(out long isn)) continue;

                int level = it.TryGetProperty("Level", out var lv) && lv.TryGetInt32(out int l) ? l : 0;
                long csn = it.TryGetProperty("Csn", out var cs) && cs.TryGetInt64(out long c) ? c : 0;
                int pos = it.TryGetProperty("Position", out var ps) && ps.TryGetInt32(out int p) ? p : 0;

                bool has = options.TryGetValue(isn, out var op);
                rows.Add(new GearRow(isn, itemType, level, csn, pos,
                                     has ? op.A : 0, has ? op.B : 0, has ? op.C : 0, has));
            }

            // 已装备的排前面，再按角色 + 部位
            rows.Sort((a, b) =>
            {
                int c = b.IsEquipped.CompareTo(a.IsEquipped);
                if (c != 0) return c;
                c = a.Csn.CompareTo(b.Csn);
                return c != 0 ? c : a.Position.CompareTo(b.Position);
            });
        }
        catch (Exception ex)
        {
            error = "解析 db.json 失败：" + ex.Message;
            rows.Clear();
        }
        return rows;
    }

    /// <summary>角色 Csn → Tid 的映射，用于把装备归属翻译成角色名。</summary>
    public static Dictionary<long, int> ReadCharacterTids(string dbPath, ulong userId)
    {
        var map = new Dictionary<long, int>();
        try
        {
            using var doc = JsonDocument.Parse(ReadTextWithRetry(dbPath));
            foreach (var u in doc.RootElement.GetProperty("Users").EnumerateArray())
            {
                if (!u.TryGetProperty("ID", out var idEl) || !idEl.TryGetUInt64(out ulong uid2) || uid2 != userId) continue;
                if (!u.TryGetProperty("Characters", out var chars) || chars.ValueKind != JsonValueKind.Array) return map;
                foreach (var ch in chars.EnumerateArray())
                {
                    if (!ch.TryGetProperty("Csn", out var csnEl) || !csnEl.TryGetInt64(out long csn)) continue;
                    if (!ch.TryGetProperty("Tid", out var tidEl) || !tidEl.TryGetInt32(out int tid)) continue;
                    map[csn] = tid;
                }
                return map;
            }
        }
        catch { /* 读不到就不显示角色名，不影响编辑 */ }
        return map;
    }

    // ───────────────────────────── 写 ─────────────────────────────

    /// <summary>
    /// 把若干件装备的等级与三个词条写进 db.json。返回 (成功数, 备份文件路径, 错误)。
    ///
    /// <para>
    /// 只调用一次 <see cref="File.Replace(string,string,string?)"/>，所以要么全成要么全不成，
    /// 不会留下写了一半的存档。写完必须由调用方执行 <c>reload-db</c>，
    /// 否则服务端内存还是旧的，下一次 <c>JsonDb.Save()</c> 会把改动覆盖掉。
    /// </para>
    /// </summary>
    public static (int Applied, string? Backup, string? Error) ApplyEdits(
        string dbPath, ulong userId, IReadOnlyList<GearEdit> edits)
    {
        if (edits.Count == 0) return (0, null, "没有要写入的改动");

        string text;
        try { text = ReadTextWithRetry(dbPath); }
        catch (Exception ex) { return (0, null, "读取 db.json 失败：" + ex.Message); }

        JsonNode? root;
        try { root = JsonNode.Parse(text); }
        catch (Exception ex) { return (0, null, "解析 db.json 失败：" + ex.Message); }

        JsonNode? userNode = null;
        foreach (var u in root?["Users"]?.AsArray() ?? [])
        {
            if (u?["ID"]?.GetValueKind() == JsonValueKind.Number && u["ID"]!.GetValue<ulong>() == userId)
            { userNode = u; break; }
        }
        if (userNode == null) return (0, null, $"存档里没有 ID={userId} 的用户");

        var items = userNode["Items"]?.AsArray();
        if (items == null) return (0, null, "存档里没有 Items 数组");

        JsonArray awakenings;
        if (userNode["EquipmentAwakenings"] is JsonArray arr) awakenings = arr;
        else { awakenings = []; userNode["EquipmentAwakenings"] = awakenings; }

        int applied = 0;
        var missing = new List<long>();

        foreach (var e in edits)
        {
            JsonNode? target = null;
            foreach (var it in items)
                if (it?["Isn"]?.GetValueKind() == JsonValueKind.Number && it["Isn"]!.GetValue<long>() == e.Isn)
                { target = it; break; }

            if (target == null) { missing.Add(e.Isn); continue; }

            target["Level"] = e.Level;

            // 找这条装备的改造记录；没有就建一条（服务端 Awakening 接口也是这么建的）
            JsonNode? aw = null;
            foreach (var a in awakenings)
                if (a?["Isn"]?.GetValueKind() == JsonValueKind.Number && a["Isn"]!.GetValue<long>() == e.Isn)
                { aw = a; break; }

            if (aw == null)
            {
                aw = new JsonObject
                {
                    ["Isn"] = e.Isn,
                    ["Option"] = BuildOption(e.Opt1, e.Opt2, e.Opt3),
                    ["IsNewData"] = false
                };
                awakenings.Add(aw);
            }
            else
            {
                if (aw["Option"] is not JsonObject opt)
                {
                    opt = BuildOption(e.Opt1, e.Opt2, e.Opt3);
                    aw["Option"] = opt;
                }
                else
                {
                    opt["Option1Id"] = e.Opt1;
                    opt["Option2Id"] = e.Opt2;
                    opt["Option3Id"] = e.Opt3;
                }
            }
            applied++;
        }

        if (applied == 0)
            return (0, null, "没有一项匹配到存档里的装备（Isn 不匹配：" + string.Join(",", missing.Take(5)) + "）");

        // 序列化：System.Text.Json 默认就是 2 空格缩进，与服务端 Newtonsoft Formatting.Indented 一致
        string json = root!.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

        string? backup = null;
        try
        {
            backup = Backup(dbPath);
            string tmp = dbPath + ".gm-tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));

            // 同卷 MoveFileEx 带 REPLACE_EXISTING = 原子替换；失败重试几次，躲开服务端写盘瞬间
            for (int attempt = 0; ; attempt++)
            {
                try { File.Move(tmp, dbPath, overwrite: true); break; }
                catch (IOException) when (attempt < 5) { Thread.Sleep(80); }
                catch (IOException ex) { return (applied, backup, "写盘失败（文件被占用）：" + ex.Message); }
            }
        }
        catch (Exception ex)
        {
            return (applied, backup, "写入失败：" + ex.Message);
        }

        return (applied, backup, null);
    }

    private static JsonObject BuildOption(int o1, int o2, int o3) => new()
    {
        ["Option1Id"] = o1,
        ["Option1Lock"] = false,
        ["IsOption1DisposableLock"] = false,
        ["Option2Id"] = o2,
        ["Option2Lock"] = false,
        ["IsOption2DisposableLock"] = false,
        ["Option3Id"] = o3,
        ["Option3Lock"] = false,
        ["IsOption3DisposableLock"] = false
    };

    /// <summary>改动前备份 db.json 到同级 <c>_gm-backup</c>，只保留最近若干份。</summary>
    private static string? Backup(string dbPath)
    {
        try
        {
            string dir = Path.Combine(Path.GetDirectoryName(dbPath) ?? ".", BackupDirName);
            Directory.CreateDirectory(dir);
            string dst = Path.Combine(dir, $"db-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            File.Copy(dbPath, dst, overwrite: true);

            foreach (var old in Directory.GetFiles(dir, "db-*.json").OrderByDescending(f => f).Skip(KeepBackups))
                try { File.Delete(old); } catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }

            return dst;
        }
        catch { return null; }
    }

    /// <summary>读文件带重试：服务端 <c>JsonDb.Save()</c> 是整文件覆盖写，瞬间可能读到半截。</summary>
    private static string ReadTextWithRetry(string path, int attempts = 4)
    {
        Exception? last = null;
        for (int i = 0; i < attempts; i++)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var sr = new StreamReader(fs, Encoding.UTF8);
                string s = sr.ReadToEnd();
                if (s.TrimEnd().EndsWith('}')) return s;      // 结构完整
                last = new IOException("文件结构不完整（可能正在被写入）");
            }
            catch (Exception ex) { last = ex; }
            Thread.Sleep(120);
        }
        throw last ?? new IOException("未知读取错误");
    }
}