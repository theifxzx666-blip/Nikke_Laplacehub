using System.Windows;
using System.Security.Cryptography;
using System.Text;
using Laplacehub.Core;
using Laplacehub.Services;
using Wpf.Ui.Controls;

namespace Laplacehub.Views;

public partial class LoginWindow : FluentWindow
{
    public LoginWindow(string? initialMessage = null)
    {
        InitializeComponent();

        // 拿不到 Mica 的设备上必须换成实色底，否则登录窗就是一片白
        BackdropService.Apply(this);

        if (!string.IsNullOrWhiteSpace(initialMessage))
            Status.Text = initialMessage;

        var s = AppServices.Settings;
        TxtUrl.Text = s.BaseUrl;
        TxtUser.Text = s.Username;
        TxtPass.Password = s.Password;
        ChkRemember.IsChecked = s.Remember;
        ChkAuto.IsChecked = s.AutoConnect;

        Loaded += (_, _) =>
        {
            if (string.IsNullOrEmpty(TxtUser.Text)) TxtUser.Focus();
            else if (string.IsNullOrEmpty(TxtPass.Password)) TxtPass.Focus();
            else BtnLogin.Focus();

            // 验收：LH_WINDOW_SHOT=<png> 时截图退出（深浅色排版验收用）
            UiShot.Arm(this);
        };
    }

    /// <summary>以模态方式打开登录窗；成功返回 true。</summary>
    public static bool ShowAndLogin(Window? owner = null, string? hint = null)
    {
        var w = new LoginWindow(hint);
        if (owner is not null && owner.IsVisible) w.Owner = owner;
        return w.ShowDialog() == true;
    }

    /// <summary>
    /// 静默自动登录（启动时用）。失败返回 false，不弹任何界面。
    /// 只有在「记住账密 + 自动登录」都开启且账号密码齐全时才会真正发起请求。
    /// </summary>
    public static async Task<(bool Ok, string Message)> TryAutoLoginAsync()
    {
        var s = AppServices.Settings;
        if (!s.AutoConnect || !s.Remember) return (false, "");
        if (string.IsNullOrWhiteSpace(s.Username) || string.IsNullOrEmpty(s.Password)) return (false, "");

        try
        {
            var (ok, msg) = await AppServices.Session.LoginAsync(s.BaseUrl, s.Username, s.Password, s.LastUserId);
            if (ok)
            {
                AppServices.Log.Info("自动登录成功");
                return (true, "");
            }

            AppServices.Log.Warn("自动登录失败：" + msg);
            return (false, $"自动登录失败：{msg}（服务端可能未启动）");
        }
        catch (Exception ex)
        {
            AppServices.Log.Warn("自动登录异常：" + ex.Message);
            return (false, "自动登录失败：无法连接服务端，请确认服务端已启动");
        }
    }

    private async void BtnLogin_Click(object sender, RoutedEventArgs e)
    {
        string url = string.IsNullOrWhiteSpace(TxtUrl.Text) ? "https://localhost" : TxtUrl.Text.Trim();
        string user = TxtUser.Text.Trim();
        string pass = TxtPass.Password;

        if (user.Length == 0)
        {
            Status.Text = "请填写账号";
            TxtUser.Focus();
            return;
        }

        SetBusy(true, "正在连接…");

        try
        {
            var s = AppServices.Settings;
            var (ok, msg) = await AppServices.Session.LoginAsync(url, user, pass, s.LastUserId);

            if (!ok)
            {
                SetBusy(false, "登录失败：" + msg);
                TxtPass.SelectAll();
                TxtPass.Focus();
                return;
            }

            // 记住配置
            s.BaseUrl = url;
            s.Username = user;
            s.Password = pass;
            s.Remember = ChkRemember.IsChecked == true;
            s.AutoConnect = ChkAuto.IsChecked == true;

            if (AppServices.Session.CurrentUser is not null)
                s.LastUserId = AppServices.Session.CurrentUser.Id;

            SettingsStore.Save(s);

            // GM 凭据同时写入 Laplacehub.json；密码用 DPAPI 加密，不落明文
            try
            {
                var cfg = ConfigStore.Load() ?? new AppConfig();
                bool remember = ChkRemember.IsChecked == true;
                cfg.GmUser = remember ? user : "";
                cfg.GmRemember = remember;
                cfg.GmPassword = remember && pass.Length > 0
                    ? Convert.ToBase64String(ProtectedData.Protect(
                        Encoding.UTF8.GetBytes(pass), null, DataProtectionScope.CurrentUser))
                    : "";
                ConfigStore.Save(cfg);
            }
            catch { /* 凭据写失败不阻断登录 */ }

            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            SetBusy(false, "连接异常：" + ex.Message);
        }
    }

    private void SetBusy(bool busy, string message)
    {
        Busy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        BtnLogin.IsEnabled = !busy;
        Status.Text = message;
    }
}
