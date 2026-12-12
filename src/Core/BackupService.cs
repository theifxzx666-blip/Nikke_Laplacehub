namespace Laplacehub.Core;

/// <summary>存档备份：把 EpinelPS\db.json 复制到 _gm-backup，文件名带时间戳。</summary>
public static class BackupService
{
    /// <summary>备份并返回新文件完整路径。找不到存档时抛 EnvException，消息直接可以给用户看。</summary>
    public static string BackupDb(AppConfig cfg)
    {
        var src = cfg.DbPath;
        if (string.IsNullOrWhiteSpace(src) || !File.Exists(src))
            throw new EnvException(
                $"找不到存档文件：{src}\r\n\r\n" +
                "确认「设置 → 路径」里的私服根目录指向含 EpinelPS 的那一层。");

        var dir = cfg.GmBackupDir;
        if (string.IsNullOrWhiteSpace(dir))
            throw new EnvException("算不出备份目录，检查私服根目录配置。");

        Directory.CreateDirectory(dir);

        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var dst = Path.Combine(dir, $"db-{stamp}.json");

        // 同一秒点两次也不覆盖，加 -2、-3
        for (var i = 2; File.Exists(dst); i++)
            dst = Path.Combine(dir, $"db-{stamp}-{i}.json");

        File.Copy(src, dst, overwrite: false);

        // 复制完对一下大小，确认不是半截文件（db.json 有几 MB，出问题要当场知道）
        var a = new FileInfo(src).Length;
        var b = new FileInfo(dst).Length;
        if (a != b)
            throw new EnvException($"备份大小对不上：源 {a} 字节，备份 {b} 字节。\r\n目标：{dst}");

        return dst;
    }
}
