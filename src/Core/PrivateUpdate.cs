namespace Laplacehub.Core;

internal static class PrivateUpdate
{
    internal static void Validate(ClientState client, ServerPackageState server)
    {
        if (client.Status == ClientStatus.Unknown || client.Manifest == null)
            throw new EnvException("客户端检查失败：" + client.Error);
        if (server.Status == ServerPackageStatus.Unknown || server.Manifest == null)
            throw new EnvException("服务端检查失败：" + server.Error);
        if (client.TargetVersion != server.TargetVersion)
            throw new EnvException($"发布清单尚未对齐：客户端 {client.TargetVersion}、服务端 {server.TargetVersion}，未覆盖本机文件");
        if (client.Status == ClientStatus.ClientNewer ||
            (server.LocalVersion != null && VersionService.Compare(server.LocalVersion, server.TargetVersion) > 0))
            throw new EnvException("本机版本高于发布清单，已阻止自动降级。请核对版本后单独操作。");
    }

    internal static async Task RunAsync(AppConfig cfg, JobHandle job, IProgress<string> progress)
    {
        var ct = job.Token;
        void Step(string text)
        {
            ct.ThrowIfCancellationRequested();
            job.SetStep(text);
            job.Report(0);
            progress.Report(text);
        }
        void Log(LauncherLogLevel level, string code, string prefix, string message) =>
            progress.Report($"[{code}] {message}");

        Step("1/4 · 核对双端版本与文件");
        if (cfg.OfflineMode || !PathService.IsConfigured(cfg) || cfg.ServerDir == null || cfg.ClientRoot == null)
            throw new EnvException("请联网并配置私服客户端和服务端目录");
        var c = Path.GetFullPath(cfg.ClientRoot);
        var s = Path.GetFullPath(cfg.ServerDir);
        var official = string.IsNullOrWhiteSpace(cfg.OfficialRoot) ? null : Path.GetFullPath(cfg.OfficialRoot);
        if (ProcessScanner.InRoot(c, s) || ProcessScanner.InRoot(s, c) ||
            ProcessScanner.InRoot(c, official) || ProcessScanner.InRoot(s, official) ||
            (official != null && (ProcessScanner.InRoot(official, c) || ProcessScanner.InRoot(official, s))))
            throw new EnvException($"请分别配置独立的私服目录：{c}、{s}，不得覆盖官服");
        var processes = ProcessScanner.MustClose(ProcessScanner.FindClients(cfg));
        if (processes.Count != 0)
            throw new EnvException("请先退出游戏和启动器：" + string.Join("、", processes.Select(p => $"{p.Name} ({p.Id})")));
        var clientTask = ClientManager.CheckAsync(cfg, true, ct, force: true);
        var serverTask = ServerPackageManager.CheckAsync(cfg, ct);
        await Task.WhenAll(clientTask, serverTask);
        var client = await clientTask;
        var server = await serverTask;
        Validate(client, server);
        var manifest = client.Manifest!;
        progress.Report($"目标 {manifest.Version} · 客户端 {client.LocalVersion} → {c} · 服务端 {server.LocalVersion} → {s}");
        var archive = await ClientManager.DownloadPatchArchiveAsync(manifest, ct, job, Log);
        ClientManager.VerifyPatchArchive(archive, manifest.Patches);

        async Task UpdateServer()
        {
            ct.ThrowIfCancellationRequested();
            Step("3/4 · 更新服务端与功能补丁");
            if (server.Status != ServerPackageStatus.Installed)
                await ServerPackageManager.InstallAsync(cfg, server.Manifest!, job, Log, ct, verifyFeatures: true);
            else progress.Report("服务端版本一致，继续核验功能补丁");
        }
        Step("2/4 · 更新客户端与客户端补丁");
        if (client.Status == ClientStatus.NotInstalled) await ClientManager.InstallAsync(cfg, manifest, job, Log, ct, UpdateServer);
        else if (client.Status == ClientStatus.UpdateAvailable) await ClientManager.UpdateAsync(cfg, client, job, Log, ct, UpdateServer);
        else if (client.Status == ClientStatus.NeedsRepair) await ClientManager.RepairAsync(cfg, client, job, Log, ct, UpdateServer);
        else await UpdateServer();

        Step("4/4 · 复核双端与补丁");
        await PrivatePatchCheck.RunAsync(cfg, job, progress);
        ct.ThrowIfCancellationRequested();
        if (VersionService.ReadServer(cfg).Version != manifest.Version || ClientManager.ReadLocalVersion(c) != manifest.Version)
            throw new EnvException("双端版本复核失败，请查看更新日志");
        job.Report(100, "双端及补丁已复核");
    }
}
