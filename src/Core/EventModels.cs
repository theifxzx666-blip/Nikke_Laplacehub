using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Laplacehub.Core;

/// <summary>服务端 /adminapi/events 的返回，对应活动配置页。</summary>
public sealed class EventConfigDto
{
    public List<int> ActiveBannerIds { get; set; } = [];
    public int StartOffsetDays { get; set; } = -21;
    public int EndOffsetDays { get; set; } = 30;
    public List<EventBannerDto> Banners { get; set; } = [];

    /// <summary>手动强制开放的活动 Id（不依赖 banner）。</summary>
    public List<int> ForceEventIds { get; set; } = [];

    /// <summary>静态表里的全部活动（EventManager）。</summary>
    public List<EventItemDto> Events { get; set; } = [];
}

public sealed class EventBannerDto
{
    public int Id { get; set; }
    public int EventId { get; set; }
    public string Name { get; set; } = "";
    public string Resource { get; set; } = "";
    public int Order { get; set; }
    public bool Active { get; set; }
    public int SystemType { get; set; }
    public string SystemTypeName { get; set; } = "";
}

/// <summary>一条活动（EventManager）记录。</summary>
public sealed class EventItemDto
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>活动资源代号（服务端没本地化表时靠它辨认）。</summary>
    public string Resource { get; set; } = "";
    public int SystemType { get; set; }
    public string SystemTypeName { get; set; } = "";
    public int BannerId { get; set; }
    public int ParentEventId { get; set; }
    public bool Forced { get; set; }
    public bool CoveredByBanner { get; set; }
}

/// <summary>列表行：勾选状态要能双向绑定，所以带 INotifyPropertyChanged。</summary>
public sealed class EventBannerRow : INotifyPropertyChanged
{
    private bool _isActive;

    public int Id { get; init; }
    public int EventId { get; init; }
    public string Name { get; init; } = "";

    /// <summary>活动代号：banner 资源名去掉 btn_event_enter_ 前缀，例如 projectmatis。
    /// 服务端拿不到本地化文本时，这是唯一能辨认活动的信息。</summary>
    public string Code { get; init; } = "";

    public string Resource { get; init; } = "";
    public string SystemTypeName { get; init; } = "";

    /// <summary>活动类型的中文名；没收录的保留英文枚举名。</summary>
    public string TypeText => EventTypeNames.Get(SystemTypeName);
    public bool InitiallyEnabled { get; init; }
    public string ScheduleText => OfficialSchedule.Event(EventId) is { } period
        ? $"{period.Status(DateTimeOffset.UtcNow)} · {period.End.ToOffset(TimeSpan.FromHours(8)):MM/dd HH:mm} 截止" : Summary;
    public string Summary => !CanEnable ? "关联或类型待核对" : $"活动 {EventId}";

    /// <summary>活动列显示文本：有像样的名字就用名字，否则用代号。</summary>
    public string Display => !LooksMeaningful(Name) ? Code : Name;

    /// <summary>服务端返回的是不是 "Event:story_event_name_001" 这种原始本地化 key。</summary>
    private static bool LooksMeaningful(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return false;
        if (s.Contains(':')) return false;
        if (s.Contains("event_name_", StringComparison.OrdinalIgnoreCase)) return false;
        if (s.Contains("_name_", StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value) return;
            _isActive = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsChecked));
            OnPropertyChanged(nameof(StateText));
        }
    }

    // ── 下面是给 DataGrid 统一用的列绑定（两种模式共用一套列） ──

    /// <summary>勾选框绑这个（两种模式语义不同，但 UI 一致）。</summary>
    public bool IsChecked
    {
        get => IsActive;
        set => IsActive = value;
    }

    /// <summary>活动列：代号优先，有像样中文名才显示名字。</summary>
    public bool Linked { get; init; }
    public bool CanEnable => Id > 0 && EventId > 0 && Linked && EventTypeNames.Known(SystemTypeName);
    public string Title => Display;

    /// <summary>Banner 列。</summary>
    public string BannerText => Id.ToString();

    /// <summary>EventId 列。</summary>
    public string IdText => EventId.ToString();

    /// <summary>状态列。</summary>
    public string StateText => IsActive ? "已开放" : "未开放";

    /// <summary>行悬停提示。</summary>
    public string Tip => $"Banner {Id} · EventId {EventId}\n资源：{(Resource.Length > 0 ? Resource : "—")}";

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>EventSystemType 枚举 → 中文名。没收录的直接显示英文枚举名。</summary>
internal static class EventResources
{
    static readonly Lazy<Dictionary<int,string>> Codes = new(() =>
    {
        var assembly = typeof(EventResources).Assembly;
        using var stream = assembly.GetManifestResourceStream(assembly.GetManifestResourceNames()
            .Single(n => n.EndsWith(".event_resources.json", StringComparison.Ordinal)))!;
        return System.Text.Json.JsonSerializer.Deserialize<Dictionary<int,string>>(stream)!;
    });

    internal static string Code(int id) => Codes.Value.GetValueOrDefault(id, "");
    internal static string Label(int id) => Code(id) switch
    {
        "FAIRYTALESEND" => "FAIRY TALE'S END",
        "RAIDRUSH_MAYHEM" => "RAID RUSH · MAYHEM",
        "GACHA_C474" => "桃乐丝：女神",
        _ => ""
    };

    internal static string Title(int id, string fallback)
    {
        if (OfficialSchedule.Event(id) is { } period) return period.Title;
        var label = Label(id);
        if (label.Length > 0) return label;
        var code = Code(id);
        if (code.StartsWith("GACHA_C") && int.TryParse(code[7..], out int character))
        {
            var zh = AppServices.Names?.Resolve("Character:" + character).Zh;
            if (!string.IsNullOrEmpty(zh)) return zh;
        }
        return code.Length > 0 && (fallback is "" or "0" || fallback.Contains("event_name_"))
            ? code.Replace('_', ' ') : fallback;
    }

    internal static bool Matches(int id, string query)
    {
        static string Normalize(string text) => new(text.Where(char.IsLetterOrDigit).ToArray());
        var key = Normalize(query);
        return key.Length > 0 && Normalize(Code(id)).Contains(key, StringComparison.OrdinalIgnoreCase);
    }
}

public static class EventTypeNames
{
    private static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["None"] = "—",
        ["DailyMissionEvent"] = "日常任务",
        ["LoginEvent"] = "登录活动",
        ["ViewShortCut"] = "快捷入口",
        ["CooperationEvent"] = "协同作战",
        ["StoryEvent"] = "剧情活动",
        ["PickupGachaEvent"] = "限定抽卡",
        ["PollEvent"] = "投票活动",
        ["ComeBackUserEvent"] = "回归活动",
        ["EventPass"] = "活动通行证",
        ["FieldHubEvent"] = "野外活动",
        ["ShopEvent"] = "活动商店",
        ["MissionEvent"] = "任务活动",
        ["ChargeGachaEvent"] = "付费抽卡",
        ["MiniGameSortOut"] = "小游戏",
        ["CharacterSkillResetEvent"] = "技能重置",
        ["EventQuest"] = "活动任务",
        ["RewardUpEvent"] = "双倍奖励",
        ["SDBattleEvent"] = "模拟战",
        ["TextAdventure"] = "文字冒险",
        ["ChallengeModeEvent"] = "挑战模式",
        ["DailyFreeGachaEvent"] = "每日免费抽卡",
        ["BoxGachaEvent"] = "盒式抽卡",
        ["DiceEvent"] = "骰子活动",
        ["BBQTycoon"] = "烤肉大亨",
        ["CE002MiniGame"] = "CE002 小游戏",
        ["TriggerMissionEventReward"] = "任务奖励触发",
        ["ArenaRookieGroupShuffle"] = "新人竞技场分组",
        ["ArenaSpecialGroupShuffle"] = "特殊竞技场分组",
        ["NKSMiniGame"] = "NKS 小游戏",
        ["DatingSimulator"] = "恋爱模拟",
        ["68"] = "RAID RUSH",
        ["DessertRush"] = "甜点冲刺",
        ["CE003MiniGame"] = "CE003 小游戏",
        ["TowerDefense"] = "塔防",
        ["EventPlaySoda"] = "汽水小游戏",
        ["IslandAdventure"] = "海岛冒险",
        ["MiniGameDD"] = "DD 小游戏",
        ["CE004MiniGame"] = "CE004 小游戏",
        ["MVGMiniGame"] = "MVG 小游戏",
        ["DragonDungeonRunMiniGame"] = "龙之地下城小游戏",
        ["NewPlayerLottery"] = "新手抽奖",
        ["PirateCafe"] = "海盗咖啡厅",
        ["CEEvaMiniGame"] = "EVA 联动小游戏",
        ["BubbleMarchMiniGame"] = "泡泡行军小游戏",
        ["CE006BossChallengeMiniGame"] = "CE006 BOSS 挑战小游戏",
        ["SupportCharacterEvent"] = "助战角色活动",
        ["GachaBoard"] = "抽卡棋盘",
        ["FreeRewardPass"] = "免费奖励通行证",
        ["GachaPayback"] = "抽卡返利",
        ["FieldCollectEvent"] = "野外采集活动",
        ["MiniGameBTG"] = "BTG 小游戏",
        ["RopeRunningMiniGame"] = "跳绳小游戏",
        ["RebuildEdenMiniGame"] = "重建伊甸小游戏",
        ["CE007MiniGame"] = "CE007 小游戏",
        ["AZXAppleMiniGame"] = "AZX 苹果小游戏",
        ["TicketGachaEvent"] = "票券抽卡",
        ["ScenarioChoice"] = "剧情选择",
        ["CE008LycorisMiniGame"] = "CE008 Lycoris 小游戏",
        ["ItabagEvent"] = "痛包活动",
        ["InAppShopPurchasePointEvent"] = "内购积分活动",
        ["FARMiniGame"] = "FAR 小游戏",
        ["IslandBreakerMiniGame"] = "海岛破坏者小游戏",
        ["CE009MiniGame"] = "CE009 小游戏",
        ["TrailMarkerEvent"] = "轨迹标记活动",
        ["EventPunchMiniGame"] = "拳击小游戏",
        ["EventTextAdvPlus"] = "文字冒险+",
        ["ComeBackUserEventEmpty"] = "回归活动（空）",
        ["DiceTrack"] = "骰子轨道",
        ["ComeBackUserEvent2"] = "回归活动 2"
    };

    public static bool Known(string name) => !string.IsNullOrEmpty(name) && Map.ContainsKey(name) && Get(name) != "—";

    public static string Get(string? enumName)
    {
        if (string.IsNullOrWhiteSpace(enumName)) return "—";
        return Map.TryGetValue(enumName, out var cn) ? cn : enumName;
    }
}

/// <summary>「全部活动」列表的一行，可单独勾选强制开放。</summary>
public sealed class EventItemRow : INotifyPropertyChanged
{
    private bool _isForced;

    public int Id { get; init; }
    public string Name { get; init; } = "";
    /// <summary>活动资源代号，服务端没有本地化表时用它辨认活动。</summary>
    public string Resource { get; init; } = "";
    public string SystemTypeName { get; init; } = "";
    public int BannerId { get; init; }
    public bool CoveredByBanner { get; init; }

    public string TypeText => EventTypeNames.Get(SystemTypeName);
    public bool InitiallyEnabled { get; init; }
    public string ScheduleText => OfficialSchedule.Event(Id) is { } period
        ? $"{period.Status(DateTimeOffset.UtcNow)} · {period.End.ToOffset(TimeSpan.FromHours(8)):MM/dd HH:mm} 截止" : Summary;
    public string Summary => !CanEnable ? $"待核对 · {SystemTypeName}" :
        Id == 250001 ? "仅配置开放状态，战斗支持未验证" :
        BannerId > 0 ? $"横幅 {BannerId}" : Resource == "0" ? "" : Resource;

    /// <summary>活动列：代号 → 像样的中文名 → 「活动 Id」。</summary>
    public bool CanEnable => Id > 0 && Linked && EventTypeNames.Known(SystemTypeName);
    public bool Linked { get; init; } = true;
    public string Title
    {
        get
        {
            bool nameOk = !string.IsNullOrWhiteSpace(Name)
                          && !Name.Contains(':')
                          && !Name.Contains("event_name_", StringComparison.OrdinalIgnoreCase);

            if (EventResources.Label(Id).Length > 0) return EventResources.Label(Id);
            if (Resource.Length > 0 && !nameOk) return Resource;
            if (nameOk) return Name;
            if (Resource.Length > 0) return Resource;
            return "未命名活动";
        }
    }

    public bool IsForced
    {
        get => _isForced;
        set
        {
            if (_isForced == value) return;
            _isForced = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsChecked));
            OnPropertyChanged(nameof(StateText));
        }
    }

    // ── 与 EventBannerRow 同名，供同一个 DataGrid 复用列 ──

    public bool IsChecked
    {
        get => IsForced;
        set => IsForced = value;
    }

    /// <summary>Banner 列：挂了 banner 就显示 Id，没挂的显示「—」。</summary>
    public string BannerText => BannerId > 0 ? BannerId.ToString() : "—";

    /// <summary>活动 Id 列。</summary>
    public string IdText => Id.ToString();

    /// <summary>状态列：已通过 banner 自带 / 手动强制 / 未开放。</summary>
    public string StateText => IsForced ? "已强制开放" : CoveredByBanner ? "随 Banner 开放" : "未开放";

    public string Tip => $"活动 Id {Id}" + (BannerId > 0 ? $" · Banner {BannerId}" : " · 无 Banner");

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
