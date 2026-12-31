namespace Laplacehub.Core;

internal static class PrivatePatchCheck
{
    internal static async Task RunAsync(AppConfig cfg, JobHandle job, IProgress<string> progress)
    {
        var ct = job.Token;
        if (cfg.ServerExePath is not { } exe || !File.Exists(exe))
            throw new EnvException("请在版更管理安装 EpinelPS 或补齐服务端路径");
        void Report(ServerFeaturePatches.State row) =>
            progress.Report($"[服务端补丁] {row.Patch.Id} {row.Patch.Name} · {row.Status} · {row.Detail}");
        bool MissingFeatures()
        {
            using var input = File.OpenRead(exe);
            var rows = ServerFeaturePatches.Inspect(input);
            foreach (var row in rows) Report(row);
            return rows.Any(row => row.Status == "缺少探针");
        }

        progress.Report("正在核验服务端功能补丁…");
        if (MissingFeatures())
        {
            if (cfg.OfflineMode) throw new EnvException("缺少服务端功能补丁，请在版更管理导入独立补丁包");
            if (ServerHost.FindRunning(cfg) is not null || ProcessScanner.FindClients(cfg).Count != 0)
                throw new EnvException("需要补齐功能补丁，请先退出游戏和服务端");
            job.SetStep("下载独立功能补丁");
            var zip = await FeaturePatchPackage.DownloadAsync(job, ct);
            progress.Report(FeaturePatchPackage.Apply(cfg, zip, Report, ct));
            if (MissingFeatures()) throw new EnvException("UPD-2100 服务端补丁复核未通过");
        }
        if (!cfg.LaunchClientWithServer) return;
        if (cfg.OfflineMode)
        {
            progress.Report("离线启动：跳过云端证书与启动器比对，继续检查本地加密库");
            return;
        }
        // 客户端已和构建兼容记录对齐（如 155.6.11 / 启动器 935）时，云端 154 补丁清单
        // （旧 841 启动器）已不适用：硬套只会把启动器降级。启动器/证书由 ClientGuard 在启动时
        // 就地校验，sodium 由 EnvController 单独核对，这里不拿旧清单拦启动。
        var compat = cfg.EffectiveCompatibility;
        var localVersion = ClientManager.ReadLocalVersion(ClientManager.Root(cfg));
        if (!string.IsNullOrWhiteSpace(compat.GameVersion) &&
            string.Equals(localVersion, compat.GameVersion, StringComparison.OrdinalIgnoreCase))
        {
            progress.Report($"[游戏客户端补丁] 客户端 {localVersion} 与构建兼容记录一致，跳过旧版补丁清单比对");
            return;
        }
        job.SetStep("核验游戏客户端补丁");
        progress.Report("正在核对证书、启动器和加密库…");
        var manifest = await ClientManager.LoadManifestAsync(cfg, ct);
        var archive = await ClientManager.DownloadPatchArchiveAsync(manifest, ct);
        Task<ClientPatchStatus> ReadAsync() => ClientManager.GetPatchStatusAsync(cfg, manifest, null, ct, archive);
        var status = await ReadAsync();
        if (status.Error is not null) throw new EnvException("客户端补丁核验失败：" + status.Error);
        if (!ClientPatcher.AllApplied(status))
        {
            if (ProcessScanner.FindClients(cfg).Count != 0) throw new EnvException("请退出游戏后再补齐客户端补丁");
            if (ClientManager.ReadLocalVersion(ClientManager.Root(cfg)) != manifest.Version)
                throw new EnvException("客户端版本与补丁清单不一致，请先到版更管理核对版本");
            progress.Report("正在补齐：" + string.Join("、", ClientPatcher.Missing(status)));
            await ClientManager.ApplyPatchesOnlyAsync(cfg, manifest,
                (_, code, _, message) => progress.Report($"[{code}] {message}"), ct, archive);
            status = await ReadAsync();
            if (status.Error is not null || !ClientPatcher.AllApplied(status))
                throw new EnvException("客户端补丁复核失败：" + (status.Error ?? string.Join("、", ClientPatcher.Missing(status))));
        }
        progress.Report("[游戏客户端补丁] 证书、启动器和加密库已就绪（3/3）");
    }
}
