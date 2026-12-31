using System.Windows;
using Laplacehub.Core;
using Laplacehub.Views;
using Wpf.Ui.Controls;

namespace Laplacehub.Modules;

public sealed class GearsModule : IFeatureModule
{
    public string Id => "gears";
    public string Title => "装备词条";
    public SymbolRegular Icon => SymbolRegular.Wrench24;
    public int Order => 30;
    public bool RequiresLogin => true;

    public FrameworkElement CreateView() => new GearsView();
}

public sealed class CommandsModule : IFeatureModule
{
    public string Id => "commands";
    public string Title => "GM 指令";
    public SymbolRegular Icon => SymbolRegular.TaskListSquareLtr24;
    public int Order => 40;
    public bool RequiresLogin => true;

    public FrameworkElement CreateView() => new CommandsView();
}

/// <summary>
/// 活动配置：勾选在游戏里开放哪些活动，并调整活动时间偏移
/// （偏移越小 = 客户端认为活动开始得越早 = 按日期逐日解锁的关卡一次性全开）。
/// </summary>
public sealed class EventsModule : IFeatureModule
{
    public string Id => "events";
    public string Title => "活动配置";
    public SymbolRegular Icon => SymbolRegular.CalendarLtr24;
    public int Order => 30;
    public bool RequiresLogin => true;

    public FrameworkElement CreateView() => new EventsView();
}

/// <summary>
/// 单人突袭配置：把挑战进度直接开到指定难度（原本要通关上一档才解锁）。
/// </summary>
public sealed class SoloRaidModule : IFeatureModule
{
    public string Id => "soloraid";
    public string Title => "单人突袭";
    public SymbolRegular Icon => SymbolRegular.Target24;
    public int Order => 32;
    public bool RequiresLogin => true;

    public FrameworkElement CreateView() => new SoloRaidView();
}

public sealed class ArchiveModule : IFeatureModule
{
    public string Id => "archive";
    public string Title => "存档备份";
    public SymbolRegular Icon => SymbolRegular.Archive24;
    public int Order => 50;
    public bool RequiresLogin => false;

    public FrameworkElement CreateView() => new ArchiveView();
}

/// <summary>ACE 处理：私服启动时去除 ACE（进程内注入，不改磁盘文件）。</summary>
public sealed class AceModule : IFeatureModule
{
    public string Id => "ace";
    public string Title => "ACE 处理";
    public SymbolRegular Icon => SymbolRegular.ShieldCheckmark24;
    public int Order => 60;
    public bool RequiresLogin => false;

    public FrameworkElement CreateView() => new AcePage();
}

public sealed class SettingsModule : IFeatureModule
{
    public string Id => "settings";
    public string Title => "设置";
    public SymbolRegular Icon => SymbolRegular.Settings24;
    public int Order => 90;
    public bool RequiresLogin => false;

    public FrameworkElement CreateView() => new SettingsView();
}
