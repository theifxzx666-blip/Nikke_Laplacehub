using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Laplacehub.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Wpf.Ui.Controls;

namespace Laplacehub.Features.Arena;

public sealed class ArenaModule : IFeatureModule
{
    public string Id => "arena";
    public string Title => "PVP 管理";
    public SymbolRegular Icon => SymbolRegular.Target24;
    public int Order => 32;
    public bool RequiresLogin => true;
    public FrameworkElement CreateView() => new ArenaView();
}

internal sealed class ArenaView : Grid
{
    WebView2? browser;
    public ArenaView()
    {
        Loaded += async (_,_) =>
        {
            AppServices.Session.Changed+=Refresh;
            AppServices.Archive.Located+=Refresh;
            await OpenAsync();
        };
        Unloaded += (_,_) =>
        {
            AppServices.Session.Changed-=Refresh;
            AppServices.Archive.Located-=Refresh;
            Reset();
        };
    }

    (ulong?,string?) context;
    void Reset()
    {
        browser?.Dispose();
        browser=null;
        Children.Clear();
    }
    void Refresh() => Dispatcher.InvokeAsync(async () =>
    {
        if(!IsLoaded || context==(AppServices.Session.CurrentUser?.Id,AppServices.Archive.DbPath))return;
        Reset();
        await OpenAsync();
    });

    async Task OpenAsync()
    {
        var user=AppServices.Session.CurrentUser;
        var db=AppServices.Archive.DbPath;
        if(browser!=null)return;
        context=(user?.Id,db);
        Children.Clear();
        if(user==null || db==null){ShowError("请登录并在存档管理中定位 db.json 后重新打开。");return;}
        try
        {
            var store=new ArenaStore(db,user.Id);
            var folder=Path.Combine(AppContext.BaseDirectory,"Features","Arena","Web");
            if(!File.Exists(Path.Combine(folder,"index.html")))throw new FileNotFoundException("缺少竞技场 Web 资源目录");
            var web=browser=new WebView2();
            Children.Add(web);
            string profile=Path.Combine(AppContext.BaseDirectory,"临时车间","ArenaWeb");
            var env=await CoreWebView2Environment.CreateAsync(null,profile);
            if(browser!=web)return;
            await web.EnsureCoreWebView2Async(env);
            if(browser!=web)return;
            var core=web.CoreWebView2;
            string scope=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(db))))[..16].ToLowerInvariant();
            string host=$"pvp-{scope}-{user.Id}.example",url="https://"+host+"/index.html";
            core.SetVirtualHostNameToFolderMapping(host,folder,CoreWebView2HostResourceAccessKind.Deny);
            core.NavigationStarting+=(_,e)=>e.Cancel=e.Uri!=url;
            core.NewWindowRequested+=(_,e)=>e.Handled=true;
            core.Settings.AreHostObjectsAllowed=false;
            core.Settings.AreDevToolsEnabled=false;
            bool busy=false;
            core.WebMessageReceived+=async (_,e)=>{
                if(e.Source!=url||busy||browser!=web)return;
                busy=true;
                try
                {
                    bool Current()=>AppServices.Session.CurrentUser?.Id==user.Id&&AppServices.Archive.DbPath==db&&browser==web;
                    if(!Current())throw new InvalidOperationException("账号或工作空间已切换，请重新打开页面");
                    var msg=JsonNode.Parse(e.WebMessageAsJson)!;
                    var op=msg["op"]!.GetValue<string>();
                    void Send(object value){if(Current())core.PostWebMessageAsJson(JsonSerializer.Serialize(value));}
                    if(op is "read" or "initial")
                    {
                        var payload=await Task.Run(store.Read);
                        Send(new {payload,op,account=user.Id.ToString(),nickname=user.Nickname});
                        return;
                    }
                    if(op=="report"){Send(store.ReadFinal(Guid.Parse(msg["lockId"]!.GetValue<string>())));return;}
                    if(op=="finalAuto")
                    {
                        bool enabled=msg["enabled"]!.GetValue<bool>();
                        store.SetFinalAuto(enabled);
                        Send(new {message=enabled?"自动结算已开启，刷新游戏内决赛列表后生效":"自动结算已关闭",finalAutoSettle=enabled});
                        return;
                    }
                    if(op=="finalReset")
                    {
                        string finalBackup=store.ResetFinal();
                        AppServices.Log.Success("决赛已重置到开战前，备份："+finalBackup);
                        Send(new {message="已重置到开战前：战报已清除，自动结算已关闭",finalAutoSettle=false,resetFinal=true});
                        return;
                    }
                    if(op=="finalNow")
                    {
                        if(!await ChampionSimulatorProbe.WaitListeningAsync(45000))
                            throw new InvalidOperationException("冠军模拟器未就绪：请先打开游戏客户端并进入大厅（进入大厅并加载完成后，约 15 秒会在 127.0.0.1:12345 自动开始监听）");
                        if(!await AppServices.Session.RunAsync("arena-final-settle",user.Id.ToString()))
                            throw new InvalidOperationException("立即结算失败，请查看 GM 日志");
                        Send(store.ReadFinal(Guid.Parse(msg["lockId"]!.GetValue<string>())));
                        return;
                    }
                    if(op is not ("team" or "bots" or "disable" or "final" or "clearFinal" or "grant"))return;
                    bool team=op=="team";
                    string action=op=="final"?"写入第 01 组决赛双方各五队，替换旧锁阵":op=="clearFinal"?"停用服务端第 01 组决赛配置":team?$"写入队伍类型 {msg["type"]} 第 {msg["number"]} 队，备份存档并重载":op=="disable"?"停用独立 Bot 配置":"更新三个 Bot 的新人和特殊阵容、等级与技能";
                    if(op=="grant")action="向该账号发放全部未持有角色（默认等级与技能），已有角色不重复发放";
                    // WebView2 is a child HWND. Yield before opening the WPF dialog and
                    // hide its native surface until the modal interaction has completed.
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                    if(!Current())return;
                    web.Visibility=Visibility.Hidden;
                    bool accepted;
                    try
                    {
                        accepted=AppServices.Dialog.Confirm(Window.GetWindow(this),"确认 PVP 配置",$"账号 {user.Nickname} · {user.Id}\n{db}\n{action}？",danger:true);
                    }
                    finally{if(browser==web)web.Visibility=Visibility.Visible;}
                    if(!accepted||!Current())return;
                    if(op=="grant")
                    {
                        if(!await AppServices.Session.RunAsync("add-all-characters",user.Id.ToString()))
                            throw new InvalidOperationException("发放未成功，请查看 GM 日志");
                        var payload=await Task.Run(store.Read);
                        Send(new {payload,op,account=user.Id.ToString(),nickname=user.Nickname});
                        return;
                    }
                    var backup=op=="final"?store.SaveFinal(msg.AsObject()):op=="clearFinal"?store.DisableFinal():team?store.WriteTeam(msg["type"]!.GetValue<int>(),msg["number"]!.GetValue<int>(),msg["row"]!.AsArray()):
                        op=="disable"?store.DisableBots():store.SaveBots(msg["bots"]!.AsArray());
                    AppServices.Log.Success("竞技场写入完成，备份："+backup);
                    bool ok=!team||await AppServices.Session.RunAsync("reload-db",needsUser:false);
                    if(team&&ok)
                    {
                        var payload=await Task.Run(store.Read);
                        Send(new {payload,op,account=user.Id.ToString(),nickname=user.Nickname,type=msg["type"],number=msg["number"],row=msg["row"]});
                        return;
                    }
                    Send(new {message=ok?(op=="final"||op=="clearFinal"?"决赛配置已更新，请刷新第 01 组赛程":team?"队伍已写入并重载，请重新读取":"对手配置已更新，需配套补丁并刷新对手列表"):"已写入磁盘，重载未成功，请查看日志"});
                }
                catch(Exception ex)
                {
                    AppServices.Log.Error("竞技场："+ex.Message);
                    if(browser==web)core.PostWebMessageAsJson(JsonSerializer.Serialize(new {message=ex.Message}));
                }
                finally{busy=false;}
            };
            core.Navigate(url);
        }
        catch(Exception ex){if(IsLoaded&&context==(user?.Id,db))ShowError("竞技场加载失败，请核对 WebView2 运行时和资源目录。"+ex.Message);}
    }
    void ShowError(string reason)
    {
        browser?.Dispose();browser=null;Children.Clear();
        Children.Add(new System.Windows.Controls.TextBlock{Text=reason,TextWrapping=TextWrapping.Wrap});
    }
}
