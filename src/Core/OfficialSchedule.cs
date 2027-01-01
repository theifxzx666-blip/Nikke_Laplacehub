using System.Windows;
using System.Windows.Threading;

namespace Laplacehub.Core;

internal sealed record Period(string Title, string Kind, DateTimeOffset Start, DateTimeOffset End, int[] Events, int[] Pools)
{
    internal bool Live(DateTimeOffset time) => time >= Start && time < End;
    internal string Status(DateTimeOffset time) => time < Start ? "即将开放" : time < End ? "进行中" : "已结束";
    public string Range => $"{Start.ToOffset(TimeSpan.FromHours(8)):MM/dd HH:mm} → {End.ToOffset(TimeSpan.FromHours(8)):MM/dd HH:mm}";
    public string Ids => string.Join("    ", new[] { Events.Length == 0 ? "" : "活动 " + string.Join(" / ", Events),
        Pools.Length == 0 ? "" : "卡池 " + string.Join(" / ", Pools) }.Where(x => x.Length > 0));
}

internal static class OfficialSchedule
{
    // 国际服公告 https://nikke.hotcool.tw/m/News_detail-255 。维护后开放的条目采用计划结束时刻。
    internal static readonly Period[] All = Load();
    static Period[] Load()
    {
        var asm = typeof(OfficialSchedule).Assembly;
        using var stream = asm.GetManifestResourceStream(asm.GetManifestResourceNames().Single(x => x.EndsWith(".official_schedule.json", StringComparison.Ordinal)))!;
        return System.Text.Json.JsonSerializer.Deserialize<Period[]>(stream)!;
    }
    internal static Period? Event(int id) => All.FirstOrDefault(x => x.Events.Contains(id));
    internal static Period? Pool(int id) => All.FirstOrDefault(x => x.Pools.Contains(id));
    internal static int Rank(Period? item, DateTimeOffset now) => item == null ? 3 : item.Live(now) ? 0 : item.Start > now ? 1 : 2;
    internal static Period? Cover(DateTimeOffset time) => All.Where(x => x.Live(time))
        .OrderByDescending(x => x.Start).FirstOrDefault() ?? All.Where(x => x.Start > time).MinBy(x => x.Start);

    internal static void Watch(FrameworkElement owner, Action update)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        int previous = -1;
        void Tick()
        {
            var now = DateTimeOffset.UtcNow;
            var state = All.Sum(x => (now >= x.Start ? 1 : 0) + (now >= x.End ? 1 : 0));
            if (state == previous) return;
            previous = state;
            update();
        }
        timer.Tick += (_, _) => Tick();
        owner.Loaded += (_, _) => { Tick(); timer.Start(); };
        owner.Unloaded += (_, _) => timer.Stop();
        if (owner.IsLoaded) { Tick(); timer.Start(); }
    }
}
