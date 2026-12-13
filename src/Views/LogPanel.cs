using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Laplacehub.Core;
using Laplacehub.Services;
using Microsoft.Win32;

namespace Laplacehub.Views;

/// <summary>
/// 日志三合一：运行日志 / 服务端日志 / 操作记录，用 Tab 分区。
/// 每页都是同一套五列表格（时间·级别·错误码·说明·English），右上角可导出当前页为 CSV。
/// 启动页与「日志」页共用这一个控件，区别只是 compact 时行高与内边距小一点。
/// </summary>
public sealed class LogPanel : UserControl
{
    readonly bool _compact;
    readonly TabControl _tabs = new();
    readonly LogTable _run = new();
    readonly LogTable _server = new();
    readonly LogTable _ops = new();
    readonly LogTable _metrics = new();
    readonly ObservableCollection<LogEntry> _serverRows = [];
    readonly LogTail _serverTail = new();
    readonly ObservableCollection<LogEntry> _metricRows = [];
    readonly ObservableCollection<OpRow> _opRows = [];
    readonly DispatcherTimer _timer;

    public LogPanel(bool compact = false)
    {
        _compact = compact;

        _run.ItemsSource = AppServices.Log.Entries;
        _server.ItemsSource = _serverRows;
        _ops.ItemsSource = _opRows;
        _metrics.ItemsSource = _metricRows;

        _tabs.Items.Add(Tab("运行日志", _run));
        _tabs.Items.Add(Tab("服务端日志", _server));
        _tabs.Items.Add(Tab("操作记录", _ops));
        _tabs.Items.Add(Tab("运行指标", _metrics));
        _tabs.SelectedIndex = 0;
        _tabs.SelectionChanged += (_, _) => { if (_tabs.SelectedIndex == 3) RefreshMetrics(); };
        _tabs.Padding = new Thickness(0);
        _tabs.BorderThickness = new Thickness(0);
        _tabs.Background = Brushes.Transparent;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var head = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var title = new System.Windows.Controls.TextBlock
        {
            Text = _compact ? "日志" : "日志（运行 / 服务端 / 操作记录 / 指标）",
            FontSize = _compact ? 12 : 15,
            FontWeight = FontWeights.SemiBold,
            Opacity = 0.9,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(title, 0);

        var tools = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        tools.Children.Add(MiniButton("复制", CopyCurrent));
        tools.Children.Add(MiniButton("导出日志", ExportCurrent));
        tools.Children.Add(MiniButton("导出诊断包", ExportDiagnostics));
        tools.Children.Add(MiniButton("打开日志目录", () => OpenFolder(ConfigStore.LogDir)));
        tools.Children.Add(MiniButton("清空", () =>
        {
            if (_tabs.SelectedIndex == 0) AppServices.Log.Clear();
            else if (_tabs.SelectedIndex == 2) _opRows.Clear();
        }));
        Grid.SetColumn(tools, 1);

        head.Children.Add(title);
        head.Children.Add(tools);
        root.Children.Add(head);

        Grid.SetRow(_tabs, 1);
        root.Children.Add(_tabs);
        Content = root;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += (_, _) => { RefreshServer(); RefreshOps(); if (_tabs.SelectedIndex == 3) RefreshMetrics(); };
        Loaded += (_, _) => { RefreshServer(); RefreshOps(); _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
    }

    /// <summary>切到指定 Tab：0 运行 / 1 服务端 / 2 操作记录。启动私服后自动跳到服务端日志。</summary>
    public void SelectTab(int index)
    {
        if (index < 0 || index >= _tabs.Items.Count) return;
        _tabs.SelectedIndex = index;
    }

    static TabItem Tab(string header, UIElement content) => new()
    {
        Header = header,
        Content = content,
        Padding = new Thickness(12, 2, 12, 2),
        FontSize = UiMetrics.F12
    };

    Button MiniButton(string text, Action click)
    {
        var b = new Button
        {
            Content = text,
            Height = 24,
            MinWidth = 64,
            Padding = new Thickness(12, 0, 12, 0),
            Margin = new Thickness(6, 0, 0, 0),
            FontSize = UiMetrics.F11_5,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(1),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            UseLayoutRounding = true
        };
        b.Click += (_, _) => click();
        return b;
    }

    static void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"\"{path}\"", UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppServices.Log.Error($"打开目录失败：{ex.Message}", "LOG-0301", "failed to open folder");
        }
    }

    /// <summary>B15：最近指标 + 最近任务，按时间倒序。</summary>
    void RefreshMetrics()
    {
        _metricRows.Clear();

        foreach (var m in MetricsStore.Recent(200).OrderByDescending(x => x.Time))
        {
            var text = $"{m.Name} · {m.Ms:0.#}ms" + (string.IsNullOrWhiteSpace(m.Meta) ? "" : " · " + m.Meta);
            _metricRows.Add(new LogEntry(m.Time, m.Ok ? LogLevel.Info : LogLevel.Warning, text));
        }

        foreach (var j in JobManager.History)
        {
            var text = $"任务 {j.Title} · {j.Seconds:0.0}s · {j.Percent}%" + (j.Canceled ? " · 已取消" : "");
            _metricRows.Add(new LogEntry(j.StartedAt, j.Canceled ? LogLevel.Warning : LogLevel.Info, text));
        }
    }
    void RefreshOps()
    {
        if (_opRows.Count == OpLog.Items.Count) return;
        _opRows.Clear();
        foreach (var r in OpLog.Items)
            _opRows.Add(new OpRow(r.Time, r.Action, r.Ok ? LogLevel.Success : LogLevel.Error, r.Detail));
        ScrollToEnd(_ops);
    }

    /// <summary>服务端日志（console.log）按行增量读，级别按关键字粗判，错误码留空——它本身没有码。</summary>
    void RefreshServer()
    {
        var file = Path.Combine(ConfigStore.LogDir, "console.log");
        if (!File.Exists(file)) return;

        var lines = _serverTail.ReadNew(file);
        if (_serverTail.ResetHappened) _serverRows.Clear();
        if (lines.Count == 0) return;

        foreach (var line in lines)
            _serverRows.Add(new LogEntry(ExtractTime(line), GuessLevel(line), line));

        while (_serverRows.Count > 200) _serverRows.RemoveAt(0);
        ScrollToEnd(_server);
    }

    static LogLevel GuessLevel(string line)
    {
        if (line.Contains("error", StringComparison.OrdinalIgnoreCase) || line.Contains("exception", StringComparison.OrdinalIgnoreCase))
            return LogLevel.Error;
        if (line.Contains("warn", StringComparison.OrdinalIgnoreCase)) return LogLevel.Warning;
        return LogLevel.Info;
    }

    static DateTime ExtractTime(string line)
    {
        // 常见写法：[19:34:16] / 2026-10 19:34:16 / 19:34:16.123
        //
        // 只在行首 24 个字符里找：console.log 是原样接 stdout，JSON 响应体也单独占一行，
        // 体里到处是时间（"2026-12-03T00:00:00Z"）。以前的整行匹配会把 00:00:00 当成行时间，
        // 找不到时又退回 DateTime.Now —— 导出的日志每行都显示「导出那一刻」，时间线全错。
        var head = line.Length <= 24 ? line : line[..24];
        var m = System.Text.RegularExpressions.Regex.Match(head, @"(\d{1,2}):(\d{2}):(\d{2})");
        if (m.Success
            && int.TryParse(m.Groups[1].Value, out var h)
            && int.TryParse(m.Groups[2].Value, out var mi)
            && int.TryParse(m.Groups[3].Value, out var s)
            && h < 24 && mi < 60 && s < 60)
            return DateTime.Today.AddHours(h).AddMinutes(mi).AddSeconds(s);
        return default;   // 没有时间戳就是没有，不编一个
    }

    static void ScrollToEnd(LogTable table)
    {
        if (table.Items.Count > 0) table.ScrollIntoView(table.Items[^1]);
    }

    /// <summary>导出诊断包：日志 + 脱敏配置 + 环境快照 + 版本清单 + 最近操作。</summary>
    void ExportDiagnostics()
    {
        var dlg = new SaveFileDialog
        {
            Title = "导出诊断包",
            Filter = "Zip 压缩包 (*.zip)|*.zip",
            FileName = $"Laplacehub-diagnostics-{DateTime.Now:yyyyMMdd_HHmmss}.zip"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var path = DiagnosticsService.Export(dlg.FileName);
            AppServices.Log.Success($"诊断包已导出：{Path.GetFileName(path)}", "diagnostics exported");
            AppServices.Toast.Show("诊断包已导出", Path.GetFileName(path));
            OpLog.Add("导出诊断包", true, path);
        }
        catch (Exception ex)
        {
            AppServices.Log.Error($"导出诊断包失败：{ex.Message}", "LOG-0402", "diagnostics export failed");
            AppServices.Toast.Error("导出诊断包失败", ex.Message);
            OpLog.Add("导出诊断包", false, ex.Message);
        }
    }

    /// <summary>复制当前页可见日志到剪贴板（服务端控制台没有选中复制，这里给一个出口）。</summary>
    void CopyCurrent()
    {
        IEnumerable<LogEntry> rows = _tabs.SelectedIndex switch
        {
            0 => AppServices.Log.Entries,
            1 => _serverRows,
            2 => _opRows.Select(r => new LogEntry(r.Time, r.Level, r.Text)),
            _ => _metricRows
        };

        var list = rows.ToList();
        if (list.Count == 0) { AppServices.Toast.Show("没有可复制的日志", "当前页为空"); return; }

        var sb = new System.Text.StringBuilder();
        foreach (var e in list) sb.AppendLine($"{e.Time:HH:mm:ss} [{e.LevelText}] {e.Text}");
        try
        {
            System.Windows.Clipboard.SetText(sb.ToString());
            AppServices.Toast.Show("已复制", $"{list.Count} 行到剪贴板");
        }
        catch (Exception ex) { AppServices.Log.Warn("复制日志失败：" + ex.Message); }
    }
    void ExportCurrent()
    {        IEnumerable<LogEntry> rows = _tabs.SelectedIndex switch
        {
            0 => AppServices.Log.Entries,
            1 => _serverRows,
            _ => _opRows.Select(r => new LogEntry(r.Time, r.Level, r.Text))
        };

        var list = rows.ToList();
        if (list.Count == 0)
        {
            AppServices.Log.Warn("没有可导出的日志", "LOG-0400", "nothing to export");
            return;
        }

        var name = _tabs.SelectedIndex switch { 0 => "运行日志", 1 => "服务端日志", _ => "操作记录" };

        // 默认导 .log 纯文本（就是要拿去贴、拿去读的），CSV 留成第二选项。
        // 2026-12-12 反馈：点「导出」出来的是 CSV，跟「日志」这个词对不上。
        var dlg = new SaveFileDialog
        {
            Title = "导出日志",
            Filter = "日志文本 (*.log)|*.log|文本文件 (*.txt)|*.txt|CSV 表格 (*.csv)|*.csv",
            FileName = $"Laplacehub_{name}_{DateTime.Now:yyyyMMdd_HHmmss}.log",
            DefaultExt = ".log"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var csv = dlg.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase);
            if (csv)
                File.WriteAllText(dlg.FileName, LogService.ToCsv(list), new System.Text.UTF8Encoding(true));
            else
                File.WriteAllText(dlg.FileName, LogService.ToText(list, $"{name} · {list.Count} 行"),
                    new System.Text.UTF8Encoding(false));
            AppServices.Log.Success($"日志已导出：{Path.GetFileName(dlg.FileName)} ({list.Count} 行)");
            AppServices.Toast.Show("日志已导出", $"{Path.GetFileName(dlg.FileName)} · {list.Count} 行");
            OpLog.Add("导出日志", true, $"{name} · {list.Count} 行");
        }
        catch (Exception ex)
        {
            AppServices.Log.Error($"导出失败：{ex.Message}", "LOG-0401", "log export failed");
            OpLog.Add("导出日志", false, ex.Message);
        }
    }
}
