using System.Windows;
using System.Windows.Controls;
using Laplacehub.Core;

namespace Laplacehub.Features.Museum;

public sealed class MuseumModule : IFeatureModule
{
    public string Id => "museum";
    public string Title => "突袭博物馆";
    public Wpf.Ui.Controls.SymbolRegular Icon => Wpf.Ui.Controls.SymbolRegular.Trophy24;
    public int Order => 34;
    public bool RequiresLogin => true;
    public FrameworkElement CreateView() => new MuseumPage();
}

internal record Stage(int Id, int GroupId, int Order, string Name)
{
    public string Title => $"{Id}  /  {Name}";
}
internal record Round(int TeamNumber,long Damage,int Step);
internal record Score(ulong UserId,int StageId,bool NoLimit,int StageJoinCount,long TotalDamage,int TotalStep,
    long BestDamage,int BestStep,bool IsInProgress,double DebugDamageMultiplier,Round[] Logs,Round[] CurrentLogs)
{
    public bool Same(Score other) => (this with { Logs=other.Logs, CurrentLogs=other.CurrentLogs }) == other &&
        Logs.SequenceEqual(other.Logs) && CurrentLogs.SequenceEqual(other.CurrentLogs);
    internal Score Edit(string count,string damage,string steps,string best,string bestStep)
    {
        if (!int.TryParse(count,out int n) || n is < 0 or > 5 || !long.TryParse(damage,out long d) || d < 0 ||
            !int.TryParse(steps,out int s) || s < 0 || !long.TryParse(best,out long b) || b < 0 ||
            !int.TryParse(bestStep,out int bs) || bs < 0) throw new ArgumentException("参战次数须为 0 到 5，伤害和阶段须为非负整数。");
        return this with { StageJoinCount=n, TotalDamage=d, TotalStep=s, BestDamage=b, BestStep=bs };
    }
}
internal record Outcome(bool Ok, string? Error);
public partial class MuseumPage : UserControl
{
    Score? _snapshot;
    bool _busy;
    public MuseumPage()
    {
        InitializeComponent();
        Loaded += async (_,_) => { AppServices.Session.Changed += OnUser; await RefreshAsync(); };
        Unloaded += (_,_) => AppServices.Session.Changed -= OnUser;
        Mode.SelectionChanged += async (_,_) => await RefreshAsync();
        Stages.SelectionChanged += async (_,_) => await RefreshAsync();
    }
    void OnUser()
    {
        if (_snapshot?.UserId != AppServices.Session.CurrentUser?.Id) _ = RefreshAsync();
    }
    async void Reload(object sender,RoutedEventArgs e) => await RefreshAsync();
    async void Save(object sender,RoutedEventArgs e) => await RefreshAsync(true);
    async void Reset(object sender,RoutedEventArgs e) => await RefreshAsync(true,true);

    internal Task RefreshIfCleanAsync()
    {
        if (_snapshot is { } s && Editor.IsEnabled && s.UserId == AppServices.Session.CurrentUser?.Id &&
            (Joins.Text != s.StageJoinCount.ToString() || Damage.Text != s.TotalDamage.ToString() ||
             Steps.Text != s.TotalStep.ToString() || Best.Text != s.BestDamage.ToString() || BestStep.Text != s.BestStep.ToString()))
        {
            Hint.Text = "已保留未保存的战绩。点击重新读取可放弃编辑。";
            return Task.CompletedTask;
        }
        return RefreshAsync();
    }

    internal async Task RefreshAsync(bool write=false,bool reset=false)
    {
        if (_busy) return;
        var session = AppServices.Session;
        var player = session.CurrentUser;
        _busy=true;
        Selectors.IsEnabled=Editor.IsEnabled=false;
        try
        {
            if (!session.IsLoggedIn || player == null) { Hint.Text="请先登录 GM 并选择玩家。"; return; }
            if (Stages.ItemsSource == null)
            {
                var list = await session.Api.MuseumAsync<Stage[]>("/stages");
                if (list.Length == 0) { Hint.Text="当前没有博物馆关卡。";return; }
                Stages.ItemsSource=list;
                Stages.SelectedIndex=0;
            }
            if (Stages.SelectedItem is not Stage stage) return;
            bool unlimited=Mode.SelectedIndex==1;
            bool Current()=>IsLoaded && session.IsLoggedIn && session.CurrentUser?.Id==player.Id;
            async Task<Score> Read()
            {
                var value=await session.Api.MuseumAsync<Score>($"?userId={player.Id}&stageId={stage.Id}&noLimit={unlimited}");
                if (!Current() || value.UserId!=player.Id || value.StageId!=stage.Id || value.NoLimit!=unlimited)
                    throw new InvalidOperationException("目标已切换，请重新读取。");
                return value;
            }
            if (write && _snapshot is {} previous)
            {
                Editor.IsEnabled=true;
                var next=reset ? previous : previous.Edit(Joins.Text,Damage.Text,Steps.Text,Best.Text,BestStep.Text);
                if (!AppServices.Dialog.Confirm(Window.GetWindow(this),reset?"重置关卡":"保存战绩",
                    $"{player.Display} · {stage.Title}\n"+(reset?"将清空本关两种模式的战绩、任务领奖记录及无限制解锁状态。":"仅更新当前模式的次数、伤害和阶段。"),danger:reset)) return;
                Editor.IsEnabled=false;
                if (!previous.Same(await Read())) throw new InvalidOperationException("服务端记录有变化，未覆盖，请重新读取。");
                var result=reset ? await session.Api.MuseumAsync<Outcome>("/reset",new {UserId=player.Id,StageId=stage.Id})
                    : await session.Api.MuseumAsync<Outcome>("",next);
                if (!result.Ok) throw new InvalidOperationException(result.Error ?? "写入失败");
                OpLog.Add("突袭博物馆",true,$"关卡 {stage.Id} · {(reset?"重置":"保存")}");
            }
            var score=await Read();
            _snapshot=score;
            Player.Text=player.Display;
            Summary.Text=$"{(score.IsInProgress?"战斗中":"未在战斗")}    /    历史记录 {score.Logs.Length}    /    本轮 {score.CurrentLogs.Length}";
            Joins.Text=score.StageJoinCount.ToString(); Damage.Text=score.TotalDamage.ToString();
            Steps.Text=score.TotalStep.ToString(); Best.Text=score.BestDamage.ToString(); BestStep.Text=score.BestStep.ToString();
            Records.ItemsSource=score.CurrentLogs.Select(x=>$"本轮   第 {x.TeamNumber} 队    伤害 {x.Damage:N0}    阶段 {x.Step}")
                .Concat(score.Logs.Select(x=>$"历史   第 {x.TeamNumber} 队    伤害 {x.Damage:N0}    阶段 {x.Step}")).ToList();
            Editor.IsEnabled=true;
            Hint.Text=write?"操作完成，已重新读取服务端记录。":"保存前会核对服务端记录。";
        }
        catch(Exception ex) { Hint.Text=ex.Message; AppServices.Log.Warn("突袭博物馆：" + ex.Message); }
        finally { Selectors.IsEnabled=true; _busy=false; }
    }
}
