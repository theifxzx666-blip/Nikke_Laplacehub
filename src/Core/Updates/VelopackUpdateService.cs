using Velopack;
using Velopack.Sources;

namespace Laplacehub.Core;

public sealed record VelopackStatus(
    bool Installed, bool HasUpdate, string? Current, string? Latest, long Size, string? Error);

/// <summary>
/// Velopack 应用内更新（B11-P3）。只在安装版生效；便携/单文件版直接返回 Installed=false，
/// 继续走原来的自更新链路。
/// </summary>
public static class VelopackUpdateService
{
    const string RepoUrl = "https://github.com/theifxzx666-blip/Nikke_Laplacehub";

    static UpdateManager? _manager;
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

    static UpdateManager Manager() =>
        _manager ??= new UpdateManager(new GithubSource(RepoUrl, null, prerelease: false));

    public static async Task<VelopackStatus> CheckAsync(CancellationToken ct = default)
    {
        if (!IsInstalled()) return new(false, false, null, null, 0, null);
        try
        {
            var mgr = Manager();
            var current = mgr.CurrentVersion?.ToString();
            var update = await mgr.CheckForUpdatesAsync().WaitAsync(TimeSpan.FromSeconds(20), ct);
            if (update is null) return new(true, false, current, current, 0, null);

            var latest = update.TargetFullRelease.Version.ToString();
            return new(true, true, current, latest, update.TargetFullRelease.Size, null);
        }
        catch (Exception ex)
        {
            return new(true, false, null, null, 0, ex.Message);
        }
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
}
