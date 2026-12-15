using System.Diagnostics;
using System.Text;
using Laplacehub.Core;

namespace Laplacehub.Services;

/// <summary>
/// 日志作用域：把「一次操作」拆成带名字的步骤，自动记开始/步骤/耗时/结果。
///
/// 用法：
///   using var s = LogScope.Begin("install.client", new { version });
///   s.Step("download", new { bytes });
///   s.Step("extract", new { files });
///   s.End(ok: true);
/// 异常路径：
///   catch (Exception ex) { s.Fail("UPD-5001", ex); throw; }
///
/// 没有 Init 过（单元测试 / 启动极早期）时全部静默，不抛异常。
/// </summary>
public sealed class LogScope : IDisposable
{
    readonly string _scope;
    readonly string _data;
    readonly Stopwatch _sw = Stopwatch.StartNew();
    readonly List<string> _steps = new();
    bool _ended;

    LogScope(string scope, string data)
    {
        _scope = scope;
        _data = data;
    }

    public static LogScope Begin(string scope, object? data = null)
    {
        var s = new LogScope(scope, Pair(data));
        s.Write(LogLevel.Info, "开始");
        return s;
    }

    public void Step(string name, object? data = null)
    {
        name = name switch { "snapshot" => "读取本机环境", "patch" => "核验补丁", "extract" => "解压", "repair" => "修复文件", _ => name };
        var pair = Pair(data);
        var text = string.IsNullOrWhiteSpace(pair) ? name : $"{name} {pair}";
        _steps.Add(name);
        Write(LogLevel.Info, "正在执行 " + text);
    }

    public void End(bool ok, string? code = null, string? error = null)
    {
        if (_ended) return;
        _ended = true;

        var elapsed = _sw.Elapsed;
        var tail = string.IsNullOrWhiteSpace(_data) ? "" : " " + _data;
        var steps = _steps.Count == 0 ? "" : $" 步骤={string.Join(",", _steps)}";
        var message = $"{(ok ? "完成" : "未完成")} · 耗时 {elapsed.TotalSeconds:0.0} 秒{steps}{tail}" +
                      (string.IsNullOrWhiteSpace(error) ? "" : $" 原因={error}");

        if (ok) Write(LogLevel.Success, message);
        else Write(LogLevel.Warning, message, code ?? "LOG-0200");

        // B15：每个作用域结束都落一条指标，供「运行指标」页与诊断包使用
        MetricsStore.Record(_scope, elapsed.TotalMilliseconds, ok, error);
    }

    public void Fail(string code, Exception ex)
    {
        Write(LogLevel.Error, "失败 " + (string.IsNullOrWhiteSpace(_data) ? "" : _data + " ") + ex.Message, code);
        End(false, code, ex.Message);
    }

    public void Dispose() => End(true);

    void Write(LogLevel level, string message, string? code = null)
    {
        var log = LogService.Current;
        if (log is null) return;

        var label = _scope switch
        {
            "env.check" => "环境检测", "check.report" => "一键体检", "install.client" => "安装客户端",
            "update.client" => "更新客户端", "repair.client" => "修复客户端", _ => _scope
        };
        var text = $"[{label}] {message}";
        if (level == LogLevel.Error) log.Error(text, code, _scope + " failed");
        else if (level == LogLevel.Warning) log.Warn(text, code, _scope + " warning");
        else if (level == LogLevel.Success) log.Success(text, _scope + " ok");
        else log.Info(text, _scope);
    }

    static string Pair(object? data)
    {
        if (data is null) return "";
        if (data is string str) return str;

        var props = data.GetType().GetProperties();
        var sb = new StringBuilder();
        foreach (var p in props)
        {
            var v = p.GetValue(data);
            if (v is null) continue;
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(p.Name).Append('=').Append(v);
        }
        return sb.ToString();
    }
}
