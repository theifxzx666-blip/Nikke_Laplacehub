using System.Text;
using Laplacehub.Services;

namespace Laplacehub.Core;

/// <summary>
/// 沙箱自检入口：--client-smoke &lt;manifestUrl&gt; &lt;installDir&gt;
/// 依次跑「检查 → 安装 → 校验 → 删文件 → 检查(应需修复) → 修复 → 再校验」，
/// 结果同时写控制台与 &lt;installDir&gt;\.laplacehub-client\smoke.log，便于无人值守验证。
/// </summary>
public static class ClientSmoke
{
    public static async Task<int> RunAsync(string manifestUrl, string installDir)
    {
        installDir = Path.GetFullPath(installDir);
        var logDir = Path.Combine(installDir, ".laplacehub-client");
        Directory.CreateDirectory(logDir);
        var logFile = Path.Combine(logDir, "smoke.log");
        if (File.Exists(logFile)) File.Delete(logFile);

        var sb = new StringBuilder();
        void W(string s)
        {
            var line = $"{DateTime.Now:HH:mm:ss} {s}";
            sb.AppendLine(line);
            try { File.AppendAllText(logFile, line + Environment.NewLine); } catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }
            Console.WriteLine(line);
        }

        void Log(LauncherLogLevel level, string code, string tag, string message) => W($"[{code}] {message}");

        var cfg = ConfigStore.Load() ?? new AppConfig();
        cfg.ClientManifestUrl = manifestUrl;
        cfg.Root = Path.GetDirectoryName(installDir.TrimEnd(Path.DirectorySeparatorChar))!;
        cfg.ClientRel = Path.GetFileName(installDir.TrimEnd(Path.DirectorySeparatorChar));
        cfg.ServerRel = "EpinelPS";

        var ct = CancellationToken.None;
        var failed = 0;

        try
        {
            W($"smoke 开始：manifest={manifestUrl}");
            W($"安装目录：{ClientManager.Root(cfg)}");

            // 1) 检查
            var st = await ClientManager.CheckAsync(cfg, verify: false, ct);
            W($"[1] 检查：status={st.Status} local={st.LocalVersion ?? "<无>"} target={st.TargetVersion} err={st.Error ?? "-"}");

            // 2) 安装（未安装时）
            if (st.Status == ClientStatus.NotInstalled && st.Manifest is not null)
            {
                W($"[2] 安装：base={st.Manifest.Base.Url}");
                await ClientManager.InstallAsync(cfg, st.Manifest, null, Log, ct);
                st = await ClientManager.CheckAsync(cfg, verify: true, ct);
                W($"[2] 安装后：status={st.Status} local={st.LocalVersion} issues={st.IssueCount}/{st.TotalFiles}");
                if (st.Status != ClientStatus.InSync) { failed++; W("[2] ✗ 安装后校验未通过"); }
            }
            else
            {
                W("[2] 跳过安装（已存在客户端）");
            }

            // 3) 故意删一个文件，验证「需修复」
            st = await ClientManager.CheckAsync(cfg, verify: true, ct);
            if (st.Files is not null && st.Files.Files.Count > 0)
            {
                var victim = st.Files.Files.FirstOrDefault(f => f.Size is > 0 and < 1_000_000) ?? st.Files.Files[0];
                var vpath = Path.Combine(ClientManager.Root(cfg), victim.Path.Replace('/', '\\'));
                if (File.Exists(vpath))
                {
                    File.Delete(vpath);
                    W($"[3] 已删除：{victim.Path}（模拟损坏）");
                    var after = await ClientManager.CheckAsync(cfg, verify: true, ct);
                    W($"[3] 删除后：status={after.Status} issues={after.IssueCount}（期望 NeedsRepair）");
                    if (after.Status != ClientStatus.NeedsRepair) { failed++; W("[3] ✗ 未识别出损坏"); }

                    await ClientManager.RepairAsync(cfg, after, null, Log, ct);
                    var fixedSt = await ClientManager.CheckAsync(cfg, verify: true, ct);
                    W($"[3] 修复后：status={fixedSt.Status} issues={fixedSt.IssueCount}（期望 InSync/0）");
                    if (fixedSt.Status != ClientStatus.InSync) { failed++; W("[3] ✗ 修复后仍不一致"); }
                }
                else W("[3] 跳过：样本文件不存在");
            }
            else W("[3] 跳过：清单为空");

            // 4) 更新（只有目标版本高于本地时才会真正执行）
            var up = await ClientManager.CheckAsync(cfg, verify: false, ct);
            if (up.Status == ClientStatus.UpdateAvailable && up.Manifest is not null)
            {
                W($"[4] 更新：{up.LocalVersion} → {up.TargetVersion}，delta={up.Manifest.Deltas.Count} 条");
                await ClientManager.UpdateAsync(cfg, up, null, Log, ct);
                var done = await ClientManager.CheckAsync(cfg, verify: true, ct);
                W($"[4] 更新后：status={done.Status} local={done.LocalVersion} issues={done.IssueCount}");
                if (done.Status != ClientStatus.InSync) { failed++; W("[4] ✗ 更新后不一致"); }
            }
            else W($"[4] 跳过更新：status={up.Status}（本地已等于目标版本）");

            W(failed == 0 ? "smoke 结果：PASS" : $"smoke 结果：FAIL（{failed} 项）");
            return failed == 0 ? 0 : 2;
        }
        catch (Exception ex)
        {
            W("smoke 异常：" + ex);
            return 3;
        }
    }
}