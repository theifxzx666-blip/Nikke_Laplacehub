using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Laplacehub.Core;
using Laplacehub.Data;
using Laplacehub.Services;

namespace Laplacehub.Views;

public sealed class GachaPage : UserControl
{
    sealed class Row(GachaDto dto)
    {
        public GachaDto Dto { get; } = dto;
        public int Id => Dto.Id;
        public bool Forced { get; set; } = dto.Forced;
        public string Name { get; init; } = "";
        public string Ups { get; init; } = "";
        public string TypeLabel { get; init; } = "";
        public bool Open => Forced || Dto.InWindow;
        public string State => Forced ? "已强制"
            : Dto.EventId == 0 && Dto.InWindow ? "常驻开放"
            : Dto.InWindow ? "私服开放"
            : string.IsNullOrWhiteSpace(Dto.OpenTime) || string.IsNullOrWhiteSpace(Dto.CloseTime) ? "未配置"
            : "未开放";

        public string TimeText => string.IsNullOrWhiteSpace(Dto.OpenTime) || string.IsNullOrWhiteSpace(Dto.CloseTime)
            ? "未配置"
            : $"私服 · {Dto.OpenTime} ~ {Dto.CloseTime}";
    }

    readonly List<Row> _all = [];
    readonly StackPanel _table = new();
    readonly TextBlock _hint = new() { FontSize = UiMetrics.F11_5, Opacity = 0.8, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBox _search = new()
    {
        Width = 220,
        MinHeight = 36,
        Padding = new Thickness(8, 3, 8, 3),
        FontSize = UiMetrics.F12,
        VerticalContentAlignment = VerticalAlignment.Center
    };
    readonly CheckBox _onlyOpen = new() { Content = "私服已开", FontSize = UiMetrics.F12, VerticalAlignment = VerticalAlignment.Center };
    readonly Button _sickBtn = new()
    {
        Height = 30,
        Padding = new Thickness(12, 0, 12, 0),
        FontSize = UiMetrics.F12,
        Margin = new Thickness(8, 0, 0, 0)
    };
    Wpf.Ui.Controls.Button _btnRefresh = null!, _btnSave = null!;

    string _sortKey = "schedule";
    bool _sortDesc;
    bool _batch;
    Row? _anchor;
    bool _sickOn;
    bool _loaded;

    public GachaPage()
    {
        var root = new Grid { Margin = (Thickness)Application.Current.FindResource("PagePadding") };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // ── 标题 + 刷新/保存 ──
        var head = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel();
        titles.Children.Add(new ContentControl { Content = "卡池配置", Tag = FindResource("Lap20"), Height = 72,
            Style = (Style)FindResource("LapHero"), Margin = new Thickness(0, 0, 12, 0) });
        head.Children.Add(titles);

        var actions = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _btnRefresh = new Wpf.Ui.Controls.Button { Content = "刷新", Height = 32, Padding = new Thickness(14, 0, 14, 0) };
        _btnRefresh.Click += async (_, _) => await RefreshAsync();
        _btnSave = new Wpf.Ui.Controls.Button
        {
            Content = "保存",
            Height = 32,
            Padding = new Thickness(14, 0, 14, 0),
            Margin = new Thickness(8, 0, 0, 0)
        };
        _btnSave.Click += async (_, _) => await SaveAsync();
        var batch = new Wpf.Ui.Controls.Button { Content = "批量", Height = 32, Margin = new Thickness(0,0,6,0),
            ToolTip = "批量模式下单击切换，Shift 连选，Ctrl+A 全选筛选结果，保存后生效" };
        batch.Click += (_, _) =>
        {
            _batch = !_batch;
            _anchor = null;
            batch.Content = _batch ? "退出批量" : "批量";
            Render();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (!_batch || _search.IsKeyboardFocusWithin || e.Key != System.Windows.Input.Key.A ||
                !System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Control)) return;
            e.Handled = true;
            SetVisible(true);
        };
        var align = new Wpf.Ui.Controls.Button { Content = "按官服勾选", Margin = new Thickness(0,0,8,0),
            ToolTip = "仅调整已收录排期的卡池，保存并重启游戏后生效" };
        align.Click += (_, _) =>
        {
            var now = DateTimeOffset.UtcNow;
            if (!_all.Any(x => OfficialSchedule.Pool(x.Id)?.Live(now) == true))
            {
                AppServices.Dialog.Info(Window.GetWindow(this), "卡池配置", "没有可匹配的当期卡池，已保留现有勾选。");
                return;
            }
            foreach (var row in _all)
                if (OfficialSchedule.Pool(row.Id) is { } period) row.Forced = period.Live(now);
            _sortKey = "schedule";
            if (!_batch) batch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            _search.Clear();
            _onlyOpen.IsChecked = false;
            Render();
            _hint.Text = "已匹配官服排期，请核对后保存。";
        };
        actions.Children.Add(align);
        actions.Children.Add(batch);
        actions.Children.Add(_btnRefresh);
        actions.Children.Add(_btnSave);
        Grid.SetColumn(actions, 1);
        head.Children.Add(actions);
        root.Children.Add(head);

        // ── 工具条：检索 / 仅看开启 / 抽卡模式 / 统计 ──
        var tools = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        tools.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        tools.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        tools.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        tools.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _search.ToolTip = "按卡池名称 / UP 角色名 / ID 检索";
        _search.Margin = new Thickness(0, 0, 8, 0);
        _search.TextChanged += (_, _) => Render();
        tools.Children.Add(_search);

        _onlyOpen.Margin = new Thickness(0, 0, 0, 0);
        _onlyOpen.VerticalAlignment = VerticalAlignment.Center;
        _onlyOpen.Checked += (_, _) => Render();
        _onlyOpen.Unchecked += (_, _) => Render();
        Grid.SetColumn(_onlyOpen, 1);
        tools.Children.Add(_onlyOpen);

        _sickBtn.Click += (_, _) => ToggleSickPull();
        Grid.SetColumn(_sickBtn, 2);
        tools.Children.Add(_sickBtn);

        Grid.SetColumn(_hint, 3);
        var hintHost = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        hintHost.Children.Add(_hint);
        Grid.SetColumn(hintHost, 3);
        tools.Children.Add(hintHost);

        root.Children.Add(tools);
        Grid.SetRow(tools, 1);

        // ── 表 ──
        var border = new Border
        {
            CornerRadius = new CornerRadius(UiMetrics.R10),
            Padding = new Thickness(14, 10, 14, 10),
            BorderThickness = new Thickness(1)
        };
        // 资源引用，不取对象快照：切主题后底色与描边自己跟着变
        border.SetResourceReference(Border.BackgroundProperty, "GlassStrong");
        border.SetResourceReference(Border.BorderBrushProperty, "GlassBorder");
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = _table
        };
        border.Child = scroll;
        Grid.SetRow(border, 2);
        root.Children.Add(border);

        Content = root;
        OfficialSchedule.Watch(this, Render);

        // 自动登录是异步的：先打开页面、后登录成功也要能自动补一次加载
        AppServices.Session.Changed += () => Dispatcher.BeginInvoke(async () =>
        {
            RefreshSickState();
            if (AppServices.Session.IsLoggedIn && _all.Count == 0) await RefreshAsync();
        });

        Loaded += async (_, _) =>
        {
            RefreshSickState();
            if (_loaded) return;
            _loaded = true;
            await RefreshAsync();
        };
    }

    // ───────────────────────── 数据 ─────────────────────────

    internal async Task RefreshIfCleanAsync()
    {
        if (_all.Any(r => r.Forced != r.Dto.Forced))
        {
            AppServices.Log.Warn("卡池有未保存的选择，已保留编辑内容。");
            return;
        }
        if (_btnRefresh.IsEnabled) await RefreshAsync();
    }

    async Task RefreshAsync()
    {
        if (!AppServices.Session.IsLoggedIn || AppServices.Session.Api is null)
        {
            _hint.Text = "登录 GM 后可调整私服卡池。";
            return;
        }

        _btnRefresh.IsEnabled = false;
        try
        {
            _hint.Text = "正在读取卡池…";
            var list = await AppServices.Session.Api.GetGachaAsync();

            _all.Clear();
            foreach (var dto in list.OrderBy(x => x.Id))
                _all.Add(new Row(dto)
                {
                    Name = BuildName(dto),
                    Ups = BuildUps(dto),
                    TypeLabel = GachaCatalog.TypeLabel(GachaCatalog.Of(dto.Id)?.Type ?? "")
                });

            Render();
            _hint.Text = $"共 {_all.Count} 个卡池 · 已强制 {_all.Count(r => r.Forced)} 个";
        }
        catch (Exception ex)
        {
            _hint.Text = "读取失败：" + ex.Message;
            AppServices.Log.Error("卡池读取失败：" + ex.Message, "GACHA-1001", "gacha list failed");
        }
        finally
        {
            _btnRefresh.IsEnabled = true;
        }
    }

    /// <summary>服务端常给 "GachaType 1" 这种占位名，替换成「类型 #id」；真有名字（事件名）就照用。</summary>
    static string BuildName(GachaDto dto)
    {
        if (OfficialSchedule.Pool(dto.Id) is { } period)
            return period.Pools.Length > 1 ? $"{period.Title} · {Array.IndexOf(period.Pools, dto.Id) + 1}" : period.Title;
        var given = (dto.Name ?? "").Trim();
        var placeholder = given.Length == 0 || Regex.IsMatch(given, @"^GachaType\s*\d+$", RegexOptions.IgnoreCase);
        var type = GachaCatalog.TypeLabel(GachaCatalog.Of(dto.Id)?.Type ?? "");

        if (dto.EventId > 0 && EventResources.Label(dto.EventId) is { } label && label != "")
            return label + " · " + type;
        if (!placeholder) return given;
        return $"{type} #{dto.Id}";
    }

    internal static string BuildUps(GachaDto dto)
    {
        var tids = GachaCatalog.PickupTids(dto.Id);
        var live = (dto.PickupNames ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList();
        if (live.Count > 0 && (GachaCatalog.Of(dto.Id)?.EventId != dto.EventId || live.Count >= tids.Length))
            return string.Join(" / ", live);
        if (tids.Length == 0) return "—";

        var names = tids
            .Select(tid => AppServices.Names.CharacterByTid(tid).Zh)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct()
            .ToList();

        return names.Count == 0 ? "—" : string.Join(" / ", names);
    }

    IEnumerable<Row> VisibleRows()
    {
        var q = _search.Text.Trim();
        var onlyOpen = _onlyOpen.IsChecked == true;

        return _all.Where(r =>
            (!onlyOpen || r.Open) &&
            (q.Length == 0 ||
             r.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
             r.Dto.EventId.ToString().Contains(q) ||
             r.Ups.Contains(q, StringComparison.OrdinalIgnoreCase) ||
             r.TypeLabel.Contains(q, StringComparison.OrdinalIgnoreCase) ||
             r.Id.ToString().Contains(q, StringComparison.Ordinal)));

    }

    void SetVisible(bool value)
    {
        foreach (var r in VisibleRows().ToArray()) r.Forced = value;
        _anchor = null;
        Render();
    }

    void Render()
    {
        var now = DateTimeOffset.UtcNow;
        var rows = VisibleRows();
        rows = _sortKey switch
        {
            "schedule" => rows.OrderBy(r => OfficialSchedule.Rank(OfficialSchedule.Pool(r.Id), now)),
            "forced" => _sortDesc ? rows.OrderByDescending(r => r.Forced).ThenBy(r => r.Id) : rows.OrderBy(r => r.Forced).ThenBy(r => r.Id),
            "type" => _sortDesc ? rows.OrderByDescending(r => r.TypeLabel) : rows.OrderBy(r => r.TypeLabel),
            "name" => _sortDesc ? rows.OrderByDescending(r => r.Name, StringComparer.CurrentCulture) : rows.OrderBy(r => r.Name, StringComparer.CurrentCulture),
            "ups" => _sortDesc ? rows.OrderByDescending(r => r.Ups, StringComparer.CurrentCulture) : rows.OrderBy(r => r.Ups, StringComparer.CurrentCulture),
            "event" => _sortDesc ? rows.OrderByDescending(r => r.Dto.EventId).ThenBy(r => r.Id) : rows.OrderBy(r => r.Dto.EventId).ThenBy(r => r.Id),
            "time" => _sortDesc ? rows.OrderByDescending(r => r.Dto.OpenTime) : rows.OrderBy(r => r.Dto.OpenTime),
            "state" => _sortDesc ? rows.OrderByDescending(r => r.State) : rows.OrderBy(r => r.State),
            _ => _sortDesc ? rows.OrderByDescending(r => r.Id) : rows.OrderBy(r => r.Id)
        };

        _table.Children.Clear();
        _table.Children.Add(Header());

        var visible = rows.ToList();
        foreach (var row in visible)
        {
            var grid = RowGrid();
            if (_batch)
            {
                var check = new CheckBox
                {
                    IsChecked = row.Forced,
                    MinWidth = 26, Padding = new Thickness(0),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                check.Checked += (_, _) => { row.Forced = true; Render(); };
                check.Unchecked += (_, _) => { row.Forced = false; Render(); };
                AddCell(grid, check, 0);
            }
            AddCell(grid, Text(row.Id.ToString(), 12, 0.9), 1);
            AddCell(grid, Text(row.Name, 12, 1, wrap: true), 2);
            AddCell(grid, Text(row.Ups, 11.5, 0.85, wrap: true), 3);
            AddCell(grid, Text(row.TypeLabel, 11, 0.7), 4);
            AddCell(grid, Text(OfficialSchedule.Pool(row.Id) is { } period ? $"官服 · {period.Status(now)}\n{period.Range}" : row.TimeText, 11, 0.85, wrap: true), 5);
            AddCell(grid, Text(row.Dto.EventId == 0 ? "—" : row.Dto.EventId.ToString(), 11, 0.6), 6);

            var state = Text(row.State, 11.5, 1);
            state.Foreground = new SolidColorBrush(row.State switch
            {
                "已强制" => Color.FromRgb(226, 184, 86),
                "常驻开放" => Color.FromRgb(96, 165, 250),
                "时间窗内" => Color.FromRgb(76, 200, 120),
                "未配置" => Color.FromRgb(214, 84, 84),
                _ => Color.FromRgb(138, 143, 152)
            });
            AddCell(grid, state, 7);

            if (_batch)
            {
                grid.Background = Brushes.Transparent;
                grid.PreviewMouseLeftButtonDown += (_, e) =>
                {
                    e.Handled = true;
                    var target = !row.Forced;
                    var end = visible.IndexOf(row);
                    var start = _anchor is not null && System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Shift)
                        ? visible.IndexOf(_anchor) : end;
                    if (start < 0) start = end;
                    for (var i = Math.Min(start, end); i <= Math.Max(start, end); i++) visible[i].Forced = target;
                    _anchor = row;
                    Render();
                };
            }
            _table.Children.Add(grid);
            var rowLine = new Border { Height = 1, Opacity = 0.35 };
            rowLine.SetResourceReference(Border.BackgroundProperty, "GlassBorder");
            _table.Children.Add(rowLine);
        }

        if (!rows.Any())
            _table.Children.Add(new TextBlock
            {
                Text = "没有匹配的卡池",
                FontSize = UiMetrics.F12,
                Opacity = 0.78,
                Margin = new Thickness(4, 12, 0, 0)
            });

        _hint.Text = $"显示 {rows.Count()} / {_all.Count} · 已强制 {_all.Count(r => r.Forced)}";
    }

    StackPanel Header()
    {
        var grid = RowGrid();
        var labels = new[] { "强制", "ID", "卡池名称", "UP 角色", "类型", "开放时间", "活动", "私服状态" };
        var keys = new[] { "forced", "id", "name", "ups", "type", "time", "event", "state" };

        for (var i = 0; i < labels.Length; i++)
        {
            if (i == 0 && !_batch) continue;
            if (_batch && i == 0)
            {
                var visible = VisibleRows().ToList();
                var all = new CheckBox { MinWidth = 26, Padding = new Thickness(0), IsChecked = visible.Count > 0 && visible.All(r => r.Forced),
                    ToolTip = "全选 / 取消当前筛选结果", HorizontalAlignment = HorizontalAlignment.Center };
                all.Click += (_, _) => SetVisible(all.IsChecked == true);
                AddCell(grid, all, i);
                continue;
            }
            var key = keys[i];
            var text = labels[i] + (_sortKey == key ? (_sortDesc ? " ▼" : " ▲") : "");
            var btn = new Button
            {
                Content = new TextBlock { Text = text, FontSize = UiMetrics.F11, Opacity = 0.8 },
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Left,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            btn.Click += (_, _) =>
            {
                if (_sortKey == key) _sortDesc = !_sortDesc;
                else { _sortKey = key; _sortDesc = false; }
                Render();
            };
            AddCell(grid, btn, i);
        }

        var wrapper = new StackPanel();
        wrapper.Children.Add(grid);
        var sep = new Border { Height = 1, Opacity = 0.78, Margin = new Thickness(0, 4, 0, 4) };
        sep.SetResourceReference(Border.BackgroundProperty, "GlassBorder");
        wrapper.Children.Add(sep);
        return wrapper;
    }

    Grid RowGrid()
    {
        var grid = new Grid { Margin = new Thickness(0, 5, 0, 5) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_batch ? 56 : 0) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.2, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.6, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(98) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.0, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(74) });
        return grid;
    }

    static TextBlock Text(string text, double size, double opacity, bool wrap = false) => new()
    {
        Text = text,
        FontSize = size,
        Opacity = opacity,
        VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis
    };

    static void AddCell(Grid grid, UIElement element, int column)
    {
        var border = new Border { Child = element, Margin = new Thickness(0, 0, 8, 0) };
        Grid.SetColumn(border, column);
        grid.Children.Add(border);
    }

    // ───────────────────────── 保存 / 抽卡模式 ─────────────────────────

    async Task SaveAsync()
    {
        if (!AppServices.Session.IsLoggedIn || AppServices.Session.Api is null)
        {
            AppServices.Dialog.Info(Window.GetWindow(this), "卡池配置", "请先登录 GM。");
            return;
        }

        _btnSave.IsEnabled = false;
        try
        {
            var ids = _all.Where(r => r.Forced).Select(r => r.Id).Distinct().ToList();
            var (ok, err) = await AppServices.Session.Api.SaveGachaAsync(ids);
            if (!ok)
            {
                AppServices.Dialog.Error(Window.GetWindow(this), "卡池配置", "保存失败：" + err);
                AppServices.Log.Error("卡池保存失败：" + err, "GACHA-1002", "gacha save failed");
                return;
            }

            AppServices.Log.Success($"卡池已保存：强制 {ids.Count} 个");
            OpLog.Add("保存卡池", true, $"强制 {ids.Count} 个");
            AppServices.Dialog.Info(Window.GetWindow(this), "卡池配置", "已保存，重启客户端生效。");
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            AppServices.Dialog.Error(Window.GetWindow(this), "卡池配置", "保存失败：" + ex.Message);
        }
        finally
        {
            _btnSave.IsEnabled = true;
        }
    }

    void RefreshSickState()
    {
        var user = AppServices.Session.CurrentUser;
        if (user is null)
        {
            _sickBtn.Content = "抽卡模式：需登录";
            _sickBtn.IsEnabled = false;
            return;
        }

        var cfg = ConfigStore.Load() ?? new AppConfig();
        var on = PlayerSave.ReadSickPull(cfg, user.Id);
        if (on is null)
        {
            _sickBtn.Content = "抽卡模式：读不到存档";
            _sickBtn.IsEnabled = false;
            return;
        }

        _sickOn = on.Value;
        _sickBtn.IsEnabled = true;
        UpdateSickVisual();
    }

    void UpdateSickVisual()
    {
        _sickBtn.Content = _sickOn ? "抽卡模式：开（sick-pull）" : "抽卡模式：关（sick-pull）";
        _sickBtn.Background = _sickOn
            ? new SolidColorBrush(Color.FromRgb(0, 120, 212))
            : Brushes.Transparent;
        _sickBtn.Foreground = _sickOn ? Brushes.White : new SolidColorBrush(Color.FromRgb(206, 210, 218));
        _sickBtn.BorderBrush = _sickOn ? Brushes.Transparent : new SolidColorBrush(Color.FromRgb(58, 62, 70));
        _sickBtn.BorderThickness = new Thickness(1);
        _sickBtn.ToolTip = "sick-pull：写存档里的 sickpulls 开关。开启后抽卡按服务端规则走；写完需客户端重登。";
    }

    void ToggleSickPull()
    {
        var user = AppServices.Session.CurrentUser;
        if (user is null) return;

        var cfg = ConfigStore.Load() ?? new AppConfig();
        var target = !_sickOn;
        var (ok, msg) = PlayerSave.SetSickPull(cfg, user.Id, target);
        if (!ok)
        {
            AppServices.Dialog.Error(Window.GetWindow(this), "抽卡模式", msg);
            AppServices.Log.Error("抽卡模式切换失败：" + msg, "GACHA-1003", "sickpull toggle failed");
            return;
        }

        _sickOn = target;
        UpdateSickVisual();
        AppServices.Log.Success(msg);
        OpLog.Add("切换抽卡模式", true, target ? "开" : "关");
        AppServices.Dialog.Info(Window.GetWindow(this), "抽卡模式", msg + "\n\n需要客户端重登后生效。");
    }
}
