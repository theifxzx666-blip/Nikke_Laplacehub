using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using Laplacehub.Core;

namespace Laplacehub.Views;

/// <summary>日志级别 → 文本颜色。深色主题下的可读配色。</summary>
public sealed class LogLevelToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush Info = Freeze("#C9C9D1");
    private static readonly SolidColorBrush Success = Freeze("#6BE39A");
    private static readonly SolidColorBrush Warning = Freeze("#F0C674");
    private static readonly SolidColorBrush Error = Freeze("#FF8A8A");

    private static SolidColorBrush Freeze(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is LogLevel lv ? lv switch
        {
            LogLevel.Success => Success,
            LogLevel.Warning => Warning,
            LogLevel.Error => Error,
            _ => Info
        } : Info;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>bool → Visibility（true = Visible）。</summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is System.Windows.Visibility.Visible;
}

/// <summary>bool → Visibility（true = Collapsed），用于「登录后隐藏登录页」这类反向场景。</summary>
public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
