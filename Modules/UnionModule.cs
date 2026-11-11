using System.Windows;
using NikkeGm.Core;
using NikkeGm.Views;
using Wpf.Ui.Controls;

namespace NikkeGm.Modules;

/// <summary>
/// 联盟 / 联盟射击场：查看存档里的联盟状态，解绑或清空联盟数据，并热重载服务端。
/// </summary>
public sealed class UnionModule : IFeatureModule
{
    public string Id => "union";
    public string Title => "联盟 / 射击场";
    public SymbolRegular Icon => SymbolRegular.People24;
    public int Order => 35;
    public bool RequiresLogin => true;

    public FrameworkElement CreateView() => new UnionView();
}
