using System.Net.Http;
using System.Text;
using System.Text.Json;
using Laplacehub.Core;

namespace Laplacehub;

/// <summary>
/// EpinelPS 管理接口客户端。全部走 https://localhost/adminapi/*，不触碰任何本地文件。
/// 鉴权：登录拿 Paseto token，后续请求以 Authorization: Bearer 传递（服务端 CheckAuth 同时支持 cookie 与 Bearer）。
/// </summary>
public sealed class ApiClient : IDisposable
{
    private readonly HttpClient _http;
    /// <summary>
    /// GM 指令可能很慢（冠军决赛原生模拟要连客户端 12345 跑 5 回合，实测 30s 不够，
    /// 2026-12-24 在 PVP「立即结算」上撞过 30s 超时）。这条通道单独放宽到 4 分钟。
    /// </summary>
    public static readonly TimeSpan RunCmdTimeout = TimeSpan.FromSeconds(240);
    private readonly HttpClient _longHttp;

    public string BaseUrl { get; set; } = "https://localhost";
    public string? Token { get; private set; }

    public ApiClient()
    {
        var handler = new HttpClientHandler
        {
            // 服务端使用自签 pfx，桌面端必须放行
            ServerCertificateCustomValidationCallback = (_, _, _, _) => true
        };
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        _longHttp = new HttpClient(handler) { Timeout = RunCmdTimeout };
    }

    private HttpRequestMessage NewRequest(HttpMethod method, string path)
    {
        var req = new HttpRequestMessage(method, BaseUrl.TrimEnd('/') + path);
        if (!string.IsNullOrEmpty(Token))
            req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + Token);
        return req;
    }

    private static readonly JsonSerializerOptions JsonOpt = new() { PropertyNameCaseInsensitive = true };

    /// <summary>POST /adminapi/login</summary>
    public async Task<(bool ok, string message)> LoginAsync(string username, string password)
    {
        using var req = NewRequest(HttpMethod.Post, "/adminapi/login");
        req.Content = new StringContent(
            JsonSerializer.Serialize(new { Username = username, Password = password }),
            Encoding.UTF8, "application/json");

        using var resp = await _http.SendAsync(req);
        var body = await resp.Content.ReadAsStringAsync();

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        bool ok = root.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
        string msg = root.TryGetProperty("message", out var msgEl) ? (msgEl.GetString() ?? "") : "";
        if (ok && root.TryGetProperty("token", out var tokEl))
        {
            Token = tokEl.GetString();
            return (true, "登录成功");
        }
        return (false, string.IsNullOrEmpty(msg) ? "登录失败" : msg);
    }

    /// <summary>GET /admin/Users/GetUsersList → [{id, nickname}]</summary>
    public async Task<List<GameUser>> GetUsersAsync()
    {
        using var req = NewRequest(HttpMethod.Get, "/admin/Users/GetUsersList");
        using var resp = await _http.SendAsync(req);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"取用户列表失败：HTTP {(int)resp.StatusCode}（token 可能已过期，服务端 2 天有效）");

        var body = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        var list = new List<GameUser>();
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            ulong id = e.TryGetProperty("id", out var idEl) ? idEl.GetUInt64() : 0;
            string nick = e.TryGetProperty("nickname", out var nEl) ? (nEl.GetString() ?? "") : "";
            list.Add(new GameUser(id, nick));
        }
        return list;
    }

    /// <summary>POST /adminapi/RunCmd {cmdName, p1, p2}</summary>
    public async Task<(bool ok, string error)> RunCmdAsync(string cmdName, string p1 = "", string p2 = "")
    {
        using var req = NewRequest(HttpMethod.Post, "/adminapi/RunCmd");
        req.Content = new StringContent(
            JsonSerializer.Serialize(new { cmdName, p1, p2 }),
            Encoding.UTF8, "application/json");

        using var resp = await _longHttp.SendAsync(req);
        var body = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        bool ok = root.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
        string err = root.TryGetProperty("error", out var errEl) ? (errEl.GetString() ?? "") : "";
        return (ok, err);
    }

    /// <summary>GET /adminapi/searchGameData?type=&amp;q=&amp;lang= → 最多 5000 条 [{id, name}]</summary>
    public async Task<List<SearchHit>> SearchAsync(int type, string query, string lang = "zh")
    {
        string path = $"/adminapi/searchGameData?type={type}&lang={Uri.EscapeDataString(lang)}&q={Uri.EscapeDataString(query ?? "")}";
        using var req = NewRequest(HttpMethod.Get, path);
        using var resp = await _http.SendAsync(req);
        var body = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);

        var list = new List<SearchHit>();
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            int id = e.TryGetProperty("id", out var idEl) ? idEl.GetInt32() : 0;
            string name = e.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? "") : "";
            list.Add(new SearchHit(id, name));
        }
        return list;
    }

    /// <summary>
    /// POST /adminapi/forceRelogin —— 让服务端掐断指定用户的游戏连接若干秒，
    /// 客户端会当成掉线并重连，重连时重新拉一遍用户数据（不用重启客户端）。
    /// </summary>
    public async Task<(bool ok, string error)> ForceReloginAsync(ulong userId, int seconds = 10, string mode = "kick")
    {
        using var req = NewRequest(HttpMethod.Post, "/adminapi/forceRelogin");
        req.Content = new StringContent(
            JsonSerializer.Serialize(new { UserId = userId, Seconds = seconds, Mode = mode }),
            Encoding.UTF8, "application/json");

        using var resp = await _http.SendAsync(req);

        // 老版本服务端没有这个接口，给一句能看懂的话，而不是 HTTP 404
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            return (false, "服务端不支持断联（旧版 EpinelPS），需要换成随包提供的新版 EpinelPS.exe");

        var body = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode)
            return (false, $"HTTP {(int)resp.StatusCode}");

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        bool ok = root.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
        string err = root.TryGetProperty("error", out var errEl) ? (errEl.GetString() ?? "") : "";
        return (ok, err);
    }

    /// <summary>GET /adminapi/events → 活动配置（banner 列表 + 时间偏移）。</summary>
    public async Task<EventConfigDto> GetEventsAsync()
    {
        using var req = NewRequest(HttpMethod.Get, "/adminapi/events");
        using var resp = await _http.SendAsync(req);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"取活动列表失败：HTTP {(int)resp.StatusCode}");

        var body = await resp.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<EventConfigDto>(body, JsonOpt) ?? new EventConfigDto();
    }

    /// <summary>POST /adminapi/events/save —— 保存活动激活列表与时间偏移，服务端会直接落盘。</summary>
    public async Task<(bool ok, string error)> SaveEventsAsync(
        List<int> activeBannerIds, int startOffsetDays, int endOffsetDays, List<int>? forceEventIds = null)
    {
        using var req = NewRequest(HttpMethod.Post, "/adminapi/events/save");
        req.Content = new StringContent(
            JsonSerializer.Serialize(new
            {
                ActiveBannerIds = activeBannerIds,
                StartOffsetDays = startOffsetDays,
                EndOffsetDays = endOffsetDays,
                ForceEventIds = forceEventIds ?? []
            }),
            Encoding.UTF8, "application/json");

        using var resp = await _http.SendAsync(req);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            return (false, "服务端不支持活动配置（旧版 EpinelPS），需要换成随包提供的新版 EpinelPS.exe");

        var body = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode) return (false, $"HTTP {(int)resp.StatusCode}");

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        bool ok = root.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
        string err = root.TryGetProperty("error", out var errEl) ? (errEl.GetString() ?? "") : "";
        return (ok, err);
    }

    /// <summary>GET /adminapi/gacha → 全部角色卡池。</summary>
    public async Task<List<GachaDto>> GetGachaAsync()
    {
        using var req = NewRequest(HttpMethod.Get, "/adminapi/gacha");
        using var resp = await _http.SendAsync(req);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new InvalidOperationException("服务端不支持卡池配置（旧版 EpinelPS）");
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"取卡池列表失败：HTTP {(int)resp.StatusCode}");

        var body = await resp.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<List<GachaDto>>(body, JsonOpt) ?? new List<GachaDto>();
    }

    /// <summary>POST /adminapi/gacha/activate —— 保存强制开放的 GachaTypeId。</summary>
    public async Task<(bool ok, string error)> SaveGachaAsync(List<int> ids)
    {
        using var req = NewRequest(HttpMethod.Post, "/adminapi/gacha/activate");
        req.Content = new StringContent(
            JsonSerializer.Serialize(new { Ids = ids }), Encoding.UTF8, "application/json");

        using var resp = await _http.SendAsync(req);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            return (false, "服务端不支持卡池配置（旧版 EpinelPS）");

        var body = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode) return (false, $"HTTP {(int)resp.StatusCode}");
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        bool ok = root.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
        string err = root.TryGetProperty("error", out var errEl) ? (errEl.GetString() ?? "") : "";
        return (ok, err);
    }
    /// <summary>GET /adminapi/soloraid?userId=&amp;raidId= → 单人突袭各难度状态。</summary>
    internal async Task<T> MuseumAsync<T>(string route, object? data = null)
    {
        using var req = NewRequest(data is null ? HttpMethod.Get : HttpMethod.Post, "/adminapi/soloRaidMuseum" + route);
        if (data != null) req.Content = new StringContent(JsonSerializer.Serialize(data, JsonOpt), Encoding.UTF8, "application/json");
        using var response = await _http.SendAsync(req);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new InvalidOperationException("服务端未提供突袭博物馆接口，或找不到目标玩家。");
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"博物馆请求失败（HTTP {(int)response.StatusCode}）");
        return JsonSerializer.Deserialize<T>(await response.Content.ReadAsStringAsync(), JsonOpt)
            ?? throw new InvalidOperationException("博物馆响应为空。");
    }

    public async Task<SoloRaidConfigDto> GetSoloRaidAsync(ulong userId, int raidId = 0)
    {
        string url = $"/adminapi/soloraid?userId={userId}" + (raidId > 0 ? $"&raidId={raidId}" : "");
        using var req = NewRequest(HttpMethod.Get, url);
        using var resp = await _http.SendAsync(req);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new InvalidOperationException("服务端不支持单人突袭配置（旧版 EpinelPS）");
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"取单人突袭状态失败：HTTP {(int)resp.StatusCode}");

        var body = await resp.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<SoloRaidConfigDto>(body, JsonOpt) ?? new SoloRaidConfigDto();
    }

    /// <summary>POST /adminapi/soloraid/select —— 切换服务端当前生效的期次（0 = 恢复自动取最新）。</summary>
    public async Task<(bool ok, string error)> SelectSoloRaidAsync(int raidId)
    {
        using var req = NewRequest(HttpMethod.Post, "/adminapi/soloraid/select");
        req.Content = new StringContent(
            JsonSerializer.Serialize(new { RaidId = raidId }),
            Encoding.UTF8, "application/json");

        using var resp = await _http.SendAsync(req);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            return (false, "服务端不支持期次切换（旧版 EpinelPS）");

        var body = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode) return (false, $"HTTP {(int)resp.StatusCode}");

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        bool ok = root.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
        string err = root.TryGetProperty("error", out var errEl) ? (errEl.GetString() ?? "") : "";
        return (ok, err);
    }

    /// <summary>POST /adminapi/soloraid/unlock —— 把挑战进度开到指定难度（含）。</summary>
    public async Task<(bool ok, string error)> UnlockSoloRaidAsync(ulong userId, int throughLevel, int raidId = 0)
    {
        using var req = NewRequest(HttpMethod.Post, "/adminapi/soloraid/unlock");
        req.Content = new StringContent(
            JsonSerializer.Serialize(new { UserId = userId, ThroughLevel = throughLevel, RaidId = raidId }),
            Encoding.UTF8, "application/json");

        using var resp = await _http.SendAsync(req);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            return (false, "服务端不支持单人突袭配置（旧版 EpinelPS）");

        var body = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode) return (false, $"HTTP {(int)resp.StatusCode}");

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        bool ok = root.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
        string err = root.TryGetProperty("error", out var errEl) ? (errEl.GetString() ?? "") : "";
        return (ok, err);
    }

    public void Dispose() { _http.Dispose(); _longHttp.Dispose(); }
}


