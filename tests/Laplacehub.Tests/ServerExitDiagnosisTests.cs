using Laplacehub.Core;

namespace Laplacehub.Tests;

/// <summary>
/// 服务端启动失败的诊断文案。EpinelPS 把致命错误 catch 成 exit 0，
/// 只看退出码判不出原因 —— 这几条锚定的是 12-13 新机实机日志里的真实输出。
/// </summary>
public class ServerExitDiagnosisTests
{
    // 取自另一台设备的服务端原样输出（含堆栈）
    const string MissingTable = """
        Failed to clean up stale triggers for user 966409623: SQLite Error 1: 'no such table: Triggers'.
        Fatal error:
        Microsoft.Data.Sqlite.SqliteException (0x80004005): SQLite Error 1: 'no such table: Triggers'.
           at EpinelPS.LobbyServer.Messenger.MessengerTriggerUtils.CheckTriggerCondition(User user, TriggerData trigger)
        Exiting after fatal error (no console attached).
        """;

    [Fact]
    public void MissingTriggersTable_PointsAtDatabaseAndRepair()
    {
        var text = EnvController.DiagnoseExit(MissingTable);

        Assert.Contains("epinelps.db", text);
        Assert.Contains("重新安装", text);
        Assert.Contains("db.json", text);          // 要让用户知道进度不会丢
    }

    [Fact]
    public void MissingGameCommon_NamesTheFile()
    {
        var text = EnvController.DiagnoseExit("gamecommon.json does not exist, please go to our discord server");

        Assert.Contains("gamecommon.json", text);
        Assert.Contains("重装", text);
    }

    [Fact]
    public void AlreadyRunning_ExplainsTheMutex()
    {
        var text = EnvController.DiagnoseExit("EpinelPS is already running (port 443 is held by another instance).");

        Assert.Contains("443", text);
        Assert.Contains("旧进程", text);
    }

    [Fact]
    public void UnknownOutput_FallsBackToGenericHints()
    {
        var text = EnvController.DiagnoseExit("something odd happened");

        Assert.Contains("gameconfig", text);
        Assert.Contains("epinelps.db", text);
    }
}
