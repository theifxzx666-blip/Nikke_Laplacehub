using System.Collections.ObjectModel;

namespace Laplacehub.Core;

/// <summary>一次用户操作的结果（玩私服 / 玩官服 / 一键体检 / 更新 …）。</summary>
public sealed record OpRecord(DateTime Time, string Action, bool Ok, string Detail, double ElapsedSeconds = 0)
{
    public string TimeText => Time.ToString("HH:mm:ss");
    public string ResultText => Ok ? "成功" : "失败";
    public string DurationText => ElapsedSeconds <= 0 ? "" : $"{ElapsedSeconds:0.0}s";
}

/// <summary>
/// 「上次操作结果」不再是一个字符串，而是一串记录 —— 启动页的第三个 Tab 就是它。
/// 只留最近 50 条，切页不丢，重启清空（要跨会话看历史就去看 runtime.log）。
/// </summary>
public static class OpLog
{
    public static ObservableCollection<OpRecord> Items { get; } = [];

    public static event Action? Added;

    public static void Add(string action, bool ok, string detail, double elapsedSeconds = 0)
    {
        var rec = new OpRecord(DateTime.Now, action, ok, detail, elapsedSeconds);

        void Do()
        {
            Items.Add(rec);
            while (Items.Count > 50) Items.RemoveAt(0);
            Added?.Invoke();
        }

        var app = System.Windows.Application.Current;
        if (app is null || app.Dispatcher.CheckAccess()) Do();
        else app.Dispatcher.BeginInvoke(Do);
    }

    public static OpRecord? Last => Items.Count == 0 ? null : Items[^1];
}
