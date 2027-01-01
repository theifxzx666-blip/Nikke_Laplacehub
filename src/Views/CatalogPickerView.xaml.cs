using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Laplacehub.Core;
using Laplacehub.Data;
using Laplacehub.Services;

namespace Laplacehub.Views;

/// <summary>列表行的展示模型。<see cref="OwnedCount"/> 来自存档快照。</summary>
public sealed class PickRow(CatalogItem item, int defaultQty = 1, bool isCharacter = false) : INotifyPropertyChanged
{
    public CatalogItem Item { get; } = item;
    public int Id => Item.Id;
    public string Name => Item.Display;
    public string En => Item.En;
    public bool HasImage => false;

    /// <summary>角色页展示等级，道具页展示持有数量。</summary>
    public bool IsCharacter { get; } = isCharacter;

    private int _qty = defaultQty;

    /// <summary>本行要发放的数量。允许 0（输入中间态），发送时才兜底成 1。</summary>
    public int Qty
    {
        get => _qty;
        set
        {
            int v = value < 0 ? 0 : value > 999_999 ? 999_999 : value;
            if (v == _qty) return;
            _qty = v;
            Raise();
        }
    }

    /// <summary>发送时真正用的数量。</summary>
    public int EffectiveQty => _qty < 1 ? 1 : _qty;

    private long _ownedCount;

    /// <summary>
    /// 该用户当前持有的数值：道具页是堆叠总数，角色页是等级。
    /// 单独用数值保存，排序才能按大小而不是按显示文本。
    /// </summary>
    public long OwnedCount
    {
        get => _ownedCount;
        set
        {
            if (_ownedCount == value) return;
            _ownedCount = value;
            Raise();
            Raise(nameof(Owned));
        }
    }

    /// <summary>「持有」列的显示文本，没有则为空（保持列表干净）。</summary>
    public string Owned => _ownedCount <= 0
        ? ""
        : IsCharacter ? $"Lv.{_ownedCount}" : _ownedCount.ToString("N0");

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Raise([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>
/// 列头排序的比较器。默认比较器对中文按 Unicode 码点排，看起来是乱序；
/// 这里对名称类字段走 zh-CN 的拼音序，对数值字段按数值比较。
/// </summary>
public sealed class PickRowComparer(string sortMember, ListSortDirection direction)
    : IComparer, IComparer<PickRow>
{
    private static readonly CompareInfo Zh = CultureInfo.GetCultureInfo("zh-CN").CompareInfo;

    public int Compare(object? a, object? b)
    {
        if (ReferenceEquals(a, b)) return 0;
        if (a is not PickRow x) return -1;
        if (b is not PickRow y) return 1;
        return CompareCore(x, y);
    }

    public int Compare(PickRow? x, PickRow? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;
        return CompareCore(x, y);
    }

    private int CompareCore(PickRow x, PickRow y)
    {
        // 「持有」为 0 等于没有，不管升序降序都沉到列表末尾，
        // 否则升序时前面会是一大片空白行
        if (sortMember == nameof(PickRow.OwnedCount))
        {
            bool xNone = x.OwnedCount <= 0, yNone = y.OwnedCount <= 0;
            if (xNone != yNone) return xNone ? 1 : -1;
        }

        int r = sortMember switch
        {
            nameof(PickRow.Name) => Zh.Compare(x.Name, y.Name, CompareOptions.IgnoreCase),
            nameof(PickRow.En) => string.Compare(x.En, y.En, StringComparison.OrdinalIgnoreCase),
            nameof(PickRow.OwnedCount) => x.OwnedCount.CompareTo(y.OwnedCount),
            nameof(PickRow.Qty) => x.Qty.CompareTo(y.Qty),
            _ => x.Id.CompareTo(y.Id)
        };

        // 同值时用 ID 兜底，避免每次刷新顺序抖动
        if (r == 0 && sortMember != nameof(PickRow.Id)) r = x.Id.CompareTo(y.Id);

        return direction == ListSortDirection.Descending ? -r : r;
    }
}

/// <summary>页面参数：同一个视图既能发道具也能发角色。</summary>
/// <param name="RewardType">邮件附件用的奖励类型，见 <see cref="RewardTypes"/>（4=角色，5=道具）。</param>
public sealed record PickerSpec(
    int DataType,
    int RewardType,
    string SendCommand,
    string Title,
    string Subtitle,
    string ActionText,
    bool HasQuantity);

public partial class CatalogPickerView : UserControl
{
    private readonly PickerSpec _spec;
    private readonly ObservableCollection<PickRow> _rows = [];
    private readonly ListCollectionView _view;
    private Dictionary<int, long> _ownedCounts = [];
    private bool _loading;
    private bool _sending;
    private bool _onlyOwned;
    private bool _defaultSortApplied;

    public CatalogPickerView(PickerSpec spec)
    {
        InitializeComponent();
        _spec = spec;

        TitleText.Content = spec.Title;
        SubText.Text = spec.Subtitle;
        BtnSend.Content = spec.ActionText;
        QtyPanel.Visibility = spec.HasQuantity ? Visibility.Visible : Visibility.Collapsed;
        QtyColumn.Visibility = spec.HasQuantity ? Visibility.Visible : Visibility.Collapsed;
        if (!spec.HasQuantity) BtnFillQty.Visibility = Visibility.Collapsed;

        _view = (ListCollectionView)CollectionViewSource.GetDefaultView(_rows);
        _view.Filter = Filter;
        Grid.ItemsSource = _view;

        LoadMailDefaults();

        AppServices.Session.Changed += OnSessionChanged;

        Loaded += async (_, _) => await LoadAsync();
        Unloaded += (_, _) => AppServices.Session.Changed -= OnSessionChanged;
    }

    // ───────────────────────────── 邮件选项 ─────────────────────────────

    private void LoadMailDefaults()
    {
        var s = AppServices.Settings;

        _loading = true;
        TxtMailTitle.Text = s.MailTitle;
        TxtMailBody.Text = s.MailBody;
        NumMailDays.Value = Math.Clamp(s.MailDays, 1, 365);
        NumMailSender.Value = Math.Clamp(s.MailSender, 1, 99999);
        ChkMail.IsChecked = s.SendByMail;
        _loading = false;

        UpdateMailPanel();
    }

    private void UpdateMailPanel()
    {
        bool on = ChkMail.IsChecked == true;
        MailFields.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        MailHint.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ChkMail_Changed(object sender, RoutedEventArgs e)
    {
        UpdateMailPanel();
        if (_loading) return;

        AppServices.Settings.SendByMail = ChkMail.IsChecked == true;
        AppServices.SaveSettings();
    }

    private void SaveMailDefaults()
    {
        var s = AppServices.Settings;
        s.SendByMail = ChkMail.IsChecked == true;
        s.MailTitle = string.IsNullOrWhiteSpace(TxtMailTitle.Text) ? s.MailTitle : TxtMailTitle.Text.Trim();
        s.MailBody = string.IsNullOrWhiteSpace(TxtMailBody.Text) ? s.MailBody : TxtMailBody.Text.Trim();
        s.MailDays = (int)(NumMailDays.Value ?? 30);
        s.MailSender = (int)(NumMailSender.Value ?? 99);
        AppServices.SaveSettings();
    }

    // ───────────────────────────── 载入 ─────────────────────────────

    private void OnSessionChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(async () => { RefreshOwned(); await ReloadIfEmptyAsync(); });
            return;
        }

        RefreshOwned();
        _ = ReloadIfEmptyAsync();
    }

    /// <summary>自动登录是异步的：先打开页面、后登录成功时要把列表补载一次。</summary>
    private async Task ReloadIfEmptyAsync()
    {
        if (_rows.Count > 0 || !AppServices.Session.IsLoggedIn) return;
        await LoadAsync();
    }

    private bool IsCharSpec => _spec.DataType == GameDataTypes.Character;

    private bool Filter(object obj)
    {
        if (obj is not PickRow r) return false;
        if (_onlyOwned && r.OwnedCount <= 0) return false;
        return r.Item.Matches(SearchBox.Text);
    }

    private async Task LoadAsync()
    {
        if (!AppServices.Session.IsLoggedIn)
        {
            HintText.Text = "尚未登录，无法载入数据";
            return;
        }

        if (_loading) return;
        _loading = true;
        CatalogLoading.Visibility = Visibility.Visible;
        HintText.Text = $"正在读取{_spec.Title}目录…";
        BtnSend.IsEnabled = false;

        try
        {
            var items = await AppServices.Catalog.GetAsync(AppServices.Session.Api, _spec.DataType);
            HintText.Text = $"正在整理 {items.Count()} 项";
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);

            int defaultQty = (int)(QtyBox.Value ?? 1);
            var selected = Grid.SelectedItems.Cast<PickRow>().Select(r => r.Id).ToHashSet();
            var counts = new Dictionary<int,int>();
            foreach (var row in _rows) counts[row.Id] = row.Qty;
            using (_view.DeferRefresh())
            {
                _rows.Clear();
                foreach (var it in items)
                    _rows.Add(new PickRow(it, counts.GetValueOrDefault(it.Id,defaultQty), IsCharSpec));
            }

            RefreshOwned();
            UpdateCount();
            ApplyDefaultSort();
            if (selected.Count > 0)
                foreach (PickRow row in _view)
                    if (selected.Contains(row.Id)) Grid.SelectedItems.Add(row);
            HintText.Text = "";
        }
        catch (Exception ex)
        {
            HintText.Text = "载入失败：" + ex.Message;
            AppServices.Log.Error($"载入 {_spec.Title} 失败：{ex.Message}");
        }
        finally
        {
            _loading = false;
            CatalogLoading.Visibility = Visibility.Collapsed;
            BtnSend.IsEnabled = true;
            if (Window.GetWindow(this) is ShellWindow sw) sw.UpdateCacheStatus();
        }
    }

    /// <summary>把存档里的持有情况映射到列表上（只在选中用户变化或发放完成后重算）。</summary>
    private void RefreshOwned()
    {
        _ownedCounts = [];

        var user = AppServices.Session.CurrentUser;
        string? dbPath = AppServices.Archive.DbPath;

        if (user is not null && dbPath is not null)
        {
            var snap = DbReader.Read(dbPath, user.Id);
            if (snap is not null)
            {
                if (IsCharSpec)
                    foreach (var kv in snap.CharacterLevels) _ownedCounts[kv.Key] = kv.Value;
                else
                    foreach (var kv in snap.ItemCounts) _ownedCounts[kv.Key] = kv.Value;
            }
        }

        foreach (var r in _rows)
            r.OwnedCount = _ownedCounts.TryGetValue(r.Id, out var v) ? v : 0;

        _view.Refresh();
    }

    /// <summary>
    /// 首次载入后给一个确定的默认排序：持有多的在前，同值按 ID。
    /// 不做这一步时列表是服务端返回顺序，看起来像乱序。
    /// 只在第一次生效，用户之后点列头排序不会被覆盖。
    /// </summary>
    private void ApplyDefaultSort()
    {
        if (_defaultSortApplied || _rows.Count == 0) return;
        _defaultSortApplied = true;

        foreach (var c in Grid.Columns) c.SortDirection = null;

        var owned = Grid.Columns.FirstOrDefault(c => c.SortMemberPath == nameof(PickRow.OwnedCount));
        if (owned is not null) owned.SortDirection = ListSortDirection.Descending;

        _view.CustomSort = new PickRowComparer(nameof(PickRow.OwnedCount), ListSortDirection.Descending);
    }

    private void UpdateCount()
    {
        int shown = _view.Cast<object>().Count();
        CountText.Text = shown == _rows.Count ? $"{_rows.Count} 条" : $"{shown} / {_rows.Count}";
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _view.Refresh();
        UpdateCount();
    }

    private void ChkOnlyOwned_Changed(object sender, RoutedEventArgs e)
    {
        _onlyOwned = ChkOnlyOwned.IsChecked == true;
        _view.Refresh();
        UpdateCount();
        HintText.Text = _onlyOwned ? "已过滤：只显示当前用户已持有的条目" : "";
    }

    /// <summary>
    /// 接管列头排序：默认比较器按 Unicode 码点排中文，等于乱序；
    /// 名称走拼音序，数值列按数值比较。
    /// </summary>
    private void Grid_Sorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;

        string member = string.IsNullOrEmpty(e.Column.SortMemberPath)
            ? e.Column.Header?.ToString() ?? nameof(PickRow.Id)
            : e.Column.SortMemberPath;

        var dir = e.Column.SortDirection == ListSortDirection.Ascending
            ? ListSortDirection.Descending
            : ListSortDirection.Ascending;

        foreach (var c in Grid.Columns) c.SortDirection = null;
        e.Column.SortDirection = dir;

        _view.CustomSort = new PickRowComparer(member, dir);
    }

    internal async Task RefreshCatalogAsync()
    {
        if (AppServices.Session.IsLoggedIn)
        {
            var items = await AppServices.Catalog.GetAsync(AppServices.Session.Api, _spec.DataType);
            if (!_rows.Select(r => r.Item).SequenceEqual(items))
            {
                await LoadAsync();
                return;
            }
        }
        RefreshOwned();
    }

    private async void BtnRefresh_Click(object sender, RoutedEventArgs e)
    {
        if (!AppServices.Session.IsLoggedIn) return;

        int defaultQty = (int)(QtyBox.Value ?? 1);
        _rows.Clear();
        try
        {
            HintText.Text = "正在从服务端刷新…";
            var items = await AppServices.Catalog.FetchAsync(AppServices.Session.Api, _spec.DataType);
            foreach (var it in items) _rows.Add(new PickRow(it, defaultQty, IsCharSpec));
            RefreshOwned();
            UpdateCount();
            HintText.Text = "";
        }
        catch (Exception ex)
        {
            HintText.Text = "刷新失败：" + ex.Message;
        }
    }

    // ───────────────────────────── 数量 ─────────────────────────────

    private void BtnFillQty_Click(object sender, RoutedEventArgs e)
    {
        int qty = (int)(QtyBox.Value ?? 1);
        if (qty < 1) qty = 1;

        var picked = Grid.SelectedItems.Cast<PickRow>().ToList();
        if (picked.Count == 0)
        {
            HintText.Text = "请先选中要填数量的行（或直接点每行的「数量」列单独改）";
            return;
        }

        foreach (var r in picked) r.Qty = qty;
        HintText.Text = $"已把 {picked.Count} 行的数量设为 {qty}";
    }

    private void BtnSelectAll_Click(object sender, RoutedEventArgs e)
    {
        // 只选当前筛选出来的行（全量 5000 行全选没有意义）
        var visible = _view.Cast<PickRow>().ToList();
        Grid.SelectedItems.Clear();
        foreach (var r in visible) Grid.SelectedItems.Add(r);

        HintText.Text = $"已选中当前列表 {visible.Count} 行";
    }

    // ───────────────────────────── 发送 ─────────────────────────────

    private async void BtnSend_Click(object sender, RoutedEventArgs e)
    {
        if (_sending) return;

        var picked = Grid.SelectedItems.Cast<PickRow>().ToList();
        if (picked.Count == 0)
        {
            HintText.Text = "请先在列表里选择至少一行";
            return;
        }

        if (AppServices.Session.CurrentUser is null)
        {
            HintText.Text = "请先在右上角选择目标用户";
            return;
        }

        _sending = true;
        BtnSend.IsEnabled = false;

        try
        {
            if (ChkMail.IsChecked == true) await SendByMailAsync(picked);
            else await SendDirectAsync(picked);
        }
        catch (Exception ex)
        {
            HintText.Text = "发送异常：" + ex.Message;
            AppServices.Log.Error("发送异常：" + ex.Message);
        }
        finally
        {
            _sending = false;
            BtnSend.IsEnabled = true;
            RefreshOwned();
        }
    }

    private async Task SendDirectAsync(List<PickRow> picked)
    {
        HintText.Text = $"正在发送 {picked.Count} 项…";

        int ok = 0, fail = 0;
        foreach (var row in picked)
        {
            string p2 = _spec.HasQuantity ? $"{row.Id} {row.EffectiveQty}" : row.Id.ToString();
            if (await AppServices.Session.RunAsync(_spec.SendCommand, p2: p2)) ok++; else fail++;
        }

        HintText.Text = fail == 0
            ? $"已发送 {ok} 项"
            : $"完成：成功 {ok} 项，失败 {fail} 项（详见日志）";
    }

    private async Task SendByMailAsync(List<PickRow> picked)
    {
        SaveMailDefaults();

        int days = (int)(NumMailDays.Value ?? 30);
        int sender = (int)(NumMailSender.Value ?? 99);

        var attachments = picked
            .Select(r => new MailAttachment(_spec.RewardType, r.Id, _spec.HasQuantity ? r.EffectiveQty : 1))
            .ToList();

        HintText.Text = $"正在发送邮件（{attachments.Count} 个附件）…";

        var res = await MailService.SendAsync(
            AppServices.Session, sender, TxtMailTitle.Text, TxtMailBody.Text, days, attachments);

        if (res.OkMails == 0 && res.FailMails == 0)
        {
            HintText.Text = "没有可发送的附件";
            return;
        }

        HintText.Text = res.FailMails == 0
            ? $"已发送 {res.OkMails} 封邮件，合计 {res.TotalAttachments} 个附件（在游戏邮箱领取后到账）"
            : $"完成：成功 {res.OkMails} 封，失败 {res.FailMails} 封（详见日志）";
    }
}
