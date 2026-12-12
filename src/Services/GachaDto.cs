namespace Laplacehub;

/// <summary>服务端 /adminapi/gacha 返回的卡池行。</summary>
public sealed class GachaDto
{
    public int Id { get; set; }
    public int EventId { get; set; }
    public string Name { get; set; } = "";
    public List<string> PickupNames { get; set; } = new();
    public string OpenTime { get; set; } = "";
    public string CloseTime { get; set; } = "";
    public bool InWindow { get; set; }
    public bool Forced { get; set; }
}