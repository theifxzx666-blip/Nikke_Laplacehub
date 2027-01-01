using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Laplacehub.Core;
using Laplacehub.Views;
using Wpf.Ui.Controls;

namespace Laplacehub.Features.Downloads;

public sealed class DownloadsModule : IFeatureModule
{
    public string Id => "downloads";
    public string Title => "下载管理";
    public SymbolRegular Icon => SymbolRegular.ArrowDownload24;
    public int Order => 2;
    public bool RequiresLogin => false;
    public FrameworkElement CreateView() => new DownloadsPage();
}

public partial class DownloadsPage : UserControl
{
    sealed class Row(DownloadJournal task) : INotifyPropertyChanged
    {
        internal DownloadJournal Task => task;
        public string Title => task.Job.Title;
        public string Time => task.Job.StartedAt.ToString("MM-dd  HH:mm:ss");
        public int Percent => task.Result == "已完成" ? 100 : task.Job.Percent;
        public string Status => task.Status;
        public string Detail => task.Ended ? $"{Percent}% · {task.Job.Step ?? Status}" :
            $"{Percent}% · {UpdatePage.StatText(task.Job)}";
        public event PropertyChangedEventHandler? PropertyChanged;
        (int, string, string) _last;
        internal void Refresh()
        {
            var state = (Percent, Status, Detail);
            if (state == _last) return;
            _last = state;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        }
    }

    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    Row[] _rows = [];
    DownloadJournal? _shown;
    int _revision;
    public DownloadsPage()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => Refresh();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) { Refresh(); _timer.Start(); }
            else _timer.Stop();
        };
        Unloaded += (_, _) => _timer.Stop();
        Filter.SelectionChanged += (_, _) => Refresh();
        Tasks.SelectionChanged += (_, _) => ShowTask();
        Follow.Checked += (_, _) => ScrollToEnd();
    }

    void Refresh()
    {
        var all = DownloadJournal.Recent;
        var active = all.Count(t => !t.Ended);
        Counts.Text = $"本次运行   {active} 进行中  /  {all.Length - active} 已结束";
        var list = all.Where(t => Filter.SelectedIndex switch
            { 1 => !t.Ended, 2 => t.Ended, _ => true }).ToArray();
        if (!_rows.Select(r => r.Task).SequenceEqual(list))
        {
            var previous = _shown;
            _rows = list.Select(t => new Row(t)).ToArray();
            Tasks.ItemsSource = _rows;
            Tasks.SelectedItem = _rows.FirstOrDefault(r => r.Task == previous) ?? _rows.FirstOrDefault();
        }
        Tasks.Visibility = Panel.Visibility = list.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Empty.Visibility = list.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Message.Text = Filter.SelectedIndex switch { 1 => "当前没有进行中的下载", 2 => "还没有结束的任务", _ => "本次运行暂无下载任务" };
        foreach (var row in _rows) row.Refresh();
        ShowTask();
    }

    void ShowTask()
    {
        var task = (Tasks.SelectedItem as Row)?.Task;
        if (_shown != task)
        {
            _shown = task;
            _revision = 0;
            Lines.Items.Clear();
        }
        if (task == null) return;
        Stop.Visibility = task.Ended ? Visibility.Collapsed : Visibility.Visible;
        Stop.IsEnabled = !task.Job.Canceled;
        if (_revision == task.Revision) return;
        Heading.Text = "任务日志  /  " + task.Job.Title;
        Hint.Text = task.FileError ?? "仅显示最近 500 条，右键可复制。完整记录按任务单独保存。";
        var (revision, entries) = task.Snapshot();
        int count = Math.Min(entries.Length, revision - _revision);
        while (Lines.Items.Count + count > entries.Length) Lines.Items.RemoveAt(0);
        foreach (var entry in entries.TakeLast(count)) Lines.Items.Add(entry);
        _revision = revision;
        if (Follow.IsChecked == true) ScrollToEnd();
    }

    void ScrollToEnd()
    {
        if (Lines.Items.Count > 0) Lines.ScrollIntoView(Lines.Items[Lines.Items.Count - 1]);
    }

    void Cancel(object sender, RoutedEventArgs e) { _shown?.Job.Cancel(); ShowTask(); }
    void OpenFolder(object sender, RoutedEventArgs e) => LogPanel.OpenFolder(DownloadJournal.Folder);
    void OpenUpdate(object sender, RoutedEventArgs e) => LauncherState.RequestPage("update");
}
