using Xunit;
using System.IO;
using Laplacehub.Core;
using Laplacehub.Features.Arena;
using Laplacehub.Features.Museum;

namespace Laplacehub.Tests;

public class RepairTests
{
    readonly string dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;

    [Fact]
    public void DisableOnlyPublished()
    {
        var store = new ArenaStore(Path.Combine(dir,"db.json"),42);
        Assert.False(store.HasFinal);
        Assert.Contains("没有",store.DisableFinal());
        var id = Guid.NewGuid();
        File.WriteAllText(Path.Combine(dir,"arena-final-42.json"), $$"""{"owner":42,"lockId":"{{id}}"}""");
        Assert.True(store.IsPublished(id));
        Assert.False(store.IsPublished(Guid.NewGuid()));
        Assert.True(File.Exists(store.DisableFinal()));
        Assert.False(store.HasFinal);
    }

    [Fact]
    public void ScoreGuards()
    {
        var s = new Score(1,1,true,0,0,0,0,0,false,1,[new(1,42,1)],[]);
        Assert.True(s.Same(s with { Logs=[new(1,42,1)] }));
        Assert.False(s.Same(s with { Logs=[new(1,43,1)] }));
        Assert.False(s.Same(s with { UserId=2 }));
        Assert.Throws<ArgumentException>(()=>s.Edit("6","0","0","0","0"));
        Assert.Equal(9999999999L,s.Edit("5","9999999999","0","0","0").TotalDamage);
    }

    [Fact]
    public void IsolatedLibrary()
    {
        string Store(string name)
        {
            var path = Path.Combine(dir,name,"Unity","com_proximabeta_NIKKE","com.shiftup.patch");
            Directory.CreateDirectory(Path.Combine(path,"core"));
            File.WriteAllText(Path.Combine(path,".patch_state.json"),"{}");
            File.WriteAllText(Path.Combine(path,"core","catalog.ndb"),name);
            return path;
        }
        string source=Store("new"), target=Store("old");
        string catalog=Path.Combine("core","catalog.ndb");
        File.SetLastWriteTimeUtc(Path.Combine(target,catalog),DateTime.UtcNow.AddDays(-1));
        var log = new[]{"GetGameResourcePath: kErrorSuccess - "+Path.GetDirectoryName(source),
            "AssetKeyNotFoundException view_assets_view-arenachampionleague_test.bundle"};
        Assert.Equal(new ResourceRepair.Diagnosis(source,true,true),ResourceRepair.Inspect(target,log));
        if (Path.GetPathRoot(dir) == @"C:\" || !OperatingSystem.IsWindows()) return;
        var progress = new Progress<int>();
        Assert.Throws<OperationCanceledException>(()=>ResourceRepair.CopyAndSwap(source,target,progress,new CancellationToken(true),()=>{}));
        Assert.Equal("old",File.ReadAllText(Path.Combine(target,catalog)));
        int guards=0;
        var backup=ResourceRepair.CopyAndSwap(source,target,progress,CancellationToken.None,()=>guards++);
        Assert.Equal(2,guards);
        Assert.Equal("old",File.ReadAllText(Path.Combine(backup,catalog)));
        Assert.Equal("new",File.ReadAllText(Path.Combine(target,catalog)));
        Assert.False(ResourceRepair.Inspect(target,log).Different);
    }
}
