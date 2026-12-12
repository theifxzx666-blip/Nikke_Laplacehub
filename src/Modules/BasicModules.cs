using System.Windows;
using Laplacehub.Core;
using Laplacehub.Data;
using Laplacehub.Views;
using Wpf.Ui.Controls;

namespace Laplacehub.Modules;

public sealed class ItemsModule : IFeatureModule
{
    public string Id => "items";
    public string Title => "发道具";
    public SymbolRegular Icon => SymbolRegular.Gift24;
    public int Order => 10;
    public bool RequiresLogin => true;

    public FrameworkElement CreateView() => new CatalogPickerView(new PickerSpec(
        DataType: GameDataTypes.Item,
        RewardType: RewardTypes.Item,
        SendCommand: "add-item",
        Title: "发放道具",
        Subtitle: "「持有」列显示当前用户已有数量；点击列头可按名称 / 数量 / 持有排序（可升降切换）",
        ActionText: "发送选中道具",
        HasQuantity: true));
}

public sealed class CharactersModule : IFeatureModule
{
    public string Id => "characters";
    public string Title => "发角色";
    public SymbolRegular Icon => SymbolRegular.People24;
    public int Order => 20;
    public bool RequiresLogin => true;

    public FrameworkElement CreateView() => new CatalogPickerView(new PickerSpec(
        DataType: GameDataTypes.Character,
        RewardType: RewardTypes.Character,
        SendCommand: "add-character",
        Title: "发放角色",
        Subtitle: "「持有」列显示该角色的等级；点击列头可按名称 / 等级排序；也可改为邮件发放",
        ActionText: "添加选中角色",
        HasQuantity: false));
}
