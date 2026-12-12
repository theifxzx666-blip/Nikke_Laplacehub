using Laplacehub.Core;

namespace Laplacehub.Services;

/// <summary>
/// 会话状态：登录态、用户列表、当前目标用户。
/// 登录成功后自动载入用户列表并恢复上次选择，做到「打开即用」。
/// </summary>
public sealed class SessionService
{
    private readonly LogService _log;

    public ApiClient Api { get; } = new();

    private readonly List<GameUser> _users = [];
    public IReadOnlyList<GameUser> Users => _users;

    public bool IsLoggedIn { get; private set; }

    public GameUser? CurrentUser { get; private set; }

    /// <summary>登录态、用户列表或当前用户任一变化时触发。</summary>
    public event Action? Changed;

    /// <summary>当前用户的 ID 字符串（GM 命令的 p1）。未选用户时为空串。</summary>
    public string CurrentUserId => CurrentUser?.Id.ToString() ?? "";

    public SessionService(LogService log)
    {
        _log = log;
        Api.BaseUrl = "https://localhost";
    }

    /// <summary>
    /// 登录。成功后自动拉取用户列表；<paramref name="preferredUserId"/> 用于恢复上次选中的用户。
    /// </summary>
    public async Task<(bool Ok, string Message)> LoginAsync(
        string baseUrl, string username, string password, ulong preferredUserId = 0)
    {
        Api.BaseUrl = string.IsNullOrWhiteSpace(baseUrl) ? "https://localhost" : baseUrl.TrimEnd('/');

        var (ok, msg) = await Api.LoginAsync(username, password);
        if (!ok)
        {
            IsLoggedIn = false;
            _log.Error("登录失败：" + msg);
            Changed?.Invoke();
            return (false, msg);
        }

        IsLoggedIn = true;
        _log.Success("登录成功");

        try
        {
            var users = await Api.GetUsersAsync();
            _users.Clear();
            _users.AddRange(users);

            CurrentUser =
                (preferredUserId != 0 ? _users.FirstOrDefault(u => u.Id == preferredUserId) : null)
                ?? _users.FirstOrDefault();

            _log.Info($"已载入用户 {_users.Count} 个");
        }
        catch (Exception ex)
        {
            _log.Warn("用户列表载入失败：" + ex.Message);
        }

        Changed?.Invoke();
        return (true, "登录成功");
    }

    /// <summary>重新拉取用户列表（不改登录态）。</summary>
    public async Task ReloadUsersAsync()
    {
        if (!IsLoggedIn) return;

        var users = await Api.GetUsersAsync();
        ulong keepId = CurrentUser?.Id ?? 0;

        _users.Clear();
        _users.AddRange(users);

        CurrentUser = _users.FirstOrDefault(u => u.Id == keepId) ?? _users.FirstOrDefault();
        Changed?.Invoke();
    }

    public void SetCurrentUser(GameUser? user)
    {
        CurrentUser = user;
        Changed?.Invoke();
    }

    /// <summary>token 失效时清理登录态。</summary>
    public void Invalidate()
    {
        IsLoggedIn = false;
        CurrentUser = null;
        _users.Clear();
        Changed?.Invoke();
    }

    /// <summary>
    /// 让目标用户的游戏客户端掉一次线再自己重连，好让它重新拉取服务端数据。
    /// 改完等级/道具/装备后客户端界面不会自己更新，这个方法省掉「重启客户端」。
    /// </summary>
    public async Task<bool> ForceReconnectAsync(int seconds = 10, string mode = "kick")
    {
        if (!IsLoggedIn) { _log.Error("尚未登录"); return false; }
        if (CurrentUser is null) { _log.Error("请先选择目标用户"); return false; }

        try
        {
            var (ok, err) = await Api.ForceReloginAsync(CurrentUser.Id, seconds, mode);
            if (ok)
                _log.Success($"{CurrentUser.Display} 已触发会话失效，客户端退回标题重新登录后即为最新数据");
            else
                _log.Error("断联失败：" + (string.IsNullOrWhiteSpace(err) ? "服务端未返回原因" : err));
            return ok;
        }
        catch (Exception ex)
        {
            _log.Error("断联异常：" + ex.Message);
            return false;
        }
    }

    /// <summary>执行一条 GM 命令，统一走日志与错误处理。</summary>
    public async Task<bool> RunAsync(string cmd, string p1 = "", string p2 = "", bool needsUser = true)
    {
        if (!IsLoggedIn)
        {
            _log.Error("尚未登录");
            return false;
        }

        string user = needsUser ? (string.IsNullOrEmpty(p1) ? CurrentUserId : p1) : p1;

        if (needsUser && string.IsNullOrEmpty(user))
        {
            _log.Error($"命令 {cmd} 需要先选择目标用户");
            return false;
        }

        try
        {
            var (ok, err) = await Api.RunCmdAsync(cmd, user, p2);
            if (ok) _log.Success($"执行成功：{cmd}{(string.IsNullOrEmpty(p2) ? "" : " " + p2)}");
            else _log.Error($"执行失败：{cmd} — {(string.IsNullOrWhiteSpace(err) ? "服务端未返回原因" : err)}");
            return ok;
        }
        catch (Exception ex)
        {
            _log.Error($"执行异常：{cmd} — {ex.Message}");
            return false;
        }
    }

    /// <summary>读取活动配置（不需要选用户，全局配置）。</summary>
    public async Task<EventConfigDto?> LoadEventsAsync()
    {
        if (!IsLoggedIn) { _log.Error("尚未登录"); return null; }

        try
        {
            var cfg = await Api.GetEventsAsync();
            _log.Info($"活动配置已读取：{cfg.Banners.Count} 个活动，{cfg.ActiveBannerIds.Count} 个已开放，" +
                      $"偏移 {cfg.StartOffsetDays}/{cfg.EndOffsetDays} 天");
            return cfg;
        }
        catch (Exception ex)
        {
            _log.Error("读取活动配置失败：" + ex.Message);
            return null;
        }
    }

    /// <summary>保存活动配置：勾选的活动 + 时间偏移 + 强制开放的活动，服务端会直接写 db.json。</summary>
    public async Task<bool> SaveEventsAsync(
        List<int> activeBannerIds, int startOffsetDays, int endOffsetDays, List<int>? forceEventIds = null)
    {
        if (!IsLoggedIn) { _log.Error("尚未登录"); return false; }

        try
        {
            var (ok, err) = await Api.SaveEventsAsync(activeBannerIds, startOffsetDays, endOffsetDays, forceEventIds);
            if (ok)
                _log.Success($"活动配置已保存：{activeBannerIds.Count} 个 Banner、{forceEventIds?.Count ?? 0} 个强制活动，" +
                             $"偏移 {startOffsetDays}/{endOffsetDays} 天");
            else
                _log.Error("保存活动配置失败：" + (string.IsNullOrWhiteSpace(err) ? "服务端未返回原因" : err));
            return ok;
        }
        catch (Exception ex)
        {
            _log.Error("保存活动配置异常：" + ex.Message);
            return false;
        }
    }

    /// <summary>读取单人突袭状态（针对当前目标用户）。raidId=0 读当前生效期次。</summary>
    public async Task<SoloRaidConfigDto?> LoadSoloRaidAsync(int raidId = 0)
    {
        if (!IsLoggedIn) { _log.Error("尚未登录"); return null; }
        if (CurrentUser is null) { _log.Error("请先选择目标用户"); return null; }

        try
        {
            var cfg = await Api.GetSoloRaidAsync(CurrentUser.Id, raidId);
            _log.Info($"单人突袭状态已读取：Raid {cfg.RaidId}，已通关到第 {cfg.LastClearLevel} 档（共 {cfg.MaxLevel} 档）");
            return cfg;
        }
        catch (Exception ex)
        {
            _log.Error("读取单人突袭状态失败：" + ex.Message);
            return null;
        }
    }

    /// <summary>把服务端当前生效的单人突袭期次切成指定期（0 = 恢复自动取最新）。</summary>
    public async Task<bool> SelectSoloRaidAsync(int raidId)
    {
        if (!IsLoggedIn) { _log.Error("尚未登录"); return false; }

        try
        {
            var (ok, err) = await Api.SelectSoloRaidAsync(raidId);
            if (ok)
                _log.Success(raidId <= 0 ? "已恢复自动期次（取最新一期）" : $"已把当前期次切换为 Raid {raidId}");
            else
                _log.Error("切换期次失败：" + (string.IsNullOrWhiteSpace(err) ? "服务端未返回原因" : err));
            return ok;
        }
        catch (Exception ex)
        {
            _log.Error("切换期次异常：" + ex.Message);
            return false;
        }
    }

    /// <summary>把单人突袭挑战进度开到指定难度（含）。raidId=0 表示当前生效期次。</summary>
    public async Task<bool> UnlockSoloRaidAsync(int throughLevel, int raidId = 0)
    {
        if (!IsLoggedIn) { _log.Error("尚未登录"); return false; }
        if (CurrentUser is null) { _log.Error("请先选择目标用户"); return false; }

        try
        {
            var (ok, err) = await Api.UnlockSoloRaidAsync(CurrentUser.Id, throughLevel, raidId);
            if (ok)
                _log.Success(throughLevel <= 0
                    ? $"{CurrentUser.Display} 单人突袭已全部解锁（Raid {raidId}）"
                    : $"{CurrentUser.Display} 单人突袭挑战进度已开放到第 {throughLevel} 档（Raid {raidId}）");
            else
                _log.Error("开放挑战进度失败：" + (string.IsNullOrWhiteSpace(err) ? "服务端未返回原因" : err));
            return ok;
        }
        catch (Exception ex)
        {
            _log.Error("开放挑战进度异常：" + ex.Message);
            return false;
        }
    }
}
