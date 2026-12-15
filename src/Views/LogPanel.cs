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
    int _ticks;

    public LogPanel(bool compact = false)
    {
        _compact = compact;

        _run.ItemsSource = AppServices.Log.Entries;
        _ops.ItemsSource = _opRows;
        _metrics.ItemsSource = _metricRows;

        // 2026-12-14 反馈：日志要「实时跟随最新」。运行日志在集合变化时粘底 —— 只有
        // 用户本来就停在最底部（或刚打开）才自动滚，往上翻阅历史时不抢滚动条。
        // Entries 的增删都在 UI 线程上（LogService.Write 已调度），这里不用再 Dispatcher。
        AppServices.Log.Entries.CollectionChanged += (_, _) => StickyScroll(_run);

        var serverPane = new DockPanel();
        var open = new Button { Content = "打开原生服务端窗口", Padding = new Thickness(10,4,10,4),
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0,0,0,6) };
        open.Click += (_, _) => OpenConsole();
        DockPanel.SetDock(open, Dock.Top);
        serverPane.Children.Add(open);
        serverPane.Children.Add(_server);
        _server.ItemsSource = _serverRows;

        _tabs.Items.Add(Tab("运行日志", _run));
        _tabs.Items.Add(Tab("服务端日志", serverPane));
        _tabs.Items.Add(Tab("操作记录", _ops));
        _tabs.Items.Add(Tab("运行指标", _metrics));
        _tabs.SelectedIndex = 0;
        _tabs.SelectionChanged += (_, _) => { if (_tabs.SelectedIndex == 3) RefreshMetrics(); if (_tabs.SelectedIndex == 2) RefreshOps(); if (_tabs.SelectedIndex == 1) RefreshServer(); };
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

        var copy = UiKit.IconButton("复制", "M8,8 L20,8 20,20 8,20 Z M16,8 L16,4 4,4 4,16 8,16");
        copy.Click += (_, _) => CopyCurrent();
        var diagnostics = UiKit.IconButton("打包日志与诊断",
            "M4,5 L20,5 20,9 4,9 Z M6,9 L6,19 18,19 18,9 M10,13 L14,13");
        diagnostics.Click += (_, _) => ExportDiagnostics();
        var folder = UiKit.IconButton("打开日志目录",
            "M3,18 L3,6 9,6 11,8 20,8 20,11 M3,18 L6,11 22,11 19,18 Z");
        folder.Click += (_, _) => OpenFolder(ConfigStore.LogDir);
        var clear = UiKit.IconButton("清空", "M4,7 L20,7 M9,7 L9,4 15,4 15,7 M6,7 L7,20 17,20 18,7 M10,10 L10,16 M14,10 L14,16", danger: true);
        clear.Click += (_, _) =>
        {
            if (_tabs.SelectedIndex == 0) AppServices.Log.Clear();
            else if (_tabs.SelectedIndex == 2) _opRows.Clear();
        };
        void SyncClear() => clear.IsEnabled = _tabs.SelectedIndex is 0 or 2;
        _tabs.SelectionChanged += (_, _) => SyncClear();
        SyncClear();
        var tools = UiKit.IconGroup(copy, diagnostics, folder, clear);
        clear.Margin = new Thickness(8, 0, 2, 0);
        Grid.SetColumn(tools, 1);

        head.Children.Add(title);
        head.Children.Add(tools);
        root.Children.Add(head);

        Grid.SetRow(_tabs, 1);
        root.Children.Add(_tabs);
        Content = root;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) =>
        {
            if (_tabs.SelectedIndex == 1) RefreshServer();
            if (++_ticks % 8 != 0) return;
            if (_tabs.SelectedIndex == 2) RefreshOps();
            if (_tabs.SelectedIndex == 3) RefreshMetrics();
        };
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
        StickyScroll(_ops);
    }

    /// <summary>
    /// 服务端日志（console.log）按行增量读。
    /// 2026-12-14 反馈「不会动态显示 / 颜色没做」：EpinelPS 的 EF 把每条 SQL 都打到 stdout，
    /// 保留原始 SQL，限制界面缓冲区大小。
    /// </summary>
    void RefreshServer()
    {
        var file = Path.Combine(ConfigStore.LogDir, "console.log");
        if (!File.Exists(file)) return;

        var lines = _serverTail.ReadNew(file);
        if (_serverTail.ResetHappened) _serverRows.Clear();
        if (lines.Count == 0) return;

        foreach (var line in lines.TakeLast(500))
            _serverRows.Add(ParseServerLine(line));

        while (_serverRows.Count > 500) _serverRows.RemoveAt(0);
        StickyScroll(_server);
    }

    internal static LogEntry ParseServerLine(string line)
    {
        var level = GuessLevel(line);
        var match = System.Text.RegularExpressions.Regex.Match(line, @"\b(?:[A-Z]{2,8}-\d{4}|0x[0-9a-fA-F]{8})\b");
        var http = System.Text.RegularExpressions.Regex.Match(line, @":\s*([45]\d{2})\s*$");
        string? code = match.Success ? match.Value : http.Success ? "HTTP " + http.Groups[1].Value : null;
        string? note = line.Contains("Executed DbCommand", StringComparison.OrdinalIgnoreCase) ? "已执行数据库命令"
            : line.Contains("Now listening on", StringComparison.OrdinalIgnoreCase) ? "服务已开始监听"
            : line.Contains("Application started", StringComparison.OrdinalIgnoreCase) ? "服务已启动"
            : line.Contains("Request finished", StringComparison.OrdinalIgnoreCase) ? "请求处理完成"
            : line.Contains("Request starting", StringComparison.OrdinalIgnoreCase) ? "收到请求"
            : line.Contains("Unhandled exception", StringComparison.OrdinalIgnoreCase) ? "发生未处理异常"
            : http.Success ? (http.Groups[1].Value[0] == '5' ? "服务端处理失败" : "请求被拒绝或资源不存在") : null;
        return new LogEntry(ExtractTime(line), level, line, code, note);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool ShowWindowAsync(IntPtr hwnd, int command);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr hwnd);

    void OpenConsole()
    {
        try
        {
            var running = ServerHost.FindRunning(ConfigStore.Load() ?? new AppConfig());
            if (running is not null)
            {
                using var process = Process.GetProcessById(running.Id);
                var handle = process.MainWindowHandle;
                if (handle != IntPtr.Zero)
                {
                    ShowWindowAsync(handle, 9);
                    if (SetForegroundWindow(handle)) return;
                }
            }
            MessageBox.Show("未找到可激活的原生窗口。请在启动页勾选「显示服务端窗口」，下次启动服务端时生效。已在后台运行的服务端不会自动重启。", "EpinelPS");
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "EpinelPS"); }
    }

    static LogLevel GuessLevel(string line)
    {
        var t = line.Trim();
        if (t.Contains("[ERR]") || t.Contains("[FTL]") || t.StartsWith("[错误]") || t.StartsWith("fail", StringComparison.OrdinalIgnoreCase)
            || line.Contains("error", StringComparison.OrdinalIgnoreCase)
            || line.Contains("exception", StringComparison.OrdinalIgnoreCase)
            || line.Contains("crash", StringComparison.OrdinalIgnoreCase))
            return LogLevel.Error;
        if (t.Contains("[WRN]") || t.StartsWith("[警告]") || line.Contains("warn", StringComparison.OrdinalIgnoreCase)
            || line.Contains("Unknown command", StringComparison.OrdinalIgnoreCase)
            || line.Contains("retry", StringComparison.OrdinalIgnoreCase))
            return LogLevel.Warning;

        // HTTP 访问行「POST /v1/xxx: 200」：4xx 警告、5xx 错误，2xx/3xx 信息
        var m = System.Text.RegularExpressions.Regex.Match(line, @":\s*(\d{3})\s*$");
        if (m.Success && int.TryParse(m.Groups[1].Value, out var code))
        {
            if (code >= 500) return LogLevel.Error;
            if (code >= 400) return LogLevel.Warning;
            if (code is >= 200 and < 300) return LogLevel.Success;
        }
        if (IsSql(line) || line.Contains("[DBG]")) return LogLevel.Debug;
        return LogLevel.Info;
    }

    static bool IsSql(string line) => line.Contains("Executed DbCommand", StringComparison.OrdinalIgnoreCase)
        || line.TrimStart().StartsWith("SELECT ", StringComparison.OrdinalIgnoreCase);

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

    /// <summary>
    /// 粘底自动滚动：滚动条本来就停在最底部（±40px 容差）时才跟着新行往下走。
    /// 用户往上翻了就保持原位，不打断翻阅；滚回底部即恢复跟随。
    /// LogPanel 三页与 ShellWindow 日志抽屉共用。
    /// </summary>
    internal static void StickyScroll(LogTable table)
    {
        if (table.Items.Count == 0) return;
        var sv = FindScrollViewer(table);
        if (sv is null || sv.ExtentHeight <= sv.ViewportHeight) { ScrollToEnd(table); return; }
        var atBottom = sv.VerticalOffset + sv.ViewportHeight >= sv.ExtentHeight - 40;
        if (atBottom) ScrollToEnd(table);
    }

    static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        if (root is ScrollViewer sv) return sv;
        var n = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < n; i++)
        {
            var found = FindScrollViewer(VisualTreeHelper.GetChild(root, i));
            if (found is not null) return found;
        }
        return null;
    }

    /// <summary>
    /// 打包日志与诊断（2026-12-14 起「导出日志」「导出诊断包」合并成这一个）：
    /// 全量日志文件（runtime/app/console/metrics，不是内存片段）+ 脱敏配置 + 环境快照
    /// + 版本清单 + hosts + 最近操作，一个 zip 拿走，求助时不用再分两次导。
    /// </summary>
    void ExportDiagnostics()
    {
        var dlg = new SaveFileDialog
        {
            Title = "打包日志与诊断",
            Filter = "Zip 压缩包 (*.zip)|*.zip",
            FileName = $"Laplacehub-diagnostics-{DateTime.Now:yyyyMMdd_HHmmss}.zip"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var path = DiagnosticsService.Export(dlg.FileName);
            AppServices.Log.Success($"日志与诊断已打包：{Path.GetFileName(path)}", "diagnostics exported");
            AppServices.Toast.Show("日志与诊断已打包", Path.GetFileName(path));
            OpLog.Add("打包日志与诊断", true, path);
        }
        catch (Exception ex)
        {
            AppServices.Log.Error($"打包失败：{ex.Message}", "LOG-0402", "diagnostics export failed");
            AppServices.Toast.Error("打包日志与诊断失败", ex.Message);
            OpLog.Add("打包日志与诊断", false, ex.Message);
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
}
