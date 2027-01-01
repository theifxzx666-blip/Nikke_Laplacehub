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
    async Task CheckClientAsync(bool verify, bool force = false)
    {
        if (LauncherState.OfflineMode) { SetItemStatus(Comp.Client, "离线", Color.FromRgb(138, 143, 152)); return; }
        SetItemStatus(Comp.Client, "检查中…", Color.FromRgb(226, 184, 86));
        var cfg = _cfg;
        var client = await ClientManager.CheckAsync(cfg, verify, CancellationToken.None, force);
        var patch = client.Manifest is null || !PathService.ClientConfigured(cfg)
            ? null : await ClientPatcher.CheckAsync(cfg, client.Manifest, CancellationToken.None);
        if (cfg.ClientRoot != _cfg.ClientRoot || cfg.ServerDir != _cfg.ServerDir) return;
        _client = client;
        _patch = patch;
        var item = StatusPresenter.ClientListItem(_client.Status);
        SetItemStatus(Comp.Client, item.Text, C(item.Tone));
        SetItemSub(Comp.Client, ClientVersionLine(_client));
        _lastCheckAt = DateTime.Now;
        RefreshPanel();
    }

    /// <summary>列表第二行：只有一个版本时只写当前；有目标版本时写成「当前 → 目标」。</summary>
    static string ClientVersionLine(ClientState st)
    {
        var local = st.LocalVersion ?? (st.Status == ClientStatus.Unknown ? "检查失败" : "未安装");
        if (st.Status is not (ClientStatus.UpdateAvailable or ClientStatus.ClientNewer)) return local;
        return $"{local} → {st.TargetVersion}";
    }

    void BuildClient()
    {
        var st = _client;
        var offline = LauncherState.OfflineMode;
        var chip = offline ? new StatusChip("离线", StatusTone.Muted) : StatusPresenter.ClientPanelChip(st?.Status);
        var patchCount = offline ? "离线未检查" : _patch is null ? "待复核" :
            _patch.Error is not null ? "核验失败" : $"{3 - ClientPatcher.Missing(_patch).Count}/3 项已就绪";
        AddHero("私服客户端", chip,
            $"客户端补丁 · {patchCount}\n" + (offline
                ? "离线模式已开启，未联网检查。" + (st is null ? "" : "下面是上次结论：" + ClientConclusion(st))
                : ClientConclusion(st)),
            ClientMeta(st));

        var stats = AddSection("关键数据");
        AddStats(stats,
            ("当前", st?.LocalVersion ?? "—", true),
            ("目标", st?.TargetVersion ?? "—", true),
            ("清单完整度", st is null ? "—" : st.Files is null ? "未校验" : $"{st.TotalFiles - st.IssueCount}/{st.TotalFiles}", false),
            ("启动器", LauncherVersion(), true));

        var act = AddSection("操作");
        var busy = TryBusy(Comp.Client, out var busyReason);
        if (offline)
        {
            AddActions(act, busy, busy ? busyReason : null,
                Primary("关闭离线模式", DisableOfflineAsync));
        }
        else if (st is not null)
        {
            var specs = StatusPresenter.ClientActions(st.Status, st.IssueCount, st.TargetVersion)
                .Select(a => new ActionSpec(a.Text, a.Kind, a.Key == StatusPresenter.KeyRetry
                    ? (Func<Task>)(() => CheckClientAsync(false, force: true))
                    : () => RunClientAsync(a.Key), false))
                .ToList();
            if (st.Status == ClientStatus.NotInstalled)
                specs.Add(Ghost("指定安装位置…", () => { LauncherState.RequestPage("settings"); return Task.CompletedTask; }));
            AddActions(act, busy, busy ? busyReason : null, specs.ToArray());
        }
        else
        {
            AddActions(act, busy, busy ? busyReason : null,
                Primary("开始检查", () => CheckClientAsync(false, force: true)));
        }

        var det = AddSection("详情与客户端补丁 · " + patchCount);
        var root = ClientManager.Root(_cfg);
        var rootOk = !string.IsNullOrWhiteSpace(root) && Directory.Exists(root);
        AddPathRow(det, root,
            rootOk ? "" : "点右上「全部检查」可自动检测；也可在设置里指定 NIKKEGame 所在目录",
            rootOk);

        // 补丁是「修复类」动作，不占 §3 主位：拆到详情里，看得见但不跟状态动作抢注意力。
        var installed = PathService.ClientConfigured(_cfg);
        if (offline)
        {
            AddDetailLine(det, "客户端补丁", "离线模式仅支持 155.6.11，应用前将核对本地版本与补丁摘要。");
        }
        else if (!installed)
        {
            AddDetailLine(det, "客户端补丁", @"未找到 sail_files\sail_version.dat，请核对上方路径");
        }
        else if (_patch?.Error is not null) AddDetailLine(det, "客户端补丁", "核验失败，请查看日志");
        else if (_patch is null)
        {
            AddDetailLine(det, "客户端补丁", st?.Error ?? "待检查");
        }
        else
        {
            AddDetailLine(det, "证书 CA（含启动器）", _patch.CaApplied ? "已应用" : "未应用", _patch.CaApplied);
            AddDetailLine(det, "启动器 " + ClientGuard.PinnedLauncherVersion(_cfg), _patch.LauncherApplied ? "已应用" : "未应用", _patch.LauncherApplied);
            var sodium = ClientPatcher.DescribeSodium(_patch.SodiumSize);
            AddDetailLine(det, "sodium 库（必需）", _patch.SodiumApplied ? "已应用" : sodium + " · 未配对", _patch.SodiumApplied);


        }

        var patchRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
        patchRow.Children.Add(MakeGhostButton("自动应用补丁", () => RunPatchAsync(false)));
        patchRow.Children.Add(MakeGhostButton("导入补丁包", () => RunPatchAsync(true)));
        patchRow.Children.Add(MakeGhostButton("还原原文件", RestorePatchAsync, danger: true));
        det.Body.Children.Add(patchRow);

        StartLogBlock(det);
        AddLogLine(offline ? "[UPD-0000] 离线模式：跳过联网检查（清单与上游版本都不请求）"
            : StatusPresenter.ClientLogLine(st));
        if (installed && _patch is { SodiumApplied: false })
            AddLogLine("[UPD-6003] sodium 未配对：客户端能握手，但登录后第一批加密包会全部 500。请检查服务端资源后重新应用补丁");
        if (installed && _patch?.Error is { Length: > 0 } pe) AddLogLine("[UPD-5000] 补丁包：" + pe);
        AddLogFooter(det);
    }

    /// <summary>§1 的一句话结论：只说「现在怎么样、差什么」，不重复 §2 的数字。</summary>
    static string ClientConclusion(ClientState? st)
    {
        if (st is null) return "尚未检查。";
        if (st.Status != ClientStatus.NotInstalled && st.Error is { Length: > 0 } err) return "检查失败：" + err;
        return st.Status switch
        {
            ClientStatus.UpdateAvailable => $"本地 {st.LocalVersion ?? "?"}，目标 {st.TargetVersion}：需要更新。",
            ClientStatus.NeedsRepair => $"校验发现 {st.IssueCount} 个缺/坏文件，点「修复」补齐即可。",
            ClientStatus.ClientNewer => $"本地 {st.LocalVersion} 比私服 {st.TargetVersion} 新，多半是官服启动器带上来的；不回滚进不去。",
            ClientStatus.NotInstalled => "还没有安装私服客户端，装完才能进游戏。",
            _ => "文件与清单一致，无需更新。"
        };
    }

    string ClientMeta(ClientState? st)
    {
        var parts = new List<string>();
        if (_lastCheckAt is { } at) parts.Add($"上次检测 {at:HH:mm:ss}");
        if (st?.TargetVersion is { Length: > 0 } tv) parts.Add($"清单 v{tv}");
        if (st?.Manifest?.Remote?.LastModified is { } lm) parts.Add($"清单生成 {lm.ToLocalTime():MM-dd HH:mm}");
        if (st?.Manifest?.Remote is { FromCache: true }) parts.Add("命中 60 秒缓存");
        return string.Join(" · ", parts);
    }

    string LauncherVersion()
    {
        var p = Path.Combine(ClientManager.Root(_cfg), "Launcher", "nikke_launcher.exe");
        try { return FileVersionInfo.GetVersionInfo(p).FileVersion ?? "—"; }
        catch { return "—"; }
    }

    async Task RunClientAsync(string action)
    {
        if (_client?.Manifest is null) return;
        var st = _client;
        if (action == "verify")
        {
            st = await ClientManager.CheckAsync(_cfg, true, CancellationToken.None, force: true);
            _client = st;
            if (st.Status == ClientStatus.NeedsRepair && st.IssueCount > 0)
            {
                if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "校验", $"发现 {st.IssueCount} 个缺/坏文件，修复？")) return;
                await RunClientCoreAsync("repair");
            }
            else AppServices.Dialog.Info(Window.GetWindow(this), "校验", "校验通过，没有缺/坏文件。");
            return;
        }
        if (action == "install" || action == "update" || action == "repair" || action == "rollback")
        {
            var msg = action switch
            {
                "install" => "安装私服客户端到 " + ClientManager.Root(_cfg) + "？",
                "update" => "更新客户端到 " + st.TargetVersion + "？",
                "rollback" => $"把客户端回滚到 {st.TargetVersion}？本地被官服更新过的文件会被覆盖。",
                _ => $"修复 {st.IssueCount} 个文件？"
            };
            if (st.Manifest is { } manifest && action is "install" or "update" or "rollback")
            {
                var delta = action == "update" ? manifest.Deltas.FirstOrDefault(d =>
                    string.Equals(d.From, st.LocalVersion, StringComparison.OrdinalIgnoreCase)) : null;
                var size = $"{manifest.Base.Size / 1048576d:0} MiB";
                msg += delta is null ? $"\n完整包约 {size}，已校验的分卷可复用。"
                    : $"\n增量包约 {delta.Size / 1048576d:0} MiB。下载或校验失败将自动改用完整包（约 {size}）。";
                msg += "\n请先退出游戏和启动器。下载中断后可重新发起任务。";
            }
            if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "私服客户端", msg)) return;
            await RunClientCoreAsync(action);
        }
    }

    async Task RunClientCoreAsync(string action)
    {
        _client ??= await ClientManager.CheckAsync(_cfg, false, CancellationToken.None);
        if (_client?.Manifest is null) return;

        var title = action switch
        {
            "install" => "客户端 安装",
            "update" => "客户端 更新",
            "rollback" => "客户端 回滚",
            _ => "客户端 修复"
        };
        if (!JobManager.TryStart(JobKind.Client, title, out var job))
        {
            AppServices.Log.Info("客户端任务已在运行，忽略本次点击", "job busy");
            return;
        }

        using var transferScope = job.RouteDownload();
        // 进度统一由底部下载管理器从 JobHandle 派生（百分比 / 速率 / 剩余），这里只回报。
        var progress = new Progress<SelfUpdateProgress>(p => job.Report(p));
        Action<LauncherLogLevel, string, string, string> log = (level, code, prefix, message) =>
        {
            AppServices.Log.Update(level, code, message);
            if (code is "UPD-5020" or "UPD-5002" || message.StartsWith("第 ", StringComparison.Ordinal))
                job.SetStep(message);
            Post(() =>
            {
                if (_bottomLog is not null) _bottomLog.Text = $"[{code}] {message}";
            });
        };
        try
        {
            job.SetStep(action == "install" ? "下载并解压客户端" : action == "update" ? "更新客户端" : action == "rollback" ? "回滚客户端" : "修复客户端");
            if (action == "install" || action == "rollback") await ClientManager.InstallAsync(_cfg, _client.Manifest, progress, log, job.Token);
            else if (action == "update") await ClientManager.UpdateAsync(_cfg, _client, progress, log, job.Token);
            else await ClientManager.RepairAsync(_cfg, _client, progress, log, job.Token);
            await CheckClientAsync(true, force: true);
        }
        catch (OperationCanceledException)
        {
            job.Cancel();
            AppServices.Log.Warn("客户端操作已取消", "JOB-0100", "client job canceled");
        }
        catch (Exception ex)
        {
            job.Failed = true;
            AppServices.Log.Error("客户端操作失败：" + ex.Message);
            Post(() =>
            {
                if (_bottomLog is not null) _bottomLog.Text = "[UPD-5001] " + DiagnosticsService.CleanLog(ex.Message);
            });
        }
        finally
        {
            job.Dispose();
        }
    }

    async Task RefreshPatchAsync()
    {
        if (_client?.Manifest is null) return;
        _patch = await ClientPatcher.CheckAsync(_cfg, _client.Manifest, CancellationToken.None);
        RefreshPanel();
    }

    async Task RunPatchAsync(bool manual)
    {
        var owner = Window.GetWindow(this);
        ReloadUpdateConfig();
        if (!PathService.ClientConfigured(_cfg))
        {
            RefreshPanel();
            AppServices.Dialog.Info(owner, "补丁", "请先在设置中选取已安装的私服客户端。");
            return;
        }
        var cfg = _cfg;
        string? archive = null;
        if (manual)
        {
            var picker = new Microsoft.Win32.OpenFileDialog { Filter = "客户端补丁包 (*.zip)|*.zip" };
            if (picker.ShowDialog(owner) != true) return;
            archive = picker.FileName;
        }
        var source = manual ? "验证所选补丁包" : LauncherState.OfflineMode ? "使用本地补丁，不联网" : "优先使用本地补丁，缺失时联网下载";
        if (!AppServices.Dialog.Confirm(owner, "补丁", $"{source}，完成后复核三项客户端文件。\n继续应用到以下目录？\n{cfg.ClientRoot}")) return;
        if (!JobManager.TryStart(JobKind.Check, "应用客户端补丁", out var job, download: true))
        {
            AppServices.Dialog.Info(owner, "补丁", "请等待当前任务完成。");
            return;
        }
        using var transferScope = job.RouteDownload();
        try
        {
            _bottomLog.Text = "正在核对版本清单和补丁完整性…";
            var manifest = LauncherState.OfflineMode
                ? ClientManager.OfflinePatchManifest(ClientManager.ReadLocalVersion(ClientManager.Root(cfg)))
                : await ClientManager.LoadManifestAsync(cfg, job.Token);
            archive ??= await ClientManager.DownloadPatchArchiveAsync(manifest, job.Token);
            var before = await Task.Run(() => ClientManager.GetPatchStatusAsync(cfg, manifest, null, job.Token, archive), job.Token);
            await Task.Run(() => ClientManager.ApplyPatchesOnlyAsync(cfg, manifest,
                (level, code, prefix, message) => AppServices.Log.Update(level, code, message), job.Token, archive), job.Token);
            _bottomLog.Text = "正在复核客户端文件…";
            var result = await Task.Run(() => ClientManager.GetPatchStatusAsync(cfg, manifest, null, job.Token, archive), job.Token);
            if (cfg.ClientRoot == _cfg.ClientRoot) _patch = result;
            RefreshPanel();
            if (result.Error is not null || !ClientPatcher.AllApplied(result))
                throw new InvalidDataException(result.Error ?? "未通过复核：" + string.Join("、", ClientPatcher.Missing(result)));
            _bottomLog.Text = "补丁复核通过";
            AppServices.Dialog.Info(owner, "补丁", $"3/3 项已就绪，本次新增就绪 {ClientPatcher.Missing(before).Count} 项。\n目标：{cfg.ClientRoot}\n请退出游戏后从工作台重新启动再验证。");
        }
        catch (OperationCanceledException)
        {
            job.Cancel();
            _bottomLog.Text = "已取消客户端补丁任务";
        }
        catch (Exception ex)
        {
            job.Failed = true;
            _bottomLog.Text = "补丁未完成：" + ex.Message;
            AppServices.Log.Warn(_bottomLog.Text);
            AppServices.Dialog.Error(owner, "补丁", _bottomLog.Text);
        }
        finally { job.Dispose(); }
    }

    async Task RestorePatchAsync()
    {
        if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "还原原文件", "把启动器和两个 pem 的最新 .bak-* 还原回去？", danger: true)) return;
        try
        {
            if (!JobManager.TryStart(JobKind.Check, "还原客户端补丁", out var job))
                throw new InvalidOperationException("请等待启动或补丁任务完成");
            using var owned = job;
            var n = await ClientManager.RestorePatchesAsync(_cfg);
            AppServices.Dialog.Info(Window.GetWindow(this), "还原原文件", $"已还原 {n} 个文件。");
            await RefreshPatchAsync();
        }
        catch (Exception ex)
        {
            AppServices.Dialog.Error(Window.GetWindow(this), "还原原文件", "还原失败：" + ex.Message);
        }
    }

    (string Text, string Dir) LocalPatchSet()
    {
        // 查找顺序必须与 UpdatePipeline.FindPatchScript 一致：补丁由发布包带到
        // 「程序目录\补丁」，旧布局才是 <私服根>\双服切换\补丁。
        // 以前只找后者，于是包里明明带着 9 个补丁，版更管理仍报「未找到」，
        // 用户以为「补丁资源没下发」，实际是这里找错了地方。
        var candidates = new List<string>();
        candidates.Add(Path.Combine(AppContext.BaseDirectory, "补丁"));
        if (_cfg.PrivateRoot is not null) candidates.Add(Path.Combine(_cfg.PrivateRoot, "双服切换", "补丁"));
        if (_cfg.ServerDir is not null) candidates.Add(Path.Combine(_cfg.ServerDir, "..", "双服切换", "补丁"));
        var dir = candidates.FirstOrDefault(Directory.Exists) ?? candidates[0];
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return ("未找到", dir);

        var patches = Directory.GetFiles(dir, "*.patch").OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        // 只有 .patch 没有脚本 = 一键更新仍然跑不了（UPD-2002）。状态里必须说出来，不能报「9 个」就完事。
        var apply = File.Exists(Path.Combine(dir, "apply-patches.ps1")) ? "" : " · 缺 apply-patches.ps1";
        if (patches.Count == 0) return ("0 个" + apply, dir);
        var last = Path.GetFileName(patches[^1]);
        return ($"01~{patches.Count:00} · {patches.Count} 个（最后：{last}）" + apply, dir);
    }
}
