using Laplacehub.Core;

namespace Laplacehub.Tests;

/// <summary>启动守护：官服把启动器升级（如 0.0.6.905）后，私服要能就地修回兼容记录钉定的启动器与 CA。</summary>
public class ClientGuardTests
{
    static AppConfig Cfg() => new() { Compatibility = null };

    [Theory]
    [InlineData("0.0.6.935", true)]
    [InlineData("0.0.6.905", false)]
    [InlineData("0.0.6.9350", false)]
    public void IsPinned_OnlyAccepts935(string version, bool expected)
        => Assert.Equal(expected, ClientGuard.IsPinned(version, Cfg()));

    [Fact]
    public void IsPinned_Null_IsDrift()
        => Assert.False(ClientGuard.IsPinned(null, Cfg()));

    [Fact]
    public void Probe_NoClientRoot_NoDrift()
    {
        using var tmp = new TempDir();
        var cfg = new AppConfig { Root = tmp.Path, ClientRel = "missing-client", Compatibility = null };

        Assert.False(ClientGuard.Probe(cfg).Any);
    }

    [Fact]
    public void Repair_RestoresLauncherAndCa()
    {
        using var tmp = new TempDir();
        tmp.MakeDir("NIKKEG", "Launcher");
        tmp.MakeDir("NIKKEG", @"NIKKE\game\nikke_Data\Plugins\x86_64");
        tmp.MakeDir("NIKKEG", @"Launcher\intl_service");
        // 官服更新后的样子：启动器换了、证书里的私服 CA 没了
        tmp.MakeFile(@"NIKKEG\Launcher\nikke_launcher.exe", "updated-by-official");
        tmp.MakeFile(@"NIKKEG\Launcher\intl_service\intl_cacert.pem", "# official certs\n");
        tmp.MakeFile(@"NIKKEG\Launcher\cacert.pem", "# official certs\n");
        tmp.MakeFile(@"NIKKEG\NIKKE\game\nikke_Data\Plugins\x86_64\intl_cacert.pem", "# official certs\n");

        var cfg = new AppConfig { Root = tmp.Path, ClientRel = "NIKKEG", Compatibility = null };

        var before = ClientGuard.Probe(cfg);
        Assert.True(before.LauncherDrift);
        Assert.True(before.CaDrift);

        var (changed, message) = ClientGuard.Repair(cfg);
        Assert.True(changed);
        Assert.Contains("0.0.6.935", message, StringComparison.Ordinal);

        var after = ClientGuard.Probe(cfg);
        Assert.False(after.LauncherDrift);
        Assert.False(after.CaDrift);

        // 启动器目录下的 intl_cacert.pem 不能动（935 启动器完整性校验会判损坏）
        Assert.Equal("# official certs\n",
            File.ReadAllText(Path.Combine(tmp.Path, "NIKKEG", @"Launcher\intl_service\intl_cacert.pem")));

        // 启动器信任库 Launcher\cacert.pem 要带上私服 CA（启动时会被 HoldCacert 锁住防重写）
        var cacert = File.ReadAllText(Path.Combine(tmp.Path, "NIKKEG", @"Launcher\cacert.pem"));
        Assert.Contains("official certs", cacert, StringComparison.Ordinal);
        Assert.Contains("BEGIN CERTIFICATE", cacert, StringComparison.Ordinal);
        Assert.True(cacert.Length > "# official certs\n".Length + 500);

        // 换回来的是真 PE（内置 935），旧文件留了备份
        var launcher = Path.Combine(tmp.Path, "NIKKEG", "Launcher", "nikke_launcher.exe");
        var head = File.ReadAllBytes(launcher);
        Assert.True(head.Length > 2 && head[0] == (byte)'M' && head[1] == (byte)'Z');
        Assert.NotEmpty(Directory.GetFiles(Path.GetDirectoryName(launcher)!, "nikke_launcher.exe.bak-*"));
    }

    [Fact]
    public void Repair_Healthy_DoesNothing()
    {
        using var tmp = new TempDir();
        tmp.MakeDir("NIKKEG", "Launcher");
        var cfg = new AppConfig { Root = tmp.Path, ClientRel = "NIKKEG", Compatibility = null };

        // 没有启动器 = 漂移（会补一份），这里先跑一次让它补齐
        ClientGuard.Repair(cfg);
        var (changed, message) = ClientGuard.Repair(cfg);

        Assert.False(changed);
        Assert.Contains("正常", message, StringComparison.Ordinal);
    }

    [Fact]
    public void HoldCacert_BlocksLauncherRewriteUntilReleased()
    {
        using var tmp = new TempDir();
        tmp.MakeDir("NIKKEG", "Launcher");
        var cacert = tmp.MakeFile(@"NIKKEG\Launcher\cacert.pem", "# official certs + myCA\n");
        var cfg = new AppConfig { Root = tmp.Path, ClientRel = "NIKKEG", Compatibility = null };

        Assert.True(ClientGuard.HoldCacert(cfg));
        try
        {
            // 模拟启动器启动时用内嵌官服 CA 包重写 cacert.pem → 被锁挡住
            Assert.Throws<IOException>(() => File.WriteAllText(cacert, "# official only\n"));
            Assert.Contains("myCA", File.ReadAllText(cacert), StringComparison.Ordinal);
        }
        finally { ClientGuard.ReleaseCacert(); }
        File.WriteAllText(cacert, "# rewritten\n");
        Assert.Equal("# rewritten\n", File.ReadAllText(cacert));
    }

    [Fact]
    public void HoldCacert_MissingFile_ReturnsFalse()
    {
        using var tmp = new TempDir();
        var cfg = new AppConfig { Root = tmp.Path, ClientRel = "NIKKEG", Compatibility = null };
        Assert.False(ClientGuard.HoldCacert(cfg));
        ClientGuard.ReleaseCacert();
    }
}
