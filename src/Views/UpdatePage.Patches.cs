using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Laplacehub.Core;

namespace Laplacehub.Views;

public sealed partial class UpdatePage
{
    ServerFeaturePatches.State[]? _featureStates;
    bool _featureChecking;
    string? _featureRevision;

    internal static string ApplicationState(string probeStatus, string? revision) => probeStatus switch
    {
        "探针通过" => revision is null ? "已检出" : "已应用",
        "缺少探针" => "未检出",
        "待实测" => revision is null ? "待确认" : "已应用 · 待实测",
        _ => "待检查"
    };

    sealed record FeatureRow(ServerFeaturePatches.Spec Patch, string Application);

    void BuildFeaturePatches()
    {
        var controls = AddSection("服务端功能补丁");
        AddActions(controls, _featureChecking, _featureChecking ? "正在核对程序…" : null,
            Primary("应用云端功能补丁", () => ApplyFeatureAsync(null)),
            Ghost("导入服务端补丁包", ImportFeaturePackageAsync),
            Ghost("复核本地", CheckFeaturesAsync));
        var passed = _featureStates?.Count(row => row.Status == "探针通过") ?? 0;
        var missing = _featureStates?.Count(row => row.Status == "缺少探针") ?? 0;
        SetItemStatus(Comp.Patches, missing > 0 ? $"缺 {missing} 项" : passed > 0 ? $"已核验 {passed} 项" : "待检查",
            C(missing > 0 ? StatusTone.Warn : passed > 0 ? StatusTone.Ok : StatusTone.Muted));
        var total = ServerFeaturePatches.Catalog.Length;
        var rows = AddSection($"功能补丁 {total} 项 · 已检出 {passed} · 缺少 {missing} · 待确认 {total - passed - missing}");
        var table = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false,
            HeadersVisibility = DataGridHeadersVisibility.Column, RowHeight = 30,
            ItemsSource = (_featureStates ?? ServerFeaturePatches.Inspect(null)).Select(row =>
                new FeatureRow(row.Patch, ApplicationState(row.Status, _featureRevision))).ToArray()
        };
        table.Columns.Add(new DataGridTextColumn { Header = "编号", Binding = new Binding("Patch.Id"), Width = 56 });
        table.Columns.Add(new DataGridTextColumn { Header = "补丁", Binding = new Binding("Patch.Name"), Width = new DataGridLength(2, DataGridLengthUnitType.Star) });
        table.Columns.Add(new DataGridTextColumn { Header = "应用状态", Binding = new Binding(nameof(FeatureRow.Application)), Width = 154 });
        if (_featureRevision is { } revision) AddDetailLine(rows, "应用版本", revision);
        rows.Body.Children.Add(table);

        if (_featureStates is null && !_featureChecking) _ = CheckFeaturesAsync();
    }

    async Task CheckFeaturesAsync()
    {
        if (_featureChecking) return;
        _featureChecking = true;
        var exe = _cfg.ServerExePath;
        try
        {
            var (states, revision) = await Task.Run(() =>
            {
                using var stream = exe is not null && File.Exists(exe)
                    ? File.Open(exe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete) : null;
                return (ServerFeaturePatches.Inspect(stream), stream is null ? null : FeaturePatchPackage.MatchingRevision(exe!));
            });
            if (exe != _cfg.ServerExePath) return;
            _featureStates = states;
            _featureRevision = revision;
            foreach (var status in _featureStates)
                AppServices.Log.Info($"[服务端补丁] {status.Patch.Id} {status.Patch.Name} · {ApplicationState(status.Status, revision)} · {status.Status} · {status.Detail}");
        }
        catch (Exception ex)
        {
            _featureStates = ServerFeaturePatches.Inspect(null);
            _featureRevision = null;
            AppServices.Log.Warn("[服务端补丁] 复核失败：" + ex.Message, "UPD-2100");
        }
        finally
        {
            _featureChecking = false;
            RefreshPanel();
        }
    }

    async Task ImportFeaturePackageAsync()
    {
        var picker = new Microsoft.Win32.OpenFileDialog
        {
            Title = "导入独立服务端功能补丁 ZIP",
            Filter = "服务端补丁包 (*.zip)|*.zip"
        };
        if (picker.ShowDialog(Window.GetWindow(this)) == true)
            await ApplyFeatureAsync(picker.FileName);
    }
    async Task ApplyFeatureAsync(string? localZip)
    {
        if (localZip is null && LauncherState.OfflineMode)
        {
            AppServices.Dialog.Info(Window.GetWindow(this), "功能补丁", "离线模式下可导入已下载的补丁 ZIP。");
            return;
        }
        ReloadUpdateConfig();
        var cfg = _cfg;
        if (!AppServices.Dialog.Confirm(Window.GetWindow(this), "应用服务端功能补丁",
            "请使用可信补丁。应用会备份并替换 EpinelPS.exe，请先退出当前服务端。继续？")) return;
        if (!JobManager.TryStart(JobKind.Server, "服务端功能补丁", out var job)) return;
        using var transferScope = job.RouteDownload();
        using var ownedJob = job;
        try
        {
            var progress = new Progress<SelfUpdateProgress>(job.Report);
            var zip = localZip ?? await FeaturePatchPackage.DownloadAsync(progress, job.Token);
            job.SetStep("校验并应用");
            var result = await Task.Run(() => FeaturePatchPackage.Apply(cfg, zip, row =>
                AppServices.Log.Info($"[服务端补丁] {row.Patch.Id} {row.Patch.Name} · {row.Status}"), job.Token), job.Token);
            job.Report(100);
            AppServices.Log.Success("[服务端补丁] " + result);
            await CheckFeaturesAsync();
            AppServices.Dialog.Info(Window.GetWindow(this), "功能补丁", result);
        }
        catch (OperationCanceledException) { job.Cancel(); AppServices.Log.Info("[服务端补丁] 已取消"); }
        catch (Exception ex)
        {
            job.Failed = true;
            AppServices.Log.Error("[服务端补丁] " + ex.Message, "UPD-2100");
            AppServices.Dialog.Error(Window.GetWindow(this), "功能补丁", ex.Message);
        }
    }
}
