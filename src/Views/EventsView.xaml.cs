using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Laplacehub.Core;

namespace Laplacehub.Views;

/// <summary>
/// 活动配置：勾选要在游戏里开放的活动，并调整活动时间偏移。
///
/// <para>
/// 两种勾选方式：
/// <list type="bullet">
/// <item>按 Banner —— 开放活动横幅，服务端会连带把它下面挂的子活动/抽卡/挑战一起下发（与官方后台 /admin/Events 完全一致）；</item>
/// <item>全部活动 —— 直接按 EventManager 的 Id 强制开放，任何活动都能单独开出来（需要新版服务端）。</item>
/// </list>
/// </para>
/// <para>
/// 客户端拿服务端下发的「活动开始时间」算到今天第几天，再对照活动表里的开放日程
/// 决定哪些关卡能打。所以把开始时间往前推（负偏移）就能跳过逐日解锁。
/// </para>
/// </summary>
public partial class EventsView : UserControl
{
    private readonly ObservableCollection<EventBannerRow> _rows = [];
    private readonly ObservableCollection<EventItemRow> _eventRows = [];
    private readonly List<EventBannerRow> _allBanners = [];
    private readonly List<EventItemRow> _allEvents = [];
    private bool _loading;

    private bool ShowEvents => ModeBox.SelectedIndex == 1;

    public EventsView()
    {
        InitializeComponent();

        EventGrid.ItemsSource = _rows;

        TxtStart.Text = "-21";
        TxtEnd.Text = "30";
        Loaded += async (_, _) => await ReloadAsync();
    }

    private void UpdateEmptyState()
    {
        int count = ShowEvents ? _eventRows.Count : _rows.Count;
        TxtEmpty.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TxtEmpty.Text = ShowEvents
            ? (_allEvents.Count == 0
                ? "服务端是旧版，没有「全部活动」清单；换新版 EpinelPS.exe 后这里会列出所有活动"
                : "没有匹配的活动，换个关键词试试")
            : "点右下角「重新读取」加载活动列表";
    }

    private void Log(string text) => TxtLog.AppendText($"{DateTime.Now:HH:mm:ss}  {text}\r\n");

    /// <summary>服务端本地化表（旧版）查不到的新活动会原样返回 localkey，用内置字典再兜一层。</summary>
    private static string LocalizeName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var (zh, _) = AppServices.Names.Resolve(raw);
        return string.IsNullOrWhiteSpace(zh) ? raw : zh;
    }

    private void LogClear() => TxtLog.Clear();

    private async Task ReloadAsync()
    {
        if (_loading) return;
        _loading = true;
        var loaded = false;
        BtnSave.IsEnabled = false;
        try
        {
            LogClear();
            var cfg = await AppServices.Session.LoadEventsAsync();
            if (cfg is null)
            {
                Log(AppServices.Session.IsLoggedIn ? "读取失败，请核对服务端版本后重新读取" : "请先登录 GM，再重新读取活动列表");
                return;
            }

            var eventIds = cfg.Events.Select(e => e.Id).ToHashSet();
            var banners = cfg.Banners.Select(b => b.Id).ToHashSet();
            _allBanners.Clear();
            foreach (var b in cfg.Banners)
            {
                string code = (b.Resource ?? "").Replace("btn_event_enter_", "").Trim();
                _allBanners.Add(new EventBannerRow
                {
                    Id = b.Id,
                    EventId = b.EventId,
                    Name = LocalizeName(b.Name),
                    Code = code.Length > 0 ? code : "未命名活动",
                    Resource = b.Resource ?? "",
                    SystemTypeName = b.SystemTypeName,
                    InitiallyEnabled = b.Active, Linked = eventIds.Contains(b.EventId),
                    IsActive = b.Active
                });
            }

            _allEvents.Clear();
            foreach (var e in cfg.Events)
            {
                _allEvents.Add(new EventItemRow
                {
                    Id = e.Id,
                    Name = LocalizeName(e.Name),
                    Resource = (e.Resource ?? "").Trim(),
                    SystemTypeName = e.SystemTypeName,
                    BannerId = e.BannerId,
                    CoveredByBanner = e.CoveredByBanner,
                    InitiallyEnabled = e.Forced,
                    Linked = (e.ParentEventId == 0 || eventIds.Contains(e.ParentEventId))
                          && (e.BannerId == 0 || banners.Contains(e.BannerId)),
                    IsForced = e.Forced
                });
            }

            loaded = _allBanners.Count + _allEvents.Count > 0;
            TxtStart.Text = cfg.StartOffsetDays.ToString(CultureInfo.InvariantCulture);
            TxtEnd.Text = cfg.EndOffsetDays.ToString(CultureInfo.InvariantCulture);
            ApplyFilter();

            Log($"已读取 {_allBanners.Count} 个活动横幅、{_allEvents.Count} 个活动" +
                (cfg.Events.Count == 0 ? "（服务端是旧版，没有「全部活动」清单）" : ""));
        }
        finally
        {
            BtnSave.IsEnabled = loaded;
            _loading = false;
        }
    }

    /// <summary>按当前模式和搜索词刷新可见列表。</summary>
    private void ApplyFilter()
    {
        string q = TxtSearch.Text.Trim();

        _rows.Clear();
        foreach (var b in _allBanners)
        {
            if (q.Length == 0
                || b.Code.Contains(q, StringComparison.OrdinalIgnoreCase)
                || b.Display.Contains(q, StringComparison.OrdinalIgnoreCase)
                || b.Id.ToString().Contains(q)
                || b.EventId.ToString().Contains(q))
            {
                _rows.Add(b);
            }
        }

        _eventRows.Clear();
        foreach (var e in _allEvents)
        {
            if (q.Length == 0
                || e.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.Resource.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.Id.ToString().Contains(q)
                || e.SystemTypeName.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                _eventRows.Add(e);
            }
        }

        UpdateCount();
        UpdateEmptyState();
    }

    private void UpdateCount()
    {
        if (ShowEvents)
        {
            int forced = _allEvents.Count(x => x.IsForced);
            TxtCount.Text = $"共 {_allEvents.Count} 个活动，已强制开放 {forced} 个";
        }
        else
        {
            TxtCount.Text = $"共 {_allBanners.Count} 个，已开放 {_allBanners.Count(r => r.IsActive)} 个" +
                            (TxtSearch.Text.Trim().Length > 0 ? $"（筛出 {_rows.Count} 个）" : "");
        }
    }

    private void ModeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (EventGrid is null || TxtSearch is null) return;

        bool events = ShowEvents;
        EventGrid.ItemsSource = events ? _eventRows : _rows;
        ApplyFilter();
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        ApplyFilter();
    }

    private async void Reload_Click(object sender, RoutedEventArgs e) => await ReloadAsync();

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (ShowEvents)
        {
            foreach (var r in _eventRows) if (r.CanEnable) r.IsForced = true;
            Log($"已勾选筛出的 {_eventRows.Count} 个活动（点「保存配置」生效）");
        }
        else
        {
            foreach (var r in _rows) if (r.CanEnable) r.IsActive = true;
            Log($"已勾选筛出的 {_rows.Count} 个横幅（点「保存配置」生效）");
        }
        UpdateCount();
    }

    private void SelectNone_Click(object sender, RoutedEventArgs e)
    {
        if (ShowEvents)
        {
            foreach (var r in _eventRows) r.IsForced = false;
        }
        else
        {
            foreach (var r in _rows) r.IsActive = false;
        }
        Log("已清空当前列表的勾选（点「保存配置」生效）");
        UpdateCount();
    }

    /// <summary>只保留 ID 最大那个横幅，等价于官方后台的 Activate Latest。</summary>
    private void LatestOnly_Click(object sender, RoutedEventArgs e)
    {
        if (_allBanners.Count == 0) { Log("还没有读取到活动列表"); return; }

        var latest = _allBanners.OrderByDescending(b => b.Id).First();
        if (!latest.CanEnable && !latest.InitiallyEnabled)
        {
            Log($"最新横幅 {latest.Id} 缺少可识别类型或关联活动，已保留原选择");
            return;
        }
        foreach (var b in _allBanners) b.IsActive = b.Id == latest.Id;

        Log($"已选中最新一期：{latest.Display}（Banner {latest.Id} / EventId {latest.EventId}），点「保存配置」生效");
        UpdateCount();
    }

    private void UnlockAll_Click(object sender, RoutedEventArgs e)
    {
        TxtStart.Text = "-60";
        TxtEnd.Text = "60";
        Log("已填入一键全解锁参数（开始 -60 天 / 结束 +60 天），点「保存配置」生效");
    }

    private void ResetDefault_Click(object sender, RoutedEventArgs e)
    {
        TxtStart.Text = "-21";
        TxtEnd.Text = "30";
        Log("已填入默认参数（开始 -21 天 / 结束 +30 天），点「保存配置」生效");
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(TxtStart.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int start))
        {
            Log("开始偏移必须是整数（可以为负数）");
            return;
        }
        if (!int.TryParse(TxtEnd.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int end))
        {
            Log("结束偏移必须是整数");
            return;
        }
        if (start < -3650 || start > 3650 || end < -3650 || end > 3650)
        {
            Log("偏移请控制在 ±3650 天以内");
            return;
        }

        var invalid = _allBanners.Where(r => r.IsActive && !r.InitiallyEnabled && !r.CanEnable).Select(r => $"Banner {r.Id}")
            .Concat(_allEvents.Where(r => r.IsForced && !r.InitiallyEnabled && !r.CanEnable).Select(r => $"活动 {r.Id}")).ToArray();
        if (invalid.Length > 0)
        {
            Log("未保存，新增项缺少可识别类型或关联记录，请取消勾选：" + string.Join("、", invalid));
            return;
        }
        var ids = _allBanners.Where(r => r.IsActive).Select(r => r.Id).ToList();
        var forced = _allEvents.Where(r => r.IsForced).Select(r => r.Id).ToList();

        BtnSave.IsEnabled = false;
        try
        {
            bool ok = await AppServices.Session.SaveEventsAsync(ids, start, end, forced);
            if (!ok) return;

            UpdateCount();
            Log($"保存成功：{ids.Count} 个横幅、{forced.Count} 个活动强制开放，偏移 {start}/{end} 天");
            Log("进游戏看变化：点顶栏「刷新客户端」，客户端退回标题重新登录即可。");
        }
        finally
        {
            BtnSave.IsEnabled = true;
        }
    }
}
