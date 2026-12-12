using System.Reflection;
using System.Windows;
using Wpf.Ui.Controls;

namespace Laplacehub.Core;

/// <summary>
/// 一个功能模块 = 导航里的一页。
/// 新增功能的成本：实现这个接口 + 提供一个 UserControl，导航会自动出现，无需改壳。
/// </summary>
public interface IFeatureModule
{
    /// <summary>唯一标识，用于导航选中与设置记忆。</summary>
    string Id { get; }

    /// <summary>导航上的中文标题。</summary>
    string Title { get; }

    /// <summary>导航图标（Segoe Fluent Icons 字形）。</summary>
    SymbolRegular Icon { get; }

    /// <summary>排序，小的在前。</summary>
    int Order { get; }

    /// <summary>是否必须登录后才能使用。</summary>
    bool RequiresLogin { get; }

    /// <summary>创建页面视图。每次调用返回新实例。</summary>
    FrameworkElement CreateView();
}

public static class FeatureRegistry
{
    /// <summary>反射扫描程序集，自动收集全部模块并按 Order 排序。</summary>
    public static IReadOnlyList<IFeatureModule> Discover(Assembly? assembly = null)
    {
        assembly ??= Assembly.GetExecutingAssembly();

        return assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false })
            .Where(t => typeof(IFeatureModule).IsAssignableFrom(t))
            .Where(t => t.GetConstructor(Type.EmptyTypes) is not null)
            .Select(t =>
            {
                try { return Activator.CreateInstance(t) as IFeatureModule; }
                catch { return null; }
            })
            .Where(m => m is not null)
            .Select(m => m!)
            .OrderBy(m => m.Order)
            .ThenBy(m => m.Title, StringComparer.Ordinal)
            .ToList();
    }
}
