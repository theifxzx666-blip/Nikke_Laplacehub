using Wpf.Ui.Controls;

namespace Laplacehub.Core;

/// <summary>导航栏条目。</summary>
public sealed class NavItem(IFeatureModule module)
{
    public IFeatureModule Module { get; } = module;
    public string Title => Module.Title;
    public SymbolRegular Icon => Module.Icon;
    public string Id => Module.Id;
}
