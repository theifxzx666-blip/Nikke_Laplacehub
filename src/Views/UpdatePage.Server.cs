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

    async Task RunServerPackageAsync(string action)
    {
        if (_serverPkg?.Manifest is null) { await CheckServerAsync(); if (_serverPkg?.Manifest is null) return; }
        var m = _serverPkg!.Manifest!;
        var msg = action == "update" ? $"把服务端程序更新到 {m.Version}？会先备份现有目录，db.json 不覆盖。" : $"安装/重装服务端程序到 {ServerPackageManager.Root(_cfg)}？会先备份现有目录，db.json 不覆盖。";
        if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "服务端程序", msg)) return;

        if (!JobManager.TryStart(JobKind.Server, "安装/重装服务端", out var job))
        {
            AppServices.Log.Info("服务端任务已在运行，忽略本次点击", "job busy");
            return;
        }

        var bar = _progress;
        var txt = _progressText;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var lastProgress = DateTime.Now;
        var lastWarn = DateTime.MinValue;
        var watchdog = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        watchdog.Tick += (_, _) =>
        {
            if ((DateTime.Now - lastProgress).TotalSeconds <= 60) return;
            if ((DateTime.Now - lastWarn).TotalSeconds < 60) return;
            lastWarn = DateTime.Now;
            AppServices.Log.Info("UPD-0000 安装无进展（下载线程还在等网络）", "server install no progress");
        };
        watchdog.Start();
        var progress = new Progress<SelfUpdateProgress>(p => Post(() =>
        {
            lastProgress = DateTime.Now;
            job.Report(p);
            if (bar is not null) bar.Value = Math.Clamp(p.Fraction * 100, 0, 100);
            if (txt is not null)
            {
                var sec = Math.Max(0.1, sw.Elapsed.TotalSeconds);
                var speed = p.Received / 1048576.0 / sec;
                var channel = string.IsNullOrWhiteSpace(_cfg.SelfUpdatePreferredChannel) ? "自动" : _cfg.SelfUpdatePreferredChannel;
                txt.Text = $"已下 {p.Received / 1048576.0:0.0} / {(p.Total <= 0 ? 0 : p.Total / 1048576.0):0.0} MB · {speed:0.0} MB/s · 通道 {channel}";
            }
        }));
        try
        {
            job.SetStep("下载服务端包");
            await ServerPackageManager.InstallAsync(_cfg, m, progress, (level, code, prefix, message) =>
            {
                AppServices.Log.Info($"{code} {message}");
                Post(() =>
                {
                    if (_bottomLog is not null) _bottomLog.Text = $"[{code}] {message}";
                });
            }, job.Token);
            await CheckServerAsync();
            AppServices.Dialog.Info(Window.GetWindow(this), "服务端程序", $"服务端程序已安装 {m.Version}。\r\n默认账号 {m.DefaultAccount}");
        }
        catch (OperationCanceledException)
        {
            AppServices.Log.Warn("服务端安装已取消", "JOB-0100", "server install canceled");
        }
        catch (Exception ex)
        {
            AppServices.Log.Error("服务端程序安装失败：" + ex.Message, "LOG-0200", "server install failed");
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
        AddTitle("GM 模块", "随主程序", Color.FromRgb(138, 143, 152));
        AddLabel("说明");
        _right.Children.Add(new TextBlock { Text = "GM 模块随 Laplacehub 主程序发布，没有独立版本。", FontSize = UiMetrics.F12, Opacity = 0.75 });
        AddLogLine("[UPD-0000] GM 模块随主程序，无需单独更新");
    }

    async Task CheckServerAsync()
    {
        if (LauncherState.OfflineMode) { SetItemStatus(Comp.Server, "离线", Color.FromRgb(138, 143, 152)); return; }
        SetItemStatus(Comp.Server, "检查中…", Color.FromRgb(226, 184, 86));
        _serverPkg = await ServerPackageManager.CheckAsync(_cfg, CancellationToken.None);
        var pkgChip = StatusPresenter.ServerPackage(_serverPkg.Status);
        SetItemStatus(Comp.Server, pkgChip.Text, C(pkgChip.Tone));
        SetItemSub(Comp.Server, _serverPkg.LocalVersion ?? _serverPkg.TargetVersion);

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
            var upstream = StatusPresenter.ServerUpstream(_server.HasUpdate);
            SetItemStatus(Comp.Server, upstream.Text, C(upstream.Tone));
            SetItemSub(Comp.Server, _server?.CurrentVersion ?? VersionService.ReadServer(_cfg).Version ?? "—");
        }
        catch (Exception ex)
        {
            SetItemStatus(Comp.Server, "检查失败", Color.FromRgb(214, 84, 84));
            AppServices.Log.Info("上游版本读取超时（可点检查重试）：" + ex.Message, "UPD-0001");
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
        var installState = installChip.Text;
        AddTitle("EpinelPS 服务端", installState, C(installChip.Tone));
        AddLabel("安装位置");
        AddPath(_cfg.ServerDir ?? "未配置");
        AddLabel("安装状态");
        AddKv(("安装", installState),
              ("本机", _server?.CurrentVersion ?? pkg?.LocalVersion ?? versioned.Version ?? "—"),
              ("上游", _server?.UpstreamVersion ?? pkg?.TargetVersion ?? "—"));
        var (patchText, patchDir) = LocalPatchSet();
        AddLabel("版本");
        AddKv(("补丁集", patchText));
        AddProgress(JobKind.Server);
        AddLogLine(pkg?.Status == ServerPackageStatus.Unknown ? "[UPD-5011] " + (pkg.Error ?? "服务端包检查失败")
            : !installed ? "[UPD-5010] 未安装服务端程序"
            : managed ? $"[UPD-0000] 由工作台安装 {pkg?.LocalVersion ?? versioned.Version ?? "?"}"
            : "[UPD-5010] 检测到外部安装，可接管");
        if (pkg?.Manifest is { } m && !string.IsNullOrWhiteSpace(m.DefaultAccount))
            _right.Children.Add(new TextBlock { Text = $"默认账号 {m.DefaultAccount} / 密码 {m.DefaultPassword}", FontSize = UiMetrics.F11, Opacity = 0.6, Margin = new Thickness(0, 8, 0, 0) });

        var btns = new List<(string, bool, Func<Task>)>();
        if (!installed)
            btns.Add(("安装服务端 · 约 216 MB", true, () => RunServerPackageAsync("install")));
        else if (!managed)
        {
            btns.Add(("重新安装", true, () => RunServerPackageAsync("install")));
        }
        else
        {
            btns.Add(("校验文件", false, VerifyServerPackageAsync));
            btns.Add(("重新安装", true, () => RunServerPackageAsync("install")));
        }
        btns.Add(("检查更新", false, async () => await CheckServerAsync()));
        btns.Add(("开始更新", false, RunServerUpdateAsync));
        btns.Add(("导入服务端文件…", false, ImportServerFilesAsync));
        btns.Add(("清理静态缓存", false, ClearServerCacheAsync));
        btns.Add(("恢复缓存备份", false, RestoreServerCacheAsync));
        AddButtons(btns.ToArray());
        if (installed && !managed)
            _right.Children.Add(new TextBlock { Text = "只写一个标记文件，不下载、不改动现有服务端文件。", FontSize = UiMetrics.F11, Opacity = 0.55, Margin = new Thickness(0, 6, 0, 0) });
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

        var pipeline = new UpdatePipeline(_cfg, _server, dry,
            entry => AppServices.Log.Info($"{entry.Code} {entry.Message}"),
            p => Dispatcher.BeginInvoke(() =>
            {
                if (_progress is not null) _progress.Value = Math.Clamp(p.OverallPercent, 0, 100);
                if (_progressText is not null) _progressText.Text = p.Detail;
            }));
        try
        {
            var result = await pipeline.RunAsync(CancellationToken.None);
            AppServices.Log.Success($"服务端更新：{result.Outcome}");
            AppServices.Dialog.Info(Window.GetWindow(this), "EpinelPS", $"更新结束：{result.Outcome}");
            await CheckServerAsync();
        }
        catch (Exception ex)
        {
            AppServices.Log.Error("服务端更新失败：" + ex.Message);
            AppServices.Dialog.Error(Window.GetWindow(this), "更新失败", "UPD-3001\r\n" + ex.Message);
        }
    }
}
