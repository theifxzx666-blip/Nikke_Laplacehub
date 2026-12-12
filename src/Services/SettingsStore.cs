using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Laplacehub.Services;

/// <summary>本机保存的配置。密码用 DPAPI（当前用户域）加密后落盘，明文不写文件。</summary>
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
    public string BackgroundColor { get; set; } = "#1B1B1F";

    /// <summary>缓存有效期（天）。</summary>
    public int CacheDays { get; set; } = 7;

    /// <summary>是否在启动时自动预载入全部数据。</summary>
    public bool AutoPreload { get; set; } = true;
}

public static class SettingsStore
{
    private sealed class Dto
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
        public string BackgroundColor { get; set; } = "#1B1B1F";
        public int CacheDays { get; set; } = 7;
        public bool AutoPreload { get; set; } = true;
    }

    public static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Laplacehub");

    public static string FilePath => Path.Combine(Dir, "settings.json");

    public static GmSettings Load()
    {
        var s = new GmSettings();
        try
        {
            if (!File.Exists(FilePath)) return s;
            var dto = JsonSerializer.Deserialize<Dto>(File.ReadAllText(FilePath, Encoding.UTF8));
            if (dto == null) return s;

            s.BaseUrl = string.IsNullOrWhiteSpace(dto.BaseUrl) ? "https://localhost" : dto.BaseUrl;
            s.Username = dto.Username;
            s.Remember = dto.Remember;
            s.AutoConnect = dto.AutoConnect;
            s.LastUserId = dto.LastUserId;
            s.DbPath = dto.DbPath;
            s.MailSender = dto.MailSender;
            s.MailDays = dto.MailDays;
            s.SendByMail = dto.SendByMail;
            if (!string.IsNullOrWhiteSpace(dto.MailTitle)) s.MailTitle = dto.MailTitle;
            if (!string.IsNullOrWhiteSpace(dto.MailBody)) s.MailBody = dto.MailBody;

            s.Theme = dto.Theme;
            s.CollapsedGroups = dto.CollapsedGroups ?? new();
            s.BackgroundMode = dto.BackgroundMode;
            s.BackgroundImage = dto.BackgroundImage;
            s.BackgroundBlur = dto.BackgroundBlur;
            s.BackgroundDim = dto.BackgroundDim;
            s.BackgroundColor = dto.BackgroundColor;
            s.CacheDays = dto.CacheDays;
            s.AutoPreload = dto.AutoPreload;

            if (dto.Remember && !string.IsNullOrEmpty(dto.PasswordEnc))
                s.Password = Unprotect(dto.PasswordEnc);
        }
        catch
        {
            // 配置损坏时退回默认值，不阻塞启动
        }
        return s;
    }

    public static void Save(GmSettings s)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var dto = new Dto
            {
                BaseUrl = s.BaseUrl,
                Username = s.Username,
                Remember = s.Remember,
                AutoConnect = s.AutoConnect,
                LastUserId = s.LastUserId,
                DbPath = s.DbPath ?? "",
                MailSender = s.MailSender,
                MailTitle = s.MailTitle,
                MailBody = s.MailBody,
                MailDays = s.MailDays,
                SendByMail = s.SendByMail,
                Theme = s.Theme,
                CollapsedGroups = s.CollapsedGroups,
                BackgroundMode = s.BackgroundMode,
                BackgroundImage = s.BackgroundImage,
                BackgroundBlur = s.BackgroundBlur,
                BackgroundDim = s.BackgroundDim,
                BackgroundColor = s.BackgroundColor,
                CacheDays = s.CacheDays,
                AutoPreload = s.AutoPreload,
                // 未勾选「记住账密」时清空密码，避免残留
                PasswordEnc = s.Remember && !string.IsNullOrEmpty(s.Password) ? Protect(s.Password) : ""
            };
            File.WriteAllText(FilePath, JsonSerializer.Serialize(dto, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
        }
        catch
        {
            // 落盘失败不影响使用
        }
    }

    public static void Clear()
    {
        try
        {
            if (File.Exists(FilePath)) File.Delete(FilePath);
        }
        catch { /* ignore */ }
    }

    private static string Protect(string plain)
    {
        var raw = Encoding.UTF8.GetBytes(plain);
        var enc = ProtectedData.Protect(raw, null, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(enc);
    }

    private static string Unprotect(string b64)
    {
        var enc = Convert.FromBase64String(b64);
        var raw = ProtectedData.Unprotect(enc, null, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(raw);
    }
}
