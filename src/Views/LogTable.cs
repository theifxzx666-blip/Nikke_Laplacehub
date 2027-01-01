using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Data;
using System.Windows.Media;
using Laplacehub.Core;

namespace Laplacehub.Views;

/// <summary>
/// 日志表格：时间 / 级别 / 错误码 / 说明 / English 五列。
/// 级别用颜色区分（信息灰、成功绿、警告黄、错误红），错误码走等宽字体，方便一眼扫。
/// 用 ListBox + 行模板而不是 DataGrid：行高固定、虚拟化滚动不卡，也不依赖第三方表格样式。
/// </summary>
public sealed class LogTable : ListBox
{
    internal bool ScrollPending { get; set; }
    public LogTable()
    {
        IsVisibleChanged += (_, _) => { if (IsVisible) LogPanel.StickyScroll(this); };
        Background = Brushes.Transparent;
        BorderThickness = new Thickness(0);
        FontSize = UiMetrics.F11_5;
        ScrollViewer.SetHorizontalScrollBarVisibility(this, ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetIsVirtualizing(this, true);
        VirtualizingPanel.SetVirtualizationMode(this, VirtualizationMode.Recycling);

        ItemContainerStyle = new Style(typeof(ListBoxItem))
        {
            Setters =
            {
                new Setter(MinHeightProperty, 22d),
                new Setter(PaddingProperty, new Thickness(2, 0, 2, 0)),
                new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch),
                new Setter(BackgroundProperty, Brushes.Transparent),
                new Setter(BorderThicknessProperty, new Thickness(0)),
                new Setter(FocusableProperty, true)
            }
        };

        VirtualizingPanel.SetScrollUnit(this, ScrollUnit.Pixel);
        SelectionMode = SelectionMode.Extended;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.C && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                CopySelected();
                e.Handled = true;
            }
        };
        ContextMenu = new ContextMenu();
        var copySelected = new MenuItem { Header = "复制选中" };
        copySelected.Click += (_, _) => CopySelected();
        var copyAll = new MenuItem { Header = "复制全部" };
        copyAll.Click += (_, _) => CopyAll();
        ContextMenu.Items.Add(copySelected);
        ContextMenu.Items.Add(copyAll);

        ItemTemplate = BuildTemplate();
    }

    void CopySelected()
    {
        var entries = SelectedItems.Cast<object>().OfType<Laplacehub.Core.LogEntry>().ToList();
        if (entries.Count == 0) { CopyAll(); return; }
        Copy(entries);
    }

    void CopyAll()
    {
        var entries = Items.Cast<object>().OfType<Laplacehub.Core.LogEntry>().ToList();
        if (entries.Count == 0) return;
        Copy(entries);
    }

    static void Copy(IEnumerable<Laplacehub.Core.LogEntry> entries)
    {
        try
        {
            var sb = new System.Text.StringBuilder();
            foreach (var e in entries) sb.AppendLine($"{e.Time:HH:mm:ss} [{e.LevelText}] {e.Text}");
            Clipboard.SetText(sb.ToString());
        }
        catch { /* ignore: 剪贴板被占用时忽略 */ }
    }
    static DataTemplate BuildTemplate()
    {
        var grid = new FrameworkElementFactory(typeof(Grid));
        // 行级前景色跟随主题：普通级别的文字不再由转换器给固定画刷，靠这里继承
        grid.SetValue(System.Windows.Documents.TextElement.ForegroundProperty, new DynamicResourceExtension("TextPrimaryBrush"));
        AddColumn(grid, 62);
        AddColumn(grid, 42);
        AddColumn(grid, 78);
        AddColumn(grid, -1);   // 星号列
        AddColumn(grid, 160);

        grid.AppendChild(Cell(0, nameof(LogEntry.TimeText), "TextSecondaryBrush", mono: true));
        grid.AppendChild(Cell(1, nameof(LogEntry.LevelText), "LogInfoBrush", levelColor: true));
        grid.AppendChild(Cell(2, nameof(LogEntry.CodeText), "TextSecondaryBrush", mono: true));
        grid.AppendChild(Cell(3, nameof(LogEntry.DisplayText), "TextPrimaryBrush", levelColor: true));
        grid.AppendChild(Cell(4, nameof(LogEntry.TextEnText), "TextTertiaryBrush"));
        return new DataTemplate { VisualTree = grid };
    }

    static void AddColumn(FrameworkElementFactory grid, double width)
    {
        var cd = new FrameworkElementFactory(typeof(ColumnDefinition));
        cd.SetValue(ColumnDefinition.WidthProperty,
            width < 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(width));
        grid.AppendChild(cd);
    }

    static FrameworkElementFactory Cell(int column, string path, string brushKey,
        bool mono = false, bool levelColor = false)
    {
        var tb = new FrameworkElementFactory(typeof(TextBlock));
        tb.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
        tb.SetValue(TextBlock.MarginProperty, new Thickness(0, 1, 10, 1));
        tb.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        tb.SetValue(TextBlock.TextWrappingProperty, TextWrapping.NoWrap);
        tb.SetValue(Grid.ColumnProperty, column);

        if (mono)
        {
            tb.SetValue(TextBlock.FontFamilyProperty, new FontFamily("Consolas"));
            tb.SetValue(TextBlock.FontSizeProperty, 11.0);
        }

        tb.SetBinding(TextBlock.TextProperty, new Binding(path));
        tb.SetBinding(TextBlock.ToolTipProperty, new Binding(path));

        // 默认前景色放进 Style.Setter（不能写成本地值）——本地值优先级高于 DataTrigger，
        // 写本地值的话级别色永远不会生效。
        var style = new Style(typeof(TextBlock));
        style.Setters.Add(new Setter(TextBlock.ForegroundProperty, new DynamicResourceExtension(brushKey)));

        if (levelColor)
        {
            tb.SetValue(TextBlock.FontWeightProperty,
                path == nameof(LogEntry.LevelText) ? FontWeights.SemiBold : FontWeights.Normal);
            style.Triggers.Add(Trigger(LogLevel.Success, "LogSuccessBrush"));
            style.Triggers.Add(Trigger(LogLevel.Warning, "LogWarningBrush"));
            style.Triggers.Add(Trigger(LogLevel.Error, "LogErrorBrush"));
        style.Triggers.Add(Trigger(LogLevel.Debug, "TextTertiaryBrush"));
        }

        tb.SetValue(FrameworkElement.StyleProperty, style);
        return tb;
    }

    static DataTrigger Trigger(LogLevel level, string brushKey) => new()
    {
        Binding = new Binding(nameof(LogEntry.Level)),
        Value = level,
        Setters =
        {
            new Setter(TextBlock.ForegroundProperty, new DynamicResourceExtension(brushKey))
        }
    };
}

/// <summary>LogLevel → 颜色。所有日志表格共用这一套，别各写一份。</summary>
public sealed class LevelBrushConverter : IValueConverter
{
    public static readonly LevelBrushConverter Instance = new();

    public static readonly SolidColorBrush Normal = Frozen(Laplacehub.Services.ThemeService.LogNormal);
    static readonly SolidColorBrush Success = Frozen(Laplacehub.Services.ThemeService.LogOk);
    static readonly SolidColorBrush Warning = Frozen(Laplacehub.Services.ThemeService.LogWarn);
    static readonly SolidColorBrush Error = Frozen(Laplacehub.Services.ThemeService.LogBad);

    static SolidColorBrush Frozen(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is LogLevel lv
            ? lv switch
            {
                LogLevel.Success => Success,
                LogLevel.Warning => Warning,
                LogLevel.Error => Error,
                // 普通级别不返回固定画刷，交回继承（跟随主题，浅色下才会是深字）
                _ => DependencyProperty.UnsetValue
            }
            : Normal;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>把操作记录投影成日志行，启动页第三个 Tab 与日志表复用同一套列。</summary>
public static class OpLogProjection
{
    public static ObservableCollection<OpRow> ToRows()
    {
        var list = new ObservableCollection<OpRow>();
        foreach (var r in OpLog.Items)
            list.Add(new OpRow(r.Time, r.Action, r.Ok ? LogLevel.Success : LogLevel.Error, r.Detail));
        return list;
    }
}

/// <summary>
/// 操作记录的一行。属性名刻意与 <see cref="LogEntry"/> 对齐（TimeText/LevelText/CodeText/Text/TextEnText），
/// 这样两套数据共用同一个行模板。
/// </summary>
public sealed record OpRow(DateTime Time, string Action, LogLevel Level, string Detail)
{
    public string TimeText => Time.ToString("HH:mm:ss");
    public string LevelText => Level == LogLevel.Success ? "成功" : "失败";
    public string CodeText => "—";
    public string Text => string.IsNullOrWhiteSpace(Detail) ? Action : $"{Action}：{Detail}";
    public string DisplayText => Text;
    public string TextEnText => "";
}
