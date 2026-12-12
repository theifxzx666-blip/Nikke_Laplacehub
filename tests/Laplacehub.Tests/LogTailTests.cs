using Laplacehub.Services;

namespace Laplacehub.Tests;

public class LogTailTests
{
    static string NewDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lph-logtail-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void ReadNew_ReturnsOnlyAppendedLines()
    {
        var dir = NewDir();
        var file = Path.Combine(dir, "console.log");
        try
        {
            File.WriteAllText(file, "a\nb\nc\n", new System.Text.UTF8Encoding(false));
            var tail = new LogTail();
            Assert.Equal(new[] { "a", "b", "c" }, tail.ReadNew(file));
            Assert.Empty(tail.ReadNew(file));

            File.AppendAllText(file, "d\ne\n");
            Assert.Equal(new[] { "d", "e" }, tail.ReadNew(file));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void ReadNew_PartialLineWaitsForNewline()
    {
        var dir = NewDir();
        var file = Path.Combine(dir, "console.log");
        try
        {
            var tail = new LogTail();
            File.WriteAllText(file, "full\nhalf", new System.Text.UTF8Encoding(false));
            Assert.Equal(new[] { "full" }, tail.ReadNew(file));
            Assert.Empty(tail.ReadNew(file));

            File.AppendAllText(file, "-done\n");
            Assert.Equal(new[] { "half-done" }, tail.ReadNew(file));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void ReadNew_TruncationResetsAndReports()
    {
        var dir = NewDir();
        var file = Path.Combine(dir, "console.log");
        try
        {
            var tail = new LogTail();
            File.WriteAllText(file, "one\ntwo\n", new System.Text.UTF8Encoding(false));
            tail.ReadNew(file);

            File.WriteAllText(file, "new\n", new System.Text.UTF8Encoding(false));
            Assert.Equal(new[] { "new" }, tail.ReadNew(file));
            Assert.True(tail.ResetHappened);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void ReadNew_LargeFileOnlyReadsTail()
    {
        var dir = NewDir();
        var file = Path.Combine(dir, "console.log");
        try
        {
            var lines = Enumerable.Range(0, 40000).Select(i => "line-" + i).ToArray();
            File.WriteAllText(file, string.Join('\n', lines) + "\n", new System.Text.UTF8Encoding(false));
            var tail = new LogTail();
            var got = tail.ReadNew(file);
            Assert.NotEmpty(got);
            Assert.Equal("line-39999", got[^1]);
            Assert.True(got.Count < lines.Length);          // 没有把历史全读进来
            Assert.Empty(tail.ReadNew(file));
        }
        finally { Directory.Delete(dir, true); }
    }
}
