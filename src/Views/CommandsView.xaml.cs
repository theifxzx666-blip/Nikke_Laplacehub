using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Laplacehub.Core;
using Laplacehub.Data;

namespace Laplacehub.Views;

/// <summary>预设的展示包装（加一个 StepsText 方便显示执行序列）。</summary>
public sealed class PresetRow(GmPreset preset)
{
    public GmPreset Preset { get; } = preset;
    public string Title => Preset.Title;
    public string Description => Preset.Description;
    public string StepsText => string.Join("  →  ", Preset.Steps.Select(s => s.Display));
}

public partial class CommandsView : UserControl
{
    private readonly Dictionary<string, Wpf.Ui.Controls.TextBox> _inputs = [];
    private GmCommand? _current;

    public CommandsView()
    {
        InitializeComponent();

        var view = new ListCollectionView(CommandCatalog.All.ToList());
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(GmCommand.Category)));
        CmdList.ItemsSource = view;
        Category.ItemsSource = CommandCatalog.All.Select(c => c.Category).Distinct().Prepend("全部分类").ToList();
        Category.SelectedIndex = 0;
        void Refresh()
        {
            var q = Query.Text.Trim();
            view.Filter = item => item is GmCommand cmd &&
                (Category.SelectedIndex == 0 || cmd.Category == Category.SelectedItem as string) &&
                Matches(cmd, q);
            SubText.Text = $"{view.Count} / {CommandCatalog.All.Count} 条";
            if (CmdList.SelectedIndex < 0 && view.Count > 0) CmdList.SelectedIndex = 0;
            if (view.Count == 0)
            {
                _current = null;
                CmdTitle.Text = "未找到匹配指令";
                CmdDesc.Text = CmdNote.Text = RunStatus.Text = "";
                ParamPanel.Children.Clear();
            }
            BtnRun.IsEnabled = view.Count > 0;
        }
        Query.TextChanged += (_, _) => Refresh();
        Category.SelectionChanged += (_, _) => Refresh();
        Refresh();

        Pages.SelectionChanged += (_, e) =>
        {
            if (e.Source != Pages) return;
            Category.Visibility = Query.Visibility = SubText.Visibility = Pages.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (!IndexPage.IsSelected || ResourceType.ItemsSource != null) return;
            ResourceType.ItemsSource = GmResource.Rows.Select(r => r.Category).Distinct().Prepend("全部资源").ToList();
            ResourceType.SelectedIndex = 0;
            void Search()
            {
                var rows = GmResource.Find(ResourceType.SelectedIndex == 0 ? "" : ResourceType.SelectedItem as string ?? "", ResourceQuery.Text).ToList();
                ResourceGrid.ItemsSource = rows;
                ResourceCount.Text = $"{rows.Count:N0} 条";
            }
            OfficialSchedule.Watch(this, Search);
            ResourceType.SelectionChanged += (_, _) => Search();
            ResourceQuery.TextChanged += (_, _) => Search();
        };
        PresetList.ItemsSource = PresetCatalog.All.Select(p => new PresetRow(p)).ToList();
    }

    // ───────────────────────────── 指令表单 ─────────────────────────────

    void UseResource(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: GmResource row }) return;
        if (row.Command == null)
        {
            try { Clipboard.SetText(row.Id.ToString()); ResourceHint.Text = $"已复制 {row.Id}"; }
            catch (System.Runtime.InteropServices.COMException) { ResourceHint.Text = "剪贴板被占用，请稍后重试。"; }
            return;
        }
        if (!CmdList.IsEnabled) return;
        Pages.SelectedIndex = 0;
        Query.Clear();
        Category.SelectedIndex = 0;
        var character = row.Category == "角色";
        CmdList.SelectedItem = CommandCatalog.All.Single(c => c.Name == row.Command);
        _inputs[character ? "characterId" : "itemId"].Text = row.Id.ToString();
        if (!character) _inputs["quantity"].Text = "1";
        RunStatus.Text = $"已填入 {row.Name}，尚未执行。";
    }

    internal static bool Matches(GmCommand cmd, string q) =>
        new[] { cmd.Title, cmd.Name, cmd.Category, cmd.Description }
            .Concat(cmd.Params.SelectMany(p => new[] { p.Label, p.Key, p.Hint }))
            .Any(text => text.Contains(q, StringComparison.OrdinalIgnoreCase));

    void OpenModule(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id }) LauncherState.RequestPage(id);
    }

    void CopyCommand(object sender, RoutedEventArgs e)
    {
        if (_current == null) return;
        try { Clipboard.SetText(_current.Name); RunStatus.Text = "已复制指令名。"; }
        catch (System.Runtime.InteropServices.COMException) { RunStatus.Text = "剪贴板正被占用。"; }
    }

    void ResetForm(object sender, RoutedEventArgs e)
    {
        if (_current == null || !BtnRun.IsEnabled) return;
        foreach (var p in _current.Params) _inputs[p.Key].Text = p.Default;
        RunStatus.Text = "已恢复默认参数。";
    }

    private void CmdList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CmdList.SelectedItem is not GmCommand cmd) return;

        _current = cmd;
        CmdTitle.Text = cmd.Title;
        BtnRun.Content = cmd.Dangerous ? "确认执行…" : "执行";
        CmdDesc.Text = cmd.Description + (cmd.NeedsUser ? "  ·  需要目标用户" : "  ·  不需要用户");

        if (string.IsNullOrWhiteSpace(cmd.Note))
        {
            CmdNote.Visibility = Visibility.Collapsed;
        }
        else
        {
            CmdNote.Text = cmd.Note;
            CmdNote.Visibility = Visibility.Visible;
        }

        ParamPanel.Children.Clear();
        _inputs.Clear();

        foreach (var p in cmd.Params)
        {
            ParamPanel.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = p.Display, TextWrapping = TextWrapping.Wrap,
                FontSize = UiMetrics.F12,
                Opacity = 0.7,
                Margin = new Thickness(0, 12, 0, 5)
            });

            var box = new Wpf.Ui.Controls.TextBox
            {
                MinHeight = 38,
                VerticalContentAlignment = VerticalAlignment.Center,
                Text = p.Default,
                FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                PlaceholderText = p.Optional ? "可留空" : ""
            };

            _inputs[p.Key] = box;
            ParamPanel.Children.Add(box);
        }

        if (cmd.Params.Length == 0)
        {
            ParamPanel.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = "这条命令不需要参数",
                FontSize = UiMetrics.F12,
                Opacity = 0.75
            });
        }

        RunStatus.Text = "";
    }

    private async void BtnRun_Click(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;

        var values = _inputs.ToDictionary(kv => kv.Key, kv => kv.Value.Text ?? "");
        var missing = _current.Params.FirstOrDefault(p => !p.Optional && string.IsNullOrWhiteSpace(values[p.Key]));
        if (missing != null)
        {
            RunStatus.Text = $"请填写{missing.Label}。";
            _inputs[missing.Key].Focus();
            return;
        }
        if (_current.NeedsUser && AppServices.Session.CurrentUser == null)
        {
            RunStatus.Text = "请先选择目标玩家。";
            return;
        }
        string p2 = _current.BuildP2(values);

        if (!ConfirmIfDangerous(_current)) return;

        BtnRun.IsEnabled = Query.IsEnabled = Category.IsEnabled = CmdList.IsEnabled = false;
        RunStatus.Text = "执行中…";

        string target = AppServices.Session.CurrentUser?.Display ?? "（当前用户）";
        bool ok;
        try { ok = await AppServices.Session.RunAsync(_current.Name, p2: p2, needsUser: _current.NeedsUser); }
        catch (Exception ex) { RunStatus.Text = "执行失败：" + ex.Message; return; }
        finally { BtnRun.IsEnabled = Query.IsEnabled = Category.IsEnabled = CmdList.IsEnabled = true; }
        RunStatus.Text = ok
            ? (_current.NeedsUser ? $"已对 {target} 执行「{_current.Title}」" : $"已执行「{_current.Title}」")
            : $"执行失败，详见日志";
    }

    private static bool ConfirmIfDangerous(GmCommand cmd)
    {
        if (!cmd.Dangerous) return true;

        return AppServices.Dialog.Confirm(null, "确认执行",
            $"「{cmd.Title}」是不可逆的高风险操作，确定继续？\n\n命令：{cmd.Name}", danger: true);
    }

    // ───────────────────────────── 预设 ─────────────────────────────

    private async void PresetRun_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not PresetRow row) return;

        if (AppServices.Session.CurrentUser is null)
        {
            AppServices.Dialog.Info(Window.GetWindow(this), "提示", "请先在右上角选择目标用户。");
            return;
        }

        if (!AppServices.Dialog.Confirm(Window.GetWindow(this), row.Title,
            $"将要依次执行：\n\n{row.StepsText}\n\n确定继续？")) return;

        var btn = fe as Wpf.Ui.Controls.Button;
        if (btn is not null) btn.IsEnabled = false;

        int ok = 0, fail = 0;
        foreach (var step in row.Preset.Steps)
        {
            bool success = await AppServices.Session.RunAsync(step.Command, p2: step.P2);
            if (success) ok++; else fail++;
        }

        if (btn is not null) btn.IsEnabled = true;

        AppServices.Log.Write(fail == 0 ? LogLevel.Success : LogLevel.Warning,
            $"预设「{row.Title}」完成：成功 {ok} 步，失败 {fail} 步");
    }

    // ───────────────────────────── 控制台 ─────────────────────────────

    private async void BtnConsoleRun_Click(object sender, RoutedEventArgs e)
    {
        string cmd = TxtCmd.Text?.Trim() ?? "";
        if (cmd.Length == 0)
        {
            ConsoleStatus.Text = "请填写命令名";
            return;
        }

        BtnConsoleRun.IsEnabled = false;
        ConsoleStatus.Text = "执行中…";

        bool ok = await AppServices.Session.RunAsync(cmd, TxtP1.Text?.Trim() ?? "", TxtP2.Text?.Trim() ?? "",
            needsUser: false);

        BtnConsoleRun.IsEnabled = true;
        ConsoleStatus.Text = ok ? "执行成功" : "执行失败，详见日志";
    }
}
