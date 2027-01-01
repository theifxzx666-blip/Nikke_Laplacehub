using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Laplacehub.Core;

namespace Laplacehub.Core;

public readonly record struct SelfUpdateProgress(long Received, long Total, double Fraction);

/// <summary>
/// 流式下载工作台更新包，sha256 不符删掉重下一次，仍不符报 UPD-7002。
/// 支持 http(s) 和 file://（本地测试）。
/// </summary>
public static class SelfUpdateDownloader
{
    static readonly HttpClient Http = new(NetProxy.Handler()) { Timeout = TimeSpan.FromMinutes(30) };

    static SelfUpdateDownloader()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("Laplacehub-SelfUpdate/1.18");
        Http.DefaultRequestVersion = HttpVersion.Version11;
        Http.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
    }

    /// <summary>
    /// 选通道 → 流式下载 → sha256 校验。sha 不符整包重下一次，仍不符 UPD-7002。
    /// 首选通道 15 秒平均低于 150 KB/s 时自动切第二候选，并用 Range 从已有字节续传。
    /// </summary>
    public sealed class PartSession
    {
        internal readonly AppConfig? Config = ConfigStore.Load();
        internal volatile string? Preferred;
    }

    public static async Task<string> DownloadAsync(
        SelfUpdateAsset asset,
        string version,
        IProgress<SelfUpdateProgress>? progress,
        Action<LauncherLogLevel, string, string, string>? log,
        CancellationToken ct, PartSession? session = null)
    {
        var dir = Path.Combine(Path.GetTempPath(), "Laplacehub-update", Sanitize(version));
        Directory.CreateDirectory(dir);
        var zip = Path.Combine(dir, "pkg.zip");

        ClientManager.RequireSpace(dir, asset.Size - (File.Exists(zip) ? new FileInfo(zip).Length : 0), "下载更新包");
        var cfg = session is null ? ConfigStore.Load() : session.Config;
        var preferredName = session?.Preferred ?? cfg?.SelfUpdatePreferredChannel;
        var channels = SelfUpdateMirrors.Build(asset, cfg);
        if (channels.Count == 0)
            throw new SelfUpdateException("UPD-7003", "manifest 没有可用下载通道");

        var local = SelfUpdateChecker.TryLocalPath(asset.Url, out _);
        List<SelfUpdateChannel> order;
        if (local || channels.Count <= 1)
        {
            order = channels;
        }
        else if (!string.IsNullOrWhiteSpace(preferredName) &&
                 channels.FirstOrDefault(c => c.Name.Equals(preferredName, StringComparison.OrdinalIgnoreCase)) is { } preferred)
        {
            order = new[] { preferred }.Concat(channels.Where(c => c != preferred)).ToList();
            log?.Invoke(LauncherLogLevel.Normal, "UPD-7000", "..",
                $"优先使用上次通道 {preferred.Name}（跳过探测）");
        }
        else
        {
            var probes = await SelfUpdateMirrors.ProbeAsync(channels, log, ct).ConfigureAwait(false);
            var fast = probes.Where(p => p.Ok).OrderByDescending(p => p.BytesPerSecond).Take(2).ToList();
            if (fast.Count == 0) fast = probes.Take(2).ToList();
            order = fast.Select(p => channels.First(c => string.Equals(c.Url, p.Url, StringComparison.OrdinalIgnoreCase))).ToList();
            if (order.Count == 0) order = channels.Take(2).ToList();
            // 前两名优先，其余线路保留用于故障切换。
            order.AddRange(channels.Where(c => !order.Contains(c)).ToArray());
            var best = fast.FirstOrDefault();
            log?.Invoke(LauncherLogLevel.Success, "UPD-7000", "OK",
                $"使用通道 {order[0].Name}（{(best is null ? 0 : best.BytesPerSecond / 1024):0} KB/s）");
        }

        // 大包（客户端 830 MB / 服务端 216 MB）走哪条出口必须写进日志：
        // GitHub 经代理、国内镜像直连，出问题时这一行能立刻区分「代理没开」和「镜像挂了」。
        log?.Invoke(LauncherLogLevel.Normal, "UPD-7002", "..",
            $"出口 {NetProxy.DescribeRoute(order[0].Url)}");

        var expected = (asset.Sha256 ?? "").Trim().ToLowerInvariant();
        Exception? last = null;
        var lastWasSha = false;

        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                ct.ThrowIfCancellationRequested();
                if (attempt == 0 && File.Exists(zip) && expected.Length == 64 &&
                    (asset.Size <= 0 || new FileInfo(zip).Length == asset.Size) &&
                    string.Equals(await Task.Run(() => Sha256File(zip), ct), expected, StringComparison.OrdinalIgnoreCase))
                {
                    var length = new FileInfo(zip).Length;
                    progress?.Report(new SelfUpdateProgress(length, length, 1));
                    log?.Invoke(LauncherLogLevel.Success, "UPD-7002", "OK", "已复用校验通过的下载缓存");
                    return zip;
                }

                log?.Invoke(LauncherLogLevel.Normal, "UPD-7002", "..",
                    $"开始下载（{order[0].Name}，{asset.Size / 1048576.0:0.0} MB）");

                var used = await DownloadChannelsAsync(order, asset, zip, progress, log, ct).ConfigureAwait(false);

                var actual = Sha256File(zip);
                if (string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                {
                    if (session is not null) session.Preferred = used.Name;
                    else if (cfg is not null && !local && cfg.SelfUpdatePreferredChannel != used.Name)
                    {
                        cfg.SelfUpdatePreferredChannel = used.Name;
                        ConfigStore.Save(cfg);
                    }
                    log?.Invoke(LauncherLogLevel.Success, "UPD-7002", "OK",
                        $"下载并校验完成：{zip}（sha256 {actual[..12]}…，通道 {used.Name}）");
                    return zip;
                }

                lastWasSha = true;
                last = new Exception($"sha256 不符：期望 {expected[..12]}…，实际 {actual[..12]}…");
                log?.Invoke(LauncherLogLevel.Warn, "UPD-7002", "WRN",
                    $"sha256 不符，删除重下一次（{attempt + 1}/2）");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                last = ex;
                lastWasSha = false;
                log?.Invoke(LauncherLogLevel.Warn, "UPD-7001", "WRN",
                    $"下载失败（{attempt + 1}/2）：{ex.Message}");
            }

            if (lastWasSha && File.Exists(zip)) File.Delete(zip);

            if (attempt == 0)
                log?.Invoke(LauncherLogLevel.Normal, "UPD-7002", "..", "准备重试…");
        }

        throw new SelfUpdateException(
            lastWasSha ? "UPD-7002" : "UPD-7001",
            lastWasSha
                ? "更新包 sha256 两次都不符，已放弃；原安装未改动"
                : "更新包下载失败，已放弃；原安装未改动。详情：" + last?.Message);
    }

    static async Task<SelfUpdateChannel> DownloadChannelsAsync(
        IReadOnlyList<SelfUpdateChannel> order,
        SelfUpdateAsset asset,
        string zip,
        IProgress<SelfUpdateProgress>? progress,
        Action<LauncherLogLevel, string, string, string>? log,
        CancellationToken ct)
    {
        Exception? last = null;
        for (var i = 0; i < order.Count; i++)
        {
            var channel = order[i];
            try
            {
                await DownloadChannelAsync(asset, channel, zip, allowSwitch: i == 0, progress, log, ct)
                    .ConfigureAwait(false);
                return channel;
            }
            catch (SlowChannelException ex)
            {
                last = ex;
                if (i + 1 < order.Count)
                {
                    log?.Invoke(LauncherLogLevel.Warn, "UPD-7000", "WRN",
                        $"降速切换 → {order[i + 1].Name}");
                    continue;
                }
                log?.Invoke(LauncherLogLevel.Warn, "UPD-7000", "WRN",
                    $"{channel.Name} 平均 {ex.BytesPerSecond / 1024:0} KB/s，已无备用通道");
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && i + 1 < order.Count)
            {
                last = ex;
                log?.Invoke(LauncherLogLevel.Warn, "UPD-7000", "WRN",
                    $"通道 {channel.Name} 失败，切换 → {order[i + 1].Name}：{ex.Message}");
            }
        }

        throw last ?? new IOException("没有可用下载通道");
    }

    static async Task DownloadChannelAsync(
        SelfUpdateAsset asset,
        SelfUpdateChannel channel,
        string zip,
        bool allowSwitch,
        IProgress<SelfUpdateProgress>? progress,
        Action<LauncherLogLevel, string, string, string>? log,
        CancellationToken ct)
    {
        var total = Math.Max(0, asset.Size);

        if (SelfUpdateChecker.TryLocalPath(channel.Url, out var local))
        {
            if (File.Exists(zip)) File.Delete(zip);
            var len = new FileInfo(local).Length;
            await using (var localInput = File.OpenRead(local))
            await using (var localOutput = File.Create(zip))
                await localInput.CopyToAsync(localOutput, 81920, ct).ConfigureAwait(false);
            progress?.Report(new SelfUpdateProgress(len, len, 1));
            return;
        }

        var start = File.Exists(zip) ? new FileInfo(zip).Length : 0;
        if (total > 0 && start >= total) { try { File.Delete(zip); } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ } start = 0; }

        using var req = new HttpRequestMessage(HttpMethod.Get, channel.Url);
        if (start > 0) req.Headers.Range = new RangeHeaderValue(start, null);
        using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            throw new IOException($"HTTP {(int)resp.StatusCode}");

        if (resp.StatusCode == HttpStatusCode.PartialContent && resp.Content.Headers.ContentRange?.From != start)
            throw new IOException("下载源返回的续传位置不匹配，已停止拼接");
        if (start > 0 && resp.StatusCode != HttpStatusCode.PartialContent)
        {
            start = 0;
            try { if (File.Exists(zip)) File.Delete(zip); } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
        }

        using var output = new FileStream(zip, start > 0 ? FileMode.Append : FileMode.Create,
            FileAccess.Write, FileShare.Read);
        var received = start;
        var firstBytes = start;
        var sw = Stopwatch.StartNew();
        var lastReport = 0L;
        var lastLogPct = -1;

        await using var input = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var buffer = new byte[81920];
        int read;
        while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            received += read;

            var now = Environment.TickCount64;
            var frac = total > 0 ? (double)received / total : 0;
            if (now - lastReport >= 120)
            {
                progress?.Report(new SelfUpdateProgress(received, total,
                    total > 0 ? Math.Clamp(frac, 0, 1) : 0));
                lastReport = now;
            }

            var pct = (int)Math.Floor(frac * 100);
            if (pct >= 25 && pct >= lastLogPct + 25)
            {
                lastLogPct = pct;
                log?.Invoke(LauncherLogLevel.Normal, "UPD-7002", "..",
                    $"{channel.Name} 下载 {pct}%");
            }

            if (allowSwitch && received < total && sw.Elapsed.TotalSeconds >= 15)
            {
                var avg = (received - firstBytes) / sw.Elapsed.TotalSeconds;
                if (avg < 150 * 1024)
                    throw new SlowChannelException(channel.Name, avg);
            }
        }

        if (total > 0 && received != total)
            throw new IOException($"下载不完整（收到 {received} / {total} 字节），将尝试续传");
        progress?.Report(new SelfUpdateProgress(received, total > 0 ? total : received,
            total > 0 ? Math.Clamp((double)received / total, 0, 1) : 1));
    }

    public static string Sha256File(string path)
    {
        using var stream = File.OpenRead(path);
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
    }

    static string Sanitize(string version)
    {
        var chars = version.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_').ToArray();
        var s = new string(chars);
        return string.IsNullOrWhiteSpace(s) ? "unknown" : s;
    }
}

internal sealed class SlowChannelException : Exception
{
    public double BytesPerSecond { get; }

    public SlowChannelException(string channel, double bytesPerSecond)
        : base($"{channel} 过慢：{bytesPerSecond / 1024:0} KB/s")
        => BytesPerSecond = bytesPerSecond;
}
/// <summary>把当前 exe 复制到临时目录，启动 updater 子进程。</summary>
public static class SelfUpdateLauncher
{
    public static string PrepareUpdater()
    {
        var src = Environment.ProcessPath ??
                  Process.GetCurrentProcess().MainModule?.FileName;
        if (string.IsNullOrWhiteSpace(src) || !File.Exists(src))
            throw new SelfUpdateException("UPD-7004", "找不到当前工作台 exe");

        var dir = Path.Combine(Path.GetTempPath(), "Laplacehub-update", "updater");
        Directory.CreateDirectory(dir);
        var dst = Path.Combine(dir, "Laplacehub.exe");

        if (!string.Equals(Path.GetFullPath(src), Path.GetFullPath(dst), StringComparison.OrdinalIgnoreCase))
            File.Copy(src, dst, overwrite: true);

        return dst;
    }

    public static void StartApplyUpdate(string updater, string zip, string installDir, int pid, string oldVersion)
        => Start(updater, "--apply-update", zip, installDir, pid.ToString(), oldVersion);

    public static void StartRollback(string updater, string backupDir, string installDir, int pid, string targetVersion)
        => Start(updater, "--apply-rollback", backupDir, installDir, pid.ToString(), targetVersion);

    static void Start(string exe, params string[] args)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
            CreateNoWindow = true
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        Process.Start(psi);
    }
}

/// <summary>
/// updater 子进程本体：等旧进程退出 → 备份 → 解压覆盖 → 启动新 exe。
/// 还负责回滚：用 backup 目录覆盖回去。
/// </summary>
public static class SelfUpdater
{
    public static int ApplyUpdate(string zip, string installDir, int pid, string oldVersion)
    {
        using var log = new SelfUpdateFileLog(installDir, "apply");
        log.Write(LauncherLogLevel.Normal, "UPD-7000", "..",
            $"开始应用更新：v{oldVersion} → {zip}");

        if (!Directory.Exists(installDir) || !File.Exists(zip))
            return Fail(log, "UPD-7003", "更新包或安装目录不存在");

        if (!WaitForExit(pid, 15000, log))
            return Fail(log, "UPD-7004", "工作台 15 秒内没有退出，请手动关闭后重试");

        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var backup = Path.Combine(installDir, "backup", $"{Safe(oldVersion)}-{stamp}");

        try
        {
            log.Write(LauncherLogLevel.Normal, "UPD-7004", "..", "备份安装目录 → " + backup);
            CopyTree(installDir, backup, forBackup: true, log);
            log.Write(LauncherLogLevel.Success, "UPD-7004", "OK", "备份完成：" + backup);
        }
        catch (Exception ex)
        {
            return Fail(log, "UPD-7004", "备份失败：" + ex.Message + "；未改安装目录");
        }

        var stage = Path.Combine(Path.GetTempPath(), "Laplacehub-update", "stage-" + stamp);
        var keepStage = false;
        var replaced = false;

        try
        {
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
            ZipFile.ExtractToDirectory(zip, stage);

            if (!File.Exists(Path.Combine(stage, "Laplacehub.exe")))
                throw new SelfUpdateException("UPD-7003", "包结构异常：根目录没有 Laplacehub.exe");

            var stagedExe = Path.Combine(stage, "Laplacehub.exe");
            var targetVersion = FileVersionInfo.GetVersionInfo(stagedExe).FileVersion ?? "";
            log.Write(LauncherLogLevel.Normal, "UPD-7003", "..", "解压完成；staged 版本：" + targetVersion);
            MoveExeAside(installDir, stamp, log);
            CopyTree(stage, installDir, forBackup: false, log);
            replaced = true;
            var installedExe = Path.Combine(installDir, "Laplacehub.exe");
            var stagedHash = UpdateFileOps.Sha256File(stagedExe);
            var installedHash = UpdateFileOps.Sha256File(installedExe);
            log.Write(LauncherLogLevel.Normal, "UPD-7004", "..", $"覆盖 Laplacehub.exe 完成；staged sha256 {stagedHash[..12]}… installed {installedHash[..12]}…");
            if (string.IsNullOrWhiteSpace(targetVersion) || !string.Equals(stagedHash, installedHash, StringComparison.OrdinalIgnoreCase))
            {
                log.Write(LauncherLogLevel.Error, "UPD-7004", "ERR", $"新版本校验失败：staged={targetVersion} hash 不一致；staged 保留 {stage}");
                keepStage = true;
                return Fail(log, "UPD-7004", "新版本校验失败（安装后 exe 与 staged 不一致）；staged 保留：" + stage);
            }
            log.Write(LauncherLogLevel.Success, "UPD-7004", "OK", "新版本校验通过：v" + targetVersion + "（staged/installed sha256 一致）");
            log.Write(LauncherLogLevel.Success, "UPD-7003", "OK", "覆盖完成（Laplacehub.json / logs / backup 未动）");
        }
        catch (SelfUpdateException ex)
        {
            if (TryStartAfterReplace(replaced, installDir, oldVersion, log)) return 0;
            return Fail(log, ex.Code, ex.Message + "；备份在：" + backup);
        }
        catch (Exception ex)
        {
            if (TryStartAfterReplace(replaced, installDir, oldVersion, log)) return 0;
            return Fail(log, "UPD-7003", "解压或包结构异常：" + ex.Message + "；备份在：" + backup);
        }
        finally
        {
            if (!keepStage) try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
        }

        try
        {
            var exe = Path.Combine(installDir, "Laplacehub.exe");
            if (!File.Exists(exe))
                throw new SelfUpdateException("UPD-7004", "覆盖后找不到 Laplacehub.exe");

            StartExe(exe, "--updated-from", oldVersion, installDir);
            log.Write(LauncherLogLevel.Success, "UPD-7000", "OK",
                $"更新完成，已启动新版本（--updated-from {oldVersion}）；备份：{backup}");
            return 0;
        }
        catch (Exception ex)
        {
            return Fail(log, "UPD-7004", "替换后启动失败：" + ex.Message + "；备份在：" + backup);
        }
    }

    public static int ApplyRollback(string backupDir, string installDir, int pid, string targetVersion)
    {
        using var log = new SelfUpdateFileLog(installDir, "rollback");
        log.Write(LauncherLogLevel.Normal, "UPD-7005", "..",
            $"开始回滚：{backupDir} → v{targetVersion}");

        if (!Directory.Exists(backupDir) ||
            !File.Exists(Path.Combine(backupDir, "Laplacehub.exe")))
            return Fail(log, "UPD-7005", "备份目录里没有 Laplacehub.exe");

        if (!WaitForExit(pid, 15000, log))
            return Fail(log, "UPD-7005", "工作台 15 秒内没有退出，请手动关闭后重试");

        try
        {
            log.Write(LauncherLogLevel.Normal, "UPD-7005", "..", "用备份覆盖安装目录");
            MoveExeAside(installDir, DateTime.Now.ToString("yyyyMMdd-HHmmss"), log);
            CopyTree(backupDir, installDir, forBackup: false, log);
            var exe = Path.Combine(installDir, "Laplacehub.exe");
            var backupExe = Path.Combine(backupDir, "Laplacehub.exe");
            var backupHash = UpdateFileOps.Sha256File(backupExe);
            var installedHash = UpdateFileOps.Sha256File(exe);
            log.Write(LauncherLogLevel.Normal, "UPD-7005", "..", $"覆盖 Laplacehub.exe 完成；backup sha256 {backupHash[..12]}… installed {installedHash[..12]}…");
            if (!string.Equals(backupHash, installedHash, StringComparison.OrdinalIgnoreCase))
                return Fail(log, "UPD-7005", "回滚校验失败：安装后 exe 与备份不一致");
            log.Write(LauncherLogLevel.Success, "UPD-7005", "OK", "回滚版本校验通过：v" + targetVersion + "（backup/installed sha256 一致）");
            log.Write(LauncherLogLevel.Success, "UPD-7005", "OK", "覆盖完成（Laplacehub.json / logs / backup 未动）");
            StartExe(exe, "--rolled-back-to", targetVersion, installDir);
            log.Write(LauncherLogLevel.Success, "UPD-7005", "OK", $"回滚完成，已启动 v{targetVersion}");
            return 0;
        }
        catch (Exception ex)
        {
            return Fail(log, "UPD-7005", "回滚失败：" + ex.Message);
        }
    }

    static void MoveExeAside(string installDir, string stamp, SelfUpdateFileLog log)
    {
        var exe = Path.Combine(installDir, "Laplacehub.exe");
        if (!File.Exists(exe)) { log.Write(LauncherLogLevel.Warn, "UPD-7004", "WRN", "旧 exe 不存在，跳过改名"); return; }
        var bak = exe + ".old-" + stamp;
        try
        {
            if (File.Exists(bak)) File.Delete(bak);
            File.Move(exe, bak);
            log.Write(LauncherLogLevel.Normal, "UPD-7004", "..", "旧 exe 改名 → " + bak);
        }
        catch (Exception ex)
        {
            log.Write(LauncherLogLevel.Error, "UPD-7004", "ERR", "旧 exe 改名失败：" + ex.Message);
            throw;
        }
    }

    static bool WaitForExit(int pid, int timeoutMs, SelfUpdateFileLog log)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            if (p.WaitForExit(timeoutMs)) return true;
            log.Write(LauncherLogLevel.Warn, "UPD-7004", "WRN", $"PID {pid} 仍在运行");
            return false;
        }
        catch (ArgumentException)
        {
            return true; // 已经退出
        }
        catch (Exception ex)
        {
            log.Write(LauncherLogLevel.Warn, "UPD-7004", "WRN", "等待进程失败：" + ex.Message);
            return false;
        }
    }

    static int Fail(SelfUpdateFileLog log, string code, string message)
    {
        log.Write(LauncherLogLevel.Error, code, "ERR", message);
        try
        {
            AppServices.Dialog.Error(null, "Laplacehub 更新失败（" + code + "）", message + "\r\n\r\n安装目录没有自动回滚。可在启动后打开：设置 → 更新 → 回滚到上一版本。");
        }
        catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
        return 1;
    }

    /// <summary>替换已完成但收尾抛异常时，仍然把新版本拉起来，避免「文件更新了、程序没起来」。</summary>
    static bool TryStartAfterReplace(bool replaced, string installDir, string oldVersion, SelfUpdateFileLog log)
    {
        if (!replaced) return false;
        try
        {
            var exe = Path.Combine(installDir, "Laplacehub.exe");
            if (!File.Exists(exe)) return false;
            StartExe(exe, "--updated-from", oldVersion, installDir);
            log.Write(LauncherLogLevel.Warn, "UPD-0000", "WRN", "收尾步骤异常，但文件替换已完成，已拉起新版本");
            return true;
        }
        catch { return false; }
    }

    static void StartExe(string exe, string argName, string argValue, string installDir)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            WorkingDirectory = installDir
        };
        psi.ArgumentList.Add(argName);
        psi.ArgumentList.Add(argValue);
        Process.Start(psi);
    }

    static bool IsProtected(string rel)
    {
        var p = rel.Replace('/', '\\');
        if (p.Equals("Laplacehub.json", StringComparison.OrdinalIgnoreCase)) return true;
        if (p.Equals("logs", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("logs\\", StringComparison.OrdinalIgnoreCase)) return true;
        if (p.Equals("backup", StringComparison.OrdinalIgnoreCase) ||
            p.StartsWith("backup\\", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>
    /// 逐文件复制。备份时跳过 logs/backup/Laplacehub.json；>50MB 的非 exe 只记不备。
    /// 覆盖时同样跳过这三处；补丁目录只覆盖 zip 里有的文件，不删除用户自加文件。
    /// </summary>
    static void CopyTree(string source, string dest, bool forBackup, SelfUpdateFileLog log)
    {
        Directory.CreateDirectory(dest);

        foreach (var file in Directory.GetFiles(source))
        {
            var name = Path.GetFileName(file);
            if (IsProtected(name)) continue;

            var len = new FileInfo(file).Length;
            if (forBackup && len > 50L * 1024 * 1024 &&
                !name.Equals("Laplacehub.exe", StringComparison.OrdinalIgnoreCase))
            {
                log.Write(LauncherLogLevel.Warn, "UPD-7004", "WRN",
                    $"跳过大文件备份（{len / 1048576.0:0.0} MB）：{name}");
                continue;
            }

            log.Write(LauncherLogLevel.Normal, "UPD-7004", "..", (forBackup ? "备份 " : "覆盖 ") + name);
            File.Copy(file, Path.Combine(dest, name), overwrite: true);
        }

        foreach (var dir in Directory.GetDirectories(source))
        {
            var name = Path.GetFileName(dir);
            if (IsProtected(name)) continue;
            CopyTree(dir, Path.Combine(dest, name), forBackup, log);
        }
    }

    static string Safe(string version)
    {
        var chars = version.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_').ToArray();
        return new string(chars);
    }
}

/// <summary>updater 子进程的日志：install\logs\update-<时间戳>-<suffix>.log。</summary>
internal sealed class SelfUpdateFileLog : IDisposable
{
    readonly StreamWriter? _writer;

    public string FilePath { get; } = "";

    public SelfUpdateFileLog(string installDir, string suffix)
    {
        try
        {
            var dir = Path.Combine(installDir, "logs");
            Directory.CreateDirectory(dir);
            FilePath = Path.Combine(dir, $"update-{DateTime.Now:yyyyMMdd-HHmmss}-{suffix}.log");
            _writer = new StreamWriter(FilePath, append: true, Encoding.UTF8) { AutoFlush = true };
        }
        catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
    }

    public void Write(LauncherLogLevel level, string code, string prefix, string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss} [{code}] [{prefix}] {message}";
        try { _writer?.WriteLine(line); } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
    }

    public void Dispose()
    {
        try { _writer?.Dispose(); } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
    }
}