using System.Text.Json;

namespace Laplacehub;

/// <summary>某一时刻从 db.json 读到的用户持有快照。只读，不写任何文件。</summary>
public sealed class UserSnapshot
{
    public ulong UserId { get; init; }
    public string Nickname { get; init; } = "";
    public string SourcePath { get; init; } = "";
    public DateTime LoadedAt { get; init; } = DateTime.Now;

    /// <summary>ItemType → 持有总数（同一 ItemType 可能有多条堆叠，已累加）</summary>
    public Dictionary<int, long> ItemCounts { get; } = new();
    /// <summary>Tid → 等级（用户已拥有的角色）</summary>
    public Dictionary<int, int> CharacterLevels { get; } = new();
    /// <summary>货币名 → 数量，如 Gold / FreeCash</summary>
    public Dictionary<string, long> Currency { get; } = new();

    public int ItemStackCount { get; set; }
    public int CharacterCount => CharacterLevels.Count;

    public long ItemCount(int id) => ItemCounts.TryGetValue(id, out var v) ? v : 0;
    public bool HasCharacter(int tid) => CharacterLevels.ContainsKey(tid);
    public int CharacterLevel(int tid) => CharacterLevels.TryGetValue(tid, out var v) ? v : 0;
}

/// <summary>
/// db.json 只读解析器。
/// EpinelPS 的 JsonDb 在每次命令执行后立刻 Save()，所以文件内容是实时的；
/// 工具只读取，绝不低于写盘（服务端持有唯一写权限）。
/// </summary>
public static class DbReader
{
    private static readonly JsonDocumentOptions Opt = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    /// <summary>读指定用户的持有快照；用户不存在返回 null。</summary>
    public static UserSnapshot? Read(string dbPath, ulong userId)
        => Read(dbPath, userId, out _);

    public static UserSnapshot? Read(string dbPath, ulong userId, out string error)
    {
        error = "";
        if (string.IsNullOrWhiteSpace(dbPath) || !File.Exists(dbPath))
        {
            error = "存档文件不存在：" + dbPath;
            return null;
        }

        // 服务端 Save() 期间读到半个文件的情况极少，但重试一次成本极低
        byte[] raw = [];
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try { raw = File.ReadAllBytes(dbPath); break; }
            catch (IOException) when (attempt < 2) { Thread.Sleep(120); }
            catch (Exception ex) { error = "读取失败：" + ex.Message; return null; }
        }
        if (raw.Length == 0) { error = "存档文件为空：" + dbPath; return null; }

        try
        {
            using var doc = JsonDocument.Parse(raw, Opt);
            if (!doc.RootElement.TryGetProperty("Users", out var users) || users.ValueKind != JsonValueKind.Array)
            {
                error = "db.json 结构异常：找不到 Users 数组";
                return null;
            }

            foreach (var u in users.EnumerateArray())
            {
                if (!u.TryGetProperty("ID", out var idEl)) continue;
                if (ToU64(idEl) != userId) continue;

                var snap = new UserSnapshot
                {
                    UserId = userId,
                    Nickname = Str(u, "Nickname"),
                    SourcePath = dbPath
                };

                int stacks = 0;
                if (u.TryGetProperty("Items", out var items) && items.ValueKind == JsonValueKind.Array)
                {
                    foreach (var it in items.EnumerateArray())
                    {
                        int type = (int)ToI64(Get(it, "ItemType"));
                        if (type == 0) continue;
                        long cnt = ToI64(Get(it, "Count"));
                        snap.ItemCounts[type] = snap.ItemCounts.TryGetValue(type, out var old) ? old + cnt : cnt;
                        stacks++;
                    }
                }

                if (u.TryGetProperty("Characters", out var chars) && chars.ValueKind == JsonValueKind.Array)
                {
                    foreach (var c in chars.EnumerateArray())
                    {
                        int tid = (int)ToI64(Get(c, "Tid"));
                        if (tid == 0) continue;
                        snap.CharacterLevels[tid] = (int)ToI64(Get(c, "Level"));
                    }
                }

                if (u.TryGetProperty("Currency", out var cur) && cur.ValueKind == JsonValueKind.Object)
                {
                    foreach (var p in cur.EnumerateObject())
                        snap.Currency[p.Name] = ToI64(p.Value);
                }

                snap.ItemStackCount = stacks;
                return snap;
            }

            error = $"存档里没有 ID={userId} 的用户";
            return null;
        }
        catch (JsonException ex)
        {
            error = "解析失败（文件可能正在被写入）：" + ex.Message;
            return null;
        }
        catch (Exception ex)
        {
            error = "读取异常：" + ex.Message;
            return null;
        }
    }

    private static JsonElement Get(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v
         : e.ValueKind == JsonValueKind.Object && e.TryGetProperty(char.ToLowerInvariant(name[0]) + name[1..], out var v2) ? v2
         : default;

    private static string Str(JsonElement e, string name)
    {
        var v = Get(e, name);
        return v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : "";
    }

    private static ulong ToU64(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Number => e.TryGetUInt64(out var u) ? u : (ulong)Math.Max(0, e.TryGetInt64(out var s) ? s : 0),
        JsonValueKind.String => ulong.TryParse(e.GetString(), out var p) ? p : 0,
        _ => 0
    };

    private static long ToI64(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Number => e.TryGetInt64(out var v) ? v : (long)(e.TryGetDouble(out var d) ? d : 0),
        JsonValueKind.String => long.TryParse(e.GetString(), out var p) ? p : 0,
        _ => 0
    };
}

/// <summary>在磁盘上找 EpinelPS 的 db.json。</summary>
public static class DbLocator
{
    private static readonly string[] Known =
    [
        @"E:\[3]Nikke\EpinelPS\db.json",
        @"D:\[3]Nikke\EpinelPS\db.json",
        @"C:\[3]Nikke\EpinelPS\db.json",
        @"D:\Nikke\EpinelPS\db.json",
        @"D:\Codex\Nikke\EpinelPS\db.json",
    ];

    /// <summary>服务端进程名。服务端正跑在这台机器上时，它自己的目录就是最权威的答案。</summary>
    private static readonly string[] ServerProcesses = ["EpinelPS", "EpinelPS.Server"];

    /// <summary>
    /// 定位顺序：用户指定 → 运行中的服务端进程目录 → 已知的常见安装位置 → 浅扫磁盘。
    /// <paramref name="maxDepth"/> 越大扫得越深也越慢，启动阶段用 2，后台补扫用 3。
    /// </summary>
    public static string? Probe(string? hint, Action<string>? log = null, int maxDepth = 2,
                                bool scanDrives = true, int timeBudgetMs = 15_000)
    {
        if (!string.IsNullOrWhiteSpace(hint))
        {
            var h = hint.Trim().Trim('"');
            if (Directory.Exists(h))
            {
                var inDir = Path.Combine(h, "db.json");
                if (File.Exists(inDir)) return inDir;
            }
            if (File.Exists(h)) return h;
        }

        // 服务端必然开着（工具要靠它登录），直接问它的工作目录，不用碰运气扫盘
        var fromProcess = FromRunningServer(log);
        if (fromProcess is not null) return fromProcess;

        foreach (var p in Known)
            if (File.Exists(p)) return p;

        if (!scanDrives) return null;

        long deadline = Environment.TickCount64 + timeBudgetMs;
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable)) continue;
            if (!drive.IsReady) continue;
            log?.Invoke($"扫描 {drive.Name} 查找 db.json …");
            var hit = Scan(drive.RootDirectory.FullName, maxDepth, deadline);
            if (hit != null) return hit;
        }
        return null;
    }

    /// <summary>从正在运行的 EpinelPS 进程反查 db.json（跨权限/跨架构取不到就跳过）。</summary>
    public static string? FromRunningServer(Action<string>? log = null)
    {
        foreach (var name in ServerProcesses)
        {
            System.Diagnostics.Process[] list;
            try { list = System.Diagnostics.Process.GetProcessesByName(name); }
            catch { continue; }

            foreach (var p in list)
            {
                using (p)
                {
                    string? dir = null;
                    try { dir = Path.GetDirectoryName(p.MainModule?.FileName); }
                    catch { /* 受保护进程取不到模块路径，跳过 */ }

                    if (string.IsNullOrEmpty(dir)) continue;

                    var db = Path.Combine(dir, "db.json");
                    if (!File.Exists(db)) continue;

                    log?.Invoke("从运行中的服务端进程定位到：" + db);
                    return db;
                }
            }
        }
        return null;
    }

    /// <summary>递归扫描。内部可见是为了让自检能直接验证「目录里只有 db.json 也能被认出来」。</summary>
    internal static string? Scan(string dir, int depth, long deadline)
    {
        if (depth < 0) return null;
        if (Environment.TickCount64 > deadline) return null;   // 超时放弃，别让慢盘一直占 IO

        try
        {
            var db = Path.Combine(dir, "db.json");
            // 不再要求同目录必须有 EpinelPS.exe：很多人用别的启动器或改过名，
            // 改为看 db.json 内容像不像 EpinelPS 存档（根对象第一个键就是 Users）。
            if (File.Exists(db) &&
                (File.Exists(Path.Combine(dir, "EpinelPS.exe")) ||
                 File.Exists(Path.Combine(dir, "EpinelPS.dll")) ||
                 LooksLikeEpinelDb(db)))
                return db;
        }
        catch { return null; }

        string[] subs;
        try { subs = Directory.GetDirectories(dir); }
        catch { return null; }

        foreach (var sub in subs)
        {
            var name = Path.GetFileName(sub);
            if (name.StartsWith('$') || name.StartsWith('.') ||
                name.Equals("Windows", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Program Files", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Program Files (x86)", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("ProgramData", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Users", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("node_modules", StringComparison.OrdinalIgnoreCase))
                continue;

            // 备份/回收目录里的 db.json 是旧副本，扫出来会让 GM 写到错的存档上
            if (IsBackupDir(name)) continue;

            var hit = Scan(sub, depth - 1, deadline);
            if (hit != null) return hit;
        }
        return null;
    }

    /// <summary>备份/回收类目录名：里面的 db.json 不能当作服务端正在使用的存档。</summary>
    internal static bool IsBackupDir(string name) =>
        name.Contains("backup", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("备份", StringComparison.Ordinal) ||
        name.Contains(".bak", StringComparison.OrdinalIgnoreCase) ||
        name.Contains(".old", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("_gm-", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("_trash", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("回收站", StringComparison.OrdinalIgnoreCase);

    /// <summary>读文件头判断是不是 EpinelPS 的 db.json —— 只读前 2 KB，不解析整个文件。</summary>
    private static bool LooksLikeEpinelDb(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            int n = (int)Math.Min(2048, fs.Length);
            if (n <= 2) return false;

            var buf = new byte[n];
            int read = fs.Read(buf, 0, n);
            return System.Text.Encoding.UTF8.GetString(buf, 0, read).Contains("\"Users\"", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }
}
