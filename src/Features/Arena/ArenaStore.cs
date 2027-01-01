using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;

namespace Laplacehub.Features.Arena;

internal sealed class ArenaStore(string path, ulong uid)
{
    static readonly Dictionary<int,string> Keys = LoadKeys();
    static Dictionary<int,string> LoadKeys()
    {
        using var stream = typeof(ArenaStore).Assembly.GetManifestResourceStream("ArenaMap")!;
        return JsonSerializer.Deserialize<Dictionary<int,string>>(stream)!;
    }
    static readonly Dictionary<int,int> Counts = new() { [3]=1,[4]=5,[12]=3,[13]=3,[19]=5 };
    string Sidecar => Path.Combine(Path.GetDirectoryName(path)!, $"arena-{uid}.json");
    byte[]? revision;
    JsonObject root = null!, user = null!;
    Dictionary<int,string> roster = [];
    static int Int(JsonNode n,string key) => n[key]!.GetValue<int>();
    Dictionary<string,int> ReadPower()
    {
        string file=Path.Combine(Path.GetDirectoryName(path)!,$"arena-power-{uid}.json");
        if(!File.Exists(file))return [];
        try{return JsonSerializer.Deserialize<Dictionary<string,int>>(File.ReadAllBytes(file))??[];}
        catch{return [];}
    }

    internal object Read()
    {
        var bytes = File.ReadAllBytes(path);
        root = JsonNode.Parse(bytes)!.AsObject();
        user = root["Users"]!.AsArray().OfType<JsonObject>().Single(u=>u["ID"]!.GetValue<ulong>()==uid);
        var chars = user["Characters"]!.AsArray().OfType<JsonObject>().Where(c=>Keys.ContainsKey(Int(c,"Tid"))).ToList();
        roster = chars.ToDictionary(c=>Int(c,"Csn"), c=>Keys[Int(c,"Tid")]);
        var teams = new List<object>();
        foreach (var type in Counts.Keys)
        foreach (var team in user["UserTeams"]?[type.ToString()]?["Teams"]?.AsArray().OfType<JsonObject>() ?? [])
        {
            var row = new string?[5];
            bool valid = true;
            foreach(var slot in team["Slots"]!.AsArray().OfType<JsonObject>())
            {
                int pos=Int(slot,"Slot"), csn=Int(slot,"Value");
                if(csn==0)continue;
                if(pos<1||pos>5||row[pos-1]!=null||!roster.TryGetValue(csn,out var key)){valid=false;break;}
                row[pos-1]=key;
            }
            teams.Add(new {type,number=Int(team,"TeamNumber"),row,valid});
        }
        revision=SHA256.HashData(bytes);
        var sync=user["SynchroSlots"]!.AsArray().OfType<JsonObject>().Select(v=>Int(v,"CharacterSerialNumber")).ToHashSet();
        var level=user["SynchroDeviceUpgraded"]!.GetValue<bool>()?Int(user,"SynchroDeviceLevel"):user["Characters"]!.AsArray().OfType<JsonObject>().Select(v=>Int(v,"Level")).OrderDescending().Take(5).DefaultIfEmpty(1).Min();
        bool finalConfigured=false,finalAutoSettle=true,finalResult=false;string? finalLockId=null;
        if(File.Exists(FinalPath))try{
            var cfg=JsonNode.Parse(File.ReadAllBytes(FinalPath))!;
            finalConfigured=true;finalLockId=cfg["lockId"]?.GetValue<string>();
            finalAutoSettle=cfg["autoSettle"]?.GetValue<bool>()??true;
            if(finalLockId!=null)finalResult=File.Exists(Path.Combine(Path.GetDirectoryName(path)!,$"arena-{Guid.Parse(finalLockId):N}.results.json"));
        }catch(Exception ex){
            finalConfigured=false;finalLockId=null;finalAutoSettle=true;finalResult=false;
            Laplacehub.Services.LogService.Current?.Warn("冠军决赛配置读取失败，请检查配置后重新读取："+ex.Message);
        }
        return new {level,power=ReadPower(),teams,characters=chars.Select(c=>new {k=roster[Int(c,"Csn")],manual=!sync.Contains(Int(c,"Csn")),lv=sync.Contains(Int(c,"Csn"))?level:Int(c,"Level"),s=new[]{Int(c,"Skill1Lvl"),Int(c,"Skill2Lvl"),Int(c,"UltimateLevel")}}),finalConfigured,finalLockId,finalAutoSettle,finalResult};
    }
    int Serial(string key) => roster.Single(x=>x.Value==key).Key;
    internal string WriteTeam(int type,int number,JsonArray row)
    {
        if(!Counts.TryGetValue(type,out int max)||number<1||number>max||row.Count!=5)throw new InvalidDataException("队伍范围无效");
        var ids=row.Select(x=>x==null?0:Serial(x.GetValue<string>())).ToArray();
        if(ids.All(i=>i==0)||ids.Where(i=>i!=0).Distinct().Count()!=ids.Count(i=>i!=0))throw new InvalidDataException("空队或角色重复");
        var groups=user["UserTeams"]!.AsObject();
        var key=type.ToString();
        var group=groups[key]?.AsObject()??new JsonObject{{"Type",type},{"LastContentsTeamNumber",number},{"Teams",new JsonArray()}};
        var teams=group["Teams"]!.AsArray();
        var team=teams.OfType<JsonObject>().SingleOrDefault(t=>Int(t,"TeamNumber")==number);
        foreach(var other in teams.OfType<JsonObject>())
        foreach(var slot in other["Slots"]!.AsArray().OfType<JsonObject>())
        {
            int v=Int(slot,"Value");
            if(other==team&&v!=0&&!roster.ContainsKey(v))throw new InvalidDataException("原队含未映射角色，禁止覆盖");
            if(other!=team&&type>=12&&v!=0&&ids.Contains(v))throw new InvalidDataException("角色与存档其他队伍冲突");
        }
        if(!SHA256.HashData(File.ReadAllBytes(path)).SequenceEqual(revision!))throw new IOException("存档已变化，请重新读取");
        if(groups[key]==null)groups[key]=group;
        if(team==null){team=new JsonObject{{"TeamNumber",number}};teams.Add(team);}
        var slots=new JsonArray();
        for(int i=0;i<5;i++)if(ids[i]!=0)slots.Add(new JsonObject{{"Slot",i+1},{"Value",ids[i]},{"ValueType",0}});
        team["Slots"]=slots;
        return Replace(path,root);
    }
    internal string SaveBots(JsonArray bots)
    {
        if(bots.Count!=3||bots.Any(v=>v is not JsonObject))throw new InvalidDataException("需要三个对手");
        foreach(var bot in bots.OfType<JsonObject>())
        {
            var rows=bot["teams"]!.AsArray();
            if(rows.Count!=4)throw new InvalidDataException("每名对手需一支新人队、三支特殊队");
            var used=new HashSet<int>();
            for(int i=0;i<4;i++)
            {
                if(i==1)used.Clear();
                if(rows[i]!.AsArray().Count!=5||rows[i]!.AsArray().Any(x=>x is not JsonObject))throw new InvalidDataException("队伍人数不足");
                foreach(var u in rows[i]!.AsArray().OfType<JsonObject>())
                {
                    if(Int(u,"lv")<1||u["s"]!.AsArray().Count!=3||u["s"]!.AsArray().Any(v=>v!.GetValue<int>() is <1 or >10))throw new InvalidDataException("等级或技能不合法");
                    int csn=Serial(u["k"]!.GetValue<string>());
                    if(!used.Add(csn))throw new InvalidDataException("对手角色重复");
                    u["csn"]=csn; u["tid"]=Int(user["Characters"]!.AsArray().OfType<JsonObject>().Single(c=>Int(c,"Csn")==csn),"Tid");
                }
            }
        }
        return Replace(Sidecar,new JsonObject{{"owner",uid},{"bots",bots.DeepClone()}});
    }
    internal string DisableBots()
    {
        var dst=Sidecar+"."+Guid.NewGuid().ToString("N")+".bak";
        File.Move(Sidecar,dst);
        return dst;
    }
    static string Replace(string target,JsonObject data)
    {
        var dir=Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(target)!,"_gm-backup"));
        string token=Guid.NewGuid().ToString("N"), temp=target+"."+token+".tmp";
        var backup=Path.Combine(dir.FullName,Path.GetFileName(target)+"."+token+".bak");
        File.WriteAllBytes(temp,JsonSerializer.SerializeToUtf8Bytes(data));
        if(File.Exists(target))File.Replace(temp,target,backup);
        else {File.Move(temp,target);return "首次创建";}
        return backup;
    }
    string FinalPath => Path.Combine(Path.GetDirectoryName(path)!, $"arena-final-{uid}.json");
    internal string SaveFinal(JsonObject msg)
    {
        const int ChampionCharacterLevel = 400; // ArenaChampionTable.Character_lv=400
        if(revision==null||!SHA256.HashData(File.ReadAllBytes(path)).SequenceEqual(revision))throw new IOException("请先重新读取存档并核对决赛阵容");
        var sides=msg["sides"]!.AsArray();
        if(sides.Count!=2||Int(sides[0]!,"id")!=-1||Int(sides[1]!,"id") is <0 or >2)throw new InvalidDataException("决赛双方无效");
        foreach(var side in sides)
        {
            var used=new HashSet<int>();
            var teams=side!["teams"]!.AsArray();
            if(teams.Count!=5)throw new InvalidDataException("每方需要五队");
            foreach(var t in teams)
            {
                var slots=t!["slots"]!.AsArray();
                if(slots.Count!=5)throw new InvalidDataException("决赛需要满编");
                for(int i=0;i<5;i++)
                {
                    var unit=slots[i]!["unit"]!;
                    int csn=Serial(unit["k"]!.GetValue<string>());
                    if(!used.Add(csn)||Int(slots[i]!,"slot")!=i+1)throw new InvalidDataException("站位错误或跨队重复");
                    unit["csn"]=csn;
                    unit["tid"]=Int(user["Characters"]!.AsArray().OfType<JsonObject>().Single(c=>Int(c,"Csn")==csn),"Tid");
                    unit["lv"]=ChampionCharacterLevel;
                }
            }
        }
        var lockId=Guid.Parse(msg["lockId"]!.GetValue<string>());
        return Replace(FinalPath,new JsonObject{{"owner",uid},{"lockId",lockId.ToString()},{"ownerRed",msg["ownerRed"]!.GetValue<bool>()},{"autoSettle",true},{"sides",sides.DeepClone()}});
    }
    internal string SetFinalAuto(bool enabled)
    {
        if(!File.Exists(FinalPath))throw new InvalidDataException("尚未发布决赛锁阵");
        var cfg=JsonNode.Parse(File.ReadAllBytes(FinalPath))!.AsObject();
        cfg["autoSettle"]=enabled;
        return Replace(FinalPath,cfg);
    }
    internal string ResetFinal()
    {
        if(!File.Exists(FinalPath))throw new InvalidDataException("尚未发布决赛锁阵");
        var cfg=JsonNode.Parse(File.ReadAllBytes(FinalPath))!.AsObject();
        var lockId=Guid.Parse(cfg["lockId"]!.GetValue<string>());
        cfg["autoSettle"]=false;
        string stem=Path.Combine(Path.GetDirectoryName(path)!,$"arena-{lockId:N}");
        foreach(string suffix in new[]{".pb",".results.json"})
            if(File.Exists(stem+suffix))File.Delete(stem+suffix);
        foreach(string replay in Directory.GetFiles(Path.GetDirectoryName(path)!, $"arena-{lockId:N}.round-*.replay"))
            File.Delete(replay);
        return Replace(FinalPath,cfg);
    }
    internal object ReadFinal(Guid id)
    {
        if(!File.Exists(FinalPath))return new {message="尚未发布决赛锁阵，请先点击「发布锁阵」。"};
        var cfg=JsonNode.Parse(File.ReadAllBytes(FinalPath))!;
        if(cfg["owner"]!.GetValue<ulong>()!=uid||Guid.Parse(cfg["lockId"]!.GetValue<string>())!=id)throw new InvalidDataException("当前锁阵与已发布配置不一致");
        string result=Path.Combine(Path.GetDirectoryName(path)!,$"arena-{id:N}.results.json");
        if(!File.Exists(result))return new {message="决赛已发布，尚未收到该场次的模拟结果。完成模拟并刷新游戏内决赛列表后再读取。"};
        return new {lockId=id.ToString(),players=new[]{uid.ToString(),(8000000000000000L+Int(cfg["sides"]![1]!,"id")).ToString()},results=JsonNode.Parse(File.ReadAllBytes(result))};
    }
    internal bool HasFinal => File.Exists(FinalPath);

    internal bool IsPublished(Guid lockId)
    {
        if (!HasFinal) return false;
        var cfg = JsonNode.Parse(File.ReadAllBytes(FinalPath));
        return cfg?["owner"]?.GetValue<ulong>() == uid &&
            Guid.TryParse(cfg["lockId"]?.GetValue<string>(), out var id) && id == lockId;
    }
    internal string DisableFinal()
    {
        if (!HasFinal) return "当前没有已发布的决赛配置";
        string dst=FinalPath+"."+Guid.NewGuid().ToString("N")+".bak";
        try { File.Move(FinalPath,dst); }
        catch (FileNotFoundException) { return "决赛已停用"; }
        return dst;
    }
}

