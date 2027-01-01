using System.Text;
using System.Windows;
using Laplacehub.Core;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace Laplacehub.Services;

/// <summary>
/// 全局日志门面：UI 内存表 + Serilog 双 sink（人读 + JSONL）。
///
/// I2 起磁盘写入交给 Serilog（成熟方案），这里只负责：
///   1. 维护界面用的最近 800 条；
///   2. 把等级/错误码/英文统一成一行，再交给 Serilog 落盘；
///   3. 暴露 <see cref="Current"/> 给 LogScope / 后台线程使用。
/// 没有 Init 时（测试/启动极早期）只进内存，不写盘、不抛异常。
/// </summary>
public sealed class LogService
{
    const int Capacity = 800;

    public ObservableCollection<LogEntry> Entries { get; } = [];
    public event Action<LogEntry>? Added;

    /// <summary>当前实例；未初始化时为 null（LogScope 会静默）。</summary>
    public static LogService? Current { get; private set; }

    static bool _ready;

    /// <summary>创建 Serilog 双 sink。可重复调用，第二次起忽略。</summary>
    public static void Init(string logDir)
    {
        if (_ready) return;
        _ready = true;

        try
        {
            Directory.CreateDirectory(logDir);
            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Debug()
                .Enrich.WithProperty("app", "laplacehub")
                .WriteTo.File(
                    Path.Combine(logDir, "runtime-.log"),
                    rollingInterval: RollingInterval.Day,
                    retainedFileCountLimit: 14,
                    fileSizeLimitBytes: 8 * 1024 * 1024,
                    rollOnFileSizeLimit: true,
                    shared: true,
                    encoding: new UTF8Encoding(true),
                    outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss} [{Level:u3}] {Message:lj}{NewLine}")
                .WriteTo.File(
                    new CompactJsonFormatter(),
                    Path.Combine(logDir, "app-.jsonl"),
                    rollingInterval: RollingInterval.Day,
                    retainedFileCountLimit: 14,
                    fileSizeLimitBytes: 32 * 1024 * 1024,
                    rollOnFileSizeLimit: true,
                    shared: true)
                .CreateLogger();
        }
        catch
        {
            // 日志初始化失败不能影响主流程；后续调用走 SilentLogger
        }
    }

    public LogService() => Current ??= this;

    public void Update(LauncherLogLevel level, string code, string message) =>
        Write(level switch
        {
            LauncherLogLevel.Warn => LogLevel.Warning,
            LauncherLogLevel.Error => LogLevel.Error,
            LauncherLogLevel.Success => LogLevel.Success,
            _ => LogLevel.Info
        }, message, code);

    public void Info(string text, string? en = null) => Write(LogLevel.Info, text, null, en);

    public void Success(string text, string? en = null) => Write(LogLevel.Success, text, null, en);

    public void Warn(string text, string? code = null, string? en = null) =>
        Write(LogLevel.Warning, text, code ?? "LOG-0100", en);

    public void Error(string text, string? code = null, string? en = null) =>
        Write(LogLevel.Error, text, code ?? "LOG-0200", en);

    public void Write(LogLevel level, string text, string? code = null, string? en = null)
    {
        var entry = new LogEntry(DateTime.Now, level, DiagnosticsService.Redact(DiagnosticsService.CleanLog(text)), code, en is null ? null : DiagnosticsService.Redact(DiagnosticsService.CleanLog(en)));
        if (DownloadJournal.Current is { } transfer)
        {
            transfer.Add(entry);
            return;
        }
        ToSerilog(entry);

        void Add()
        {
            Entries.Add(entry);
            while (Entries.Count > Capacity) Entries.RemoveAt(0);
            Added?.Invoke(entry);
        }

        var app = Application.Current;
        if (app is null || app.Dispatcher.CheckAccess()) Add();
        else app.Dispatcher.BeginInvoke(Add);
    }

    public void Clear()
    {
        void Do() { Entries.Clear(); }
        var app = Application.Current;
        if (app is null || app.Dispatcher.CheckAccess()) Do();
        else app.Dispatcher.BeginInvoke(Do);
    }

    static void ToSerilog(LogEntry e)
    {
        if (!_ready) return;

        var message = (string.IsNullOrWhiteSpace(e.Code) ? "" : $"[{e.Code}] ") + e.Text +
                      (string.IsNullOrWhiteSpace(e.TextEn) ? "" : "  // " + e.TextEn);
        var level = e.Level switch
        {
            LogLevel.Success => LogEventLevel.Information,
            LogLevel.Warning => LogEventLevel.Warning,
            LogLevel.Error => LogEventLevel.Error,
            _ => LogEventLevel.Information
        };

        try { Log.Write(level, message); }
        catch { /* ignore: 落盘失败不能反向影响业务 */ }
    }

    // ---------------------------------------------------------------- 导出

    /// <summary>磁盘里的一行：时间 级别 [错误码] 说明 // English（导出/测试用）。</summary>
    public static string FormatLine(LogEntry e)
    {
        var sb = new StringBuilder();
        // Time 为 default = 这一行本来没有时间戳（console.log 里的响应体续行）。
        // 留空列宽而不是填 DateTime.Now —— 导出件是拿去对时间线的，编一个时间比缺更糟。
        sb.Append(e.Time == default ? "                   " : e.Time.ToString("yyyy-MM-dd HH:mm:ss"));
        sb.Append(" [").Append(e.LevelText).Append(']');
        if (!string.IsNullOrWhiteSpace(e.Code)) sb.Append(" [").Append(e.Code).Append(']');
        sb.Append(' ').Append(e.Text);
        if (!string.IsNullOrWhiteSpace(e.TextEn)) sb.Append("  // ").Append(e.TextEn);
        return sb.ToString();
    }

    /// <summary>导出为纯文本日志（给人看、给外面贴）。</summary>
    public static string ToText(IEnumerable<LogEntry> entries, string? title = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Laplacehub 日志");
        sb.AppendLine($"版本 {SelfUpdateChecker.CurrentVersion} · 导出 {DateTime.Now:yyyy-MM-dd HH:mm:ss} · {Environment.OSVersion}");
        if (!string.IsNullOrWhiteSpace(title)) sb.AppendLine(title);
        sb.AppendLine(new string('-', 64));
        foreach (var e in entries) sb.AppendLine(FormatLine(e));
        return sb.ToString();
    }

    /// <summary>导出为 CSV（UTF-8 BOM，Excel 直接打开不乱码）。</summary>
    public static string ToCsv(IEnumerable<LogEntry> entries)
    {
        var sb = new StringBuilder();
        sb.AppendLine("时间,级别,错误码,说明,English");
        foreach (var e in entries)
            sb.AppendLine(string.Join(",", Csv(e.Time == default ? "" : e.Time.ToString("yyyy-MM-dd HH:mm:ss")), Csv(e.LevelText),
                Csv(e.CodeText), Csv(e.Text), Csv(e.TextEnText)));
        return sb.ToString();
    }

    static string Csv(string? s)
    {
        s ??= "";
        return s.Contains(',') || s.Contains('"') || s.Contains('\n')
            ? "\"" + s.Replace("\"", "\"\"") + "\""
            : s;
    }
}
