namespace Laplacehub.Core;

/// <summary>跨页面共享的服务端就绪状态；P2 页面刷新，Shell 据此灰显 GM 项。</summary>
public static class LauncherState
{
    internal static Task StartupEnvironment { get; set; } = Task.CompletedTask;
    public static bool ServerReady { get; private set; }
    public static bool GmConnecting { get; private set; }
    public static bool OfflineMode { get; private set; }
    public static EnvReport? EnvReport { get; private set; }
    public static string? GmError { get; private set; }
    public static bool SimulateStopped => Environment.GetCommandLineArgs()
        .Any(a => a.Equals("--server-stopped", StringComparison.OrdinalIgnoreCase));

    public static event Action? Changed;
    public static event Action<string>? PageRequested;
    public static event Action? AutoConnectRequested;

    public static void SetServerReady(bool ready)
    {
        ServerReady = ready;
        Changed?.Invoke();
    }

    public static void RequestPage(string id) => PageRequested?.Invoke(id);
    public static void RequestAutoConnect() => AutoConnectRequested?.Invoke();

    public static void SetEnvReport(EnvReport? report)
    {
        EnvReport = report;
        Changed?.Invoke();
    }

    public static void SetOffline(bool offline)
    {
        OfflineMode = offline;
        Changed?.Invoke();
    }

    public static void SetGmConnecting(bool connecting)
    {
        GmConnecting = connecting;
        Changed?.Invoke();
    }

    public static void SetGmError(string? error)
    {
        GmError = error;
        Changed?.Invoke();
    }

    /// <summary>启动阶段(Shell 尚未 attach Toast)留下的提示，Shell 显示后取走弹一次。</summary>
    public static (string Title, string Message)? PendingNotice { get; private set; }

    public static void SetPendingNotice(string title, string message) => PendingNotice = (title, message);

    public static (string Title, string Message)? TakePendingNotice()
    {
        var n = PendingNotice;
        PendingNotice = null;
        return n;
    }
}
