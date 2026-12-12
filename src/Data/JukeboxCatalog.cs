using System.Reflection;
using System.Text.Json;

namespace Laplacehub.Data;

/// <summary>
/// 点唱机（音乐）曲目清单：内嵌 <c>Resources\jukebox_ids.json</c>（客户端 JukeboxListTable 的全部 id，680 首）。
/// 「开放全部音乐」就是把这些 id 一次性写进存档的 WallpaperJukeboxList。
/// </summary>
public static class JukeboxCatalog
{
    static int[]? _ids;

    public static int[] Ids
    {
        get
        {
            if (_ids is not null) return _ids;
            var asm = Assembly.GetExecutingAssembly();
            var name = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("jukebox_ids.json", StringComparison.OrdinalIgnoreCase));

            if (name is null) return _ids = [];

            using var s = asm.GetManifestResourceStream(name)!;
            _ids = JsonSerializer.Deserialize<int[]>(s) ?? [];
            return _ids;
        }
    }

    public static int Count => Ids.Length;
}
