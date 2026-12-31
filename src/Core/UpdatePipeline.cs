using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Laplacehub.Services;

namespace Laplacehub.Core;

public enum UpdateStepState
{
    Pending,
    Running,
    Done,
    Failed,
    Skipped
}

/// <summary>更新日志的一行。文件格式和界面格式都由它派生。</summary>
public enum LauncherLogLevel { Normal, Success, Warn, Error }

public sealed record UpdateLogEntry(DateTime At, LauncherLogLevel Level, string Code, string Prefix, string Message)
{
    public string FileLine => $"{At:HH:mm:ss} [{Code}] [{Prefix}] {Message}";
    public string Body => $"[{Code}] [{Prefix}] {Message}";
}

public sealed record UpdateProgress(int StepIndex, double OverallPercent, double StepFraction, string Detail);

public enum UpdateOutcome
{
    Success,
    Failed,
    Aborted
}

public sealed record UpdateResult(
    UpdateOutcome Outcome,
    string? ErrorCode,
    string? ErrorMessage,
    string? BackupPath,
    string? WorkDir,
    string? LogFile,
    bool DryRun);

public sealed class UpdateStepException : Exception
{
    public string Code { get; }
    public string ShortMessage { get; }

    public UpdateStepException(string code, string message, string? shortMessage = null, Exception? inner = null)
        : base(message, inner)
    {
        Code = code;
        ShortMessage = shortMessage ?? FirstLine(message);
    }

    static string FirstLine(string s)
    {
        var line = s.Replace("\r", "").Split('\n')[0].Trim();
        return line.Length <= 80 ? line : line[..80] + "…";
    }
}

/// <summary>当前步骤被用户主动中止（不是失败）。</summary>
public sealed class UpdateAbortException : Exception
{
    public UpdateAbortException(string message) : base(message) { }
}

/// <summary>按设计跳过的步骤（例如官服客户端还没更新），不算失败。</summary>
public sealed class UpdateSkippedException : Exception
{
    public UpdateSkippedException(string message) : base(message) { }
}

/// <summary>
/// T2 一键更新流水线：下载 → 套补丁 → 编译 → 备份 → 部署 → 预热静态表 → 同步客户端。
/// 只做文件/进程操作，不碰界面；界面通过回调收进度和日志。
/// </summary>
public sealed class UpdatePipeline
{
    public const string DownloadUrl = "https://codeload.github.com/EpinelPS/EpinelPS/zip/refs/heads/main";
    public const string RequiredLauncherVersionName = "nikke_launcher_0.0.6.935";
    public const string RequiredLauncherVersionId = "0.0.6.935";

    public static readonly string[] StepNames =
    {
        "下载上游源码",
        "应用本地补丁",
        "编译发布",
        "备份现有部署",
        "部署服务端",
        "预热静态表",
        "同步客户端资源"
    };

    // 总进度权重，和 7 个步骤一一对应，合计 100
    static readonly int[] Weights = { 20, 10, 30, 10, 15, 10, 5 };

    static readonly HttpClient Http = new(NetProxy.Handler()) { Timeout = TimeSpan.FromMinutes(30) };

    static readonly Regex Ansi = new(@"\x1B\[[0-9;?]*[ -/]*[@-~]", RegexOptions.Compiled);

    static UpdatePipeline()
    {
        // 和检查器一样固定 HTTP/1.1，避免部分网络下 ALPN h2 被中间设备 reset
        Http.DefaultRequestVersion = HttpVersion.Version11;
        Http.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
    }

    static readonly JsonDocumentOptions JsonOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    readonly AppConfig _cfg;
    readonly UpdateCheckResult _info;
    readonly bool _dryRun;
    readonly Action<UpdateLogEntry>? _onLog;
    readonly Action<UpdateProgress>? _onProgress;
    readonly Action<int, UpdateStepState, string>? _onStep;
    readonly Func<string, bool>? _onExternalStopPrompt;

    ServerLogWriter? _writer;
    string _workRoot = "";
    string _sourceRoot = "";
    string _publishDir = "";
    string _logFile = "";
    string? _backupPath;

    int _completedWeight;
    int _currentStep;

    public UpdatePipeline(
        AppConfig cfg,
        UpdateCheckResult info,
        bool dryRun,
        Action<UpdateLogEntry>? onLog = null,
        Action<UpdateProgress>? onProgress = null,
        Action<int, UpdateStepState, string>? onStep = null,
        Func<string, bool>? onExternalStopPrompt = null)
    {
        _cfg = cfg;
        _info = info;
        _dryRun = dryRun;
        _onLog = onLog;
        _onProgress = onProgress;
        _onStep = onStep;
        _onExternalStopPrompt = onExternalStopPrompt;
    }

    public async Task<UpdateResult> RunAsync(CancellationToken ct)
    {
        var logDir = ConfigStore.LogDir;
        var logBase = "update-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");

        if (!string.IsNullOrWhiteSpace(logDir))
        {
            _logFile = Path.Combine(logDir, logBase + ".log");
            try { _writer = new ServerLogWriter(logDir, _cfg.ServerLogMaxMB, logBase); }
            catch { _writer = null; }
        }

        try
        {
            Log(LauncherLogLevel.Normal, "UPD-0000", "..",
                $"更新开始：{_info.CurrentVersion ?? "(本地版本未知)"} → {_info.UpstreamVersion}" +
                (_dryRun ? "（演练模式）" : "（实跑）"));
            Log(LauncherLogLevel.Normal, "UPD-0000", "..", "日志文件：" + (_logFile.Length > 0 ? _logFile : "(写不进 logs)"));

            try { PrepareWorkDir(); }
            catch (Exception ex)
            {
                _onStep?.Invoke(0, UpdateStepState.Failed, "UPD-1000 · 工作目录");
                Log(LauncherLogLevel.Error, "UPD-1000", "ERR", "准备工作目录失败：" + ex.Message);
                return new UpdateResult(UpdateOutcome.Failed, "UPD-1000", ex.Message, null, _workRoot, _logFile, _dryRun);
            }

            Log(LauncherLogLevel.Normal, "UPD-0000", "..", "工作目录：" + _workRoot);

            if (ct.IsCancellationRequested) return Aborted("开始前已请求中止");

            await RunStepAsync(0, StepDownloadAsync, "UPD-1001");
            if (ct.IsCancellationRequested) return Aborted("「下载上游源码」完成后中止");

            await RunStepAsync(1, StepPatchAsync, "UPD-2001");
            if (ct.IsCancellationRequested) return Aborted("「应用本地补丁」完成后中止");

            await RunStepAsync(2, StepCompileAsync, "UPD-3001");
            if (ct.IsCancellationRequested) return Aborted("「编译发布」完成后中止");

            await RunStepAsync(3, StepBackupAsync, "UPD-4001");
            if (ct.IsCancellationRequested) return Aborted("「备份现有部署」完成后中止");

            await RunStepAsync(4, StepDeployAsync, "UPD-4002");
            if (ct.IsCancellationRequested) return Aborted("「部署服务端」完成后中止");

            await RunStepAsync(5, StepPrewarmAsync, "UPD-5001");
            if (ct.IsCancellationRequested) return Aborted("「预热静态表」完成后中止");

            await RunStepAsync(6, StepSyncClientAsync, "UPD-5002");

            // 成功：实跑清理工作目录；演练保留，方便核对产物
            if (_dryRun)
            {
                Log(LauncherLogLevel.Warn, "UPD-0000", "WRN", "演练完成，工作目录保留：" + _workRoot);
            }
            else
            {
                CleanupWorkDir();

                // 服务端刚换过包：清掉线路选优缓存，下一次启动私服 / 切官服会重新实测
                // （cloud 的静态表路径在包更新后常变，旧选优记录不再可信）。
                // 只删 host-plan.json，不动测速路径缓存 —— 路径与线路无关，仍然有效。
                HostPlanBuilder.Invalidate();
                Log(LauncherLogLevel.Normal, "UPD-0000", "OK", "已清线路选优缓存，下次启动将重新实测 CDN 节点");
            }

            Log(LauncherLogLevel.Success, "UPD-0000", "OK",
                _dryRun ? "演练完成：未部署（备份与更新日志已写）" : "更新完成，建议在游戏内确认版本");
            return new UpdateResult(UpdateOutcome.Success, null, null, _backupPath, _workRoot, _logFile, _dryRun);
        }
        catch (UpdateAbortException ex)
        {
            Log(LauncherLogLevel.Warn, "UPD-0000", "WRN", "更新已中止：" + ex.Message);
            return new UpdateResult(UpdateOutcome.Aborted, null, ex.Message, _backupPath, _workRoot, _logFile, _dryRun);
        }
        catch (UpdateStepException ex)
        {
            // RunStepAsync 已经打过 [ERR] 了，这里只补工作目录/备份路径
            Log(LauncherLogLevel.Warn, "UPD-0000", "WRN",
                "工作目录保留：" + _workRoot + (_backupPath is null ? "" : "；备份：" + _backupPath));
            return new UpdateResult(UpdateOutcome.Failed, ex.Code, ex.Message, _backupPath, _workRoot, _logFile, _dryRun);
        }
        catch (Exception ex)
        {
            Log(LauncherLogLevel.Error, "UPD-0000", "ERR", "未预期错误：" + ex.Message);
            Log(LauncherLogLevel.Warn, "UPD-0000", "WRN", "工作目录保留：" + _workRoot);
            return new UpdateResult(UpdateOutcome.Failed, "UPD-0000", ex.Message, _backupPath, _workRoot, _logFile, _dryRun);
        }
        finally
        {
            try { _writer?.Dispose(); } catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }
            _writer = null;
        }
    }

    UpdateResult Aborted(string reason)
    {
        Log(LauncherLogLevel.Warn, "UPD-0000", "WRN", "已中止：" + reason + "；已完成步骤保留，重跑即可");
        return new UpdateResult(UpdateOutcome.Aborted, null, reason, _backupPath, _workRoot, _logFile, _dryRun);
    }

    // ---------------------------------------------------------------- 步骤包装

    async Task RunStepAsync(int index, Func<Task> body, string primaryCode)
    {
        _currentStep = index;
        _onStep?.Invoke(index, UpdateStepState.Running, "进行中");
        _onProgress?.Invoke(new UpdateProgress(index, _completedWeight, 0, "进行中"));
        Log(LauncherLogLevel.Normal, primaryCode, "..", "开始：" + StepNames[index]);

        var sw = Stopwatch.StartNew();
        try
        {
            await body().ConfigureAwait(false);
        }
        catch (UpdateSkippedException ex)
        {
            sw.Stop();
            Log(LauncherLogLevel.Warn, primaryCode, "WRN", ex.Message);
            _onStep?.Invoke(index, UpdateStepState.Skipped, "跳过 · " + ex.Message);
            _completedWeight += Weights[index];
            _onProgress?.Invoke(new UpdateProgress(index, _completedWeight, 1, "跳过"));
            return;
        }
        catch (UpdateAbortException)
        {
            _onStep?.Invoke(index, UpdateStepState.Skipped, "已中止");
            throw;
        }
        catch (UpdateStepException ex)
        {
            sw.Stop();
            Log(LauncherLogLevel.Error, ex.Code, "ERR", ex.Message);
            _onStep?.Invoke(index, UpdateStepState.Failed, $"{ex.Code} · {ex.ShortMessage}");
            throw;
        }
        catch (Exception ex)
        {
            sw.Stop();
            Log(LauncherLogLevel.Error, primaryCode, "ERR", ex.Message);
            _onStep?.Invoke(index, UpdateStepState.Failed, $"{primaryCode} · {ex.Message}");
            throw new UpdateStepException(primaryCode, ex.Message, inner: ex);
        }

        sw.Stop();
        _completedWeight += Weights[index];
        Log(LauncherLogLevel.Success, primaryCode, "OK", $"{StepNames[index]} 完成（{sw.Elapsed.TotalSeconds:0.0}s）");
        _onStep?.Invoke(index, UpdateStepState.Done, $"完成 · {sw.Elapsed.TotalSeconds:0.0}s");
        _onProgress?.Invoke(new UpdateProgress(index, _completedWeight, 1, "完成"));
    }

    void ReportStep(double fraction, string detail)
    {
        fraction = Math.Clamp(fraction, 0, 1);
        var overall = _completedWeight + Weights[_currentStep] * fraction;
        _onProgress?.Invoke(new UpdateProgress(_currentStep, overall, fraction, detail));
    }

    void Log(LauncherLogLevel level, string code, string prefix, string message)
    {
        var clean = Ansi.Replace((message ?? "").Replace("\r", " ").Replace("\n", " / "), "");
        var entry = new UpdateLogEntry(DateTime.Now, level, code, prefix, clean);

        try { _writer?.Write(entry.FileLine); } catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }
        _onLog?.Invoke(entry);
    }

    // ---------------------------------------------------------------- 0 下载

    Task StepDownloadAsync()
    {
        var zip = Path.Combine(_workRoot, "upstream.zip");
        Log(LauncherLogLevel.Normal, "UPD-1001", "..", "下载上游源码：" + DownloadUrl);

        return DownloadAndExtractAsync(zip);
    }

    async Task DownloadAndExtractAsync(string zip)
    {
        await DownloadFileAsync(DownloadUrl, zip, "UPD-1001", "下载上游源码", 0.9).ConfigureAwait(false);

        ReportStep(0.92, "解压中…");
        Log(LauncherLogLevel.Normal, "UPD-1001", "..", "解压 zip…");

        var src = Path.Combine(_workRoot, "src");
        try
        {
            if (Directory.Exists(src)) Directory.Delete(src, true);
            ZipFile.ExtractToDirectory(zip, src, overwriteFiles: true);
        }
        catch (Exception ex)
        {
            throw new UpdateStepException("UPD-1002", "解压失败：" + ex.Message);
        }

        _sourceRoot = FindSourceRoot(src)
            ?? throw new UpdateStepException("UPD-1002", @"解压后找不到 EpinelPS\EpinelPS.csproj，可能不是上游基线");

        Log(LauncherLogLevel.Success, "UPD-1001", "OK", "源码就绪：" + _sourceRoot);
        ReportStep(1, "解压完成");
    }

    static string? FindSourceRoot(string extracted)
    {
        string[] candidates;
        try { candidates = Directory.GetFiles(extracted, "EpinelPS.csproj", SearchOption.AllDirectories); }
        catch { return null; }

        foreach (var csproj in candidates)
        {
            var epDir = Path.GetDirectoryName(csproj);
            if (epDir is null || !string.Equals(Path.GetFileName(epDir), "EpinelPS", StringComparison.OrdinalIgnoreCase))
                continue;

            var root = Path.GetDirectoryName(epDir);
            if (root is null) continue;

            if (File.Exists(Path.Combine(root, "EpinelPS.sln")) ||
                Directory.Exists(Path.Combine(root, "ServerSelector")))
                return root;
        }

        return null;
    }

    // ---------------------------------------------------------------- 1 补丁

    Task StepPatchAsync()
    {
        var script = FindPatchScript()
            ?? throw new UpdateStepException("UPD-2002",
                @"找不到 补丁\apply-patches.ps1。发布目录里必须带着 补丁\ 文件夹。");

        Log(LauncherLogLevel.Normal, "UPD-2001", "..", "应用本地补丁：" + script);
        Log(LauncherLogLevel.Normal, "UPD-2001", "..", "源码根：" + _sourceRoot);

        var tail = new Queue<string>();
        var ps = PowerShellPath();
        var exit = RunProcessStreaming(ps, new[]
        {
            "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script,
            "-SourceRoot", _sourceRoot
        }, _sourceRoot, "UPD-2001", tail);

        if (exit != 0)
        {
            var text = string.Join("\n", tail);
            var m = Regex.Match(text, @"补丁\s+(\d+)\s+应用失败");
            if (m.Success)
                throw new UpdateStepException("UPD-2001", $"补丁 {m.Groups[1].Value} 应用失败（详见更新日志）");

            if (text.Contains("UPD-2000", StringComparison.OrdinalIgnoreCase))
                throw new UpdateStepException("UPD-2002", "源码目录不是上游基线，补丁脚本拒绝应用");

            var detail = string.Join(" / ", tail.TakeLast(8));
            throw new UpdateStepException("UPD-2002", $"补丁脚本退出码 {exit}：{detail}");
        }

        if (!File.Exists(Path.Combine(_sourceRoot, "EpinelPS", "Utils", "ForceReloginTracker.cs")))
            throw new UpdateStepException("UPD-2002", "补丁没有落盘：缺少 ForceReloginTracker.cs");

        // 不写死数字：补丁集从 08 长到 09，日志还在说「8 个」
        var applied = Directory.GetFiles(Path.GetDirectoryName(script)!, "*.patch").Length;
        Log(LauncherLogLevel.Success, "UPD-2001", "OK", $"{applied} 个本地补丁已按序应用");
        ReportStep(1, "补丁完成");
        return Task.CompletedTask;
    }

    static string? FindPatchScript()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 10 && dir is not null; i++, dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "补丁", "apply-patches.ps1");
            if (File.Exists(path)) return path;
        }
        return null;
    }

    static string PowerShellPath()
    {
        var sys = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var path = Path.Combine(sys, "System32", "WindowsPowerShell", "v1.0", "powershell.exe");
        return File.Exists(path) ? path : "powershell.exe";
    }

    // ---------------------------------------------------------------- 2 编译

    Task StepCompileAsync()
    {
        _publishDir = Path.Combine(_workRoot, "publish");
        if (Directory.Exists(_publishDir)) Directory.Delete(_publishDir, true);
        Directory.CreateDirectory(_publishDir);

        var project = Path.Combine(_sourceRoot, "EpinelPS", "EpinelPS.csproj");
        if (!File.Exists(project))
            throw new UpdateStepException("UPD-3002", "找不到工程文件：" + project);

        Log(LauncherLogLevel.Normal, "UPD-3001", "..", "dotnet publish：" + project);

        var tail = new Queue<string>();
        var exit = RunProcessStreaming("dotnet", new[]
        {
            "publish", project,
            "-c", "Release",
            "-r", "win-x64",
            "--self-contained", "true",
            "-o", _publishDir
        }, _sourceRoot, "UPD-3001", tail);

        var exe = Path.Combine(_publishDir, "EpinelPS.exe");

        if (exit != 0)
        {
            foreach (var line in tail.TakeLast(30))
                Log(LauncherLogLevel.Error, "UPD-3001", "ERR", line);

            throw new UpdateStepException("UPD-3001",
                $"dotnet publish 失败（exit {exit}），最后 30 行见更新日志", "编译失败");
        }

        if (!File.Exists(exe))
            throw new UpdateStepException("UPD-3002", @"dotnet publish 成功，但 publish\EpinelPS.exe 不存在");

        Log(LauncherLogLevel.Success, "UPD-3001", "OK",
            $"发布产物：{exe}（{new FileInfo(exe).Length / 1048576.0:0.0} MB）");
        ReportStep(1, "编译完成");
        return Task.CompletedTask;
    }

    // ---------------------------------------------------------------- 3 备份

    Task StepBackupAsync()
    {
        var serverDir = _cfg.ServerDir
            ?? throw new UpdateStepException("UPD-4001", "算不出 EpinelPS 目录");

        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var dir = Path.Combine(_cfg.ServerBackupDir!, stamp);
        Directory.CreateDirectory(dir);

        var copied = 0;

        void Copy(string name, bool critical)
        {
            var src = Path.Combine(serverDir, name);
            if (!File.Exists(src))
            {
                if (critical)
                    throw new UpdateStepException("UPD-4001", "备份缺少关键文件：" + src);
                Log(LauncherLogLevel.Warn, "UPD-4001", "WRN", "备份跳过（不存在）：" + name);
                return;
            }

            try
            {
                CopyFileShared(src, Path.Combine(dir, name));
                copied++;
                Log(LauncherLogLevel.Normal, "UPD-4001", "..", "备份 " + name);
            }
            catch (Exception ex)
            {
                if (critical)
                    throw new UpdateStepException("UPD-4001", $"备份 {name} 失败：{ex.Message}");

                Log(LauncherLogLevel.Warn, "UPD-4001", "WRN", $"备份 {name} 失败（可能被占用）：{ex.Message}");
            }
        }

        Copy("EpinelPS.exe", true);
        Copy("gameconfig.json", true);
        Copy("gameversion.json", true);
        Copy("db.json", false);
        Copy("epinelps.db", false);
        Copy("site.pfx", false);

        var adminSrc = Path.Combine(serverDir, "wwwroot", "admin");
        if (Directory.Exists(adminSrc))
        {
            RunRobocopy(adminSrc, Path.Combine(dir, "wwwroot", "admin"),
                "UPD-4001", "备份 wwwroot\\admin", mirror: false);
        }
        else
        {
            Log(LauncherLogLevel.Warn, "UPD-4001", "WRN", "备份跳过：没有 wwwroot\\admin");
        }

        _backupPath = dir;
        Log(LauncherLogLevel.Success, "UPD-4001", "OK", $"备份完成：{dir}（{copied} 个文件 + admin）");
        ReportStep(1, "备份完成");
        return Task.CompletedTask;
    }

    static void CopyFileShared(string src, string dst)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
        using var input = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var output = new FileStream(dst, FileMode.Create, FileAccess.Write, FileShare.None);
        input.CopyTo(output);
    }

    // ---------------------------------------------------------------- 4 部署

    async Task StepDeployAsync()
    {
        var serverDir = _cfg.ServerDir
            ?? throw new UpdateStepException("UPD-4002", "算不出 EpinelPS 目录");

        var exeSrc = Path.Combine(_publishDir, "EpinelPS.exe");
        var gcSrc = Path.Combine(_publishDir, "gameconfig.json");
        var gvSrc = Path.Combine(_publishDir, "gameversion.json");

        if (!File.Exists(exeSrc) || !File.Exists(gcSrc) || !File.Exists(gvSrc))
            throw new UpdateStepException("UPD-4002", "发布目录缺少 EpinelPS.exe / gameconfig.json / gameversion.json");

        if (_dryRun)
        {
            Log(LauncherLogLevel.Warn, "UPD-4002", "WRN", "演练模式：不停止服务端，不写 EpinelPS");
            Log(LauncherLogLevel.Normal, "UPD-4002", "..", $"将复制 {exeSrc} -> {Path.Combine(serverDir, "EpinelPS.exe")}");
            Log(LauncherLogLevel.Normal, "UPD-4002", "..", $"将复制 {gcSrc} -> {Path.Combine(serverDir, "gameconfig.json")}");
            Log(LauncherLogLevel.Normal, "UPD-4002", "..", $"将复制 {gvSrc} -> {Path.Combine(serverDir, "gameversion.json")}");
            Log(LauncherLogLevel.Normal, "UPD-4002", "..", @"将镜像 publish\wwwroot\admin -> EpinelPS\wwwroot\admin");

            var preview = Path.Combine(_workRoot, "gameversion-preview.json");
            File.Copy(gvSrc, preview, overwrite: true);
            var oldName = RewriteLauncherVersion(preview);
            if (!VerifyLauncherVersion(preview))
                throw new UpdateStepException("UPD-6002", $"演练预览：改写后 launcher 版本仍不是 {RequiredLauncherVersionName}");

            Log(LauncherLogLevel.Success, "UPD-6002", "OK",
                $"演练：launcher 版本 {oldName ?? "(无)"} → {RequiredLauncherVersionName}（预览已验证）");
            Log(LauncherLogLevel.Normal, "UPD-6001", "..", "演练：不启动服务端");
            ReportStep(1, "演练完成");
            return;
        }

        await StopServerForDeployAsync().ConfigureAwait(false);

        CopyFile(exeSrc, Path.Combine(serverDir, "EpinelPS.exe"), "UPD-4002");
        CopyFile(gcSrc, Path.Combine(serverDir, "gameconfig.json"), "UPD-4002");
        CopyFile(gvSrc, Path.Combine(serverDir, "gameversion.json"), "UPD-4002");

        var adminSrc = Path.Combine(_publishDir, "wwwroot", "admin");
        if (!Directory.Exists(adminSrc))
            adminSrc = Path.Combine(_sourceRoot, "EpinelPS", "wwwroot", "admin");

        RunRobocopy(adminSrc, Path.Combine(serverDir, "wwwroot", "admin"),
            "UPD-4002", "部署 wwwroot\\admin", mirror: true);

        // 硬约束：部署后必须把 launcher 版本改回要求值（兼容记录 935），否则启动器文件校验会拦死
        var deployedGv = Path.Combine(serverDir, "gameversion.json");
        var oldLauncher = RewriteLauncherVersion(deployedGv);
        Log(LauncherLogLevel.Success, "UPD-6002", "OK",
            $"launcher 版本 {oldLauncher ?? "(无)"} → {RequiredLauncherVersionName}");

        if (!VerifyLauncherVersion(deployedGv))
            throw new UpdateStepException("UPD-6002",
                $"部署后 gameversion.json 的 launcher_version_info.version_name 不是 {RequiredLauncherVersionName}");

        Log(LauncherLogLevel.Normal, "UPD-6001", "..", "重启服务端…");
        // 跟随「显示服务端窗口」开关：勾上时部署后的重启也以独立控制台跑，输出不接面板。
        var pid = ServerRunner.Start(_cfg, out _, capture: !_cfg.ServerShowConsole);
        Log(LauncherLogLevel.Normal, "UPD-6001", "..", $"服务端 PID {pid}，等待 {_cfg.ServerPort}…");

        if (!ServerRunner.WaitPort(_cfg.ServerPort, _cfg.ServerReadyTimeoutSec))
            throw new UpdateStepException("UPD-6001", $"{_cfg.ServerReadyTimeoutSec}s 内 {_cfg.ServerPort} 未监听");

        Log(LauncherLogLevel.Success, "UPD-6001", "OK", "服务端已重启，443 已监听");
        ReportStep(1, "部署完成");
    }

    async Task StopServerForDeployAsync()
    {
        if (ServerHost.Shared.OwnedRunning)
        {
            Log(LauncherLogLevel.Normal, "UPD-4002", "..", "停止工作台启动的服务端…");
            ServerHost.Shared.StopOwned();
        }
        else
        {
            var external = ServerHost.FindRunning(_cfg);
            if (external is not null)
            {
                Log(LauncherLogLevel.Warn, "UPD-4002", "WRN",
                    $"检测到外部启动的 EpinelPS（PID {external.Id}），需要手动关闭");

                var ok = _onExternalStopPrompt?.Invoke(
                    "检测到 EpinelPS 是外部启动的（不是工作台拉起的）。\r\n\r\n" +
                    "请手动关闭它（旧工作台窗口 / 启动私服.bat 的黑框），然后点「确定」继续更新。\r\n" +
                    "点「取消」会中止本次更新，不写任何文件。") ?? false;

                if (!ok)
                    throw new UpdateAbortException("外部服务端未停止，用户取消");
            }
        }

        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (DateTime.UtcNow < deadline)
        {
            if (ServerHost.FindRunning(_cfg) is null) break;
            await Task.Delay(500).ConfigureAwait(false);
        }

        if (ServerHost.FindRunning(_cfg) is not null)
            throw new UpdateStepException("UPD-4002", "服务端仍在运行，无法覆盖 EpinelPS.exe");
    }

    static void CopyFile(string src, string dst, string code)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            File.Copy(src, dst, overwrite: true);
        }
        catch (Exception ex)
        {
            throw new UpdateStepException(code, $"写入失败 {dst}：{ex.Message}");
        }
    }

    /// <summary>把 gameversion.json 的 launcher 版本改成 <see cref="RequiredLauncherVersionName"/>，返回改之前的 version_name。</summary>
    static string? RewriteLauncherVersion(string path)
    {
        try
        {
            var root = JsonNode.Parse(File.ReadAllText(path), null, JsonOptions)
                ?? throw new UpdateStepException("UPD-6002", "gameversion.json 解析为空");

            if (root["launcher_version_info"] is not JsonObject lv)
                throw new UpdateStepException("UPD-6002", "gameversion.json 里没有 launcher_version_info");

            var oldName = lv["version_name"]?.GetValue<string>();
            lv["version_name"] = RequiredLauncherVersionName;
            lv["version_id"] = RequiredLauncherVersionId;

            File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
                new UTF8Encoding(false));
            return oldName;
        }
        catch (UpdateStepException) { throw; }
        catch (Exception ex)
        {
            throw new UpdateStepException("UPD-6002", "改写 launcher 版本失败：" + ex.Message);
        }
    }

    static bool VerifyLauncherVersion(string path)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path), JsonOptions);
            if (!doc.RootElement.TryGetProperty("launcher_version_info", out var lv)) return false;
            if (!lv.TryGetProperty("version_name", out var v)) return false;
            return string.Equals(v.GetString(), RequiredLauncherVersionName, StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    // ---------------------------------------------------------------- 5 静态表

    Task StepPrewarmAsync()
    {
        var gc = Path.Combine(_publishDir, "gameconfig.json");
        if (!File.Exists(gc))
            throw new UpdateStepException("UPD-5001", "找不到新 gameconfig.json：" + gc);

        string url;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(gc), JsonOptions);
            if (!doc.RootElement.TryGetProperty("StaticDataMpk", out var mpk) ||
                !mpk.TryGetProperty("Url", out var u) ||
                string.IsNullOrWhiteSpace(u.GetString()))
                throw new UpdateStepException("UPD-5001", "新 gameconfig.json 里没有 StaticDataMpk.Url");

            url = u.GetString()!.Trim();
        }
        catch (UpdateStepException) { throw; }
        catch (Exception ex)
        {
            throw new UpdateStepException("UPD-5001", "解析 StaticDataMpk.Url 失败：" + ex.Message);
        }

        var dest = StaticDataCachePath(url);
        if (File.Exists(dest) && new FileInfo(dest).Length > 0)
        {
            Log(LauncherLogLevel.Success, "UPD-5001", "OK", $"静态表已存在，跳过：{dest}");
            ReportStep(1, "已缓存");
            return Task.CompletedTask;
        }

        if (_dryRun)
        {
            Log(LauncherLogLevel.Warn, "UPD-5001", "WRN", "演练模式：不下载静态表");
            Log(LauncherLogLevel.Normal, "UPD-5001", "..", $"将下载 {url} -> {dest}");
            ReportStep(1, "演练");
            return Task.CompletedTask;
        }

        return DownloadStaticAsync(url, dest);
    }

    async Task DownloadStaticAsync(string url, string dest)
    {
        Log(LauncherLogLevel.Normal, "UPD-5001", "..", "下载静态表：" + url);
        await DownloadFileAsync(url, dest, "UPD-5001", "静态表", 0.97).ConfigureAwait(false);

        if (!File.Exists(dest) || new FileInfo(dest).Length == 0)
            throw new UpdateStepException("UPD-5001", "静态表下载后文件不存在或为空：" + dest);

        Log(LauncherLogLevel.Success, "UPD-5001", "OK",
            $"静态表就绪：{dest}（{new FileInfo(dest).Length / 1048576.0:0.0} MB）");
        ReportStep(1, "静态表完成");
    }

    string StaticDataCachePath(string url)
    {
        var cacheRoot = Path.Combine(_cfg.ServerDir!, "cache");

        try
        {
            var uri = new Uri(url, UriKind.RelativeOrAbsolute);
            if (!uri.IsAbsoluteUri)
                uri = new Uri(new Uri("https://cloud.nikke-kr.com"), url);

            var rel = Uri.UnescapeDataString(uri.AbsolutePath).TrimStart('/').Replace('/', '\\');
            var full = Path.GetFullPath(Path.Combine(cacheRoot, rel));

            if (!full.StartsWith(Path.GetFullPath(cacheRoot) + "\\", StringComparison.OrdinalIgnoreCase))
                throw new UpdateStepException("UPD-5001", "StaticDataMpk.Url 解析出的路径跑出了 cache 目录");

            return full;
        }
        catch (UpdateStepException) { throw; }
        catch (Exception ex)
        {
            throw new UpdateStepException("UPD-5001", "StaticDataMpk.Url 不是合法地址：" + ex.Message);
        }
    }

    // ---------------------------------------------------------------- 6 同步客户端

    Task StepSyncClientAsync()
    {
        var officialRoot = ResolveOfficialRoot();
        if (officialRoot is null)
            throw new UpdateStepException("UPD-5002", "找不到官服客户端根目录");

        var officialVersionFile = Path.Combine(officialRoot, "sail_files", "sail_version.dat");
        var official = WorkbenchProbe.ReadClientVersion(officialVersionFile);

        if (official.Version is null)
            throw new UpdateSkippedException("官服客户端版本读不到，跳过同步");

        if (!UpdateChecker.VersionsEqual(official.Version, _info.UpstreamVersion))
            throw new UpdateSkippedException(
                $"官服客户端还没更新到 {_info.UpstreamVersion}（当前 {official.Version}），请先更新官服");

        var privateRoot = _cfg.ClientRoot;
        if (string.IsNullOrWhiteSpace(privateRoot))
            throw new UpdateStepException("UPD-5002", "找不到私服客户端根目录（NIKKEG）");

        var pairs = new (string Src, string Dst, string Label)[]
        {
            (Path.Combine(officialRoot, "NIKKE", "game"), Path.Combine(privateRoot, "NIKKE", "game"), @"game\"),
            (Path.Combine(officialRoot, "Launcher"), Path.Combine(privateRoot, "Launcher"), "Launcher\\"),
            (Path.Combine(officialRoot, "sail_files"), Path.Combine(privateRoot, "sail_files"), "sail_files\\")
        };

        if (_dryRun)
        {
            Log(LauncherLogLevel.Warn, "UPD-5002", "WRN", "演练模式：不镜像客户端资源");
            foreach (var p in pairs)
                Log(LauncherLogLevel.Normal, "UPD-5002", "..", $"将镜像 {p.Src} -> {p.Dst}");
            ReportStep(1, "演练");
            return Task.CompletedTask;
        }

        foreach (var p in pairs)
            RunRobocopy(p.Src, p.Dst, "UPD-5002", "同步 " + p.Label, mirror: true);

        Log(LauncherLogLevel.Success, "UPD-5002", "OK",
            $"客户端资源已同步（官服版本 {official.Version}，Unity 保留）");
        ReportStep(1, "同步完成");
        return Task.CompletedTask;
    }

    string? ResolveOfficialRoot()
    {
        var launcher = LauncherFinder.ResolveOfficial(_cfg);
        if (launcher is not null) return AppConfig.GameRootOf(launcher);
        return _cfg.OfficialRoot is null ? null : Path.Combine(_cfg.OfficialRoot, "NIKKE");
    }

    // ---------------------------------------------------------------- 外部进程

    int RunProcessStreaming(string exe, IEnumerable<string> args, string workDir, string code, Queue<string> tail)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            WorkingDirectory = workDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };

        void Handle(string? line)
        {
            if (line is null) return;

            lock (tail)
            {
                tail.Enqueue(line);
                while (tail.Count > 80) tail.Dequeue();
            }

            Log(LauncherLogLevel.Normal, code, "..", line);
        }

        process.OutputDataReceived += (_, e) => Handle(e.Data);
        process.ErrorDataReceived += (_, e) => Handle(e.Data);

        try
        {
            if (!process.Start())
                throw new UpdateStepException(code, "进程没有启动：" + exe);
        }
        catch (UpdateStepException) { throw; }
        catch (Exception ex)
        {
            throw new UpdateStepException(code, $"无法启动 {exe}：{ex.Message}", $"无法启动 {Path.GetFileName(exe)}");
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        process.WaitForExit();
        process.WaitForExit(2000); // 等异步输出把尾巴吐完

        return process.ExitCode;
    }

    int RunRobocopy(string src, string dst, string code, string label, bool mirror)
    {
        if (!Directory.Exists(src))
            throw new UpdateStepException(code, $"{label}：源目录不存在 {src}");

        try { Directory.CreateDirectory(dst); }
        catch (Exception ex) { throw new UpdateStepException(code, $"{label}：无法创建 {dst}：{ex.Message}"); }

        var psi = new ProcessStartInfo
        {
            FileName = "robocopy",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        psi.ArgumentList.Add(src);
        psi.ArgumentList.Add(dst);
        psi.ArgumentList.Add(mirror ? "/MIR" : "/E");
        foreach (var arg in new[] { "/NFL", "/NDL", "/NJH", "/NJS", "/NC", "/NS", "/NP" })
            psi.ArgumentList.Add(arg);

        int exit;
        string output;
        try
        {
            using var process = Process.Start(psi)
                ?? throw new UpdateStepException(code, $"{label}：robocopy 没有启动");

            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            process.WaitForExit();
            exit = process.ExitCode;
            output = (stdout + " " + stderr).Trim();
        }
        catch (UpdateStepException) { throw; }
        catch (Exception ex)
        {
            throw new UpdateStepException(code, $"{label}：robocopy 启动失败：{ex.Message}");
        }

        if (exit >= 8)
            throw new UpdateStepException(code,
                $"{label} 失败（robocopy {exit}）：{Shorten(output)}");

        Log(LauncherLogLevel.Normal, code, "..", $"{label}：{src} -> {dst}");
        return exit;
    }

    // ---------------------------------------------------------------- 下载

    async Task DownloadFileAsync(string url, string dest, string code, string label, double maxFraction)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        var tmp = dest + ".part";

        try
        {
            using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();

            var total = resp.Content.Headers.ContentLength;
            await using var input = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false);
            await using var output = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None);

            var buffer = new byte[81920];
            long received = 0;
            var lastReport = 0L;
            var lastLogAt = Environment.TickCount64;
            var lastLogPct = -1;

            int read;
            while ((read = await input.ReadAsync(buffer).ConfigureAwait(false)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read)).ConfigureAwait(false);
                received += read;

                var now = Environment.TickCount64;
                var frac = total is > 0 ? (double)received / total.Value : 0;
                if (now - lastReport >= 120)
                {
                    ReportStep(frac * maxFraction,
                        $"{label} {received / 1048576.0:0.0} MB" +
                        (total is > 0 ? $" / {total / 1048576.0:0.0} MB" : ""));
                    lastReport = now;
                }

                // 没有 Content-Length 时进度条只能停在当前步；至少每 10 秒报一次已下载量，
                // 否则用户会以为卡死了。
                if (now - lastLogAt >= 10000)
                {
                    Log(LauncherLogLevel.Normal, code, "..",
                        $"{label} 已下载 {received / 1048576.0:0.0} MB" +
                        (total is > 0 ? $" / {total / 1048576.0:0.0} MB" : ""));
                    lastLogAt = now;
                }

                if (total is > 0)
                {
                    var pct = (int)Math.Floor(frac * 100);
                    if (pct >= lastLogPct + 25)
                    {
                        Log(LauncherLogLevel.Normal, code, "..", $"{label} {pct}%（{received / 1048576.0:0.0} MB）");
                        lastLogPct = pct;
                    }
                }
            }

            output.Close();
            if (File.Exists(dest)) File.Delete(dest);
            File.Move(tmp, dest);

            Log(LauncherLogLevel.Success, code, "OK", $"{label} 完成：{new FileInfo(dest).Length / 1048576.0:0.0} MB");
            ReportStep(maxFraction, label + " 完成");
        }
        catch (Exception ex)
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception cleanup) { LogService.Current?.Warn("已忽略非关键异常：" + cleanup.Message); }
            throw new UpdateStepException(code, $"{label} 失败：{Describe(ex)}");
        }
    }

    static string Describe(Exception ex)
    {
        var sb = new StringBuilder(ex.Message);
        for (var inner = ex.InnerException; inner is not null; inner = inner.InnerException)
            sb.Append(" | ").Append(inner.Message);
        return sb.ToString();
    }

    // ---------------------------------------------------------------- 杂项

    void PrepareWorkDir()
    {
        if (string.IsNullOrWhiteSpace(_cfg.PrivateRoot))
            throw new UpdateStepException("UPD-1000", "私服根目录未设置");

        var version = Sanitize(_info.UpstreamVersion);
        _workRoot = Path.Combine(_cfg.PrivateRoot, "_update", version);

        if (Directory.Exists(_workRoot)) Directory.Delete(_workRoot, true);
        Directory.CreateDirectory(_workRoot);
    }

    static string Sanitize(string s)
    {
        var chars = s.Trim().Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_').ToArray();
        var result = new string(chars);
        return result.Length == 0 ? "unknown" : result;
    }

    void CleanupWorkDir()
    {
        try
        {
            if (Directory.Exists(_workRoot)) Directory.Delete(_workRoot, true);
            Log(LauncherLogLevel.Normal, "UPD-0000", "..", "工作目录已清理：" + _workRoot);
        }
        catch (Exception ex)
        {
            Log(LauncherLogLevel.Warn, "UPD-0000", "WRN", "工作目录清理失败（可手动删）：" + ex.Message);
        }
    }

    static string Shorten(string s)
    {
        s = s.Replace("\r", " ").Replace("\n", " ").Trim();
        return s.Length <= 240 ? s : s[..240] + "…";
    }
}