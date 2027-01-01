using System.Text;

namespace Laplacehub.Services;

/// <summary>
/// 增量日志尾部读取器（B9）：只读上次位置之后的新行，不再每 2 秒把 200MB 全读一遍。
/// - 首次打开只回看末尾 256KB，避免历史大文件卡死界面；
/// - 文件被截断/轮转（长度变小）时自动从头开始，并用 <see cref="ResetHappened"/> 通知调用方清表；
/// - 单次最多读 1MB，剩余下次再读。
/// </summary>
public sealed class LogTail
{
    const int InitialTailBytes = 256 * 1024;
    const int MaxBytesPerRead = 1024 * 1024;

    long _pos;
    bool _skipRemainder;

    public long Position => _pos;

    /// <summary>本次读取前检测到文件变短（轮转/清空），调用方应清空已有行。</summary>
    public bool ResetHappened { get; private set; }

    public IReadOnlyList<string> ReadNew(string path)
    {
        ResetHappened = false;
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists) return Array.Empty<string>();
            if (fi.Length < _pos)
            {
                Reset();
                ResetHappened = true;
            }

            var start = _pos;
            var length = fi.Length;
            if (length <= start) return Array.Empty<string>();

            // 首次打开：只看末尾 256KB，跳过第一行残片
            var skipPartial = _skipRemainder;
            if (start == 0 && length > InitialTailBytes)
            {
                start = length - InitialTailBytes;
                skipPartial = true;
            }

            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            fs.Seek(start, SeekOrigin.Begin);

            var buffer = new byte[(int)Math.Min(MaxBytesPerRead, length - start)];
            var n = fs.Read(buffer, 0, buffer.Length);
            if (n <= 0) { _pos = start; return Array.Empty<string>(); }

            if (skipPartial)
            {
                var nl = Array.IndexOf(buffer, (byte)'\n', 0, n);
                if (nl < 0) { _pos = start + n; _skipRemainder = true; return Array.Empty<string>(); }
                _skipRemainder = false;
                start += nl + 1;
                var remain = n - nl - 1;
                if (remain <= 0) { _pos = start; return Array.Empty<string>(); }
                Buffer.BlockCopy(buffer, nl + 1, buffer, 0, remain);
                n = remain;
            }

            var lastNl = Array.LastIndexOf(buffer, (byte)'\n', n - 1);
            if (lastNl < 0)
            {
                // 超长响应超过单批上限时前移，避免永远重读同一段；常规半行等待写完。
                if (n == MaxBytesPerRead)
                {
                    _pos = start + n;
                    _skipRemainder = true;
                    return new[] { "[WRN] 单行超过 1 MiB，已略过。完整内容请查看原始日志。" };
                }
                _pos = start;
                return Array.Empty<string>();
            }

            var text = Encoding.UTF8.GetString(buffer, 0, lastNl + 1);
            if (start == 0 && text.Length > 0 && text[0] == '\uFEFF') text = text[1..];

            var lines = new List<string>();
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                if (line.Length > 0) lines.Add(line);
            }

            _pos = start + lastNl + 1;
            return lines;
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    public void Reset() { _pos = 0; _skipRemainder = false; }
}
