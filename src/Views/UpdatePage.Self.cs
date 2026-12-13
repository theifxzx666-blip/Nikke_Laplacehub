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
    async Task CheckSelfAsync()
    {
        if (LauncherState.OfflineMode) { SetItemStatus(Comp.Self, "离线", Color.FromRgb(138, 143, 152)); return; }
        SetItemStatus(Comp.Self, "检查中…", Color.FromRgb(226, 184, 86));

        // B11-P3：安装版走 Velopack，便携/单文件继续走旧自更新
        if (VelopackUpdateService.IsInstalled())
        {
            _velo = await VelopackUpdateService.CheckAsync();
            if (_velo.Error is { } verr)
            {
                SetItemStatus(Comp.Self, "检查失败", Color.FromRgb(214, 84, 84));
                AppServices.Log.Warn("Velopack 检查失败：" + verr);
            }
            else
            {
                SetItemStatus(Comp.Self, _velo.HasUpdate ? "有新版本" : "已是最新",
                    _velo.HasUpdate ? Color.FromRgb(226, 184, 86) : Color.FromRgb(76, 200, 120));
                SetItemSub(Comp.Self, _velo.Current ?? SelfUpdateChecker.CurrentVersion);
            }
            RefreshPanel();
            return;
        }

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            _self = await SelfUpdateChecker.CheckAsync(SelfUpdateChecker.DefaultManifestUrl, SelfUpdateChecker.CurrentVersion, cts.Token);
            SetItemStatus(Comp.Self, _self.HasUpdate ? "有新版本" : "已是最新",
                _self.HasUpdate ? Color.FromRgb(226, 184, 86) : Color.FromRgb(76, 200, 120));
            SetItemSub(Comp.Self, SelfUpdateChecker.CurrentVersion);
        }
        catch (Exception ex)
        {
            if (ex.Message.Contains("404", StringComparison.Ordinal))
            {
                SetItemStatus(Comp.Self, "尚未发布新版本", Color.FromRgb(138, 143, 152));
                AppServices.Log.Info("尚无已发布版本", "no published manager release");
            }
            else
            {
                SetItemStatus(Comp.Self, "检查失败", Color.FromRgb(214, 84, 84));
                var local = SelfUpdateChecker.LoadLocalManifest();
                AppServices.Log.Warn("工作台检查失败：" + ex.Message +
                    (local is null ? "（包里也没有 manifest.json）" : $"（包内清单 v{local.Version}）"));
            }
        }
        RefreshPanel();
    }

    void BuildSelf()
    {
        if (VelopackUpdateService.IsInstalled())
        {
            BuildSelfVelopack();
            return;
        }

        var chip = _self is null ? ("未检查", Color.FromRgb(138, 143, 152))
            : _self.HasUpdate ? ("有新版本", Color.FromRgb(226, 184, 86))
            : ("已是最新", Color.FromRgb(76, 200, 120));
        AddTitle("Laplacehub", chip.Item1, chip.Item2);
        AddLabel("安装位置");
        AddPath(AppContext.BaseDirectory);
        AddLabel("状态");
        var localManifest = SelfUpdateChecker.LoadLocalManifest();
        var verify = SelfUpdateChecker.VerifyPackage();
        AddKv(("当前", SelfUpdateChecker.CurrentVersion),
              ("目标", _self?.LatestVersion ?? "—"),
              ("包内清单", localManifest is null ? "无" : "v" + localManifest.Version),
              ("自检", verify.Ok ? "通过" : "异常"));
        AddLogLine(_self is null ? "[UPD-7001] 等待检查" : $"[UPD-0000] 工作台当前 {_self.CurrentVersion}，最新 {_self.LatestVersion}");
        AddLogLine(verify.Ok ? "[UPD-0000] " + verify.Message : "[UPD-0004] " + verify.Message);
        if (_self?.HasUpdate == true)
            AddActions(Primary("立即更新", RunSelfUpdateAsync), Quiet("回滚上一版本", RunSelfRollbackAsync, danger: true));
        else
            AddActions(Primary("重新检查", CheckSelfAsync), Quiet("回滚上一版本", RunSelfRollbackAsync, danger: true));
    }

    /// <summary>B11-P3：安装版（Velopack）的状态卡。</summary>
    void BuildSelfVelopack()
    {
        var s = _velo;
        var chip = s is null ? ("未检查", Color.FromRgb(138, 143, 152))
            : s.HasUpdate ? ("有新版本", Color.FromRgb(226, 184, 86))
            : s.Error is not null ? ("检查失败", Color.FromRgb(214, 84, 84))
            : ("已是最新", Color.FromRgb(76, 200, 120));

        AddTitle("Laplacehub", chip.Item1, chip.Item2);
        AddLabel("安装位置");
        AddPath(AppContext.BaseDirectory);
        AddLabel("状态");
        AddKv(("安装方式", "Velopack（安装版）"),
              ("当前", s?.Current ?? SelfUpdateChecker.CurrentVersion),
              ("目标", s?.Latest ?? "—"),
              ("更新源", VelopackUpdateService.Repo));
        AddLogLine(s?.Error is { } err ? "[UPD-7002] " + err
            : s is null ? "[UPD-7001] 等待检查"
            : $"[UPD-0000] 安装版 {s.Current}，最新 {s.Latest} · 出口 {VelopackUpdateService.Channel}");

        // UP-02：失败时给「哪条通道不通 + 下一步」。成功路径不出现这块——不要把正常页变成网络面板。
        if (s is { Error: not null })
        {
            AddLabel("网络通道");
            foreach (var line in s.Channels) AddLogLine(line);
            if (!string.IsNullOrWhiteSpace(s.Advice))
            {
                _right.Children.Add(new TextBlock
                {
                    Text = "下一步：" + s.Advice,
                    FontSize = UiMetrics.F11, TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 8, 0, 0)
                });
            }
            AddActions(Primary("重新检查", CheckSelfAsync),
                       Quiet("复制诊断", () => CopyDiagnosis(s)));
            return;
        }

        if (s?.HasUpdate == true)
            AddActions(Primary("安装更新", RunVelopackUpdateAsync), Quiet("重新检查", CheckSelfAsync));
        else
            AddActions(Primary("重新检查", CheckSelfAsync));
    }

    /// <summary>把失败结论与逐通道结果一起复制走，方便贴给维护者；剪贴板被占用时不吵。</summary>
    Task CopyDiagnosis(VelopackStatus status)
    {
        var text = new List<string> { "[UPD-7002] " + (status.Error ?? "检查失败") };
        text.AddRange(status.Channels);
        if (!string.IsNullOrWhiteSpace(status.Advice)) text.Add("下一步：" + status.Advice);
        try
        {
            Clipboard.SetText(string.Join("\r\n", text));
            AppServices.Toast.Show("诊断已复制", "逐通道结论已写入剪贴板");
        }
        catch (Exception ex)
        {
            AppServices.Log.Warn("复制诊断失败：" + ex.Message, "UI-0102", "copy diagnosis failed");
            AppServices.Toast.Show("复制失败", "剪贴板不可用，请打开日志查看");
        }
        return Task.CompletedTask;
    }

    /// <summary>B11-P3：下载并应用 Velopack 更新，完成后自动重启。</summary>
    async Task RunVelopackUpdateAsync()
    {
        if (_velo?.HasUpdate != true || LauncherState.OfflineMode) return;
        if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "Laplacehub", $"安装更新到 v{_velo.Latest}？下载完成后会自动重启。")) return;

        if (!JobManager.TryStart(JobKind.Self, "工作台 安装更新", out var job))
        {
            AppServices.Log.Info("更新已在运行", "job busy");
            return;
        }

        try
        {
            job.SetStep("下载更新包");
            await VelopackUpdateService.DownloadAsync(p => Post(() => job.Report(p)), job.Token);

            AppServices.Log.Success("Velopack 更新已下载，准备重启", "velopack update downloaded");
            VelopackUpdateService.ApplyAndRestart();
        }
        catch (OperationCanceledException)
        {
            AppServices.Log.Warn("Velopack 更新已取消", "JOB-0100", "velopack canceled");
        }
        catch (Exception ex)
        {
            AppServices.Log.Error("Velopack 更新失败：" + ex.Message);
            AppServices.Dialog.Error(Window.GetWindow(this), "更新失败", ex.Message);
        }
        finally
        {
            job.Dispose();
        }
    }

    async Task RunSelfUpdateAsync()
    {
        if (_self is null || !_self.HasUpdate || LauncherState.OfflineMode) return;
        if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "Laplacehub", $"更新到 v{_self.LatestVersion}？")) return;

        if (!JobManager.TryStart(JobKind.Self, "工作台 自更新", out var job))
        {
            AppServices.Log.Info("工作台更新已在运行", "job busy");
            return;
        }

        var progress = new Progress<SelfUpdateProgress>(p => job.Report(p));
        try
        {
            job.SetStep("下载更新包");
            var zip = await SelfUpdateDownloader.DownloadAsync(_self.Asset, _self.LatestVersion, progress,
                (level, code, prefix, message) => AppServices.Log.Info($"{code} {message}"), job.Token);
            var updater = SelfUpdateLauncher.PrepareUpdater();
            SelfUpdateLauncher.StartApplyUpdate(updater, zip, AppContext.BaseDirectory, Environment.ProcessId, _self.CurrentVersion);
            Application.Current.Shutdown();
        }
        catch (OperationCanceledException)
        {
            AppServices.Log.Warn("工作台更新已取消", "JOB-0100", "self update canceled");
        }
        catch (Exception ex)
        {
            AppServices.Log.Error("自更新失败：" + ex.Message);
            AppServices.Dialog.Error(Window.GetWindow(this), "更新失败", "UPD-7000\r\n" + ex.Message);
        }
        finally
        {
            job.Dispose();
        }
    }

    async Task RunSelfRollbackAsync()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "backup");
        if (!Directory.Exists(dir)) { AppServices.Dialog.Info(Window.GetWindow(this), "回滚", "没有可用备份。"); return; }
        var pick = Directory.GetDirectories(dir).Where(d => File.Exists(Path.Combine(d, "Laplacehub.exe"))).OrderByDescending(d => d).FirstOrDefault();
        if (pick is null) { AppServices.Dialog.Info(Window.GetWindow(this), "回滚", "backup 里没有带 Laplacehub.exe 的备份。"); return; }
        var target = Path.GetFileName(pick).Split('-')[0];
        if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "回滚", $"回滚到 v{target}？", danger: true)) return;
        var updater = SelfUpdateLauncher.PrepareUpdater();
        SelfUpdateLauncher.StartRollback(updater, pick, AppContext.BaseDirectory, Environment.ProcessId, target);
        Application.Current.Shutdown();
    }
}
