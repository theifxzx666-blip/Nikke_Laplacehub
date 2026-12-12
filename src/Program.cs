using System;
using Velopack;

namespace Laplacehub;

/// <summary>
/// 入口（B11-P2）：Velopack 的安装/更新/卸载钩子必须在 WPF 初始化之前跑。
/// 非安装版（便携 exe）下 VelopackApp.Run() 是空操作，不影响现有便携用法。
/// </summary>
public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        VelopackApp.Build().Run();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}