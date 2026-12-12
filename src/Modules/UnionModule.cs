using System.Windows;
using Laplacehub.Core;
using Laplacehub.Views;
using Wpf.Ui.Controls;

namespace Laplacehub.Modules;

/// <summary>
/// 联盟管理：查看存档里的联盟与射击场状态，解绑或清空联盟数据，并热重载服务端。
/// </summary>
public sealed class UnionModule : IFeatureModule
{
    public string Id => "union";
    public string Title => "联盟管理";
    public SymbolRegular Icon => SymbolRegular.People24;
    public int Order => 35;
    public bool RequiresLogin => true;

    public FrameworkElement CreateView() => new UnionView();
}
