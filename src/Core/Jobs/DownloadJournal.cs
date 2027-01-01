using Laplacehub.Services;

namespace Laplacehub.Core;

/// <summary>一次传输一份记录。作用域随异步调用链流动，不影响并行任务和普通日志。</summary>
internal sealed class DownloadJournal
{
    static readonly AsyncLocal<DownloadJournal?> Active = new();
    static readonly List<DownloadJournal> Sessions = [];
    readonly Queue<LogEntry> _entries = new();
    readonly string? _file;
    internal static string Folder => Path.Combine(ConfigStore.LogDir, "downloads");
    internal static DownloadJournal? Current => Active.Value;
    internal static DownloadJournal[] Recent
    {
        get { lock (Sessions) return Sessions.OrderBy(x => x.Ended).ThenByDescending(x => x.Job.StartedAt).ToArray(); }
    }

    internal JobHandle Job { get; }
    internal bool Ended { get; private set; }
    internal string? Result { get; private set; }
    internal string Status => Result ?? (Job.Canceled ? "取消中" : "进行中");
    internal string? FileError { get; private set; }
    internal int Revision { get; private set; }
    internal (int Revision, LogEntry[] Lines) Snapshot() { lock (_entries) return (Revision, _entries.ToArray()); }

    internal DownloadJournal(JobHandle job, string? folder)
    {
        Job = job;
        if (folder != null)
            _file = Path.Combine(folder, $"{job.StartedAt:yyyyMMdd-HHmmss}-{job.Kind}-{job.Id:N}.log");
        lock (Sessions)
        {
            Sessions.Insert(0, this);
            int oldest = Sessions.FindLastIndex(x => x.Ended);
            if (Sessions.Count > 50 && oldest >= 0) Sessions.RemoveAt(oldest);
        }
        Note("开始 · " + job.Title);
    }

    internal IDisposable Bind()
    {
        var previous = Active.Value;
        Active.Value = this;
        return new Scope(previous);
    }

    sealed class Scope(DownloadJournal? previous) : IDisposable
    {
        public void Dispose() => Active.Value = previous;
    }

    internal void NoteStep(string step)
    {
        lock (_entries)
            if (_entries.LastOrDefault()?.Text != step) Note(step);
    }

    internal void Note(string text, LogLevel level = LogLevel.Info) =>
        Add(new LogEntry(DateTime.Now, level, DiagnosticsService.Redact(DiagnosticsService.CleanLog(text))));

    internal void Add(LogEntry entry)
    {
        lock (_entries)
        {
            if (Ended) return;
            _entries.Enqueue(entry);
            if (_entries.Count > 500) _entries.Dequeue();
            Revision++;
            if (_file == null || FileError != null) return;
            try
            {
                if (Revision == 1) Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
                File.AppendAllText(_file, LogService.FormatLine(entry) + Environment.NewLine);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                FileError = "日志文件不可写，本次记录仅保留在窗口中。";
            }
        }
    }

    internal void Finish(string result)
    {
        lock (_entries)
        {
            if (Ended) return;
            Result = result;
            Note($"{Job.Title} · {result} · 耗时 {Job.Elapsed.TotalSeconds:0.0} 秒",
                result == "失败" ? LogLevel.Error : result == "已取消" ? LogLevel.Warning : LogLevel.Success);
            Ended = true;
        }
    }
}
