using Laplacehub.Core;

namespace Laplacehub.Tests;

public class JobManagerTests
{
    [Fact]
    public void TryStart_IsSingleFlightPerKind()
    {
        var first = JobManager.TryStart(JobKind.Client, "安装客户端", out var job);
        try
        {
            Assert.True(first);
            Assert.NotNull(job);
            Assert.True(JobManager.IsRunning(JobKind.Client));

            var second = JobManager.TryStart(JobKind.Client, "再装一次", out var same);
            Assert.False(second);
            Assert.Same(job, same);
        }
        finally
        {
            job?.Dispose();
        }
        Assert.False(JobManager.IsRunning(JobKind.Client));
    }

    [Fact]
    public void DifferentKinds_RunInParallel()
    {
        var a = JobManager.TryStart(JobKind.Client, "客户端", out var client);
        var b = JobManager.TryStart(JobKind.Server, "服务端", out var server);
        try
        {
            Assert.True(a);
            Assert.True(b);
            Assert.True(JobManager.IsRunning(JobKind.Client));
            Assert.True(JobManager.IsRunning(JobKind.Server));
        }
        finally
        {
            client?.Dispose();
            server?.Dispose();
        }
    }

    [Fact]
    public void Cancel_FlagsHandleAndToken()
    {
        JobManager.TryStart(JobKind.Self, "自更新", out var job);
        try
        {
            job.Cancel();
            Assert.True(job.Canceled);
            Assert.True(job.Token.IsCancellationRequested);
        }
        finally
        {
            job.Dispose();
        }
    }

    [Fact]
    public void Report_ClampsPercentAndKeepsStep()
    {
        JobManager.TryStart(JobKind.Server, "装服务端", out var job);
        try
        {
            job.Report(150, "解压");
            Assert.Equal(100, job.Percent);
            Assert.Equal("解压", job.Step);

            job.Report(-5);
            Assert.Equal(0, job.Percent);
        }
        finally
        {
            job.Dispose();
        }
    }
    [Fact]
    public void History_RecordsFinishedJob()
    {
        var title = "历史-" + Guid.NewGuid().ToString("N")[..6];
        JobManager.TryStart(JobKind.Check, title, out var job);
        job.Report(42, "step");
        job.Dispose();

        var rec = JobManager.History.First(h => h.Title == title);
        Assert.Equal(JobKind.Check, rec.Kind);
        Assert.Equal(42, rec.Percent);
        Assert.False(rec.Canceled);
    }
}