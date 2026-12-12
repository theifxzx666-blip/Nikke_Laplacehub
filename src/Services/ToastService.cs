using System.Windows;
using Wpf.Ui.Controls;

namespace Laplacehub.Services;

/// <summary>轻提示（右下角 Snackbar）。没有宿主时静默丢弃，不阻断主流程。</summary>
public interface IToastService
{
    void Show(string title, string message);
    void Error(string title, string message);
}

public sealed class ToastService : IToastService
{
    static SnackbarPresenter? _presenter;
    static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(4);

    /// <summary>ShellWindow 构造后注入；关闭时传 null。</summary>
    public static void Attach(SnackbarPresenter? presenter) => _presenter = presenter;

    public void Show(string title, string message) => ShowCore(title, message, ControlAppearance.Success);
    public void Error(string title, string message) => ShowCore(title, message, ControlAppearance.Danger);

    static void ShowCore(string title, string message, ControlAppearance appearance)
    {
        var presenter = _presenter;
        if (presenter is null) return;

        var app = Application.Current;
        if (app is null) return;

        app.Dispatcher.BeginInvoke(() =>
        {
            try
            {
                var snack = new Snackbar(presenter)
                {
                    Title = title,
                    Content = message,
                    Timeout = DefaultTimeout,
                    Appearance = appearance
                };
                snack.Show();
            }
            catch { /* ignore: 提示失败不影响主流程 */ }
        });
    }
}
