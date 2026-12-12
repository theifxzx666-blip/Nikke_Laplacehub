using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using System.Windows;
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

        foreach (var pattern in new[] { "runtime-*.log", "app-*.jsonl", "update-*.log", "crash-*.json" })
        {
            var files = Directory.Exists(logDir)
                ? Directory.GetFiles(logDir, pattern).OrderByDescending(File.GetLastWriteTimeUtc).Take(4)
                : Array.Empty<string>();
            foreach (var file in files)
            {
                try { zip.CreateEntryFromFile(file, "logs/" + Path.GetFileName(file), CompressionLevel.Optimal); }
                catch { /* ignore: 正被写入的文件跳过，不阻断导出 */ }
            }
        }

        try
        {
            if (File.Exists(MetricsStore.Path))
                zip.CreateEntryFromFile(MetricsStore.Path, "metrics.jsonl", CompressionLevel.Optimal);
        }
        catch { /* ignore: 指标文件被占用时跳过 */ }

        AddServerLogs(zip);
        AddJson(zip, "jobs.json", JobManager.History);
        AddJson(zip, "config.redacted.json", RedactedConfig());
        AddJson(zip, "env.json", EnvironmentSnapshot());
        AddJson(zip, "versions.json", Versions());
        AddJson(zip, "ops.json", OpLog.Items);
        AddJson(zip, "README.txt", new
        {
            generatedAt = DateTime.Now,
            app = "Laplacehub",
            note = "配置中的密码/令牌已脱敏；日志最多保留每个通道最近 4 个文件。"
        });

        return target;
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
                    try
                    {
                        var name = Path.GetFileName(file);
                        if (new FileInfo(file).Length <= 8 * 1024 * 1024)
                            zip.CreateEntryFromFile(file, "server-logs/" + name, CompressionLevel.Optimal);
                        else
                            AddTail(zip, file, "server-logs/" + name + ".tail.log", 2 * 1024 * 1024);
                    }
                    catch { /* ignore: 正在写入的日志跳过 */ }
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

    static void AddTail(ZipArchive zip, string file, string entryName, int maxBytes)
    {
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        fs.Seek(Math.Max(0, fs.Length - maxBytes), SeekOrigin.Begin);
        using var reader = new StreamReader(fs);
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), System.Text.Encoding.UTF8);
        writer.Write(reader.ReadToEnd());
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
