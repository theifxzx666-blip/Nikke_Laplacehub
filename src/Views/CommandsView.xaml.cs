using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Laplacehub.Core;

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

        PresetList.ItemsSource = PresetCatalog.All.Select(p => new PresetRow(p)).ToList();
    }

    // ───────────────────────────── 指令表单 ─────────────────────────────

    private void CmdList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CmdList.SelectedItem is not GmCommand cmd) return;

        _current = cmd;
        CmdTitle.Text = cmd.Title;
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
                Text = p.Display,
                FontSize = 12,
                Opacity = 0.7,
                Margin = new Thickness(0, 12, 0, 5)
            });

            var box = new Wpf.Ui.Controls.TextBox
            {
                Height = 34,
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
                FontSize = 12,
                Opacity = 0.75
            });
        }

        RunStatus.Text = "";
    }

    private async void BtnRun_Click(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;

        var values = _inputs.ToDictionary(kv => kv.Key, kv => kv.Value.Text ?? "");
        string p2 = _current.BuildP2(values);

        if (!ConfirmIfDangerous(_current)) return;

        BtnRun.IsEnabled = false;
        RunStatus.Text = "执行中…";

        string target = AppServices.Session.CurrentUser?.Display ?? "（当前用户）";
        bool ok = await AppServices.Session.RunAsync(_current.Name, p2: p2, needsUser: _current.NeedsUser);

        BtnRun.IsEnabled = true;
        RunStatus.Text = ok
            ? $"已对 {target} 执行 {_current.Name}{(string.IsNullOrEmpty(p2) ? "" : " " + p2)}"
            : $"执行失败，详见日志";
    }

    private static bool ConfirmIfDangerous(GmCommand cmd)
    {
        if (!cmd.Dangerous) return true;

        var r = System.Windows.MessageBox.Show(
            $"「{cmd.Title}」是不可逆的高风险操作，确定继续？\n\n命令：{cmd.Name}",
            "确认执行", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning);
        return r == System.Windows.MessageBoxResult.Yes;
    }

    // ───────────────────────────── 预设 ─────────────────────────────

    private async void PresetRun_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not PresetRow row) return;

        if (AppServices.Session.CurrentUser is null)
        {
            System.Windows.MessageBox.Show("请先在右上角选择目标用户。", "提示");
            return;
        }

        var r = System.Windows.MessageBox.Show(
            $"将要依次执行：\n\n{row.StepsText}\n\n确定继续？",
            row.Title, System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question);
        if (r != System.Windows.MessageBoxResult.Yes) return;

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
