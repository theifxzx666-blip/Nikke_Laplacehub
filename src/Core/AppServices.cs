using Laplacehub.Data;
using Laplacehub.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Laplacehub.Core;

/// <summary>
/// 服务定位门面。I4 起实例由 Host 的 DI 容器创建（见 App.BuildHost），这里只做转发，
/// 保证既有页面零改动；新代码应优先构造注入，不再新增静态访问点。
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
    public static IDialogService Dialog { get; private set; } = new WpfUiDialogService();
    public static IToastService Toast { get; private set; } = new ToastService();

    private static IServiceProvider? _provider;
    private static bool _ready;

    /// <summary>组合根在 Host 启动后调用；此后 <see cref="Init"/> 从容器取实例。</summary>
    public static void Bind(IServiceProvider provider) => _provider = provider;

    public static void Init()
    {
        if (_ready) return;
        _ready = true;

        if (_provider is not null)
        {
            Log = _provider.GetRequiredService<LogService>();
            Names = _provider.GetRequiredService<NameDb>();
            Settings = _provider.GetRequiredService<GmSettings>();
            Session = _provider.GetRequiredService<SessionService>();
            Catalog = _provider.GetRequiredService<CatalogCache>();
            Archive = _provider.GetRequiredService<ArchiveService>();
            Background = _provider.GetRequiredService<Laplacehub.Services.BackgroundService>();
            Dialog = _provider.GetService<IDialogService>() ?? new WpfUiDialogService();
            Toast = _provider.GetService<IToastService>() ?? new ToastService();
        }
        else
        {
            // 无 Host 的路径（单元测试 / 极早期）：保持旧行为，便于对比与回退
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
            Dialog = new WpfUiDialogService();
        }

        LogService.Init(ConfigStore.LogDir);
        if (SettingsStore.LastImportNote is { } note) Log.Info(note, "settings merged");

        // 存档路径：先用配置里的，再走快路径探测（进程目录 / 常见位置），扫盘放后台
        var configured = ConfigStore.Load()?.DbPath;
        var selected = !string.IsNullOrWhiteSpace(Settings.DbPath) ? Settings.DbPath : configured;
        if (string.IsNullOrWhiteSpace(selected) || File.Exists(selected))
        {
            Archive.Locate(selected, scanDrives: false);
            if (Archive.DbPath is not null) Settings.DbPath = Archive.DbPath;
            else LocateDbInBackground();
        }
        else Log.Info("所选目录尚未发现存档，请在安装后打开存档管理或重新定位。");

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
