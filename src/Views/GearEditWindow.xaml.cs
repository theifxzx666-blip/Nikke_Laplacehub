using System.Windows;
using System.Windows.Controls;
using Laplacehub.Core;
using Laplacehub.Data;
using Laplacehub.Services;
using Wpf.Ui.Controls;

namespace Laplacehub.Views;

public partial class GearEditWindow : FluentWindow
{
    private readonly List<GearRow> _targets;
    private readonly GearsView _host;
    private readonly string[] _categoryNames;
    private bool _initializing;

    /// <summary>关闭后回传给调用方的结果文案。</summary>
    public string ResultText { get; private set; } = "";

    public GearEditWindow(List<GearRow> targets, GearsView host)
    {
        InitializeComponent();

        BackdropService.Apply(this);

        _targets = targets;
        _host = host;
        _initializing = true;

        _categoryNames = ["（空）", .. GearCatalog.Categories.Select(c => $"{c.Cn}  {c.En}")];
        Cat1.ItemsSource = _categoryNames;
        Cat2.ItemsSource = _categoryNames;
        Cat3.ItemsSource = _categoryNames;

        var first = targets[0];

        // 批量时「第一件的部位」没有意义（可能混合部位），改为显示范围摘要
        var classes = targets
            .Select(t => GearCatalog.ClassOf(t.ItemType))
            .Where(c => c != "-")
            .Distinct()
            .ToList();

        TargetText.Text = targets.Count > 1
            ? $"批量编辑 · {targets.Count} 件装备"
            : $"{GearCatalog.SlotOf(first.ItemType)} · {GearCatalog.TierOf(first.ItemType)} · {GearCatalog.ClassOf(first.ItemType)}";

        ScopeText.Text = targets.Count > 1
            ? (classes.Count == 1
                ? $"范围：全部为 {classes[0]} 职业，勾选的字段会覆盖每一件"
                : $"范围：含 {classes.Count} 种职业，勾选的字段会覆盖每一件")
            : "修改后写回 db.json，服务端会自动重载";

        LvBox.Value = first.Level;
        Bind(Cat1, Lv1, first.Opt1);
        Bind(Cat2, Lv2, first.Opt2);
        Bind(Cat3, Lv3, first.Opt3);

        // 单件：四项全开，按原值填好可直接改。
        // 批量：默认只勾词条。等级有独立的「批量设等级」入口，
        // 若这里默认勾上，批量改词条会顺手把每件装备的等级都改成一个值。
        ChkLv.IsChecked = targets.Count == 1;
        ChkO1.IsChecked = true;
        ChkO2.IsChecked = true;
        ChkO3.IsChecked = true;

        _initializing = false;

        UpdateEnabled();
        RefreshPreviews();
        UpdateStatus();
    }

    private void Bind(ComboBox cat, NumberBox lv, int optionId)
    {
        var (idx, level) = Parse(optionId);
        cat.SelectedIndex = idx;
        lv.Value = level;
    }

    /// <summary>optionId → (类别下拉索引, 等级)。0 表示空词条。</summary>
    private static (int CatIndex, int Level) Parse(int optionId)
    {
        if (optionId == 0) return (0, 1);

        var cats = GearCatalog.Categories;
        for (int i = 0; i < cats.Length; i++)
        {
            if (optionId >= cats[i].BaseId && optionId < cats[i].BaseId + cats[i].MaxLevel)
                return (i + 1, optionId - cats[i].BaseId + 1);
        }
        return (0, 1);
    }

    private static int Build(ComboBox cat, NumberBox lv)
    {
        int idx = cat.SelectedIndex - 1;
        if (idx < 0) return 0;

        var c = GearCatalog.Categories[idx];
        int level = (int)(lv.Value ?? 1);
        return c.IdAt(Math.Clamp(level, 1, c.MaxLevel));
    }

    private void RefreshPreviews()
    {
        Prev1.Text = GearCatalog.Describe(Build(Cat1, Lv1));
        Prev2.Text = GearCatalog.Describe(Build(Cat2, Lv2));
        Prev3.Text = GearCatalog.Describe(Build(Cat3, Lv3));
    }

    private void UpdateEnabled()
    {
        LvBox.IsEnabled = ChkLv.IsChecked == true;

        bool on1 = ChkO1.IsChecked == true;
        Cat1.IsEnabled = Lv1.IsEnabled = on1;

        bool on2 = ChkO2.IsChecked == true;
        Cat2.IsEnabled = Lv2.IsEnabled = on2;

        bool on3 = ChkO3.IsChecked == true;
        Cat3.IsEnabled = Lv3.IsEnabled = on3;

        // 未勾选的项淡化，避免误以为也会被写入
        Prev1.Opacity = on1 ? 0.5 : 0.22;
        Prev2.Opacity = on2 ? 0.5 : 0.22;
        Prev3.Opacity = on3 ? 0.5 : 0.22;
    }

    private void UpdateStatus()
    {
        var parts = new List<string>();
        if (ChkLv.IsChecked == true) parts.Add("等级");
        if (ChkO1.IsChecked == true) parts.Add("词条 1");
        if (ChkO2.IsChecked == true) parts.Add("词条 2");
        if (ChkO3.IsChecked == true) parts.Add("词条 3");

        if (parts.Count == 0)
        {
            Status.Text = "未勾选任何项目，写入不会有任何改动";
            return;
        }

        string scope = _targets.Count > 1 ? $"{_targets.Count} 件装备" : "这件装备";
        Status.Text = $"将修改 {scope} 的：{string.Join("、", parts)}";
    }

    private void Cat_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        RefreshPreviews();
    }

    private void Lv_Changed(object sender, NumberBoxValueChangedEventArgs args)
    {
        if (_initializing) return;
        RefreshPreviews();
    }

    private void Chk_Changed(object sender, RoutedEventArgs e)
    {
        UpdateEnabled();
        if (_initializing) return;
        UpdateStatus();
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    /// <summary>
    /// 一键把三个词条都拉到各自类别的最高阶（普通词条就是 15 阶）。
    /// 只动等级，不改类别；空着的格子跳过——空词条没有阶数可言。
    /// </summary>
    private void BtnMaxAll_Click(object sender, RoutedEventArgs e)
    {
        ChkO1.IsChecked = true;
        ChkO2.IsChecked = true;
        ChkO3.IsChecked = true;

        int filled = 0;
        var tops = new List<string>();

        foreach (var (cat, lv, slot) in new[] { (Cat1, Lv1, 1), (Cat2, Lv2, 2), (Cat3, Lv3, 3) })
        {
            int idx = cat.SelectedIndex - 1;
            if (idx < 0) continue;                      // （空）不动

            var c = GearCatalog.Categories[idx];
            lv.Value = c.MaxLevel;
            filled++;
            tops.Add($"词条{slot} {c.Cn} {c.Values[c.MaxLevel - 1]:0.##}%");
        }

        UpdateEnabled();
        RefreshPreviews();
        UpdateStatus();

        Status.Text = filled == 0
            ? "三格都是（空），先选一个属性再来拉满"
            : $"已把 {filled} 格拉到满阶：{string.Join(" · ", tops)}";
    }

    private async void BtnApply_Click(object sender, RoutedEventArgs e)
    {
        bool useLv = ChkLv.IsChecked == true;
        bool use1 = ChkO1.IsChecked == true;
        bool use2 = ChkO2.IsChecked == true;
        bool use3 = ChkO3.IsChecked == true;

        if (!useLv && !use1 && !use2 && !use3)
        {
            Status.Text = "请至少勾选一项要修改的内容";
            return;
        }

        var edits = GearEditPlanner.PlanAll(
            _targets,
            useLv, (int)(LvBox.Value ?? 0),
            use1, Build(Cat1, Lv1),
            use2, Build(Cat2, Lv2),
            use3, Build(Cat3, Lv3));

        await _host.ApplyAsync(edits);

        ResultText = $"已写入 {edits.Count} 件装备";
        DialogResult = true;
        Close();
    }
}
