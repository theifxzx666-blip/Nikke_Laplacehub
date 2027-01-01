using System.IO;
using System.IO.Compression;

namespace Laplacehub.Core;

/// <summary>先在同卷完整解压，再逐文件替换。旧文件保存在工作空间，便于恢复。</summary>
internal static class ClientInstall
{
    internal static async Task ApplyAsync(string root, string zip, IEnumerable<string> deleted,
        IEnumerable<string> protectedFiles, Func<Task> finish, CancellationToken ct)
    {
        var basePath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var parent = Directory.GetParent(basePath) ?? throw new IOException("请选择独立客户端子目录。");
        var work = Path.Combine(parent.FullName, ".laplacehub-recovery", Guid.NewGuid().ToString("N"));
        var stage = Path.Combine(work, "stage");
        var originals = Path.Combine(work, "originals");
        var undo = new Stack<(string Target, string? Backup)>();
        string Target(string name)
        {
            var full = Path.GetFullPath(Path.Combine(basePath, name));
            if (Path.IsPathRooted(name) || name.Contains(':') ||
                !full.StartsWith(basePath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("客户端文件超出安装目录");
            for (var path = full; path is not null && path.Length >= basePath.Length; path = Path.GetDirectoryName(path))
                if ((Directory.Exists(path) || File.Exists(path)) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                    throw new InvalidDataException("客户端路径含有重解析点，请检查目录。");
            return full;
        }

        await Task.Run(() =>
        {
            using var package = ZipFile.OpenRead(zip);
            ClientManager.RequireSpace(parent.FullName, package.Entries.Sum(e => e.Length), "解压客户端");
            foreach (var e in package.Entries) Target(e.FullName);
            foreach (var name in deleted) Target(name);
            foreach (var name in protectedFiles) Target(name);
            ct.ThrowIfCancellationRequested();
            package.ExtractToDirectory(stage);
        }, ct);
        try
        {
            await Task.Run(() =>
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                void Change(string name, string? source, bool keep)
                {
                    ct.ThrowIfCancellationRequested();
                    string dest = Target(name);
                    if (!seen.Add(dest)) return;
                    string? backup = null;
                    if (File.Exists(dest))
                    {
                        backup = Path.Combine(originals, Path.GetRelativePath(basePath, dest));
                        Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                        if (keep) File.Copy(dest, backup);
                        else File.Move(dest, backup);
                    }
                    undo.Push((dest, backup));
                    if (source is null) return;
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    File.Move(source, dest);
                }
                foreach (var file in Directory.EnumerateFiles(stage, "*", SearchOption.AllDirectories))
                    Change(Path.GetRelativePath(stage, file), file, false);
                foreach (var name in deleted) Change(name, null, false);
                foreach (var name in protectedFiles) Change(name, null, true);
            }, ct);
            ct.ThrowIfCancellationRequested();
            await finish();
        }
        catch (Exception original)
        {
            var errors = new List<Exception>();
            await Task.Run(() =>
            {
                while (undo.TryPop(out var item))
                {
                    try
                    {
                        if (File.Exists(item.Target))
                        {
                            var failed = Path.Combine(work, "failed", Path.GetRelativePath(basePath, item.Target));
                            Directory.CreateDirectory(Path.GetDirectoryName(failed)!);
                            File.Move(item.Target, failed);
                        }
                        if (item.Backup is not null) File.Move(item.Backup, item.Target);
                    }
                    catch (Exception error) { errors.Add(error); }
                }
            });
            if (errors.Count > 0)
                throw new AggregateException("部分文件未能恢复，请保留备份目录 " + work, errors.Prepend(original));
            throw;
        }
    }
}
