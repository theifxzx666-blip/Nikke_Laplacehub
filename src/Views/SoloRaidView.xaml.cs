using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Laplacehub.Core;

namespace Laplacehub.Views;

/// <summary>
/// 单人突袭配置：把挑战进度直接开到指定难度，并可切换服务端当前生效的期次。
///
/// <para>
/// 客户端用服务端下发的「已通关最高难度」（NetUserSoloRaidInfo.LastClearLevel）判断
/// 下一档能不能打。把前 N 档标记成已通关，客户端就会认为全部解锁。
/// </para>
/// <para>
/// 期次由服务端 db.json 的 <c>CurrentSoloRaidId</c> 决定（0 = 自动取最新一期）。
/// 各期的进度存在各自的 <c>SoloRaidData[raidId]</c> 里，互不影响。
/// </para>
/// </summary>
public partial class SoloRaidView : UserControl
{
    private static readonly Brush ClearBrush = MakeBrush(Laplacehub.Services.ThemeService.SoloClear);
    private static readonly Brush OpenBrush = MakeBrush(Laplacehub.Services.ThemeService.SoloOpen);
    private static readonly Brush ClosedBrush = MakeBrush(Laplacehub.Services.ThemeService.SoloClosed);

    private readonly ObservableCollection<SoloRaidLevelRow> _rows = [];
    private readonly ObservableCollection<SoloRaidSeasonDto> _seasons = [];
    private SoloRaidConfigDto? _cfg;

    /// <summary>程序化改选中项时不要触发「浏览」逻辑，避免刷新时反复请求。</summary>
    private bool _suppressSeasonChange;

    public SoloRaidView()
    {
        InitializeComponent();
        LevelGrid.ItemsSource = _rows;
        SeasonBox.ItemsSource = _seasons;
        TxtThrough.Text = "0";
        Loaded += async (_, _) => await ReloadAsync();
        AppServices.Session.Changed += OnSessionChanged;
        Unloaded += (_, _) => AppServices.Session.Changed -= OnSessionChanged;
    }

    private static Brush MakeBrush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    private void OnSessionChanged() => Dispatcher.Invoke(() =>
    {
        TxtUser.Text = AppServices.Session.CurrentUser?.Display ?? "（未选择用户）";
        bool hasUser = AppServices.Session.CurrentUser is not null;
        BtnApply.IsEnabled = hasUser;
        BtnUnlockAll.IsEnabled = hasUser;
        SeasonBox.IsEnabled = hasUser;
        BtnUseSeason.IsEnabled = hasUser;
        BtnAutoSeason.IsEnabled = hasUser;
    });

    private void Log(string text)
    {
        TxtLog.AppendText($"{DateTime.Now:HH:mm:ss}  {text}\r\n");
        TxtLog.ScrollToEnd();
    }

    /// <summary>读取数据。<paramref name="raidId"/> = 0 表示读当前生效期次。</summary>
    private async Task ReloadAsync(int raidId = 0)
    {
        OnSessionChanged();

        if (AppServices.Session.CurrentUser is null)
        {
            TxtLog.Clear();
            Log("请先在右上角选择目标用户");
            _rows.Clear();
            _seasons.Clear();
            TxtRaid.Text = TxtProgress.Text = "";
            return;
        }

        TxtLog.Clear();
        var cfg = await AppServices.Session.LoadSoloRaidAsync(raidId);
        if (cfg is null)
        {
            Log("读取失败，检查服务端是否已更新到支持本功能的版本");
            return;
        }

        _cfg = cfg;

        // 期次下拉：保持原有选中项（按 RaidId 匹配），不触发浏览
        _suppressSeasonChange = true;
        _seasons.Clear();
        foreach (var s in cfg.Raids) _seasons.Add(s);
        var picked = _seasons.FirstOrDefault(x => x.RaidId == cfg.RaidId);
        SeasonBox.SelectedItem = picked;
        _suppressSeasonChange = false;

        string bossName = BossText.Resolve(cfg.BossName);
        string element = cfg.ElementText;

        // 状态行：第 N 期 · boss · 代码 · 共 N 档 · 生效状态（不再显示 RaidId）
        var head = new List<string>();
        head.Add(picked is null ? "未知期次" : $"第 {picked.Index} 期");
        if (bossName.Length > 0) head.Add(bossName);
        if (element.Length > 0) head.Add(element);
        head.Add(cfg.MaxLevel >= 8
            ? $"共 {cfg.MaxLevel} 档（1-7 常规 · 8 挑战）"
            : $"共 {cfg.MaxLevel} 档");
        head.Add(cfg.RaidId == cfg.CurrentRaidId ? "游戏内生效中" : "未生效");

        TxtRaid.Text = string.Join(" · ", head);
        TxtRaid.ToolTip = TxtRaid.Text;
        if (picked is not null) SeasonBox.ToolTip = picked.Display;

        TxtProgress.Text = cfg.LastClearLevel <= 0
            ? "尚未通关任何难度"
            : cfg.LastClearLevel >= cfg.MaxLevel
                ? $"第 {cfg.LastClearLevel} 档（已全部通关，含挑战模式）"
                : $"第 {cfg.LastClearLevel} 档（客户端会认为第 {cfg.LastClearLevel + 1} 档可打）";
        TxtProgress.ToolTip = TxtProgress.Text;

        _rows.Clear();
        bool hasChallenge = cfg.MaxLevel >= 8;

        // 服务端只返回存档里已存在的档位，缺的档不会出现在列表里 ——
        // 按 1..上限 补齐，保证 8 档永远一行不少（缺的显示「未开放」）。
        var byLevel = cfg.Levels
            .GroupBy(x => x.Level)
            .ToDictionary(g => g.Key, g => g.First());
        int topLevel = Math.Max(cfg.MaxLevel, byLevel.Count == 0 ? 0 : byLevel.Keys.Max());

        for (int lv = 1; lv <= topLevel; lv++)
        {
            byLevel.TryGetValue(lv, out var rec);
            _rows.Add(new SoloRaidLevelRow
            {
                Level = lv,
                IsClear = rec?.IsClear ?? false,
                IsOpen = rec?.IsOpen ?? false,
                Hp = rec?.Hp ?? 0,
                TotalDamage = rec?.TotalDamage ?? 0,
                // 8 档制：第 8 档是挑战模式，1~7 是常规难度
                IsChallenge = hasChallenge && lv >= 8,
                StateColor = (rec?.IsClear ?? false) ? ClearBrush
                    : (rec?.IsOpen ?? false) ? OpenBrush
                    : ClosedBrush
            });
        }

        TxtThrough.Text = cfg.MaxLevel.ToString(CultureInfo.InvariantCulture);
        Log($"已读取：第 {picked?.Index ?? 0} 期" +
            (bossName.Length > 0 ? $"，Boss {bossName}" : "") +
            (element.Length > 0 ? $"，代码 {element}" : "") +
            $"，已通关到第 {cfg.LastClearLevel} 档");

        // 名字没解析出来时说明原因，避免当成 bug
        if (bossName.Length == 0 && !string.IsNullOrWhiteSpace(cfg.BossName))
            Log("这期的 boss 名在客户端语言包里没有（一般是国服还没上线的新 boss），只显示代码。");
    }

    private async void SeasonBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSeasonChange) return;
        if (SeasonBox.SelectedItem is not SoloRaidSeasonDto s) return;
        if (_cfg is not null && s.RaidId == _cfg.RaidId) return;

        await ReloadAsync(s.RaidId);
    }

    private async void UseSeason_Click(object sender, RoutedEventArgs e)
    {
        if (SeasonBox.SelectedItem is not SoloRaidSeasonDto s) { Log("先选一个期次"); return; }

        bool ok = await AppServices.Session.SelectSoloRaidAsync(s.RaidId);
        if (!ok) return;

        Log($"已把第 {s.Index} 期（Raid {s.RaidId}）设为当前期");
        Log("游戏里要看到变化：点顶栏「刷新客户端」，客户端退回标题重新登录即可。");
        await ReloadAsync(s.RaidId);
    }

    private async void AutoSeason_Click(object sender, RoutedEventArgs e)
    {
        bool ok = await AppServices.Session.SelectSoloRaidAsync(0);
        if (!ok) return;

        Log("已恢复自动：游戏里用最新一期");
        Log("游戏里要看到变化：点顶栏「刷新客户端」，客户端退回标题重新登录即可。");
        await ReloadAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
        => await ReloadAsync(_cfg?.RaidId ?? 0);

    private async void UnlockAll_Click(object sender, RoutedEventArgs e)
    {
        if (_cfg is null) { Log("先刷新一次再操作"); return; }

        TxtThrough.Text = _cfg.MaxLevel.ToString(CultureInfo.InvariantCulture);
        bool ok = await AppServices.Session.UnlockSoloRaidAsync(0, _cfg.RaidId);
        if (!ok) return;

        Log($"已把 Raid {_cfg.RaidId} 的 1~{_cfg.MaxLevel} 档全部标记为已通关" +
            (_cfg.MaxLevel >= 8 ? "（第 8 档为挑战模式）" : ""));
        Log("游戏里要看到变化：点顶栏「刷新客户端」，客户端退回标题重新登录即可。");
        await ReloadAsync(_cfg.RaidId);
    }

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (_cfg is null) { Log("先刷新一次再操作"); return; }

        if (!int.TryParse(TxtThrough.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int through))
        {
            Log("请填一个整数（0 = 全部解锁）");
            return;
        }
        if (through < 0 || through > _cfg.MaxLevel)
        {
            Log($"取值范围 0 ~ {_cfg.MaxLevel}（0 表示全部解锁）");
            return;
        }

        bool ok = await AppServices.Session.UnlockSoloRaidAsync(through, _cfg.RaidId);
        if (!ok) return;

        Log(through <= 0
            ? $"Raid {_cfg.RaidId} 已全部解锁（1~{_cfg.MaxLevel} 档）"
            : through >= 8
                ? $"Raid {_cfg.RaidId} 已开放到第 {through} 档（含挑战模式）"
                : $"Raid {_cfg.RaidId} 已开放到第 {through} 档");
        Log("游戏里要看到变化：点顶栏「刷新客户端」，客户端退回标题重新登录即可。");
        await ReloadAsync(_cfg.RaidId);
    }
}
