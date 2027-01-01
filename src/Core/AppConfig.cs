using System.Text.Json;
using System.Text.Json.Serialization;

namespace Laplacehub.Core;

/// <summary>
/// 全部路径都存“相对根目录”，换设备只需要改两个 root。
/// 这样 153 版叫 NIKKEG、154 版改名、或者用户自定义安装目录都不影响。
/// </summary>
public sealed class AppConfig
{
    /// <summary>配置格式版本；改结构时加一，Load 里按版本迁移（I4 起为 4）。</summary>
    public int SchemaVersion { get; set; } = ConfigMigrator.CurrentVersion;

    /// <summary>项目根目录；客户端/服务端/配置/日志都在它下面，可整体搬走。</summary>
    public string? Root { get; set; }

    /// <summary>私服客户端相对根目录，例如 client\NIKKEG。</summary>
    public string ClientRel { get; set; } = @"client\NIKKEG";

    /// <summary>服务端相对根目录，例如 server\EpinelPS。</summary>
    public string ServerRel { get; set; } = @"server\EpinelPS";

    /// <summary>官服是游戏自己装的，仍是绝对路径；允许空。</summary>
    public string? OfficialRoot { get; set; }

    /// <summary>旧配置的 PrivateRoot，只用于迁移读取；新配置不再写。</summary>
    [JsonPropertyName("PrivateRoot"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacyPrivateRoot { get; set; }

    public string OfficialLauncherRel { get; set; } = @"NIKKE\Launcher\nikke_launcher.exe";
    public string OfficialFallbackRel { get; set; } = @"pc_2179\nikkeminiloader_official.wg.intl.exe";

    public int ServerPort { get; set; } = 443;
    public int ServerReadyTimeoutSec { get; set; } = 90;
    public string CaSubject { get; set; } = "CN=EpinelPS-CA";
    public string CaThumbprint { get; set; } = "";

    /// <summary>GM 管理器（NIKKE_GM.exe）路径，可在「设置 → 路径」里改。</summary>
    public string GmToolPath { get; set; } = "";

    /// <summary>点「玩私服」时是否连客户端一起打开。不勾就只起服务端，客户端自己开。</summary>
    public bool LaunchClientWithServer { get; set; } = true;

    /// <summary>
    /// 启动前强制把线路完整实测一遍（延迟+证书+吞吐）。默认关 —— 平时启动走 12h 缓存零等待，
    /// 想要最好线路时手动勾一次；首装完成后会自动在后台预热一次，不必常开。
    /// </summary>
    public bool LaunchSpeedPick { get; set; } = false;

    /// <summary>
    /// 私服启动时去 ACE：不修改磁盘上的 ACE-Base64.dll，等客户端的 nikke.exe 起来后
    /// 立即注入进程内的 acehook2.dll。默认开；关掉后按原样加载 ACE。
    /// </summary>
    public bool AceHookEnabled { get; set; } = true;

    /// <summary>
    /// 拉起 EpinelPS 时是否显示它的控制台窗口。默认关 = 窗口隐藏、stdout 重定向进
    /// 「服务端日志」面板（以前的唯一行为）。勾上 = 进程以独立控制台窗口运行，
    /// 输出不经过工作台，「服务端日志」面板不会再增长（文件日志 logs\app-*.log 仍在服务端目录）。
    /// </summary>
    public bool ServerShowConsole { get; set; } = false;

    /// <summary>
    /// 服务端控制台日志单文件上限（MB）。超过就改名归档、另起一份。
    /// 之前没有上限，EpinelPS 的 stdout 一路追加到 200 多 GB。
    /// </summary>
    public int ServerLogMaxMB { get; set; } = 200;

    /// <summary>
    /// T2 一键更新的演练开关，默认开：下载/套补丁/编译/备份照跑，
    /// 部署、静态表预热、客户端资源同步只打日志，不写游戏目录。
    /// </summary>
    public bool UpdateDryRun { get; set; } = true;

    // ---------------------------------------------------------------- 自更新 M2

    /// <summary>工作台自身更新的 manifest 地址；支持 https 和 file:// 本地测试。</summary>
    public string SelfUpdateManifestUrl { get; set; } = SelfUpdateChecker.DefaultManifestUrl;

    /// <summary>
    /// 自更新清单的国内副本（Gitee raw）。语义同 <see cref="ClientManifestUrls"/>：这里列的在先。
    ///
    /// 与另两个资源不同，自更新清单的主地址是 <c>releases/latest/download/manifest.json</c>——
    /// 它随每个发行版变路径，国内 raw 副本没法用固定路径偷偷落后（发布脚本每次覆盖同一个 manifests/manifest.json），
    /// 所以副本可以放第一顺位；拿到副本后仍会向主地址探一次，版本更高的那份才算数。
    /// </summary>
    public string[] SelfManifestUrls { get; set; } = DefaultSelfManifestUrls();

    // 默认 Gitee raw 副本都放方法里返回新数组：属性初始值会被多个实例共享，
    // 一旦调用方原地改数组，默认值就跟着被改掉了。
    static string[] DefaultClientManifestUrls() => new[]
    {
        "https://gitee.com/kabosu666/nikke-client/raw/master/manifests/client-manifest.json"
    };

    static string[] DefaultServerManifestUrls() => new[]
    {
        "https://gitee.com/kabosu666/nikke_-epine-ips/raw/master/manifests/server-manifest.json"
    };

    static string[] DefaultSelfManifestUrls() => new[]
    {
        "https://gitee.com/kabosu666/nikke_laplacehub/raw/master/manifests/manifest.json"
    };

    /// <summary>启动时自动检查工作台更新。</summary>
    public bool SelfUpdateAutoCheck { get; set; } = true;

    /// <summary>用户点过「跳过此版本」的版本号；只有更新版本才会再次提示。</summary>
    public string? SelfUpdateSkippedVersion { get; set; }

    /// <summary>镜像前缀模板；{url} 或直接拼原 URL。默认 ghfast / gh-proxy。</summary>
    public string[] SelfUpdateMirrorTemplates { get; set; } = new[]
    {
        "https://ghfast.top/",
        "https://gh-proxy.com/"
    };

    /// <summary>上次实测最快的通道名；下次优先使用，跳过探测。</summary>
    public string? SelfUpdatePreferredChannel { get; set; }

    /// <summary>服务端清单的 GitHub 兜底地址（Gitee raw 全挂时用）。</summary>
    const string DefaultServerGithubFallback =
        "https://github.com/theifxzx666-blip/Nikke_Laplacehub/releases/download/server-155.6.11/server-manifest.json";

    /// <summary>客户端清单的 GitHub 兜底地址（Gitee raw 全挂时用）。</summary>
    const string DefaultClientGithubFallback =
        "https://github.com/theifxzx666-blip/Nikke_Laplacehub/releases/download/client-155.6.11/client-manifest.json";

    // 154 时代的内置兜底串：老配置把它原样存着，HealMirrorSources 负责就地升到当前默认。
    const string LegacyServerGithubFallback =
        "https://github.com/theifxzx666-blip/Nikke_Laplacehub/releases/download/server-154.8.6/server-manifest.json";
    const string LegacyClientGithubFallback =
        "https://github.com/theifxzx666-blip/Nikke_Laplacehub/releases/download/client-154.8.6/client-manifest.json";

    /// <summary>服务端分发包 manifest（GitHub 兜底）；支持 file:// 沙箱。</summary>
    public string ServerManifestUrl { get; set; } = DefaultServerGithubFallback;

    /// <summary>客户端分发包 manifest（GitHub 兜底）；支持 file:// 沙箱。</summary>
    public string ClientManifestUrl { get; set; } = DefaultClientGithubFallback;

    /// <summary>
    /// 客户端清单的优先镜像（放 Gitee raw 副本）。顺序：这里列的在先，<see cref="ClientManifestUrl"/> 兜底。
    /// 404/超时自动换下一条；主地址是 file:// 沙箱时不掺镜像。
    /// </summary>
    public string[] ClientManifestUrls { get; set; } = DefaultClientManifestUrls();

    /// <summary>服务端清单的优先镜像；语义同 <see cref="ClientManifestUrls"/>。</summary>
    public string[] ServerManifestUrls { get; set; } = DefaultServerManifestUrls();

    public string[] PrivateHosts { get; set; } = DefaultHosts();

    /// <summary>
    /// 官服 lobby 的候选 IP，按顺序做 TLS 握手探测，选第一个通的。
    ///
    /// 为什么必须钉 IP：官方把国际服域名 CNAME 到 black.nikke-kr.com，解析结果是 0.0.0.0 级黑洞，
    /// 公共 DNS（阿里/腾讯/Google/Cloudflare 实测）全部返回不可用地址。
    ///
    /// 为什么做成可编辑列表：官方入口会迁移。2026-11-11 实测：
    ///   124.156.233.126 → 404 / 0.25s（腾讯云新加坡，正常）
    ///   43.169.55.10    → 567 / 1.2s（AWS，被拒）
    ///   43.152.186.225  → 418 / 0.8s（AWS 北美，被拒）
    /// IP 失效时改这里即可，不用等新版本。
    /// </summary>
    public string[] LobbyCandidates { get; set; } = DefaultLobbyCandidates();

    /// <summary>
    /// 官方 CDN <c>cloud.nikke-kr.com</c> 的候选 IP（私服要把它钉到真 CDN，见 <see cref="CloudCdn"/>）。
    ///
    /// 为什么写死：2026-12-13 实测，这个域名已被全球 CNAME 到 <c>black.nikke-kr.com</c>，
    /// 阿里/腾讯/Google 公共 DNS 一致给黑洞地址，靠解析拿不到真地址。
    ///
    /// 为什么不能指本机：私服 cache 里没有补丁包，指到回环会让 <c>pck/latest-659.txt</c>
    /// 变成 500 空响应，客户端弹「系统错误」（另一台机器就是这么卡住的）。
    ///
    /// IP 会漂（CDN 边缘节点）。失效时到能正常进服的机器上看
    /// <c>Resolve-DnsName cloud.nikke-kr.com</c> 的 A 记录填进来，不用等新版本。
    /// </summary>
    public string[] CloudCdnCandidates { get; set; } = DefaultCloudCdnCandidates();

    public static string[] DefaultCloudCdnCandidates() => new[]
    {
        // 现网 TLS 核验通过，仅作为候选，保留旧首选供显式关闭自动选优时沿用。
        "43.174.108.150", "108.156.144.16", "18.245.60.23"
    };

    public static string[] DefaultLobbyCandidates() => new[]
    {
        "124.156.233.126",
        "43.169.55.10",
        "43.152.186.225"
    };

    /// <summary>
    /// 每个域名的额外候选 IP（域名 → IP 数组）。内置池见 <see cref="HostCatalog"/>，
    /// 这里只用来**追加**，不会覆盖内置 —— 用户知道自己那条线路哪个节点好时填这里。
    ///
    /// 加了这个是因为「钉一个万能 IP」根本行不通：日服、北美、东南亚的大厅是不同的机房，
    /// 同一个 IP 不可能同时最优（2026-12-13 实测：延迟 64 ms 的节点只有 819 KB/s，
    /// 170 ms 的反而 6.7 MB/s）。选哪个由本机实测决定，不该写死在代码里。
    /// </summary>
    public Dictionary<string, string[]> HostSeeds { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 选优结果缓存多少小时。0 = 每次都重新测。
    ///
    /// 默认 12：CDN 边缘节点一到两周才漂一次，但网络状况一天内会变好几次（晚高峰）。
    /// 太短会让「玩私服」每次都等十秒，太长会把晚高峰测出来的烂结果留到第二天。
    /// </summary>
    public int HostPlanCacheHours { get; set; } = 12;

    /// <summary>
    /// 是否在启动时按本机网络自动选 CDN 节点。关掉就用 <see cref="CloudCdnCandidates"/> 的第一个。
    /// </summary>
    public bool AutoPickCdn { get; set; } = true;

    /// <summary>
    /// 是否允许「系统代理开着时，把 <c>cloud.nikke-kr.com</c> 交给 DNS、不钉 IP」。
    ///
    /// 默认 <c>false</c>（永远钉 IP）。2026-12-15 00:18 实况：Clash Verge 又开了系统代理，
    /// 工作台按「代理模式」把 cloud 钉行省掉，可 DNS 那边官方早就 CNAME 到
    /// <c>black.nikke-kr.com</c>（黑洞），客户端资源校验直接
    /// <c>NameResolutionFailure</c> → 弹「系统错误」。
    /// 判定用的 <c>DnsReachable</c> 只能反映「这一刻的 DNS 缓存」，跟几分钟后游戏自己解析的结果
    /// 根本不是一回事 —— 拿它当开关等于把稳定性赌在缓存 TTL 上。
    ///
    /// 钉 IP 的代价只是「cloud 的几十 MB 清单不走代理」（加速器实测 4.9 MB/s 降到 0.3 MB/s，
    /// 几十 MB 也就多等一两分钟），但换来的是必然能解析。要恢复走代理请把这里改 true。
    /// </summary>
    public bool CloudViaProxy { get; set; }

    // ---------------------------------------------------------------- 外观

    /// <summary>自定义背景图，空表示纯色。路径失效自动回落，不报错。</summary>
    public string? BackgroundImage { get; set; }

    /// <summary>背景压暗程度 50~90（百分比），越大字越清楚。默认 66（自定义图）。</summary>
    public int BackgroundDim { get; set; } = 66;

    /// <summary>背景高斯模糊半径 0~24，默认 18。0 = 不模糊。</summary>
    public int BackgroundBlur { get; set; } = 18;

    /// <summary>cover=铺满裁切（默认）、contain=等比留边、stretch=拉伸</summary>
    /// <summary>背景模式：system（系统 Mica/Acrylic）/ image（自定义图）/ solid（纯色）。</summary>
    public string BackgroundMode { get; set; } = "system";

    /// <summary>自定义图填充方式：cover / contain / stretch（v5 从旧 BackgroundMode 拆出）。</summary>
    public string BackgroundFit { get; set; } = "cover";

    /// <summary>裁切焦点水平位置 0~100（50 居中）。</summary>
    public int BackgroundPosX { get; set; } = 50;

    /// <summary>裁切焦点垂直位置 0~100（50 居中）。</summary>
    public int BackgroundPosY { get; set; } = 50;

    /// <summary>额外放大倍数 100~300，配合焦点位置可以框住想露出来的部分。</summary>
    public int BackgroundZoom { get; set; } = 100;

    /// <summary>dark / light / system，默认深色（工作台按深色设计稿走）</summary>
    public string ThemeMode { get; set; } = "light";
    public string BackgroundColor { get; set; } = Laplacehub.Services.ThemeService.DefaultSolidBackground;

    // ── v5：从 settings.json 并入的 GM / 缓存款 ──
    public string BaseUrl { get; set; } = "https://localhost";
    public bool GmAutoConnect { get; set; }
    public ulong GmLastUserId { get; set; }
    /// <summary>用户手动指定的 db.json（空则用服务端目录下的默认路径）。</summary>
    public string DbPathOverride { get; set; } = "";
    public int MailSender { get; set; } = 99;
    public string MailTitle { get; set; } = "GM 补发";
    public string MailBody { get; set; } = "管理员发放的物品，请在邮箱领取。";
    public int MailDays { get; set; } = 30;
    public bool SendByMail { get; set; }
    public List<string> CollapsedGroups { get; set; } = new();
    public int CacheDays { get; set; } = 7;
    public bool AutoPreload { get; set; } = true;
    public int WindowW { get; set; } = 1280;
    public int WindowH { get; set; } = 810;
    public int WindowX { get; set; }
    public int WindowY { get; set; }
    public bool OfflineMode { get; set; }

    /// <summary>
    /// 更新与清单请求的 HTTP 代理，例如 <c>http://127.0.0.1:7897</c>。留空 = 自动：
    /// 先看环境变量 HTTPS_PROXY / HTTP_PROXY，再看本机 127.0.0.1 常见端口是否在监听（见 NetProxy）。
    /// 只作用于更新检查，不接管系统代理，也不影响本机管理接口（回环地址一律绕过）。
    /// </summary>
    public string ProxyUrl { get; set; } = "";

    /// <summary>
    /// 额外「不走代理」的宿主（大小写不敏感，支持子域）。留空即可——国内镜像（ghfast.top / gh-proxy.com /
    /// ghproxy.net / gitee / jsdelivr 等）与回环、内网地址已由 <see cref="NetProxy"/> 内置放行。
    /// 只在自建镜像域名不在内置名单里时才需要补，例如 <c>my-mirror.example</c>。
    /// </summary>
    public string[] ProxyBypassHosts { get; set; } = Array.Empty<string>();
    public string GmUser { get; set; } = "";
    public string GmPassword { get; set; } = "";
    public bool GmRemember { get; set; } = true;
    public bool GmClearOnExit { get; set; }

    public string Author { get; set; } = "嗷润吉";

    public string[] ExcludedDomains { get; set; } =
    {
        "na-community.playerinfinite.com",
        "cloud.nikke-kr.com",
        "cos-dev.nikke-kr.com"
    };

    [JsonIgnore] public string? PrivateRoot => Root;
    [JsonIgnore] public string? ClientRoot => Join(Root, ClientRel);
    [JsonIgnore] public string? ServerDir => Join(Root, ServerRel);
    [JsonIgnore] public string? ServerExePath => Join(ServerDir, "EpinelPS.exe");
    [JsonIgnore] public string? CaPath => Join(ServerDir, "myCA.pem");
    [JsonIgnore] public string? NewsDirPath => Join(ServerDir, @"wwwroot\nikke_launcher");
    [JsonIgnore] public string? PrivateLauncherPath => Join(ClientRoot, @"Launcher\nikke_launcher.exe");
    [JsonIgnore] public string? OfficialLauncherPath => Join(OfficialRoot, OfficialLauncherRel);
    [JsonIgnore] public string? OfficialFallbackPath => Join(OfficialRoot, OfficialFallbackRel);
    [JsonIgnore] public string? ServerLogDir => Join(ServerDir, "logs");
    [JsonIgnore] public string? DbPath => Join(ServerDir, "db.json");
    [JsonIgnore] public string? GmBackupDir => Join(ServerDir, "_gm-backup");
    [JsonIgnore] public string? GameVersionPath => Join(ServerDir, "gameversion.json");
    [JsonIgnore] public string? GameConfigPath => Join(ServerDir, "gameconfig.json");
    [JsonIgnore] public string? ServerBackupDir => Join(ServerDir, "_backup");

    /// <summary>进程扫描根：客户端根 / 服务端目录 / 官服根。</summary>
    [JsonIgnore]
    public string[] Roots
    {
        get
        {
            var list = new List<string>();
            if (ClientRoot is not null) list.Add(ClientRoot);
            if (ServerDir is not null) list.Add(ServerDir);
            if (OfficialRoot is not null) list.Add(OfficialRoot);
            return list.Where(r => !string.IsNullOrWhiteSpace(r))
                .Select(r => r.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }
    // ---------------------------------------------------------------- 兼容记录（替代硬编码启动器版本）

    /// <summary>
    /// 兼容记录：当前构建支持的启动器版本与游戏版本。
    /// 缺省回落到内置默认值（0.0.6.935 / 155.6.11）。
    /// 验证通过前 compatibilityStatus=pending，不允许自动部署。
    /// </summary>
    public CompatibilityRecord? Compatibility { get; set; }

    /// <summary>当前构建的兼容记录（运行时填充，不序列化）。</summary>
    [JsonIgnore]
    public CompatibilityRecord EffectiveCompatibility => Compatibility ?? CompatibilityRecord.Default();

    /// <summary>
    /// 兼容记录数据结构，对应 compatibility.json。
    /// </summary>
    public sealed class CompatibilityRecord
    {
        /// <summary>启动器版本号（如 0.0.6.935）。</summary>
        public string? LauncherVersion { get; set; }

        /// <summary>启动器完整版本名（如 nikke_launcher_0.0.6.935）。</summary>
        public string? LauncherVersionName { get; set; }

        /// <summary>游戏版本号（如 155.6.11）。</summary>
        public string? GameVersion { get; set; }

        /// <summary>游戏版本 ID（如 0.0.0.xxx），可空。</summary>
        public string? GameVersionId { get; set; }

        /// <summary>资源清单 ID，可空。</summary>
        public string? ResourceManifestId { get; set; }

        /// <summary>已验证的服务端构建号，可空。</summary>
        public string? ValidatedServerBuild { get; set; }

        /// <summary>兼容状态：pending / validated / blocked。</summary>
        public string? CompatibilityStatus { get; set; }

        /// <summary>内置默认值（935 / 155.6.11），用于兼容记录缺失时回落。</summary>
        public static CompatibilityRecord Default() => new()
        {
            LauncherVersion = "0.0.6.935",
            LauncherVersionName = "nikke_launcher_0.0.6.935",
            GameVersion = "155.6.11",
            GameVersionId = "0.0.0.75",
            ValidatedServerBuild = "155.6.11",
            CompatibilityStatus = "pending"
        };
    }

    /// <summary>客户端版本文件：sail_files\sail_version.dat。</summary>
    [JsonIgnore] public string? SailVersionPath => Join(ClientRoot, @"sail_files\sail_version.dat");

    /// <summary>...\NIKKEG\Launcher\nikke_launcher.exe → ...\NIKKEG</summary>
    public static string GameRootOf(string exe)
    {
        var dir = Path.GetDirectoryName(exe);
        if (dir is null) return exe;

        return string.Equals(Path.GetFileName(dir), "Launcher", StringComparison.OrdinalIgnoreCase)
            ? Path.GetDirectoryName(dir) ?? dir
            : dir;
    }

    static string? Join(string? root, string rel) =>
        string.IsNullOrWhiteSpace(root) ? null : Path.Combine(root, rel);

    public static string[] DefaultHosts() => new[]
    {
        "global-lobby.nikke-kr.com",
        "jp-lobby.nikke-kr.com",
        "us-lobby.nikke-kr.com",
        "kr-lobby.nikke-kr.com",
        "sea-lobby.nikke-kr.com",
        "hmt-lobby.nikke-kr.com",
        "aws-na-dr.intlgame.com",
        "sg-vas.intlgame.com",
        "aws-na.intlgame.com",
        "common-web.intlgame.com",
        "li-sg.intlgame.com",
        "data-aws-na.intlgame.com",
        "www.jupiterlauncher.com",
        // Level Infinite SDK 的配置/规则下发域名。2026-12-14 23:0x 定位：
        // hosts 漏了它 → SDK 的 `INTL-HTTPPost-10013` 直接打到线上 LI 服务器，
        // 拿到 `{"ret":23111202,"msg":"no matched config error( [match logic]no match )"}`
        // → `OnGameNativeSDKError {"code":101002}` → 启动页弹「系统错误」，游戏停在安装提示。
        // SDK 的 banner/远程配置里硬编码 `https://pass.levelinfinite.com/`，与 intlgame 不是一套域名，
        // 之前一直靠 SDK 本地缓存（INTL/29080/NIKKE/*RemoteConfig）掩盖，缓存一过期就复现。
        "pass.levelinfinite.com",
        "levelinfinite.com",
        // 私服 ResGetServerInfo 下发的 matchUrl，客户端进大厅后做匹配/共斗时用。
        // v1.40.11 及更早的模板漏了它：那台机器上它解析失败（NXDOMAIN），
        // 卡在 InitializeWorldRegistry → GetConfigInternalAsync，弹「无法连线到服务器」。
        "global-match.nikke-kr.com"
    };

    /// <summary>
    /// 必写域名自愈：把 <see cref="DefaultHosts"/> 里缺的补回 <see cref="PrivateHosts"/>。
    ///
    /// 和 <see cref="HealMirrorSources"/> 同一个坑：<c>JsonSerializer</c> 只在 JSON 里没有这个键时
    /// 才用属性初始值 —— 老用户的配置里 PrivateHosts 是 13 条存下来的，改默认值对他们**完全无效**，
    /// 于是「模板补了 global-match」这个修复永远到不了存量机器上。表现就是升级之后依旧弹「无法连线」。
    ///
    /// 只补不删：用户自己加的条目原样保留；顺序也保留（新增的接在末尾）。
    /// </summary>
    public void HealPrivateHosts()
    {
        var current = PrivateHosts ?? Array.Empty<string>();
        var have = new HashSet<string>(current.Where(h => !string.IsNullOrWhiteSpace(h)), StringComparer.OrdinalIgnoreCase);
        var added = DefaultHosts().Where(d => !have.Contains(d)).ToArray();
        if (added.Length > 0)
            PrivateHosts = current.Concat(added).ToArray();

        // CDN 候选同样是「存过空数组就永远空」的坑（JsonSerializer 只在缺键时才用默认值）。
        // 空了就没有可钉的地址 → 1.40.12 会静默少写 cloud 行 → 客户端拿不到 pck 清单。
        if (CloudCdnCandidates is null || CloudCdnCandidates.All(string.IsNullOrWhiteSpace))
            CloudCdnCandidates = DefaultCloudCdnCandidates();
    }

    static bool HasSource(string[]? urls)
    {
        if (urls is null) return false;
        foreach (var u in urls) if (!string.IsNullOrWhiteSpace(u)) return true;
        return false;
    }

    /// <summary>
    /// 镜像源列表为空时补回默认 Gitee 副本。
    ///
    /// <c>JsonSerializer</c> 只在「JSON 里没有这个键」时才用属性初始值——只要存过一次空数组，
    /// 之后无论代码默认值改成什么，读出来永远是空。表现是「兜底看着写了，实际一条都不试」：
    /// 12-13 冒烟把清单主地址指到死端口，报的是「1 个源都不可用」，就是踩了这个。
    /// 想禁用国内副本请把主地址设成 <c>file://</c>（沙箱语义），不要靠清空数组。
    /// </summary>
    public void HealMirrorSources()
    {
        if (!HasSource(ClientManifestUrls)) ClientManifestUrls = DefaultClientManifestUrls();
        if (!HasSource(ServerManifestUrls)) ServerManifestUrls = DefaultServerManifestUrls();
        if (!HasSource(SelfManifestUrls)) SelfManifestUrls = DefaultSelfManifestUrls();

        // GitHub 兜底常量当年写死 154.8.6，升级上来的配置里原样存着旧串 —— 只把「仍等于旧内置值」
        // 的改成当前默认（155.6.11）；用户自填地址一律不动。不迁的话 Gitee 一挂就回落 154 清单。
        if (string.Equals(ServerManifestUrl?.Trim(), LegacyServerGithubFallback, StringComparison.OrdinalIgnoreCase))
            ServerManifestUrl = DefaultServerGithubFallback;
        if (string.Equals(ClientManifestUrl?.Trim(), LegacyClientGithubFallback, StringComparison.OrdinalIgnoreCase))
            ClientManifestUrl = DefaultClientGithubFallback;
    }

    public AppConfig Clone() =>
        JsonSerializer.Deserialize<AppConfig>(JsonSerializer.Serialize(this))!;
}

public static class ConfigStore
{
    static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string ExeDir => AppContext.BaseDirectory;
    public static string? Root { get; private set; }
    public static void SetRoot(string? root) => Root = root;

    public static string AppDataDir => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    public static string LocalAppDataDir => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>便携模式：exe 旁有 portable.txt 时，配置与日志都跟随 exe 目录。</summary>
    public static bool Portable => ConfigPaths.IsPortable(ExeDir);

    /// <summary>配置目录（B11-P1）：默认 `%APPDATA%\Laplacehub`；便携模式为 exe 目录。</summary>
    public static string ConfigDir => ConfigPaths.ResolveDataDir(ExeDir, AppDataDir, Portable);
    public static string DataDir => ConfigDir;
    public static string LocalDataDir => ConfigPaths.ResolveDataDir(ExeDir, LocalAppDataDir, Portable);

    public static string PrimaryPath => Path.Combine(ConfigDir, ConfigPaths.ConfigFileName);

    /// <summary>旧版把配置写在 LocalAppData\Laplacehub\config.json，仅迁移时读。</summary>
    public static string FallbackPath => Path.Combine(LocalAppDataDir, "Laplacehub", "config.json");

    /// <summary>改名前的配置，只在迁移时读。</summary>
    public static string LegacyPrimaryPath => Path.Combine(ExeDir, "NikkeDualClient.json");

    public static string LegacyFallbackPath => Path.Combine(
        LocalAppDataDir, "NikkeDualClient", "config.json");

    /// <summary>日志目录（B11-P1）：默认 `%LOCALAPPDATA%\Laplacehub\logs`；便携模式为 exe\logs。</summary>
    public static string LogDir => ConfigPaths.ResolveLogDir(ExeDir, LocalAppDataDir, Portable);

    /// <summary>备份目录（新闻页/选择器等）；放在配置目录下。</summary>
    public static string BackupDir => Path.Combine(ConfigDir, "backup");

    /// <summary>
    /// 幂等迁移：旧配置 → `%APPDATA%\Laplacehub\Laplacehub.json`，旧日志 → 新日志目录，
    /// 并确保配置/日志/备份目录存在。启动时先调一次，再开日志。
    /// </summary>
    public static void MigrateIfNeeded()
    {
        try { Directory.CreateDirectory(ConfigDir); } catch { /* ignore: 目录创建失败不影响启动 */ }
        try { Directory.CreateDirectory(LogDir); } catch { /* ignore: 目录创建失败不影响启动 */ }
        try { Directory.CreateDirectory(BackupDir); } catch { /* ignore: 目录创建失败不影响启动 */ }

        MigrateConfig();
        MigrateRuntimeLogs();
    }

    static void MigrateConfig()
    {
        // 目标已有配置就不再动（首次迁移后旧文件会被改名，不会重复）
        if (File.Exists(PrimaryPath)) return;

        var adopted = ConfigPaths.AdoptLegacy(PrimaryPath, Portable
            ? new[] { LegacyPrimaryPath }
            : new[]
        {
            Path.Combine(ExeDir, ConfigPaths.ConfigFileName),   // 1.x 的默认位置
            FallbackPath,                                       // 更早的 LocalAppData 位置
            LegacyPrimaryPath,
            LegacyFallbackPath
        });

        if (adopted is not null)
            AppServices.Log?.Info($"配置已迁移到 {PrimaryPath}（原文件：{adopted}）", "config migrated");
    }

    /// <summary>
    /// 1.39.1~1.39.3 的 Save 误写到 LocalAppData\config.json，Load 却读 APPDATA\Laplacehub.json。
    /// 如果旧 fallback 比主配置新，把它回收成主配置，避免用户刚改的路径丢失。
    /// </summary>
    static void RecoverNewerFallback()
    {
        if (Portable) return;
        try
        {
            if (!File.Exists(FallbackPath) || !File.Exists(PrimaryPath)) return;
            if (File.GetLastWriteTimeUtc(FallbackPath) <= File.GetLastWriteTimeUtc(PrimaryPath)) return;

            File.Copy(FallbackPath, PrimaryPath, overwrite: true);
            File.Move(FallbackPath, FallbackPath + ".recovered-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            AppServices.Log?.Info("已回收较新的旧配置：" + PrimaryPath, "config recovered");
        }
        catch { /* ignore: 回收失败不阻断启动 */ }
    }
    static void MigrateRuntimeLogs()
    {
        if (Portable) return;
        var oldLogDir = Path.Combine(ExeDir, "logs");
        var target = Path.Combine(LogDir, "runtime.log");

        if (!File.Exists(target))
        {
            foreach (var old in new[]
            {
                Path.Combine(oldLogDir, "runtime.log"),
                Path.Combine(LocalAppDataDir, "NikkeDualClient", "runtime.log")
            })
            {
                if (!File.Exists(old)) continue;
                try { Directory.CreateDirectory(LogDir); File.Move(old, target); break; }
                catch { /* ignore: 旧日志被占用，下次启动再搬 */ }
            }
        }

        // 旧 exe\logs 下的 console/update/error 一并搬到新日志目录（不覆盖已有文件）
        if (string.Equals(Path.GetFullPath(oldLogDir), Path.GetFullPath(LogDir), StringComparison.OrdinalIgnoreCase))
            return;
        if (!Directory.Exists(oldLogDir)) return;

        foreach (var old in Directory.GetFiles(oldLogDir))
        {
            var dst = Path.Combine(LogDir, Path.GetFileName(old));
            if (File.Exists(dst)) continue;
            try { File.Move(old, dst); }
            catch { /* ignore: 旧日志被占用，下次启动再搬 */ }
        }
    }

    public static AppConfig? Load()
    {
        MigrateIfNeeded();

        foreach (var p in ConfigPaths.ReadCandidates(PrimaryPath, FallbackPath, Portable))
        {
            try
            {
                if (!File.Exists(p)) continue;
                var text = File.ReadAllText(p);

                // schema 迁移：v2/v3 → v4；迁移前原文备份为 *.v{old}.json
                var migration = ConfigMigrator.Migrate(text);
                if (migration.Changed)
                {
                    try
                    {
                        File.Copy(p, Path.Combine(Path.GetDirectoryName(p)!,
                            $"{Path.GetFileNameWithoutExtension(p)}.v{migration.FromVersion}.json"), overwrite: true);
                        File.WriteAllText(p, migration.Json);
                        AppServices.Log?.Info("配置已迁移：" + string.Join("、", migration.Notes), "config migrated");
                    }
                    catch { /* ignore: 迁移写回失败时继续用内存里的迁移结果 */ }
                }

                var cfg = JsonSerializer.Deserialize<AppConfig>(migration.Json);
                if (cfg is null) continue;
                RepairServerPath(cfg);
                cfg.HealMirrorSources();

                // 老配置里 PrivateHosts 是存下来的旧模板（13 条），改默认值对它们无效 ——
                // 不补 global-match 就会一直复现「无法连线到服务器」，见 HealPrivateHosts 注释。
                var hostsBefore = cfg.PrivateHosts?.Length ?? 0;
                cfg.HealPrivateHosts();
                if ((cfg.PrivateHosts?.Length ?? 0) != hostsBefore)
                    AppServices.Log?.Info($"hosts 模板已补齐到 {cfg.PrivateHosts!.Length} 条（新增 global-match 等）", "hosts healed");

                // 旧配置：PrivateRoot → Root + 相对段；不移动文件
                if (string.IsNullOrWhiteSpace(cfg.Root) && !string.IsNullOrWhiteSpace(cfg.LegacyPrivateRoot))
                {
                    var (root, client, server) = RootResolver.DeriveOld(cfg.LegacyPrivateRoot);
                    cfg.Root = root; cfg.ClientRel = client; cfg.ServerRel = server; cfg.LegacyPrivateRoot = null;
                    try { File.WriteAllText(p, JsonSerializer.Serialize(cfg, Options)); } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
                    try { AppServices.Log?.Info("已按旧布局推导根目录：" + root); } catch { /* ignore: 清理/探测失败不影响主流程（I2 统一标注） */ }
                }
                return cfg;
            }
            catch { /* 配置损坏就当没有，走重新发现 */ }
        }
        return null;
    }


    /// <summary>
    /// 原子写：先写 .tmp，再把旧文件复制成 .bak，最后 Move 覆盖。
    /// 直接 WriteAllText 时，写到一半断电/被杀就是一个半截 JSON，下次启动等于配置全丢。
    /// </summary>
    /// <summary>
    /// 修掉「配置指向 EpinelPS.bak-* 备份目录」的历史问题：优先改回同级的 EpinelPS；
    /// 只有备份、没有正式目录时，把备份改名为 EpinelPS（改不动就保留并继续）。
    /// </summary>
    static void RepairServerPath(AppConfig cfg)
    {
        if (string.IsNullOrWhiteSpace(cfg.Root) || string.IsNullOrWhiteSpace(cfg.ServerRel)) return;

        var current = Path.Combine(cfg.Root, cfg.ServerRel);
        var name = Path.GetFileName(current);
        var isBackup = name.Contains(".bak-", StringComparison.OrdinalIgnoreCase);
        if (!isBackup && Directory.Exists(current)) return;

        var fixedDir = Path.Combine(cfg.Root, "EpinelPS");
        if (File.Exists(Path.Combine(fixedDir, "EpinelPS.exe")))
        {
            cfg.ServerRel = "EpinelPS";
            return;
        }

        if (isBackup && Directory.Exists(current) && !Directory.Exists(fixedDir))
        {
            try
            {
                Directory.Move(current, fixedDir);
                cfg.ServerRel = "EpinelPS";
                AppServices.Log?.Info("服务端目录已从备份恢复：" + fixedDir, "server path repaired");
            }
            catch { /* ignore: 目录被占用时保留原路径，下次启动再修 */ }
        }
    }

    public static string Save(AppConfig cfg)
    {
        MigrateIfNeeded();

        cfg.SchemaVersion = ConfigMigrator.CurrentVersion;
        // B11-P1 后 DataDir=配置目录，永远写 PrimaryPath；不要再写旧的 LocalAppData\config.json
        var target = PrimaryPath;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);

        var tmp = target + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(cfg, Options));

        try
        {
            if (File.Exists(target)) File.Copy(target, target + ".bak", overwrite: true);
        }
        catch { /* 备份失败不能挡住保存 */ }

        File.Move(tmp, target, overwrite: true);
        return target;
    }

}
