using System.Text;
using System.Text.Json;

namespace Laplacehub.Core;

public sealed record MetricEntry(DateTime Time, string Name, double Ms, bool Ok, string? Meta);

/// <summary>
/// 轻量运行指标（B15）：每次 LogScope 结束、每次 Job 结束、启动就绪，追加一行 JSONL。
/// 文件在 `%LOCALAPPDATA%\Laplacehub\metrics.jsonl`，超过 2MB 轮转一份。
/// 写入失败静默（指标不能反过来影响业务）。
/// </summary>
public static class MetricsStore
{
    static readonly JsonSerializerOptions Json = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    static long _revision;
    internal static long Revision => Interlocked.Read(ref _revision);
    static readonly object Gate = new();
    static string? _path;

    public static string Path
    {
        get
        {
            _path ??= System.IO.Path.Combine(ConfigStore.LocalDataDir, "metrics.jsonl");
            return _path;
        }
    }

    /// <summary>测试用：改写到临时文件。</summary>
    public static void UsePath(string path) => _path = path;

    public static void Record(string name, double ms, bool ok = true, string? meta = null)
    {
        try
        {
            var dir = System.IO.Path.GetDirectoryName(Path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            var line = JsonSerializer.Serialize(new
            {
                ts = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.fff"),
                name,
                ms = Math.Round(ms, 1),
                ok,
                meta
            }, Json);

            lock (Gate)
            {
                RotateIfNeeded();
                File.AppendAllText(Path, line + "\n", new UTF8Encoding(false));
                Interlocked.Increment(ref _revision);
            }
        }
        catch { /* ignore: 指标写入失败不影响业务 */ }
    }

    public static IReadOnlyList<MetricEntry> Recent(int max = 200)
    {
        try
        {
            if (!File.Exists(Path)) return Array.Empty<MetricEntry>();

            var lines = File.ReadLines(Path).TakeLast(Math.Max(1, max));
            var list = new List<MetricEntry>();
            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;
                    var ts = root.TryGetProperty("ts", out var t) && DateTime.TryParse(t.GetString(), out var dt)
                        ? dt : DateTime.MinValue;
                    list.Add(new MetricEntry(
                        ts,
                        root.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                        root.TryGetProperty("ms", out var m) ? m.GetDouble() : 0,
                        !root.TryGetProperty("ok", out var ok) || ok.GetBoolean(),
                        root.TryGetProperty("meta", out var meta) ? meta.GetString() : null));
                }
                catch { /* ignore: 单行损坏跳过 */ }
            }
            return list;
        }
        catch { return Array.Empty<MetricEntry>(); }
    }

    static void RotateIfNeeded()
    {
        if (!File.Exists(Path)) return;
        var fi = new FileInfo(Path);
        if (fi.Length < 2 * 1024 * 1024) return;

        var old = Path + ".1";
        try
        {
            if (File.Exists(old)) File.Delete(old);
            File.Move(Path, old);
        }
        catch { /* ignore: 轮转失败继续写原文件 */ }
    }
}
