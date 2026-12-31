using Laplacehub.Core;
using Xunit;

namespace Laplacehub.Tests;

public class WorkbenchRegressionTests
{
    [Theory]
    [InlineData("POST /test: 500", LogLevel.Error, "HTTP 500")]
    [InlineData("GET /test: 403", LogLevel.Warning, "HTTP 403")]
    [InlineData("GET /test: 200", LogLevel.Success, null)]
    [InlineData("[ERR] UPD-7001", LogLevel.Error, "UPD-7001")]
    [InlineData("Executed DbCommand", LogLevel.Debug, null)]
    public void ServerLogPreservesOriginal(string text, LogLevel level, string? code)
    {
        var entry = Views.LogPanel.ParseServerLine(text);
        Assert.Equal(text, entry.Text);
        Assert.Equal(level, entry.Level);
        Assert.Equal(code, entry.Code);
        if (level == LogLevel.Debug) Assert.Equal("已执行数据库命令", entry.TextEn);
    }

    [Fact]
    public void UnnamedEventDoesNotRepeatId() =>
        Assert.DoesNotContain("9345", new EventItemRow { Id = 9345 }.Title);

    [Fact]
    public void UnknownTypeDoesNotPassPreflight() =>
        Assert.False(new EventItemRow { Id = 3, SystemTypeName = "unknown" }.CanEnable);

    [Fact]
    public void MissingLinkedEventBlocksBanner() =>
        Assert.False(new EventBannerRow { Id = 3, EventId = 7, SystemTypeName = "StoryEvent" }.CanEnable);
}
