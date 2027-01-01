using System.Text.Json;

namespace Laplacehub.Data;

internal sealed class StarterSave
{
    internal const ulong UserId = 966409623;
    internal string Account { get; }
    internal string Password { get; }
    private StarterSave(string account, string password) => (Account, Password) = (account, password);

    internal static bool Local(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.IsLoopback &&
        uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0;

    internal static StarterSave? Read(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        using var resource = typeof(StarterSave).Assembly.GetManifestResourceStream("DefaultSaveManifest");
        if (resource is null) return null;
        using var manifest = JsonDocument.Parse(resource);
        if (!manifest.RootElement.TryGetProperty("defaultAccount", out var name) ||
            !manifest.RootElement.TryGetProperty("defaultPassword", out var pass) ||
            string.IsNullOrEmpty(name.GetString()) || string.IsNullOrEmpty(pass.GetString())) return null;
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var db = JsonDocument.Parse(file);
        if (!db.RootElement.TryGetProperty("Users", out var users) || users.ValueKind != JsonValueKind.Array) return null;
        foreach (var user in users.EnumerateArray())
            if (user.TryGetProperty("ID", out var id) && ulong.TryParse(id.ToString(), out var value) && value == UserId &&
                user.TryGetProperty("Username", out var login) && login.GetString() == name.GetString())
                return new StarterSave(name.GetString()!, pass.GetString()!);
        return null;
    }
}
