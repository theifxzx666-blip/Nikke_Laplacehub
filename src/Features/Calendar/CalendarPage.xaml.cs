using System.Windows;
using System.Windows.Controls;
using Laplacehub.Core;
using Wpf.Ui.Controls;

namespace Laplacehub.Features.Calendar;

public sealed class CalendarModule : IFeatureModule
{
    public string Id => "calendar";
    public string Title => "官服日历";
    public SymbolRegular Icon => SymbolRegular.Calendar24;
    public int Order => 3;
    public bool RequiresLogin => false;
    public FrameworkElement CreateView() => new CalendarPage();
}

public partial class CalendarPage : UserControl
{
    static readonly Lazy<System.Windows.Media.Imaging.BitmapImage> Dorothy = new(() =>
    {
        using var stream = Arena.ArenaAssets.Open("img/dorothy-goddess-art.png");
        var art = new System.Windows.Media.Imaging.BitmapImage();
        art.BeginInit();
        art.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        art.DecodePixelWidth = 700;
        art.StreamSource = stream;
        art.EndInit();
        art.Freeze();
        return art;
    });

    public CalendarPage()
    {
        InitializeComponent();
        OfficialSchedule.Watch(this, Refresh);
        Filter.SelectionChanged += (_, _) => Refresh();
    }
    void Refresh()
    {
        var now = DateTimeOffset.UtcNow;
        var focus = Filter.SelectedIndex == 0 ? OfficialSchedule.Cover(now) :
            OfficialSchedule.All.Where(x => OfficialSchedule.Rank(x, now) == Filter.SelectedIndex - 1)
                .OrderByDescending(x => x.Start).FirstOrDefault();
        FocusTitle.Text = focus?.Title ?? "拉普拉斯";
        FocusEnd.Text = focus is null ? "暂无对应排期" :
            $"{focus.Kind}  /  {focus.Status(now)}";
        KeyArt.Source = focus?.Pools.Contains(10101) == true && focus.Live(now)
            ? Dorothy.Value : (System.Windows.Media.ImageSource)FindResource("Lap19");
        var rows = OfficialSchedule.All
            .Where(x => Filter.SelectedIndex == 0 || OfficialSchedule.Rank(x, now) == Filter.SelectedIndex - 1)
            .OrderBy(x => OfficialSchedule.Rank(x, now)).ThenBy(x => x.End)
            .Select(x => new { x.Title, x.Kind, x.Range, x.Ids, State=x.Status(now), Live=x.Live(now) }).ToArray();
        List.ItemsSource = rows;
        Empty.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Count.Text = $"进行中  {OfficialSchedule.All.Count(x => x.Live(now))}    /    即将开放  {OfficialSchedule.All.Count(x => x.Start > now)}";
    }
}
