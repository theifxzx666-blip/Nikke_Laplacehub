using Laplacehub.Core;

namespace Laplacehub.Tests;

/// <summary>启动守护：官服把启动器升级（0.0.6.905）后，私服要能就地修回 841 与 CA。</summary>
public class ClientGuardTests
{
    [Theory]
    [InlineData("0.0.6.841", true)]
    [InlineData("0.0.6.905", false)]
    [InlineData("0.0.6.8410", false)]
    public void IsPinned_OnlyAccepts841(string version, bool expected)
        => Assert.Equal(expected, ClientGuard.IsPinned(version));

    [Fact]
    public void IsPinned_Null_IsDrift()
        => Assert.False(ClientGuard.IsPinned(null));

    [Fact]
    public void Probe_NoClientRoot_NoDrift()
    {
        using var tmp = new TempDir();
        var cfg = new AppConfig { Root = tmp.Path, ClientRel = "missing-client" };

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
        tmp.MakeFile(@"NIKKEG\NIKKE\game\nikke_Data\Plugins\x86_64\intl_cacert.pem", "# official certs\n");

        var cfg = new AppConfig { Root = tmp.Path, ClientRel = "NIKKEG" };

        var before = ClientGuard.Probe(cfg);
        Assert.True(before.LauncherDrift);
        Assert.True(before.CaDrift);

        var (changed, message) = ClientGuard.Repair(cfg);
        Assert.True(changed);
        Assert.Contains("0.0.6.841", message, StringComparison.Ordinal);

        var after = ClientGuard.Probe(cfg);
        Assert.False(after.LauncherDrift);
        Assert.False(after.CaDrift);

        // 换回来的是真 PE（内置 841），旧文件留了备份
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
        var cfg = new AppConfig { Root = tmp.Path, ClientRel = "NIKKEG" };

        // 没有启动器 = 漂移（会补一份），这里先跑一次让它补齐
        ClientGuard.Repair(cfg);
        var (changed, message) = ClientGuard.Repair(cfg);

        Assert.False(changed);
        Assert.Contains("正常", message, StringComparison.Ordinal);
    }
}
