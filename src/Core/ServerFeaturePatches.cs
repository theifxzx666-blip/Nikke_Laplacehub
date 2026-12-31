using System.Text;

namespace Laplacehub.Core;

internal static class ServerFeaturePatches
{
    internal sealed record Spec(string Id, string Name, (string Text, bool Unicode)[] Markers);
    internal sealed record State(Spec Patch, string Status, string Detail);
    internal static readonly Spec[] Catalog =
    [
        new("01", "服务端单实例", [("EpinelPS-Service-443", true)]),
        new("02", "跳过上游更新检查", [("EPINELPS_ALLOW_UPDATE", true)]),
        new("03", "兼容 MD5 与明文登录", []),
        new("04", "大厅踢出中止处理", []),
        new("05", "GM 活动与单人突袭接口", [("ForceReloginTracker", false)]),
        new("06", "联盟管理", [("GuildRecord", false)]),
        new("07", "活动时间偏移", [("EventStartOffsetDays", false)]),
        new("08", "单人突袭期次", [("CurrentSoloRaidId", false)]),
        new("09", "竞技场、词条锁定与商店", [("ArenaHelper", false), ("/inventory/equipment/unlockoption", false), ("ShopProductWhitelist", false)]),
        new("10", "洗练内联词条锁定", [("oldLock=", true)]),
        new("11", "词条去重与同值重抽", [("EquipmentOptionRules", false), ("duplicate locked group repaired", true), ("all slots locked, reject reset", true), ("all slots locked, reject value reroll", true)]),
        new("12", "竞技场开放与战斗参数对齐", [("ArenaCombatPower", false), ("/arena/champion/group", false), ("/arena/champion/matchlist", false), ("champion get: state=", true)]),
        new("13", "保留竞技场队伍原始槽位", [("PickTeamSlots", false)]),
        new("14", "冠军决赛原生模拟与回放", [
            ("ChampionArenaSimClient", false),
            ("/arena/champion/replay", false),
            ("fabg_ArenaChampion", true),
            ("2024.12.26", true),
            ("arena-final-settle", true),
            ("ArenaWorkbench", false)
        ]),
        new("15", "冠军模拟静态数据 sidecar 路由", [("/staticdata/get", false)]),
        new("16", "155 静态表适配", [("qa-261231-12c", true), ("DispatchUnlockField155", false)])
    ];

    internal static State[] Inspect(Stream? input)
    {
        if (input is null) return Catalog.Select(p => new State(p, "待检查", "未找到服务端程序")).ToArray();
        var markers = Catalog.SelectMany(p => p.Markers).Distinct()
            .ToDictionary(m => m, m => (m.Unicode ? Encoding.Unicode : Encoding.UTF8).GetBytes(m.Text));
        var pending = new HashSet<(string Text, bool Unicode)>(markers.Keys);
        const int chunk = 1024 * 1024;
        var overlap = markers.Values.Max(m => m.Length) - 1;
        var buffer = new byte[chunk + overlap];
        int carry = 0;
        int read;
        while (pending.Count > 0 && (read = input.Read(buffer, carry, chunk)) > 0)
        {
            var length = carry + read;
            foreach (var marker in pending.ToArray())
                if (buffer.AsSpan(0, length).IndexOf(markers[marker]) >= 0) pending.Remove(marker);
            carry = Math.Min(length, overlap);
            buffer.AsSpan(length - carry, carry).CopyTo(buffer);
        }
        return Catalog.Select(p =>
        {
            var missing = p.Markers.Where(pending.Contains).Select(m => m.Text).ToArray();
            return p.Markers.Length == 0 ? new State(p, "待实测", "构建脚本未登记独立探针") :
                missing.Length == 0 ? new State(p, "探针通过", "本地程序包含已登记标记") :
                new State(p, "缺少探针", string.Join("、", missing));
        }).ToArray();
    }

    internal static void VerifyPackage(string zipPath, Action<State>? report)
    {
        using var zip = System.IO.Compression.ZipFile.OpenRead(zipPath);
        var candidates = zip.Entries.Where(e => e.FullName.Replace('\\', '/') is "EpinelPS.exe" or "EpinelPS/EpinelPS.exe").ToArray();
        if (candidates.Length != 1) throw new EnvException("UPD-2100 服务端 ZIP 必须有且只有一个标准位置的 EpinelPS.exe");
        using var exe = candidates[0].Open();
        var states = Inspect(exe);
        foreach (var state in states) report?.Invoke(state);
        if (states.Any(s => s.Status == "缺少探针"))
            throw new EnvException("UPD-2100 服务端包缺少功能探针，已拦截安装");
    }
}

