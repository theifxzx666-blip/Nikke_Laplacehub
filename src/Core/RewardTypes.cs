namespace Laplacehub.Core;

/// <summary>
/// 奖励类型，取自服务端 <c>Data/JsonStaticData.cs</c> 的 <c>enum RewardType</c>。
/// 邮件附件（<c>send-mail</c> 的 <c>type-id-count</c>）与 searchGameData 用的是同一套编号。
/// </summary>
public static class RewardTypes
{
    public const int Character = 4;
    public const int Item = 5;
}
