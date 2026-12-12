using System.Text;
using Laplacehub.Services;

namespace Laplacehub.Core;

/// <summary>
/// 命令行补丁自检：--patch-check / --patch-apply &lt;installDir&gt; [manifestUrl]
/// 结果写 &lt;installDir&gt;\.laplacehub-client\patch-check.log，便于无人值守验证。
/// </summary>
public static class PatchSmoke
{
    public static async Task<int> RunAsync(string mode, string installDir, string? manifestUrl)
    {
        installDir = Path.GetFullPath(installDir);
        var logDir = Path.Combine(installDir, ".laplacehub-client");
        Directory.CreateDirectory(logDir);
        var logFile = Path.Combine(logDir, "patch-check.log");
        var sb = new StringBuilder();

        void W(string s)
        {
            var line = $"{DateTime.Now:HH:mm:ss} {s}";
            sb.AppendLine(line);
            try { File.AppendAllText(logFile, line + Environment.NewLine); } catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }
            Console.WriteLine(line);
        }

        var cfg = ConfigStore.Load() ?? new AppConfig();
        if (!string.IsNullOrWhiteSpace(manifestUrl)) cfg.ClientManifestUrl = manifestUrl;
        cfg.Root = Path.GetDirectoryName(installDir.TrimEnd(Path.DirectorySeparatorChar))!;
        cfg.ClientRel = Path.GetFileName(installDir.TrimEnd(Path.DirectorySeparatorChar));
        cfg.ServerRel = "EpinelPS";

        try
        {
            var ct = CancellationToken.None;
            var m = await ClientManager.LoadManifestAsync(cfg, ct);
            var st = await ClientPatcher.CheckAsync(cfg, m, ct);
            W($"check: ca={st.CaApplied} launcher={st.LauncherApplied} sodium={st.SodiumApplied}({st.SodiumSize}B) all={ClientPatcher.AllApplied(st)} missing=[{string.Join(",", ClientPatcher.Missing(st))}]");
            W($"fingerprint: {ClientPatcher.Probe(ClientPatcher.SodiumPath(cfg)).Line} expected_pubkey={ClientPatcher.ServerPublicKeyBase64}");

            if (mode.Contains("apply", StringComparison.OrdinalIgnoreCase))
            {
                W("apply: 开始打补丁");
                await ClientManager.ApplyPatchesOnlyAsync(cfg, m,
                    (level, code, tag, msg) => W($"[{code}] {msg}"), ct);
                var st2 = await ClientPatcher.CheckAsync(cfg, m, ct);
                W($"check-after: ca={st2.CaApplied} launcher={st2.LauncherApplied} sodium={st2.SodiumApplied}({st2.SodiumSize}B) all={ClientPatcher.AllApplied(st2)} missing=[{string.Join(",", ClientPatcher.Missing(st2))}]");
                return ClientPatcher.AllApplied(st2) ? 0 : 2;
            }

            return ClientPatcher.AllApplied(st) ? 0 : 2;
        }
        catch (Exception ex)
        {
            W("异常：" + ex);
            return 3;
        }
    }
}