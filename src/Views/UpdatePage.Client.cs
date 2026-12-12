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
        _client = await ClientManager.CheckAsync(_cfg, verify, CancellationToken.None, force);
        _patch = _client.Manifest is null ? null : await ClientPatcher.CheckAsync(_cfg, _client.Manifest, CancellationToken.None);
        var item = StatusPresenter.ClientListItem(_client.Status);
        SetItemStatus(Comp.Client, item.Text, C(item.Tone));
        SetItemSub(Comp.Client, _client.LocalVersion ?? (_client.Status == ClientStatus.Unknown ? "未知" : "未安装"));
        _lastCheckAt = DateTime.Now;
        RefreshPanel();
    }

    void BuildClient()
    {
        var st = _client;
        var chip = StatusPresenter.ClientPanelChip(st?.Status);
        AddTitle("客户端", chip.Text, C(chip.Tone));
        AddLabel("安装位置");
        AddPath(ClientManager.Root(_cfg));
        AddLabel("状态");
        AddKv(("当前", st?.LocalVersion ?? "—"),
              ("目标", st?.TargetVersion ?? "—"),
              ("清单", st is null ? "—" : st.Files is null ? "未校验" : $"{st.TotalFiles - st.IssueCount}/{st.TotalFiles}"),
              ("启动器", LauncherVersion()));

        // OPT-02：把「比的是哪一版、什么时候比的」摊开写。以前只显示版本号，
        // 资源传完却检不到更新时，用户没有任何线索判断是本地旧了还是远端没变。
        var remote = st?.Manifest?.Remote;
        var stampParts = new List<string>();
        if (_lastCheckAt is { } at) stampParts.Add($"上次检测 {at:HH:mm:ss}");
        if (st?.TargetVersion is { Length: > 0 } tv) stampParts.Add($"清单 v{tv}");
        if (remote?.LastModified is { } lm) stampParts.Add($"清单生成 {lm.ToLocalTime():MM-dd HH:mm}");
        if (remote is { FromCache: true }) stampParts.Add("命中 60 秒缓存");
        if (stampParts.Count > 0)
            _right.Children.Add(new TextBlock
            {
                Text = string.Join(" · ", stampParts),
                FontSize = UiMetrics.F10_5, Opacity = 0.6, Margin = new Thickness(0, 6, 0, 0),
                TextWrapping = TextWrapping.Wrap
            });

        AddLogLine(StatusPresenter.ClientLogLine(st));

        if (st is not null)
            AddActions(StatusPresenter.ClientActions(st.Status, st.IssueCount, st.TargetVersion)
                .Select(a => new ActionSpec(a.Text, a.Kind, a.Key == StatusPresenter.KeyRetry
                    ? (Func<Task>)(() => CheckClientAsync(false, force: true))
                    : () => RunClientAsync(a.Key), false))
                .ToArray());

        _right.Children.Add(new Border { Height = 1, Margin = new Thickness(0, 18, 0, 10), Background = (Brush)Application.Current.Resources["GlassBorder"], Opacity = 0.5 });
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(new TextBlock { Text = "客户端补丁", FontSize = UiMetrics.F14, FontWeight = FontWeights.SemiBold });
        var installed = st is not null && StatusPresenter.IsClientInstalled(st.Status);
        var status = new TextBlock { Text = installed ? (_patch is null ? "待检查" : "可操作") : "客户端未安装，无法打补丁", FontSize = UiMetrics.F11, Opacity = 0.55, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(status, 1);
        head.Children.Add(status);
        _right.Children.Add(head);

        if (!installed)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            foreach (var text in new[] { "一键打补丁", "还原原文件" })
            {
                panel.Children.Add(new Wpf.Ui.Controls.Button { Content = text, Height = 30, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 8, 0), IsEnabled = false, Opacity = 0.45 });
            }
            _right.Children.Add(panel);
            return;
        }

        if (_patch is null)
        {
            AddLogLine("[UPD-5000] 补丁状态未加载");
        }
        else
        {
            AddPatchLine("证书 CA（游戏 + 启动器）", _patch, _patch.CaApplied ? "已应用" : "未应用", _patch.CaApplied);
            AddPatchLine("启动器 0.0.6.841", _patch, _patch.LauncherApplied ? "已应用" : "未应用", _patch.LauncherApplied);
            var sodium = ClientPatcher.DescribeSodium(_patch.SodiumSize);
            AddPatchLine("sodium 加密库（必需）", _patch, _patch.SodiumApplied ? "已应用" : sodium + " · 未配对", _patch.SodiumApplied);
            if (!_patch.SodiumApplied)
                AddLogLine("[UPD-6003] sodium 未配对：客户端能握手，但登录后第一批加密包会全部 500。点「一键打补丁」即可");
            if (_patch.Error is { Length: > 0 } pe) AddLogLine("[UPD-5000] 补丁包：" + pe);
        }
        // 补丁是「修复类」动作，不是页面的主操作：主位留给状态动作（更新/修复/安装），
        // 这里用描边按钮，避免同一屏出现两个实心主色按钮抢注意力。
        AddActions(Repair("一键打补丁", RunPatchAsync), Quiet("还原原文件", RestorePatchAsync, danger: true));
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

        // 进度统一由底部下载管理器从 JobHandle 派生（百分比 / 速率 / 剩余），这里只回报。
        var progress = new Progress<SelfUpdateProgress>(p => job.Report(p));
        Action<LauncherLogLevel, string, string, string> log = (level, code, prefix, message) =>
        {
            AppServices.Log.Info($"{code} {message}");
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
            AppServices.Log.Warn("客户端操作已取消", "JOB-0100", "client job canceled");
        }
        catch (Exception ex)
        {
            AppServices.Log.Error("客户端操作失败：" + ex.Message);
            Post(() =>
            {
                if (_bottomLog is not null) _bottomLog.Text = "[UPD-5000] " + ex.Message;
            });
        }
        finally
        {
            job.Dispose();
        }
    }

    void AddPatchLine(string label, ClientPatchStatus? patch, string status, bool? ok = null)
    {
        var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new TextBlock { Text = label, FontSize = UiMetrics.F12, VerticalAlignment = VerticalAlignment.Center };
        var color = ok == true ? Color.FromRgb(76, 200, 120) : ok == false ? Color.FromRgb(226, 184, 86) : Color.FromRgb(138, 143, 152);
        var icon = new TextBlock { Text = ok == true ? "✔ " : ok == false ? "○ " : "○ ", Foreground = StatusBrush(color), FontSize = UiMetrics.F12, VerticalAlignment = VerticalAlignment.Center };
        var text = new StackPanel { Orientation = Orientation.Horizontal };
        text.Children.Add(icon);
        text.Children.Add(left);
        row.Children.Add(text);
        var right = new TextBlock { Text = status, FontSize = UiMetrics.F11, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(right, 1);
        row.Children.Add(right);
        _right.Children.Add(row);
    }

    async Task RefreshPatchAsync()
    {
        if (_client?.Manifest is null) return;
        _patch = await ClientPatcher.CheckAsync(_cfg, _client.Manifest, CancellationToken.None);
        RefreshPanel();
    }

    async Task RunPatchAsync()
    {
        if (_client?.Manifest is null) return;
        if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "补丁", "对当前客户端应用证书 CA 与 841 启动器补丁？")) return;
        try
        {
            var before = _patch;
            await ClientManager.ApplyPatchesOnlyAsync(_cfg, _client.Manifest, (level, code, prefix, message) => AppServices.Log.Info($"{code} {message}"), CancellationToken.None);
            _patch = await ClientPatcher.CheckAsync(_cfg, _client.Manifest, CancellationToken.None);
            int n = 0; if (before?.CaApplied != true && _patch.CaApplied) n++; if (before?.LauncherApplied != true && _patch.LauncherApplied) n++;
            AppServices.Dialog.Info(Window.GetWindow(this), "补丁", $"已应用 {n} 项补丁。");
            RefreshPanel();
        }
        catch (Exception ex)
        {
            AppServices.Dialog.Error(Window.GetWindow(this), "补丁", "打补丁失败：" + ex.Message);
        }
    }

    async Task RestorePatchAsync()
    {
        if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "还原原文件", "把启动器和两个 pem 的最新 .bak-* 还原回去？", danger: true)) return;
        try
        {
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
        var candidates = new List<string>();
        if (_cfg.PrivateRoot is not null) candidates.Add(Path.Combine(_cfg.PrivateRoot, "双服切换", "补丁"));
        if (_cfg.ServerDir is not null) candidates.Add(Path.Combine(_cfg.ServerDir, "..", "双服切换", "补丁"));
        var dir = candidates.FirstOrDefault(Directory.Exists) ?? (candidates.Count > 0 ? candidates[0] : "");
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return ("未找到", dir);
        var patches = Directory.GetFiles(dir, "*.patch").OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        if (patches.Count == 0) return ("0 个", dir);
        var last = Path.GetFileName(patches[^1]);
        return ($"01~{patches.Count:00} · {patches.Count} 个（最后：{last}）", dir);
    }
}
