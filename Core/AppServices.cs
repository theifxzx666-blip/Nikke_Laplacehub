using NikkeGm.Data;
using NikkeGm.Services;

namespace NikkeGm.Core;

/// <summary>
/// 极简服务容器。视图需要什么就取什么，不需要构造函数注入链。
/// 生命周期与进程一致，全部在 <see cref="Init"/> 里创建。
/// </summary>
public static class AppServices
{
    public static LogService Log { get; private set; } = null!;
    public static NameDb Names { get; private set; } = null!;
    public static SessionService Session { get; private set; } = null!;
    public static CatalogCache Catalog { get; private set; } = null!;
    public static ArchiveService Archive { get; private set; } = null!;
    public static BackgroundService Background { get; private set; } = null!;
    public static GmSettings Settings { get; private set; } = null!;

    private static bool _ready;

    public static void Init()
    {
        if (_ready) return;
        _ready = true;

        Log = new LogService();
        Names = NameDb.Load();
        Settings = SettingsStore.Load();

        Session = new SessionService(Log);
        Catalog = new CatalogCache(Names, Log)
        {
            MaxAge = TimeSpan.FromDays(Math.Clamp(Settings.CacheDays, 1, 365))
        };
        Archive = new ArchiveService(Log);
        Background = new BackgroundService();

        // 存档路径：先用配置里的，再走快路径探测（进程目录 / 常见位置），扫盘放后台
        Archive.Locate(string.IsNullOrWhiteSpace(Settings.DbPath) ? null : Settings.DbPath, scanDrives: false);
        if (Archive.DbPath is not null) Settings.DbPath = Archive.DbPath;
        else LocateDbInBackground();

        Log.Info($"名称字典已载入：{Names.Count} 条，角色 Tid {Names.TidCount} 条");
    }

    /// <summary>
    /// 启动时没定位到存档，就在后台深扫一遍磁盘（深度 3）。扫到后落盘并触发
    /// <see cref="ArchiveService.Located"/>，已经打开的页面会自己刷新。
    /// </summary>
    private static void LocateDbInBackground()
    {
        Task.Run(() =>
        {
            if (!Archive.Locate(null, maxDepth: 3)) return;

            void Persist()
            {
                Settings.DbPath = Archive.DbPath!;
                SettingsStore.Save(Settings);
            }

            var app = System.Windows.Application.Current;
            if (app is null || app.Dispatcher.CheckAccess()) Persist();
            else app.Dispatcher.BeginInvoke(Persist);
        });
    }

    /// <summary>落盘配置。任何改设置的地方都应调一次。</summary>
    public static void SaveSettings()
    {
        if (Session.CurrentUser is not null)
            Settings.LastUserId = Session.CurrentUser.Id;
        SettingsStore.Save(Settings);
    }
}
