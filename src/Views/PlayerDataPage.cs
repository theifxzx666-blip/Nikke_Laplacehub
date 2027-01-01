using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Laplacehub.Core;
using Laplacehub.Data;
using Laplacehub.Services;

namespace Laplacehub.Views;

/// <summary>
/// 玩家数据管理：直接改本地存档（db.json），对标参考 GM 的那一页。
/// 三块：账号资料与等级 / 主线进度 / 玩家资源。写之前自动备份，写完可让客户端重登。
/// </summary>
public sealed class PlayerDataPage : UserControl
{
    readonly AppConfig _cfg = ConfigStore.Load() ?? new AppConfig();

    readonly ComboBox _users = new() { Width = 240, MinHeight = 36, VerticalContentAlignment = VerticalAlignment.Center };
    readonly TextBox _nickname = NumBox(240);
    readonly TextBox _userLevel = NumBox(120);
    readonly TextBox _userExp = NumBox(160);
    readonly TextBox _synchro = NumBox(120);
    readonly TextBox _chapter = NumBox(90);
    readonly TextBox _stage = NumBox(90);
    readonly CheckBox _relogin = new() { Content = "保存后让客户端重登", FontSize = UiMetrics.F12, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _currentStage = new() { FontSize = UiMetrics.F12, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _savePath = new() { FontSize = UiMetrics.F11, Opacity = 0.78, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock _state = new() { FontSize = UiMetrics.F12, Opacity = 0.75, VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel _currencyRows = new();
    readonly Dictionary<string, TextBox> _currencyInputs = new();

    // 单角色养成块
    readonly TextBox _charSearch = NumBox(200);
    readonly ComboBox _charList = new() { Width = 420, MinHeight = 36, VerticalContentAlignment = VerticalAlignment.Center };
    readonly TextBox _charLevel = NumBox(90);
    readonly TextBox _charUlt = NumBox(80);
    readonly TextBox _charSkill1 = NumBox(80);
    readonly TextBox _charSkill2 = NumBox(80);
    readonly ComboBox _charGrade = new() { MinHeight = 36, VerticalContentAlignment = VerticalAlignment.Center };
    readonly TextBox _charBond = NumBox(80);
    readonly TextBlock _charSummary = new() { FontSize = UiMetrics.F12, Opacity = 0.85, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock _charState = new() { FontSize = UiMetrics.F12, Opacity = 0.75, VerticalAlignment = VerticalAlignment.Center };
    List<CharacterSnapshot> _chars = new();
    NameDb? _names;
    CharacterSnapshot? _charSel;
    long _charCsn;
    bool _charLoading;

    PlayerSnapshot? _snap;
    bool _loading;

    public PlayerDataPage()
    {
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var stack = new StackPanel { Margin = (Thickness)Application.Current.FindResource("PagePadding") };

        // ── 标题 ──
        var head = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel();
        titles.Children.Add(new ContentControl { Content = "玩家数据", Height = 66, Tag = FindResource("Lap12"), Style = (Style)Application.Current.FindResource("LapHero") });
        titles.Children.Add(new TextBlock
        {
            Text = "保存前自动备份存档。修改后请重新登录游戏。",
            FontSize = UiMetrics.F12, Opacity = 0.86, Margin = new Thickness(0, 5, 0, 0), TextWrapping = TextWrapping.Wrap
        });
        head.Children.Add(titles);

        var actions = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(new TextBlock { Text = "目标账号", FontSize = UiMetrics.F12, Opacity = 0.86, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        _users.DisplayMemberPath = "Display";
        _users.SelectionChanged += (_, _) => { if (!_loading) Load(_selectedId); };
        actions.Children.Add(_users);
        var reload = SmallButton("重新读取", false);
        reload.Click += (_, _) => Load(_selectedId);
        reload.Margin = new Thickness(8, 0, 0, 0);
        actions.Children.Add(reload);
        var openDir = SmallButton("打开存档目录", false);
        openDir.Click += (_, _) => OpenFolder(System.IO.Path.GetDirectoryName(_cfg.DbPath));
        openDir.Margin = new Thickness(6, 0, 0, 0);
        actions.Children.Add(openDir);
        Grid.SetColumn(actions, 1);
        head.Children.Add(actions);
        stack.Children.Add(head);

        // ── 块 1：账号资料与等级 ──
        var card1 = Card();
        var p1 = (StackPanel)card1.Child;
        p1.Children.Add(SectionTitle("账号资料与等级"));
        var g1 = new Grid { Margin = new Thickness(0, 10, 0, 6) };
        for (var i = 0; i < 4; i++) g1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Field(g1, 0, "游戏昵称", _nickname);
        Field(g1, 1, "指挥官等级", _userLevel);
        Field(g1, 2, "指挥官经验", _userExp);
        Field(g1, 3, "同步器等级", _synchro);
        p1.Children.Add(g1);

        var row1 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        var save1 = SmallButton("保存资料 / 等级", true);
        save1.Click += async (_, _) => await SaveProfileAsync();
        row1.Children.Add(save1);
        _relogin.IsChecked = true;
        _relogin.Margin = new Thickness(12, 0, 0, 0);
        row1.Children.Add(_relogin);
        _state.Margin = new Thickness(12, 0, 0, 0);
        row1.Children.Add(_state);
        p1.Children.Add(row1);
        stack.Children.Add(card1);

        // ── 块 2：单角色养成 ──
        var cardChar = Card();
        var pChar = (StackPanel)cardChar.Child;
        pChar.Children.Add(SectionTitle("单角色养成"));
        pChar.Children.Add(new TextBlock
        {
            Text = "选一个角色单独改等级 / 技能 / 核心突破 / 好感，不影响其它角色（服务端只有全角色指令，这里直接改存档并由服务端重载）。写入前自动备份。",
            FontSize = UiMetrics.F11, Opacity = 0.78, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap
        });

        var charPick = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        charPick.Children.Add(new TextBlock { Text = "搜索", FontSize = UiMetrics.F12, Opacity = 0.86, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        _charSearch.ToolTip = "按角色名（中/英）、Tid、NameCode 或 Csn 过滤";
        _charSearch.TextChanged += (_, _) => { if (!_charLoading) RebuildCharList(_charCsn); };
        charPick.Children.Add(_charSearch);
        charPick.Children.Add(new TextBlock { Text = "角色", FontSize = UiMetrics.F12, Opacity = 0.86, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0) });
        _charList.DisplayMemberPath = "Display";
        _charList.SelectionChanged += (_, _) => { if (!_charLoading) ShowSelectedCharacter(); };
        charPick.Children.Add(_charList);
        var charRefresh = SmallButton("刷新角色", false);
        charRefresh.Margin = new Thickness(8, 0, 0, 0);
        charRefresh.Click += (_, _) =>
        {
            _names = null;   // 名称字典也重读，便于排查
            if (_snap is not null) LoadCharacters();
        };
        charPick.Children.Add(charRefresh);
        pChar.Children.Add(charPick);

        _charSummary.Margin = new Thickness(0, 8, 0, 0);
        _charSummary.Text = "尚未选择角色";
        pChar.Children.Add(_charSummary);

        var g2 = new Grid { Margin = new Thickness(0, 10, 0, 6) };
        for (var i = 0; i < 6; i++) g2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g2.ColumnDefinitions[4].Width = new GridLength(1.4, GridUnitType.Star);   // 「突破 10（Grade 11）」比数字框长
        Field(g2, 0, "等级（1–999）", _charLevel);
        Field(g2, 1, "爆裂技能（1–10）", _charUlt);
        Field(g2, 2, "技能 1（1–10）", _charSkill1);
        Field(g2, 3, "技能 2（1–10）", _charSkill2);
        var gradePanel = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        gradePanel.Children.Add(new TextBlock { Text = "核心突破（联动 Tid / Grade）", FontSize = UiMetrics.F11, Opacity = 0.8, Margin = new Thickness(0, 0, 0, 4) });
        _charGrade.HorizontalAlignment = HorizontalAlignment.Stretch;
        _charGrade.SelectionChanged += (_, _) => { if (!_charLoading) UpdateBondHint(); };
        gradePanel.Children.Add(_charGrade);
        Grid.SetColumn(gradePanel, 4);
        g2.Children.Add(gradePanel);
        Field(g2, 5, "好感等级（上限随突破）", _charBond);
        pChar.Children.Add(g2);

        var charRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        var saveChar = SmallButton("保存该角色", true);
        saveChar.Click += async (_, _) => await SaveCharacterAsync();
        charRow.Children.Add(saveChar);
        var fillMax = SmallButton("填入拉满值", false);
        fillMax.Margin = new Thickness(8, 0, 0, 0);
        fillMax.ToolTip = "只填输入框，不写盘；确认后再点「保存该角色」";
        fillMax.Click += (_, _) => FillCharacterMax();
        charRow.Children.Add(fillMax);
        _charState.Margin = new Thickness(12, 0, 0, 0);
        charRow.Children.Add(_charState);
        pChar.Children.Add(charRow);
        stack.Children.Add(cardChar);

        // ── 块 2：主线进度 ──
        var card2 = Card();
        var p2 = (StackPanel)card2.Child;
        p2.Children.Add(SectionTitle("主线进度"));
        var row2 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        row2.Children.Add(new TextBlock { Text = "已通关至", FontSize = UiMetrics.F12, Opacity = 0.86, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        _currentStage.Text = "—";
        row2.Children.Add(_currentStage);
        row2.Children.Add(new TextBlock { Text = "目标章节", FontSize = UiMetrics.F12, Opacity = 0.86, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24, 0, 8, 0) });
        row2.Children.Add(_chapter);
        row2.Children.Add(new TextBlock { Text = "关卡", FontSize = UiMetrics.F12, Opacity = 0.86, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) });
        row2.Children.Add(_stage);
        var push = SmallButton("推进进度", true);
        push.Margin = new Thickness(12, 0, 0, 0);
        push.Click += async (_, _) => await PushStageAsync();
        row2.Children.Add(push);
        p2.Children.Add(row2);
        p2.Children.Add(new TextBlock
        {
            Text = "只能往前推：目标必须大于当前进度，改小了不写盘（避免误操作把主线退回去）。",
            FontSize = UiMetrics.F11, Opacity = 0.78, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap
        });
        stack.Children.Add(card2);

        // ── 块 3：玩家资源 ──
        var card3 = Card();
        var p3 = (StackPanel)card3.Child;
        var resHead = new Grid();
        resHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        resHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        resHead.Children.Add(SectionTitle("玩家资源"));
        var applyRes = SmallButton("应用资源目标值", true);
        applyRes.Click += async (_, _) => await SaveCurrencyAsync();
        Grid.SetColumn(applyRes, 1);
        resHead.Children.Add(applyRes);
        p3.Children.Add(resHead);

        var table = new Grid { Margin = new Thickness(0, 10, 0, 4) };
        for (var i = 0; i < 4; i++)
            table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(i switch { 0 => 180, 1 => 200, _ => 160 }) });
        foreach (var (text, col) in new[] { ("资源", 0), ("服务端字段", 1), ("当前数量", 2), ("目标数量（可编辑）", 3) })
        {
            var tb = new TextBlock { Text = text, FontSize = UiMetrics.F11_5, Opacity = 0.78, FontWeight = FontWeights.SemiBold };
            Grid.SetColumn(tb, col);
            table.Children.Add(tb);
        }
        p3.Children.Add(table);
        p3.Children.Add(_currencyRows);
        stack.Children.Add(card3);

        // ── 块 4：音乐与地图遗失物 ──
        var card4 = Card();
        var p4 = (StackPanel)card4.Child;
        var mHead = new Grid();
        mHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        mHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        mHead.Children.Add(SectionTitle("音乐与地图遗失物"));
        var mTools = new StackPanel { Orientation = Orientation.Horizontal };
        var mInfo = SmallButton("说明", false);
        mInfo.Click += (_, _) => AppServices.Dialog.Info(Window.GetWindow(this), "开放全部音乐 · 说明",
            "会把服务端音乐目录里的全部 BGM（按客户端曲目表）写进存档的音乐列表，客户端重登后点唱机里全部可听。\n\n" +
            "注意：只解锁音乐列表，不会把地图上的遗失物标成已拾取——地图收集进度不受影响。\n\n" +
            "写入前会自动备份存档；写完后按需自动重登客户端。");
        mTools.Children.Add(mInfo);
        var mOpen = SmallButton("开放全部音乐", true);
        mOpen.Click += async (_, _) => await UnlockMusicAsync();
        mTools.Children.Add(mOpen);
        Grid.SetColumn(mTools, 1);
        mHead.Children.Add(mTools);
        p4.Children.Add(mHead);
        p4.Children.Add(new TextBlock
        {
            Text = "只动音乐列表（WallpaperJukeboxList），不动地图遗失物；写完需要客户端重登才生效。",
            FontSize = UiMetrics.F11,
            Opacity = 0.78,
            Margin = new Thickness(0, 8, 0, 0),
            TextWrapping = TextWrapping.Wrap
        });
        stack.Children.Add(card4);
        // ── 底部：存档路径 ──
        var foot = new Border
        {
            Margin = new Thickness(0, 12, 0, 0), Padding = new Thickness(14, 10, 14, 10),
            CornerRadius = new CornerRadius(UiMetrics.R8),
            BorderThickness = new Thickness(1)
        };
        // 资源引用而不是取一次值：切主题后边框/底色自己跟着变
        foot.SetResourceReference(Border.BackgroundProperty, "GlassStrong");
        foot.SetResourceReference(Border.BorderBrushProperty, "GlassBorder");
        var footGrid = new Grid();
        footGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _savePath.Text = _cfg.DbPath ?? "(未配置存档路径)";
        footGrid.Children.Add(_savePath);
        var copy = SmallButton("复制路径", false);
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(_cfg.DbPath ?? ""); AppServices.Log.Info("存档路径已复制"); }
            catch (Exception ex) { AppServices.Log.Warn("复制失败：" + ex.Message, "GM-1009", "clipboard failed"); }
        };
        Grid.SetColumn(copy, 1);
        footGrid.Children.Add(copy);
        foot.Child = footGrid;
        stack.Children.Add(foot);

        scroll.Content = stack;
        Content = scroll;

        Loaded += (_, _) => ReloadUsers();

    }

    // ───────────────────────── 数据 ─────────────────────────

    ulong _selectedId;

    internal void RefreshPlayer() => ReloadUsers();

    void ReloadUsers()
    {
        var prev = _selectedId;
        var list = PlayerSave.ListUsers(_cfg);
        if (list.Count == 0)
        {
            _state.Text = "存档里没有账号";
            return;
        }

        if (prev == 0)
        {
            var session = AppServices.Session.CurrentUser?.Id ?? 0;
            prev = list.Any(x => x.Id == session) ? session : list[0].Id;
        }

        _loading = true;
        _users.Items.Clear();
        foreach (var (id, nick) in list)
            _users.Items.Add(new UserItem { Id = id, Display = string.IsNullOrWhiteSpace(nick) ? id.ToString() : $"{nick} · {id}" });
        var match = _users.Items.Cast<UserItem>().FirstOrDefault(x => x.Id == prev);
        _users.SelectedItem = match ?? _users.Items[0];
        _loading = false;

        Load(prev);
    }

    sealed class UserItem
    {
        public ulong Id { get; init; }
        public string Display { get; init; } = "";
    }

    void Load(ulong userId)
    {
        if (_selectedId != userId) _charCsn = 0;
        _selectedId = userId;
        var snap = PlayerSave.Read(_cfg, userId, out var error);
        if (snap is null)
        {
            _state.Text = error;
            AppServices.Log.Warn("玩家数据读取失败：" + error, "GM-1001", "player snapshot read failed");
            return;
        }

        _snap = snap;
        _nickname.Text = snap.Nickname;
        _userLevel.Text = snap.UserLevel.ToString();
        _userExp.Text = snap.UserExp.ToString();
        _synchro.Text = snap.SynchroLevel.ToString();
        var (c, s) = PlayerSnapshot.Decode(snap.LastNormalStageCleared);
        _currentStage.Text = $"{c} 章 {s} 关（存档 {snap.LastNormalStageCleared}）";
        _chapter.Text = c.ToString();
        _stage.Text = s.ToString();

        BuildCurrencyRows(snap);
        LoadCharacters();
        _state.Text = $"已读取 · {DateTime.Now:HH:mm:ss}";
    }

    // ───────────────────────── 单角色养成 ─────────────────────────

    sealed class CharacterItem
    {
        public CharacterSnapshot Snapshot { get; init; } = null!;
        public string Display { get; init; } = "";
    }

    sealed class GradeItem
    {
        public int GradeCoreId { get; init; }
        public string Display { get; init; } = "";
        public override string ToString() => Display;
    }

    static string GradeShort(int grade) => grade switch
    {
        >= 1 and <= 11 => (grade - 1).ToString(),
        >= 101 and <= 103 => (grade - 101).ToString(),
        _ => grade.ToString()
    };

    string CharName(CharacterSnapshot c)
    {
        var (zh, en) = _names?.CharacterByTid(c.Tid) ?? ("", "");
        if (!string.IsNullOrWhiteSpace(zh)) return zh;
        if (!string.IsNullOrWhiteSpace(en)) return en;
        return $"Tid {c.Tid}";
    }

    void LoadCharacters()
    {
        if (_snap is null) return;
        try { _names ??= NameDb.Load(); }
        catch (Exception ex)
        {
            AppServices.Log.Warn("名称字典载入失败：" + ex.Message);
            _names = null;
        }

        _chars = PlayerSave.ReadCharacters(_cfg, _snap.Id, out _);
        RebuildCharList(_charCsn);
    }

    void RebuildCharList(long preferCsn)
    {
        _charLoading = true;
        var q = _charSearch.Text.Trim();
        _charList.Items.Clear();
        CharacterItem? select = null;
        foreach (var c in _chars)
        {
            var name = CharName(c);
            var display = $"{c.Rarity} {name} · Lv{c.Level} · 技能 {c.Skill1Lvl}/{c.Skill2Lvl}/{c.UltimateLevel} · 突破 {GradeShort(c.Grade)} · 好感 {c.BondLv?.ToString() ?? "-"}";
            var match = q.Length == 0
                        || name.Contains(q, StringComparison.OrdinalIgnoreCase)
                        || display.Contains(q, StringComparison.OrdinalIgnoreCase)
                        || c.Tid.ToString().Contains(q, StringComparison.Ordinal)
                        || c.Csn.ToString().Contains(q, StringComparison.Ordinal)
                        || c.NameCode.ToString().Contains(q, StringComparison.Ordinal);
            if (!match) continue;

            var item = new CharacterItem { Snapshot = c, Display = display };
            _charList.Items.Add(item);
            if (c.Csn == preferCsn) select = item;
        }

        if (select is null && _charList.Items.Count > 0) select = (CharacterItem)_charList.Items[0];
        _charList.SelectedItem = select;
        _charLoading = false;

        if (select is null)
        {
            _charSel = null;
            _charSummary.Text = _chars.Count == 0 ? "存档里没有角色" : $"没有匹配「{q}」的角色";
            ClearCharacterInputs();
            return;
        }
        ShowSelectedCharacter();
    }

    void ClearCharacterInputs()
    {
        _charLoading = true;
        _charGrade.Items.Clear();
        _charLoading = false;
        _charLevel.Text = "";
        _charUlt.Text = "";
        _charSkill1.Text = "";
        _charSkill2.Text = "";
        _charBond.Text = "";
    }

    int SelectedGrade(CharacterSnapshot c) => _charGrade.SelectedItem is GradeItem g ? g.GradeCoreId : c.Grade;

    void UpdateBondHint()
    {
        if (_charSel is null) return;
        var cap = CharacterProgression.BondCap(_charSel, SelectedGrade(_charSel));
        _charBond.ToolTip = $"好感上限 {cap}（当前突破档；满 3 星 SSR 为 30，朝圣者 / 超规格为 40）";
    }

    void ShowSelectedCharacter()
    {
        if (_charList.SelectedItem is not CharacterItem item) return;
        var c = item.Snapshot;
        _charSel = c;
        _charCsn = c.Csn;

        var profile = CharacterBook.ProfileForTid(c.Tid) ?? CharacterBook.ProfileForNameCode(c.NameCode);
        _charSummary.Text = $"{c.Rarity} {CharName(c)} · Tid {c.Tid} · NameCode {c.NameCode} · Csn {c.Csn}"
                            + (profile is null ? "（未在 155 角色表登记，突破不可改）" : $"（可选突破档 {profile.Variants.Count} 个）");

        _charLoading = true;
        _charLevel.Text = c.Level.ToString();
        _charUlt.Text = c.UltimateLevel.ToString();
        _charSkill1.Text = c.Skill1Lvl.ToString();
        _charSkill2.Text = c.Skill2Lvl.ToString();
        _charGrade.Items.Clear();
        if (profile is not null && profile.Variants.Count > 0)
        {
            GradeItem? pick = null;
            foreach (var v in profile.Variants)
            {
                var gi = new GradeItem { GradeCoreId = v.GradeCoreId, Display = CharacterBook.VariantLabel(v, profile.Variants.Count) };
                _charGrade.Items.Add(gi);
                if (v.GradeCoreId == c.Grade) pick = gi;
            }
            _charGrade.SelectedItem = pick ?? _charGrade.Items[0];
            _charGrade.IsEnabled = profile.Variants.Count > 1;
        }
        else
        {
            _charGrade.Items.Add(new GradeItem { GradeCoreId = c.Grade, Display = $"Grade {c.Grade}（不可选）" });
            _charGrade.SelectedIndex = 0;
            _charGrade.IsEnabled = false;
        }
        _charLoading = false;
        UpdateBondHint();
        _charBond.Text = (c.BondLv ?? 0).ToString();
        _charState.Text = "";
    }

    void FillCharacterMax()
    {
        if (_charSel is null) return;
        _charLevel.Text = CharacterProgression.MaxLevel.ToString();
        _charUlt.Text = CharacterProgression.MaxSkill.ToString();
        _charSkill1.Text = CharacterProgression.MaxSkill.ToString();
        _charSkill2.Text = CharacterProgression.MaxSkill.ToString();
        if (_charGrade.Items.Count > 0) _charGrade.SelectedIndex = _charGrade.Items.Count - 1;
        var cap = CharacterProgression.BondCap(_charSel, SelectedGrade(_charSel));
        _charBond.Text = cap.ToString();
        UpdateBondHint();
        _charState.Text = "已填入该角色上限值（尚未写盘）";
    }

    async Task SaveCharacterAsync()
    {
        if (_snap is null || _charSel is null) return;
        var cur = _charSel;
        if (!int.TryParse(_charLevel.Text.Trim(), out var level) ||
            !int.TryParse(_charUlt.Text.Trim(), out var ult) ||
            !int.TryParse(_charSkill1.Text.Trim(), out var s1) ||
            !int.TryParse(_charSkill2.Text.Trim(), out var s2) ||
            !int.TryParse(_charBond.Text.Trim(), out var bond))
        {
            _charState.Text = "等级 / 技能 / 好感都要填整数";
            AppServices.Log.Warn(_charState.Text, "GM-1003", "invalid input");
            return;
        }

        var (okRule, err, edit) = CharacterProgression.Resolve(cur, level, ult, s1, s2, SelectedGrade(cur), bond);
        if (!okRule || edit is null)
        {
            _charState.Text = err;
            AppServices.Log.Warn(err, "GM-1003", "invalid input");
            return;
        }
        if (edit.SameAs(cur))
        {
            _charState.Text = "没有改动";
            return;
        }

        var (ok, msg) = PlayerSave.UpdateCharacter(_cfg, _snap.Id, cur.Csn, edit);
        if (!ok)
        {
            _charState.Text = msg;
            AppServices.Log.Error(msg, "GM-1002", "character save write failed");
            OpLog.Add("修改角色养成", false, msg);
            return;
        }

        // 服务端把内存里的旧用户整份写回 db.json，必须 reload-db 让它读新文件（顺序在重登之前）
        string reloadNote;
        if (AppServices.Session.IsLoggedIn)
        {
            try
            {
                var reloaded = await AppServices.Session.RunAsync("reload-db", needsUser: false);
                reloadNote = reloaded ? "，服务端已重载" : "，但 reload-db 失败（重启服务端后生效）";
            }
            catch (Exception ex)
            {
                reloadNote = "，reload-db 异常：" + ex.Message;
            }
        }
        else
        {
            reloadNote = "（未连接 GM：服务端未重载，请重连 GM 后再保存一次或重启服务端）";
        }

        var name = CharName(cur);
        var message = $"已写入 {name}：Lv{edit.Level} · 技能 {edit.Skill1Lvl}/{edit.Skill2Lvl}/{edit.UltimateLevel} · 突破 Grade {edit.Grade} · 好感 {edit.BondLv?.ToString() ?? "-"}（备份 {msg}{reloadNote}）";
        await FinishAsync(true, message, "修改角色养成");
        _charState.Text = message;
    }

    void BuildCurrencyRows(PlayerSnapshot snap)
    {
        _currencyRows.Children.Clear();
        _currencyInputs.Clear();

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });

        var row = 0;
        foreach (var key in PlayerSave.EditableCurrency)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var current = snap.Currency.TryGetValue(key, out var v) ? v : 0;

            var name = new TextBlock { Text = CurrencyLabel(key), FontSize = UiMetrics.F12_5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 0, 3) };
            var field = new TextBlock { Text = key, FontFamily = new FontFamily("Consolas"), FontSize = UiMetrics.F11_5, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center };
            var cur = new TextBlock { Text = current.ToString(), FontSize = UiMetrics.F12_5, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.9 };
            var box = NumBox(140);
            box.Text = current.ToString();
            box.Margin = new Thickness(0, 2, 0, 2);

            Grid.SetRow(name, row); Grid.SetRow(field, row); Grid.SetRow(cur, row); Grid.SetRow(box, row);
            Grid.SetColumn(field, 1); Grid.SetColumn(cur, 2); Grid.SetColumn(box, 3);
            grid.Children.Add(name); grid.Children.Add(field); grid.Children.Add(cur); grid.Children.Add(box);

            _currencyInputs[key] = box;
            row++;
        }

        _currencyRows.Children.Add(grid);
    }

    static string CurrencyLabel(string key) => key switch
    {
        "ContentStamina" => "内容体力",
        "CharCustomizeTicket" => "普通招募券",
        "SilverMileageTicket" => "银票",
        "GoldMileageTicket" => "金票",
        "CharacterExp" => "战斗数据",
        "CharacterExp2" => "角色经验核心",
        "Gold" => "信用点",
        "FreeCash" => "免费宝石",
        "ChargeCash" => "付费宝石",
        "DissolutionPoint" => "解散点",
        "CharPremiumTicket" => "高级招募券",
        "SimulationRoomPoint" => "模拟室点数",
        _ => key
    };

    // ───────────────────────── 写盘 ─────────────────────────

    async Task SaveProfileAsync()
    {
        if (_snap is null) return;
        if (!int.TryParse(_userLevel.Text.Trim(), out var level) || level is < 1 or > 9999)
        {
            Fail("指挥官等级要在 1~9999 之间", "GM-1003");
            return;
        }
        if (!long.TryParse(_userExp.Text.Trim(), out var exp) || exp < 0)
        {
            Fail("指挥官经验不能为负", "GM-1003");
            return;
        }
        if (!int.TryParse(_synchro.Text.Trim(), out var syn) || syn is < 1 or > 9999)
        {
            Fail("同步器等级要在 1~9999 之间", "GM-1003");
            return;
        }

        var nick = _nickname.Text.Trim();
        if (nick.Length is 0 or > 32)
        {
            Fail("昵称长度要在 1~32 之间", "GM-1003");
            return;
        }

        var id = _snap.Id;
        var (ok, msg) = PlayerSave.Update(_cfg, id, u =>
        {
            u["Nickname"] = nick;
            var point = u["userPointData"] as System.Text.Json.Nodes.JsonObject ?? new System.Text.Json.Nodes.JsonObject();
            point["UserLevel"] = level;
            point["ExperiencePoint"] = exp;
            u["userPointData"] = point;
            u["SynchroDeviceLevel"] = syn;
        });

        await FinishAsync(ok, ok ? $"资料已写入（备份 {msg}）" : msg, "保存玩家资料");
    }

    async Task PushStageAsync()
    {
        if (_snap is null) return;
        if (!int.TryParse(_chapter.Text.Trim(), out var ch) || !int.TryParse(_stage.Text.Trim(), out var st) || ch < 1 || st < 1)
        {
            Fail("章节 / 关卡要填正整数", "GM-1003");
            return;
        }

        var value = PlayerSnapshot.Encode(ch, st);
        if (value <= _snap.LastNormalStageCleared)
        {
            Fail($"目标 {ch} 章 {st} 关不大于当前 {_snap.StageText}，不做倒退", "GM-1004");
            return;
        }

        var id = _snap.Id;
        var (ok, msg) = PlayerSave.Update(_cfg, id, u => u["LastNormalStageCleared"] = value);
        await FinishAsync(ok, ok ? $"主线推进到 {ch} 章 {st} 关（备份 {msg}）" : msg, "推进主线进度");
    }

    async Task SaveCurrencyAsync()
    {
        if (_snap is null) return;

        var targets = new Dictionary<string, long>();
        foreach (var (key, box) in _currencyInputs)
        {
            if (!long.TryParse(box.Text.Trim(), out var v) || v < 0)
            {
                Fail($"{CurrencyLabel(key)} 要填 0 或正整数", "GM-1003");
                return;
            }
            if (v != (_snap.Currency.TryGetValue(key, out var cur) ? cur : 0))
                targets[key] = v;
        }

        if (targets.Count == 0)
        {
            _state.Text = "没有改动";
            return;
        }

        var id = _snap.Id;
        var (ok, msg) = PlayerSave.Update(_cfg, id, u =>
        {
            var cur = u["Currency"] as System.Text.Json.Nodes.JsonObject ?? new System.Text.Json.Nodes.JsonObject();
            foreach (var (k, v) in targets) cur[k] = v;
            u["Currency"] = cur;
        });

        await FinishAsync(ok, ok ? $"已改 {targets.Count} 项资源（备份 {msg}）" : msg, "修改玩家资源");
    }

    async Task FinishAsync(bool ok, string message, string action)
    {
        if (ok)
        {
            AppServices.Log.Success(message, "player save updated");
            OpLog.Add(action, true, message);
            _state.Text = message;
        }
        else
        {
            AppServices.Log.Error(message, "GM-1002", "player save write failed");
            OpLog.Add(action, false, message);
            _state.Text = message;
        }

        Load(_selectedId);

        if (!ok || _relogin.IsChecked != true) return;
        if (!AppServices.Session.IsLoggedIn || AppServices.Session.CurrentUser is null)
        {
            AppServices.Log.Info("未连接 GM，跳过自动重登；客户端下次登录会读到新存档");
            return;
        }

        try
        {
            await AppServices.Session.ForceReconnectAsync(10, "alert");
            AppServices.Log.Success("已让客户端重登，新存档生效");
        }
        catch (Exception ex)
        {
            AppServices.Log.Warn("重登指令失败：" + ex.Message, "GM-1010", "force relogin failed");
        }
    }

    async Task UnlockMusicAsync()
    {
        if (_snap is null) return;

        var id = _snap.Id;
        var (ok, msg) = PlayerSave.UnlockAllMusic(_cfg, id);
        await FinishAsync(ok, msg, "开放全部音乐");
    }
    void Fail(string message, string code)
    {
        _state.Text = message;
        AppServices.Log.Warn(message, code, "invalid input");
    }

    // ───────────────────────── 小部件 ─────────────────────────

    static TextBox NumBox(double width) => new()
    {
        Width = width,
        MinHeight = 36,
        Padding = new Thickness(8, 3, 8, 3),
        FontSize = UiMetrics.F12_5,
        VerticalContentAlignment = VerticalAlignment.Center
    };

    static void Field(Grid grid, int column, string label, TextBox box)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        panel.Children.Add(new TextBlock { Text = label, FontSize = UiMetrics.F11, Opacity = 0.8, Margin = new Thickness(0, 0, 0, 4) });
        box.HorizontalAlignment = HorizontalAlignment.Stretch;
        box.Width = double.NaN;
        panel.Children.Add(box);
        Grid.SetColumn(panel, column);
        grid.Children.Add(panel);
    }

    Border Card()
    {
        var border = new Border
        {
            CornerRadius = new CornerRadius(UiMetrics.R10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16, 12, 16, 14),
            Margin = new Thickness(0, 0, 0, 12),
            Child = new StackPanel()
        };
        border.SetResourceReference(Border.BackgroundProperty, "GlassPanel");
        border.SetResourceReference(Border.BorderBrushProperty, "GlassBorder");
        return border;
    }

    static TextBlock SectionTitle(string text) => new()
    {
        Text = text,
        FontSize = UiMetrics.F13_5,
        FontWeight = FontWeights.SemiBold,
        Opacity = 0.92
    };

    /// <summary>
    /// 小按钮。原来用裸 <see cref="Button"/> + 手写 Foreground/BorderBrush，
    /// 取的是刷子对象快照：深色下文字仍是黑的（浅色主题建的对象），而且 WPF-UI 的
    /// 模板本来就会重设内容前景，手写值等于白写。改走 WPF-UI 的 Secondary，
    /// 颜色由主题模板负责，前景随主题自动变。
    /// </summary>
    Wpf.Ui.Controls.Button SmallButton(string text, bool primary)
    {
        var b = new Wpf.Ui.Controls.Button
        {
            Content = text,
            Height = 30,
            Padding = new Thickness(14, 0, 14, 0),
            FontSize = UiMetrics.F12,
            FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal,
            Appearance = Wpf.Ui.Controls.ControlAppearance.Secondary
        };
        // 主按钮钉品牌蓝（WPF-UI 的 Primary 取系统强调色，本机可能是黑砖）
        if (primary) UiKit.ApplyAccent(b);
        return b;
    }

    static void OpenFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            AppServices.Log.Warn($"目录不存在：{path ?? "(未配置)"}", "GM-1008", "folder not found");
            return;
        }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{path}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            AppServices.Log.Error("打开目录失败：" + ex.Message, "GM-1009", "failed to open folder");
        }
    }
}
