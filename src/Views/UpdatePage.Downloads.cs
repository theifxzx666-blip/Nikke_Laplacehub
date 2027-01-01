using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Laplacehub.Core;

namespace Laplacehub.Views;

/// <summary>
/// 统一下载管理器（UI-03）。
///
/// 原先是每个面板各放一条进度条，三个组件挤在同一个位置、语义串台，还可能出现两条同时动。
/// 现在整页只有这一块：有任务时显示「组件 / 阶段 / 百分比 / 已下 / 速率 / 剩余 / 取消」，
/// 一次只显示一个（启动最早的那个，其余只报个数）；没有任务时收成一行上次结果，
/// 从未跑过任务则整块隐藏——不占版面。
/// </summary>
public sealed partial class UpdatePage
{
    Border _dock = null!;
    readonly Image _transferArt = new() { Width = 46, Height = 46, Margin = new Thickness(0,0,12,0), IsHitTestVisible = false };
    string? _transferState;
    void ShowTransferArt(string state)
    {
        if (_transferState == state) return;
        _transferState = state;
        _transferArt.SetResourceReference(Image.SourceProperty, state);
    }
    Grid _dockHead = null!;
    TextBlock _dockTitle = null!;
    TextBlock _dockStep = null!;
    TextBlock _dockStat = null!;
    TextBlock _dockPercent = null!;
    ProgressBar _dockBar = null!;
    TextBlock _dockIdle = null!;
    Wpf.Ui.Controls.Button _dockCancel = null!;

    Border BuildDock()
    {
        _dockTitle = new TextBlock { FontSize = UiMetrics.F12_5, FontWeight = FontWeights.SemiBold };
        _dockStep = new TextBlock { FontSize = UiMetrics.F11, Opacity = 0.72, Margin = new Thickness(0, 2, 0, 0) };
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(_dockTitle);
        left.Children.Add(_dockStep);

        _dockStat = new TextBlock
        {
            FontSize = UiMetrics.F11, Opacity = 0.78, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0)
        };
        _dockCancel = new Wpf.Ui.Controls.Button
        {
            Content = "取消", Height = 24, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(10, 0, 0, 0),
            Appearance = Wpf.Ui.Controls.ControlAppearance.Secondary, VerticalAlignment = VerticalAlignment.Center
        };
        _dockCancel.Click += (_, _) =>
        {
            if (JobManager.Primary(downloadsOnly: true) is { } running) JobManager.Cancel(running.Kind);
            SyncDock();
        };

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(_dockStat);
        right.Children.Add(_dockCancel);

        _dockHead = new Grid();
        _dockHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _dockHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _dockHead.Children.Add(left);
        Grid.SetColumn(right, 1);
        _dockHead.Children.Add(right);

        // 2026-12-14 反馈「下载进度条（可视化）」：4px 细条 + 不显示百分比，长任务里
        // 几乎看不出在动。加粗到 7px、圆角、右侧常驻百分比数字。
        _dockPercent = new TextBlock
        {
            FontSize = UiMetrics.F11, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0),
            Text = "0%"
        };
        _dockPercent.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");

        var barRow = new Grid();
        barRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        barRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _dockBar = new ProgressBar
        {
            Height = 7, Minimum = 0, Maximum = 100, Value = 0,
            Margin = new Thickness(0, 8, 0, 0)
        };
        _dockBar.SetResourceReference(Control.ForegroundProperty, "AccentBrush");
        _dockBar.SetResourceReference(Control.BackgroundProperty, "GlassStrong");
        Grid.SetColumn(_dockBar, 0);
        Grid.SetColumn(_dockPercent, 1);
        _dockPercent.Margin = new Thickness(8, 8, 0, 0);
        barRow.Children.Add(_dockBar);
        barRow.Children.Add(_dockPercent);

        _dockIdle = new TextBlock { FontSize = UiMetrics.F11, Opacity = 0.62, VerticalAlignment = VerticalAlignment.Center };

        var stack = new StackPanel();
        stack.Children.Add(_dockHead);
        stack.Children.Add(barRow);
        stack.Children.Add(_dockIdle);

        var row = new DockPanel();
        RenderOptions.SetBitmapScalingMode(_transferArt, BitmapScalingMode.HighQuality);
        row.Children.Add(_transferArt);
        row.Children.Add(stack);
        _dock = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(UiMetrics.R10),
            Padding = new Thickness(16, 10, 16, 10),
            Margin = new Thickness(0, 12, 0, 0),
            Visibility = Visibility.Collapsed,
            Child = row
        };
        _dock.SetResourceReference(Border.BackgroundProperty, "GlassStrong");
        _dock.SetResourceReference(Border.BorderBrushProperty, "GlassBorder");
        return _dock;
    }

    void SyncDock()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(SyncDock); return; }
        if (_dock is null) return;

        var job = JobManager.Primary(downloadsOnly: true);
        if (job is null)
        {
            var recent = DownloadJournal.Recent.Where(t => t.Ended).Take(8).ToArray();
            var last = recent.FirstOrDefault();
            if (last is null)
            {
                _dock.Visibility = Visibility.Collapsed;
                return;
            }

            _dock.Visibility = Visibility.Visible;
            _dockHead.Visibility = Visibility.Collapsed;
            _dockBar.Visibility = Visibility.Collapsed;
            _dockPercent.Visibility = Visibility.Collapsed;
            _dockIdle.Visibility = Visibility.Visible;
            ShowTransferArt(last.Job.Canceled ? "Lap15" : !last.Job.Failed ? "Lap21" : "Lap26");
            _dockIdle.Text = IdleText(last);
            _dockIdle.ToolTip = "本次启动的下载记录" + Environment.NewLine +
                string.Join(Environment.NewLine, recent.Select(x => IdleText(x).Replace("上次：", "")));
            return;
        }

        _dock.Visibility = Visibility.Visible;
        _dockHead.Visibility = Visibility.Visible;
        _dockBar.Visibility = Visibility.Visible;
        _dockPercent.Visibility = Visibility.Visible;
        _dockIdle.Visibility = Visibility.Collapsed;

        ShowTransferArt("Lap18");
        _dockTitle.Text = job.Title;
        var extra = DownloadJournal.Recent.Count(t => !t.Ended) - 1;
        _dockStep.Text = (job.Step ?? "准备中") + (extra > 0 ? $"（另有 {extra} 个任务在跑）" : "");
        _dockBar.Value = Math.Clamp(job.Percent, 0, 100);
        _dockBar.IsIndeterminate = job.Percent == 0 && job.Total <= 0;
        _dockPercent.Text = _dockBar.IsIndeterminate ? "等待进度" : $"{job.Percent}%";
        _dockStat.Text = StatText(job);
        _dockCancel.IsEnabled = !job.Canceled;
        _dockCancel.Content = job.Canceled ? "正在取消…" : "取消";
    }

    internal static string StatText(JobHandle job)
    {
        // 百分比已经由进度条长度表达，这里不再重复一遍数字，只补「进度条说不出来」的：
        // 已下/总量、速率、剩余。
        var parts = new List<string>();
        if (job.Total > 0)
            parts.Add($"{job.Received / 1048576.0:0.0} / {job.Total / 1048576.0:0.0} MB");
        if (job.BytesPerSec > 0)
            parts.Add($"{job.BytesPerSec / 1048576.0:0.0} MB/s");
        if (job.Eta is { } eta && eta.TotalSeconds >= 1)
            parts.Add("剩 " + Span(eta));
        if (parts.Count == 0) parts.Add(job.Received > 0 ? $"已接收 {job.Received / 1048576.0:0.0} MB" : job.Step ?? "准备中");
        return string.Join(" · ", parts);
    }

    static string Span(TimeSpan t) => t.TotalMinutes >= 1
        ? $"{(int)t.TotalMinutes} 分 {t.Seconds} 秒"
        : $"{t.TotalSeconds:0} 秒";

    static string IdleText(DownloadJournal task) =>
        $"上次：{task.Job.StartedAt:HH:mm} {task.Job.Title} · {task.Status}";

    /// <summary>
    /// 开发期用：<c>--dock-demo</c> 造一个约 20 秒的假下载任务。
    /// 真下载 830 MB 才能看到「速率 / 剩余」长什么样，截图核对时不可能等它——这个入口和
    /// 现有的 <c>--dialog-demo</c> / <c>--check-demo</c> 同性质，不带参数不会执行。
    /// </summary>
    void StartDockDemo()
    {
        if (!Environment.GetCommandLineArgs().Any(a => a.Equals("--dock-demo", StringComparison.OrdinalIgnoreCase))) return;
        if (!JobManager.TryStart(JobKind.Client, "客户端 更新", out var job)) return;

        job.SetStep("下载并解压客户端");
        const long total = 380L * 1024 * 1024;
        long got = 0;
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) =>
        {
            got += total / 40;
            if (got >= total)
            {
                timer.Stop();
                job.Report(new SelfUpdateProgress(total, total, 1));
                job.Dispose();
                return;
            }
            job.Report(new SelfUpdateProgress(got, total, (double)got / total));
        };
        timer.Start();
    }
}
