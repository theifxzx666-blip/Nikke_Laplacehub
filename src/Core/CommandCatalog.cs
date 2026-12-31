namespace Laplacehub.Core;

/// <summary>
/// GM 命令目录。全部元数据来自 EpinelPS 服务端 <c>Commands/Handler/*.cs</c> 的
/// <c>ParameterDescriptor</c> 定义，参数顺序即 p2 的字段顺序。
/// 服务端新增命令时，只需在这里补一条。
/// </summary>
public static class CommandCatalog
{
    public const string CatItem = "道具";
    public const string CatChar = "角色";
    public const string CatStage = "关卡";
    public const string CatMail = "邮件";
    public const string CatAccount = "账号";
    public const string CatSystem = "系统";
    public const string CatArena = "竞技场";

    public static IReadOnlyList<GmCommand> All { get; } =
    [
        // ───────────────────────── 道具 ─────────────────────────
        new("add-item", "发放道具", "向目标用户背包添加指定道具", CatItem, true,
            [new(0, "itemId", "道具 ID", "可在「发道具」页查"), new(1, "quantity", "数量", "正整数")]),

        new("add-all-materials", "发放全部材料", "补齐所有材料（强化/升级素材等）", CatItem, true,
            [new(0, "amount", "每种数量", "留空默认 1", Optional: true, Default: "1")]),

        new("add-all-equipments", "发放全部装备", "补齐收藏品、消耗品与 T9 装备", CatItem, true,
            [
                new(0, "amount1", "收藏品数量", "留空默认 1", true, "1"),
                new(1, "amount2", "消耗品数量", "留空默认 1", true, "1"),
                new(2, "amount3", "T9 装备数量", "留空默认 1", true, "1"),
            ]),

        new("add-all-collections", "发放全部收藏品", "补齐所有未持有的收藏品", CatItem, true, []),

        new("add-all-costumes", "发放全部皮肤", "补齐所有未持有的角色皮肤", CatItem, true, []),

        // ───────────────────────── 角色 ─────────────────────────
        new("add-character", "添加角色", "向目标用户添加指定角色", CatChar, true,
            [new(0, "characterId", "角色 ID", "可在「发角色」页查")]),

        new("add-all-characters", "添加全部角色", "补齐所有未持有的角色（默认等级与技能）", CatChar, true, []),

        new("set-level", "设置角色等级", "把目标用户所有角色等级设为指定值", CatChar, true,
            [new(0, "level", "等级", "1 ~ 999")]),

        new("set-skill-level", "设置技能等级", "把目标用户所有角色技能等级设为指定值", CatChar, true,
            [new(0, "level", "技能等级", "1 ~ 10")]),

        new("set-core-level", "设置核心等级", "把目标用户角色核心等级设为指定值", CatChar, true,
            [new(0, "level", "核心等级", "0 ~ 11")]),

        new("set-all-bond-level", "设置好感等级", "把目标用户所有角色好感等级设为指定值", CatChar, true,
            [new(0, "bondLevel", "好感等级", "1 ~ 30")]),

        // ───────────────────────── 关卡 ─────────────────────────
        new("complete-stage", "通关指定关卡", "通关主线指定章节与关卡", CatStage, true,
            [new(0, "num1", "章节", "如 1"), new(1, "num2", "关卡", "如 4")]),

        new("complete-all-stages", "通关全部主线", "一次性通关所有主线关卡", CatStage, true, [],
            Dangerous: true),

        new("complete-all-event-stages", "通关全部活动关卡", "一次性通关所有活动关卡", CatStage, true, []),

        new("skip-tower", "跳过无限塔层数", "指定塔与层数直接跳过", CatStage, true,
            [
                new(0, "tower", "塔编号", "1 Elysion / 2 Misslis / 3 Tetra / 4 Pilgrim / 5 Tribe"),
                new(1, "floor", "层数", "如 234"),
            ]),

        new("finish-all-tutorials", "完成全部教程", "跳过所有新手教程", CatStage, true, []),

        new("unlock-all-subquest-messages", "解锁全部支线讯息", "解锁所有支线消息与对话", CatStage, true, []),

        // ───────────────────────── 邮件 ─────────────────────────
        new("send-mail", "发送邮件", "向目标用户发送带附件的邮件", CatMail, true,
            [
                new(0, "senderId", "发件人 ID", "系统邮件用 99", Default: "99"),
                new(1, "title", "标题", "", Default: "GM 补发"),
                new(2, "content", "正文", "", Default: "管理员发放的物品，请在邮箱领取。"),
                new(3, "validDays", "有效天数", "如 30", Default: "30"),
                new(4, "attachments", "附件", "格式 type-id-count，逗号分隔", Optional: true),
            ],
            PipeDelimited: true,
            Note: "p2 用管道分隔；附件格式形如 5-10001-10,5-10002-5"),

        // ───────────────────────── 账号 ─────────────────────────
        new("reg-user", "注册账号", "在服务端数据库注册新账号", CatAccount, false,
            [new(0, "email", "邮箱", ""), new(1, "password", "密码", "")]),

        new("remove-user", "删除用户", "从数据库中移除目标用户（不可恢复）", CatAccount, true, [],
            Dangerous: true),

        new("select-user", "切换当前用户", "把服务端 CLI 的当前用户切到指定 ID", CatAccount, false,
            [new(0, "userId", "用户 ID", "")]),

        new("show-users", "列出全部用户", "输出数据库中的所有用户", CatAccount, false, []),

        // ───────────────────────── 竞技场 ─────────────────────────
        new("arena-final-settle", "模拟冠军决赛", "立即模拟当前用户的冠军竞技场总决赛并生成战报", CatArena, true, [],
            Note: "服务端别名 final-settle"),

        new("arena-final-reset", "重置冠军决赛", "清除冠军竞技场总决赛战报，回到未开战状态", CatArena, true, [],
            Dangerous: true, Note: "服务端别名 final-reset"),

        // ───────────────────────── 系统 ─────────────────────────
        new("reload-db", "重载数据库", "让服务端从 db.json 重新载入（改存档后必执行）", CatSystem, false, []),

        new("update-server", "更新服务端", "触发 Git 更新检查与更新", CatSystem, false, [],
            Dangerous: true),

        new("sick-pulls", "切换抽卡模式", "开启/关闭全角色等概率抽卡", CatSystem, true, []),

        new("help", "查看命令帮助", "输出服务端命令说明", CatSystem, false,
            [new(0, "commandName", "命令名", "留空列出全部", Optional: true)]),

        new("add-locale", "导入本地化文件", "把已解密的 Locale_*.lsc 目录加入服务端本地化表", CatSystem, false,
            [new(0, "localedir", "目录", "含已解密 Locale_*.lsc 的文件夹")],
            Note: "服务端从该目录读取活动/Boss 等名称翻译"),

        new("exit", "关闭服务端控制台", "退出服务端 CLI（可能影响正在运行的服务）", CatSystem, false, [],
            Dangerous: true),
    ];

    public static IReadOnlyList<string> Categories { get; } =
        [CatItem, CatChar, CatStage, CatMail, CatArena, CatAccount, CatSystem];

    public static GmCommand? Find(string name) =>
        All.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>一键预设：按顺序串行执行多条命令。</summary>
public sealed record GmPreset(string Title, string Description, PresetStep[] Steps);

/// <summary>预设中的一步。<see cref="P2"/> 为空表示该命令不需要参数。</summary>
public sealed record PresetStep(string Command, string P2 = "")
{
    public string Display => string.IsNullOrEmpty(P2) ? Command : $"{Command} {P2}";
}

public static class PresetCatalog
{
    public static IReadOnlyList<GmPreset> All { get; } =
    [
        new("补给全套", "材料 + 装备 + 收藏品 + 皮肤，一次补齐",
        [
            new("add-all-materials", "99"),
            new("add-all-equipments", "10 10 10"),
            new("add-all-collections"),
            new("add-all-costumes"),
        ]),

        new("角色拉满", "等级 999 / 技能 10 / 核心 11 / 好感 30",
        [
            new("set-level", "999"),
            new("set-skill-level", "10"),
            new("set-core-level", "11"),
            new("set-all-bond-level", "30"),
        ]),

        new("全角色补全", "补齐所有未持有的角色",
        [
            new("add-all-characters"),
        ]),

        new("进度全通", "主线 + 活动 + 教程 + 支线讯息",
        [
            new("complete-all-stages"),
            new("complete-all-event-stages"),
            new("finish-all-tutorials"),
            new("unlock-all-subquest-messages"),
        ]),
    ];
}
