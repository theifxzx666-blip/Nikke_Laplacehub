using Laplacehub.Core;
using Laplacehub.Data;

namespace Laplacehub.Tests;

public sealed class ArchiveDbResolverTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "lph-archive-" + Guid.NewGuid().ToString("N"));

    public ArchiveDbResolverTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { /* 清理失败不影响断言 */ }
    }

    string MakeDb(string relDir, bool exe = false)
    {
        var dir = Path.Combine(_root, relDir);
        Directory.CreateDirectory(dir);
        if (exe) File.WriteAllText(Path.Combine(dir, "EpinelPS.exe"), "stub");
        var db = Path.Combine(dir, "db.json");
        File.WriteAllText(db, "{\"Users\":{}}");
        return db;
    }

    [Fact]
    public void Resolve_PrefersServerDirOverStaleOverride()
    {
        var cfg = new AppConfig { Root = _root, ServerRel = "EpinelPS" };
        var serverDb = MakeDb("EpinelPS");
        var backupDb = MakeDb(@"Backup\Downloads\EpinelPS");

        var r = ArchiveDbResolver.Resolve(cfg, backupDb, runningProbe: () => null);

        Assert.Equal(serverDb, r.Path);
        Assert.Equal(ArchiveDbSource.ServerDir, r.Source);
        Assert.True(r.Corrected);
        Assert.Contains(backupDb, r.Note);
        Assert.False(ArchiveDbResolver.SamePath(r.Path, backupDb));
    }

    [Fact]
    public void Resolve_PrefersRunningServerOverConfiguredDir()
    {
        var cfg = new AppConfig { Root = _root, ServerRel = "EpinelPS" };
        var serverDb = MakeDb("EpinelPS");
        var runningDb = MakeDb(@"Other\EpinelPS");

        var r = ArchiveDbResolver.Resolve(cfg, serverDb, runningProbe: () => runningDb);

        Assert.Equal(runningDb, r.Path);
        Assert.Equal(ArchiveDbSource.RunningServer, r.Source);
        Assert.True(r.Corrected);
        Assert.NotNull(r.Note);
    }

    [Fact]
    public void Resolve_UsesManualOverrideOnlyWhenServerDbMissing()
    {
        var cfg = new AppConfig { Root = _root, ServerRel = "EpinelPS" };
        var manual = MakeDb(@"Manual\EpinelPS");

        var r = ArchiveDbResolver.Resolve(cfg, manual, runningProbe: () => null);

        Assert.Equal(manual, r.Path);
        Assert.Equal(ArchiveDbSource.Manual, r.Source);
        Assert.False(r.Corrected);
    }

    [Fact]
    public void Resolve_DoesNotAdoptAnotherWorkspaceServerOrOldManualPath()
    {
        var cfg = new AppConfig { Root = Path.Combine(_root, "new-workspace"), ServerRel = "EpinelPS" };
        Directory.CreateDirectory(cfg.Root);
        var other = MakeDb("old-workspace");
        var result = ArchiveDbResolver.Resolve(cfg, other, runningProbe: () => other);
        Assert.False(result.Found);
    }

    [Fact]
    public void Resolve_ReturnsNotFoundWhenNothingExists()
    {
        var cfg = new AppConfig { Root = _root, ServerRel = "EpinelPS" };

        var r = ArchiveDbResolver.Resolve(cfg, Path.Combine(_root, "missing.json"), runningProbe: () => null);

        Assert.False(r.Found);
        Assert.Equal(ArchiveDbSource.None, r.Source);
    }

    [Fact]
    public void SelectionWarning_OnlyWhenChosenDiffersFromServerDb()
    {
        var cfg = new AppConfig { Root = _root, ServerRel = "EpinelPS" };
        var serverDb = MakeDb("EpinelPS");
        var backupDb = MakeDb(@"Backup\Downloads\EpinelPS");

        var warn = ArchiveDbResolver.SelectionWarning(cfg, backupDb);
        Assert.NotNull(warn);
        Assert.Contains(serverDb, warn);

        Assert.Null(ArchiveDbResolver.SelectionWarning(cfg, serverDb));
    }

    [Fact]
    public void Scan_SkipsBackupDirectories()
    {
        MakeDb(@"Backup\EpinelPS");
        var real = MakeDb(@"Install\EpinelPS", exe: true);

        var hit = DbLocator.Scan(_root, depth: 4, deadline: Environment.TickCount64 + 10_000);

        Assert.Equal(real, hit);
    }
}
