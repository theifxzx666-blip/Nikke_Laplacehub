using Microsoft.Web.WebView2.Core;

namespace Laplacehub.Features.Arena;

internal static class ArenaAssets
{
    static readonly System.Reflection.Assembly Source = typeof(ArenaAssets).Assembly;
    static readonly Dictionary<string,string> Resources = Source.GetManifestResourceNames()
        .Where(name => name.StartsWith("ArenaWeb/", StringComparison.Ordinal))
        .ToDictionary(name => name[9..].Replace((char)92, '/'), StringComparer.OrdinalIgnoreCase);

    internal static void Attach(CoreWebView2 core, CoreWebView2Environment env, string host)
    {
        core.AddWebResourceRequestedFilter($"https://{host}/*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, request) =>
        {
            var uri = new Uri(request.Request.Uri);
            if (uri.Host != host) return;
            var path = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'));
            var content = ArenaAssets.Open(path);
            request.Response = content == null
                ? env.CreateWebResourceResponse(null, 404, "Not Found", "")
                : env.CreateWebResourceResponse(content, 200, "OK", "Content-Type: " + ArenaAssets.Mime(path));
        };
    }

    internal static bool Exists(string path) => Resources.ContainsKey(path);
    internal static Stream? Open(string path) => Resources.TryGetValue(path, out var name)
        ? Source.GetManifestResourceStream(name) : null;

    internal static string Mime(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".html" => "text/html; charset=utf-8",
        ".js" => "text/javascript; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".png" => "image/png",
        ".webp" => "image/webp",
        _ => "application/octet-stream"
    };
}
