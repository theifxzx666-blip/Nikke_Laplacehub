using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Laplacehub.Core;
using Laplacehub.Data;

namespace Laplacehub.Views;

/// <summary>装备列表的一行（展示用，原始数据在 <see cref="Raw"/>）。</summary>
public sealed class GearItemRow
{
    public GearItemRow(GearRow raw, string owner)
    {
        Raw = raw;
        Owner = string.IsNullOrWhiteSpace(owner) ? "（仓库）" : owner;
        Slot = GearCatalog.SlotOf(raw.ItemType);
        Tier = GearCatalog.TierOf(raw.ItemType);
        Cls = GearCatalog.ClassOf(raw.ItemType);
        Opt1 = GearCatalog.Describe(raw.Opt1);
        Opt2 = GearCatalog.Describe(raw.Opt2);
        Opt3 = GearCatalog.Describe(raw.Opt3);
    }

    public GearRow Raw { get; }
    public string Owner { get; }
    public string Slot { get; }
    public string Tier { get; }
    public string Cls { get; }
    public int Level => Raw.Level;
    public string Opt1 { get; }
    public string Opt2 { get; }
    public string Opt3 { get; }

    public string Haystack => $"{Owner} {Slot} {Tier} {Cls} {Opt1} {Opt2} {Opt3} {Raw.Isn}";

    /// <summary>复制到剪贴板的一行文本。</summary>
    public string ToLine() => $"{Owner}\t{Slot}\t{Tier}\t{Cls}\tLv.{Level}\t{Opt1}\t{Opt2}\t{Opt3}";
}

public partial class GearsView : UserControl
{
    private const string AllClasses = "全部职业";

    private readonly ObservableCollection<GearItemRow> _rows = [];
    private ICollectionView? _view;
    private List<GearRow> _raw = [];
    private Dictionary<long, int> _csnToTid = [];
    private bool _classReady;
    private bool _batchMode;
    private bool _bulkSelecting;
    private GearItemRow? _anchorRow;      // Shift 范围选择的起点

    public GearsView()
    {
        InitializeComponent();
        Grid.ItemsSource = _rows;
        _view = CollectionViewSource.GetDefaultView(_rows);
        _view.Filter = Filter;

        // 持有人为「（仓库）」的条目没有意义 → 默认过滤掉；需要时取消勾选即可看到
        ChkOnlyEquipped.IsChecked = true;

        AppServices.Session.Changed += OnSessionChanged;
        AppServices.Archive.Located += OnDbLocated;
        Loaded += async (_, _) => await ReloadAsync();
        Unloaded += (_, _) =>
        {
            AppServices.Session.Changed -= OnSessionChanged;
            AppServices.Archive.Located -= OnDbLocated;
        };
    }

    /// <summary>后台补扫或手动指定找到 db.json 后刷新列表（事件可能来自后台线程）。</summary>
    private void OnDbLocated()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(async () => await ReloadAsync()); return; }
        _ = ReloadAsync();
    }

    /// <summary>手动指定 db.json：自动探测找不到时的兜底入口。</summary>
    private void BtnLocateDb_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择服务端目录里的 db.json",
            Filter = "db.json|db.json|所有文件|*.*",
            CheckFileExists = true
        };

        if (!string.IsNullOrWhiteSpace(AppServices.Settings.DbPath))
        {
            try { dlg.InitialDirectory = Path.GetDirectoryName(AppServices.Settings.DbPath); }
            catch { /* 旧路径失效就忽略 */ }
        }

        if (dlg.ShowDialog() != true) return;

        var cfg = ConfigStore.Load() ?? new AppConfig();
        if (ArchiveDbResolver.SelectionWarning(cfg, dlg.FileName) is { } warning &&
            !AppServices.Dialog.Confirm(Window.GetWindow(this), "存档路径", warning, yes: "仍要使用", no: "取消", danger: true))
            return;

        if (!AppServices.Archive.Locate(dlg.FileName))
        {
            SubText.Text = "定位失败：选中的不是 EpinelPS 的 db.json";
            return;
        }

        AppServices.Settings.DbPath = AppServices.Archive.DbPath!;
        AppServices.SaveSettings();
        // 列表刷新由 Archive.Located 事件接手，这里不重复读一次
    }

    private void OnSessionChanged()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(async () => await ReloadAsync()); return; }
        _ = ReloadAsync();
    }

    private bool Filter(object obj)
    {
        if (obj is not GearItemRow r) return false;
        return Passes(r,
                      ChkOnlyEquipped.IsChecked == true,
                      ClassFilter?.SelectedItem as string ?? AllClasses,
                      SearchBox?.Text);
    }

    /// <summary>
    /// 一行是否该显示。抽成静态方法：不依赖控件实例，自检可以直接覆盖。
    /// <paramref name="hideStorage"/> 为 true 时丢掉持有人为「（仓库）」的未穿戴装备。
    /// </summary>
    internal static bool Passes(GearItemRow r, bool hideStorage, string cls, string? query)
    {
        if (hideStorage && !r.Raw.IsEquipped) return false;
        if (cls != AllClasses && r.Cls != cls) return false;

        string q = query?.Trim() ?? "";
        return q.Length == 0 || r.Haystack.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>职业下拉的固定排序：全职业 → 火力 → 防御 → 辅助 → 其余。</summary>
    private static int ClassRank(string c) => c switch
    {
        AllClasses => 0,
        "火力" => 1,
        "防御" => 2,
        "辅助" => 3,
        _ => 9
    };

    /// <summary>按当前数据重建职业下拉（保留用户已选的职业）。</summary>
    private void RefreshClassFilter()
    {
        if (ClassFilter is null) return;

        string keep = ClassFilter.SelectedItem as string ?? AllClasses;

        var list = new List<string> { AllClasses };
        list.AddRange(_rows
            .Select(r => r.Cls)
            .Where(c => !string.IsNullOrWhiteSpace(c) && c != "-")
            .Distinct()
            .OrderBy(ClassRank)
            .ThenBy(c => c));

        _classReady = false;
        ClassFilter.ItemsSource = list;
        ClassFilter.SelectedItem = list.Contains(keep) ? keep : AllClasses;
        _classReady = true;
    }

    private void ClassFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_classReady) return;

        // 被筛掉的行必须退出选中集，否则「编辑」会连带改到看不见的装备
        _bulkSelecting = true;
        Grid.SelectedItems.Clear();
        _bulkSelecting = false;
        if (ChkAll is not null) ChkAll.IsChecked = false;

        _view?.Refresh();
        UpdateCountText();

        string cls = ClassFilter.SelectedItem as string ?? AllClasses;
        HintText.Text = cls == AllClasses
            ? ""
            : $"已筛选「{cls}」{_view?.Cast<GearItemRow>().Count() ?? 0} 件 · 点「全选」再编辑即可整职业批量";
    }

    private void UpdateCountText()
    {
        if (CountText is null) return;

        int total = _rows.Count;
        if (total == 0) { CountText.Text = ""; return; }

        int equipped = _rows.Count(r => r.Raw.IsEquipped);
        int storage = total - equipped;
        bool hidden = ChkOnlyEquipped.IsChecked == true;
        int shown = _view?.Cast<object>().Count() ?? total;
        int selected = Grid?.SelectedItems.Count ?? 0;

        string tail = hidden ? $" · 仓库 {storage} 件已隐藏" : $" · 已穿戴 {equipped}";
        if (selected > 0) tail += $" · 已选 {selected}";

        CountText.Text = (shown == total ? $"{total} 件" : $"{shown} / {total} 件") + tail;
    }

    private async Task ReloadAsync()
    {
        var user = AppServices.Session.CurrentUser;
        string? dbPath = AppServices.Archive.DbPath;

        if (user is null || dbPath is null)
        {
            SubText.Text = user is null ? "请先选择目标用户" : "未找到 db.json，无法读取装备";
            // 路径没定位到时，直接把「指定 db.json」摆到眼前
            LocateBar.Visibility = user is not null && dbPath is null ? Visibility.Visible : Visibility.Collapsed;
            _rows.Clear();
            CountText.Text = "";
            return;
        }

        LocateBar.Visibility = Visibility.Collapsed;
        SubText.Text = "双击行编辑词条；Ctrl / Shift 多选，右键有编辑菜单；仓库（未穿戴）默认隐藏";

        try
        {
            _csnToTid = GearStore.ReadCharacterTids(dbPath, user.Id);
            _raw = GearStore.ReadGears(dbPath, user.Id, out string? err);

            if (err is not null && _raw.Count == 0)
            {
                SubText.Text = err;
                _rows.Clear();
                return;
            }

            _rows.Clear();
            foreach (var g in _raw)
            {
                string owner = "";
                if (g.IsEquipped && _csnToTid.TryGetValue(g.Csn, out int tid))
                    owner = AppServices.Names.CharacterByTid(tid).Zh;

                _rows.Add(new GearItemRow(g, owner));
            }

            RefreshClassFilter();
            _view?.Refresh();
            UpdateCountText();
            await Task.CompletedTask;
        }
        catch (Exception ex)
        {
            SubText.Text = "读取失败：" + ex.Message;
            AppServices.Log.Error("读取装备失败：" + ex.Message);
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        // 搜索会改变可见集，隐掉的行若还留在选中集里，编辑会连带改到看不见的装备
        _bulkSelecting = true;
        Grid.SelectedItems.Clear();
        _bulkSelecting = false;
        if (ChkAll is not null) ChkAll.IsChecked = false;

        _view?.Refresh();
        UpdateCountText();
    }

    private void ChkOnlyEquipped_Changed(object sender, RoutedEventArgs e)
    {
        _bulkSelecting = true;
        Grid.SelectedItems.Clear();
        _bulkSelecting = false;
        if (ChkAll is not null) ChkAll.IsChecked = false;

        _view?.Refresh();
        UpdateCountText();

        if (HintText is null || _rows.Count == 0) return;
        HintText.Text = ChkOnlyEquipped.IsChecked == true
            ? "已隐藏持有人为「（仓库）」的未穿戴装备"
            : $"已显示全部 {_rows.Count} 件（含仓库装备）";
    }

    private async void BtnReload_Click(object sender, RoutedEventArgs e) => await ReloadAsync();

    // ───────────────────────────── 选择 ─────────────────────────────

    private List<GearRow> PickedRows()
        => Grid.SelectedItems.OfType<GearItemRow>().Select(r => r.Raw).ToList();

    private void BtnSelectAll_Click(object sender, RoutedEventArgs e) => SelectAllVisible();

    private void SelectAllVisible()
    {
        var visible = _view?.Cast<GearItemRow>().ToList() ?? _rows.ToList();

        _bulkSelecting = true;
        Grid.SelectedItems.Clear();
        foreach (var r in visible) Grid.SelectedItems.Add(r);
        _bulkSelecting = false;

        string cls = ClassFilter?.SelectedItem as string ?? AllClasses;
        string scope = cls == AllClasses ? "当前列表" : $"「{cls}」";
        if (ChkAll is not null) ChkAll.IsChecked = true;
        HintText.Text = $"已选中{scope} {visible.Count} 件 · 双击或「编辑词条」可批量修改";
        UpdateCountText();
    }

    // ───────────────────────────── 批量模式 ─────────────────────────────

    /// <summary>
    /// 批量模式：展开勾选列，行的选中状态直接就是勾选状态
    /// （勾选框绑定 DataGridRow.IsSelected，所以 Shift 范围选择 / Ctrl 点选天然同步）。
    /// </summary>
    private void BtnBatch_Click(object sender, RoutedEventArgs e)
    {
        _batchMode = !_batchMode;

        _bulkSelecting = true;
        Grid.SelectedItems.Clear();
        _bulkSelecting = false;
        _anchorRow = null;

        CheckColumn.Width = new DataGridLength(_batchMode ? 48 : 0);
        if (ChkAll is not null) ChkAll.IsChecked = false;
        BtnBatch.Content = _batchMode ? "退出批量" : "批量";

        HintText.Text = _batchMode
            ? "批量模式：单击行切换勾选，Shift+左键选一段，Ctrl+左键逐个加减，Ctrl+A / 表头方框全选"
            : "";
        UpdateCountText();
    }

    /// <summary>表头方框：全选 / 取消全选当前筛选结果。</summary>
    private void ChkAll_Click(object sender, RoutedEventArgs e) => SetSelectAll(ChkAll.IsChecked == true);

    /// <summary>
    /// 点勾选列的表头 = 全选 / 取消。
    /// 必须挂在 DataGrid 的隧道事件上：DataGridColumnHeader 会先把按下事件吃掉，
    /// 表头里那个小复选框自己收不到点击（实测点不中）。
    /// </summary>
    private void Grid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_batchMode) return;

        var header = FindAncestor<DataGridColumnHeader>(e.OriginalSource as DependencyObject);
        if (header is null || header.Column != CheckColumn) return;

        e.Handled = true;
        SetSelectAll(ChkAll.IsChecked != true);
    }

    private void SetSelectAll(bool on)
    {
        if (ChkAll is not null) ChkAll.IsChecked = on;

        var visible = _view?.Cast<GearItemRow>().ToList() ?? [];
        _bulkSelecting = true;
        Grid.SelectedItems.Clear();
        if (on) foreach (var r in visible) Grid.SelectedItems.Add(r);
        _bulkSelecting = false;
        _anchorRow = on ? visible.FirstOrDefault() : null;

        HintText.Text = on ? $"已全选当前列表 {visible.Count} 件" : "已取消全选";
        UpdateCountText();
    }

    /// <summary>点勾选框：只切换这一行，不让 DataGrid 把点击当成新的选择起点。</summary>
    private void CellCheck_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not CheckBox cb) return;

        e.Handled = true;
        cb.IsChecked = cb.IsChecked != true;
        UpdateCountText();
    }

    /// <summary>
    /// 批量模式下点行 = 切换这一行的勾选（不按住修饰键时）。
    /// Shift 范围由自己做，不用 DataGrid 原生：行的选中是我们手动-toggle 的，
    /// DataGrid 内部的选择锚点没更新，原生 Shift 扩展会退化成只选最后一行。
    /// </summary>
    private void Row_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_batchMode || sender is not DataGridRow row || row.Item is not GearItemRow item) return;
        if (e.ClickCount > 1) return;                                          // 双击交给编辑

        var origin = e.OriginalSource as DependencyObject;
        if (FindAncestor<CheckBox>(origin) is not null) return;                // 复选框自己处理

        if (Keyboard.Modifiers == ModifierKeys.Shift && _anchorRow is not null)
        {
            e.Handled = true;
            SelectRange(_anchorRow, item);
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            _anchorRow = item;                                                 // Ctrl：交给 DataGrid 原生逐个加减
            return;
        }

        if (Keyboard.Modifiers != ModifierKeys.None) return;

        e.Handled = true;
        row.IsSelected = !row.IsSelected;
        Grid.CurrentItem = row.Item;
        _anchorRow = item;
        UpdateCountText();
    }

    /// <summary>把 from 到 to 之间（按当前可见顺序）的行都勾上，已勾选的不重复处理。</summary>
    private void SelectRange(GearItemRow from, GearItemRow to)
    {
        var visible = _view?.Cast<GearItemRow>().ToList() ?? [];
        int a = visible.IndexOf(from), b = visible.IndexOf(to);
        if (a < 0 || b < 0) return;
        if (a > b) (a, b) = (b, a);

        _bulkSelecting = true;
        for (int i = a; i <= b; i++)
            if (!Grid.SelectedItems.Contains(visible[i])) Grid.SelectedItems.Add(visible[i]);
        _bulkSelecting = false;

        HintText.Text = $"已勾选第 {a + 1}~{b + 1} 行（共 {Grid.SelectedItems.Count} 件）";
        UpdateCountText();
    }

    private static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d is not null)
        {
            if (d is T hit) return hit;
            d = d is ContentElement ce
                ? ContentOperations.GetParent(ce) ?? (ce as FrameworkContentElement)?.Parent
                : VisualTreeHelper.GetParent(d);
        }
        return null;
    }

    /// <summary>Ctrl+A 选当前筛选结果；Ctrl+点击 / Shift+点击 由 DataGrid 自身处理。</summary>
    private void Grid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            SelectAllVisible();
        }
    }

    private void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_bulkSelecting) return;      // 批量选中时抑制，避免上千次重复计算

        int n = Grid.SelectedItems.Count;
        // 单件或不选时保持原有操作结果提示，避免刚写完就被覆盖
        if (n >= 2) HintText.Text = $"已选中 {n} 件 · 双击或右键可批量编辑";
        UpdateCountText();
    }

    // ───────────────────────────── 行交互 ─────────────────────────────

    /// <summary>右键：点在未选中的行上时先切成单选，这样「右键这一行」的直觉成立。</summary>
    private void Row_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGridRow row) return;

        if (!row.IsSelected)
        {
            Grid.SelectedItems.Clear();
            row.IsSelected = true;
        }
        Grid.CurrentItem = row.Item;
    }

    private void Row_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGridRow row || row.Item is not GearItemRow item) return;
        e.Handled = true;

        // 双击的行已在多选集合里 → 按多选批量；否则只编辑这一行
        var picked = PickedRows();
        if (picked.Count == 0 || !picked.Any(r => r.Isn == item.Raw.Isn))
            picked = [item.Raw];

        EditTargets(picked);
    }

    private void RowMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu cm) return;

        int n = Grid.SelectedItems.Count;
        string suffix = n > 1 ? $"（{n} 件）" : "";

        var items = cm.Items.OfType<MenuItem>().ToList();
        if (items.Count >= 4)
        {
            items[0].Header = "编辑词条…" + suffix;
            items[1].Header = "批量设等级…" + suffix;
            items[2].Header = "复制词条文本" + suffix;
            items[3].Header = "清空三格词条…" + suffix;
        }
    }

    private void MenuEdit_Click(object sender, RoutedEventArgs e) => EditTargets(PickedRows());

    private void MenuBatchLevel_Click(object sender, RoutedEventArgs e) => _ = BatchLevelAsync(PickedRows());

    private void MenuCopy_Click(object sender, RoutedEventArgs e)
    {
        var picked = Grid.SelectedItems.OfType<GearItemRow>().ToList();
        if (picked.Count == 0) return;

        string text = "持有人\t部位\t阶级\t职业\t等级\t词条1\t词条2\t词条3\n"
                    + string.Join("\n", picked.Select(r => r.ToLine()));
        try
        {
            Clipboard.SetText(text);
            HintText.Text = $"已复制 {picked.Count} 行词条文本";
        }
        catch (Exception ex)
        {
            HintText.Text = "复制失败（剪贴板被占用）：" + ex.Message;
        }
    }

    private void MenuClearOptions_Click(object sender, RoutedEventArgs e) => _ = ClearOptionsAsync(PickedRows());

    // ───────────────────────────── 编辑 ─────────────────────────────

    private void BtnEdit_Click(object sender, RoutedEventArgs e) => EditTargets(PickedRows());

    private void EditTargets(List<GearRow> targets)
    {
        if (targets.Count == 0)
        {
            HintText.Text = "请先选中至少一件装备";
            return;
        }

        var dlg = new GearEditWindow(targets, this) { Owner = Window.GetWindow(this) };
        if (dlg.ShowDialog() == true)
        {
            HintText.Text = dlg.ResultText;
            _ = ReloadAsync();
        }
    }

    private async void BtnBatchLevel_Click(object sender, RoutedEventArgs e) => await BatchLevelAsync(PickedRows());

    private async Task BatchLevelAsync(List<GearRow> picked)
    {
        if (picked.Count == 0)
        {
            HintText.Text = "请先选中至少一件装备";
            return;
        }

        var dlg = new BatchLevelWindow(picked.Max(x => x.Level)) { Owner = Window.GetWindow(this) };
        if (dlg.ShowDialog() != true) return;

        // 只改等级，词条各自保留
        var edits = picked.Select(g => new GearEdit(g.Isn, dlg.Level, g.Opt1, g.Opt2, g.Opt3)).ToList();
        await ApplyAsync(edits);
        _ = ReloadAsync();
    }

    private async Task ClearOptionsAsync(List<GearRow> picked)
    {
        if (picked.Count == 0)
        {
            HintText.Text = "请先选中至少一件装备";
            return;
        }

        if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "清空词条", $"将清空 {picked.Count} 件装备的三格词条（等级不变），确定继续？", danger: true)) return;

        await ApplyAsync(GearEditPlanner.ClearOptions(picked));
        _ = ReloadAsync();
    }

    /// <summary>写盘 + 让服务端重载。任何一步失败都如实报出来。</summary>
    internal async Task ApplyAsync(IReadOnlyList<GearEdit> edits)
    {
        var user = AppServices.Session.CurrentUser;
        string? dbPath = AppServices.Archive.DbPath;
        if (user is null || dbPath is null) return;

        try
        {
            var (applied, backup, err) = GearStore.ApplyEdits(dbPath, user.Id, edits);

            if (err is not null)
            {
                HintText.Text = "写入失败：" + err;
                AppServices.Log.Error("装备写入失败：" + err);
                return;
            }

            AppServices.Log.Success($"已写入 {applied} 件装备{(backup is null ? "" : "，备份：" + Path.GetFileName(backup))}");

            bool ok = await AppServices.Session.RunAsync("reload-db", needsUser: false);
            HintText.Text = ok
                ? $"已写入 {applied} 件并重载成功"
                : $"已写入 {applied} 件，但 reload-db 失败（重启服务端后生效）";
        }
        catch (Exception ex)
        {
            HintText.Text = "写入异常：" + ex.Message;
            AppServices.Log.Error("装备写入异常：" + ex.Message);
        }
    }
}
