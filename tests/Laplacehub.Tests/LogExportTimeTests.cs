using Laplacehub.Core;
using Laplacehub.Services;
using Xunit;

namespace Laplacehub.Tests;

/// <summary>
/// 日志导出时间列。2026-12-13 那台机器导出的「服务端日志」里，
/// 所有响应体续行都显示成「导出那一刻」，其中一行还变成 00:00:00 ——
/// 原因是 ExtractTime 拿整行找 h:mm:ss（JSON 里的 "2026-12-03T00:00:00Z" 会命中），
/// 找不到就退回 DateTime.Now。导出件是拿去对时间线的，编时间比留空更糟。
/// </summary>
public class LogExportTimeTests
{
    [Fact]
    public void FormatLine_NoTimestamp_LeavesTimeColumnBlank()
    {
        var line = LogService.FormatLine(new LogEntry(default, LogLevel.Info, "{ \"championArenaBadgeData\": {} }"));

        Assert.StartsWith("  ", line);
        Assert.DoesNotContain("0001-01-01", line);
        Assert.DoesNotContain(DateTime.Now.ToString("yyyy-MM-dd"), line);
        Assert.Contains("{ \"championArenaBadgeData\": {} }", line);
    }

    [Fact]
    public void FormatLine_WithTimestamp_KeepsStandardPrefix()
    {
        var t = new DateTime(2026, 12, 13, 15, 36, 9);
        var line = LogService.FormatLine(new LogEntry(t, LogLevel.Info, "POST /v1/wallet/get: 200"));

        Assert.StartsWith("2026-12-13 15:36:09 [信息] POST /v1/wallet/get: 200", line);
    }

    [Fact]
    public void TimeText_Default_IsEmpty_SoTableHasNoFakeTime()
    {
        Assert.Equal("", new LogEntry(default, LogLevel.Info, "x").TimeText);
        Assert.Equal("15:36:09", new LogEntry(new DateTime(2026, 12, 13, 15, 36, 9), LogLevel.Info, "x").TimeText);
    }

    [Fact]
    public void Csv_NoTimestamp_LeavesTimeCellEmpty()
    {
        var csv = LogService.ToCsv(new[] { new LogEntry(default, LogLevel.Info, "body") });
        var row = csv.Split('\n')[1];

        Assert.StartsWith(",信息,", row.TrimEnd('\r'));
    }
}
