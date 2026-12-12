using FlaUI.Core;
using FlaUI.UIA3;

namespace Laplacehub.Tests;

/// <summary>
/// FlaUI 冒烟：显式设置 LH_SMOKE_EXE 才运行（CI 默认跳过，避免无桌面会话时误报）。
/// 本地用法：$env:LH_SMOKE_EXE='F:\[Game]Nikke_Local\Laplacehub\Laplacehub.exe'; dotnet test --filter Smoke
/// </summary>
public class SmokeTests
{
    [Fact]
    public void Launch_ShowsWindowAndCloses()
    {
        var exe = Environment.GetEnvironmentVariable("LH_SMOKE_EXE");
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return; // 未指定则视为跳过

        using var app = Application.Launch(exe);
        using var automation = new UIA3Automation();
        var win = app.GetMainWindow(automation, TimeSpan.FromSeconds(40));
        Assert.NotNull(win);

        var title = win!.Title ?? "";
        Assert.True(
            title == "Laplacehub" || title.StartsWith("首次启动", StringComparison.Ordinal),
            "意外的窗口标题：" + title);

        app.Close();
    }
}
