using Laplacehub.Core;

namespace Laplacehub.Services;

/// <summary>
/// 启动时的版本检查闸口。
///
/// 以前「更新」页和「版本对齐」页各自查各自的，同一批网络请求能做两遍；现在两页合并成一页，
/// 启动检查也统一走这里：查一次、结果缓存 10 分钟，页面打开时直接复用，不重复打网络。
/// 所有失败都带 UPD-xxxx 错误码进日志，不再静默。
/// </summary>
public static class VersionWatch
{
    public static SelfUpdateCheckResult? SelfResult { get; private set; }
    public static UpdateCheckResult? ServerResult { get; private set; }
    public static DateTime CheckedAt { get; private set; } = DateTime.MinValue;
    public static bool Busy { get; private set; }

    /// <summary>10 分钟内的结果算「新」，页面打开时直接用，不再请求。</summary>
    public static bool Fresh => (DateTime.Now - CheckedAt).TotalMinutes < 10;

    public static async Task CheckAsync(AppConfig cfg, CancellationToken ct = default)
    {
        if (Busy) return;
        Busy = true;
        try
        {
            // 管理器自身
            try
            {
                SelfResult = await SelfUpdateChecker.CheckAsync(SelfUpdateChecker.DefaultManifestUrl, null, ct);
                if (SelfResult.HasUpdate)
                    AppServices.Log.Warn($"管理器有新版本 v{SelfResult.LatestVersion}（当前 v{SelfResult.CurrentVersion}）",
                        "UPD-6001", "manager update available");
                else
                    AppServices.Log.Success($"管理器已是最新 v{SelfResult.CurrentVersion}", "manager up to date");
            }
            catch (SelfUpdateException ex)
            {
                if (ex.Message.Contains("404", StringComparison.Ordinal))
                    AppServices.Log.Info("尚无已发布版本", "no published manager release");
                else
                    AppServices.Log.Info("管理器版本检查跳过：" + ex.Message, "manager update check skipped");
            }
            catch (Exception ex)
            {
                AppServices.Log.Error("管理器版本检查失败：" + ex.Message, "UPD-7001", "manager update check failed");
            }

            // 服务端
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(25));
                ServerResult = null;
                for (var attempt = 0; attempt < 2 && ServerResult is null; attempt++)
                {
                    try { ServerResult = await UpdateChecker.CheckAsync(cfg, cts.Token); }
                    catch when (attempt == 0 && !ct.IsCancellationRequested) { await Task.Delay(2000, ct); }
                }
                if (ServerResult is null) throw new OperationCanceledException();
                if (ServerResult.HasUpdate)
                    AppServices.Log.Warn($"服务端可更新：{ServerResult.CurrentVersion ?? "?"} → {ServerResult.UpstreamVersion}",
                        "UPD-6101", "server update available");
                else
                    AppServices.Log.Success($"服务端已是最新 {ServerResult.UpstreamVersion}", "server up to date");
            }
            catch (UpdateCheckException ex)
            {
                AppServices.Log.Warn("服务端版本检查跳过：" + ex.Message, ex.Code, "server update check skipped");
            }
            catch (OperationCanceledException)
            {
                AppServices.Log.Info("上游版本读取超时（可点检查重试）", "server update check timed out");
            }
            catch (Exception ex)
            {
                AppServices.Log.Error("服务端版本检查失败：" + ex.Message, "UPD-7001", "server update check failed");
            }

            CheckedAt = DateTime.Now;
        }
        finally
        {
            Busy = false;
        }
    }
}
