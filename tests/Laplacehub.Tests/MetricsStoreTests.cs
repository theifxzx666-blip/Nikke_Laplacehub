using Laplacehub.Core;

namespace Laplacehub.Tests;

// MetricsStore.UsePath 改动进程级路径，其他任务测试也会写指标。
[CollectionDefinition("MetricsStore", DisableParallelization = true)]
public sealed class MetricsCollection { }

[Collection("MetricsStore")]
public class MetricsStoreTests
{
    static string NewFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lph-metrics-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "metrics.jsonl");
    }

    [Fact]
    public void RecordAndRecent_RoundTrip()
    {
        var file = NewFile();
        try
        {
            MetricsStore.UsePath(file);
            MetricsStore.Record("startup.ready", 2800.4);
            MetricsStore.Record("install.client", 1234, ok: false, meta: "sha");

            var recent = MetricsStore.Recent(50);
            var startup = recent.First(m => m.Name == "startup.ready");
            Assert.Equal(2800.4, startup.Ms);
            Assert.Contains(recent, m => m.Name == "install.client" && !m.Ok && m.Meta == "sha");
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(file)!, true);
        }
    }

    [Fact]
    public void Recent_RespectsMax()
    {
        var file = NewFile();
        try
        {
            MetricsStore.UsePath(file);
            for (var i = 0; i < 20; i++) MetricsStore.Record("job.Check", i);
            Assert.True(MetricsStore.Recent(5).Count <= 5);
        }
        finally { Directory.Delete(Path.GetDirectoryName(file)!, true); }
    }

    [Fact]
    public void Recent_MissingFile_ReturnsEmpty()
    {
        MetricsStore.UsePath(Path.Combine(Path.GetTempPath(), "lph-metrics-none-" + Guid.NewGuid().ToString("N"), "m.jsonl"));
        Assert.Empty(MetricsStore.Recent());
    }
}
