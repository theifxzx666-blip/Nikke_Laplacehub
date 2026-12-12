using System.Text;

namespace Laplacehub.Core;

/// <summary>历史按天日志的清理结果。</summary>
public sealed record LegacyLogCleanup(int Moved, int Deleted, int Failed);

/// <summary>
/// 服务端控制台日志落盘。滚动保留，不再按天永久堆：
///   console.log      当前文件，超过上限后改名成 console.1.log
///   console.1.log    上一份，下一次滚动会被覆盖
/// 也就是最多两份、总量约 2 × ServerLogMaxMB。
///
/// 旧版按天生成的 console-YYYYMMDD*.log 由 <see cref="ArchiveLegacyLogs"/> 在启动时
/// 挪到 logs\_old，_old 里超过 30 天才物理删除。
/// </summary>
internal sealed class ServerLogWriter : IDisposable
{
    readonly string _activeName;
    readonly string _backupName;
    readonly string _dir;
    readonly long _maxBytes;
    readonly object _gate = new();

    FileStream? _stream;
    StreamWriter? _writer;
    bool _disposed;

    public string? CurrentFile { get; private set; }

    /// <summary>服务端控制台日志（console.log）。</summary>
    public ServerLogWriter(string dir, int maxMB) : this(dir, maxMB, "console") { }

    /// <summary>
    /// 通用滚动日志：baseName.log + baseName.1.log。
    /// 更新日志用 update-时间戳 作基名，走同一套上限/覆盖策略。
    /// </summary>
    public ServerLogWriter(string dir, int maxMB, string baseName)
    {
        _dir = dir;
        _activeName = baseName + ".log";
        _backupName = baseName + ".1.log";

        // 配置写 0 或负数时按默认 200 MB；上限给个 16 MB~4 GB 的护栏
        var mb = Math.Clamp(maxMB <= 0 ? 200 : maxMB, 16, 4096);
        _maxBytes = mb * 1024L * 1024L;
    }

    public void Write(string line)
    {
        lock (_gate)
        {
            if (_disposed) return;

            try { EnsureOpen(); }
            catch { return; }

            if (_stream is null || _writer is null) return;

            var bytes = Encoding.UTF8.GetByteCount(line) + 2;
            if (_stream.Length + bytes > _maxBytes)
            {
                Rotate();
                if (_writer is null) return;
            }

            try { _writer.WriteLine(line); }
            catch
            {
                // 盘满、文件被别的进程锁住 —— 日志写不进去不能反过来影响服务端
            }
        }
    }

    void EnsureOpen()
    {
        if (_writer is not null) return;

        Directory.CreateDirectory(_dir);

        var file = Path.Combine(_dir, _activeName);
        CurrentFile = file;
        _stream = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        _writer = new StreamWriter(_stream, new UTF8Encoding(false)) { AutoFlush = true };
    }

    /// <summary>
    /// 当前文件改名成 baseName.1.log（覆盖旧的那份），再新开 baseName.log。
    /// 改名失败就继续往当前文件追加 —— 宁可超一点，也不丢日志。
    /// </summary>
    void Rotate()
    {
        var file = Path.Combine(_dir, _activeName);
        Close();

        if (File.Exists(file))
        {
            try { File.Move(file, Path.Combine(_dir, _backupName), overwrite: true); }
            catch { /* 文件被占用：接着往原文件追加 */ }
        }

        try
        {
            _stream = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            _writer = new StreamWriter(_stream, new UTF8Encoding(false)) { AutoFlush = true };
        }
        catch
        {
            _stream = null;
            _writer = null;
        }
    }

    void Close()
    {
        try { _writer?.Flush(); } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
        try { _writer?.Dispose(); } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
        _writer = null;
        _stream = null;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            Close();
        }
    }

    /// <summary>
    /// 把旧版按天日志（console-YYYYMMDD*.log）移到 logs\_old，不物理删；
    /// 再把 _old 里超过 30 天的 .log 删掉。工作台启动时调一次。
    /// </summary>
    public static LegacyLogCleanup ArchiveLegacyLogs(string logDir)
    {
        if (string.IsNullOrWhiteSpace(logDir) || !Directory.Exists(logDir))
            return new LegacyLogCleanup(0, 0, 0);

        var oldDir = Path.Combine(logDir, "_old");
        var moved = 0;
        var failed = 0;

        foreach (var file in Directory.GetFiles(logDir, "console-*.log", SearchOption.TopDirectoryOnly))
        {
            try
            {
                Directory.CreateDirectory(oldDir);

                var name = Path.GetFileNameWithoutExtension(file);
                var dst = Path.Combine(oldDir, name + ".log");
                for (var i = 2; File.Exists(dst); i++)
                    dst = Path.Combine(oldDir, $"{name}-{i}.log");

                File.Move(file, dst);
                moved++;
            }
            catch
            {
                // 旧服务端可能还开着这个文件；留着下次再挪
                failed++;
            }
        }

        var deleted = 0;
        if (Directory.Exists(oldDir))
        {
            var cutoff = DateTime.Now.AddDays(-30);
            foreach (var file in Directory.GetFiles(oldDir, "*.log", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    if (File.GetLastWriteTime(file) >= cutoff) continue;
                    File.Delete(file);
                    deleted++;
                }
                catch
                {
                    failed++;
                }
            }
        }

        return new LegacyLogCleanup(moved, deleted, failed);
    }
}
