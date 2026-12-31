using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Laplacehub.Core;

/// <summary>
/// 把旧的 `settings.json`（GmSettings DTO）并入统一配置。
/// 解析与合并都是纯函数，便于单测；落盘/备份由 <see cref="SettingsStore"/> 负责。
/// </summary>
public static class LegacySettingsImport
{
    sealed class Dto
    {
        public string BaseUrl { get; set; } = "https://localhost";
        public string Username { get; set; } = "";
        public string PasswordEnc { get; set; } = "";
        public bool Remember { get; set; }
        public bool AutoConnect { get; set; }
        public ulong LastUserId { get; set; }
        public string DbPath { get; set; } = "";
        public int MailSender { get; set; } = 99;
        public string MailTitle { get; set; } = "GM 补发";
        public string MailBody { get; set; } = "管理员发放的物品，请在邮箱领取。";
        public int MailDays { get; set; } = 30;
        public bool SendByMail { get; set; }
        public string Theme { get; set; } = "Dark";
        public List<string> CollapsedGroups { get; set; } = new();
        public string BackgroundMode { get; set; } = "system";
        public string BackgroundImage { get; set; } = "";
        public double BackgroundBlur { get; set; } = 18;
        public double BackgroundDim { get; set; } = 45;
        public string BackgroundColor { get; set; } = Laplacehub.Services.ThemeService.DefaultSolidBackground;
        public int CacheDays { get; set; } = 7;
        public bool AutoPreload { get; set; } = true;
    }

    static bool TryParse(string json, out Dto? dto)
    {
        try
        {
            dto = JsonSerializer.Deserialize<Dto>(json);
            return dto is not null;
        }
        catch { dto = null; return false; }
    }

    /// <summary>把旧设置应用到统一配置；返回实际改动的项数（用于日志）。</summary>
    public static int Apply(AppConfig cfg, string json)
    {
        if (!TryParse(json, out var dto) || dto is null) return 0;

        cfg.BaseUrl = string.IsNullOrWhiteSpace(dto.BaseUrl) ? "https://localhost" : dto.BaseUrl;
        cfg.GmAutoConnect = dto.AutoConnect;
        cfg.GmLastUserId = dto.LastUserId;
        cfg.DbPathOverride = dto.DbPath ?? "";
        cfg.MailSender = dto.MailSender;
        cfg.MailTitle = string.IsNullOrWhiteSpace(dto.MailTitle) ? cfg.MailTitle : dto.MailTitle;
        cfg.MailBody = string.IsNullOrWhiteSpace(dto.MailBody) ? cfg.MailBody : dto.MailBody;
        cfg.MailDays = dto.MailDays;
        cfg.SendByMail = dto.SendByMail;

        cfg.ThemeMode = NormalizeTheme(dto.Theme);
        cfg.CollapsedGroups = dto.CollapsedGroups ?? new();
        cfg.BackgroundMode = NormalizeMode(dto.BackgroundMode);
        cfg.BackgroundImage = dto.BackgroundImage ?? "";
        cfg.BackgroundBlur = (int)Math.Round(Math.Clamp(dto.BackgroundBlur, 0, 40));
        cfg.BackgroundDim = (int)Math.Round(Math.Clamp(dto.BackgroundDim, 0, 80));
        cfg.BackgroundColor = string.IsNullOrWhiteSpace(dto.BackgroundColor) ? cfg.BackgroundColor : dto.BackgroundColor;
        cfg.CacheDays = Math.Clamp(dto.CacheDays, 1, 365);
        cfg.AutoPreload = dto.AutoPreload;

        cfg.GmUser = dto.Username ?? "";
        cfg.GmRemember = dto.Remember;
        cfg.GmPassword = dto.Remember && !string.IsNullOrEmpty(dto.PasswordEnc)
            ? dto.PasswordEnc
            : "";

        return 18;
    }

    /// <summary>同 <see cref="Apply"/>，但直接吃内存对象（SettingsStore.Save 用）。</summary>
    public static int Apply(AppConfig cfg, Laplacehub.Services.GmSettings s)
    {
        cfg.BaseUrl = string.IsNullOrWhiteSpace(s.BaseUrl) ? "https://localhost" : s.BaseUrl;
        cfg.GmAutoConnect = s.AutoConnect;
        cfg.GmLastUserId = s.LastUserId;
        cfg.DbPathOverride = s.DbPath ?? "";
        cfg.MailSender = s.MailSender;
        cfg.MailTitle = s.MailTitle;
        cfg.MailBody = s.MailBody;
        cfg.MailDays = s.MailDays;
        cfg.SendByMail = s.SendByMail;
        cfg.ThemeMode = NormalizeTheme(s.Theme);
        cfg.CollapsedGroups = s.CollapsedGroups ?? new();
        cfg.BackgroundMode = NormalizeMode(s.BackgroundMode);
        cfg.BackgroundImage = s.BackgroundImage ?? "";
        cfg.BackgroundBlur = (int)Math.Round(Math.Clamp(s.BackgroundBlur, 0, 40));
        cfg.BackgroundDim = (int)Math.Round(Math.Clamp(s.BackgroundDim, 0, 80));
        cfg.BackgroundColor = string.IsNullOrWhiteSpace(s.BackgroundColor) ? cfg.BackgroundColor : s.BackgroundColor;
        cfg.CacheDays = Math.Clamp(s.CacheDays, 1, 365);
        cfg.AutoPreload = s.AutoPreload;

        cfg.GmUser = s.Username ?? "";
        cfg.GmRemember = s.Remember;
        cfg.GmPassword = s.Remember && !string.IsNullOrEmpty(s.Password)
            ? Protect(s.Password)
            : "";
        return 18;
    }

    public static string NormalizeTheme(string? theme)
        => theme?.ToLowerInvariant() switch
        {
            "light" => "light",
            "system" => "system",
            _ => "dark"
        };

    public static string NormalizeMode(string? mode) => mode?.ToLowerInvariant() switch
    {
        "image" => "image",
        "solid" => "solid",
        "system" => "system",
        _ => "system"
    };

    static string Protect(string plain)
    {
        var raw = Encoding.UTF8.GetBytes(plain);
        var enc = ProtectedData.Protect(raw, null, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(enc);
    }
}
