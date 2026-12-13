using Laplacehub.Services;
using Velopack;
using Velopack.Sources;

namespace Laplacehub.Core;

/// <summary>
/// 一次 Velopack 检查的结论。<c>Diagnosis</c> 与 <c>Advice</c> 只在失败时有值：
/// 前者是逐通道实测（直连 / 代理 / 镜像），后者是一句能执行的话（UP-02）。
/// </summary>
public sealed record VelopackStatus(
    bool Installed, bool HasUpdate, string? Current, string? Latest, long Size, string? Error,
    IReadOnlyList<string>? Diagnosis = null, string? Advice = null)
{
    public IReadOnlyList<string> Channels => Diagnosis ?? [];
}

/// <summary>
/// Velopack 应用内更新（B11-P3）。只在安装版生效；便携/单文件版直接返回 Installed=false，
/// 继续走原来的自更新链路。
///
/// 2026-12-13：<c>GithubSource</c> 换成带代理感知的下载器（<see cref="ProxiedFileDownloader"/>）。
/// 原来的裸 <c>HttpClient</c> 在国内直连 <c>github.com:443</c> 必超时，用户看到的就是「每次报错」。
/// 代理出口变了（设置里改地址、开关代理软件）会重建管理器，不需要重启工作台。
/// </summary>
public static class VelopackUpdateService
{
    const string RepoUrl = "https://github.com/theifxzx666-blip/Nikke_Laplacehub";

    static UpdateManager? _manager;
    static string _managerChannel = "";
    static ProxiedFileDownloader? _downloader;
    static UpdateInfo? _pending;

    public static bool IsInstalled()
    {
        try
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            if (File.Exists(Path.Combine(dir.FullName, "Update.exe"))) return true;
            return dir.Parent is { } parent && File.Exists(Path.Combine(parent.FullName, "Update.exe"));
        }
        catch { return false; }
    }

    static UpdateManager Manager()
    {
        var channel = NetProxy.Describe();
        if (_manager is not null && _managerChannel == channel) return _manager;

        _downloader?.Dispose();
        _downloader = new ProxiedFileDownloader();
        _manager = new UpdateManager(new GithubSource(RepoUrl, null, prerelease: false, _downloader));
        _managerChannel = channel;
        LogService.Current?.Info("Velopack 通道：" + channel, "velopack channel");
        return _manager;
    }

    public static async Task<VelopackStatus> CheckAsync(CancellationToken ct = default)
    {
        if (!IsInstalled()) return new(false, false, null, null, 0, null);

        string? current = null;
        try
        {
            var mgr = Manager();
            current = mgr.CurrentVersion?.ToString();
            var update = await mgr.CheckForUpdatesAsync().WaitAsync(TimeSpan.FromSeconds(20), ct);
            if (update is null) return new(true, false, current, current, 0, null);

            var latest = update.TargetFullRelease.Version.ToString();
            return new(true, true, current, latest, update.TargetFullRelease.Size, null);
        }
        catch (Exception ex)
        {
            var error = DescribeFailure(ex);
            LogService.Current?.Warn("Velopack 检查失败：" + error, "UPD-7002", "velopack check failed");

            // 失败才诊断：成功路径不额外打网络。整体自限 8 秒，不让「报错」变成「再等 8 秒」。
            IReadOnlyList<NetChannel> channels;
            try
            {
                using var diagCts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                channels = await NetDiagnostics.ProbeAsync(diagCts.Token);
            }
            catch (Exception diagEx)
            {
                LogService.Current?.Warn("网络通道诊断失败：" + diagEx.Message, "UPD-7003", "net diagnostics failed");
                channels = [];
            }

            return new(true, false, current, null, 0, error,
                NetDiagnostics.Format(channels), NetDiagnostics.Advice(channels));
        }
    }

    /// <summary>把 Velopack 抛出来的异常翻成用户能读懂的一句；原文进日志。</summary>
    static string DescribeFailure(Exception ex)
    {
        if (ex is TimeoutException)
            return "GitHub 源在 20 秒内没有返回（连接超时）";
        var reason = NetDiagnostics.Explain(ex);
        return $"GitHub 源连接失败：{reason}";
    }

    /// <summary>下载并暂存更新；成功后调用 <see cref="ApplyAndRestart"/>。</summary>
    public static async Task DownloadAsync(Action<int> progress, CancellationToken ct)
    {
        var mgr = Manager();
        var update = await mgr.CheckForUpdatesAsync().WaitAsync(TimeSpan.FromSeconds(20), ct)
            ?? throw new InvalidOperationException("没有可用更新。");
        await mgr.DownloadUpdatesAsync(update, progress, ct);
        _pending = update;
    }

    public static void ApplyAndRestart()
    {
        if (_pending is null) throw new InvalidOperationException("更新还没下载完。");
        Manager().ApplyUpdatesAndRestart(_pending);
    }

    public static string Repo => RepoUrl;

    /// <summary>§2 关键数据只放得下 repo 短名（owner/name），全 URL 进 §4 详情。</summary>
    public static string RepoShort => RepoUrl.Replace("https://github.com/", "");

    /// <summary>当前检查用的出口（面板上显示「更新源 … · 直连 / 代理 127.0.0.1:7897」）。</summary>
    public static string Channel => NetProxy.Describe();
}
