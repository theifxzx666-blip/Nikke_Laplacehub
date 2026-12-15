namespace Laplacehub.Core;

/// <summary>状态色调。用 RGB 分量而不是 WPF Brush：Core 不引 UI，映射本身可以直接单测。</summary>
public readonly record struct StatusTone(byte R, byte G, byte B)
{
    public static readonly StatusTone Ok = new(76, 200, 120);
    public static readonly StatusTone Warn = new(226, 184, 86);
    public static readonly StatusTone Bad = new(214, 84, 84);
    public static readonly StatusTone Muted = new(138, 143, 152);
}

/// <summary>一处状态在界面上的表现：文案 + 色调。</summary>
public readonly record struct StatusChip(string Text, StatusTone Tone);

/// <summary>
/// 按钮的语义分组。12-13 反馈的原话是「单页按钮过多、无场景分组、颜色几乎一致，
/// 用户不知道先点哪个」——所以按钮必须先答「这是什么性质的动作」，再决定长什么样：
///   <see cref="Primary"/> 当前状态唯一该点的（实心主色，一屏最多一个）
///   <see cref="Repair"/>  校验 / 修复 / 回滚（次样式描边按钮）
///   <see cref="Quiet"/>   重装 / 清缓存 / 导入这类低频或破坏性动作（文字按钮，不抢视线）
/// </summary>
public enum StatusActionKind
{
    Primary,
    Repair,
    Quiet,
    /// <summary>内联文字按钮：只给失败现场必须看得见的那一两个（如「复制诊断」）。</summary>
    Ghost
}

/// <summary>状态对应的可执行动作。<see cref="Key"/> 由页面派发到具体执行函数。</summary>
public readonly record struct StatusAction(string Text, StatusActionKind Kind, string Key)
{
    /// <summary>兼容旧口径：是否为该状态的主操作。</summary>
    public bool Primary => Kind == StatusActionKind.Primary;
}

/// <summary>
/// 状态 → 文案 / 色调 / 可执行动作的唯一映射点。
/// 页面只负责「把 chip 画出来、把 action 挂上事件」，不再自己写 switch：
/// 这样文案回归和「某状态下该给哪个按钮」都能被单测钉住。
/// </summary>
public static class StatusPresenter
{
    /// <summary>「重新检查」，由页面转给 CheckClientAsync(false)。</summary>
    public const string KeyRetry = "retry";

    // ── 客户端 ───────────────────────────────────────────────

    /// <summary>左列表的短标签（InSync 显示「已是最新」）。</summary>
    public static StatusChip ClientListItem(ClientStatus status) => status switch
    {
        ClientStatus.InSync => new("已是最新", StatusTone.Ok),
        ClientStatus.UpdateAvailable => new("需更新", StatusTone.Warn),
        ClientStatus.NeedsRepair => new("需修复", StatusTone.Warn),
        ClientStatus.ClientNewer => new("过新", StatusTone.Bad),
        ClientStatus.Unknown => new("检查失败", StatusTone.Bad),
        _ => new("未安装", StatusTone.Bad)
    };

    /// <summary>右面板标题里的 chip（InSync 显示「已安装」，与列表标签不同）。</summary>
    public static StatusChip ClientPanelChip(ClientStatus? status) => status switch
    {
        ClientStatus.InSync => new("已安装", StatusTone.Ok),
        ClientStatus.UpdateAvailable => new("需更新", StatusTone.Warn),
        ClientStatus.NeedsRepair => new("需修复", StatusTone.Warn),
        ClientStatus.ClientNewer => new("客户端过新", StatusTone.Bad),
        ClientStatus.Unknown => new("检查失败", StatusTone.Bad),
        _ => new("未安装", StatusTone.Bad)
    };

    /// <summary>客户端是否装过（打过补丁的前提）。</summary>
    public static bool IsClientInstalled(ClientStatus status) => status
        is ClientStatus.InSync
        or ClientStatus.UpdateAvailable
        or ClientStatus.NeedsRepair
        or ClientStatus.ClientNewer;

    /// <summary>该状态下可做的客户端操作，按「主操作 → 修复 → 低频」分组，第一个是主按钮。</summary>
    public static IReadOnlyList<StatusAction> ClientActions(ClientStatus status, int issueCount, string targetVersion)
        => status switch
        {
            ClientStatus.Unknown => [new("重试检查", StatusActionKind.Primary, KeyRetry)],
            ClientStatus.NotInstalled => [new("安装客户端 · 约 830 MB", StatusActionKind.Primary, "install")],
            ClientStatus.UpdateAvailable =>
            [
                new("更新 · 约 36 MB", StatusActionKind.Primary, "update"),
                new("校验并修复", StatusActionKind.Repair, "verify")
            ],
            // 需修复：只留一个入口（「修复」本身就会先校验），不再同时摆「校验并修复」。
            ClientStatus.NeedsRepair =>
            [
                new($"修复 · {issueCount} 个文件", StatusActionKind.Primary, "repair")
            ],
            ClientStatus.ClientNewer => [new($"回滚到 {targetVersion} · 整包", StatusActionKind.Primary, "rollback")],

            // 已同步：没有「该做的动作」，主位故意空着；校验与重新检查都是描边（≤2 描边），
            // 低频与危险动作（回滚 / 重装 / 清缓存）才进「更多」菜单。
            _ =>
            [
                new("校验并修复", StatusActionKind.Repair, "verify"),
                new("重新检查", StatusActionKind.Repair, KeyRetry)
            ]
        };

    /// <summary>
    /// 左列表用的短文案：260 宽的列表放不下「外部安装（可接管）」，会把组件名挤成「EpinelP…」。
    /// 只压超过 4 个字的固定文案，不做截断（截断会切掉语义）；面板 §1 仍用全称。
    /// </summary>
    public static string ShortChip(string text) => text switch
    {
        "外部安装（可接管）" => "可接管",
        "由工作台安装（已自动接管）" => "已安装",
        "尚未发布新版本" => "未发布",
        "客户端过新" => "过新",
        _ => text
    };

    /// <summary>右面板首行日志文案。</summary>
    public static string ClientLogLine(ClientState? st)
    {
        if (st is null) return "[UPD-5000] 等待检查";
        if (st.Status == ClientStatus.NotInstalled) return "[UPD-0000] 私服客户端未安装";
        if (st.Error is { Length: > 0 } err) return "[UPD-5000] " + err;
        return st.Status switch
        {
            ClientStatus.UpdateAvailable => "[UPD-5020] 发现新版本，按 delta/base 选择更新",
            ClientStatus.NeedsRepair => $"[UPD-5020] 校验发现 {st.IssueCount} 个缺/坏文件",
            ClientStatus.ClientNewer => $"[UPD-5020] 本地 {st.LocalVersion} 比私服新，多半是官服启动器带上来的，回滚才能进",
            _ => "[UPD-0000] 客户端状态正常"
        };
    }

    // ── 服务端包 ─────────────────────────────────────────────

    /// <summary>服务端包状态。注意「未安装」在服务端是黄色（可装），跟客户端的红色（装不上）不同。</summary>
    public static StatusChip ServerPackage(ServerPackageStatus status) => status switch
    {
        ServerPackageStatus.Installed => new("已安装", StatusTone.Ok),
        ServerPackageStatus.UpdateAvailable => new("可更新", StatusTone.Warn),
        ServerPackageStatus.Unknown => new("检查失败", StatusTone.Bad),
        _ => new("未安装", StatusTone.Warn)
    };

    /// <summary>服务端安装形态（面板标题 chip）。</summary>
    public static StatusChip ServerInstallState(bool installed, bool managed) =>
        !installed ? new("未安装", StatusTone.Bad)
        : managed ? new("由工作台安装（已自动接管）", StatusTone.Ok)
        : new("外部安装（可接管）", StatusTone.Warn);

    /// <summary>上游版本比对结果。</summary>
    public static StatusChip ServerUpstream(bool hasUpdate) =>
        hasUpdate ? new("可更新", StatusTone.Warn) : new("已是最新", StatusTone.Ok);
}
