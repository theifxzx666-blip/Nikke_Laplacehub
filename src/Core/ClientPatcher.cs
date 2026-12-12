using System.IO;
using System.Diagnostics;

namespace Laplacehub.Core;

/// <summary>客户端补丁唯一判定入口：证书 CA / 启动器 841 / sodium 只读。</summary>
public static class ClientPatcher
{
    public static async Task<ClientPatchStatus> CheckAsync(AppConfig cfg, ClientManifest? manifest, CancellationToken ct)
    {
        manifest ??= await ClientManager.LoadManifestAsync(cfg, ct);
        return await ClientManager.GetPatchStatusAsync(cfg, manifest, null, ct);
    }

    public static List<string> Missing(ClientPatchStatus status)
    {
        var list = new List<string>();
        if (!status.CaApplied) list.Add("证书 CA");
        if (!status.LauncherApplied) list.Add("启动器 841");
        return list;
    }

    public static bool AllApplied(ClientPatchStatus status) => status.CaApplied && status.LauncherApplied;
}