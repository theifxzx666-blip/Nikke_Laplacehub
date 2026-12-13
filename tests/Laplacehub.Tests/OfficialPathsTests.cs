using Laplacehub.Core;

namespace Laplacehub.Tests;

/// <summary>
/// 官服目录判据的回归测试。
/// 2026-12-13 的反馈是「同一个目录，一键体检说正常、启动页横幅说无效」——
/// 因为体检窗口走 <see cref="OfficialPaths.Normalize"/>，横幅走 EnvCheck 里手拼的
/// 「根\NIKKE\sail_files\sail_version.dat」。两边现在统一到 OfficialPaths，
/// 这里把「两种填法都要认」钉成测试，别让手拼判据偷偷回来。
/// </summary>
public class OfficialPathsTests
{
    /// <summary>父目录形态：…\game\NIKKE\sail_files\sail_version.dat，用户填 game 这一层。</summary>
    [Fact]
    public void Normalize_ParentLayer_IsValid()
    {
        using var t = new TempDir();
        t.MakeFile(@"NIKKE\sail_files\sail_version.dat");

        Assert.True(OfficialPaths.IsValid(t.Path));
        Assert.Equal(t.Path, OfficialPaths.Normalize(t.Path));
    }

    /// <summary>同一份目录，用户填到 NIKKE 这一层：也要认，并归一化回父目录。</summary>
    [Fact]
    public void Normalize_NikkeLayer_IsValid()
    {
        using var t = new TempDir();
        t.MakeFile(@"NIKKE\sail_files\sail_version.dat");
        var nikke = Path.Combine(t.Path, "NIKKE");

        Assert.True(OfficialPaths.IsValid(nikke));
        Assert.Equal(t.Path, OfficialPaths.Normalize(nikke));
    }

    /// <summary>只有 Launcher 没有 sail_files 的安装也要认（部分版本没有 sail 表）。</summary>
    [Fact]
    public void Normalize_NikkeLauncherOnly_IsValid()
    {
        using var t = new TempDir();
        t.MakeFile(@"NIKKE\Launcher\nikke_launcher.exe");
        var nikke = Path.Combine(t.Path, "NIKKE");

        Assert.True(OfficialPaths.IsValid(nikke));
        Assert.Equal(t.Path, OfficialPaths.Normalize(nikke));
    }

    /// <summary>空目录 / 不存在的路径都判无效，不能因为「目录能建」就当官服根。</summary>
    [Fact]
    public void Normalize_EmptyOrMissing_IsInvalid()
    {
        using var t = new TempDir();
        Assert.False(OfficialPaths.IsValid(t.Path));
        Assert.False(OfficialPaths.IsValid(Path.Combine(t.Path, "不存在")));
        Assert.False(OfficialPaths.IsValid(null));
        Assert.False(OfficialPaths.IsValid("   "));
    }
}
