using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Laplacehub.Core;
using Laplacehub.Services;

namespace Laplacehub.Views;

public sealed partial class UpdatePage
{
    /// <summary>一个可渲染的按钮：文案 + 语义分组 + 执行体。分组决定长什么样，见 <see cref="StatusActionKind"/>。</summary>
    readonly record struct ActionSpec(string Text, StatusActionKind Kind, Func<Task> Action, bool Danger);

    static ActionSpec Primary(string text, Func<Task> action) => new(text, StatusActionKind.Primary, action, false);
    static ActionSpec Repair(string text, Func<Task> action) => new(text, StatusActionKind.Repair, action, false);

    /// <summary>低频 / 破坏性动作：收进「更多」菜单，菜单里危险项标红字（不标红底，红底会跟失败抢注意力）。</summary>
    static ActionSpec Quiet(string text, Func<Task> action, bool danger = false) => new(text, StatusActionKind.Quiet, action, danger);

    /// <summary>内联文字按钮：只给「失败现场必须看得见」的那一两个（如「复制诊断」），不要当普通次级按钮用。</summary>
    static ActionSpec Ghost(string text, Func<Task> action, bool danger = false) => new(text, StatusActionKind.Ghost, action, danger);

    /// <summary>右面板的四节之一：卡片本身 + 往里塞内容的面板。§1 没有节标题，其余三节有。</summary>
    sealed class SectionBox
    {
        public required Border Card { get; init; }
        public required StackPanel Body { get; init; }
    }

    /// <summary>§2 的列容器。窗口变窄时靠它从 4 列降成 2×2（见 <see cref="FitStatColumns"/>）。</summary>
    readonly List<UniformGrid> _statGrids = [];

    /// <summary>§4「最近日志」的宿主；运行期回报日志就改这里最后一行，不重建整页。</summary>
    StackPanel? _logHost;

    /// <summary>
    /// 加一节。§1 传 null（hero 自己画标题行），§2/§3/§4 传节名 + 右侧层级提示。
    /// 卡片用 CardBg/CardBorder 资源引用而不是快照：切主题时页会重建，但快照刷子仍会留在旧对象上。
    /// </summary>
    SectionBox AddSection(string? title, string? hint = null)
    {
        var body = new StackPanel();
        var card = new Border
        {
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(UiMetrics.R12),
            Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 0, 0, 16)
        };
        card.SetResourceReference(Border.BackgroundProperty, "CardBg");
        card.SetResourceReference(Border.BorderBrushProperty, "CardBorder");

        var inner = new StackPanel();
        if (title is not null)
        {
            var head = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var label = new TextBlock
            {
                Text = title, FontSize = UiMetrics.F11, FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiaryBrush");
            head.Children.Add(label);

            var line = new Border
            {
                Height = 1, Margin = new Thickness(10, 0, 10, 0), Opacity = 0.55,
                VerticalAlignment = VerticalAlignment.Center
            };
            line.SetResourceReference(Border.BackgroundProperty, "GlassBorder");
            Grid.SetColumn(line, 1);
            head.Children.Add(line);

            if (hint is not null)
            {
                var tip = new TextBlock
                {
                    Text = hint, FontSize = UiMetrics.F10_5, Opacity = 0.55,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(tip, 2);
                head.Children.Add(tip);
            }
            inner.Children.Add(head);
        }

        inner.Children.Add(body);
        card.Child = inner;
        _right.Children.Add(card);
        return new SectionBox { Card = card, Body = body };
    }

    /// <summary>§1 结论：组件名 + 大 pill + 一句话结论 + 时间与来源。</summary>
    void AddHero(string name, StatusChip chip, string conclusion, string meta)
    {
        var sec = AddSection(null);
        var top = new StackPanel { Orientation = Orientation.Horizontal };
        top.Children.Add(new TextBlock
        {
            Text = name, FontSize = UiMetrics.F15, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        var pill = Pill(chip, big: true);
        pill.Margin = new Thickness(10, 0, 0, 0);
        top.Children.Add(pill);
        sec.Body.Children.Add(top);

        sec.Body.Children.Add(new TextBlock
        {
            Text = conclusion, FontSize = UiMetrics.F13, TextWrapping = TextWrapping.Wrap,
            LineHeight = 20, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            Margin = new Thickness(0, 8, 0, 0)
        });

        if (!string.IsNullOrWhiteSpace(meta))
        {
            var m = new TextBlock
            {
                Text = meta, FontSize = UiMetrics.F11, Opacity = 0.7, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0)
            };
            m.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiaryBrush");
            sec.Body.Children.Add(m);
        }
    }

    /// <summary>状态 pill：圆点 6 + Caption 11 + 状态色 14% 底 + 状态色描边。文案由 StatusPresenter 给，这里只管画。</summary>
    Border Pill(StatusChip chip, bool big = false)
    {
        var tone = C(chip.Tone);
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 6, Height = 6, Fill = StatusBrush(tone),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0)
        });
        row.Children.Add(new TextBlock
        {
            Text = chip.Text, FontSize = big ? UiMetrics.F12 : UiMetrics.F11,
            Foreground = StatusBrush(tone), VerticalAlignment = VerticalAlignment.Center
        });
        return new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x24, tone.R, tone.G, tone.B)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, tone.R, tone.G, tone.B)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(UiMetrics.R6),
            Padding = new Thickness(big ? 9 : 7, big ? 3 : 1, big ? 9 : 7, big ? 3 : 1),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Child = row
        };
    }

    /// <summary>§2 关键数据：4 列（label / value）。列里只放「决定信不信这个结论」的数字，路径等追溯信息进 §4。</summary>
    void AddStats(SectionBox sec, params (string Key, string Value, bool Mono)[] stats)
    {
        var grid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 2, 0, 0) };
        foreach (var (key, value, mono) in stats)
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
            cell.Children.Add(new TextBlock { Text = key, FontSize = UiMetrics.F11, Opacity = 0.7 });
            var v = new TextBlock
            {
                Text = value,
                FontSize = mono ? UiMetrics.F12 : UiMetrics.F13,
                FontWeight = mono ? FontWeights.Normal : FontWeights.SemiBold,
                FontFamily = mono ? new FontFamily("Consolas") : new FontFamily("Microsoft YaHei UI"),
                Margin = new Thickness(0, 3, 0, 0),
                TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = value
            };
            if (mono) v.Opacity = 0.9;
            cell.Children.Add(v);
            grid.Children.Add(cell);
        }
        _statGrids.Add(grid);
        sec.Body.Children.Add(grid);
    }

    /// <summary>窗口宽度不足 900 时 §2 降成 2×2（方案 §2.4：四列在窄窗会把版本号挤成省略号）。</summary>
    void FitStatColumns()
    {
        var narrow = _right.ActualWidth is > 0 and < 760;
        foreach (var grid in _statGrids) grid.Columns = narrow ? 2 : 4;
    }

    /// <summary>§4 安装位置：label 96 + 单行路径（省略号）+ Ghost「打开」；单击路径复制，无效应带 ⚠ 与原因。</summary>
    void AddPathRow(SectionBox sec, string? path, string note = "", bool ok = true)
    {
        var grid = new Grid { Margin = new Thickness(0, 2, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(118) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var label = new TextBlock { Text = "安装位置", FontSize = UiMetrics.F11, Opacity = 0.7, Margin = new Thickness(0, 2, 0, 0) };
        grid.Children.Add(label);

        var value = new TextBlock
        {
            Text = (ok || string.IsNullOrWhiteSpace(path) ? "" : "⚠ ") + (string.IsNullOrWhiteSpace(path) ? "未配置" : path),
            FontFamily = new FontFamily("Consolas"), FontSize = UiMetrics.F11_5,
            TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = path, VerticalAlignment = VerticalAlignment.Center,
            Cursor = Cursors.Hand
        };
        Grid.SetColumn(value, 1);
        value.MouseLeftButtonUp += (_, _) => CopyPath(path);
        grid.Children.Add(value);

        if (ok && !string.IsNullOrWhiteSpace(path))
        {
            var open = MakeGhostButton("打开", () => { OpenFolder(path!); return Task.CompletedTask; });
            open.Margin = new Thickness(8, 0, 0, 0);
            Grid.SetColumn(open, 2);
            grid.Children.Add(open);
        }
        sec.Body.Children.Add(grid);

        if (!string.IsNullOrWhiteSpace(note))
        {
            var n = new TextBlock
            {
                Text = note, FontSize = UiMetrics.F11, Opacity = 0.7, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(118, 4, 0, 0)
            };
            n.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiaryBrush");
            sec.Body.Children.Add(n);
        }
    }

    /// <summary>§4 里的一行 label / value（补丁项、默认账号、自检结果都用它）。<paramref name="ok"/> 给了就在前面加 ✔/○。</summary>
    void AddDetailLine(SectionBox sec, string label, string value, bool? ok = null)
    {
        var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(118) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var key = new TextBlock
        {
            Text = label, FontSize = UiMetrics.F11, Opacity = 0.7, Margin = new Thickness(0, 2, 8, 0),
            TextWrapping = TextWrapping.Wrap
        };
        grid.Children.Add(key);

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        if (ok is { } flag)
        {
            var color = flag ? Color.FromRgb(76, 200, 120) : Color.FromRgb(226, 184, 86);
            row.Children.Add(new TextBlock
            {
                Text = flag ? "✔ " : "○ ", Foreground = StatusBrush(color),
                FontSize = UiMetrics.F12, VerticalAlignment = VerticalAlignment.Center
            });
        }
        row.Children.Add(new TextBlock
        {
            Text = value, FontSize = UiMetrics.F12, TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        });
        Grid.SetColumn(row, 1);
        grid.Children.Add(row);
        sec.Body.Children.Add(grid);
    }

    /// <summary>§4 最近日志：先立块，再往里追加。运行期回报只改最后一行的文字，不重建整页。</summary>
    void StartLogBlock(SectionBox sec)
    {
        var label = new TextBlock
        {
            Text = "最近日志", FontSize = UiMetrics.F11, Opacity = 0.7, Margin = new Thickness(0, 12, 0, 4)
        };
        sec.Body.Children.Add(label);

        _logHost = new StackPanel();
        sec.Body.Children.Add(_logHost);
        _bottomLog = null!;
    }

    void AddLogLine(string text)
    {
        var tb = new TextBlock
        {
            Text = text, FontFamily = new FontFamily("Consolas"), FontSize = UiMetrics.F11,
            Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0)
        };
        if (_logHost is { } host) host.Children.Add(tb);
        else _right.Children.Add(tb);
        _bottomLog = tb;
    }

    /// <summary>E2 提示行：状态点 + 一句话，出现在 §3 按钮下面，不抢主操作。</summary>
    void AddHint(SectionBox sec, string text, bool bad = false)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        row.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 6, Height = 6, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 6, 0),
            Fill = StatusBrush(bad ? C(StatusTone.Bad) : C(StatusTone.Warn))
        });
        row.Children.Add(new TextBlock
        {
            Text = text, FontSize = UiMetrics.F11, Opacity = 0.8, TextWrapping = TextWrapping.Wrap
        });
        sec.Body.Children.Add(row);
    }

    /// <summary>
    /// §3 操作：主（实心，≤1）+ 描边（≤2）+ 更多菜单（低频 / 危险）。
    /// 组件正在跑任务时整组禁用，并把主按钮降为描边——实心蓝在深色下仍会被读成「能点」。
    /// </summary>
    void AddActions(SectionBox sec, bool busy, string? busyText, params ActionSpec[] specs)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var quiet = new List<ActionSpec>();

        foreach (var spec in specs)
        {
            switch (spec.Kind)
            {
                case StatusActionKind.Primary:
                    row.Children.Add(MakeSolidButton(spec, disabled: busy));
                    break;
                case StatusActionKind.Repair:
                    row.Children.Add(MakeOutlineButton(spec, disabled: busy));
                    break;
                case StatusActionKind.Ghost:
                    row.Children.Add(MakeGhostButton(spec.Text, spec.Action, spec.Danger, disabled: busy));
                    break;
                case StatusActionKind.Quiet:
                    quiet.Add(spec);
                    break;
            }
        }

        if (quiet.Count > 0) row.Children.Add(MakeMoreButton(quiet, disabled: busy));
        if (row.Children.Count > 0) sec.Body.Children.Add(row);
        if (!string.IsNullOrWhiteSpace(busyText)) AddHint(sec, busyText);
    }

    /// <summary>主按钮：品牌蓝实心（WPF-UI 的 Primary 取系统强调色，本机偏黑，不用）。</summary>
    Wpf.Ui.Controls.Button MakeSolidButton(ActionSpec spec, bool disabled = false)
    {
        var b = new Wpf.Ui.Controls.Button
        {
            Content = spec.Text,
            Height = 36,
            Padding = new Thickness(18, 0, 18, 0),
            Margin = new Thickness(0, 0, 8, 0),
            FontSize = UiMetrics.F13,
            Appearance = Wpf.Ui.Controls.ControlAppearance.Secondary,
            IsEnabled = !disabled
        };
        if (disabled) b.Opacity = 0.45;
        else UiKit.ApplyAccent(b);

        b.Click += async (_, _) => await spec.Action();
        return b;
    }

    Wpf.Ui.Controls.Button MakeOutlineButton(ActionSpec spec, bool disabled = false)
    {
        var b = new Wpf.Ui.Controls.Button
        {
            Content = spec.Text,
            Height = 34,
            Padding = new Thickness(14, 0, 14, 0),
            Margin = new Thickness(0, 0, 8, 0),
            FontSize = UiMetrics.F12_5,
            Appearance = Wpf.Ui.Controls.ControlAppearance.Secondary,
            IsEnabled = !disabled
        };
        if (disabled) b.Opacity = 0.45;
        b.Click += async (_, _) => await spec.Action();
        return b;
    }

    /// <summary>文字按钮：无底色、无边框，只在悬停浮一层淡底；危险项用故障红字。</summary>
    Wpf.Ui.Controls.Button MakeGhostButton(string text, Func<Task> action, bool danger = false, bool disabled = false)
    {
        var b = new Wpf.Ui.Controls.Button
        {
            Content = text,
            Height = 28,
            Padding = new Thickness(10, 0, 10, 0),
            Margin = new Thickness(0, 0, 2, 0),
            FontSize = UiMetrics.F12,
            Appearance = Wpf.Ui.Controls.ControlAppearance.Transparent,
            IsEnabled = !disabled
        };
        if (disabled) b.Opacity = 0.45;
        if (danger) b.Foreground = StatusBrush(C(StatusTone.Bad));
        b.Click += async (_, _) => await action();
        return b;
    }

    /// <summary>「更多 ▾」：低频与破坏性动作都收在这里，菜单项逐条二次确认（确认在各 Action 内，不在这里）。</summary>
    Wpf.Ui.Controls.Button MakeMoreButton(IReadOnlyList<ActionSpec> quiet, bool disabled = false)
    {
        var menu = new ContextMenu();
        menu.SetResourceReference(ContextMenu.BackgroundProperty, "CardBg");
        menu.SetResourceReference(ContextMenu.BorderBrushProperty, "CardBorder");

        foreach (var spec in quiet)
        {
            var item = new MenuItem { Header = spec.Text };
            item.SetResourceReference(MenuItem.ForegroundProperty, "TextPrimaryBrush");
            if (spec.Danger) item.SetResourceReference(MenuItem.ForegroundProperty, "StatusBadBrush");
            var action = spec.Action;
            item.Click += async (_, _) => await action();
            menu.Items.Add(item);
        }

        var b = new Wpf.Ui.Controls.Button
        {
            Content = "更多 ▾",
            Height = 28,
            Padding = new Thickness(10, 0, 10, 0),
            Margin = new Thickness(0, 0, 2, 0),
            FontSize = UiMetrics.F12,
            Appearance = Wpf.Ui.Controls.ControlAppearance.Transparent,
            IsEnabled = !disabled
        };
        if (disabled) b.Opacity = 0.45;
        b.ContextMenu = menu;
        b.Click += (_, _) =>
        {
            menu.PlacementTarget = b;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        };
        return b;
    }

    /// <summary>§4 收尾：右侧 Ghost「打开日志目录」。header 去掉的日志入口在这里补回来。</summary>
    void AddLogFooter(SectionBox sec)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 8, 0, 0)
        };
        row.Children.Add(MakeGhostButton("打开日志目录", () => { OpenLog(); return Task.CompletedTask; }));
        sec.Body.Children.Add(row);
    }

    void CopyPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            Clipboard.SetText(path);
            AppServices.Toast.Show("路径已复制", path);
        }
        catch (Exception ex)
        {
            AppServices.Log.Warn("复制路径失败：" + ex.Message, "UI-0102", "copy path failed");
        }
    }

    static void OpenFolder(string path)
    {
        try
        {
            var dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir))
                Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            LogService.Current?.Warn("打开目录失败：" + ex.Message);
        }
    }

    /// <summary>
    /// 界面更新统一走这里。
    /// 下载器的 log/progress 回调是在线程池线程上触发的（内部一路 ConfigureAwait(false)），
    /// 直接改 TextBlock / ProgressBar 就是「调用线程无法访问此对象，因为另一个线程拥有该对象」
    /// —— 2026-12-12 反馈的安装失败就是它，异常还被当成「通道失败」吞掉，看起来像网络问题。
    /// </summary>
    void Post(Action action)
    {
        if (Dispatcher.CheckAccess()) action();
        else Dispatcher.BeginInvoke(action);
    }
}
