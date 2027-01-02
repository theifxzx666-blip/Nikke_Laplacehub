using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace Laplacehub.Core;

internal static class ResumeDownload
{
    // 有最终 SHA-256 的包可跨镜像续传；其余文件只接受同一强 ETag。
    internal static async Task ReceiveAsync(HttpClient http, Func<HttpRequestMessage> request, string part,
        long size, bool hasHash, Action<long, long, long> report, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(part)!);
        var start = File.Exists(part) ? new FileInfo(part).Length : 0;
        var validator = part + ".etag";
        if (size > 0 && start >= size) start = 0;
        for (;;)
        {
            using var req = request();
            if (start > 0 && !hasHash)
            {
                if (File.Exists(validator) && EntityTagHeaderValue.TryParse(File.ReadAllText(validator), out var tag) && !tag.IsWeak)
                    req.Headers.IfRange = new RangeConditionHeaderValue(tag);
                else start = 0;
            }
            if (start > 0) req.Headers.Range = new RangeHeaderValue(start, null);
            using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
            idle.CancelAfter(TimeSpan.FromSeconds(45));
            try
            {
                using var response = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, idle.Token).ConfigureAwait(false);
                var range = response.Content.Headers.ContentRange;
                var partial = response.StatusCode == HttpStatusCode.PartialContent;
                if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable ||
                    (partial && (range?.From != start || range.Unit != "bytes" ||
                    (size > 0 && range.Length != null && range.Length != size) ||
                    (req.Headers.IfRange != null && (response.Headers.ETag is not { IsWeak: false } || response.Headers.ETag.Tag != req.Headers.IfRange.EntityTag?.Tag)))))
                {
                    if (start == 0) throw new InvalidDataException("服务器返回无效的 Content-Range");
                    start = 0;
                    continue;
                }
                response.EnsureSuccessStatusCode();
                if (!partial) start = 0;
                var total = size > 0 ? size : range?.Length ?? (response.Content.Headers.ContentLength + start) ?? 0;
                await using var input = await response.Content.ReadAsStreamAsync(idle.Token).ConfigureAwait(false);
                await using var output = new FileStream(part, start > 0 ? FileMode.Append : FileMode.Create,
                    FileAccess.Write, FileShare.Read, 81920, true);
                if (!hasHash) File.WriteAllText(validator, response.Headers.ETag is { IsWeak: false } etag ? etag.ToString() : "");
                var got = start;
                report(start, got, total);
                var buffer = new byte[81920];
                while (true)
                {
                    idle.CancelAfter(TimeSpan.FromSeconds(45));
                    var count = await input.ReadAsync(buffer, idle.Token).ConfigureAwait(false);
                    if (count == 0) break;
                    await output.WriteAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false);
                    got += count;
                    report(start, got, total);
                }
                if (total > 0 && got != total) throw new IOException($"下载长度不符 {got}/{total}，保留断点");
                return;
            }
            catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
            {
                throw new IOException("下载等待超时，保留断点", ex);
            }
        }
    }
}
