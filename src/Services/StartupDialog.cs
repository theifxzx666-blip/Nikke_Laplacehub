using System.Windows;

namespace Laplacehub.Services;

/// <summary>主题和依赖容器尚未就绪时的原生提示。已加载页面使用 IDialogService。</summary>
internal static class StartupDialog
{
    internal static bool Confirm(string title, string text) =>
        MessageBox.Show(text, title, MessageBoxButton.YesNo,
            MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    internal static void Info(string title, string text) =>
        MessageBox.Show(text, title, MessageBoxButton.OK, MessageBoxImage.Information);

    internal static void Error(string title, string text) =>
        MessageBox.Show(text, title, MessageBoxButton.OK, MessageBoxImage.Error);
}
