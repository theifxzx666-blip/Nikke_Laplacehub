using System.Text.Json.Nodes;
using Laplacehub.Core;

namespace Laplacehub.Tests;

/// <summary>
/// 服务端 appsettings 的请求行开关。
///
/// 2026-12-13 的现场是「账号密码校验通过、authtoken 已下发，之后零请求」，
/// 但包内 appsettings 把 Microsoft.AspNetCore 压到 Warning，连带压掉了 Kestrel 的
/// Request starting —— 分不清「客户端没发」还是「发了没到本地」。这里锁住三件事：
/// 幂等、只动这一个键、坏文件不能挡住启动。
/// </summary>
public class ServerRequestLogTests
{
    static string NewDir(string json)
    {
        var dir = Path.Combine(Path.GetTempPath(), "lph-reqlog-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "appsettings.json"), json);
        return dir;
    }

    const string Shipped = """
    {
      "ConnectionStrings": {
        "EpinelPSConnection": "Data Source=\"(startupDirectory)/epinelps.db\"",
        "EpinelPSConnectionType": "sqlite"
      },
      "Logging": {
        "LogLevel": {
          "Default": "Information",
          "Microsoft.AspNetCore": "Warning"
        }
      },
      "AllowedHosts": "*"
    }
    """;

    [Fact]
    public void OpensRequestCategory_AndKeepsEverythingElse()
    {
        var dir = NewDir(Shipped);
        try
        {
            var msg = ServerPreflight.EnsureRequestLog(dir);

            Assert.StartsWith("已开启", msg);

            var root = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "appsettings.json")))!;
            var levels = root["Logging"]!["LogLevel"]!;

            Assert.Equal("Information", levels[ServerPreflight.RequestLogCategory]!.ToString());
            // 其它信号不能被顺手放开或被抹掉
            Assert.Equal("Warning", levels["Microsoft.AspNetCore"]!.ToString());
            Assert.Equal("Information", levels["Default"]!.ToString());
            Assert.Equal("*", root["AllowedHosts"]!.ToString());
            Assert.Contains("epinelps.db", root["ConnectionStrings"]!["EpinelPSConnection"]!.ToString());
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void SecondRun_IsNoOp()
    {
        var dir = NewDir(Shipped);
        try
        {
            ServerPreflight.EnsureRequestLog(dir);
            var first = File.ReadAllText(Path.Combine(dir, "appsettings.json"));

            var msg = ServerPreflight.EnsureRequestLog(dir);
            var second = File.ReadAllText(Path.Combine(dir, "appsettings.json"));

            Assert.Equal("请求日志已开启", msg);
            Assert.Equal(first, second);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void BrokenJson_DoesNotThrow()
    {
        var dir = NewDir("{ this is not json");
        try
        {
            var msg = ServerPreflight.EnsureRequestLog(dir);
            Assert.Contains("失败", msg);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void MissingFile_IsSkipped()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lph-reqlog-none-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var msg = ServerPreflight.EnsureRequestLog(dir);
            Assert.Contains("跳过", msg);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void State_ReportsCurrentLevel()
    {
        var dir = NewDir(Shipped);
        try
        {
            Assert.Equal("Warning", ServerPreflight.RequestLogState(dir));
            ServerPreflight.EnsureRequestLog(dir);
            Assert.Equal("Information", ServerPreflight.RequestLogState(dir));
        }
        finally { Directory.Delete(dir, true); }
    }
}
