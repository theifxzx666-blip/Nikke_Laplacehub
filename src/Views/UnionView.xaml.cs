using System.Windows;
using System.Windows.Controls;
using Laplacehub.Core;
using Laplacehub.Data;

namespace Laplacehub.Views;

public partial class UnionView : UserControl
{
    public UnionView()
    {
        InitializeComponent();
        Loaded += (_, _) => RefreshStatus();
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true) RefreshStatus();
        };
    }

    private string? DbPath
    {
        get
        {
            // 设置里存过就用它；否则让 ArchiveService 再快速探一次（扫盘交给启动时的后台任务）
            if (AppServices.Archive.DbPath is null)
                AppServices.Archive.Locate(string.IsNullOrWhiteSpace(AppServices.Settings.DbPath) ? null : AppServices.Settings.DbPath, scanDrives: false);
            return AppServices.Archive.DbPath ?? AppServices.Settings.DbPath;
        }
    }

    private ulong UserId
    {
        get
        {
            if (AppServices.Session.CurrentUser is { } u && u.Id > 0)
                return u.Id;
            return AppServices.Settings.LastUserId > 0 ? (ulong)AppServices.Settings.LastUserId : 0;
        }
    }

    private void Append(string line)
        => TxtLog.Text = $"[{DateTime.Now:HH:mm:ss}] {line}{Environment.NewLine}{TxtLog.Text}";

    private void RefreshStatus()
    {
        string? db = DbPath;
        ulong uid = UserId;

        if (uid == 0 || db is null)
        {
            TxtName.Text = uid == 0 ? "未登录" : "—";
            TxtGsn.Text = "-";
            TxtMembers.Text = "-";
            TxtBinding.Text = "-";
            TxtRange.Text = "-";
            TxtDb.Text = db ?? "未定位到 db.json";
            TxtMeta.Text = $"用户ID {uid} · {DateTime.Now:HH:mm:ss}";
            return;
        }

        UnionSnapshot s = UnionService.Read(db, uid);

        TxtDb.Text = s.DbPath;
        TxtName.Text = s.GuildExists ? $"{s.Name}（徽章 {s.Emblem}，语言 {s.Locale}）" : "—";
        TxtGsn.Text = s.GuildExists ? $"{s.Gsn} / Lv.{s.Grade}" : "—";
        TxtMembers.Text = s.GuildExists ? $"{s.MemberCount} 人 / {s.MyRoleText}" : "—";
        TxtBinding.Text = s.BoundGsn > 0
            ? $"已绑定 {s.BoundGsn}" + (s.GuildExists ? "" : "（但 Guilds 里不存在）")
            : "未绑定（客户端会显示创建联盟页）";
        TxtRange.Text = $"{s.ShootingRangeCount} 条";

        string mtime = "—";
        try
        {
            if (File.Exists(db))
                mtime = File.GetLastWriteTime(db).ToString("HH:mm:ss");
        }
        catch { /* 忽略 */ }

        TxtMeta.Text = $"用户ID {uid} · 读取于 {DateTime.Now:HH:mm:ss} · db.json 修改于 {mtime}";

        if (!string.IsNullOrEmpty(s.Error))
            Append("读取存档：" + s.Error);
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        RefreshStatus();
        Append("已重新读取存档");
    }

    private void Unbind_Click(object sender, RoutedEventArgs e)
    {
        string? db = DbPath;
        ulong uid = UserId;
        if (uid == 0 || db is null)
        {
            Append("未登录或未定位到存档，无法操作");
            return;
        }

        MessageBoxResult confirm = MessageBox.Show(
            "将把当前账号的联盟绑定置 0（联盟本体保留），随后需要热重载存档。继续？",
            "解绑联盟绑定", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.OK)
            return;

        (bool ok, string message) = UnionService.ResetBinding(db, uid);
        Append(message);
        RefreshStatus();
        if (ok)
            _ = ReloadServerAsync();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        string? db = DbPath;
        ulong uid = UserId;
        if (uid == 0 || db is null)
        {
            Append("未登录或未定位到存档，无法操作");
            return;
        }

        MessageBoxResult confirm = MessageBox.Show(
            "将删除 db.json 里整个 Guilds 数组（联盟数据不可恢复），并清空绑定。确认继续？",
            "清空联盟数据", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.OK)
            return;

        (bool ok, string message) = UnionService.ClearAll(db, uid);
        Append(message);
        RefreshStatus();
        if (ok)
            _ = ReloadServerAsync();
    }

    private void Reload_Click(object sender, RoutedEventArgs e) => _ = ReloadServerAsync();

    private async Task ReloadServerAsync()
    {
        if (!AppServices.Session.IsLoggedIn)
        {
            Append("未登录到服务端，无法热重载（请先在设置页登录）");
            return;
        }

        (bool ok, string error) = await AppServices.Session.Api.RunCmdAsync("reload-db");
        Append(ok ? "服务端已热重载存档" : "热重载失败：" + error);
    }
}
