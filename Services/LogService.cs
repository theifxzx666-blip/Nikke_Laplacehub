using System.Windows;
using NikkeGm.Core;

namespace NikkeGm.Services;

/// <summary>
/// 全局日志。任何 UI 线程外写日志都会自动切回 UI 线程，避免跨线程修改集合异常。
/// </summary>
public sealed class LogService
{
    public ObservableCollection<LogEntry> Entries { get; } = [];

    public event Action<LogEntry>? Added;

    public void Info(string text) => Write(LogLevel.Info, text);
    public void Success(string text) => Write(LogLevel.Success, text);
    public void Warn(string text) => Write(LogLevel.Warning, text);
    public void Error(string text) => Write(LogLevel.Error, text);

    public void Write(LogLevel level, string text)
    {
        var entry = new LogEntry(DateTime.Now, level, text);

        void Add()
        {
            Entries.Add(entry);
            // 只保留最近 800 条，防止长时间运行内存膨胀
            while (Entries.Count > 800) Entries.RemoveAt(0);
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
}
