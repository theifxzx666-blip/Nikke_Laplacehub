using System.Diagnostics;
using System.Security.Cryptography;

namespace Laplacehub.Core;

internal static class ResourceRepair
{
    internal sealed record Diagnosis(string? GameStore, bool LeagueMissing, bool Different);
    internal static Diagnosis Inspect(string? installed, IEnumerable<string> log)
    {
        string? game = null;
        bool missing = false;
        const string marker = "GetGameResourcePath: kErrorSuccess - ";
        foreach (var line in log)
        {
            int start = line.IndexOf(marker, StringComparison.Ordinal);
            if (start >= 0)
            {
                game = null;
                var root = line[(start + marker.Length)..].Trim();
                if (Path.IsPathFullyQualified(root) && !root.StartsWith(@"\\") &&
                    Path.GetFileName(root) == "com_proximabeta_NIKKE")
                    game = Path.Combine(root, "com.shiftup.patch");
                missing = false;
            }
            if (line.Contains("AssetKeyNotFoundException") && line.Contains("view_assets_view-arenachampionleague_"))
                missing = true;
        }
        bool different = false;
        if (game != null && installed != null && !string.Equals(game, installed, StringComparison.OrdinalIgnoreCase))
        {
            var source = new FileInfo(Path.Combine(game, "core", "catalog.ndb"));
            var target = new FileInfo(Path.Combine(installed, "core", "catalog.ndb"));
            different = source.Exists && target.Exists && !Equal(source.FullName, target.FullName);
        }
        return new(game, missing, different);
    }

    internal static Diagnosis Read(string? installed)
    {
        string low = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            @"AppData\LocalLow\com.proximabeta\NIKKE");
        Diagnosis? latest = null;
        foreach (var name in new[] { "Player.log", "Player-prev.log" })
        {
            var file = Path.Combine(low, name);
            if (!File.Exists(file)) continue;
            using var input = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            IEnumerable<string> Lines() { while (input.ReadLine() is { } line) yield return line; }
            var result = Inspect(installed, Lines());
            if (latest != null && !string.Equals(latest.GameStore,result.GameStore,StringComparison.OrdinalIgnoreCase)) break;
            if (result.LeagueMissing) return result;
            if (result.GameStore != null) latest ??= result;
        }
        return latest ?? new(null, false, false);
    }

    static bool Equal(string a, string b)
    {
        using var x = File.OpenRead(a);
        using var y = File.OpenRead(b);
        return x.Length == y.Length && SHA256.HashData(x).SequenceEqual(SHA256.HashData(y));
    }

    static void CheckStopped()
    {
        foreach (var name in new[] { "nikke", "nikke_launcher", "game" })
        {
            var processes = Process.GetProcessesByName(name);
            foreach (var process in processes) process.Dispose();
            if (processes.Length > 0) throw new IOException("请先退出游戏和游戏启动器，再同步资源。");
        }
    }

    static void Validate(string root)
    {
        var dir = new DirectoryInfo(root);
        if (dir.Name != "com.shiftup.patch" || dir.Parent?.Name != "com_proximabeta_NIKKE" ||
            new DriveInfo(dir.Root.FullName).DriveType != DriveType.Fixed ||
            string.Equals(dir.Root.FullName, @"C:\", StringComparison.OrdinalIgnoreCase))
            throw new IOException("仅支持本地非系统盘上的游戏资源目录。");
        for (DirectoryInfo? p = dir; p != null; p = p.Parent)
            if (p.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("路径包含目录链接，未执行同步。");
        if (!File.Exists(Path.Combine(root, "core", "catalog.ndb")) || !File.Exists(Path.Combine(root, ".patch_state.json")))
            throw new IOException("资源库缺少索引或补丁状态，请先完成游戏更新。");
    }

    static IEnumerable<FileInfo> Files(DirectoryInfo dir)
    {
        foreach (var entry in dir.EnumerateFileSystemInfos())
        {
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("资源库中发现链接，已停止。");
            if (entry is DirectoryInfo child)
            {
                foreach (var file in Files(child)) yield return file;
            }
            else yield return (FileInfo)entry;
        }
    }

    internal static long Check(string source, string target)
    {
        CheckStopped();
        return ValidatePair(source,target);
    }

    static long ValidatePair(string source, string target)
    {
        Validate(source);
        Validate(target);
        if (!string.Equals(Path.GetPathRoot(source), Path.GetPathRoot(target), StringComparison.OrdinalIgnoreCase)
            || string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)
            || !string.Equals(Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(source))), "Unity", StringComparison.OrdinalIgnoreCase))
            throw new IOException("同步需要同盘的两个独立游戏资源库。");
        var bytes = Files(new DirectoryInfo(source)).Sum(f => f.Length);
        _ = Files(new DirectoryInfo(target)).Count();
        if (new DriveInfo(Path.GetPathRoot(target)!).AvailableFreeSpace < bytes + 1073741824L)
            throw new IOException("磁盘空间不足，需保留旧库并额外预留 1 GB。");
        if (File.GetLastWriteTimeUtc(Path.Combine(source,"core","catalog.ndb")) <= File.GetLastWriteTimeUtc(Path.Combine(target,"core","catalog.ndb")))
            throw new IOException("主资源目录没有较新的索引，未执行覆盖。");
        return bytes;
    }

    internal static string CopyAndSwap(string source, string target, IProgress<int> progress, CancellationToken token)
    {
        return CopyAndSwap(source,target,progress,token,CheckStopped);
    }

    internal static string CopyAndSwap(string source, string target, IProgress<int> progress, CancellationToken token, Action ensureStopped)
    {
        ensureStopped();
        long total = ValidatePair(source,target), copied = 0;
        var key = Guid.NewGuid().ToString("N");
        var stage = target + ".staging-" + key;
        var backup = target + ".backup-" + key;
        var originals = Files(new DirectoryInfo(source)).Select(f => (f.FullName, f.Length, f.LastWriteTimeUtc)).ToArray();
        var buffer = new byte[1024 * 1024];
        int last = -1;
        foreach (var file in originals)
        {
            token.ThrowIfCancellationRequested();
            var dest = Path.Combine(stage, Path.GetRelativePath(source,file.FullName));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using (var input = File.OpenRead(file.FullName))
            using (var output = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                int n;
                while ((n = input.Read(buffer)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    output.Write(buffer,0,n);
                    hash.AppendData(buffer,0,n);
                    copied += n;
                    int percent = (int)Math.Min(99,copied * 100 / Math.Max(total,1));
                    if (percent != last) progress.Report(last = percent);
                }
            }
            var expected = hash.GetHashAndReset();
            using (var verify = File.OpenRead(dest))
            {
                int n;
                while ((n = verify.Read(buffer)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    hash.AppendData(buffer,0,n);
                }
            }
            if (!expected.SequenceEqual(hash.GetHashAndReset())) throw new IOException("复制校验失败，旧资源未替换。");
            File.SetLastWriteTimeUtc(dest,file.LastWriteTimeUtc);
        }
        ensureStopped();
        if (originals.Any(f => new FileInfo(f.FullName).Length != f.Length || File.GetLastWriteTimeUtc(f.FullName) != f.LastWriteTimeUtc)
            || Files(new DirectoryInfo(source)).Count() != originals.Length)
            throw new IOException("同步期间主资源发生变化，旧资源未替换。");
        token.ThrowIfCancellationRequested();
        Directory.Move(target,backup);
        try { Directory.Move(stage,target); }
        catch { Directory.Move(backup,target); throw; }
        progress.Report(100);
        return backup;
    }
}
