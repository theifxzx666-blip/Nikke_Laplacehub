using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using Laplacehub.Data;
using Laplacehub.Services;

namespace Laplacehub.Core;

/// <summary>
/// 诊断包：把「定位一次故障需要的东西」打成一个 zip —— 日志、脱敏配置、环境快照、版本清单、最近操作。
/// 用户只发这一个包，不再来回问「你的日志在哪 / 什么系统 / 装了哪个版本」。
/// </summary>
public static class DiagnosticsService
{
    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string DefaultPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        $"Laplacehub-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.zip");

    /// <summary>导出诊断包，返回 zip 路径。</summary>
    public static string Export(string? targetZip = null)
    {
        var logDir = ConfigStore.LogDir;
        Directory.CreateDirectory(logDir);
        var target = string.IsNullOrWhiteSpace(targetZip) ? DefaultPath() : targetZip;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);

        using var zip = ZipFile.Open(target, ZipArchiveMode.Create);

        // console*.log 是服务端的 stdout/stderr（工作台拉起的进程输出全在这里）。
        // EpinelPS 没有全局异常中间件，未处理异常的堆栈只会出现在这里 —— 以前从不进包。
        foreach (var pattern in new[] { "runtime-*.log", "app-*.jsonl", "update-*.log", "crash-*.json", "console*.log" })
        {
            var files = Directory.Exists(logDir)
                ? Directory.GetFiles(logDir, pattern).OrderByDescending(File.GetLastWriteTimeUtc).Take(4)
                : Array.Empty<string>();
            foreach (var file in files)
            {
                // 正在写的当前日志以前会因「别人占着」被整条跳过 —— 而那恰恰是最需要的那个。
                // 改成共享读 + 超限只取尾部。
                try { AddLogEntry(zip, file, "logs/" + Path.GetFileName(file), 8 * 1024 * 1024, 2 * 1024 * 1024); }
                catch (Exception ex) { LogService.Current?.Warn("收工作台日志失败（" + Path.GetFileName(file) + "）：" + ex.Message); }
            }
        }

        try
        {
            if (File.Exists(MetricsStore.Path))
                AddLogEntry(zip, MetricsStore.Path, "metrics.jsonl", 2 * 1024 * 1024, 512 * 1024);
        }
        catch (Exception ex) { LogService.Current?.Warn("收指标失败：" + ex.Message); }

        AddServerLogs(zip);
        AddArchiveSnapshot(zip);
        AddConnectivity(zip);
        AddJson(zip, "jobs.json", JobManager.History);
        AddJson(zip, "config.redacted.json", RedactedConfig());
        AddJson(zip, "env.json", EnvironmentSnapshot());
        AddJson(zip, "versions.json", Versions());
        AddJson(zip, "client-patch.json", ClientPatchSnapshot());
        AddJson(zip, "server-crypto.json", ServerCryptoSample());
        AddJson(zip, "ops.json", OpLog.Items);
        AddJson(zip, "README.txt", new
        {
            generatedAt = DateTime.Now,
            app = "Laplacehub",
            note = "配置中的密码/令牌已脱敏；日志最多保留每个通道最近 4 个文件。",
            hints = new[]
            {
                "client-patch.json 的 sodium.pubkeyHits=0 → 客户端用官方原版 libsodium，表现为「握手成功、登录后第一批加密包全 500」。",
                "client-patch.json 与 server-crypto.json 的 sodium.sha16 不一致 → 两边不是同一把钥匙，同上。",
                "版本问题看 versions.json；服务端退出原因看 server-logs/*.log；耗时看 metrics.jsonl。",
                "游戏里弹「无法连线到服务器」先看 connectivity.json 的 verdict：域名没指向本机 → hosts 没写进去；" +
                "解析都失败 → 该域名已被官方指向黑洞，必须靠 hosts 写死；指向本机但 TLS 失败 → 根证书或 443 没起来。",
                "cloudCdn.usable=false 是另一个独立的坑：那个域名必须指向真 CDN，指到本机就会让 pck 清单回 500，弹「系统错误」。",
                "本 build 的 EpinelPS 用自己的文件日志（EpinelPS.Utils.Logging），不会打 Kestrel 的 Request starting；" +
                "要看客户端打了哪些接口，搜 server-logs 里的「POST /v1/」与「Game is requesting」。",
                "客户端侧证据在 client-logs/Player.log（NameResolutionFailure / GetVersionAsync failed / [Patch] Plan completed 都在这里）；" +
                "client-resource.json 的 bytes=0 表示首次进入要下约 28 GB 资源，属正常。",
                "archive.json 的 archiveDb 不是服务端目录里的 db.json（看 mismatch）→ GM 改的是旧副本/备份，服务端只读自己目录的 db.json，游戏里不会生效。"
            }
        });

        return target;
    }

    /// <summary>
    /// 客户端 → 服务端这一层的快照：hosts 原文、每个私服域名的解析地址、443 的 TCP/TLS 实测、
    /// 443 上实际出示的证书，以及服务端请求日志的开关状态。
    ///
    /// 「能启动私服、进游戏提示无法连线」这一类，服务端日志里往往一条请求都没有 ——
    /// 光看日志分不清「客户端没发出去」还是「发出去了但没到本地」。这一份直接给答案。
    /// </summary>
    static void AddConnectivity(ZipArchive zip)
    {
        try
        {
            var cfg = ConfigStore.Load();
            var hosts = (cfg?.PrivateHosts ?? AppConfig.DefaultHosts()).ToList();
            var port = cfg?.ServerPort ?? 443;

            // cloud 单独加进来，并且标成「本来就该走真网」。
            // 只看 13 个 lobby 域名会得出「全绿」的结论，而客户端恰恰是在 cloud 上换的 500。
            var expectRemote = new[] { CloudCdn.Host };
            if (!hosts.Contains(CloudCdn.Host, StringComparer.OrdinalIgnoreCase))
                hosts.Add(CloudCdn.Host);

            var entry = zip.CreateEntry("hosts.txt", CompressionLevel.Optimal);
            using (var writer = new StreamWriter(entry.Open(), new System.Text.UTF8Encoding(false)))
                writer.Write(ConnectivityProbe.HostsText());

            var probes = ConnectivityProbe.Probe(hosts, port, expectRemote);

            List<string>? currentLines = null;
            try { currentLines = HostsManager.ReadLines(); }
            catch { /* ignore: hosts 读不到时 cloud 判据留空，不影响其它快照 */ }
            var cdnIp = CloudCdn.IpFromHostsLine(currentLines);

            AddJson(zip, "connectivity.json", new
            {
                port,
                verdict = ConnectivityProbe.Verdict(probes),
                hostsFile = ConnectivityProbe.HostsPath,
                cloudCdn = new
                {
                    host = CloudCdn.Host,
                    hostsIp = cdnIp,
                    usable = CloudCdn.IsUsable(cdnIp),
                    // 候选要收「实际测过的池子」，不是配置里那一行旧的 CloudCdnCandidates：
                    // 排查时最常见的误判是「明明是别的原因，却去改候选列表」。
                    candidates = HostCatalog.SeedsFor(CloudCdn.Host, cfg),
                    proxy = NetProxy.Describe(),
                    byProxy = !CloudCdn.IsUsable(cdnIp) && NetProxy.Current().Proxy is not null,
                    lastPick = HostPlanBuilder.LoadCache(720)?.For(CloudCdn.Host)?.Summary,
                    note = "必须是真 CDN 的公网 IP；指向 127.0.0.1 会让 pck 清单回 500，客户端弹「系统错误」。" +
                           "开着代理时本来就不该有这一行（钉了代理会失效），byProxy=true 属正常。"
                },
                serverRequestLog = ServerPreflight.RequestLogState(cfg?.ServerDir),
                hosts = probes.Select(p => new
                {
                    p.Host,
                    p.ExpectedRemote,
                    p.Addresses,
                    local = p.Local,
                    p.Tcp,
                    p.TcpMs,
                    tlsError = p.TlsError,
                    certSubject = p.CertSubject,
                    certIssuer = p.CertIssuer,
                    certExpires = p.CertExpires
                })
            });
        }
        catch (Exception ex) { LogService.Current?.Warn("收集连通性快照失败：" + ex.Message); }

        // 选优结果原样收进来：客户端的 manifest 里每个域名选了哪个 IP、为什么淘汰其它候选，
        // 只有这份文件能回答。没有它就只能猜「是不是 IP 选坏了」。
        try
        {
            var planPath = HostPlanBuilder.PlanCachePath;
            if (File.Exists(planPath))
            {
                var planEntry = zip.CreateEntry("host-plan.json", CompressionLevel.Optimal);
                using var dst = planEntry.Open();
                using var src = File.OpenRead(planPath);
                src.CopyTo(dst);
            }
        }
        catch (Exception ex) { LogService.Current?.Warn("收集选优结果失败：" + ex.Message); }

        AddClientResource(zip);
    }

    /// <summary>
    /// 客户端侧快照：Player.log（Unity 自己的日志，服务端日志里看不到的那一半）、
    /// 补丁库落盘进度、以及磁盘余量。
    ///
    /// 2026-12-13 那台机器的三层故障（DNS 缺失 → cloud 指错 → 首次下载 27.7 GB）
    /// 全在 Player.log 里有明确栈，而我们原来的诊断包只收服务端和工作台日志 ——
    /// 等于把最直接的证据留在用户机器上。这里补上，以后不必再让用户手动找文件。
    /// </summary>
    static void AddClientResource(ZipArchive zip)
    {
        try
        {
            var cfg = ConfigStore.Load();
            var state = cfg is null ? null : ClientResourceState.Probe(cfg);

            // Player.log 在 LocalLow 下，与客户端装在哪无关（跟着 Windows 用户走）。
            var low = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                @"AppData\LocalLow\com.proximabeta\NIKKE");

            foreach (var name in new[] { "Player.log", "Player-prev.log" })
            {
                var file = Path.Combine(low, name);
                if (!File.Exists(file)) continue;
                try { AddLogEntry(zip, file, "client-logs/" + name, 2 * 1024 * 1024, 512 * 1024); }
                catch (Exception ex) { LogService.Current?.Warn($"收 {name} 失败：" + ex.Message); }
            }

            ResourceRepair.Diagnosis? arena = null;
            try { arena = ResourceRepair.Read(state?.StorePath); }
            catch (IOException ex) { LogService.Current?.Warn("竞技场资源快照读取失败，其他诊断继续采集：" + ex.Message); }
            AddJson(zip, "client-resource.json", new
            {
                playerLogDir = Directory.Exists(low) ? low : null,
                playerLogFound = Directory.Exists(low) && Directory.GetFiles(low, "Player*.log").Length > 0,
                patchStore = state?.StorePath,
                arena,
                found = state?.Found ?? false,
                bytes = state?.Bytes ?? 0,
                files = state?.Files ?? 0,
                freeBytes = state?.FreeBytes ?? 0,
                firstRunBytes = ClientResourceState.FirstRunBytes,
                verdict = state?.Verdict,
                note = "bytes=0 且 found=true → 首次进入要下约 28 GB 资源，进度页停留 1~2 小时属正常"
            });
        }
        catch (Exception ex) { LogService.Current?.Warn("收集客户端侧快照失败：" + ex.Message); }
    }

    /// <summary>存档定位快照：GM 改档「写了不生效」时，先看 archiveDb 是不是服务端真正在读的那份。</summary>
    static void AddArchiveSnapshot(ZipArchive zip)
    {
        try
        {
            var cfg = ConfigStore.Load() ?? new AppConfig();
            var configured = cfg.DbPath;
            var running = DbLocator.FromRunningServer();
            var archive = AppServices.Archive?.DbPath;
            AddJson(zip, "archive.json", new
            {
                serverDir = cfg.ServerDir,
                configuredDb = configured,
                configuredDbExists = configured is not null && File.Exists(configured),
                runningServerDb = running,
                dbPathOverride = cfg.DbPathOverride,
                archiveDb = archive,
                mismatch = !string.IsNullOrWhiteSpace(archive) && !string.IsNullOrWhiteSpace(configured)
                           && !ArchiveDbResolver.SamePath(archive, configured),
                note = "EpinelPS 只读写自身目录的 db.json；archiveDb 与 configuredDb/runningServerDb 不一致时，GM 改档不会进游戏。"
            });
        }
        catch (Exception ex) { LogService.Current?.Warn("收集存档快照失败：" + ex.Message); }
    }

    /// <summary>把 EpinelPS 自己的日志与关键配置一起打进诊断包（默认只收 workbench 日志，排障时常缺服务端侧）。</summary>
    static void AddServerLogs(ZipArchive zip)
    {
        try
        {
            var cfg = ConfigStore.Load();
            var serverDir = cfg?.ServerDir;
            if (string.IsNullOrWhiteSpace(serverDir) || !Directory.Exists(serverDir)) return;

            var logDir = Path.Combine(serverDir, "logs");
            if (Directory.Exists(logDir))
            {
                foreach (var file in Directory.GetFiles(logDir, "*.log")
                             .OrderByDescending(File.GetLastWriteTimeUtc).Take(6))
                {
                    try { AddLogEntry(zip, file, "server-logs/" + Path.GetFileName(file), 8 * 1024 * 1024, 2 * 1024 * 1024); }
                    catch (Exception ex) { LogService.Current?.Warn("收服务端日志失败（" + Path.GetFileName(file) + "）：" + ex.Message); }
                }
            }

            foreach (var name in new[] { "gameconfig.json", "gameversion.json" })
            {
                var file = Path.Combine(serverDir, name);
                if (File.Exists(file)) zip.CreateEntryFromFile(file, "server/" + name, CompressionLevel.Optimal);
            }

            var gameCommon = Path.Combine(serverDir, "gamecommon.json");
            if (File.Exists(gameCommon))
            {
                var text = File.ReadAllText(gameCommon);
                text = System.Text.RegularExpressions.Regex.Replace(text,
                    "\"SmallNumber\"\\s*:\\s*\"[^\"]*\"", "\"SmallNumber\":\"<redacted>\"");
                var entry = zip.CreateEntry("server/gamecommon.redacted.json", CompressionLevel.Optimal);
                using var writer = new StreamWriter(entry.Open(), System.Text.Encoding.UTF8);
                writer.Write(text);
            }
        }
        catch (Exception ex) { LogService.Current?.Warn("收集服务端日志失败：" + ex.Message); }
    }

    /// <summary>
    /// 把日志文件塞进 zip：共享读（写进程开着也能读），超过上限只保留尾部且不切坏首行。
    /// 以前用 <see cref="ZipFileExtensions.CreateEntryFromFile"/>，文件被占用就整条丢掉 ——
    /// 「日志里什么都没有」有一半是这么来的。
    /// </summary>
    internal static void AddLogEntry(ZipArchive zip, string file, string entryName, long fullLimit, long tailBytes)
    {
        var info = new FileInfo(file);
        using var src = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var dst = entry.Open();

        // 只读取打开时的快照，避免追写高频日志。截尾时剔除首个残行。
        long count = Math.Min(src.Length, info.Length);
        bool tail = count > fullLimit;
        if (tail) src.Seek(Math.Max(0, count - tailBytes), SeekOrigin.Begin);
        var bytes = new byte[checked((int)(count - src.Position))];
        int n = src.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        int start = 0;
        using var writer = new StreamWriter(dst, new System.Text.UTF8Encoding(false), leaveOpen: true);
        if (tail)
        {
            writer.WriteLine($"[日志超过上限，仅收集末尾 {tailBytes / 1048576} MiB 的完整行]");
            int nl = Array.IndexOf(bytes, (byte)'\n', 0, n);
            if (nl < 0) return;
            start = nl + 1;
        }
        var text = System.Text.Encoding.UTF8.GetString(bytes, start, n - start);
        writer.Write(Redact(CleanLog(text)));
    }
    static void AddJson(ZipArchive zip, string name, object value)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream);
        writer.Write(JsonSerializer.Serialize(value, Json));
    }

    static object RedactedConfig()
    {
        var cfg = ConfigStore.Load() ?? new AppConfig();
        var clone = cfg.Clone();
        clone.GmPassword = string.IsNullOrWhiteSpace(clone.GmPassword) ? "" : "<redacted>";
        clone.GmUser = string.IsNullOrWhiteSpace(clone.GmUser) ? "" : "<user>";
        var json = Redact(JsonSerializer.Serialize(clone, Json));
        return JsonSerializer.Deserialize<JsonElement>(json);
    }

    /// <summary>把用户名/家目录从文本里抹掉（贴日志、发诊断包都不该带个人信息）。</summary>
    // 对工作台管理的日志，在落盘、展示和导出前统一遮盖常见凭据。
    static readonly System.Text.RegularExpressions.Regex Secrets = new(
        """(?i)\b(["']?(?:authorization|cookie|set-cookie|password|passwd|access_token|refresh_token|token|api[_-]?key|secret)["']?\s*[:=]\s*)(?:(?:bearer|basic)\s+)?(?:"[^"\r\n]*"|'[^'\r\n]*'|[^\s&,;]+)""",
        System.Text.RegularExpressions.RegexOptions.NonBacktracking);

    static readonly System.Text.RegularExpressions.Regex CookieHeader = new(
        @"(?i)\b((?:set-)?cookie\s*:\s*)[^\r\n]*", System.Text.RegularExpressions.RegexOptions.NonBacktracking);

    public static string CleanLog(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        return Secrets.Replace(CookieHeader.Replace(text, "$1***"), match =>
            match.Groups[1].Value + (match.Groups[1].Value.Contains('"') ? "\"***\"" : "***"));
    }

    public static string Redact(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return text;

        var user = Environment.UserName;
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile))
            text = text.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(user))
            text = text.Replace("\\Users\\" + user, "\\Users\\%USER%", StringComparison.OrdinalIgnoreCase)
                       .Replace("/Users/" + user, "/Users/%USER%", StringComparison.OrdinalIgnoreCase);
        return text;
    }

    static object EnvironmentSnapshot()
    {
        var cfg = ConfigStore.Load();
        var port = cfg is null ? null : NetInfo.ListenerOwner(cfg.ServerPort);
        return new
        {
            os = Environment.OSVersion.ToString(),
            description = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
            arch = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString(),
            processArch = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
            dotnet = Environment.Version.ToString(),
            elevated = Elevation.IsElevated(),
            culture = System.Globalization.CultureInfo.CurrentCulture.Name,
            pid = Environment.ProcessId,
            startTime = Process.GetCurrentProcess().StartTime,
            workingSetMB = Math.Round(Process.GetCurrentProcess().WorkingSet64 / 1048576.0, 1),
            logDir = ConfigStore.LogDir,
            root = cfg?.Root,
            clientRoot = cfg?.ClientRoot,
            serverDir = cfg?.ServerDir,
            officialRoot = cfg?.OfficialRoot,
            port = cfg?.ServerPort,
            portOwner = port is null ? null : $"{port.Value.Name} (PID {port.Value.Pid})"
        };
    }

    static object Versions()
    {
        var cfg = ConfigStore.Load();
        var pkg = SelfUpdateChecker.LoadLocalManifest();
        var client = cfg is null ? null : VersionService.ReadClient(cfg);
        var server = cfg is null ? null : VersionService.ReadServer(cfg);
        return new
        {
            app = SelfUpdateChecker.CurrentVersion,
            appFile = SelfUpdateChecker.VersionFromExe(Environment.ProcessPath ?? ""),
            packageManifest = pkg?.Version,
            client = client is null ? null : new { client.Version, client.Source, client.File, client.Error },
            server = server is null ? null : new { server.Version, server.Source, server.GameVersion, server.ExeVersion, server.Error }
        };
    }

    /// <summary>
    /// 客户端补丁对账快照。2026-12-12 的「登录后加密包全 500」之所以要三个多小时才定位，
    /// 直接原因是诊断包里只有客户端版本号，没有 sodium.dll 的身份 —— 两边是不是同一把钥匙，
    /// 当时只能人肉把 dll 拷出来比对。这里把判据字段一次全落盘。
    /// </summary>
    static object ClientPatchSnapshot()
    {
        try
        {
            var cfg = ConfigStore.Load();
            if (cfg is null) return new { configured = false, note = "还没有配置文件" };

            var root = ClientManager.Root(cfg);
            if (string.IsNullOrWhiteSpace(root)) return new { configured = false, note = "客户端路径未设置" };

            var fp = ClientPatcher.Probe(ClientPatcher.SodiumPath(cfg));
            var launcher = Path.Combine(root, "Launcher", "nikke_launcher.exe");
            var caData = Path.Combine(root, @"NIKKE\game\nikke_Data\Plugins\x86_64\intl_cacert.pem");
            var caSvc = Path.Combine(root, @"Launcher\intl_service\intl_cacert.pem");
            var serverCa = ServerMyCaPath(cfg);

            string? launcherVersion = null;
            try { if (File.Exists(launcher)) launcherVersion = FileVersionInfo.GetVersionInfo(launcher).FileVersion; }
            catch (Exception ex) { launcherVersion = "读取失败：" + ex.Message; }

            return new
            {
                configured = true,
                clientRoot = root,
                expectedPubKeyBase64 = ClientPatcher.ServerPublicKeyBase64,
                sodium = new
                {
                    path = fp.Path,
                    exists = fp.Exists,
                    size = fp.Size,
                    sha16 = fp.Sha16,
                    pubkeyHits = fp.PubKeyHits,
                    verdict = fp.Verdict,
                    note = fp.PubKeyHits > 0
                        ? "与服务端配对"
                        : "不配对：握手会成功，登录后第一批 gzip,enc 请求全部 MAC 失败（客户端弹系统错误）"
                },
                launcher = new { path = launcher, exists = File.Exists(launcher), fileVersion = launcherVersion, expected = ClientGuard.PinnedLauncherVersion(cfg) },
                ca = new
                {
                    nikkeData = CaState(caData, serverCa),
                    launcherService = CaState(caSvc, serverCa)
                }
            };
        }
        catch (Exception ex)
        {
            return new { configured = true, error = ex.Message };
        }
    }

    /// <summary>客户端拿服务端那份 sodium.dll 做对照：两边 sha16 不一致就是钥匙不对。</summary>
    static object ServerCryptoSample()
    {
        try
        {
            var cfg = ConfigStore.Load();
            var dir = cfg?.ServerDir;
            if (string.IsNullOrWhiteSpace(dir))
                dir = string.IsNullOrWhiteSpace(cfg?.ServerExePath) ? null : Path.GetDirectoryName(cfg!.ServerExePath);

            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                return new { configured = false, note = "服务端路径未设置或不存在" };

            var fp = ClientPatcher.Probe(Path.Combine(dir, "sodium.dll"));
            return new
            {
                configured = true,
                serverDir = dir,
                expectedPubKeyBase64 = ClientPatcher.ServerPublicKeyBase64,
                sodium = new { path = fp.Path, exists = fp.Exists, size = fp.Size, sha16 = fp.Sha16, pubkeyHits = fp.PubKeyHits, verdict = fp.Verdict },
                note = "把这里的 sha16 与 client-patch.json 的 sodium.sha16 对齐：不一致就是客户端 dll 被换回官方原版了。"
            };
        }
        catch (Exception ex)
        {
            return new { configured = true, error = ex.Message };
        }
    }

    static string? ServerMyCaPath(AppConfig cfg)
    {
        var dir = cfg.ServerDir;
        if (string.IsNullOrWhiteSpace(dir) && !string.IsNullOrWhiteSpace(cfg.ServerExePath))
            dir = Path.GetDirectoryName(cfg.ServerExePath);
        if (string.IsNullOrWhiteSpace(dir)) return null;
        var p = Path.Combine(dir, "myCA.pem");
        return File.Exists(p) ? p : null;
    }

    /// <summary>客户端 pem 里有没有私服 CA。没有服务端 myCA.pem 可比时退化成「文件在不在 + 证书条数」。</summary>
    static object CaState(string pemPath, string? referenceCa)
    {
        bool exists = File.Exists(pemPath);
        if (!exists) return new { path = pemPath, exists, applied = false, note = "文件不存在" };

        try
        {
            var text = File.ReadAllText(pemPath);
            if (referenceCa is not null)
            {
                var want = File.ReadAllText(referenceCa).Trim();
                bool applied = want.Length > 0 && text.Contains(want, StringComparison.Ordinal);
                return new { path = pemPath, exists, applied, note = applied ? "含私服 CA" : "不含私服 CA" };
            }
            int certs = System.Text.RegularExpressions.Regex.Matches(text, "BEGIN CERTIFICATE").Count;
            return new { path = pemPath, exists, applied = (bool?)null, certificates = certs, note = "服务端 myCA.pem 缺失，无法判定是否含私服 CA" };
        }
        catch (Exception ex)
        {
            return new { path = pemPath, exists, applied = (bool?)null, note = "读取失败：" + ex.Message };
        }
    }

    /// <summary>崩溃兜底：写 logs\crash-&lt;ts&gt;.json（异常 + 环境 + 最近 100 条日志）。</summary>
    public static void WriteCrash(string source, Exception? ex)
    {
        try
        {
            var dir = ConfigStore.LogDir;
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, $"crash-{DateTime.Now:yyyyMMdd-HHmmss}-{source}.json");

            List<LogEntry> recent = [];
            try
            {
                var app = Application.Current;
                if (app is not null && !app.Dispatcher.HasShutdownStarted)
                {
                    app.Dispatcher.Invoke(() =>
                    {
                        if (LogService.Current is { } log)
                            recent = log.Entries.TakeLast(100).ToList();
                    });
                }
            }
            catch { /* ignore: 崩溃瞬间拿不到 UI 线程/内存日志，环境快照仍会写 */ }

            var payload = new
            {
                source,
                at = DateTime.Now,
                exception = ex?.ToString(),
                environment = EnvironmentSnapshot(),
                recent = recent.Select(e => LogService.FormatLine(e)).ToArray()
            };

            File.WriteAllText(file, Redact(JsonSerializer.Serialize(payload, Json)));
        }
        catch
        {
            // 崩溃日志写不出来时不能再抛
        }
    }
}
