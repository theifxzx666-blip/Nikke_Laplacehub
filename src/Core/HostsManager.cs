using System.Diagnostics;
using Laplacehub.Services;

namespace Laplacehub.Core;

/// <summary>
/// hosts 写不进去（非管理员 / 被安全软件占用）。
/// 界面据此给「以管理员身份重试」，而不是把 <c>UnauthorizedAccessException</c> 原文糊到对话框上
/// —— 2026-12-12 那台机器点「玩官服」只看到 <c>Access to the path '...\hosts' is denied.</c>，
/// 既看不出是权限问题，也不知道下一步该干嘛。
/// </summary>
public sealed class HostsPermissionException : Exception
{
    /// <summary>提示文案只留一处：GoOfficial 的提前判和 Save 的兜底必须说同一句话。</summary>
    public const string NeedAdminText =
        "ENV-1001 · 切换官服要改写 hosts 把私服映射摘掉，但当前进程没有管理员权限。\r\n\r\n" +
        "点「以管理员身份重试」后会自动完成；也可以关掉工作台，右键 Laplacehub.exe →「以管理员身份运行」。";

    public HostsPermissionException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>
/// hosts 只动自己标记的那一段，其他行原样保留。
/// 用 Latin1 读写：hosts 是 ANSI 文本，逐字节往返不会损坏原有中文注释。
/// </summary>
public static class HostsManager
{
    public const string MarkerBegin = "# >>> NIKKE-PRIVATE-BEGIN";
    public const string MarkerEnd = "# <<< NIKKE-PRIVATE-END";

    /// <summary>
    /// 被本工具临时注释掉的第三方条目（OfficialPins / 加速器 / ServerSelector 等）。
    /// 必须留标记：Disable 时要原样还原，用户原有的段不能被打乱。
    /// </summary>
    public const string ShadowPrefix = "#NIKKE-PRIV-OFF# ";

    /// <summary>
    /// 本工具以及历史手工脚本用过的注释标记。旧版本留下的是 "#PIN-OFF# "，
    /// Unshadow 必须一并识别 —— 否则切换官服时那些行还原不回来，
    /// 官方域名就会因为没有 IP 可用而解析失败（DNS 只给 0.0.0.1）。
    /// </summary>
    static readonly string[] ShadowPrefixes = [ShadowPrefix, "#PIN-OFF# "];

    /// <summary>
    /// 本工具自己写的官方入口区块。只在用户机器上完全没有 lobby 条目时才写 ——
    /// 用户自己有 OfficialPins / UsbEAm（#UHE_）之类的就尊重原配置，绝不叠一份。
    /// </summary>
    public const string OfficialBegin = "# >>> NIKKE-OFFICIAL-BEGIN";
    public const string OfficialEnd = "# <<< NIKKE-OFFICIAL-END";

    /// <summary>
    /// 官方区块格式版本。2 = 覆盖主域名 / 网关 / CDN / 账号 / 官方论坛全表（对齐 nikke-hosts-studio）；
    /// 旧版区块没有 schema 标记、只有网关与 CDN，切官服时要重测重写（否则主域名/账号域名仍缺映射）。
    /// </summary>
    public const int OfficialSchema = 2;

    static readonly System.Text.Encoding Raw = System.Text.Encoding.Latin1;

    public static string HostsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        @"System32\drivers\etc\hosts");

    public static List<string> ReadLines()
    {
        var text = File.ReadAllText(HostsPath, Raw);
        return text.Replace("\r\n", "\n").Split('\n').ToList();
    }

    public static bool HasBlock(List<string> lines) =>
        lines.Any(l => l.StartsWith(MarkerBegin, StringComparison.Ordinal));

    public static bool HasBlock() => HasBlock(ReadLines());

    static (int Start, int End) FindBlock(List<string> lines)
    {
        var start = lines.FindIndex(l => l.StartsWith(MarkerBegin, StringComparison.Ordinal));
        if (start < 0) return (-1, -1);
        var end = lines.FindIndex(start + 1, l => l.StartsWith(MarkerEnd, StringComparison.Ordinal));
        return (start, end);
    }

    /// <summary>区块内容与当前配置一致，且区块外不再有名为同一域名的生效条目。</summary>
    public static bool IsBlockCurrent(AppConfig cfg, string? cdnIp = null, bool cdnByProxy = false)
    {
        var lines = ReadLines();
        var (start, end) = FindBlock(lines);
        if (start < 0 || end < 0) return false;

        var inside = MappingEntries(lines.GetRange(start + 1, end - start - 1));
        var expected = ExpectedEntries(cfg, cdnByProxy ? null : cdnIp);
        if (!inside.SequenceEqual(expected, StringComparer.OrdinalIgnoreCase)) return false;

        // 官服区块是我们自己写的、Enable 时整段摘掉，它的行不该算「区块外冲突」。
        // 不排除的话：玩过官服 → 那几个 -match 域名一直被当冲突 → 每次点「玩私服」
        // 都判「内容有变」重写一遍 hosts，白产备份、白刷 DNS。
        var (oStart, oEnd) = FindOfficial(lines);
        if (CountLiveConflicts(lines, cfg, cdnIp, start, end, oStart, oEnd, cdnByProxy) != 0) return false;

        return true;
    }

    static (int Start, int End) FindOfficial(List<string> lines)
    {
        var start = lines.FindIndex(l => l.StartsWith(OfficialBegin, StringComparison.Ordinal));
        if (start < 0) return (-1, -1);
        var end = lines.FindIndex(start + 1, l => l.StartsWith(OfficialEnd, StringComparison.Ordinal));
        return (start, end);
    }

    /// <summary>官方区块是否存在且是旧版格式（缺 schema 标记）。没有区块 / 已是新版都返回 false。</summary>
    public static bool IsOfficialSchemaStale(IEnumerable<string>? lines = null)
    {
        var list = lines ?? ReadLines();
        var header = list.FirstOrDefault(l => l.StartsWith(OfficialBegin, StringComparison.Ordinal));
        if (header is null) return false;
        return !header.Contains($"schema={OfficialSchema}", StringComparison.Ordinal);
    }

    /// <summary>
    /// 这一行是不是「不该存在的 cloud 映射」：生效、域名是 cloud、IP 要么不可用（回环/黑洞），
    /// 要么与要钉的 IP 不同。
    ///
    /// <paramref name="cdnByProxy"/>：代理模式下我们<b>故意不写</b> cloud 行，让流量走代理
    /// （实测同机同文件：钉 IP 直连 0.3 MB/s，走代理 4.9 MB/s）。但外部来源留下的生效映射
    /// —— 官服客户端自己写的 <c>IP cloud.nikke-kr.com # op_game</c>、老版本工具的残留 ——
    /// 会把域名钉死在本机解析上，请求根本进不了代理，「不钉」等于白设计。
    /// 所以代理模式下，<b>任何</b>区块外生效的 cloud 行都算冲突，一律注释掉。
    /// </summary>
    static bool IsConflictingCdnLine(string line, string? cdnIp, bool cdnByProxy = false)
    {
        var t = line.Trim();
        if (t.Length == 0 || t.StartsWith('#')) return false;
        var parts = t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || !parts[1].Equals(CloudCdn.Host, StringComparison.OrdinalIgnoreCase)) return false;
        if (cdnByProxy) return true;
        if (!CloudCdn.IsUsable(parts[0])) return true;
        return !string.IsNullOrWhiteSpace(cdnIp) && !parts[0].Equals(cdnIp, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 区块里应该有的映射（写成 <c>ip 域名</c> 小写形式，方便逐行比对）。
    ///
    /// cloud 单独处理：它必须指向真 CDN，**永远不进 <see cref="AppConfig.PrivateHosts"/>**。
    /// 万一用户手工把 cloud 加进了那个列表，这里也会把它剔掉 —— 否则一行 127.0.0.1 就够客户端弹「系统错误」。
    /// </summary>
    public static List<string> ExpectedEntries(AppConfig cfg, string? cdnIp)
    {
        var list = PrivateLoopbackDomains(cfg).Select(domain => "127.0.0.1 " + domain).ToList();

        if (CloudCdn.IsUsable(cdnIp))
            list.Add(cdnIp!.Trim() + " " + CloudCdn.Host);

        return list;
    }

    static IEnumerable<string> PrivateLoopbackDomains(AppConfig cfg) =>
        (cfg.PrivateHosts ?? []).Where(d => !string.IsNullOrWhiteSpace(d))
            .Select(d => d.Trim().ToLowerInvariant())
            .Where(d => !d.Equals(CloudCdn.Host, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>把若干行 hosts 归一化成「ip 域名」，用于逐行比对（注释、空行、大小写差异都抹掉）。</summary>
    static List<string> MappingEntries(IEnumerable<string> lines)
    {
        var list = new List<string>();
        foreach (var raw in lines)
        {
            var t = raw.Trim();
            if (t.Length == 0 || t.StartsWith('#')) continue;
            var parts = t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            list.Add(parts[0] + " " + parts[1].ToLowerInvariant());
        }
        return list;
    }

    /// <summary>区块外的生效条目里，与 <see cref="AppConfig.PrivateHosts"/> 同名、或与 cloud 的钉法冲突的条数。internal 供单测直接锁判据。</summary>
    internal static int CountLiveConflicts(List<string> lines, AppConfig cfg, string? cdnIp,
                                  int skipFrom = -1, int skipTo = -1,
                                  int skipFrom2 = -1, int skipTo2 = -1,
                                  bool cdnByProxy = false)
    {
        var set = PrivateLoopbackDomains(cfg).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // cloud 不按「同名」判：它本来就该有一条指向真 CDN 的行，甚至可能已经由 EpinelPS 自己写好。
        // 只按 IP 判（回环/黑洞/与要钉的不同才算冲突）。
        set.Remove(CloudCdn.Host);

        var n = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            if (i >= skipFrom && i <= skipTo) continue;
            if (i >= skipFrom2 && i <= skipTo2) continue;
            var t = lines[i].Trim();
            if (t.Length == 0 || t.StartsWith('#')) continue;
            var parts = t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            if (set.Contains(parts[1]) || IsConflictingCdnLine(lines[i], cdnIp, cdnByProxy)) n++;
        }
        return n;
    }

    /// <summary>
    /// 把区块外的冲突条目注释掉（加前缀），返回处理条数。幂等。
    /// cloud 那行只在「IP 不可用 / 与要钉的不同 / 代理模式下仍生效」时才注释
    /// —— 用户本来就有一条能用的真 CDN 映射时不要动它。
    /// </summary>
    static int ShadowConflicts(List<string> lines, AppConfig cfg, string? cdnIp, bool cdnByProxy = false)
    {
        var set = PrivateLoopbackDomains(cfg).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var n = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            var t = lines[i].Trim();
            if (t.Length == 0 || t.StartsWith('#')) continue;
            var parts = t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;

            var isPrivate = set.Contains(parts[1]);
            var isCdnConflict = IsConflictingCdnLine(lines[i], cdnIp, cdnByProxy);
            if (!isPrivate && !isCdnConflict) continue;

            lines[i] = ShadowPrefix + lines[i];
            n++;
        }
        return n;
    }

    /// <summary>还原被注释掉的条目（兼容所有历史前缀），返回还原条数。</summary>
    static int Unshadow(List<string> lines)
    {
        var n = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            foreach (var p in ShadowPrefixes)
            {
                var idx = lines[i].IndexOf(p, StringComparison.Ordinal);
                if (idx < 0) continue;
                lines[i] = lines[i].Substring(0, idx) + lines[i].Substring(idx + p.Length);
                n++;
                break;
            }
        }
        return n;
    }

    /// <summary>行里是否带任一历史注释标记。</summary>
    static bool HasAnyShadow(string line) =>
        ShadowPrefixes.Any(p => line.Contains(p, StringComparison.Ordinal));

    /// <summary>摘掉标记段，其余行不动。</summary>
    public static List<string> StripBlock(List<string> lines)
    {
        ValidateBlocks(lines);
        return WithoutBlock(lines, FindBlock(lines));
    }

    internal static void ValidateBlocks(List<string> lines)
    {
        string? end = null;
        var seen = new HashSet<string>();
        foreach (var line in lines)
        {
            var t = line.TrimStart();
            if (t.StartsWith(MarkerBegin, StringComparison.Ordinal) || t.StartsWith(OfficialBegin, StringComparison.Ordinal))
            {
                var next = t.StartsWith(MarkerBegin, StringComparison.Ordinal) ? MarkerEnd : OfficialEnd;
                if (t != line || end != null || !seen.Add(next)) throw new InvalidDataException("Hosts 区块重复、缩进或嵌套，请先检查标记。");
                end = next;
            }
            else if (t.StartsWith(MarkerEnd, StringComparison.Ordinal) || t.StartsWith(OfficialEnd, StringComparison.Ordinal))
            {
                if (end == null || !line.StartsWith(end, StringComparison.Ordinal)) throw new InvalidDataException("Hosts 区块结束标记不匹配。");
                end = null;
            }
        }
        if (end != null) throw new InvalidDataException("Hosts 缺少结束标记 " + end);
    }

    static List<string> WithoutBlock(List<string> lines, (int Start, int End) block)
    {
        var copy = new List<string>(lines);
        if (block.Start >= 0)
        {
            var last = block.End;
            if (last + 1 < lines.Count && lines[last + 1] == "") last++;
            copy.RemoveRange(block.Start, last - block.Start + 1);
        }
        return copy;
    }

    public static string Backup(string tag)
    {
        var dir = Path.Combine(ConfigStore.DataDir, "backup");
        Directory.CreateDirectory(dir);
        var dst = Path.Combine(dir, $"hosts_{DateTime.Now:yyyyMMdd_HHmmss_fffffff}{tag}.bak");
        File.Copy(HostsPath, dst, false);
        return dst;
    }

    /// <summary>
    /// 手工保存整份 hosts（Hosts 管理窗口用）：先备份、再写、最后刷新 DNS。
    /// 和 Enable/Disable 共用同一套 Latin1 往返，不会把原有中文注释写坏。
    /// </summary>
    public static (bool Ok, string Message) SaveRaw(IEnumerable<string> lines, string tag = "_manual", List<string>? expected = null)
    {
        try
        {
            var list = lines.ToList();
            for (var i = 0; i < list.Count; i++) list[i] = list[i].Replace("\0", "").TrimEnd('\r');

            if (expected != null && !ReadLines().SequenceEqual(expected))
                return (false, "Hosts 已被外部修改，请重新载入后再操作");
            ValidateBlocks(list);
            var bak = Backup(tag);
            Save(list);
            return (true, bak);
        }
        catch (Exception ex)
        {
            return (false, "写入失败：" + ex.Message);
        }
    }

    /// <summary>给界面用的状态摘要：私服区块在不在、总行数、生效的 lobby 条目数。</summary>
    public static (bool HasPrivate, int Lines, int LiveLobby) Describe()
    {
        try
        {
            var lines = ReadLines();
            return (HasBlock(lines), lines.Count, CountLiveLobby(lines));
        }
        catch
        {
            return (false, 0, 0);
        }
    }

    static void Save(List<string> lines)
    {
        var text = string.Join("\r\n", lines);
        try
        {
            File.WriteAllText(HostsPath, text, Raw);
        }
        catch (Exception ex) when (IsAccessDenied(ex))
        {
            throw new HostsPermissionException(HostsPermissionException.NeedAdminText, ex);
        }
        catch (IOException ex)
        {
            throw new HostsPermissionException(
                "ENV-1002 · hosts 正被别的程序占用，写不进去（常见于安全软件的 hosts 保护、加速器）。\r\n\r\n" +
                "关掉对应保护后重试。\r\n\r\n原文：" + ex.Message, ex);
        }
        FlushDns();
    }

    /// <summary>ERROR_ACCESS_DENIED(5) 既可能是 UnauthorizedAccessException，也可能是被包成 IOException。</summary>
    static bool IsAccessDenied(Exception ex) =>
        ex is UnauthorizedAccessException || (ex.HResult & 0xFFFF) == 5;

    static void FlushDns()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("ipconfig", "/flushdns")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true
            });
            p?.WaitForExit(5000);
        }
        catch (Exception ex) { LogService.Current?.Warn("已忽略非关键异常：" + ex.Message); }
    }

    /// <summary>
    /// 区块正文（含起止标记）。抽出来单独一个方法是为了能单测 ——
    /// 写 hosts 需要管理员权限，测试机上没法真写。
    ///
    /// <paramref name="cdnIp"/> 是 cloud 要钉的真 CDN 地址（见 <see cref="CloudCdn"/>）。
    /// 传空表示这次没探到可用地址：此时**不写** cloud 行，绝不拿 127.0.0.1 顶上。
    /// </summary>
    public static List<string> BuildBlock(AppConfig cfg, string? cdnIp, DateTime? now = null)
    {
        var at = now ?? DateTime.Now;
        var block = new List<string>
        {
            $"{MarkerBegin} session={at:yyyyMMddHHmmss} time={at:yyyy-MM-dd HH:mm:ss}"
        };

        block.Add("# Private game / launcher routes use the local server.");
        foreach (var domain in PrivateLoopbackDomains(cfg))
            block.Add($"127.0.0.1\t{domain}");

        if (CloudCdn.IsUsable(cdnIp))
        {
            // 这一行是给三个月后翻 hosts 的人看的：为什么全 127.0.0.1 里混了一个公网 IP。
            //
            // 只能是 ASCII：hosts 用 Latin1 读写（为了逐字节保住用户原有的中文注释），
            // 中文会被静默写成 '?' —— 2026-12-13 冒烟就踩了，区块里出现一串问号。
            block.Add("# cloud = REAL CDN, not 127.0.0.1 (private server has no patch files => HTTP 500)");
            block.Add($"{cdnIp!.Trim()}\t{CloudCdn.Host}");
        }

        block.Add(MarkerEnd);
        block.Add("");
        return block;
    }

    /// <summary>
    /// 写入私服区块：先摘旧块、注释掉其他来源的同名条目，再把区块放到文件最前。
    /// 注释这一步不能省 —— hosts 里同名域名的多条记录会被一起返回，
    /// 只移动区块位置无法阻止客户端连到官方 IP。
    ///
    /// <b>官服区块必须一起摘掉</b>：那里现在是「每个域名各写一个公网 IP」，
    /// 其中 <c>*-match.nikke-kr.com</c> 不在 <see cref="AppConfig.PrivateHosts"/> 里，
    /// <see cref="ShadowConflicts"/> 的「同名」判据管不到它。留着就等于
    /// 「lobby 指本机、match 指公网」—— 私服登录时匹配请求打到官方服务器，
    /// 表现为登录后立刻断线，而且 hosts 那一段看着全是绿的，极难查。
    ///
    /// <paramref name="cdnByProxy"/>：代理模式下把区块外所有生效的 cloud 映射也一并注释
    /// （含官服客户端自己写的 <c># op_game</c> 行）—— 留着它，cloud 流量就被钉死在
    /// 直连上，绕过了代理，资源下载会被拖到 0.3 MB/s 量级（见 <see cref="IsConflictingCdnLine"/>）。
    /// </summary>
    public static string Enable(AppConfig cfg, string? cdnIp = null, bool cdnByProxy = false)
    {
        var merged = PreparePrivate(ReadLines(), cfg, cdnIp, cdnByProxy);
        var bak = Backup("");
        Save(merged);
        return bak;
    }

    internal static List<string> PreparePrivate(List<string> current, AppConfig cfg, string? cdnIp, bool cdnByProxy)
    {
        var lines = StripOfficial(StripBlock(current));
        ShadowConflicts(lines, cfg, cdnIp, cdnByProxy);

        var block = BuildBlock(cfg, cdnByProxy ? null : cdnIp);

        var merged = new List<string>(block.Count + lines.Count);
        merged.AddRange(block);
        merged.AddRange(lines);

        if (merged.Count > 0 && merged[^1].Trim().Length != 0) merged.Add("");

        return merged;
    }

    /// <summary>摘掉私服区块，并还原被注释掉的第三方条目。</summary>
    public static string? Disable()
    {
        var lines = ReadLines();
        var hadBlock = HasBlock(lines);
        var hadShadow = lines.Any(HasAnyShadow);
        if (!hadBlock && !hadShadow) return null;

        var bak = Backup("");
        var outLines = StripBlock(lines);
        Unshadow(outLines);
        Save(outLines);
        return bak;
    }

    // ---------------------------------------------------------------- 官服基线

    /// <summary>lobby 域名（官方网关的一类）。官服方案管理的不止它 —— 见 <see cref="OfficialDomains"/>。</summary>
    public static bool IsLobbyDomain(string d) =>
        d.EndsWith("-lobby.nikke-kr.com", StringComparison.OrdinalIgnoreCase);

    internal static IEnumerable<(string Domain, string Ip)> Mappings(IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            var parts = line.Split('#', 2)[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !System.Net.IPAddress.TryParse(parts[0], out _)) continue;
            foreach (var domain in parts.Skip(1)) yield return (domain, parts[0]);
        }
    }

    internal static bool IsOfficialEntry(string domain, string ip) =>
        IsLobbyDomain(domain) && System.Net.IPAddress.TryParse(ip, out var address) &&
        !System.Net.IPAddress.IsLoopback(address) && CloudCdn.IsUsable(address.ToString());

    public static int CountLiveLobby(List<string> lines) =>
        Mappings(lines).Count(m => IsOfficialEntry(m.Domain, m.Ip));

    public static string? FindLobbyIp(List<string> lines) =>
        Mappings(lines).FirstOrDefault(m => IsOfficialEntry(m.Domain, m.Ip)).Ip;

    /// <summary>官方方案管理的域名（主域名 / 资源 CDN / 网关 lobby+match / 账号 / 官方论坛），从 <see cref="HostCatalog.IntlTargets"/> 取。</summary>
    static readonly HashSet<string> OfficialManagedDomains =
        new(OfficialDomains(), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 把「官方域名 + 不可用 IP（回环/黑洞）」的生效行重新注释掉，返回处理条数。幂等。
    ///
    /// 为什么必需：<see cref="Unshadow"/> 会把本机历史上遗留的 <c>#NIKKE-PRIV-OFF# 127.0.0.1 *-lobby</c>
    /// 还原成生效行。这些行既连不上官服（443 没人监听），又会被 <see cref="CountLiveLobby"/> 当成
    /// 「已有官方入口」→ EnableOfficialCore 直接沿用、丢掉测速结果（2026-12-31 官服路径实测踩到）。
    /// </summary>
    internal static int ShadowLoopbackOfficial(List<string> lines)
    {
        var n = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            var t = lines[i].Trim();
            if (t.Length == 0 || t.StartsWith('#')) continue;
            var parts = t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            if (CloudCdn.IsUsable(parts[0])) continue;
            var domain = parts[1];
            if (!IsLobbyDomain(domain) && !OfficialManagedDomains.Contains(domain)) continue;
            lines[i] = ShadowPrefix + lines[i];
            n++;
        }
        return n;
    }

    /// <summary>
    /// 区块外凡是「官方区块马上就要写的域名」的生效行都注释掉，返回处理条数。幂等。
    ///
    /// 为什么必需：hosts 同名多行会被系统合并返回，旧官方区块残留、用户手工行、
    /// 第三方工具写的行都会和新 IP 一起生效 —— 客户端可能连到过期/被拒的旧 IP，
    /// 表现就是官服「经常无法登录、加载错误」。参考 nikke-hosts-studio 的写入规则：
    /// 清单里的域名只保留推荐的那一条，其余同名记录全部让位。
    /// </summary>
    internal static int ShadowBlockedByPins(List<string> lines, IReadOnlyDictionary<string, string> pins)
    {
        if (pins.Count == 0) return 0;
        var hit = new HashSet<string>(pins.Keys, StringComparer.OrdinalIgnoreCase);
        var n = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            var t = lines[i].Trim();
            if (t.Length == 0 || t.StartsWith('#')) continue;
            var parts = t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            var touches = false;
            for (var k = 1; k < parts.Length; k++)
                if (hit.Contains(parts[k])) { touches = true; break; }
            if (!touches) continue;
            lines[i] = ShadowPrefix + lines[i];
            n++;
        }
        return n;
    }

    public static bool HasOfficialBlock(List<string> lines) =>
        lines.Any(l => l.StartsWith(OfficialBegin, StringComparison.Ordinal));

    static List<string> StripOfficial(List<string> lines) => WithoutBlock(lines, FindOfficial(lines));

    /// <summary>
    /// 收敛到官服基线：摘私服区块 → 摘自己的官方区块 → 还原被注释的第三方条目。
    /// 还原后如果用户本来就有 lobby 条目（OfficialPins / UsbEAm / 加速器写的），就不写，
    /// 尊重原配置；完全没有才用探测到的 ip 补一段，保证客户端拿得到入口。
    /// </summary>
    public static (string Backup, bool Wrote, string Detail) EnableOfficial(AppConfig cfg, string ip)
    {
        // 单 IP 版本：给没有测速结果的调用方（CLI / 离线）兜底。
        // 只写 lobby —— 拿网关的 IP 去指 CDN 是错的，CDN 那条必须单独实测。
        var lobbies = cfg.PrivateHosts.Where(IsLobbyDomain).ToArray();
        if (string.IsNullOrWhiteSpace(ip))
            return EnableOfficialCore(_ => null, "无可用官方入口 IP，hosts 未改动", lobbies);
        return EnableOfficialCore(_ => ip, $"统一 {ip}", lobbies, proxy: NetProxy.Current().Proxy);
    }

    /// <summary>
    /// 从 hosts 官方区块首行解析 <c>plan=yyyyMMddHHmmss</c>（<see cref="BuildOfficialBlock"/> 写入的）。
    /// 只有**我们自己写的**区块才有这个标记 —— 用户手配的 OfficialPins / UsbEAm 没有标记，
    /// 解析返回 null，于是永远不会被判「过期」，也就永远不会被自动覆写。
    /// </summary>
    public static DateTime? ParseOfficialPlanAt(IEnumerable<string>? lines)
    {
        if (lines is null) return null;
        foreach (var line in lines)
        {
            if (!line.StartsWith(OfficialBegin, StringComparison.Ordinal)) continue;

            var m = System.Text.RegularExpressions.Regex.Match(line, @"plan=(\d{14})");
            if (m.Success &&
                DateTime.TryParseExact(m.Groups[1].Value, "yyyyMMddHHmmss",
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var at))
                return at;
            return null;   // 有区块头但没时间戳（老版本写的）：宁可判不出也别误判过期
        }
        return null;
    }

    /// <summary>
    /// 我们的官方区块是否已超过 <paramref name="hours"/> 小时没重新选优。
    /// 官服是直连，CDN 边缘质量随时在变 —— 区块过期就该在下一次切官服时重测，
    /// 而不是等用户发现变慢了再手动点测速（2026-12-14 调优方案的核心缺口）。
    /// </summary>
    public static bool IsOfficialPlanStale(int hours, IEnumerable<string>? lines = null)
    {
        if (hours <= 0) return false;   // 0 = 关闭自动重测
        try
        {
            var at = ParseOfficialPlanAt(lines ?? ReadLines());
            return at is { } t && DateTime.Now - t > TimeSpan.FromHours(hours);
        }
        catch (Exception ex)
        {
            LogService.Current?.Warn("已忽略非关键异常：" + ex.Message);
            return false;
        }
    }

    /// <summary>
    /// 官服基线（实测版）：每个域名写**它自己**实测选出的 IP。
    ///
    /// 为什么不能所有域名共用一个 IP：<c>jp-lobby</c> 和 <c>us-lobby</c> 是不同机房，
    /// 一个 IP 不可能同时最优。2026-12-13 实测两个候选：延迟 64 ms 的那个只有 819 KB/s，
    /// 170 ms 的反而 6.7 MB/s —— 共用一个 IP 必然有一半人吃亏。
    /// </summary>
    /// <param name="overwrite">
    /// true = 在外部入口之外补充实测域名；
    /// false = 沿用已有条目（切换官服的常规路径，不替用户改他已经调好的环境）。
    /// </param>
    public static (string Backup, bool Wrote, string Detail) EnableOfficial(
        AppConfig cfg, HostPlan plan, bool overwrite = false)
    {
        var proxy = NetProxy.Current().Proxy;
        var pins = PinsForOfficial(plan.Pins, proxy);
        var used = OfficialDomains().Where(pins.ContainsKey).ToArray();
        var detail = used.Length == 0
            ? "选优结果里没有可用的官服域名，hosts 未改动"
            : $"{used.Length} 个域名各写各的 IP（实测：主域名/网关/CDN/账号/论坛）"
              + (proxy is not null ? "；检测到代理，资源 CDN 不钉" : "");
        return EnableOfficialCore(d => pins.GetValueOrDefault(d), detail, used, overwrite, proxy);
    }

    /// <summary>
    /// 有代理时资源 CDN 不钉 —— 与 <see cref="CloudCdn.Resolve"/> 的 proxy 分支同一条理由：
    /// 写死 IP 等于让域名在本地解析完，HTTP(S) 请求就不再进代理，加速器直接失效，
    /// 28 GB 正文退回到几百 KB/s（2026-12-13 官服路径漏了这条，私服路径已修）。
    /// lobby / match 走游戏自有协议，不受系统代理影响，照钉。
    /// </summary>
    public static IReadOnlyDictionary<string, string> PinsForOfficial(
        IReadOnlyDictionary<string, string> pins, Uri? proxy)
    {
        if (proxy is null) return pins;
        var filtered = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in pins)
            if (!kv.Key.Equals(CloudCdn.Host, StringComparison.OrdinalIgnoreCase))
                filtered[kv.Key] = kv.Value;
        return filtered;
    }

    /// <summary>
    /// 官服方案要钉的全部域名（<see cref="HostCatalog.IntlTargets"/>）：主域名 + 资源 CDN +
    /// 网关（lobby/match）+ 账号（Level Infinite Pass）+ 官方论坛。
    ///
    /// 参考 nikke-hosts-studio：本机 DNS 把主域名污染成 127.0.0.1、网关/CDN 污染成 0.0.0.1，
    /// 官服登录还依赖账号与论坛域名 —— 只钉网关和 CDN 会让官服「经常无法登录、加载错误」。
    /// 私服方案是另一套（<see cref="AppConfig.PrivateHosts"/> → 127.0.0.1 + 真 CDN），两者互不复用。
    /// </summary>
    public static IEnumerable<string> OfficialDomains() =>
        HostCatalog.IntlTargets.Select(t => t.Domain);

    /// <summary>
    /// 官服区块正文（抽出来是为了能单测：写 hosts 要管理员权限）。
    /// <paramref name="resolve"/> 返回该域名要用的 IP；返回 null 的行跳过。
    /// </summary>
    public static List<string> BuildOfficialBlock(IEnumerable<string> domains,
                                                  Func<string, string?> resolve,
                                                  DateTime? now = null)
    {
        var at = now ?? DateTime.Now;
        var rows = new List<(string Domain, string Ip)>();
        foreach (var d in domains)
        {
            var ip = resolve(d);
            if (System.Net.IPAddress.TryParse(ip, out _) && CloudCdn.IsUsable(ip)) rows.Add((d, ip!));
        }

        var block = new List<string>
        {
            $"{OfficialBegin} schema={OfficialSchema} plan={at:yyyyMMddHHmmss} time={at:yyyy-MM-dd HH:mm:ss} domains={rows.Count}"
        };
        if (rows.Count > 0)
        {
            // ASCII only：hosts 用 Latin1 读写，中文会被写成 '?'（2026-12-13 冒烟踩过）
            block.Add("# each IP picked by real measurement on THIS machine (latency + cert + throughput)");
            block.Add("# network changed? click the official-server button again to re-pick");
        }
        foreach (var (domain, ip) in rows) block.Add($"{ip}\t{domain}");
        block.Add(OfficialEnd);
        block.Add("");
        return block;
    }

    static (string Backup, bool Wrote, string Detail) EnableOfficialCore(
        Func<string, string?> resolve, string detail, IReadOnlyCollection<string>? only, bool overwrite = false, Uri? proxy = null)
    {
        var (next, wrote, message) = PrepareOfficial(ReadLines(), resolve, detail, only, overwrite, proxy);
        if (next == null) return ("", false, message);
        var bak = Backup("");
        Save(next);
        return (bak, wrote, message);
    }

    // 管理窗口只更新当前模式，不接管外部工具的入口，也不重建私服路由。
    internal static List<string>? PreviewPlan(List<string> current, IReadOnlyDictionary<string, string> pins, Uri? proxy)
    {
        ValidateBlocks(current);
        var (start, end) = FindBlock(current);
        if (start >= 0)
        {
            if (proxy != null || !pins.TryGetValue(CloudCdn.Host, out var ip) ||
                !System.Net.IPAddress.TryParse(ip, out _) || !CloudCdn.IsUsable(ip))
                return null;
            if (Mappings(StripBlock(current)).Any(m => m.Domain.Equals(CloudCdn.Host, StringComparison.OrdinalIgnoreCase)))
                return null;
            var next = new List<string>(current);
            for (var i = end - 1; i > start; i--)
            {
                var entries = Mappings([next[i]]).ToList();
                if (!entries.Any(m => m.Domain.Equals(CloudCdn.Host, StringComparison.OrdinalIgnoreCase))) continue;
                if (entries.Count > 1) return null;
                next.RemoveAt(i);
            }
            next.Insert(next.IndexOf(current[end]), $"{ip}\t{CloudCdn.Host}");
            return next.SequenceEqual(current) ? null : next;
        }

        if (current.Any(HasAnyShadow)) return null;
        var official = PinsForOfficial(pins, proxy);
        var used = OfficialDomains().Where(official.ContainsKey).ToArray();
        var result = PrepareOfficial(current, d => official.GetValueOrDefault(d), "", used, proxy: proxy);
        if (!result.Wrote || result.Next == null) return null;
        var before = Mappings(current).OrderBy(m => m.Domain);
        var after = Mappings(result.Next).OrderBy(m => m.Domain);
        return before.SequenceEqual(after) ? null : result.Next;
    }

    internal static (List<string>? Next, bool Wrote, string Detail) PrepareOfficial(
        List<string> current, Func<string, string?> resolve, string detail,
        IReadOnlyCollection<string>? only, bool overwrite = false, Uri? proxy = null)
    {
        var lines = StripOfficial(StripBlock(current));
        var restored = Unshadow(lines);
        ShadowLoopbackOfficial(lines);
        var live = CountLiveLobby(lines);
        if (live > 0 && !overwrite)
            return (lines, false, $"沿用已有 {live} 条官方入口，还原 {restored} 条");

        var external = Mappings(lines).Select(m => m.Domain).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var domains = (only ?? OfficialDomains().ToArray()).Where(d => overwrite || !external.Contains(d));
        var block = BuildOfficialBlock(domains, resolve);
        if (CountLiveLobby(block) == 0)
            return (null, false, "没有可用官服大厅入口，保留原 Hosts");

        // 部分区服本轮未测通时保留旧的独立映射，代理模式不继承 cloud。
        var (start, end) = FindOfficial(current);
        if (start >= 0)
        {
            var previous = Mappings(current.GetRange(start + 1, end - start - 1))
                .Where(m => CloudCdn.IsUsable(m.Ip) && !external.Contains(m.Domain))
                .DistinctBy(m => m.Domain, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(m => m.Domain, m => m.Ip, StringComparer.OrdinalIgnoreCase);
            var merged = Mappings(block).ToDictionary(m => m.Domain, m => m.Ip, StringComparer.OrdinalIgnoreCase);
            foreach (var domain in OfficialDomains())
                if (previous.TryGetValue(domain, out var ip) && (proxy == null || domain != CloudCdn.Host))
                    merged.TryAdd(domain, ip);
            block = BuildOfficialBlock(merged.Keys, d => merged[d]);
        }
        var written = Mappings(block).Count();
        if (overwrite) ShadowBlockedByPins(lines, ParseOfficialRows(block));
        block.AddRange(lines);
        if (block[^1].Trim().Length != 0) block.Add("");
        return (block, true, $"写入 {written} 条 → {detail}");
    }

    /// <summary>把 <see cref="BuildOfficialBlock"/> 写出的映射行读回「域名 → IP」。</summary>
    internal static Dictionary<string, string> ParseOfficialRows(IEnumerable<string> block)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in block)
        {
            var t = line.Trim();
            if (t.Length == 0 || t.StartsWith('#')) continue;
            if (t.Equals(OfficialEnd, StringComparison.Ordinal) ||
                t.Equals(OfficialBegin, StringComparison.Ordinal)) continue;
            var parts = t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2) map[parts[1]] = parts[0];
        }
        return map;
    }

    /// <summary>有效行里是否还有新闻域名指向本机 —— 广告页复发的第一信号。</summary>
    public static bool NewsDomainHijacked(List<string> lines)
    {
        foreach (var line in lines)
        {
            var t = line.Trim();
            if (t.Length == 0 || t.StartsWith('#')) continue;
            if (t.Contains("na-community.playerinfinite.com", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>EpinelPS 自己维护的 CDN 解析行，这里只读取展示。</summary>
    public static string? FindCdnLine(List<string> lines)
    {
        foreach (var line in lines)
        {
            var t = line.Trim();
            if (t.Length == 0 || t.StartsWith('#')) continue;
            if (t.Contains("cloud.nikke-kr.com", StringComparison.OrdinalIgnoreCase)) return t;
        }
        return null;
    }
}