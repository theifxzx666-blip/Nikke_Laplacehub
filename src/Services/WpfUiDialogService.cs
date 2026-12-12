using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Laplacehub.Views;
using Wpf.Ui.Controls;

namespace Laplacehub.Services;

/// <summary>
/// 基于 WPF-UI ContentDialog 的弹窗实现：弹窗跟随主题、支持遮罩与键盘。
/// 没有可用宿主（例如独立 Window / 启动早期）时回退到 AppDialog，保证任何场景都有弹窗。
/// 调用方仍是同步语义（Confirm/Info/Error 返回 bool/void），内部用 DispatcherFrame 等结果，
/// 与原来的 MessageBox 调用点完全兼容。
/// </summary>
public sealed class WpfUiDialogService : IDialogService
{
    static ContentDialogHost? _host;

    /// <summary>ShellWindow 构造完成后注入宿主；主窗口关闭时应传 null。</summary>
    public static void Attach(ContentDialogHost? host) => _host = host;

    public bool Confirm(Window? owner, string title, string message, string yes = "是", string no = "否", bool danger = false)
    {
        if (!CanUseHost()) return AppDialog.Confirm(owner, title, message, yes, no, danger);

        var result = Show(title, message, yes, no);
        return result == ContentDialogResult.Primary;
    }

    public void Info(Window? owner, string title, string message, string ok = "知道了")
    {
        if (!CanUseHost()) { AppDialog.Info(owner, title, message, ok); return; }
        Show(title, message, ok, null);
    }

    public void Error(Window? owner, string title, string message, string ok = "知道了")
    {
        if (!CanUseHost()) { AppDialog.Error(owner, title, message, ok); return; }
        Show(title, message, ok, null);
    }

    static bool CanUseHost()
    {
        var app = Application.Current;
        return _host is { IsLoaded: true } &&
               app is not null &&
               app.Dispatcher.CheckAccess();
    }

    static ContentDialogResult Show(string title, string message, string primary, string? close)
    {
        var dlg = new ContentDialog(_host)
        {
            Title = title,
            Content = new System.Windows.Controls.TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 460
            },
            PrimaryButtonText = primary,
            CloseButtonText = string.IsNullOrWhiteSpace(close) ? string.Empty : close,
            DefaultButton = ContentDialogButton.Primary,
            DialogMaxWidth = 560
        };

        // 同步等待：PushFrame 让 UI 继续跑消息循环（与 MessageBox.Show 的阻塞语义一致）
        var frame = new DispatcherFrame();
        var result = ContentDialogResult.None;
        dlg.ShowAsync().ContinueWith(t =>
        {
            result = t.Status == TaskStatus.RanToCompletion ? t.Result : ContentDialogResult.None;
            frame.Continue = false;
        }, TaskScheduler.FromCurrentSynchronizationContext());

        Dispatcher.PushFrame(frame);
        return result;
    }
}
