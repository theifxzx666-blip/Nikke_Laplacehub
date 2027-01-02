using Laplacehub.Core;

namespace Laplacehub.Tests;

// These tests share process-wide job history and the default log with download scopes.
[CollectionDefinition("JobManager", DisableParallelization = true)]
public sealed class JobManagerCollection { }

[Collection("JobManager")]
public class JobManagerTests
{
    [Theory]
    [InlineData(JobKind.Client)]
    [InlineData(JobKind.Server)]
    [InlineData(JobKind.Check)]
    public void LaunchExcludesPatchWriters(JobKind writer)
    {
        foreach (var (a,b) in new[] { (writer, JobKind.Launch), (JobKind.Launch, writer) })
        {
            Assert.True(JobManager.TryStart(a, "first", out var first));
            using (first)
            {
                var started = JobManager.TryStart(b, "second", out var second);
                if (started) second.Dispose();
                Assert.False(started);
            }
        }
    }

    [Theory]
    [InlineData(JobKind.UpdateAll, JobKind.Client)]
    [InlineData(JobKind.UpdateAll, JobKind.Check)]
    [InlineData(JobKind.UpdateAll, JobKind.Launch)]
    [InlineData(JobKind.Self, JobKind.Server)]
    [InlineData(JobKind.Check, JobKind.Client)]
    public void ConflictingJobsAreBlockedInEitherOrder(JobKind one, JobKind two)
    {
        foreach (var (a,b) in new[] { (one,two), (two,one) })
        {
            Assert.True(JobManager.TryStart(a, "first", out var first));
            using (first)
            {
                var started = JobManager.TryStart(b, "second", out var second);
                if (started) second.Dispose();
                Assert.False(started);
                Assert.True(JobManager.LaunchBlocked);
            }
        }
    }

    [Fact]
    public void LateProgressCannotChangeFailedOrCanceledJob()
    {
        foreach (var fail in new[] { true, false })
        {
            Assert.True(JobManager.TryStart(JobKind.Check, "late-" + fail, out var job));
            job.Report(20, "before");
            if (fail) job.Fail(); else job.Cancel();
            job.Report(new SelfUpdateProgress(90, 100, .9));
            job.Report(100, "late");
            job.SetStep("late");
            Assert.Equal(20, job.Percent);
            Assert.Equal("before", job.Step);
            job.Dispose();
            Assert.Equal(fail, JobManager.History.First(h => h.Title == job.Title).Failed);
        }
    }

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

    [Fact]
    public void Report_ComputesSpeedAndEta_FromByteProgress()
    {
        JobManager.TryStart(JobKind.Check, "测速", out var job);
        try
        {
            job.Report(new SelfUpdateProgress(1_000_000, 10_000_000, 0.1));
            Thread.Sleep(120);
            job.Report(new SelfUpdateProgress(3_000_000, 10_000_000, 0.3));

            Assert.Equal(30, job.Percent);
            Assert.True(job.BytesPerSec > 0, "两次回报之间应该算出速率");
            Assert.NotNull(job.Eta);
            Assert.True(job.Eta!.Value.TotalSeconds > 0);
        }
        finally
        {
            job.Dispose();
        }
    }

    [Fact]
    public void Report_WithoutTotalLeavesEtaNull()
    {
        JobManager.TryStart(JobKind.Server, "无总大小", out var job);
        try
        {
            job.Report(new SelfUpdateProgress(500, 0, 0));
            Thread.Sleep(80);
            job.Report(new SelfUpdateProgress(1000, 0, 0));
            Assert.Null(job.Eta);
        }
        finally
        {
            job.Dispose();
        }
    }

    [Fact]
    public void Primary_ReturnsEarliestStarted()
    {
        JobManager.TryStart(JobKind.Server, "第一个", out var a);
        JobManager.TryStart(JobKind.Client, "第二个", out var b);
        try
        {
            var primary = JobManager.Primary();
            Assert.NotNull(primary);
            // 别的测试类可能同时在跑任务，只能断言「不比第二个晚」
            Assert.True(primary!.StartedAt <= b.StartedAt);
            Assert.True(JobManager.RunningCount >= 2);
        }
        finally
        {
            a.Dispose();
            b.Dispose();
        }
    }
}