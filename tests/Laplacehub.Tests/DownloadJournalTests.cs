using Laplacehub.Core;
using Laplacehub.Services;

namespace Laplacehub.Tests;

[Collection("JobManager")]
public class DownloadJournalTests
{
    [Fact]
    public async Task ParallelDownloadsKeepSeparateFilesAndRestoreGeneralLog()
    {
        var log = new LogService();
        var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        async Task Record(JobKind kind, string marker)
        {
            var journal = new DownloadJournal(new JobHandle(kind, marker), folder);
            using var scope = journal.Bind();
            await Task.Run(() => log.Info(marker + " payload"));
            journal.Finish("已完成");
        }
        await Task.WhenAll(Record(JobKind.Server, "AAA"), Record(JobKind.Client, "BBB"));
        Assert.Null(DownloadJournal.Current);
        Assert.Empty(log.Entries);
        log.Info("general");
        if (System.Windows.Application.Current is null)
            Assert.Equal("general", Assert.Single(log.Entries).Text);
        var files = Directory.GetFiles(folder).Select(File.ReadAllText).ToArray();
        Assert.Equal(2, files.Length);
        Assert.All(files, text => Assert.True(text.Contains("AAA payload") ^ text.Contains("BBB payload")));
    }

    [Fact]
    public void CancelOnlySelectedAndDistinguishFailure()
    {
        Assert.True(JobManager.TryStart(JobKind.Client, "first", out var first));
        using var a = first;
        Assert.True(JobManager.TryStart(JobKind.Server, "second", out var second));
        using var b = second;
        first.Cancel();
        Assert.True(first.Token.IsCancellationRequested);
        Assert.False(second.Token.IsCancellationRequested);
        second.Failed = true;
        first.Dispose();
        second.Dispose();
        Assert.Equal("已取消", first.Download!.Status);
        Assert.Equal("失败", second.Download!.Status);
    }
}
