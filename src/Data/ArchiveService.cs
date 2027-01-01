using System.IO.Compression;
using Laplacehub.Services;

namespace Laplacehub.Data;

public sealed record BackupInfo(string Path, string FileName, DateTime CreatedAt, long SizeBytes, string Note)
{
    public string SizeText => SizeBytes >= 1024 * 1024
        ? $"{SizeBytes / 1024.0 / 1024.0:0.0} MB"
        : $"{SizeBytes / 1024.0:0} KB";

    public string TimeText => CreatedAt.ToString("yyyy-MM-dd HH:mm:ss");
}

/// <summary>
/// 存档备份与还原。
///
/// 备份内容：服务端目录下的 <c>db.json</c> 与 <c>epinelps.db</c>（存在才打包）。
/// 备份位置：<c>&lt;服务端目录&gt;\_gm-archives</c> —— 与存档同盘，换机器时直接拷走整目录即可。
/// 删除一律进 <c>_trash</c>，不做物理删除。
/// </summary>
public sealed class ArchiveService
{
    private const int KeepBackups = 20;
    private const string ArchiveDirName = "_gm-archives";
    private const string TrashDirName = "_trash";

    private readonly LogService _log;
    private string? _serverDir;

    public ArchiveService(LogService log) => _log = log;

    /// <summary>当前 db.json 的完整路径（未定位到时为 null）。</summary>
    public string? DbPath { get; private set; }

    /// <summary>服务端目录（db.json 所在目录）。</summary>
    public string? ServerDir => _serverDir;

    public string? ArchiveDir => _serverDir is null ? null : Path.Combine(_serverDir, ArchiveDirName);

    /// <summary>定位成功后触发，供已经打开的页面刷新（可能在非 UI 线程）。</summary>
    public event Action? Located;

    /// <summary>定位服务端目录。传入的 hint 可以是 db.json 或它所在目录。</summary>
    public bool Locate(string? hint, int maxDepth = 2, bool scanDrives = true)
    {
        var found = DbLocator.Probe(hint, m => _log.Info(m), maxDepth, scanDrives);
        if (found is null)
        {
            // 启动时先做一次「不扫盘」的快速探测，命中不了紧接着就后台深扫。
            // 那里报「存档功能不可用」是假警报：12-13 新机日志里它出现在真正扫到
            // D:\Codex\Nikke\EpinesIPS\db.json 之前，看着像存档坏了。只有扫过盘还没找到才算失败。
            if (scanDrives) _log.Warn("未找到 db.json，存档功能不可用");
            else _log.Info("快速探测未命中存档，转入后台扫描");
            return false;
        }

        lock (_gate)
        {
            if (hint is null && DbPath is not null) return true;
            DbPath = found;
            _serverDir = Path.GetDirectoryName(found);
        }
        _log.Info("存档位置：" + found);
        Located?.Invoke();
        return true;
    }

    public IReadOnlyList<BackupInfo> List()
    {
        var dir = ArchiveDir;
        if (dir is null || !Directory.Exists(dir)) return [];

        return Directory.GetFiles(dir, "*.zip")
            .Select(p =>
            {
                var fi = new FileInfo(p);
                return new BackupInfo(p, fi.Name, fi.CreationTime, fi.Length, ParseNote(fi.Name));
            })
            .OrderByDescending(b => b.CreatedAt)
            .ToList();
    }

    private static string ParseNote(string fileName)
    {
        // backup-yyyyMMdd-HHmmss[_note].zip
        string core = Path.GetFileNameWithoutExtension(fileName);
        int idx = core.IndexOf('_');
        return idx >= 0 && idx + 1 < core.Length ? core[(idx + 1)..] : "";
    }

    /// <summary>创建一次备份，返回生成的 zip 路径。</summary>
    private readonly object _gate = new();
    public string Create(string note = "")
    {
        lock (_gate) return CreateCore(note, true);
    }

    private static void Validate(ZipArchive zip)
    {
        if (zip.Entries.Count is < 1 or > 2 ||
            zip.Entries.Any(e => e.FullName is not ("db.json" or "epinelps.db") || e.Length <= 0) ||
            zip.Entries.Select(e => e.FullName).Distinct().Count() != zip.Entries.Count ||
            zip.GetEntry("db.json") is not { } entry)
            throw new InvalidDataException("备份应包含 db.json 和可选的 epinelps.db，不允许其他文件或重复项。");
        using var stream = entry.Open();
        using var db = System.Text.Json.JsonDocument.Parse(stream);
        if (!db.RootElement.TryGetProperty("Users", out var users) || users.ValueKind != System.Text.Json.JsonValueKind.Array)
            throw new InvalidDataException("存档缺少 Users 列表。");
        if (zip.GetEntry("epinelps.db") is { } sql)
        {
            using var sqlite = sql.Open();
            Span<byte> header = stackalloc byte[16];
            sqlite.ReadExactly(header);
            if (!header.SequenceEqual("SQLite format 3\0"u8))
                throw new InvalidDataException("备份中的数据库文件格式错误。");
        }
    }

    private string CreateCore(string note, bool trim)
    {
        if (_serverDir is null || DbPath is null)
            throw new InvalidOperationException("尚未定位到服务端目录");

        var dir = ArchiveDir!;
        Directory.CreateDirectory(dir);

        string safeNote = Sanitize(note);
        string name = $"backup-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid().ToString("N")[..6]}{(safeNote.Length > 0 ? "_" + safeNote : "")}.zip";
        string target = Path.Combine(dir, name);

        var files = new List<string>();
        if (File.Exists(DbPath)) files.Add(DbPath);

        string sqlite = Path.Combine(_serverDir, "epinelps.db");
        if (File.Exists(sqlite)) files.Add(sqlite);

        if (!files.Contains(DbPath))
            throw new InvalidOperationException("没有可备份的存档文件");

        // db.json 可能正被服务端写入，重试几次
        Retry(() =>
        {
            var temp = Path.Combine(Directory.CreateDirectory(Path.Combine(dir, TrashDirName)).FullName,
                Guid.NewGuid().ToString("N") + ".partial");
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
                foreach (var f in files)
                    zip.CreateEntryFromFile(f, Path.GetFileName(f), CompressionLevel.Fastest);
            using (var zip = ZipFile.OpenRead(temp)) Validate(zip);
            File.Move(temp, target);
        });

        _log.Success($"已备份：{name}（{files.Count} 个文件）");
        if (trim) Trim();

        return target;
    }

    /// <summary>还原指定备份。会先自动备份当前状态。</summary>
    public void Restore(BackupInfo backup)
    {
        lock (_gate) RestoreCore(backup);
    }

    private void RestoreCore(BackupInfo backup)
    {
        if (_serverDir is null || DbPath is null)
            throw new InvalidOperationException("尚未定位到服务端目录");

        if (!File.Exists(backup.Path))
            throw new FileNotFoundException("备份文件不存在", backup.Path);

        var dir = _serverDir;
        if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(backup.Path)), Path.GetFullPath(ArchiveDir!), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("存档目录已变化，请重新选择备份。");
        var stage = Directory.CreateDirectory(Path.Combine(ArchiveDir!, TrashDirName, Guid.NewGuid().ToString("N"))).FullName;
        using (var zip = ZipFile.OpenRead(backup.Path))
        {
            Validate(zip);
            foreach (var entry in zip.Entries)
                entry.ExtractToFile(Path.Combine(stage, entry.Name));
        }

        CreateCore("还原前自动备份", false);
        var replaced = new Stack<(string File, string? Old)>();
        try
        {
            foreach (var name in new[] { "epinelps.db", "db.json" })
            {
                var input = Path.Combine(stage, name);
                if (!File.Exists(input)) continue;
                var dest = Path.Combine(dir, name);
                string? old = null;
                if (File.Exists(dest))
                {
                    old = input + ".original";
                    File.Replace(input, dest, old);
                }
                else File.Move(input, dest);
                replaced.Push((dest, old));
            }
        }
        catch
        {
            while (replaced.TryPop(out var file))
            {
                if (file.Old is null) File.Move(file.File, Path.Combine(stage, Path.GetFileName(file.File)));
                else File.Replace(file.Old, file.File, file.Old + ".failed");
            }
            throw;
        }
        Trim();
        _log.Success($"已还原：{backup.FileName}，下次启动服务端生效。");
    }

    /// <summary>删除备份 —— 移到 _trash，不物理删除。</summary>
    public void Delete(BackupInfo backup)
    {
        var dir = ArchiveDir;
        if (dir is null) return;

        string trash = Path.Combine(dir, TrashDirName);
        Directory.CreateDirectory(trash);

        string dest = Path.Combine(trash, backup.FileName);
        if (File.Exists(dest)) dest = Path.Combine(trash, $"{Path.GetFileNameWithoutExtension(backup.FileName)}-{DateTime.Now:HHmmss}.zip");

        File.Move(backup.Path, dest);
        _log.Info($"已移入回收站：{backup.FileName}");
    }

    /// <summary>超出保留份数时，最旧的移入回收站。</summary>
    private void Trim()
    {
        var all = List();
        if (all.Count <= KeepBackups) return;

        foreach (var old in all.Skip(KeepBackups))
        {
            try { Delete(old); }
            catch (Exception ex) { _log.Warn($"清理旧备份失败：{ex.Message}"); }
        }
    }

    private static void Retry(Action action, int attempts = 3)
    {
        for (int i = 0; ; i++)
        {
            try { action(); return; }
            catch (IOException) when (i < attempts - 1) { Thread.Sleep(200); }
        }
    }

    private static string Sanitize(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var bad = Path.GetInvalidFileNameChars();
        var chars = s.Trim().Where(c => !bad.Contains(c) && c != '_').Take(24).ToArray();
        return new string(chars);
    }

    /// <summary>打开存档目录（资源管理器）。</summary>
    public void OpenServerDir()
    {
        if (_serverDir is null) return;
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = _serverDir,
            UseShellExecute = true
        });
    }

    public void OpenArchiveDir()
    {
        var dir = ArchiveDir;
        if (dir is null) return;
        Directory.CreateDirectory(dir);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = dir,
            UseShellExecute = true
        });
    }
}
