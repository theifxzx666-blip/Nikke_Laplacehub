using System.Windows;
using Laplacehub.Views;

namespace Laplacehub.Services;

/// <summary>
/// 弹窗抽象：页面只依赖它，不再直接 `MessageBox.Show`。
/// 实现目前是 AppDialog（深色主题卡片）；后续换 WPF-UI ContentDialog 时只改实现。
/// </summary>
public interface IDialogService
{
    bool Confirm(Window? owner, string title, string message, string yes = "是", string no = "否", bool danger = false);
    void Info(Window? owner, string title, string message, string ok = "知道了");
    void Error(Window? owner, string title, string message, string ok = "知道了");
}

public sealed class DialogService : IDialogService
{
    public bool Confirm(Window? owner, string title, string message, string yes = "是", string no = "否", bool danger = false)
        => AppDialog.Confirm(owner, title, message, yes, no, danger);

    public void Info(Window? owner, string title, string message, string ok = "知道了")
        => AppDialog.Info(owner, title, message, ok);

    public void Error(Window? owner, string title, string message, string ok = "知道了")
        => AppDialog.Error(owner, title, message, ok);
}
