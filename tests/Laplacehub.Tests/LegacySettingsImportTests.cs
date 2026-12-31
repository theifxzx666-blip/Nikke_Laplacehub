using Laplacehub.Core;

namespace Laplacehub.Tests;

public class LegacySettingsImportTests
{
    [Fact]
    public void Apply_MapsLegacySettingsIntoConfig()
    {
        const string json = """
        {
          "BaseUrl": "https://127.0.0.1",
          "Username": "admin",
          "PasswordEnc": "QUJD",
          "Remember": true,
          "AutoConnect": true,
          "LastUserId": 12345,
          "DbPath": "D:\\save\\db.json",
          "MailSender": 7,
          "MailTitle": "补发",
          "MailBody": "请领取",
          "MailDays": 14,
          "SendByMail": true,
          "Theme": "Light",
          "CollapsedGroups": ["a", "b"],
          "BackgroundMode": "image",
          "BackgroundImage": "C:\\bg.png",
          "BackgroundBlur": 22.4,
          "BackgroundDim": 50,
          "BackgroundColor": "#101010",
          "CacheDays": 3,
          "AutoPreload": false
        }
        """;

        var cfg = new AppConfig();
        var n = LegacySettingsImport.Apply(cfg, json);

        Assert.True(n > 0);
        Assert.Equal("https://127.0.0.1", cfg.BaseUrl);
        Assert.Equal("admin", cfg.GmUser);
        Assert.True(cfg.GmRemember);
        Assert.Equal("QUJD", cfg.GmPassword);
        Assert.True(cfg.GmAutoConnect);
        Assert.Equal(12345UL, cfg.GmLastUserId);
        Assert.Equal("D:\\save\\db.json", cfg.DbPathOverride);
        Assert.Equal(7, cfg.MailSender);
        Assert.Equal(14, cfg.MailDays);
        Assert.True(cfg.SendByMail);
        Assert.Equal("light", cfg.ThemeMode);
        Assert.Equal(new[] { "a", "b" }, cfg.CollapsedGroups);
        Assert.Equal("image", cfg.BackgroundMode);
        Assert.Equal("C:\\bg.png", cfg.BackgroundImage);
        Assert.Equal(22, cfg.BackgroundBlur);
        Assert.Equal(50, cfg.BackgroundDim);
        Assert.Equal(3, cfg.CacheDays);
        Assert.False(cfg.AutoPreload);
    }

    [Fact]
    public void Apply_NotRemember_ClearsPassword()
    {
        var cfg = new AppConfig { GmPassword = "OLD", GmRemember = true };
        LegacySettingsImport.Apply(cfg, """{"Username":"u","Remember":false,"PasswordEnc":"QUJD"}""");
        Assert.False(cfg.GmRemember);
        Assert.Equal("", cfg.GmPassword);
    }

    [Fact]
    public void Normalize_UnknownValuesFallBack()
    {
        Assert.Equal("system", LegacySettingsImport.NormalizeMode("cover"));
        Assert.Equal("system", LegacySettingsImport.NormalizeMode(null));
        Assert.Equal("dark", LegacySettingsImport.NormalizeTheme("Dark"));
        Assert.Equal("light", LegacySettingsImport.NormalizeTheme("LIGHT"));
        Assert.Equal("system", LegacySettingsImport.NormalizeTheme("System"));
    }

    [Fact]
    public void BrokenJson_ReturnsZeroAndLeavesConfig()
    {
        var cfg = new AppConfig { GmUser = "keep" };
        Assert.Equal(0, LegacySettingsImport.Apply(cfg, "{ not json"));
        Assert.Equal("keep", cfg.GmUser);
    }
}
