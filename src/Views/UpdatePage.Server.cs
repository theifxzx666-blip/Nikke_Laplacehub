using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Laplacehub.Core;
using Laplacehub.Services;

namespace Laplacehub.Views;

public sealed partial class UpdatePage
{
    async Task VerifyServerPackageAsync()
    {
        var (ver, account, err) = await ServerPackageManager.VerifyAsync(_cfg, CancellationToken.None);
        AppServices.Dialog.Info(Window.GetWindow(this), "服务端程序", err is null ? $"文件完整，版本 {ver}。\r\n默认账号 {account}" : "校验失败：" + err);
    }

    async Task RunServerPackageAsync(string action, string? localZip = null)
    {
        if (_serverPkg?.Manifest is null) { await CheckServerAsync(); if (_serverPkg?.Manifest is null) return; }
        var m = _serverPkg!.Manifest!;
        var msg = action == "feature" ? "应用服务端功能补丁会校验包内探针，然后停止并备份当前服务端。存档将保留，完成后请按需启动。继续？" : action == "update" ? $"把服务端程序更新到 {m.Version}？会先备份现有目录，db.json 不覆盖。" : $"安装/重装服务端程序到 {ServerPackageManager.Root(_cfg)}？会先备份现有目录，db.json 不覆盖。";
        if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "服务端程序", msg)) return;

        if (!JobManager.TryStart(JobKind.Server, action == "update" ? "服务端程序 更新" : "服务端程序 安装", out var job))
        {
            AppServices.Log.Info("服务端任务已在运行，忽略本次点击", "job busy");
            return;
        }

        using var transferScope = job.RouteDownload();
        var lastProgress = DateTime.Now;
        var lastWarn = DateTime.MinValue;
        var watchdog = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        watchdog.Tick += (_, _) =>
        {
            if ((DateTime.Now - lastProgress).TotalSeconds <= 60) return;
            if ((DateTime.Now - lastWarn).TotalSeconds < 60) return;
            lastWarn = DateTime.Now;
            job.Download!.Note("安装暂无新进度，请检查网络连接。", LogLevel.Warning);
        };
        watchdog.Start();
        // 百分比/速率/剩余统一交给底部下载管理器，这里只把进度回报给 JobHandle。
        var progress = new Progress<SelfUpdateProgress>(p =>
        {
            lastProgress = DateTime.Now;
            job.Report(p);
        });
        try
        {
            job.SetStep("下载服务端包");
            await ServerPackageManager.InstallAsync(_cfg, m, progress, (level, code, prefix, message) =>
            {
                AppServices.Log.Update(level, code, message);
                Post(() =>
                {
                    if (_bottomLog is not null) _bottomLog.Text = $"[{code}] {message}";
                });
            }, job.Token, localZip, verifyFeatures: true);
            ServerCache.InvalidateProbe();
            await CheckFeaturesAsync();
            await CheckServerAsync();
            AppServices.Dialog.Info(Window.GetWindow(this), "服务端程序", $"服务端程序已安装 {m.Version}。\r\n默认账号 {m.DefaultAccount}");
        }
        catch (OperationCanceledException)
        {
            job.Cancel();
            AppServices.Log.Warn("服务端安装已取消", "JOB-0100", "server install canceled");
        }
        catch (Exception ex)
        {
            job.Failed = true;
            AppServices.Log.Error("服务端程序安装失败：" + ex.Message, "LOG-0200", "server install failed");
            if (ex.Message.Contains("UPD-2100"))
            {
                AppServices.Dialog.Error(Window.GetWindow(this), "服务端包预检未通过", ex.Message);
                return;
            }
            ServerPackageManager.RestoreLatestBackup(_cfg);
            AppServices.Dialog.Error(Window.GetWindow(this), "服务端程序", "安装失败：" + ex.Message + "\r\n\r\n已尝试还原上一次服务端备份；若仍无法启动，可点「导入服务端文件…」。");
        }
        finally
        {
            // 以前这个计时器不停：装完/失败后每 10 秒还往日志里刷「安装无进展」，
            // 反馈里的日志一大半都是它。
            watchdog.Stop();
            job.Dispose();
        }
    }

    void BuildGm()
    {
        AddHero("GM 模块", new StatusChip("随主程序", StatusTone.Muted), "GM 模块随 Laplacehub 主程序发布，没有独立版本。", "");
    }

    async Task CheckServerAsync()
    {
        if (LauncherState.OfflineMode) { SetItemStatus(Comp.Server, "离线", Color.FromRgb(138, 143, 152)); return; }
        SetItemStatus(Comp.Server, "检查中…", Color.FromRgb(226, 184, 86));
        _serverPkg = await ServerPackageManager.CheckAsync(_cfg, CancellationToken.None);
        var pkgChip = StatusPresenter.ServerPackage(_serverPkg.Status);
        SetItemStatus(Comp.Server, pkgChip.Text, C(pkgChip.Tone));
        SetItemSub(Comp.Server, _serverPkg.Status == ServerPackageStatus.Unknown
            ? "检查失败"
            : _serverPkg.LocalVersion ?? _serverPkg.TargetVersion);

        // OPT-02：静态缓存不再只看目录在不在——递归数一次文件与体积（300ms 级，后台线程做）。
        try { _cache = await Task.Run(() => ServerCache.Probe(_cfg)); }
        catch (Exception ex) { AppServices.Log.Warn("静态缓存统计失败：" + ex.Message); }

        // 包信息与缓存都已经拿到，先刷一次：上游版本要连着 GitHub 25 秒，
        // 不能让「安装状态 / 补丁集 / 静态缓存」陪着一起等。
        RefreshPanel();

        if (_serverPkg.Status == ServerPackageStatus.Unknown)
        {
            AppServices.Log.Warn("服务端包检查失败：" + _serverPkg.Error, "UPD-5011", "server package check failed");
            RefreshPanel();
            return;
        }

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            _server = null;
            for (var attempt = 0; attempt < 2 && _server is null; attempt++)
            {
                try { _server = await UpdateChecker.CheckAsync(_cfg, cts.Token); }
                catch when (attempt == 0) { await Task.Delay(2000); }
            }
            if (_server is null) throw new TimeoutException("25 秒未返回");
            _serverUpstreamNote = null;
            var upstream = StatusPresenter.ServerUpstream(_server.HasUpdate);
            SetItemStatus(Comp.Server, upstream.Text, C(upstream.Tone));
            SetItemSub(Comp.Server, _server?.CurrentVersion ?? VersionService.ReadServer(_cfg).Version ?? "—");
        }
        catch (Exception ex)
        {
            // 上游是 GitHub 的匿名接口（按出口 IP 限流）。它挂了只说明「最新提交/新版本号」
            // 这条信息缺了 —— 本机装没装、服务端包是哪个版本，Gitee 清单已经给了答案。
            // 以前这里无条件把整行改成「检查失败」，于是限流时用户看到的是「服务端检查失败」，
            // 自然也不会去点更新。现在：包状态未知才标红，否则只记一句「上游暂缓」。
            var limited = (ex as UpdateCheckException)?.Code == "UPD-0003" ||
                          ex.Message.Contains("403", StringComparison.Ordinal);
            _serverUpstreamNote = limited
                ? "上游暂缓 · GitHub 限流，10 分钟后自动重试"
                : "上游未读到 · " + ex.Message;
            if (_serverPkg?.Status is null or ServerPackageStatus.Unknown)
                SetItemStatus(Comp.Server, "检查失败", Color.FromRgb(214, 84, 84));
            AppServices.Log.Info(
                (limited ? "上游版本检查暂缓（GitHub 限流，已进入冷却）" : "上游版本读取失败（可点检查重试）") + "：" + ex.Message,
                limited ? "UPD-0003" : "UPD-0001");
        }
        RefreshPanel();
    }

    void BuildServer()
    {
        var pkg = _serverPkg;
        var exe = _cfg.ServerExePath;
        var installed = exe is not null && File.Exists(exe);
        var managed = pkg?.Managed == true;
        var versioned = VersionService.ReadServer(_cfg);

        // 只在「确实装过、且包信息读到了」时自动接管；检查失败时不要写一个 "?" 进去
        if (installed && !managed && pkg is { Status: not ServerPackageStatus.Unknown })
        {
            try
            {
                ServerPackageManager.MarkManaged(_cfg, pkg.LocalVersion ?? versioned.Version ?? "?", pkg.Manifest?.DefaultAccount ?? "");
                AppServices.Log.Info("已自动接管现有服务端", "UPD-0000");
                managed = true;
            }
            catch (Exception ex) { LogService.Current?.Warn("自动接管服务端失败：" + ex.Message); }
        }

        var installChip = StatusPresenter.ServerInstallState(installed, managed);
        var hasUpdate = _server?.HasUpdate == true || pkg?.Status == ServerPackageStatus.UpdateAvailable;
        var local = _server?.CurrentVersion ?? pkg?.LocalVersion ?? versioned.Version ?? "—";
        var upstream = _server?.UpstreamVersion ?? pkg?.TargetVersion ?? "—";

        var offline = LauncherState.OfflineMode;
        AddHero("EpinelPS 服务端",
            offline ? new StatusChip("离线", StatusTone.Muted) : installChip,
            offline ? "离线模式已开启，未联网检查（本机状态仍按本地文件判定）。" : ServerConclusion(installed, managed, hasUpdate, pkg, local, upstream),
            ServerMeta());

        var stats = AddSection("关键数据");
        var (patchText, patchDir) = LocalPatchSet();
        AddStats(stats,
            ("本机", local, true),
            ("上游", upstream, true),
            ("静态缓存", CacheText(), false),
            ("补丁集", patchText, false));

        var act = AddSection("操作");
        var busy = TryBusy(Comp.Server, out var busyReason);
        string? hint = null;
        if (offline)
        {
            AddActions(act, busy, busy ? busyReason : null,
                Primary("关闭离线模式", DisableOfflineAsync),
                Repair("校验文件", VerifyServerPackageAsync));
        }
        else if (!installed)
        {
            AddActions(act, busy, busy ? busyReason : null,
                Primary($"安装服务端 · {PackageSizeText()}", () => RunServerPackageAsync("install")),
                Quiet("导入服务端文件…", ImportServerFilesAsync));
        }
        else if (!managed)
        {
            AddActions(act, busy, busy ? busyReason : null,
                Primary("接管现有安装", MarkServerManagedAsync),
                Repair("校验文件", VerifyServerPackageAsync),
                Quiet("重新安装", () => RunServerPackageAsync("install"), danger: true),
                Quiet("导入服务端文件…", ImportServerFilesAsync));
            hint = "接管只写一个标记文件，不下载、不改动现有服务端文件。";
        }
        else
        {
            AddActions(act, busy, busy ? busyReason : null,
                hasUpdate
                    ? Primary("开始更新", RunServerUpdateAsync)
                    : Primary("检查更新", () => CheckServerAsync()),
                Repair("校验文件", VerifyServerPackageAsync),
                Quiet("重新安装", () => RunServerPackageAsync("install"), danger: true),
                Quiet("导入服务端文件…", ImportServerFilesAsync),
                Quiet("清理静态缓存", ClearServerCacheAsync, danger: true),
                Quiet("恢复缓存备份", RestoreServerCacheAsync));
        }
        if (!busy && hint is not null) AddHint(act, hint);

        var det = AddSection("详情");
        AddPathRow(det, _cfg.ServerDir,
            installed ? "" : "还没装服务端；「安装服务端」会装到设置里的工作目录",
            installed);
        if (pkg?.Manifest is { } m && !string.IsNullOrWhiteSpace(m.DefaultAccount))
            AddDetailLine(det, "默认账号", $"{m.DefaultAccount} / {m.DefaultPassword}");
        if (!string.IsNullOrWhiteSpace(patchDir))
            AddDetailLine(det, "补丁集目录", patchDir);

        StartLogBlock(det);
        AddLogLine(pkg?.Status == ServerPackageStatus.Unknown ? "[UPD-5011] " + (pkg.Error ?? "服务端包检查失败")
            : !installed ? "[UPD-5010] 未安装服务端程序"
            : managed ? $"[UPD-0000] 由工作台安装 {pkg?.LocalVersion ?? versioned.Version ?? "?"}"
            : "[UPD-5010] 检测到外部安装，可接管");
        if (_cache?.Note is { Length: > 0 } cacheNote) AddLogLine("[UPD-5040] " + cacheNote);
        AddLogFooter(det);
    }

    /// <summary>
    /// 整包体积。以前三个地方写死「约 216 MB」，包一换就变成谎报 ——
    /// 清单里有 totalSize 就按它算，没有才退回一句「整包」。
    /// </summary>
    string PackageSizeText()
    {
        var size = _serverPkg?.Manifest?.TotalSize ?? 0;
        return size > 0 ? $"约 {size / 1048576.0:0} MB" : "整包";
    }

    /// <summary>§1 一句话结论：三种安装形态 + 上游是否有更新，各一句，不堆条件。</summary>
    string ServerConclusion(bool installed, bool managed, bool hasUpdate,
        ServerPackageState? pkg, string local, string upstream)
    {
        if (pkg?.Status == ServerPackageStatus.Unknown)
            return "服务端包信息读取失败：" + (pkg.Error ?? "检查没返回") + "。上游版本读不到只影响这一项，不影响已安装结论。";
        if (!installed) return $"本机还没有服务端程序。安装{PackageSizeText()}，会先备份现有目录，db.json 不覆盖。";
        if (!managed) return "检测到外部安装，还没交给工作台管理。接管只写一个标记文件，不下载、不改动文件。";
        return hasUpdate
            ? $"本机 {local}，上游 {upstream}：可更新（会先备份现有部署）。"
            : "本机与上游一致，已是最新。";
    }

    string ServerMeta()
    {
        var parts = new List<string>();
        if (_lastCheckAt is { } at) parts.Add($"上次检测 {at:HH:mm:ss}");
        parts.Add(_serverUpstreamNote is { Length: > 0 }
            ? _serverUpstreamNote
            : _server is null ? "上游版本未读到" : "上游来自 GitHub Release");
        return string.Join(" · ", parts);
    }

    /// <summary>静态缓存一句话：文件数 + 体积 + 结论（OPT-02 要求不再只看目录存在）。</summary>
    string CacheText()
    {
        if (_cache is null) return LauncherState.OfflineMode ? "离线未统计" : "统计中…";
        if (!_cache.Ready) return _cache.SizeText + " · 未就绪";
        return _cache.StaticPackReady ? _cache.SizeText + " · 就绪" : _cache.SizeText + " · 缺静态表";
    }

    /// <summary>把最近一次 cache.bak-* 恢复回 cache。</summary>
    async Task RestoreServerCacheAsync()
    {
        if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "恢复缓存备份",
            "将停止服务端，并把最近一次 cache.bak-* 恢复为 cache。继续？", danger: true)) return;

        await Task.Run(() =>
        {
            var stopped = ServerProcess.Stop(_cfg.ServerDir);
            var restored = ServerCache.RestoreLatest(_cfg);
            if (restored is null)
                AppServices.Toast.Show("没有缓存备份", "找不到 cache.bak-*；只能联网重新下载");
            else
                AppServices.Toast.Show("缓存已恢复", $"已从 {Path.GetFileName(restored)} 恢复（停止服务端 {stopped} 个进程）");
        });

        await CheckServerAsync();
        RefreshPanel();
    }

    /// <summary>停服务端 → 备份 cache（静态数据）→ 下次启动由 EpinelPS 重新下载。</summary>
    async Task ClearServerCacheAsync()
    {
        var dir = ServerCache.CacheDir(_cfg);
        var (files, bytes) = ServerCache.Measure(_cfg);
        if (files == 0)
        {
            AppServices.Dialog.Info(Window.GetWindow(this), "清理静态缓存", "当前没有静态数据缓存，不需要清理。");
            return;
        }

        if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "清理静态缓存",
            $"将先停止服务端，把缓存改名备份（不删除）：\r\n{dir}\r\n\r\n共 {files} 个文件 / {bytes / 1048576.0:0.0} MB。\r\n下次「玩私服」会重新下载；失败可点「恢复缓存备份」。继续？",
            danger: true)) return;

        await Task.Run(() =>
        {
            var stopped = ServerProcess.Stop(_cfg.ServerDir);
            var (n, b, bak) = ServerCache.BackupAndClear(_cfg);
            AppServices.Log.Info($"已备份并清理服务端静态缓存：{n} 个文件 / {b / 1048576.0:0.0} MB（停止服务端 {stopped} 个进程，备份 {bak ?? "无"}）", "server cache cleared");
            AppServices.Toast.Show("静态缓存已备份并清理", $"{n} 个文件 / {b / 1048576.0:0.0} MB；点「玩私服」会重新下载，失败可用「恢复缓存备份」");
        });

        await CheckServerAsync();
        RefreshPanel();
    }

    /// <summary>B16：从旧安装/压缩包来源挑选必需文件，复制进服务端目录并校验。</summary>
    async Task ImportServerFilesAsync()
    {
        var dir = _cfg.ServerDir;
        if (string.IsNullOrWhiteSpace(dir)) { AppServices.Dialog.Info(Window.GetWindow(this), "导入服务端文件", "先在设置里指定工作目录"); return; }

        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择服务端必需文件（可多选）",
            Multiselect = true,
            Filter = "服务端文件|EpinelPS.exe;gamecommon.json;appsettings.json;appsettings.Development.json;log4net.config;sodium.dll|所有文件|*.*"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            Directory.CreateDirectory(dir);
            var copied = new List<string>();
            foreach (var src in dlg.FileNames)
            {
                var name = Path.GetFileName(src);
                if (name.Equals("gamecommon.json", StringComparison.OrdinalIgnoreCase))
                {
                    var err = ServerPreflight.ValidateGameCommon(src);
                    if (err is not null)
                    {
                        AppServices.Dialog.Error(Window.GetWindow(this), "导入服务端文件", "gamecommon.json 不可用：" + err);
                        return;
                    }
                }
                File.Copy(src, Path.Combine(dir, name), overwrite: true);
                copied.Add(name);
            }

            AppServices.Log.Info("已导入服务端文件：" + string.Join("、", copied), "server files imported");
            AppServices.Toast.Show("已导入服务端文件", string.Join("、", copied));
            await CheckServerAsync();
            RefreshPanel();
        }
        catch (Exception ex)
        {
            AppServices.Log.Error("导入服务端文件失败：" + ex.Message);
            AppServices.Dialog.Error(Window.GetWindow(this), "导入服务端文件", ex.Message);
        }
    }

    async Task MarkServerManagedAsync()
    {
        var pkg = _serverPkg;
        if (pkg?.Manifest is null) return;
        ServerPackageManager.MarkManaged(_cfg, pkg.LocalVersion ?? pkg.TargetVersion, pkg.Manifest.DefaultAccount);
        AppServices.Dialog.Info(Window.GetWindow(this), "服务端", "已标记为工作台管理，没有下载任何文件。");
        await CheckServerAsync();
    }

    async Task RunServerUpdateAsync()
    {
        if (LauncherState.OfflineMode)
        {
            AppServices.Dialog.Info(Window.GetWindow(this), "EpinelPS", "离线模式已开启，跳过更新。");
            return;
        }
        if (_server is null) await CheckServerAsync();
        if (_server is null) return;
        if (!_server.HasUpdate)
        {
            AppServices.Dialog.Info(Window.GetWindow(this), "EpinelPS", "当前已是最新，无需更新。");
            return;
        }

        var dry = _cfg.UpdateDryRun;
        var msg = dry
            ? $"演练模式：只跑七步流程、不写盘。\n\n上游 {_server.UpstreamVersion}，当前 {_server.CurrentVersion ?? "?"}。继续？"
            : $"将把服务端更新到 {_server.UpstreamVersion}（会先备份现有部署）。继续？";
        if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "EpinelPS 更新", msg, danger: true)) return;

        if (!JobManager.TryStart(JobKind.Server, "服务端 更新", out var job))
        {
            AppServices.Log.Info("服务端任务已在运行，忽略本次点击", "job busy");
            return;
        }

        using var transferScope = job.RouteDownload();
        var pipeline = new UpdatePipeline(_cfg, _server, dry,
            entry => AppServices.Log.Info($"{entry.Code} {entry.Message}"),
            p => Dispatcher.BeginInvoke(() => job.Report(p.OverallPercent, p.Detail)));
        try
        {
            // 七步流程自带阶段间取消检查（Aborted = 停在步骤边界），所以这里可以放心挂 job.Token。
            var result = await pipeline.RunAsync(job.Token);
            if (result.Outcome == UpdateOutcome.Aborted)
            {
                job.Cancel();
                AppServices.Log.Warn("服务端更新已中止：" + (result.ErrorMessage ?? "已取消"), "JOB-0100");
                return;
            }
            if (result.Outcome == UpdateOutcome.Failed)
            {
                job.Failed = true;
                AppServices.Log.Error(result.ErrorMessage ?? "服务端更新失败");
                AppServices.Dialog.Error(Window.GetWindow(this), "更新失败", result.ErrorMessage ?? "请查看下载管理中的任务日志。");
                return;
            }
            AppServices.Log.Success($"服务端更新：{result.Outcome}");
            AppServices.Dialog.Info(Window.GetWindow(this), "EpinelPS", $"更新结束：{result.Outcome}");
            ServerCache.InvalidateProbe();
            await CheckServerAsync();
        }
        catch (OperationCanceledException)
        {
            job.Cancel();
            AppServices.Log.Warn("服务端更新已取消", "JOB-0100", "server update canceled");
        }
        catch (Exception ex)
        {
            job.Failed = true;
            AppServices.Log.Error("服务端更新失败：" + ex.Message);
            AppServices.Dialog.Error(Window.GetWindow(this), "更新失败", "UPD-3001\r\n" + ex.Message);
        }
        finally
        {
            job.Dispose();
        }
    }
}
