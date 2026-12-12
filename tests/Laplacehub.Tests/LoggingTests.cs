using System.IO.Compression;
using System.Text.Json;
using Laplacehub.Core;
using Laplacehub.Services;

namespace Laplacehub.Tests;

public class LoggingTests
{
    [Fact]
    public void LogScope_WithoutInit_DoesNotThrow()
    {
        using var scope = LogScope.Begin("test.scope", new { a = 1 });
        scope.Step("one");
        scope.Step("two", new { b = "x" });
        scope.End(true);
    }

    [Fact]
    public void LogService_Init_WritesBothSinks()
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lph-logs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        LogService.Init(dir);

        var log = new LogService();
        log.Info("hello-human", "hello-en");
        log.Warn("warn-line", "LOG-0999", "warn-en");
        Serilog.Log.CloseAndFlush();

        var human = Directory.GetFiles(dir, "runtime-*.log");
        var json = Directory.GetFiles(dir, "app-*.jsonl");
        Assert.NotEmpty(human);
        Assert.NotEmpty(json);

        var humanText = File.ReadAllText(human[0]);
        Assert.Contains("hello-human", humanText);
        Assert.Contains("LOG-0999", humanText);

        var jsonText = File.ReadAllText(json[0]);
        Assert.Contains("hello-human", jsonText);
    }

    [Fact]
    public void Redact_RemovesUserNameAndProfile()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var text = $"看这里 {profile}\\logs 和 \\Users\\{Environment.UserName}\\x";
        var redacted = DiagnosticsService.Redact(text);
        Assert.DoesNotContain(Environment.UserName, redacted);
        Assert.Contains("%USERPROFILE%", redacted);
    }

    [Fact]
    public void Export_CreatesZipWithCoreSections()
    {
        var zipPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lph-diag-" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            var path = DiagnosticsService.Export(zipPath);
            Assert.True(File.Exists(path));

            using var zip = ZipFile.OpenRead(path);
            var names = zip.Entries.Select(e => e.FullName).ToList();
            Assert.Contains("config.redacted.json", names);
            Assert.Contains("env.json", names);
            Assert.Contains("versions.json", names);
            Assert.Contains("ops.json", names);
        }
        finally
        {
            try { File.Delete(zipPath); } catch { }
        }
    }

    [Fact]
    public void RedactedConfig_NeverContainsPlainPassword()
    {
        var zipPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lph-diag2-" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            var path = DiagnosticsService.Export(zipPath);
            using var zip = ZipFile.OpenRead(path);
            var entry = zip.GetEntry("config.redacted.json")!;
            using var reader = new StreamReader(entry.Open());
            using var doc = JsonDocument.Parse(reader.ReadToEnd());

            var value = doc.RootElement.TryGetProperty("GmPassword", out var p) ? p.GetString() : null;
            Assert.True(string.IsNullOrEmpty(value) || value == "<redacted>", $"密码未被脱敏：{value}");
        }
        finally
        {
            try { File.Delete(zipPath); } catch { }
        }
    }
}
