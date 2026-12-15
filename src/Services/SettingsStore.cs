using System.Security.Cryptography;
using System.Text;
using Laplacehub.Core;

namespace Laplacehub.Services;

/// <summary>GM/外观设置的内存视图。存储已并入统一配置（config v5），本类不再单独落盘。</summary>
public sealed class GmSettings
{
    public string BaseUrl { get; set; } = "https://localhost";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public bool Remember { get; set; }
    public bool AutoConnect { get; set; }

    /// <summary>上次选中的目标用户 ID，用于重启后自动恢复。</summary>
    public ulong LastUserId { get; set; }

    /// <summary>服务端 db.json 的本地路径（只读，用于显示持有数量与备份）。</summary>
    public string DbPath { get; set; } = "";

    // 邮件发奖的默认参数
    public int MailSender { get; set; } = 99;
    public string MailTitle { get; set; } = "GM 补发";
    public string MailBody { get; set; } = "管理员发放的物品，请在邮箱领取。";
    public int MailDays { get; set; } = 30;

    /// <summary>上次是否勾了「通过邮件发放」，下次打开发放页沿用。</summary>
    public bool SendByMail { get; set; }

    // ───────────── 外观 ─────────────
    /// <summary>主题：Dark / Light。</summary>
    public string Theme { get; set; } = "Dark";
    public List<string> CollapsedGroups { get; set; } = new();

    /// <summary>背景模式：system（系统 Mica）/ image（自定义图片）/ solid（纯色）。</summary>
    public string BackgroundMode { get; set; } = "system";

    /// <summary>自定义背景图路径（复制到配置目录后的路径）。</summary>
    public string BackgroundImage { get; set; } = "";

    /// <summary>背景模糊半径 0~40。</summary>
    public double BackgroundBlur { get; set; } = 18;

    /// <summary>背景暗化 0~80（百分比）。</summary>
    public double BackgroundDim { get; set; } = 45;

    /// <summary>纯色背景（#RRGGBB）。</summary>
    public string BackgroundColor { get; set; } = Laplacehub.Services.ThemeService.DefaultSolidBackground;

    /// <summary>缓存有效期（天）。</summary>
    public int CacheDays { get; set; } = 7;

    /// <summary>是否在启动时自动预载入全部数据。</summary>
    public bool AutoPreload { get; set; } = true;
}

/// <summary>
/// 设置的读写门面：统一落到 `Laplacehub.json`（config v5）。
/// 首次加载时把旧的 `settings.json` 并入，然后改名为 `settings.json.imported-*` 留档。
/// 对页面仍暴露 GmSettings，避免一次性改 13 个调用点。
/// </summary>
public static class SettingsStore
{
    public static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Laplacehub");

    /// <summary>一次性导入的结果（供 LogService 初始化后补记一条日志）。</summary>
    public static string? LastImportNote { get; private set; }

    /// <summary>旧设置文件路径；只用于一次性导入与排障显示。</summary>
    public static string FilePath => Path.Combine(Dir, "settings.json");

    public static GmSettings Load()
    {
        var cfg = ConfigStore.Load() ?? new AppConfig();
        ImportLegacyOnce(cfg);
        return Map(cfg);
    }

    public static void Save(GmSettings s)
    {
        var cfg = ConfigStore.Load() ?? new AppConfig();
        LegacySettingsImport.Apply(cfg, s);
        ConfigStore.Save(cfg);
    }

    /// <summary>忘记账号：只清 GM 凭据，其它设置保留。</summary>
    public static void Clear()
    {
        var cfg = ConfigStore.Load() ?? new AppConfig();
        cfg.GmUser = "";
        cfg.GmPassword = "";
        cfg.GmRemember = false;
        ConfigStore.Save(cfg);
    }

    static void ImportLegacyOnce(AppConfig cfg)
    {
        if (!File.Exists(FilePath)) return;

        try
        {
            var json = File.ReadAllText(FilePath, Encoding.UTF8);
            var n = LegacySettingsImport.Apply(cfg, json);
            if (n <= 0) return;

            ConfigStore.Save(cfg);

            var backup = Path.Combine(Dir, $"settings.json.imported-{DateTime.Now:yyyyMMddHHmmss}");
            File.Move(FilePath, backup);
            LastImportNote = $"settings.json 已并入配置（{n} 项），原文件备份为 {Path.GetFileName(backup)}";
        }
        catch (Exception ex)
        {
            AppServices.Log?.Warn("settings.json 合并失败，保留原文件：" + ex.Message);
        }
    }

    static GmSettings Map(AppConfig cfg)
    {
        var s = new GmSettings
        {
            BaseUrl = string.IsNullOrWhiteSpace(cfg.BaseUrl) ? "https://localhost" : cfg.BaseUrl,
            Username = cfg.GmUser,
            Remember = cfg.GmRemember,
            AutoConnect = cfg.GmAutoConnect,
            LastUserId = cfg.GmLastUserId,
            DbPath = cfg.DbPathOverride ?? "",
            MailSender = cfg.MailSender,
            MailTitle = cfg.MailTitle,
            MailBody = cfg.MailBody,
            MailDays = cfg.MailDays,
            SendByMail = cfg.SendByMail,
            Theme = cfg.ThemeMode?.ToLowerInvariant() switch
            {
                "light" => ThemeService.Light,
                "system" => ThemeService.System,
                _ => ThemeService.Dark
            },
            CollapsedGroups = cfg.CollapsedGroups ?? new(),
            BackgroundMode = LegacySettingsImport.NormalizeMode(cfg.BackgroundMode),
            BackgroundImage = cfg.BackgroundImage ?? "",
            BackgroundBlur = cfg.BackgroundBlur,
            BackgroundDim = cfg.BackgroundDim,
            BackgroundColor = cfg.BackgroundColor,
            CacheDays = cfg.CacheDays,
            AutoPreload = cfg.AutoPreload
        };

        if (s.Remember && !string.IsNullOrWhiteSpace(cfg.GmPassword))
        {
            try { s.Password = Unprotect(cfg.GmPassword); }
            catch (Exception ex) { AppServices.Log?.Warn("读取保存的 GM 密码失败：" + ex.Message); }
        }

        return s;
    }

    static string Unprotect(string b64)
    {
        var enc = Convert.FromBase64String(b64);
        var raw = ProtectedData.Unprotect(enc, null, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(raw);
    }
}
