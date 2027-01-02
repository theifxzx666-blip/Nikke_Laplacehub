using System.Collections.Concurrent;
using Laplacehub.Services;

namespace Laplacehub.Core;

public enum JobKind { Client, Server, Self, EnvCheck, Check, Launch, UpdateAll }

/// <summary>一次任务的收尾记录（B15：诊断页展示最近 Job）。</summary>
public sealed record JobRecord(DateTime StartedAt, string Title, JobKind Kind, double Seconds, int Percent, bool Canceled, bool Failed = false) { public bool IsDownload { get; init; } }

/// <summary>
/// 一次长任务的句柄：进度、当前步骤、取消令牌、耗时。
/// 所有界面控件只订阅它，不再各自维护 bool/进度条状态。
/// </summary>
public sealed class JobHandle : IDisposable, IProgress<SelfUpdateProgress>
{
    readonly CancellationTokenSource _cts = new();
    bool _ended;

    // 速率用「上一次回报」的差分算，再做 0.7/0.3 平滑：
    // 下载器的进度回调间隔不固定，瞬时值抖得厉害，直接显示会一秒 8MB 一秒 300KB。
    long _lastReceived;
    DateTime _lastReportAt = DateTime.MinValue;

    internal JobHandle(JobKind kind, string title) => (Kind, Title) = (kind, title);

    internal DownloadJournal? Download { get; set; }
    internal bool Failed { get; set; }
    internal void Fail() => Failed = true;
    internal IDisposable RouteDownload() => Download!.Bind();
    public JobKind Kind { get; }
    public string Title { get; }
    public Guid Id { get; } = Guid.NewGuid();
    public DateTime StartedAt { get; } = DateTime.Now;
    public CancellationToken Token => _cts.Token;
    public int Percent { get; private set; }
    public string? Step { get; private set; }
    public bool Canceled { get; private set; }

    /// <summary>本任务已收字节 / 总字节（下载类任务才有，0 表示未知）。</summary>
    public long Received { get; private set; }
    public long Total { get; private set; }

    /// <summary>平滑后的传输速率（字节/秒）；非下载任务保持 0。</summary>
    public double BytesPerSec { get; private set; }

    /// <summary>按当前速率算的剩余时间；总大小未知或速率为 0 时为 null。</summary>
    public TimeSpan? Eta { get; private set; }

    public TimeSpan Elapsed => DateTime.Now - StartedAt;

    public void Report(SelfUpdateProgress p)
    {
        if (_ended || Canceled || Failed) return;
        var now = DateTime.Now;
        Received = p.Received;
        Total = p.Total;

        if (_lastReportAt != DateTime.MinValue && p.Received > _lastReceived)
        {
            var dt = (now - _lastReportAt).TotalSeconds;
            if (dt >= 0.05)
            {
                var instant = (p.Received - _lastReceived) / dt;
                BytesPerSec = BytesPerSec <= 0 ? instant : BytesPerSec * 0.7 + instant * 0.3;
                if (Total > 0 && BytesPerSec > 0)
                    Eta = TimeSpan.FromSeconds(Math.Max(0, (Total - p.Received) / BytesPerSec));
            }
        }

        _lastReceived = p.Received;
        _lastReportAt = now;

        Report(p.Fraction * 100, null);
    }

    public void Report(double percent, string? step = null)
    {
        if (_ended || Canceled || Failed) return;
        Percent = Math.Clamp((int)Math.Round(percent), 0, 100);
        if (!string.IsNullOrWhiteSpace(step)) Step = step;
        JobManager.Notify();
    }

    public void SetStep(string step)
    {
        if (_ended || Canceled || Failed) return;
        if (Step != step && Download is { } journal) journal.NoteStep(step);
        Step = step;
        JobManager.Notify();
    }

    public void Cancel()
    {
        if (_ended || Canceled || Download?.Ended == true) return;
        Canceled = true;
        try { _cts.Cancel(); } catch { /* ignore: 已释放 */ }
        if (Download != null) Download.Note("已请求取消，等待当前步骤结束", LogLevel.Warning);
        else LogService.Current?.Warn($"JOB-0100 已请求取消：{Title}", "JOB-0100", "job canceled");
    }

    public void Dispose()
    {
        if (_ended) return;
        _ended = true;
        JobManager.End(this);
        try { _cts.Dispose(); } catch { /* ignore: 已释放 */ }
    }
}

/// <summary>
/// 任务管理器：同一种任务同时只允许一个（单飞），不同类型可并行；提供取消与变更通知。
/// 这是 I3 的底座：更新页、启动页、体检都从这里拿句柄，按钮状态由 <see cref="Changed"/> 派生。
/// </summary>
public static class JobManager
{
    static readonly object Gate = new();
    static readonly Dictionary<JobKind, JobHandle> Running = new();
    static readonly List<JobRecord> HistoryList = new();

    /// <summary>最近 50 条任务（新的在前）。</summary>
    public static IReadOnlyList<JobRecord> History
    {
        get { lock (Gate) return HistoryList.ToArray(); }
    }

    public static event Action? Changed;

    public static bool TryStart(JobKind kind, string title, out JobHandle handle, bool download = false)
    {
        lock (Gate)
        {
            if (Running.TryGetValue(kind, out var existing))
            {
                handle = existing;
                return false;
            }

            foreach (var active in Running.Values)
            {
                if (kind is JobKind.UpdateAll or JobKind.Self || active.Kind is JobKind.UpdateAll or JobKind.Self ||
                    (kind == JobKind.Launch && active.Kind is JobKind.Client or JobKind.Server or JobKind.Check) ||
                    (active.Kind == JobKind.Launch && kind is JobKind.Client or JobKind.Server or JobKind.Check) ||
                    (kind == JobKind.Check && active.Kind is JobKind.Client or JobKind.Server) ||
                    (active.Kind == JobKind.Check && kind is JobKind.Client or JobKind.Server))
                {
                    handle = active;
                    return false;
                }
            }

            handle = new JobHandle(kind, title);
            Running[kind] = handle;
        }

        if (download || kind is JobKind.Client or JobKind.Server or JobKind.Self or JobKind.UpdateAll)
            handle.Download = new DownloadJournal(handle, System.Windows.Application.Current is App ? DownloadJournal.Folder : null);
        else LogService.Current?.Info($"JOB-0001 开始：{title}", "job started");
        Notify();
        return true;
    }

    public static JobHandle? Current(JobKind kind)
    {
        lock (Gate) return Running.TryGetValue(kind, out var h) ? h : null;
    }

    public static bool LaunchBlocked
    {
        get { lock (Gate) return Running.Keys.Any(k => k != JobKind.EnvCheck); }
    }

    public static bool IsRunning(JobKind kind) => Current(kind) is not null;

    /// <summary>
    /// 下载管理器只显示一个任务：取启动最早的那个。
    /// 不同类型允许并行（客户端下载 + 服务端检查），但并排两条进度条就是 12-13 反馈里
    /// 「进度条挤在同一位置、语义串台」的来源，其余任务只报个数。
    /// </summary>
    public static JobHandle? Primary(bool downloadsOnly = false)
    {
        lock (Gate)
        {
            JobHandle? first = null;
            foreach (var h in Running.Values)
            {
                if (downloadsOnly && h.Download is null) continue;
                if (first is null || h.StartedAt < first.StartedAt) first = h;
            }
            return first;
        }
    }

    public static int RunningCount
    {
        get { lock (Gate) return Running.Count; }
    }

    public static void Cancel(JobKind kind) => Current(kind)?.Cancel();

    public static void CancelAll()
    {
        foreach (var kind in Enum.GetValues<JobKind>()) Cancel(kind);
    }

    internal static void End(JobHandle handle)
    {
        lock (Gate)
        {
            if (Running.TryGetValue(handle.Kind, out var current) && ReferenceEquals(current, handle))
                Running.Remove(handle.Kind);
        }

        var seconds = handle.Elapsed.TotalSeconds;
        if (handle.Download is { } transfer)
        {
            transfer.Finish(handle.Failed ? "失败" : handle.Canceled ? "已取消" : "已完成");
        }
        lock (Gate)
        {
            HistoryList.Insert(0, new JobRecord(handle.StartedAt, handle.Title, handle.Kind, seconds, handle.Percent, handle.Canceled, handle.Failed) { IsDownload = handle.Download != null });
            if (HistoryList.Count > 50) HistoryList.RemoveAt(HistoryList.Count - 1);
        }
        if (handle.Download is null) MetricsStore.Record("job." + handle.Kind, seconds * 1000, !handle.Canceled && !handle.Failed, handle.Title);

        if (handle.Download is null) LogService.Current?.Info(
            $"JOB-0002 结束：{handle.Title}（{handle.Percent}% · {seconds:0.0}s{(handle.Failed ? " · 失败" : handle.Canceled ? " · 已取消" : "")}）",
            "job finished");
        Notify();
    }

    internal static void Notify()
    {
        var evt = Changed;
        if (evt is null) return;

        var app = System.Windows.Application.Current;
        if (app is null || app.Dispatcher.CheckAccess()) evt();
        else app.Dispatcher.BeginInvoke(evt);
    }
}
