using System.Collections.Concurrent;
using Laplacehub.Services;

namespace Laplacehub.Core;

public enum JobKind { Client, Server, Self, EnvCheck, Check, Launch }

/// <summary>
/// 一次长任务的句柄：进度、当前步骤、取消令牌、耗时。
/// 所有界面控件只订阅它，不再各自维护 bool/进度条状态。
/// </summary>
public sealed class JobHandle : IDisposable, IProgress<SelfUpdateProgress>
{
    readonly CancellationTokenSource _cts = new();
    bool _ended;

    internal JobHandle(JobKind kind, string title) => (Kind, Title) = (kind, title);

    public JobKind Kind { get; }
    public string Title { get; }
    public Guid Id { get; } = Guid.NewGuid();
    public DateTime StartedAt { get; } = DateTime.Now;
    public CancellationToken Token => _cts.Token;
    public int Percent { get; private set; }
    public string? Step { get; private set; }
    public bool Canceled { get; private set; }

    public TimeSpan Elapsed => DateTime.Now - StartedAt;

    public void Report(SelfUpdateProgress p) => Report(p.Fraction * 100, null);

    public void Report(double percent, string? step = null)
    {
        Percent = Math.Clamp((int)Math.Round(percent), 0, 100);
        if (!string.IsNullOrWhiteSpace(step)) Step = step;
        JobManager.Notify();
    }

    public void SetStep(string step)
    {
        Step = step;
        JobManager.Notify();
    }

    public void Cancel()
    {
        Canceled = true;
        try { _cts.Cancel(); } catch { /* ignore: 已释放 */ }
        LogService.Current?.Warn($"JOB-0100 已请求取消：{Title}", "JOB-0100", "job canceled");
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

    public static event Action? Changed;

    public static bool TryStart(JobKind kind, string title, out JobHandle handle)
    {
        lock (Gate)
        {
            if (Running.TryGetValue(kind, out var existing))
            {
                handle = existing;
                return false;
            }

            handle = new JobHandle(kind, title);
            Running[kind] = handle;
        }

        LogService.Current?.Info($"JOB-0001 开始：{title}", "job started");
        Notify();
        return true;
    }

    public static JobHandle? Current(JobKind kind)
    {
        lock (Gate) return Running.TryGetValue(kind, out var h) ? h : null;
    }

    public static bool IsRunning(JobKind kind) => Current(kind) is not null;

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

        LogService.Current?.Info(
            $"JOB-0002 结束：{handle.Title}（{handle.Percent}% · {handle.Elapsed.TotalSeconds:0.0}s{(handle.Canceled ? " · 已取消" : "")}）",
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
