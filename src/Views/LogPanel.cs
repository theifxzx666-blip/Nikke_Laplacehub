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
    bool _readingMetrics;
    long _metricsRevision = -1;
    bool _reading;
    int _pending;
    readonly ComboBox _source = new()
    {
        ItemsSource = new[] { "自动选择", "服务端文件", "控制台输出" },
        SelectedIndex = 0, MinWidth = 125, MinHeight = 36,
        Margin = new Thickness(0, 0, 8, 6), VerticalContentAlignment = VerticalAlignment.Center
    };
    string? _currentLog;
    string? _nativeLog;
    string? _logDirectory;
    bool _reloadDirectory = true;
    DateTime _nextLookup;
    readonly TextBlock _feed = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };

    void OnServerLine(string _)
    {
        if (System.Threading.Interlocked.Exchange(ref _pending, 1) != 0) return;
        Dispatcher.InvokeAsync(() =>
        {
            System.Threading.Interlocked.Exchange(ref _pending, 0);
            if (IsVisible && _tabs.SelectedIndex == 1) RefreshServer();
        }, DispatcherPriority.Background);
    }

    void RunChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => StickyScroll(_run);

    public LogPanel(bool compact = false)
    {
        _compact = compact;

        _run.ItemsSource = AppServices.Log.Entries;
        _ops.ItemsSource = _opRows;
        _metrics.ItemsSource = _metricRows;

        var serverPane = new DockPanel();
        var open = new Button { Content = "打开原生服务端窗口", Padding = new Thickness(10,4,10,4),
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0,0,0,6) };
        open.Click += (_, _) => OpenConsole();
        var feedTools = new DockPanel { LastChildFill = true };
        var latest = new Button { Content = "回到最新", Margin = new Thickness(8, 0, 12, 6) };
        latest.Click += (_, _) => ScrollToEnd(_server);
        _source.SelectionChanged += (_, _) => { _reloadDirectory = true; _nextLookup = default; RefreshServer(); };
        feedTools.Children.Add(_source);
        feedTools.Children.Add(open);
        feedTools.Children.Add(latest);
        feedTools.Children.Add(_feed);
        DockPanel.SetDock(feedTools, Dock.Top);
        serverPane.Children.Add(feedTools);
        serverPane.Children.Add(_server);
        _server.ItemsSource = _serverRows;

        _tabs.Items.Add(Tab("运行日志", _run));
        _tabs.Items.Add(Tab("EpinelPS 日志", serverPane));
        _tabs.Items.Add(Tab("操作记录", _ops));
        _tabs.Items.Add(Tab("运行指标", _metrics));
        _tabs.SelectedIndex = 0;
        _tabs.SelectionChanged += (_, e) =>
        {
            if (e.Source != _tabs) return;
            if (_tabs.SelectedIndex == 3) RefreshMetrics();
            if (_tabs.SelectedIndex == 2) RefreshOps();
            if (_tabs.SelectedIndex == 1) RefreshServer();
            FollowCurrent();
        };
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
            Text = _compact ? "运行记录" : "日志中心",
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
        var clear = UiKit.IconButton("清空当前视图（保留日志文件）", "M4,7 L20,7 M9,7 L9,4 15,4 15,7 M6,7 L7,20 17,20 18,7 M10,10 L10,16 M14,10 L14,16", danger: true);
        clear.Click += (_, _) =>
        {
            if (_tabs.SelectedIndex == 0) AppServices.Log.Clear();
            else if (_tabs.SelectedIndex == 1) _serverRows.Clear();
            else if (_tabs.SelectedIndex == 2) _opRows.Clear();
        };
        void SyncClear() => clear.IsEnabled = _tabs.SelectedIndex is 0 or 1 or 2;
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
            if (!IsVisible) return;
            if (_tabs.SelectedIndex == 3) RefreshMetrics();
        };
        Loaded += (_, _) =>
        {
            AppServices.Log.Entries.CollectionChanged += RunChanged;
            OpLog.Added += RefreshOps;
            FollowCurrent();
            ServerHost.Shared.LineReceived += OnServerLine;
            _nextLookup = default;
            _reloadDirectory = true;
            RefreshServer();
            RefreshOps();
            _timer.Start();
        };
        Unloaded += (_, _) =>
        {
            _timer.Stop();
            ServerHost.Shared.LineReceived -= OnServerLine;
            AppServices.Log.Entries.CollectionChanged -= RunChanged;
            OpLog.Added -= RefreshOps;
        };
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



    internal static void OpenFolder(string path)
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
    void FollowCurrent()
    {
        if (_tabs.SelectedIndex is >= 0 and <= 3)
            StickyScroll(new[] { _run, _server, _ops, _metrics }[_tabs.SelectedIndex]);
    }

    async void RefreshMetrics()
    {
        long revision = MetricsStore.Revision;
        if (_readingMetrics || _metricsRevision == revision) return;
        _readingMetrics = true;
        try
        {
            var metrics = await Task.Run(() => MetricsStore.Recent(200));
            var rows = metrics.Select(m => new LogEntry(m.Time, m.Ok ? LogLevel.Info : LogLevel.Warning,
                $"{m.Name} · {m.Ms:0.#} ms" + (string.IsNullOrWhiteSpace(m.Meta) ? "" : " · " + m.Meta)));
            var jobs = JobManager.History.Where(j => !j.IsDownload).Select(j =>
                new LogEntry(j.StartedAt.AddSeconds(j.Seconds), j.Canceled ? LogLevel.Warning : LogLevel.Info,
                    $"{j.Title} · {j.Seconds:0.0}s · {j.Percent}%" + (j.Canceled ? " · 已取消" : "")));
            _metricRows.Clear();
            foreach (var item in rows.Concat(jobs).OrderBy(x => x.Time)) _metricRows.Add(item);
            _metricsRevision = revision;
            StickyScroll(_metrics);
        }
        finally { _readingMetrics = false; }
    }

    void RefreshOps()
    {
        _opRows.Clear();
        foreach (var r in OpLog.Items)
            _opRows.Add(new OpRow(r.Time, r.Action, r.Ok ? LogLevel.Success : LogLevel.Error, r.Detail));
        StickyScroll(_ops);
    }

    internal static string? LatestServerLog(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) return null;
        return new DirectoryInfo(directory).EnumerateFiles("app-????????.log")
            .Where(f => f.Name.Length == 16 && f.Name[4..12].All(char.IsAsciiDigit))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .ThenByDescending(f => f.Name)
            .Select(f => f.FullName).FirstOrDefault();
    }

    // 原生日志覆盖独立控制台。按秒发现新文件，逐批增量读取当前文件。
    async void RefreshServer()
    {
        if (_reading || !IsLoaded || !IsVisible || _tabs.SelectedIndex != 1) return;
        _reading = true;
        try
        {
            int mode = _source.SelectedIndex;
            var console = ServerHost.Shared.LogFile ?? Path.Combine(ConfigStore.LogDir, "console.log");
            if (mode != 2 && DateTime.UtcNow >= _nextLookup)
            {
                _nextLookup = DateTime.UtcNow.AddSeconds(2);
                if (_reloadDirectory)
                {
                    _logDirectory = await Task.Run(() => ConfigStore.Load()?.ServerLogDir);
                    _reloadDirectory = false;
                }
                _nativeLog = await Task.Run(() => LatestServerLog(_logDirectory));
            }
            var file = mode == 2 ? console : _nativeLog ?? (mode == 0 ? console : null);
            if (!string.Equals(_currentLog, file, StringComparison.OrdinalIgnoreCase))
            {
                _serverTail.Reset();
                _currentLog = file;
                _serverRows.Clear();
            }
            if (file is null)
            {
                _feed.Text = "未发现 app 日志，请核对服务端路径或切换至控制台输出。";
                return;
            }
            var batch = await Task.Run(() => _serverTail.ReadNew(file).TakeLast(500).Select(ParseServerLine).ToArray());
            if (!IsLoaded || mode != _source.SelectedIndex) { _serverTail.Reset(); _serverRows.Clear(); return; }
            _feed.Text = file == console && !ServerHost.Shared.OwnedRunning
                ? "控制台历史 · 实时请求请选择服务端文件"
                : $"跟随 {Path.GetFileName(file)} · 最近 500 行";
            if (_serverTail.ResetHappened) _serverRows.Clear();
            if (batch.Length == 0) return;
            var removed = Math.Max(0, _serverRows.Count + batch.Length - 500);
            for (int i = 0; i < removed; i++) _serverRows.RemoveAt(0);
            foreach (var row in batch) _serverRows.Add(row);
            StickyScroll(_server);
        }
        catch (Exception ex) { _feed.Text = "读取日志失败，正在重试 · " + ex.Message; }
        finally { _reading = false; }
    }

    internal static LogEntry ParseServerLine(string line)
    {
        line = DiagnosticsService.CleanLog(line);
        var level = GuessLevel(line);
        var match = System.Text.RegularExpressions.Regex.Match(line, @"\b(?:[A-Z]{2,8}-\d{4}|0x[0-9a-fA-F]{8})\b");
        var http = HttpStatus(line);
        string? code = match.Success ? match.Value : http.Success && http.Groups[1].Value[0] >= '4' ? "HTTP " + http.Groups[1].Value : null;
        string? note = line.Contains("Executed DbCommand", StringComparison.OrdinalIgnoreCase) ? "已执行数据库命令"
            : line.Contains("Now listening on", StringComparison.OrdinalIgnoreCase) ? "服务已开始监听"
            : line.Contains("Application started", StringComparison.OrdinalIgnoreCase) ? "服务已启动"
            : http.Success && http.Groups[1].Value[0] == '5' ? "服务端处理失败"
            : http.Success && http.Groups[1].Value[0] == '4' ? "请求被拒绝或资源不存在"
            : line.Contains("Request finished", StringComparison.OrdinalIgnoreCase) ? "请求处理完成"
            : line.Contains("Request starting", StringComparison.OrdinalIgnoreCase) ? "收到请求"
            : line.Contains("Unhandled exception", StringComparison.OrdinalIgnoreCase) ? "发生未处理异常"
            : null;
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
            AppServices.Dialog.Info(Window.GetWindow(this), "EpinelPS", "未找到可激活的原生窗口。请在启动页勾选「显示服务端窗口」，下次启动服务端时生效。已在后台运行的服务端不会自动重启。");
        }
        catch (Exception ex)
        {
            AppServices.Log.Warn("激活服务端窗口失败：" + ex.Message);
            AppServices.Dialog.Error(Window.GetWindow(this), "EpinelPS", "无法显示服务端窗口。" + ex.Message);
        }
    }

    static System.Text.RegularExpressions.Match HttpStatus(string line) =>
        System.Text.RegularExpressions.Regex.Match(line,
            @"(?i)(?:Request finished .*? - |:\s*(?=[1-5]\d\d\s*$))([1-5]\d\d)\b");

    static LogLevel GuessLevel(string line)
    {
        var t = line.Trim();
        var native = System.Text.RegularExpressions.Regex.Match(t, @"^\d{4}-\d\d-\d\d .*?\[\d+\]\s+(\w+)\s");
        if (native.Success)
        {
            switch (native.Groups[1].Value)
            {
                case "ERROR": case "FATAL": return LogLevel.Error;
                case "WARN": return LogLevel.Warning;
                case "DEBUG": case "TRACE": return LogLevel.Debug;
            }
        }
        if (System.Text.RegularExpressions.Regex.IsMatch(t, @"(?i)\b(?:fail|crit|fatal|critical)\s*:|\[(?:fatal|error|fail|crit)\]") || t.Contains("[ERR]") || t.Contains("[FTL]") || t.StartsWith("[错误]") || t.StartsWith("fail", StringComparison.OrdinalIgnoreCase)
            || line.Contains("error", StringComparison.OrdinalIgnoreCase)
            || line.Contains("exception", StringComparison.OrdinalIgnoreCase)
            || line.Contains("crash", StringComparison.OrdinalIgnoreCase))
            return LogLevel.Error;
        if (t.Contains("[WRN]") || t.StartsWith("[警告]") || line.Contains("warn", StringComparison.OrdinalIgnoreCase)
            || line.Contains("Unknown command", StringComparison.OrdinalIgnoreCase)
            || line.Contains("retry", StringComparison.OrdinalIgnoreCase))
            return LogLevel.Warning;

        // HTTP 访问行「POST /v1/xxx: 200」：4xx 警告、5xx 错误，2xx/3xx 信息
        var m = HttpStatus(line);
        if (m.Success && int.TryParse(m.Groups[1].Value, out var code))
        {
            if (code >= 500) return LogLevel.Error;
            if (code >= 400) return LogLevel.Warning;
            if (code is >= 200 and < 300) return LogLevel.Success;
        }
        if (line.Contains("Now listening on", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("Application started", StringComparison.OrdinalIgnoreCase)) return LogLevel.Success;
        if (IsSql(line) || line.Contains("[DBG]") || t.StartsWith("dbug:", StringComparison.OrdinalIgnoreCase) ||
            t.StartsWith("trce:", StringComparison.OrdinalIgnoreCase)) return LogLevel.Debug;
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
        if (line.Length >= 23 && DateTime.TryParseExact(line[..23], "yyyy-MM-dd HH:mm:ss,fff",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var nativeTime))
            return nativeTime;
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

    static void ScrollToEnd(LogTable table) => StickyScroll(table);

    internal static void StickyScroll(LogTable table)
    {
        if (table.ScrollPending) return;
        table.ScrollPending = true;
        table.Dispatcher.InvokeAsync(() =>
        {
            table.ScrollPending = false;
            if (!table.IsVisible || table.Items.Count == 0) return;
            if (FindScrollViewer(table) is { } scroll) scroll.ScrollToEnd();
            else table.ScrollIntoView(table.Items[^1]);
        }, DispatcherPriority.Loaded);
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
