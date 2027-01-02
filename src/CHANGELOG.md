## 未发布 · 2027-01-02 · Hosts 编辑与切服保护

- 需求：补回本地 Hosts 稳定性修复，避免残缺区块误删其他配置、测速直接覆盖以及官服入口无效时先停私服。
- 改动：校验区块完整性，保存前核对外部变更并生成唯一备份；测速先预览再确认应用，支持取消、放弃编辑及备份预览；保留第三方入口和失败区服的旧映射，代理不继承 cloud 钉行，官服入口可用后才停止私服；深浅色状态文字沿用主题资源。
- 验证：新增 9 项 Hosts 稳定性回归，全量 480 项单测通过、0 跳过；严格架构门禁及 7 项边界回归通过；单文件自检 62 项通过，更新/存档/Hosts 深浅色 6 个实窗通过，Hosts 状态文字修正后双主题再次截图复验。

## 未发布 · 2027-01-02 · 下载续传与双端更新恢复

- 需求：补回本地下载中断恢复、一键更新私服及失败回退，避免客户端与服务端目标不一致或覆盖中断后残留半更新状态。
- 改动：续传核对 Range、长度和强 ETag；并行读取镜像并保留最高版本选择、分卷缓存和下载日志；客户端复用现有安装事务，服务端先同卷暂存并校验后切换，只恢复本次备份；双端更新防降级、隔离官服目录并统一任务互斥与失败状态。
- 验证：双端升级成功保档及坏服务端包回退改为真实执行的隔离集成测试；全量 480 项单测通过、0 跳过，Release 构建 0 警告/0 错误、62 项单文件自检及严格架构门禁通过，深浅色更新页实窗确认新增入口可见。

## 未发布 · 2027-01-02 · 本地查缺补漏

- 需求：补回本地已完成但远端遗漏的存档定位修复，避免旧备份路径让 GM 写入错误副本。
- 改动：当前工作空间内优先定位运行中的服务端和配置服务端，刷新及手选统一核对，扫描跳过备份目录，诊断包增加实际存档路径；保留便携工作空间隔离。
- 验证：新增存档优先级、备份排除及跨工作空间隔离回归；构建、完整单测和严格门禁结果记入工位记录。

## 1.44.2 — 2027-01-02

- 需求为通过正式 CI 严格门禁并完成双渠道发布，保留既有游戏和运行配置。
- 页面字号与圆角引用既有 token，保持视觉尺寸；主题字典纳入 token 定义范围。
- 页面服务端窗口提示统一使用应用对话框。启动早期和致命错误的原生提示集中隔离，页面调用仍被门禁拦截。
- 补齐本地配对库、竞技场快照和冠军配置读取失败日志，损坏的冠军决赛配置显示为未就绪。
- 本地 Release 构建 0 警告、0 错误，442 项单测、7 项门禁边界回归及严格零基线架构门禁通过。发布包自检、窗口、更新回退和双渠道结果随正式验收记录提供。

﻿## 1.44.1 — 2027-01-02

- 需求为正式功能复验与 Gitee 正常发布，沿用轻量工作台包和既有游戏资源。
- 两张内置 PNG 无损压缩，尺寸、颜色模式及逐像素内容一致，减少发布体积以适配 Gitee 单附件 100 MB 限制。1.44.0 原包保留。
- 固定版本构建资源清单和下载校验入口补齐启动器、内置客户端补丁、种子清单和 16 个服务端补丁，修复干净仓库 CI 构建缺件。
- 1.44.0 隔离更新与回退通过，71 项配置及测试存档、日志、备份文件保持一致，438 单测、62 自检和架构门禁通过。1.44.1 发布验收正在执行，现有游戏与运行配置保持不变。

## 1.44.0 — 2027-01-02

### 拉普拉斯主题与页面排版
- 蓝黄漫画风、纯黑夜间背景和拉普拉斯素材统一启动、登录、导航与存档页面。官服日历使用矢量图标，弹出选项限制在窗口内。

### 下载与实时日志
- 下载任务独立管理，按任务保存日志。运行、服务端、操作和指标日志跟随最新记录。分卷并发、已校验缓存复用、多源回退和整包回退完善下载体验。

### 存档、GM 与资源
- 内置种子账号匹配后预填初始凭据，备份还原在后台执行。GM 分类与资源索引补齐，增加突袭博物馆入口，完善竞技场资源、冠军决赛前置检查和刷新操作。
- 内置客户端补丁、155.6.11 / 935 分发资源及 16 个服务端补丁。完整包采用便携数据隔离，原有游戏目录和真实存档保持不变。

### 验证范围
- 本次重新执行构建、单测、架构门禁、发布自检和真实窗口检查，结果记录在发布验收报告。
- 游戏内登录、战斗、冠军决赛模拟和 GM 写操作未执行。官服排期覆盖到 2027 年 1 月 22 日北京时间 04 时，后续公告需要更新数据。
## 未发布 · CHG-20270101-08

- 官服日历改为矢量图标，统一侧栏对齐。运行、服务端、操作及指标日志自动跟随最新记录，下载任务独立记录。
- GM 按用途分组，补充突袭博物馆关卡、两种模式战绩读取、保存和重置。保存前检查账号及服务端记录。
- F5 刷新工作台，Ctrl+F5 重新加载资源目录。发放页保留仍可见的选择与数量。游戏重登单独确认。
- 冠军决赛校验发布状态和锁阵编号。启动页运行维护可检查两套资源索引，确认后才复制并校验，旧目录保留为备份。

## 未发布 · CHG-20270101-07

- 启动页和侧栏使用拉普拉斯漫画分栏。新增官服日历，招募期间展示桃乐丝立绘，活动、卡池和资源索引按公告排期排序。
- 国际服公告以北京时间显示，截止时刻即失效。排期内自动切换，下一期需要新公告数据。静态表 ID 不作为开放依据。
- 活动与卡池分别提供「按官服勾选」，不自动提交。私服全局时间偏移与游戏内实际开放逻辑保持原样。

## 未发布 · CHG-20270101-06

- 夜间主背景改为纯黑，启动横幅改用拉普拉斯群像。安装与更新移至工具区，启动选项和维护工具改为窗口内展开。
- 竞技场 Web 文件随 EXE 内置。新增桃乐丝：女神、爱莉的头像、立绘、技能名称与 22 条突破映射。
- GM 指令支持分类和参数检索。新增 155.6.11 资源索引，角色和道具可填入表单，其他资源可复制 ID。
- 同步 179 条卡池、966 条点唱机 ID 和活动资源代号。新增 RAID RUSH 与 Fairy Tales 快捷筛选，未增加战斗服务。

## 未发布 · CHG-20270101-05

- 启动器新增下载管理，可筛选任务、查看进度和取消选中的任务。版更管理保留入口。
- 下载日志按任务写入 logs/downloads，独立于通用日志。页面展示本次运行最近 50 个任务，每个任务显示最近 500 条。

## 未发布 · CHG-20270101-04

- 用 15 张无字透明表情调整拉普拉斯主题。启动、登录、工作空间和存档页面分别使用独立插画。
- 侧栏显示连接状态，下载和备份操作配合不同表情。空备份列表显示首次备份指引。

## 未发布 · CHG-20270101-03

- 拉普拉斯蓝黄主题、角色横幅与导航。启动检测可后台继续，首页增加安装与更新入口。
- 优先定位当前工作空间。匹配内置账号时为本机空白登录表单填入初始值，不自动发起登录。
- 后台备份与还原，检查压缩包内容与数据库格式，备份文件名防重，替换失败恢复原文件。
- 分卷双路下载、顺序拼接，空间有限时单路，复用同次任务的线路选择并合并进度通知。

## 未发布 · CHG-20270101-02

- 客户端补丁按清单摘要匹配内置包，未匹配则沿用下载流程。服务端功能补丁仍独立管理。
- 下载保留测速后备选线路，复用已校验分卷，检查可用空间。安装和更新先完整解压，替换失败时尝试恢复原文件。
- 优化首次路径选择、更新流量提示、下载记录及文本框高度。EpinelPS 原生日志和控制台可切换，后台增量读取，区分实时与历史，增加状态分色与常见凭据遮盖。

## 未发布 · CHG-20270101-01

- 增量下载或校验失败时提示大小并回退整包。取消不会触发回退。分卷的 GitHub 备用链接也使用清单代理。

## 1.43.2 — 2027-01-01（GitHub / Gitee 双通道）

### 升级链路三处修复
- **GitHub 兜底常量 154 → 155**：`Core/AppConfig.cs` 的 `ServerManifestUrl` / `ClientManifestUrl` 默认值改指 `server-155.6.11` / `client-155.6.11`；`HealMirrorSources` 把老配置里仍等于 154 旧内置串的地址就地迁到 155（自填地址不动），避免 Gitee raw 全挂时回落 154 清单。
- **客户端分卷补备用源**：`Core/ClientManager.cs` 的 `DownloadAsync` 调 `DownloadPartsAsync` 时补传 `m.MirrorRules`（此前漏传，客户端 base 分卷没有 GitHub 备用源，Gitee 限流即卡死；服务端分卷那边一直有传）。
- **清掉 841 遗留文案**：`ClientManager`（补丁读取/启动器替换日志）、`ClientPatcher.Missing`、`CheckReportWindow` 体检详情、`UpdatePipeline` 演练报错全部改为读兼容记录（0.0.6.935），功能行为未变；README / 使用说明 / `--net-check` 样例链接同步 155。

### 验证
`dotnet build src\Laplacehub.sln -c Release -warnaserror` 0 警告 0 错误；`dotnet test` 通过（新增旧配置 154 兜底迁移、自定义兜底保留、默认常量钉 155 三条用例）；`--selftest` 62 项全过；`架构体检.py --gate` 通过。

## 1.43.1 — 2027-01-01（GitHub / Gitee 双通道）

### 服务端功能探针补 16 号（155 静态表适配）
`Core/ServerFeaturePatches.cs` 的 `Catalog` 新增 `16 155 静态表适配`：`qa-261231-12c`（UTF-16，`StaticDataController.Info` 的 155 静态表四元组）与 `DispatchUnlockField155`（ASCII，`JsonStaticData.DispatchRecord` 第 13 字段），与 `双服切换\补丁\build-server.ps1` 的 28 项探针同步。此前 `Catalog` 只有 01–15，工作台预检 155 服务端程序/155 整包时不会校验这两个标记。

### 验证
`dotnet build src\Laplacehub.sln -c Release -warnaserror` 0 警告 0 错误；`dotnet test` **387** 通过（新增 `StaticData155PackMarkersRequiredForPatch16`：只有 155 四元组时 16 号报缺少 `DispatchUnlockField155`，补全后探针通过）；`--selftest` 62 项全过；`架构体检.py --gate` 通过。

## 1.43.0 — 2026-12-31（已发布：GitHub v1.43.0 / Gitee v1.43.0 已同步）

### 单角色养成
「玩家数据」页新增单角色养成：按角色名 / Tid / NameCode / Csn 搜索并选择角色，单独修改等级（1–999）、爆裂技能与技能 1/2（1–10）、核心突破档位（自动联动 Tid 与 Grade，档位取自 155 客户端 CharacterTable 的 2,084 条变体）和好感等级（上限随突破档位校验）；写入前自动备份存档，写入后自动让服务端 reload-db，可选让客户端重登。

### Hosts 选优提速与百分比进度
选优引擎按 nikke-hosts-studio 思路重做：候选快速 TCP 预检（800ms，IP 级 180 秒缓存 + 并发合并）、证书校验缓存、网关稳定性按 IP 缓存、资源域名先 256KB 粗测再对前 2 名做 2MB 正式测速；域名内与域名间全部并行（12 路扫描、24 路候选准备），单域名候选上限 16、每协议族最多查 6 个。国际服 49 域名全量强制重测由 3 分 43 秒降到约 30 秒；启动页与 Hosts 窗口进度条显示 0–100% 百分比与「[n/N] 域名 → 结果」实时文案。

### 环境检查与启动修复
官服基线（无私服区块 + 私服证书已卸 + 443 空闲）不再误报环境检查未通过，切换模式后立即刷新快照；935 启动器适配（官方原版 exe + 锁 cacert.pem 注入私服 CA）。

### GM 名称字典 155 与指令补全
三份名称字典用 155 客户端本地化表重建（gm_names 46,015 / gm_char_tids 2,084 全解析 / name_map 61,724），活动类型映射 33→69 全枚举，GM 命令目录 27→30。

### 验证
`dotnet build src\Laplacehub.sln -c Release -warnaserror` 0 警告 0 错误；`dotnet test` 386 通过（新增单角色规则/写档回环与选优缓存/进度/规模用例）；`--selftest` 62 项全过；`--host-plan --intl` 49/49 域名可用、约 30 秒；玩家数据页浅色/深色截图与 Hosts 选优进度截图验收通过。
- 发布：源码 tag `v1.43.0`（main `f36d720`）已推 GitHub；GitHub Release [v1.43.0](https://github.com/theifxzx666-blip/Nikke_Laplacehub/releases/tag/v1.43.0) 已上线（zip 94,882,793 B / sha256 `968949ce…e865` + manifest.json，回读一致）；Gitee 因缺 `GITEE_TOKEN` 未同步，国内暂走 ghfast / gh-proxy 镜像。

## 未发布 — 2026-12-31 · 环境检查官服基线误报修复（162 版）

### 问题

点过「玩官服」后 hosts 摘掉私服区块、私服根证书卸载，启动页仍报「环境检查未通过：私服 hosts 映射缺失(ENV-0104)，根证书未安装(ENV-0105)」；并且「玩私服」切回去之后旧快照不会刷新，横幅继续挂着（日志 `[环境检测] 未完成 … 原因=hosts:未写入私服区块; cert:根证书未安装`）。

### 改动

- `EnvCheckService.AdjustForOfficialBaseline`：官服基线（`Env.Mode == 0`：无私服区块 + 私服证书未装 + 443 空闲）时把 `hosts` / `cert` 两项降为正常并注明「官服模式」，其它失败项（客户端、路径、端口占用）照常报；`RunAsync` 末尾接入。
- `LaunchPage.RunEnv` 的 `finally` 增加 `RefreshEnvReportAsync`：每次切完模式重采一次环境快照（`SetEnvReport` → 状态栏/横幅同步刷新）。
- 测试：新增 `EnvCheckTests` 3 项（官服基线不报、非基线照报、不掩盖其他失败项），总数 353 → **356**。

### 验证

`dotnet build -c Release -warnaserror` 0/0；`dotnet test` **356**；`--selftest` 62；发布 `hub_publish_162` → `E:\[3]Nikke\Laplacehub\Laplacehub.exe` sha256 `fee5416b…`（旧版备份 `.old-20261231-2147`）。运行中的进程需重启后生效。

## 未发布 — 2026-12-31 · GM 名称字典升 155 + 指令补全

### 为什么改

新版角色 / 道具 / 活动在 GM 工具里搜不到：三份名称字典还是 11-01 用 154 客户端本地化表生成的；活动类型映射也只收了 33 个 `EventSystemType`。

### 改动

- 字典：用 155 客户端 12 张 `Locale_*.sqlite` 重建（旧字典打底、只增不删）——`gm_names.json` 42,783 → **46,015**、`gm_char_tids.json` 2,084 条 **0 未解析**、`name_map.json` 43,329 → **61,724**。`Character:474` → 桃乐丝：女神、`Item:piece_474` → 桃乐丝：女神备用躯体、`Item:box_gacha_event_currency_material_043` → 白色王冠 等可查。
- `EventTypeNames.Map` 33 → **69** 条，覆盖 `EventSystemType` 全枚举（`Known` 放开 GachaPayback / FieldCollectEvent / TicketGachaEvent / EventTextAdvPlus / DiceTrack 等）。
- `EventsView`：服务端旧本地化表查不到的 localkey 用内置 155 字典再翻一次（`LocalizeName`），翻不到才回落资源代号。
- `CommandCatalog` 27 → **30**：补服务端 935 已有但未收录的 `arena-final-settle` / `arena-final-reset` / `add-locale`，新增「竞技场」分类；`SelfTest` 断言同步 30。

### 验证

`dotnet build -c Release -warnaserror` 0/0；`dotnet test` **353**；`--selftest` 62（NameDb 46,015、命令 30）；发布 161 版 `E:\[3]Nikke\Laplacehub\Laplacehub.exe` sha256 `002f9791…f5539f1`（旧版备份 `.old-20261231-2125`）。运行中的旧进程需重启后才加载新字典。

## 未发布 — 2026-12-31 · 935 启动器适配（官方 exe + 锁 cacert.pem）

### 为什么改方案

935 启动器对 `Launcher\nikke_launcher.exe` 做 Authenticode 签名校验（改任意字节，包括只换内嵌 CA 包，都报「文件校验失败 (0.2)」并在 5 秒后退出；实测只改 PE 校验和字段不触发，确认是签名校验而非纯哈希）。旧方案「内置补丁版 exe（内嵌 CA 包并入私服 CA）」走不通。

### 新方案（已真机全链路验证）

- `assets\launcher-0.0.6.935.exe` 换回**官服原版**（SHA-256 `9281ae230476cf2bf27b54c31d65fbd1fde7779312ecba6eb8191b5c49f97a0d`），Launcher 目录其它文件（含 `intl_service\intl_cacert.pem`）一律不改。
- 启动器 HTTP 信任链读的是 `Launcher\cacert.pem`（每次启动由 exe 内嵌官服 CA 包重写）。`ClientGuard.CaFiles` 增加该项：`Probe`/`Repair` 把私服 CA 追加进去；`Runtime.StartClient` 在启动器启动前调用 `ClientGuard.HoldCacert`，以「只共享读」句柄锁住该文件直到启动器进程退出——启动器启动时重写失败，继续使用盘上带私服 CA 的版本。
- `ClientManager`：`PatchTouched` 增 `Launcher/cacert.pem`；`ApplyPatchesAsync` 的 CA 追加目标改为 `game\...\intl_cacert.pem` + `Launcher\cacert.pem`；`GetPatchStatusAsync` 两份都要含 CA；`RestorePatchesAsync` 增 `Launcher\cacert.pem`。
- 登录口令是明文 `<本地测试口令>`（启动器会对输入做 MD5 再 POST，`md5("<本地测试口令>")` = 库里存的 `<md5 摘要>`）；不要直接填 32 位 hex（会被二次哈希，且密码框有 20 字符上限）。

### 验证

- `dotnet build src\Laplacehub.csproj -c Release -warnaserror` 0 警告 0 错误；`dotnet test` 342 通过（新增 `HoldCacert` 2 项 + Repair/Install 断言）；单文件发布 `--selftest` 62 项全过。
- 部署 `E:\[3]Nikke\Laplacehub\Laplacehub.exe`（SHA-256 `3a433e84565d6076fe7dd2b00954845003f57f3f385778f0b196cf47fa9338f9`）。
- 真机（E:\[3]Nikke，Windows 11）：点「玩私服」→ EpinelPS 起（443）→ `cacert.pem` 200,116 → 201,260 B（119 证书，含 myCA）→ 官方 935 启动器（哈希保持 `9281ae23…`）无 0.2 弹窗 → 登录 `123@qq.com / <本地测试口令>`（`login-debug.txt` 记到 `<md5 摘要>`）→ 启动 → `nikke.exe` 进大厅。

## 未发布 — 2026-12-31 · 官方 hosts 全表方案（参考 nikke-hosts-studio）

### 为什么改

官服经常「无法登录 / 加载错误」：私服残留的 `127.0.0.1`/`0.0.0.1` 行、同名域名多条 IP 并存、旧官方方案只钉网关+CDN（缺主域名、账号、论坛域名），加上本机 DNS 把 `nikke-*.com` 污染成 127.0.0.1、`cloud/cos-dev/*-lobby/*-match` 污染成 0.0.0.1。参考社区工具 nikke-hosts-studio（Go+Wails，`sa-yuki/nikke-hosts-studio`）重做官方方案，**私服（`PrivateHosts`→127.0.0.1 + 真 CDN）与官服（49 域名实测）各一套、写入时互斥**。

### 改动

- `HostCatalog`：`IntlTargets` 17 → 49 条。核心 5（`nikke-jp/kr/en.com` + `cloud` + `cos-dev`）、网关 12（`*-lobby/*-match`）、账号 16（`pass/api-pass/content/account.levelinfinite.com`、`li-sg.intlgame.com`、`global.captcha.gtimg.com`、`sg.captcha.qcloud.com`、`openapi.smartlink.intlgame.com`、`onetrust`、`aihelp`、`cdn-go.cn`、`sg-dr.intlgame.com`、`google-analytics/googletagmanager` 等）、论坛 16（`blablalink.com` 系、`playerinfinite.com` 系、`common-web.intlgame.com`、`rumt-sg.com`、`aws-na(-dr).intlgame.com`、`sg.intlgame.com` 等）；`RoleAccount`/`RoleForum` 新角色；`Seeds` 补齐各域名内置候选（取自参考工具 2026-12-23 验证值）。
- `HostPlan`：网关域名加稳定性采样 `StabilityScoreAsync`（预热 1 + 连续 10 次 TCP 443，`P95 + 抖动(P95−P50) + 尖峰×80 + 失败×500`，越低越稳），`IpScore.StabilityMs`，`Rank` 用稳定性分排；资源域名吞吐只测延迟前 3 个候选（不再 16 个逐个测）；**修复候选注入**：原来用 `cloud` 行的 IP 给所有域名当候选（账号/论坛域名被选到 CloudFront IP，通配证书还能过），改为 `HostsIpsFor(domain)` 只取本域名现有行；TLS 握手失败重试一次 `ShouldRetryTls`（TCP 已通但握手超时才算，2026-12-31 实测 `sg-act.playerinfinite.com`/`sg-dr.intlgame.com` 节点可达但并发探测下 5s 内没握完手）。
- `HostsManager`：官方区块头 `schema=2`（`IsOfficialSchemaStale` 判旧版）；`OfficialDomains()` 取全表；`CountLiveLobby/FindLobbyIp` 只认 `CloudCdn.IsUsable` IP；写前统一压注释 `ShadowLoopbackOfficial`（回环/黑洞 IP 的官方域名生效行）与 `ShadowBlockedByPins`（区块外与钉行同域名的生效行，防同名多 IP）；`ParseOfficialRows`；单 IP 兜底 `EnableOfficial(cfg, ip)` 保留。
- `EnvController.GoOfficial`：`schemaStale`（旧版官方区块）触发一次全表重测重写；目标改 `HostCatalog.IntlTargets`。
- 测试：`HostPlanTests`/`PrivateHostsTemplateTests` 新增回环/同名清理/稳定性排序/Seeds/schema 判定/重试判据等（342 → 353）。

### 验证

- `dotnet build src\Laplacehub.sln -c Release -warnaserror` 0 警告 0 错误；`dotnet test` **353 通过**；单文件发布 `--selftest` 62 项全过。
- `Laplacehub.exe --host-plan --intl` 全量实测：**49/49 个域名选到可用 IP**（`sg-act.playerinfinite.com` 43.134.152.232 87ms、`sg-dr.intlgame.com` 101.32.113.182 54ms）。
- 部署 `E:\[3]Nikke\Laplacehub\Laplacehub.exe`（SHA-256 `e6a638be3983c747d93c3af830339ee33bf622781ee449d9906a9fa0c624af4b`）。
- 真机切换（160 版）：玩私服 → 私服区块 19 生效/16 回环、CA 安装、EpinelPS 起；玩官服（缓存命中 5.5s）→ `hosts 写入 49 条，清理 41 条旧/回环条目 → 48 个域名各写各的 IP … 检测到代理，资源 CDN 不钉`，含 sg-act/sg-dr，区块 `schema=2 … domains=48`，区块外 loopback 生效行 0、私服区块已摘、CA 卸载 1 张，官方启动器 → `nikke.exe` 进游戏。

## 1.42.2 — 2026-12-24（测试）

### 冠军决赛「立即结算」两处修复（UI 端到端实测发现）

- `ApiClient`：`RunCmd` 单独走 240s 超时的 HttpClient（原来全局限 30s；冠军决赛 5 回合模拟实测会超过 30s，被掐断时报 `The request was canceled due to the configured HttpClient.Timeout of 30 seconds elapsing`）。
- `ChampionSimulatorProbe`：探活改用 `IPGlobalProperties.GetActiveTcpListeners()` 查监听表，不再去 `TcpClient.ConnectAsync`。原探活连接会让客户端内 `ChampionArenaSimulatorRunner` 的单线程 Server 读到 0 长度后卡死——之后真实模拟请求永远等不到回包（`冠军模拟器不可用（127.0.0.1:12345）：IOException: 无法从传输连接读取数据`）。
- 测试 338 → 340（新增 `ChampionSimulatorProbeTests` 2 项）。

## 1.42.1 — 2026-12-24（测试）

### 冠军决赛模拟器并入 ACE hook

- `acehook2.dll` 在去 ACE 基础上增加冠军模拟引导：等 `InitializeStep1Async` 后解析 IL2CPP，等大厅 `LoadSceneAsync(LobbyUnit).Run:` 后再等 20 秒，调 `ChampionArenaSimulatorRunner.Run()`，监听 `127.0.0.1:12345/12346`。`acehook2.dll` 114,688 B，SHA-256 `1a357b89…d965`。
- 主路径（`AceHookEnabled=true`）下 `EnsureSodium` 只保证普通私服配对版 sodium（358,400 B），不再装 sodium 竞技场代理；关闭「去除 ACE」时保留旧 sodium 代理 fallback。
- `AceBypass` 注入失败重试 10→200 次，并把退出码 `0xFFFFFFFF` 当作失败（原来只看 `!=0`，会误判成功）。
- `ArenaModule.finalNow` 等待监听端口 20s→45s，提示改为“进入大厅并加载完成后约 15 秒”。

### 服务端补丁 15

`15-staticdata-route.patch`：新增 `StaticDataController`，`GET http://localhost:80/staticdata/get` 返回模拟器所需 StaticDataInfo（与 Android sidecar 同款 JSON）。路由写成绝对模板 `/staticdata/get`，便于产物探针断言。

### 验证

`dotnet build src\Laplacehub.csproj -c Release -warnaserror` 0 警告 0 错误；`dotnet test src\Laplacehub.sln -c Release` 338 通过；服务端 26 个探针全过；真机：私有客户端 → acehook2 注入 → 进大厅 20s 后 `Run()` exc=0 → 12345 监听 → test_request 5 回合 (1,005,210 B)。详见 ACE 方案目录 `自检回执_20261223_融合.txt`。

## 1.42.0 — 2026-12-23（测试）

### ACE 处理选项卡
左侧「工具」组新增「ACE 处理」页：显示内嵌 hook、ACE 原件、私服客户端注入状态和 ACE 驱动/服务状态；可在页面开关「启动私服时自动去除 ACE」，并对运行中的私服客户端执行「立即注入」。沿用 `AceBypass`（进程内注入 `acehook2.dll`，不改磁盘 `ACE-Base64.dll`），官服启动不注入。

### 验证
`dotnet build src\Laplacehub.sln -c Release -warnaserror` 0 警告 0 错误；`dotnet test` 337 通过；`架构体检.py --gate` 通过；`--ui ace` 深色截图通过；1.42.0 单文件包干净目录 `--ui ace` 复测通过。本轮未重新触发真实游戏启动（用户客户端仍在运行）。

## 1.41.0 — 2026-12-18（已发布）

### PVP 管理
新增 `Features/Arena`（IFeatureModule `arena`）：存档同步、队伍/独立 Bot 读写与重载、冠军决赛锁阵、战报读取、账号隔离、215 角色资源、缺角发放、写入回读、确认框与小窗口编队修复。Arena Web 图片压缩为 WebP（478MB → 19MB）。

### 冠军决赛原生模拟与回放
服务端补丁 14 接入原生模拟器（127.0.0.1:12345），生成 5 回合 `NetChampionArenaSimResult` 与 raw-DEFLATE `SpotEventLogPack`；`/arena/champion/replay` 直出原生回放并把 `Platform` 写为 `WindowsPlayer`；`arena-final-settle` 返回具体失败原因；重置时清理每回合 replay。工作台补 14 探针、结算前检查模拟器端口、`ResetFinal` 清理 replay。

### 服务端补丁 11–14
11 装备词条去重与重抽；12 竞技场常开、冠军组/对局列表、防守队与战斗包对齐；13 保留竞技场原始槽位；14 包含 PVP 工作台接口、购票、不限次数、战力与特殊队伍修复、冠军决赛列表与原生模拟/回放。

### 客户端资源
本版本不更新客户端资源；保持 client-manifest 154.8.6 与 client-patches-154.8.6.zip 原样。

# 更新日志

## 历史记录

### 2026-12-19 · 私服去 ACE 启动（CHG-20261219-01，未发布）

- 需求：私服客户端启动时不再加载 ACE；不修改磁盘上的 `ACE-Base64.dll`（游戏会校验文件与签名）。
- 改动：新增内嵌 `assets\acehook2.dll` 与 `Core\AceBypass.cs`；`EnvController.GoPrivate` 在打开私服启动器前挂后台监视，等本次启动的 `nikke.exe` 出现后立即注入。启动页「启动选项」新增「去除 ACE」开关（`AppConfig.AceHookEnabled`，默认开）。
- 回滚：关闭开关即可；磁盘上的 ACE、客户端文件、注册表均未改动。
- 验证：`dotnet build src\Laplacehub.sln -c Release -warnaserror` 0 警告 0 错误；`dotnet test` 335 通过；`架构体检.py --gate` 通过；真实跳 ACE 流程已在 `正式产物\ACE移除方案_20261218` 验证（标题屏 → LOADING，无 ACE 驱动/进程）。

### Laplacehub 1.40.18 本地验收（CHG-20261215-02）

- 需求：启动检查复用、日志跟随与分级、主题可读性、卡池批量操作及活动配置风险提示。
- 改动：启动体检只读，避免界面线程同步测速和自动写入 hosts 或证书。复用同一版更视图，恢复下载订阅，区分旧清单和摘要异常。空目录显示未安装，指标测试独立执行。SQL 原文逐行展示并补常用中文注解。标题图标改为矢量路径。卡池只改筛选结果，活动新增项检查类型与引用，读取失败禁止保存。
- 验证：Win10 独立便携目录深浅色截图、模拟下载、单测与包内自检。未登录 GM，真实活动兼容性与原生窗口激活待验证。未发布。

### HostsTool 测速同步（CHG-20261215-01）

- 资源 CDN 采用并发 Range 测速，对端不支持分段时回退原测速。私服映射沿用现有规则。

## 1.40.17 — 2026-12-15（测试）

### 「系统错误」再现：代理模式下 cloud 钉行被删，资源校验 NameResolutionFailure

> 00:18 点「玩私服」后又停在启动页弹「系统错误」。`Player.log` 这次给的是真凭据：
> `[ERR] GetVersionAsync failed: https://cloud.nikke-kr.com/.../pck/latest-659.txt`
> → `WebException: Error: NameResolutionFailure` → `View: None → SystemDialogBeforeInstall`。

- **根因**：Clash Verge 又把**系统代理**打开了（`ProxyEnable=1`、`127.0.0.1:7897`）。
  `CloudCdn.Resolve` 里那条「系统代理开着 + `DnsReachable` 返回 true → 不钉 IP」的分支命中，
  于是写 hosts 时**故意省掉 `cloud.nikke-kr.com` 钉行**（还把区块外旧的钉行注释掉）。
  可官方早把这个域名 CNAME 到 `black.nikke-kr.com`（0.0.1 级黑洞），
  `DnsReachable` 只是「这一刻 DNS 缓存里有条旧记录」，几分钟后游戏自己解析就是 NXDOMAIN。
- **修**：新增 `AppConfig.CloudViaProxy`（默认 **false**），代理分支改成必须显式开启。
  默认永远钉 IP —— cloud 只用来取几百 KB 的 pck 清单，直连慢一点（实测 0.3 vs 4.9 MB/s）
  远好过「解析失败弹系统错误」。
- **验证**：本机 proxy 开着的状态下，`43.174.12.42` / `18.245.60.23` / `108.156.144.16`
  三个节点 `latest-659.txt` 均 HTTP 200（139 B，fd 588673 / saus 588479）。

## 1.40.16（测试）

- 首轮状态探测与启动路径恢复移到后台，首轮完成后开放游戏启动。
- 重新扫描优先核对有效配置，显示逐项结果。版本更新提供固定的补丁入口与三项回读数量。

## 1.40.15 — 2026-12-14（未发布）

### 私服启动弹「系统错误」：hosts 漏了 SDK 配置域名（CHG-20261214-89）

> 22:37 起每次启动都停在启动页弹窗。23:05 用 `Player.log` 的 `GameNative` 链路定死：
> `INTL-HTTPPost-10013` 的响应体是 `{"ret":23111202,"msg":"no matched config error( [match logic]no match )"}`，
> 紧接着 `OnGameNativeSDKError {"code":101002}` → `View: None → SystemDialogBeforeInstall`。
> 这段文本在 `EpinelPS.exe` 里**一次都没出现**（ASCII 与 UTF-16LE 都查过），所以响应来自线上。

- **根因**：Level Infinite SDK 的 banner/远程配置里硬编码 `https://pass.levelinfinite.com/`，
  它和 `intlgame.com` 不是一套域名，`DefaultHosts` 一直没收录；`levelinfinite.com` 解析到公网
  `43.174.52.35`，SDK 的规则匹配请求直接打到官方，官方对私服这套 appid/key 回 `no matched config`。
  之前能被掩盖是因为 SDK 把远程配置缓存在 `INTL\29080\NIKKE\*RemoteConfig`（12-11 22:45），缓存一过期就必现。
- **修**：`DefaultHosts` 补 `pass.levelinfinite.com`、`levelinfinite.com`（`HealPrivateHosts` 会自动补进旧配置）。
- **同时修代理判据**（`NetProxy.SystemProxyEnabled`）：原来 `CloudCdn.Resolve` 用 `NetProxy.Current()`
  判「有代理就不钉 CDN」，而后者把「回环端口在监听」也算作有代理 —— 用户关掉 Clash 的系统代理后进程仍常驻，
  于是 cloud 被交给 DNS，一旦缓存里留着旧黑洞记录就 `GetVersionAsync failed` → 同样是「系统错误」。
  现在按 WinINET 的 `ProxyEnable`/`AutoConfigURL` 判，游戏只认这个。
- 单测：域名断言改成跟随模板（`Assert.Equal(AppConfig.DefaultHosts().Length, …)`），加 `pass` 域名断言；297 绿。

> 1.40.14 上机实测反馈三连：勾「启动前测速」后 3 分钟没有反馈像卡死；
> 测速日志只有两行，看不出做到哪一步了；私服开着代理下载资源却慢 —— 三件事都有实锤根因。
> 下午追加一批：日志自动滚动 / 撤「最新一条」钉顶 / 删启动页注释 / 服务端窗口开关 / 工位 agent 错误记录。

### 工作空间与补丁复核（CHG-20261214-87）

- 首次只选工作空间，保留已识别的安装位置，下载后按需创建资源目录。
- 更新页支持从当前清单下载补丁或导入匹配的 ZIP。补丁状态逐项回读，缺文件或校验失败会显示原因。
- 验证覆盖空工作空间、嵌套安装、错误包、回环安装和引导窗口。

### 修复路径识别后启动仍使用旧目录（CHG-20261214-86）

- 启动与开关写入读取最新配置，重启命中同一记忆根时保留已保存的客户端及服务端目录。 更新页读取新路径后清空旧检测结果，并立即重新检测。

### 多文件自包含变体下线：只发单文件（CHG-20261214-85）

- 实锤：`-p:PublishSingleFile=false`（多文件自包含）的产物在本机**卡死在 `VelopackApp.Build()`** —— 进程活着、CPU 0.06 s、7 线程、无窗口、无异常、`logs\startup.log` 只到 `velopack-before`。用计划任务在真实会话（`F:\LH-nor2r`，纯 ASCII 路径）复现，**加不加 `PublishReadyToRun` 都一样**；同一份代码的**单文件**包同一时刻 `velopack-ok` 秒过、窗口正常（PID 25468 / 308 MB）。
- 结论：`临时车间\pack-release.py` 只出 `Laplacehub-v<VER>-win-x64.zip`（单文件自包含，与 1.40.14 同形态）；多文件变体不再对外，避免把「双击毫无反应」发给用户。
- 顺带：`Velopack` 初始化加 **8 秒超时护栏**（`Task.Run` + `Wait`）—— 便携运行本不需要它的钩子，超时就记 `velopack-timeout` 继续起界面，把「卡在版本框架」从死局降级成一条日志。

### 单实例冲突不再「静默自杀」：双击必须看得见反应（CHG-20261214-84）

- 实锤：**另一台机上双击 `Laplacehub.exe` 毫无反应，给管理员权限也一样**。本机复现到根因——`App.OnStartup` 的单实例分支有三处硬伤：
  1. `Process.GetProcessesByName("Laplacehub")` **把当前进程自己也算进 others**；自身窗口此刻还没创建（`MainWindowHandle == 0`），于是自己被判定成「上次卡死留下的无窗口进程」——用户点「是」等于让程序杀掉自己（实测第二次启动 13 秒后以 `0xC000027B` 退出）；
  2. 询问框走 `AppServices.Dialog`（此时还没 `Init()`，实现是**无边框 + 透明 + 阴影的自绘窗**），一旦没弹出来就是零反馈，用户只看到「双击没反应」；
  3. `Kill(entireProcessTree: true)` 对所有同名进程一律下手，会把正在正常运行的实例一起带走。
- 现在：① 同名进程**排除自身 PID**；② 已有实例有可见窗口时**直接激活其窗口并静默退出**（`ShowWindow(SW_RESTORE)` + `SetForegroundWindow`，退出码 0）——双击起码「跳回原来那个窗口」；③ 占锁进程确实无窗口时，用**系统 MessageBox** 询问（默认按钮「否」），同意后才结束；④ 锁被占但没有同名进程（另一个会话/残留句柄）时先重试抢锁，再提示；⑤ **每一步都写 `logs\startup.log`**（`single · …`），永不再静默退出。
- 实测：已有一个实例在跑时再启动 → **1.3 秒退出、退出码 0**、日志写明「已有实例 PID 28888 在运行，已切到前台」，原实例未受影响。
- `--diag-info` 补两项：`sameNameProcs`（同名进程 + pid + 有无窗口 + 启动时间）、`singleMutexFree`——双点没反应时一眼看出是不是被残留进程占锁。
- 新增 `src\scripts\run-trace.bat`：包内双击即出报告，含 `tasklist` 同名进程、关键文件与 sha256、MOTW 标记、**`COREHOST_TRACE=1` 的 `--diag-info` 自检（写 `host-trace.log`，能抓到「托管代码之前就死」）**、启动后 15 秒的进程存活与 `logs\startup.log`。

### 启动失败必须留痕：Main 阶段兜底 + 免界面自检（CHG-20261214-83）

- 实锤：1.40.15 测试包拿到**另一台 Win10** 上双击**完全没反应**——没窗口、没弹窗、没日志，只能靠猜。
- 根因级缺口：三处异常钩子（Dispatcher / AppDomain / Task）都挂在 `App.OnStartup` 里。进程若死在 `Main → VelopackApp.Run() → App 构造` 这一段，钩子还没挂上，一处日志都不会写 —— 用户侧看到的就是「双击毫无反应」。
- `Program.Main` 第一行先落一条 `boot` 记录（版本 / pid / OS / 目录），钩子提前到 Main；`VelopackApp.Run()` 与 `App` 构造整体包进 try/catch，失败写 `logs\startup.log` 并弹 MessageBox 报出日志路径。
- 新增 `Laplacehub.exe --diag-info`：**不开界面**，把版本 / OS build / 位数 / 目录可写性 / TEMP / 单文件解压目录 / 补丁与 docs 是否存在 / 文件数写到 `logs\diag.txt`，换机器排障直接让对方发这个文件。
- 日志落点三级降级：exe 同目录 `logs\` → `%LOCALAPPDATA%\Laplacehub\logs` → `%TEMP%`，超过 512 KB 自动轮转。
- 同批出两种产物（`临时车间\pack_14015_r2.py`）：`...-r2.zip` 单文件自包含（原布局，72.8 MB）、`...-folder.zip` 多文件自包含（157 MB 解压即用，不走单文件自解压，规避自解压被拦截/临时目录不可写）。两者都带 `diag.bat`（双击即生成 `diag.txt`：系统版本、exe sha256、MOTW、TEMP、进程存活判定、启动日志、事件日志最近 4 条）。
- `diag.bat` 自审出的坑：第 18 行写成 `>>diag.txt certutil … | findstr`，**同一条命令既重定向同一文件又走管道**，cmd 第二次打不开文件即整段中止，目标机跑出的 `diag.txt` 只到 `exe_size` 就断了。全脚本改为最朴素的 `命令 >> 文件`（不碰管道、不用 for/if 块），本地实跑 13 秒、17.5 KB 完整输出；两个 zip 已重打回读校验（包内 `diag.bat` 与源 2,063 B 逐字节一致）。

### 日志面板：粘底自动滚动 + 撤「最新一条」钉顶（CHG-20261214-79）

- 运行日志、服务端日志、操作记录、Shell 底部日志抽屉全部改为**粘底自动滚动**（±40 px 容差）：用户停在最底部时实时跟随最新行，往上翻阅历史时不抢滚动条，滚回底部即恢复跟随。
- 撤掉服务端日志页的「最新一条」钉顶框 —— 表格本身就粘底跟最新，钉顶纯属重复占地。
- 启动页删除副标题注释「服务端、客户端日志按『运行/服务端/操作记录』分区，可导出」。

### 「显示服务端窗口」开关（CHG-20261214-80）

- EpinelPS 之前固定隐藏窗口（stdout 重定向进「服务端日志」面板）。启动页新增「显示服务端窗口」勾选框（`AppConfig.ServerShowConsole`，默认关）。
- 勾上：服务端以独立控制台窗口运行（WMI 脱离作业对象，常驻不受工作台退出影响），日志不再接入面板；「一键更新」部署后的重启同样跟随该开关。
- 不勾（默认）：行为与以前一致 —— 窗口隐藏、输出实时进面板。

### 工位 agent 增加错误记录节（CHG-20261214-81）

- `核心目录\agent\agent.md` 新增「零五、错误记录与硬约束（防上下文折叠）」：汇总用户反复强调的约束（进度可见性、反馈闭环、开关可解释…）与已修 BUG 的回归判据，上下文折叠后接手不再重踩。

### 启动动线的测速可视化：逐候选进度 + 确定态进度条（CHG-20261214-76）

- 实锤：勾「启动前测速」点「玩私服」，12:05:33 到 12:08:18 之间 **165 秒零日志** —— 每个候选最坏 20+ 秒（预热 + 4 次延迟 + TLS + 2×2 MB 吞吐），十几分钟全程只刷两条文案，用户只能得出「卡住了」的结论。
- `HostPlanBuilder.ProbeDomainAsync` 现在逐候选上报：`[cloud.nikke-kr.com] 5/16 候选 43.174.12.42：46ms · 1.8 MB/s ✓`，测延迟 / 测吞吐阶段各有提示。
- `GoPrivate` / `GoOfficial` / `CloudCdn.Resolve` 全链路加 `IProgress<string>` 透传；启动页 busy 面板实时更新文案，能解析出 `n/N` 时切换为**确定态**进度条（私服只测 cloud 一个域名，n/N 就是整体进度；官服多域名并发时进度条来回走，「在动」本身就是反馈）。进度消息同步写进运行日志，事后可查。

### 代理模式下清除 hosts 残留的 cloud 钉行（CHG-20261214-77，直接影响下载速率）

- 实锤：诊断包 hosts 里躺着一条外部来源的生效映射 `43.174.108.150 cloud.nikke-kr.com # op_game`（官服客户端自己写的，在私服区块之外）。1.40.14 的「检测到代理就不钉 cloud、让流量走代理」设计只管**自己不写**，管不到别人已经写下的 —— 旧钉行把域名钉死在本机解析上，cloud 流量照样直连（实测该 IP 只有 0.3 MB/s 量级），代理整个被架空。27 GB 资源清单全走这条慢路。
- 修复：`IsConflictingCdnLine` / `CountLiveConflicts` / `ShadowConflicts` / `IsBlockCurrent` / `Enable` 增加 `cdnByProxy` 判据 —— 代理模式下区块外**任何**生效的 cloud 映射都算冲突，写私服区块时一律注释掉（打 `#NIKKE-PRIV-OFF#` 前缀，切官服时照旧还原）。注释过的行不算新冲突，不会每次启动都重写 hosts。
- 覆盖全部写私服区块的入口：玩私服、Hosts 窗口「测速选优」、启动体检自动修复、体检窗一键修复、提权 CLI `--env-fix`。测试锁四条判据（代理模式判冲突 / 直连模式沿用不动 / 回环钉行两种模式都冲突 / 注释行幂等）。

## 1.40.14 — 2026-12-14（已发布：GitHub v1.40.14 + Gitee 同步）

> 定位到「无法连线到服务器」的真凶是 hosts：只用一组 IP 打所有域名，且只判断「TCP 通不通」，
> 通不等于快、也不等于证书对。这一版照社区工具 nikke-hosts-tool 的思路重做选路，
> 并按私服与官服的差异分开处理 —— 私服是一台本机，官服是一组公网集群，同一套逻辑套两头必然有一头出错。

### hosts 按每个域名各测各选，不再共用一组 IP（CHG-20261213-70）

- 新增 `HostCatalog`：按域名分组候选池 —— 内置 17 条 + 用户在配置里补的 `HostSeeds` + 本机 DNS 解析 + hosts 里已有的地址，用户补的只追加不覆盖。
- 新增 `HostPlanBuilder`：三个判据依次筛查 —— **延迟**（先预热一次再测 4 次取最优，避开首包抖动）、**证书**（SAN 必须含该域名、严格链校验、有效期，并明确排除 EpinelPS 自签，否则私服证书会把官服域名判成可用）、**吞吐**（2 MB 下两次取好的一次，只对资源域名做）。
- **三项不可加权求和**：实测有 64 ms/819 KB 的候选和 170 ms/6.7 MB 的候选，加权会选前者，装 28 GB 时就是 57 小时与 1.5 小时的区别。
- 结果缓存 `host-plan.json` 12 小时（`HostPlanCacheHours` 可调），命中仍做一次 TCP 连通验证，地址凉了立刻重测。

### 官服区块从 6 条扩到 14 条，lobby / match / 资源各写各自的地址（CHG-20261213-70）

- 原来 6 条 lobby 全写同一个 IP，match 域名和资源域名干脆没写；现在每个域名都写它自己实测出来的最优地址（6 lobby + 6 match + `cloud` + `cos-dev`）。
- 区块内容强制 ASCII-only：域名和 IP 都不带非 ASCII 字符，避免某些系统读 hosts 时按本地代码页解析成乱码。
- 检测到系统代理时**不写** `cloud.nikke-kr.com` 那行：写死 IP 等于把请求的域名解析在本地完成，请求就不进代理了，加速器直接失效。体检项、「环境就绪」判定与日志同步认这个状态。

### 私服切回官服不再残留 match 指向（CHG-20261213-70）

- 私服区块里没有 `*-match.nikke-kr.com`，`ShadowConflicts` 的同名判据管不到它们；以前切官服时这些行留着，结果 lobby 指本机、match 指公网，能登录但一进战斗就断线。现在启用私服时连官服区块一起摘掉，切官服时整体重建。

### 私服的 cloud 只测延迟、不测吞吐（CHG-20261213-70）

- 私服的 pck 清单是小文件，2 MB 吞吐探测纯属白等；而真正 28 GB 的正文走 `sg-gamenative*.file.myqcloud.com`，hosts 本来就改不到它。点「玩私服」的等待时间回到秒级。

### 测速选优测完直接写入 hosts，不再只展示（CHG-20261213-70）

- 「测速选优」按钮原来只把结果表放到只读框里，真正落盘要等「玩私服 / 玩官服」—— 选优不写入等于白测。现在测完**当场按 hosts 当前模式写入**并刷新 DNS：私服区块还在 → 只把 `cloud` 行换成实测最优（整块重写、自动备份）；没有私服区块 → 写官服区块，每个域名各写各的实测 IP（覆盖已有官方入口，按钮语义就是覆盖）。写入失败不影响结果展示，单独提示权限问题。
- 有代理时资源 CDN 不钉，与「玩私服 / 玩官服」同一条规则；官服路径此前漏了这条 —— `EnableOfficial(cfg, plan)` 会把 cloud 也写死，代理直接失效。现在统一走 `PinsForOfficial` 过滤，lobby / match 走游戏自有协议不受影响、照钉。
- 切官服的常规路径（`overwrite=false`）维持原「沿用用户已有条目」行为不变。

### 刷新没反应 / IPv6 / 测速无进度（用户实测反馈三连，CHG-20261213-70b）

- **「刷新了很多次都没变」不是探测坏了，是 12 小时缓存的语义错了**：「测速选优」按钮和 CLI `--host-plan` 是用户主动点出来的排障动作，必须看到本机**此刻**的真实线路，现在都传 `allowCache: false` 强制重测；12 小时缓存只留给「玩私服 / 玩官服」的自动路径（那里要的是快，且 `envReady` 会再验证）。
- **选优支持 IPv6**：DNS 的 AAAA 记录进候选池（v4 排前面 —— 本机没有 v6 出口时拿 v6 探测速路径只会白等）、用户 `HostSeeds` 可直接填 v6；延迟 / 证书 / 吞吐三判据对 v6 同样适用。技术上真正的坑是 `TcpClient` 无参构造默认 v4 协议族，连 v6 字面量只会「地址族不匹配」，现在按字面量选协议族（`NewTcp`）。`IsUsable` 顺手补了 IPv6 不可路由段防御（fe80 链路本地 / fc00::7 ULA / ::ffff 映射写法）。
- **测速过程可视化**：结果框上方加进度条（按已完成域名数推进），测速中实时滚动日志（保留尾部 40 行，完整日志在诊断包 `host-plan.json`），测完替换为结果表。
- **顺手修一个必崩 bug**：`new Progress<string>` 原来写在 `Task.Run` 的 lambda 里构造 —— 线程池线程上捕获不到 UI 同步上下文，回调直接在线程池跑，一碰进度条就「调用线程无法访问此对象」整窗崩溃（2026-12-13 23:18 实测）。移到 UI 线程构造后再传入。另外清掉 `HostsWindow` 里 5 处 `AppServices.Log` 残留（21:43 事件日志里的 NRE 来源）。

### hosts 窗口加「测速选优」，命令行也能跑（CHG-20261213-70）

- 界面上多一个按钮与只读结果区：每个域名的最优 IP、延迟、速度、证书结论，外加被淘汰候选的前三条和代理提示，出问题能直接看出是哪一环。
- `Laplacehub.exe --host-plan [--intl]` 走同一套逻辑，输出 `proxy=`、`resolve=` 和每个域名的候选表，给排障用；诊断包同时收一份 `host-plan.json`。

### 客户端反馈十三项：日志降噪、登录窗深色、一键打包、进度条与扫描（CHG-20261213-71）

- **「一直有大量报错」三层全修**：132 条未观察 Task 异常是探测被取消的良性噪音（OperationCanceled / SocketException 的 OperationAborted），`App.xaml.cs` 按异常类型静默（每 50 条汇总一次）；`env.check` 超时从 Warn 降级为 Info，且官服未配置（只玩私服）不再判失败；服务端日志里的 EF SQL 噪音折叠为一条摘要（`··· 数据库 SQL 噪音 ×N 已折叠`），`GuessLevel` 对 [错误]/fail/HTTP 4xx/5xx 分级着色。
- **GM 登录窗深色修复**：原生 `PasswordBox` 换 `ui:PasswordBox`（深色下白框的元凶）；**登录按钮恢复品牌蓝**——WPF-UI 4.3 的 Primary 按钮走 `AccentButton*` 系列刷子跟随系统强调色，系统强调色是灰的按钮就是灰砖，`ThemeService.ApplyGlass` 补钉 `AccentButtonBackground / PointerOver / Pressed / Foreground` 全套。深浅两主题截图验收（Win10 实色兜底通道）通过：输入框协调、蓝按钮白字、placeholder 与眼睛图标正常。`ThemeService.Apply` 顺手改为忽略大小写（"light" 传成 Dark 的坑）。
- **一键打包日志与诊断**：日志面板工具栏合并为 复制 / 打包日志与诊断 / 打开目录 / 清空，替代原来只导出当前 Tab 的按钮；服务端 Tab 顶部钉最新一条按级别着色（不再要求滚到底才看到新内容）。
- **版更下载可视化**：dock 进度条加粗并常驻百分比数字（速率差分换算），空闲时隐藏；检测结束写一行汇总（客户端 / 工作台 / 服务端三结论），检查过程中逐项显示「正在检查：私服客户端…」。
- **启动引导**：「浏览…」改「选取…」；环境检查把官服缺失视为正常状态不再反复骚扰；首扫超时 12s→25s 并区分「扫描超时」提示。
- **文件夹扫描**：`PathProbe` 按 ReparsePoint 跳过 XP 兼容 junction（Documents and Settings 等假目录）；设置页重检时对已配置目录优先深扫（`preferredRoots`）。
- **验收基建**：`--ui login` 验收入口 + `LH_THEME=dark/light` + `LH_FORCE_SOLID=1`（模拟 Win10 无 Mica 的实色兜底——Mica 机器上 RenderTargetBitmap 抓不到 DWM 合成层，透明窗口截出来全是假白）+ `LH_WINDOW_SHOT` 截图后自动退出，并顺带 dump 关键主题刷子的实际解析值（`<png>.dump.txt`），主题资源问题一眼定位。

### 词条锁定补丁路由修错，重出服务端 r4 包（CHG-20261213-72）

- 用户反馈「DSH 那边修过的词条锁定打完补丁还是不生效」。定位：09 补丁的 LockOption 处理器挂在**协议里不存在**的 `/inventory/equipment/lockoption` 路由上（proto 只有 `unlockoption`），客户端点锁永远打不到处理器——纯死代码。补丁重写：改挂 `unlockoption`，洗练新旧双记录（`EquipmentAwakenings` 的 `IsNewData` 机制）一起切锁，`dotnet build` 0 错误验证后重建服务端包（r4：单文件 exe 151,722,830 B / zip 226,134,157 B / 三分卷 78,643,200+78,643,200+68,847,757 B），`server-manifest.json`（totalSize / sha256 / parts / releasedAt / notes）与 `20_交付` 同步，`校验发布包.py` OK。

### hosts 选优候选池扩容：多 DNS 合并 + 动态 v6 边缘发现（CHG-20261214-73）

- 解剖社区工具 nikke-hosts-tool 0.6.0（PyInstaller/Python3.12，解包在 `临时车间\hoststool-v2\`）后落地两项 P1 借鉴：**多公共 DNS 并行合并**（`Core/MultiDns.cs`，自写裸 UDP DNS 报文拼装/解析，不引包）——12 台 v4 + 4 台 v6 公共 DNS（Cloudflare/Google/Quad9/阿里/腾讯/114/OpenDNS/AdGuard）并发查 A+AAAA 合并去重（v4 优先），绕过本地 DNS 污染（black CNAME）与单视角漏边缘；实测 cloud.nikke-kr.com 候选从 ~6 提到 **12 个**（新发现 18.239.69.* / 18.245.60.* 两组 CloudFront 边缘），耗时 2.4s，进程内缓存。
- **动态 IPv6 边缘发现**：NIKKE 域名常不回 AAAA，改查「捐献者」——CloudFront 问 d1.awsstatic.com 等拿 2600:9000:* 池、EdgeOne 问 edgeone.ai 拿 2402:4e00:* 池（前缀过滤兼做污染防线，本地 DNS 解出的 240e: 国内节点直接被剔）；按域名内置候选的 v4 归属配池（108.156.*→CloudFront，43.174.*→EdgeOne），池内地址仍过严格 TLS 校验。`HasLiveV6()` 先查网卡全局单播再拿 Cloudflare v6 任播 2 秒试连，**有地址没出口（隧道网络）不白测**——本机实测无 v6 出口时池发现 2ms 直接空手而回。
- 候选来源扩展为 5 路（candidate/dns/hosts/mdns/v6），单域名上限 16 超出按优先级裁；日志报告「多 DNS 为 X 补充 N 个候选」。探废成本受控：死候选的探测白等约 7.5s，被 HasLiveV6 门与池配额（每池 ≤4）压住。
- 测试 +9（报文编解码/压缩指针/CNAME 链/v6 池归属/坏包不抛），全量 283 绿；真实网络冒烟带 `LH_NET_SMOKE=1` 开关（`MultiDnsNetSmokeTests`）。


### hosts 线路优化时机调优：官服区块过期自愈 + 服务端更新清缓存（CHG-20261214-74）

- 明确原则：**选优是「写 hosts 时才需要」的动作**，不写 hosts 的选优是纯浪费；所有自动触发挂在「本来就要动 hosts」的时刻，不加定时轮询。触发矩阵：私服已就绪启动=零开销；私服区块要重写=cloud 轻量选优（现状）；官服无入口/私服残留=全量选优（现状）；官服区块过期=重测覆写（新增）；服务端更新完成=清缓存（新增）；手动=hosts 窗口测速（已有）。
- **官服线路劣化自愈（核心缺口）**：以前切官服只要官方区块还在就永不重选，12 小时前实测的 IP 一直用到用户手动点测速。现在 `GoOfficial` 解析官服区块首行的 `plan=yyyyMMddHHmmss` 时间戳（`HostsManager.ParseOfficialPlanAt`），超过 `HostPlanCacheHours`（默认 12h）就随这次启动重新实测并覆写（`IsOfficialPlanStale`）。用户手配条目（OfficialPins/UsbEAm）没有标记，**永远不会被判过期**，不被自动覆写；老版本的无时间戳区块也宁可判不出不误判。
- **服务端更新后清选优缓存**：UPD-5002 实跑成功后 `HostPlanBuilder.Invalidate()` 删 host-plan.json —— cloud 的静态表路径在包更新后常变，旧选优记录不可信；下一次启动私服/切官服自动重选。演练模式不清；测速路径缓存（host-speed-path.txt）与线路无关，不删。
- 测试 +3（plan= 时间戳往返、用户手配/老版本区块返回 null、过期判定与 0=关闭开关），全量 286 绿。


### 私服动线补强：首装后台预热线路 + 「启动前测速」主动选项（CHG-20261214-75）

- **首装预热**：客户端安装完成（UPD-5000 OK）后，`HostPlanBuilder.WarmUpInBackground` 在后台把 hosts 会钉的全部 14 个域名（网关 + 资源 CDN）完整实测一遍（延迟+证书+吞吐），结果写缓存 —— 用户装完客户端第一次启动/下载就直接用上最优节点，不会因为「没有优化」而下载巨慢；预热过程日志面板可见（UPD-5000 通道），异步触发失败只记日志，绝不阻塞安装本身。
- **「启动前测速」选项卡**：LaunchPage 按钮行与「同时启动客户端」并排新增勾选框（持久化 `AppConfig.LaunchSpeedPick`，默认关）。勾上后点「玩私服 / 玩官服」先强制完整实测一遍（`allowCache:false`）再正常启动 —— 主观上想要最好线路时手动开一次，与 hosts 窗口的「测速选优」同语义。
- **综合节奏（不每次都等很久）**：平时启动零等待（12h 缓存）；官服区块过期自愈每 12h 才重测一次；首装自动预热一次；「启动前测速」纯手动。四条触发互不叠加，默认路径没有任何新等待。
- 测试 +1（LaunchSpeedPick 默认必须关闭），全量 287 绿。


### 验证

- build 0 警告 0 错误；`dotnet test` **274** 通过（新增 21 条：吞吐优先于延迟、证书不过关不选、官服区块每域名独立 IP、区块 ASCII-only、用户候选只追加不覆盖、有代理时不钉资源 CDN、IPv6 公网放行 / 私有链路本地剔除、NewTcp 协议族选择等）；`架构体检 --gate` 通过。
- 本机实跑 `--host-plan --intl`（强制重测版）：17/17 域名选到可用 IP，无缓存命中行；有代理时输出 `resolve=source=proxy` 并明确不写行。
- 界面截图验收：进度条推进、结果表 IPv6 列宽、hosts 当场重写（session 时间戳对上）；修复前后对比 —— 修复前 26 秒即崩（Progress 构造位置），修复后 93.9 秒完整跑完正常退出。

## 1.40.13 — 2026-12-13 20:48（已发布）

> 1.40.12 发出去二十分钟，又有用户弹「无法连线到服务器」。截图里他的私服区块是
> **14 条 lobby + 没有 `cloud.nikke-kr.com`** —— 正好落在 1.40.12「CDN 探测失败就退回只写 lobby 段」的那个分支上。
> 探测失败有两种：真连不上，和当时网络忙、3 秒超时误判。后者占多数，代价却是这台机器**永久**停在坏状态。

### CDN 探测失败也要钉地址（CHG-20261213-64）

- `CloudCdn.Resolve` 原来「候选全失败 → 返回 null → hosts 里不写 cloud 行」。现在：候选有、但一个都没探通时**仍返回第一个候选**，`Source="unverified"`。
  理由是不写等于 100% 进不了游戏，写了还有可能能用，而且下次点「玩私服」会重试。仍然绝不写回环 —— 那会把「无法连线」变成更难认的 500「系统错误」。
- 同一候选**重试一次**：单次 3 秒、两个候选 6 秒，而这时恰恰是下载/代理占满带宽的时候，一次超时不足以判死。
- `GoPrivate` 日志分三档：`probe/hosts/dns` 正常；`unverified` 黄字告警并指明去「设置 → 高级」换候选；`null` 只在候选被清空时出现。
- `Resolve` 增加 `probe` / `hostsLines` 两个可选参数：测试不再依赖真实网络与真实 hosts（本机 hosts 恰好有 cloud，会把「无候选」那条测成 `dns`）。

### 验证

- build 0 警告 0 错误；`dotnet test` **251** 通过（新增 4 条：全失败仍钉第一个、第二个候选胜出、无候选才 null、hosts 已有地址不探测）。

## 1.40.12 — 2026-12-13（未发布）

> 起因：`D:\Codex\Nikke` 那台设备已经修好。结论是三层叠加，而不是一个错：
> ① hosts 少两个域名（`global-match` / `cloud`），其中 `cloud` 已被官方全球 CNAME 到黑洞，解析直接失败；
> ② 补上之后 `cloud` 又被指到 127.0.0.1 —— 私服 `cache\prdenv\...\pck\` 是空目录，客户端拿 `pck/latest-659.txt`
> 得到 **500 空 body**，弹「系统错误」；
> ③ 修完这两层，首次进入还要从真 CDN 下 **27.7 GB** 资源，看着像卡死。
>
> ①② 不是那台机器的偶然，而是**我们自己的 hosts 模板缺行**：换一台干净机器就会照样复现。
> 这版把模板、诊断、体检三处一起补上。

### hosts 模板补 `global-match`，并对存量配置自愈（CHG-20261213-58）

- **模板漏了两个域名**：`DefaultHosts()` 只有 13 条 lobby/intlgame/jupiterlauncher，缺
  `global-match.nikke-kr.com`（私服 `ResGetServerInfo` 下发的 matchUrl，进大厅后匹配/共斗要用）。
  那台机器上它 NXDOMAIN，客户端卡在 `InitializeWorldRegistry → GetConfigInternalAsync`。
- **改默认值对老用户无效**：`PrivateHosts` 是会持久化的数组，`JsonSerializer` 只在「键不存在」时才用初始值 ——
  存量配置里存的是 13 条，改模板等于没改。新增 `AppConfig.HealPrivateHosts()`，加载时把缺的必写域名补回，
  只补不删、保留用户自己加的条目（和 `HealMirrorSources` 同一个坑，同一套修法）。

### `cloud.nikke-kr.com` 钉真 CDN（CHG-20261213-59）

- **绝不能指本机**：客户端拿完 ResourceHosts 必做 `GetVersionAsync → {ResourceBaseURL}/pck/latest-659.txt`，
  私服那个目录是空的，EpinelPS 对缺失文件直接抛异常 → Kestrel 回 500 → 客户端弹「系统错误」。
  这个错比「无法连线」更难认：服务端日志里全是 200，只有一行 `Game is requesting .../pck/latest-659.txt` 没有对应响应。
- **也不能靠 DNS**：该域名已被 CNAME 到 `black.nikke-kr.com`，阿里/腾讯/Google 一致返回黑洞地址。
  新增 `Core/CloudCdn.cs`：沿用 hosts 里已有的可用地址 → 否则逐个实测候选 IP（TCP + 以 `cloud.nikke-kr.com` 做 SNI 握手，
  并要求证书签发者**不是** EpinelPS-CA，否则等于把私服自己当 CDN）→ 再退到 DNS。
  候选列表 `CloudCdnCandidates` 默认 `43.174.108.150`（12-13 两台机器实测一致，DigiCert 真证书），IP 漂了改配置即可。
- **写进同一个区块，附一行 ASCII 注释**：说明为什么全 127.0.0.1 里混了一个公网 IP。注释只能 ASCII ——
  hosts 用 Latin1 读写（为了逐字节保住用户原有中文注释），中文会被静默写成 `?`（冒烟实测踩到，已加测试锁住）。
- **顺手清掉「cloud → 回环」的历史手误**：区块外若有这种行会被注释掉（`#NIKKE-PRIV-OFF#`），切官服时自动还原。

### 一键体检新增「官方 CDN」项（CHG-20261213-60）

- 体检从 6 项变 7 项。缺这一项时 lobby 段可能全绿、证书端口都正常，客户端照样弹「系统错误」——
  现场没有任何一行提示指向 `cloud`。现在这一项直接写明「cloud 没有指向真 CDN，首次进游戏会卡在资源校验」，
  点「一键修复环境」即可（`HostsManager.Enable` 已带钉 IP）。

### 首次下载与客户端侧证据（CHG-20261213-61）

- **`ClientResourceState`**：`Unity\com_proximabeta_NIKKE\com.shiftup.patch` 为空时，「玩私服」日志直接说
  「首次进入要下约 28 GB，进度页会停 1~2 小时，别关客户端」；磁盘余量 < 60 GB 时提示先腾空间
  （28 GB 下载 + 28 GB 就地插入）。那台机器上用户差点把正常的下载当成卡死去重启。
- **诊断包补客户端侧**：新增 `client-logs/Player.log`、`Player-prev.log`（各留尾部 512 KB）与 `client-resource.json`。
  三层故障的原始栈（`NameResolutionFailure` / `GetVersionAsync failed ... 500` / `[Patch] Plan completed`）
  全在 Player.log 里，以前只收服务端和工作台日志 —— 最直接的证据反而留在用户机器上。
- **`connectivity.json` 加 `cloudCdn` 段**：hosts 里 cloud 的 IP、是否可用、候选列表；`hosts` 数组多一个
  `expectedRemote` 标记，`Verdict` 会把「该走真网的被指到回环」单独判出来（不再是「13 个全指本机 → 全绿」）。

### 采集脚本与请求行日志的认知修正（CHG-20261213-62）

- **`Request starting` 这条判据是错的**：EpinelPS 0.152 的文件日志由它自己的 `EpinelPS.Utils.Logging` 写，
  Kestrel 请求行根本不进 `logs\app-*.log`。1.40.11 加的 `EnsureRequestLog` 保留（对将来的 build / 控制台捕获仍可能有用），
  但不再承诺效果；判据换成服务端自己打的 `POST /v1/<接口>: 200` 与 `Game is requesting …`，以及 Player.log。
- **处置包 `collect-private-server-diag.ps1` 修三处误判**：`libsodium.dll` → 实际是 `sodium.dll`；
  用明文 `EpinelPS` 判 CA（PEM 是 base64，恒 false）→ 改用服务端 `myCA.pem` 的 base64 主体比对；
  域名清单补 `global-match` 与 `cloud`，并逐行给方向判据（`OK(loopback)` / `FAIL(should-be-real-CDN)` 等）。
  脚本转 UTF-8 BOM（PS 5.1 按 ANSI 读无 BOM 中文会吃行）。

### 发行说明不再写死（CHG-20261213-63）

`src/scripts/发布.ps1` 里那句默认说明是常量，1.40.10 与 1.40.11 连续两版都带着**同一句旧说明**发出去，
「检查更新」看到的更新内容其实是上一版的。现在改为从 `CHANGELOG.md` 对应版本读：优先用 `###` 小标题拼成清单，
没有小标题才退回引言段落，去掉 `（CHG-…）` 与 Markdown 记号，超 400 字截断。

## 1.40.11 — 2026-12-13（未发布）

> 起因：`D:\Codex\Nikke` 那台设备（1.40.10）服务端终于能起，但进游戏弹「公告 · 无法连线到服务器」。
> 诊断包里服务端日志只有账号密码校验 + `authtoken:` 一行，之后九十秒**一条 lobby 请求都没有**，
> 而 `[LobbyHandler] No handler for:` 一条也没有 —— 既不是「客户端发了但没实现」，也不是
> 「账号不对」。真正卡住定位的是两件事：**诊断包没有 hosts / 解析 / TLS 快照**，
> **服务端把 Kestrel 的请求行日志压掉了**。

### 服务端默认打开请求行日志（CHG-20261213-56）

- **`Microsoft.AspNetCore: Warning` 连坐压掉了 `Request starting / Request finished`**：这两行来自
  `Microsoft.AspNetCore.Hosting.Diagnostics`（Information 级）。包内 `appsettings.json` 把整个
  `Microsoft.AspNetCore` 压到 Warning 后，`/v1/auth/intl`、`/v1/auth/enterserver` 这类**不打业务日志的接口**
  就彻底隐形了 —— 现场只能看到「登录成功」，看不到「下一步请求有没有来、回了多少」。
- **启动前只放开这一个分类**：`ServerPreflight.EnsureRequestLog()` 在「玩私服」启动服务端前，幂等写入
  `"Microsoft.AspNetCore.Hosting.Diagnostics": "Information"`，其余 `Microsoft.AspNetCore` 仍保持 Warning。
  一次进游戏多几百行、约几十 KB；坏 JSON 或写不进去都不拦启动。新增 5 条测试锁住「只动这一个键」「二次调用无副作用」。

### 诊断包补连通性快照（CHG-20261213-57）

- **新增 `hosts.txt` + `connectivity.json`**：`ConnectivityProbe` 并发探测配置里的 13 个私服域名，
  每个记三件事 —— 解析到什么地址（是否全指本机）、443 的 TCP 通不通、TLS 握手成不成功、
  以及 443 上**实际出示的证书**（主体 / 签发者 / 到期）。外加 `serverRequestLog` 报告请求行日志的当前级别。
- **为什么不看日志也能定性**：域名没指本机 → 请求打到真实服务器；指本机但 TLS 失败 → 根证书或 443 没起来；
  两者都正常 → 问题在接口层，直接看服务端 `Request starting`。以前这三种情况在包里长得一模一样。
- **README 增两条判据**：把上面这三档写进 `README.txt`，下次拿到包不必再靠人回忆。

## 1.40.10 — 2026-12-13（未发布）

> 起因：另一台设备（`E:\[3]Nikke`，1.40.9）实机日志 + 诊断包核对。主的结论是「EpinelPS 的补丁集从来没被下发」——
> 发布包只建了一个空 `补丁\` 目录，而 9 个 `.patch` 与 `apply-patches.ps1` 一直躺在工位里。

### 补丁集随包下发（CHG-20261213-53）

- **根因**：`发布.ps1` 里只有 `if (-not (Test-Path 补丁)) { New-Item ... }` —— 建空目录，从不复制。`Compress-Archive` 又把空目录静默丢掉，于是 1.37.0 之后每个包都不含补丁（1.29.5 及更早还有 10 个）。后果两条：① 版更管理 · EpinelPS 的「补丁集」在任何机器上都显示「未找到」；② T2 一键更新在 `UPD-2002 找不到 补丁\apply-patches.ps1` 处直接失败。
- **发布脚本改为真复制 + 双段校验**：从 `<工位>\双服切换\补丁`（或 `-PatchDir`）取 `*.patch` + `apply-patches.ps1`，缺件当场 `throw`；打完 zip 再用 `ZipFile` 回读，包内 `.patch` 数与拷入数不等、或缺 `apply-patches.ps1` 都算发版失败。空目录会被压缩器静默丢弃，只看 publish 目录会误判成功。
- **界面找的地方和流水线不一致**：`LocalPatchSet()` 只认 `<私服根>\双服切换\补丁`，而 `UpdatePipeline.FindPatchScript()` 认的是「程序目录\补丁」。包内明明带着 9 个补丁，界面仍报「未找到」。现在两者同序：程序目录 → 私服根\双服切换 → 服务端目录\..\双服切换，并在只有 `.patch` 没有脚本时明确标「缺 apply-patches.ps1」。
- **`8 个本地补丁` 是写死的**：补丁集早到 09 了，日志还永远说 8 个。改成按目录实际计数。
- **新增 `核心目录\工具\校验发布包.py`**：断言 `exe + docs + N 个补丁 + apply-patches.ps1`、包内清单 `patches` 与实际一致、exe sha256 与清单一致；`--patch-src` 还能与补丁源逐名对账。发版后一条命令即可，不必再翻 zip。

### 上游限流与日志可信度

- **GitHub 匿名接口 403 不再把整行判「检查失败」**：`UpdateChecker` 走 `api.github.com`（按出口 IP 限 60 次/小时），共享代理出口会一次打满。12-13 那台机器三分钟内连撞 5 次 403，每次失败调用方还再试一次，等于自己烧额度。新增 `UPD-0003` 与 10 分钟冷却：冷却期内直接抛错不发请求，通了立刻解除。
- **版更页不再因为「上游读不到」标红**：本机装没装、服务端包是哪个版本，Gitee 清单已经给了答案；上游只提供「最新提交/最新版本」这一条信息。现在只有包状态本身未知才标「检查失败」，否则行内记一句「上游暂缓 · GitHub 限流，10 分钟后自动重试」。
- **导出的服务端日志时间线是假的**：`ExtractTime` 拿整行找 `h:mm:ss`，响应体里的 `"2026-12-03T00:00:00Z"` 会命中，于是某行显示 `00:00:00`；找不到又退回 `DateTime.Now`，导致 200 行里所有响应体续行都显示「导出那一刻」。改为只在行首 24 字符内找，没有时间戳就留空（表格、纯文本、CSV 三处统一），新增 4 条回归测试。
- **未观察的 Task 异常终于能定位**：`AggregateException.Message` 永远是「A Task's exception(s) were not observed…」，12-13 的日志里有 10 条这种，等于白记。改为 Flatten 后取第一条真实异常 + 栈顶一行。
- **服务端退出不再每次都刷警告**：主动结束也会 `exit -1`。新增 `ServerProcess.LastStopAt`，10 秒内我们自己动过手就记信息「按请求结束」，真崩溃才 Warn。
- **同一次 Velopack 失败只记一条**：Service 记 `UPD-7002`，版更页又 Warn 一遍且没带码，被兜底成 `LOG-0100` —— 三分钟里五次失败看着像十次事故。第二条降为信息并注明「详情见上一条」。
- **一键体检被取消后不再记「成功」**：关窗会 `JobManager.Cancel(JobKind.Check)`，但 `ReloadAsync` 不接受 token，检查照样跑完并写 `OpLog.Add(..., true)` —— 于是 `jobs.json` 说 Canceled/0%，`ops.json` 说 成功。现在关窗即标记，异步段结束时不再记账。


### 服务端包补 epinelps.db（CHG-20261213-54）

> 起因：一台**全新设备**（`D:\Codex\Nikke`，1.40.9）第一次点「玩私服」就退出，日志最后一行是
> `SQLite Error 1: 'no such table: Triggers'`，随后 `Exiting after fatal error`。

- **根因是启动顺序，不是配置**：`Program.Main` 第 71~82 行先给 `db.json` 里每个用户跑
  `CreateAllEligibleOpeners`（内部查 `context.Triggers`），第 165 行才 `CreateDbIfNotExists → Database.Migrate()`。
  两者之间隔着 1500 万字节的静态数据准备。全新机器上没有 `epinelps.db`，SQLite 打开即建空库 → 查表失败 → 致命退出。
  老机器没事，是因为早期版本已经把这个库建好留在目录里了。
- **包内从来只有 `db.json`（JSON 存档），没有 `epinelps.db`（EF 迁移建出来的 SQLite 库）**。
  `ServerPackageManager.BuiltInKeep` 里有 `epinelps.db`，所以升级不会覆盖它；但全新安装没有备份可还原，
  包又不带这个文件 —— 「保留名单」在空目录上是空转。
- **修法走资源包，不改程序**：服务端包加一个 32 KB 的 schema-only `epinelps.db`
  （4 条迁移历史 + `Users`/`SdkUsers`/`Triggers` 空表 + `IX_Triggers_UserId`）。
  同一台新机不用换工作台、不用改配置，重装服务端即可起。
- **已替换两端附件**（文件名/分卷数不变，只换内容与清单指纹）：整包 226,502,117 → **226,497,922 B**、
  sha256 `8750b7ad…`；Gitee `nikke_-epine-ips` release 154.8.6 三个分卷重传（附件 id 4127177/4127213/4127292），
  GitHub `server-154.8.6` 同名覆盖；Gitee raw `manifests/server-manifest.json` 同步。
- **老装机要点一次「修复」**：包版本仍是 `154.8.6`（`ServerPackageManager.CheckAsync` 只比版本号），
  已崩的机器光点「玩私服」不会自动重下 216 MB。这是故意不升版：升了会让所有正常用户白下 216 MB。

### 日志与提示的连带修正

- **启动失败提示按服务端最后输出分类**（`EnvController.DiagnoseExit`）：`no such table` → 直指
  `epinelps.db` 缺表并给出「点修复重装，db.json 会保留」；缺 `gamecommon.json`、443 被占各有专门文案；
  其余才落到通用原因。原来只有一句「包缺文件或 gameconfig/db.json 不匹配」，照它查是白跑。
- **`exit 0` 不等于正常结束**：EpinelPS 把致命错误 catch 后照样 `return 0`，提示里显式说明，免得当成正常退出。
- **「未找到 db.json，存档功能不可用」不再在快速探测阶段就喊**：启动时先做一次不扫盘的探测，命中不了紧接着后台深扫；
  原来这句警告出现在 `存档位置：D:\Codex\Nikke\EpinesIPS\db.json` **之前**，看着像存档坏了。现在只有扫过盘仍没找到才 warn。
- **新增 `核心目录/工具/校验服务端包.py`**：断言包内有 `epinelps.db` 且能查 `Triggers`、`db.json` 带 `DbVersion`、
  分卷合计与 `totalSize`/`sha256` 和清单一致。拿旧包跑直接 FAIL「包内缺：epinelps.db」——这次的问题它一条就能拦住。
- `20_交付/server/存档说明.txt` 补上 `epinelps.db`：**重置进度要两个一起删**，只删 `db.json` 会留下用户表与触发器表。

### 重装时丢弃 0 字节 epinelps.db（CHG-20261213-55）

- 补种子库只解决了「从没装过」的机器。**已经崩过的机器**不一样：SQLite 打开不存在的库会留下一个
  0 字节文件，而 `epinelps.db` 在 `ServerPackageManager.BuiltInKeep` 里 —— 重装时它被当存档从备份还原，
  `CopyDirOverlay` 见目标已存在且名单里有它就跳过，包内种子库永远进不来，点多少次「修复」都起不来。
- `InstallAsync` 现在先看目标目录里的 `epinelps.db`：**存在且 0 字节**就视为空壳（判据 `IsEmptyDbFile`），
  从保留名单里剔掉并在日志里说明；真有内容的库（启动成功过）一律照旧保留。
- 抽了 `EffectiveKeep(names, dropEmptyDb)` 便于回归：去重不区分大小写、空名剔除、空壳才剔 `epinelps.db`。

## 1.40.9 — 2026-12-13 15:12（已发布）

> 起因：12-13 用户反馈 8 类问题（深色模式不可读、官服目录判据打架、侧栏分组看不清、滑块太粗、体检窗口风格不一、版更看板凌乱、设置页未重构、更新检查每次报错）。批 4 先修「看一眼就知道是 bug」的那七项，批 5/6 再动版式与容错。
### Gitee 三源直连（CHG-20261213-51）

- **三个资源统一「Gitee 主源 + GitHub 兜底」**：客户端 830 MB → `kabosu666/nikke-client`（9 卷，每卷 95 MB）；服务端 216 MB → `kabosu666/nikke_-epine-ips`（3 卷，78/78/69 MB）；工作台自身 72 MB → `kabosu666/nikke_laplacehub`（整包 + manifest）。分卷尺寸是被 Gitee 的「单附件 100 MB」逼出来的，不是随便切。
- **`MirrorRules`：一条规则让所有条目都能换源**。清单里写 `{from: gitee 前缀, to: github 前缀}`，`base` / `files` / `patches` / **每一个分卷**都按它展开候选源。此前 `DownloadPartsAsync` 只把 `part.Url` 塞进 `SelfUpdateAsset`，分卷等于单点——Gitee 一挂整包就失败；`ServerManifest.Mirrors` 更是声明了从未被读过（服务端安装只传 `Parts`）。
- **清单也能国内直连**：`ClientManifestUrls` / `ServerManifestUrls` 指向 Gitee raw 的 `manifests/`（不占附件配额、可原子更新），顺序「国内优先、GitHub 兜底」，404/超时不致命。取法改为**多源都取、按版本取最高**——「先成功即返回」会让 Gitee 副本滞后时误判「已是最新」。`file://` 沙箱不掺网络源。
- **出口归属补一个域**：`DomesticHosts` 加 `giteeusercontent.com`（Gitee raw 302 后的 `raw.giteeusercontent.com` 签名域）；发行版附件 302 的 `foruda.gitee.com` 已被 `gitee.com` 子域规则覆盖。少了它，配了代理的机器会「首页直连、真正下数据又被代理接管」。通道名新增「gitee 直连」。
- **脚本同批改，防止下次重打包回退**：`打包客户端.ps1` 在打包时切分卷并直接写 `parts` + `mirrorRules`（清单与分卷同批生成，sha 不会错位）；`上传Gitee.ps1` 加 `-Include` / `-ExtraFiles`，并在上传前校验单附件 100 MB 与单仓 900 MB；`发布.ps1` 的 `mirrors` 首位插入 Gitee 直链。
- **实测约束**：Gitee 发行版附件**不支持 Range**（要 206 返回 200 全量），`SelfUpdater` 已有「非 206 则删档从头写」的处理，所以分卷在 Gitee 上不续传但不会写坏；raw 支持 Range。Gitee 配额：单附件 100 MB、单仓附件 1 GB、账号总仓库 5 GB（附件与代码分开算）。

- **自更新清单也改了取法，而且必须改**：`SelfUpdateManifestUrl` 指向 `releases/latest/download/manifest.json`——路径随版本变，国内无代理用户连「检查更新」都点不动，而自更新页只给 15 秒总预算，直连卡死时代理根本轮不上，界面只剩「检查失败」。新增 `AppConfig.SelfManifestUrls`（默认 Gitee raw 的 `manifests/manifest.json`，固定路径、覆盖内容），`LoadAsync` 分两阶段：先在国内副本与 GitHub 之间取**版本更高**的那份，两个都挂才轮到 ghfast / gh-proxy。单源 5 秒超时；已有可用清单后再向权威源探一次只给 4 秒，探不到就作罢——否则国内机器每次检查白等一轮。
- **清单解析统一去 BOM**：本地交付的 `client-manifest.json` 带 UTF-8 BOM，`JsonSerializer` 见到 U+FEFF 直接抛 `JsonException`（`HttpContent.ReadAsStringAsync` 吃不吃 BOM 随运行时版本变，不能赌）。新增 `RemoteTextLoader.StripBom`，客户端 / 服务端 / 自更新三处解析前统一调用。
- **发布流程补上「清单同步」这一步**：新增 `src\scripts\上传清单.ps1`（contents API 建/改，推前自检 JSON 合法性，推后回读 raw 比字节数）；`发布.ps1 -Upload` 在 `gh release` 之后自动调它和 `上传Gitee.ps1` 传包，缺 `GITEE_TOKEN` 时明确黄字提示补发命令。清单不放 release 附件是有原因的：附件地址带 tag、每版都变，客户端得先知道新地址才能下，而拿地址这一步本身就要走 GitHub。
- **端到端实测（2026-12-13）**：三份清单里 15 条 Gitee 直链逐条 HEAD 全部 200，且 `Content-Length` 与清单 `size` 逐字节一致——客户端 9 卷（8×99,614,720 + 73,056,860）+ files + patches、服务端 3 卷（78,643,200 / 78,643,200 / 69,215,717）、工作台 72,475,023。清单 raw 回读 3,729 B / 1,606 B / 1,736 B 与本地一致。
- **空数组会永久压掉默认值**：`JsonSerializer` 只在「JSON 里没这个键」时才用属性初始值——本机配置里 `ClientManifestUrls: []` 就这么把默认 Gitee 副本覆盖成了空，而代码里看着明明写了兜底。冒烟把清单主地址指到死端口，报的正是「1 个源都不可用」。新增 `AppConfig.HealMirrorSources()`：加载时把空的 / 全空白的数组补回默认（只有「空」才补，自建镜像一律尊重）。**凡「默认值 + 会被持久化」的数组字段都有这个坑。**
- **新增 「核心目录\工具\校验Gitee直链.py」**：发版后一条命令逐条 HEAD 三份清单里的直链，判据是「状态码 200/206 且 `Content-Length` = 清单 `size`」。清单里 tag 写错一个字就是整批 404，而客户端只会说「下载失败」，分不清是网络还是清单写错；这个工具把判据收敛掉，验收不用再手写临时脚本。
- **真实冒烟（12-13 14:40–14:56，`--client-smoke` 主地址指 `https://127.0.0.1:9/`）**：清单从 Gitee raw 取到 `target=154.8.6`，9 卷逐卷「下载并校验完成（通道 gitee 直连）」且 sha256 与清单一致，安装后 `InSync 154.8.6 issues=0/1370`；删一个文件后 `NeedsRepair issues=1`，修复后 `InSync issues=0`，`smoke 结果：PASS`。全程未走代理（日志「出口 直连（国内镜像，免代理）」），单卷 95 MB 约 48 秒。

- **切主题后页面不再「一片发白」**：玩家数据 / 版更 / 卡池 / 服务端日志这些纯 C# 搭的页面，构造时 `FindResource("GlassPanel")` 拿到的是刷子**对象引用**，`ThemeService.Apply` 换掉的是资源字典里的新对象，页面手里的旧对象不变 —— 于是卡片还是浅色、文字已经变亮，深底浅字全糊。改法两层：① 这类底色/描边一律改 `SetResourceReference`（跟着资源走）；② 切主题时由 `ShellWindow.RebuildPagesForTheme()` 整页重建一次（有任务在跑时跳过，靠第①层兜底）。设置页是 XAML + `DynamicResource`，不参与重建。
- **玩家数据页按钮深色下黑字**：`SmallButton` 原先用裸 `Button` + 手写 `Foreground`，既是刷子快照，又会被 WPF-UI 模板重设；改走 `Wpf.Ui.Controls.Button` + `Secondary`，主按钮仍钉品牌蓝。
- **侧栏分组看不清**：分组标题与子项文字原来是 `TextBlock` 默认黑色，深色主题下等于隐形；改成 `TextPrimaryBrush` / 选中态 `AccentBrush` 的资源引用。
- **侧栏子项右移约一个字**：点开的分组要能看出「这些是它的子项」，子项按钮左边距 12px（F13 ≈ 13px），悬停底色仍吃满可点区域。
- **下拉菜单文字**：`MenuRowButton` 模板的 `ContentPresenter` 补 `TextElement.Foreground="{TemplateBinding Foreground}"` —— 少了这句，`Button.Foreground` 传不到内容，WPF 退回系统默认黑字。
- **官服目录判据统一**：`EnvCheck` 原来手拼「配置根\NIKKE\sail_files\sail_version.dat」，用户把官服根填到 `…\NIKKE` 这一层（目录里直接有 `sail_files`）就被判无效 —— 而一键体检走 `OfficialPaths.Normalize`，同一目录判正常。两边现在同源，新增 4 条回归测试钉住。
- **滑块变细**：补全局 `Slider` 样式（轨道 3px、拇指 14px、行高 22、`IsMoveToPointEnabled`），替掉 WPF-UI 那套「轨道 4px / 拇指 20px / 控件高 32」。
- **设置页重排**：`文件与路径` 提到第一组（它最容易出事：工作台去哪读写全看这里），其后是数据与缓存、外观与背景、账号与凭据、关于。路径行文案 `浏览` → `选取`（4 处按钮 + 1 处说明），路径本身单击即可复制，光标变手型、Tooltip 写明「点击复制路径」。
- **一键体检窗口不再是「深色孤岛」**：窗口底色改用新令牌 `WindowBg`（深浅两套实色，独立窗口没有 Mica，半透明会透出桌面），表格 / 修复条 / 按钮全部改资源引用；标题区补 30px 图标，与侧栏铭牌同一套视觉；按钮从手写描边改为 WPF-UI `Secondary`。

### 更新检查容错（UP-01 / UP-02）

> 用户原话：「Laplacehub 更新检查每次报错」。日志 `error.log` 里是两条证据：`UPD-5011 … github.com:443 超时`，外加 finalizer 重抛的 `AggregateException` 落成 `crash-*-Task.json`。

- **找到根因：Velopack 不吃代理**。安装版走 `GithubSource`，它内部自建 `HttpClient`，既不看系统代理也不看环境变量；本机 `github.com:443` 直连必超时，于是「每次报错」。新增 `Core/NetProxy`：按 **配置 `ProxyUrl` → 环境变量 `HTTPS_PROXY`/`HTTP_PROXY` → 本机 127.0.0.1 常见端口（7897 / 7890 / 10809 / 1080）在监听** 的顺序解析出口，回环地址一律绕过（不能把本地管理接口也带进代理）。代理用 `DynamicWebProxy` 每次请求现查，改配置或开关代理软件不必重启。
- **Velopack 换成认代理的下载器**：`Core/Updates/ProxiedFileDownloader` 实现 `IFileDownloader`（下载/取字节/取字符串三条，进度回调齐全），`GithubSource` 用它；出口变了自动重建管理器。`UpdateChecker`（服务端上游版本）与 `SelfUpdateChecker`（便携版清单）也一起接上。
- **失败给分通道结论**：新增 `Core/NetDiagnostics`，失败时并行实测「直连 github.com / 直连 api.github.com / 代理 / 镜像 ghfast / 镜像 gh-proxy」5 条，每条只答「通不通 + 为什么」（超时 / 连接被重置 / 连接被拒绝 / 域名解析失败 / 200），再给一句可执行的下一步。面板里就是这 5 行 + 「下一步：…」+「复制诊断」；成功路径不跑诊断，不给正常页加网络面板。
- **未观察的 Task 异常不再伪装成崩溃**：`TaskScheduler.UnobservedTaskException` 里补 `args.SetObserved()`，只记日志（`LOG-TASK`）、不再写 `crash-*-Task.json`。之前的 crash 文件让人以为工作台在崩，实际只是网络请求的 Task 没人 await。
- **新增 `--net-check [输出文件]`**：不开界面，打印「出口解析 + 5 条通道实测 + 一次真实 Velopack 检查结论」后退出。排查「为什么更新检查报错」一条命令出结论（本次验收就是靠它）。
- **大包下载按宿主分流（客户端 830 MB / 服务端 216 MB）**：这条线原来各有自己的裸 `HttpClient`，只跟随系统代理；现在统一换成 `NetProxy.Handler()`，由 `DynamicWebProxy` **按请求宿主**决定出口——`github.com` / `objects.githubusercontent.com` 走代理，`ghfast.top` / `gh-proxy.com` / `ghproxy.net` / `gitee` / `jsdelivr` 一律直连（国内镜像再套代理等于绕境外一圈，实测慢一个数量级）。改动覆盖 `ClientManager`（清单与分卷）、`ServerPackageManager`、`UpdatePipeline`、`SelfUpdateDownloader`（整包下载与分卷共用）、`SelfUpdateMirrors`（2 秒测速探测，否则镜像探测会被代理拖慢）。新增 `AppConfig.ProxyBypassHosts` 供自建镜像补名单；镜像模板里的宿主自动算进放行名单。下载日志新增一行「出口 直连（国内镜像，免代理）」/「出口 经代理 127.0.0.1:7897（本机代理）」，出问题能立刻分清「代理没开」和「镜像挂了」。

### 版更看板改版方案（先出方案，再动版式）

- 新增 `核心目录\方案_版更看板改版_v1_20261213.md`：目标与背景、三区骨架与四节面板布局、内容优先级 L1/L2/L3、四条主交互流程、状态矩阵与异常三级展示、原型交付清单、S1–S6 实施切分。版式改动（UV-01~04）按这份方案分步落地，见下一节。
- 新增 `核心目录\原型_版更看板_v1_20261213.html`：按方案 §7 交付清单画出 A~F 六张图，内置深/浅切换、L1/L2/L3 标注层与 1280/1100 两档窗宽，可用 `?s=C&t=light&a=1&w=1100` 直达任一状态。原型是**版式与层级的验收件**，不参与编译，也不影响 `架构体检 --gate`。

### 版更看板改版落地（UV-01 ~ UV-04 = S2–S6）

按方案 §8 的顺序做，每步都能单独回退；先后关系不是排版偏好，是「后一步依赖前一步的容器」：

| 步 | 需求 | 改了什么 | 落点 |
| :--- | :--- | :--- | :--- |
| **S2** | UV-01 前半 | header 只留「更新 + 副标题 + 时间 + 全部检查」；「打开更新日志」下放到 §4 尾行；顶部新增离线 InfoBar（含「去设置关闭」） | `Views/UpdatePage.cs` |
| **S3** | UV-02 | 左列表 64px 卡行：Fluent 图标 20 + 名称 + 「当前 → 目标」行 + 右侧 pill；选中态改 1px 主色描边 + 8% 蓝底，去掉 3px 左蓝条 | `Views/UpdatePage.cs` |
| **S4** | UV-03 | 右面板四节化：§1 结论 / §2 关键数据 / §3 操作 / §4 详情；`PathRow` 单行 + 单击复制 + 「打开」；关键数据 4 列（窄窗 2×2） | `Views/UpdatePage.Ui.cs` |
| **S5** | UV-04 | 按钮三组：≤1 实心主 + ≤2 描边 + 「更多 ▾」菜单（低频/危险全收进去，危险项红字）；「需修复」只留一个入口 | `Views/UpdatePage.Ui.cs` |
| **S6** | UV-01 后半 | 离线开关迁到设置页「数据与缓存」；标题栏那枚 Toggle 与设置页双向同步（`LauncherState.Changed` 回灌） | `SettingsView.xaml(.cs)` / `ShellWindow.xaml.cs` |

- **新增 `StatusActionKind.Ghost`**：失败现场必须看得见的内联文字按钮（目前只给「复制诊断」）；`Quiet` 现在统一进「更多」菜单。
- **新增 `StatusPresenter.ShortChip`**：260 宽的列表放不下「外部安装（可接管）」，列表显示「可接管」、面板 §1 仍用全称（方案 §7.1 第 4 条）。
- **离线态整页联动**：三行 pill 灰「离线」、§1 写明未联网、主操作变「关闭离线模式」（就地关，不必跳设置）、静态缓存显示「离线未统计」。
- **主题安全**：新加的卡片/描边/pill 全部 `SetResourceReference`，不写 `#hex`；深/浅各截一轮核对（`临时车间\uv3-*`、`uv5-*`）。

## 1.40.8 — 2026-12-13（已发布）

> 起因：12-12 那次「登录后第一批加密包全 500」从反馈到定位花了三小时。不是问题难，是现场**没有任何一条证据**能说明「客户端和服务端不是同一把钥匙」——服务端日志只有成功的 `POST /v1/...: 200`，诊断包里只有客户端版本号。这一版专门补「下次五分钟能看出病因」的东西。

- **诊断包新增 `client-patch.json`**：客户端 `sodium.dll` 的 `size / sha16 / pubkeyHits / verdict`、启动器版本、两处 `intl_cacert.pem` 是否含私服 CA（拿服务端 `myCA.pem` 比对）。`pubkeyHits=0` 就是「官方原版、进游戏必卡加密包」。
- **诊断包新增 `server-crypto.json`**：服务端那份 `sodium.dll` 的同款指纹。两边 `sha16` 一对比就知道是不是同一把钥匙。
- **修好「正在写的日志收不进诊断包」**：原来用 `CreateEntryFromFile`，文件被 log4net 占着就整条跳过——被跳过的正好是最新的那份。改成共享读 + 超限只取尾部（不切坏首行）。实测：修复前 `server-logs/` 只有 12-11 的旧日志，修复后 12-12 的当前日志 919 KB 正常进包。
- **体检日志写清失败项**：`env.check END ok=False` 后面补 `err=client:...;cert:...`，不再只有一个布尔值。日志满屏 DEBUG 的 JSON dump 里，这是唯一能一眼定位的行。
- **体检的「客户端」项升级为「版本 + 钥匙」双判**：原来版本一致就绿，sodium 被换成官方原版也照样绿（这正是当时被误导的原因）。现在版本对但 `pubkeyHits=0` 直接判红，Detail 写明「进游戏会握手成功、登录后第一批加密包全 500」。
- **`--patch-check` 增指纹行**：`fingerprint: sodium exists=... size=... sha16=... pubkey_hits=... verdict=...`，远程排障一条命令拿全。
- **新增 `--diag-export <zip路径>`**：界面起不来也能把现场打包带走。

### 结构整理（B13 降级执行）

- **状态映射集中到 `Core/StatusPresenter`**：客户端/服务端状态 → 文案、色调、可执行按钮的唯一映射点，页面里不再有状态判定 `switch`。新增 26 条单测，钉住「客户端过新只能回滚、不能给校验」「服务端未安装是黄色（可装）不是红色（故障）」这类容易回归的口径。
- **`UpdatePage` 按组件拆成 4 个 partial**：主文件 1174 → 240 行，Client / Self / Server / Ui 各自成文件，纯搬运、零行为变化。
- **页面不再直接调 `AppDialog`**：GachaPage / PlayerDataPage / ShellWindow / LaunchPage 共 10 处改走 `AppServices.Dialog`（`IDialogService`），`AppDialog` 退为默认实现。`UiKit`（只有 `ApplyAccent` / `AccentTemplate`）保留——它是强调色应用器、不是弹窗门面，收进 `IDialogService` 属语义错配。
### 客户端体验整改 · 批 1（BUG-01 ~ 05 / OPT-01）

> 来源：12-13 反馈（诊断包 + 服务端日志 + 9 张截图）。规格见 `核心目录\需求_客户端体验整改_v1_20261213.md`。

- **玩官服失败不再是「Access denied」原文**：`HostsManager.Save` 把写入被拒/被占用包成 `HostsPermissionException`（`ENV-1001` / `ENV-1002`）；`GoOfficial` 在动手前先判 `Elevation.IsElevated()`，没权限直接给结论，不再先停服务端再失败。对话框带「以管理员身份重试」，走新 CLI `--elevated-go-official` 在 UAC 进程里完成切换。
- **「安全·更新源」改为「安全·补丁完整性」**：私服 `gameversion.json` 指向官方 CDN 是设计如此，旧判据让它永远红。改为看补丁有没有被官服覆盖：启动器是否 841 / 两处 `intl_cacert.pem` 是否含私服 CA / `sodium.dll` 是否配对（`SEC-2010` / `SEC-2014`）。
- **环境检查横幅重做**：文案从「待处理：路径」改成「官服客户端目录无效（ENV-0101）」，带事件代码；右侧加「去处理」直接开一键体检；自绘关闭按钮 + `_envDismissed` 标记，状态栏每 2 秒刷新不再把横幅重新顶出来。`EnvIssue` 增 `DisplayCode`。
- **背景图浅色不可见**：浅色分支原来「图 0.22 + 白遮罩 0.55 起」叠完等于纯白。改为图 0.85、遮罩 `0.35 + dim/100*0.45`。
- **Win11 深色大片白**：`image` / `solid` 模式改为「先落 `Background` 实色、再撤 Mica」，避免中间一帧无底；`system` 模式在 Mica 不可用时显式落 `WindowScrim` 实色，不再靠透明窗口 + 0.45 遮罩。
- **背景滑块不跟手**：`ValueChanged` 不再直接 `ApplyBackground()`（每次重算 640px 高斯 + 落盘 PNG，主线程堵死）。拖动只改 `BlurEffect.Radius` 与遮罩透明度，停手 350ms 才重算并保存。
- **进版更页只检测一轮**：`AddItem` 点击不再 `CheckSelectedAsync()`，`Loaded` 走 `CheckAllAsync()` 且 60 秒内不重复；「全部检查」保留为手动刷新。
- **客户端检查超时不再算「环境有问题」**：清单拉取超时（3 秒预算）会让横幅永远多一条「客户端未就绪」。改为如实标「未检测（清单拉取超时）」，不计入待处理。


### 客户端体验整改 · 批 2（外壳与信息架构）

- **标题栏重构**：去掉产品名与图标（铭牌已挪到侧栏顶卡，标题栏再放一遍是重复）。左侧改成 4 个 icon 按钮：账号（下拉菜单：目标账号切换 / 重新登录 / 刷新客户端数据 / 退出账号）、刷新数据（F5）、离线模式（开关态 icon，选中给强调色淡底）、刷新客户端；右侧留给系统窗口按钮，顺序与宽度不变。左右同高同基线，`WindowChrome.IsHitTestVisibleInChrome` 保证图标可点、空白处仍可拖窗。
- **侧栏铭牌**：`LAPLACEHUB` + 版本号（读程序集，不手写），去掉「双端启动器 · GM 控制台」这行冗余副标题。
- **连接状态块只留两块信息**：连接状态（点 + 文案 + 用户数）+ 待处理（N 项，整行可点进体检，带右箭头与悬停底色）。删掉「已连接 GM」；「先启动服务端，再登录 GM」只在未连接时出现。
- **设置入口**：左下三连按钮改为单个「设置」（齿轮 icon）；关于并入设置页底部；刷新数据搬到标题栏；缓存摘要缩成侧栏一行小字。
- **日志改成贴着日志区的折叠控件**：表头整条就是 ToggleButton（箭头 + 日志 + 最后一条摘要），箭头跟随展开状态旋转；「清空」留在表头右侧，不再是一个远离日志的独立按钮。
- **设置页按版更页层级重排**：页标题 → 分组标题 + 说明 → 卡片。分组改为外观与背景 / 数据与缓存 / 文件与路径 / 账号与凭据 / 关于；路径区升级为主卡，每行带「浏览 / 打开」，存档 `db.json` 并入同一张卡，「重新扫描」放到卡片右上角。关于卡显示版本、作者、公会与「关于与赞助」入口，版本行顺带标出 Windows 10/11 与内部版本号。
- **修「环境检查未通过」横幅压住页面标题**：横幅原来直接 `root.Children.Add`，落在第 0 行和标题叠在一起，窗口一变矮就把「启动」压住。改为进标题所在的 StackPanel，自然排在说明文字下面。
- **新增 `--ui-check` 诊断参数**：与 `--shot` 一样不抢单实例锁，但不自动退出，用于在正式实例开着的时候做真机交互核对。

### 客户端体验整改 · 批 3（版更页重排 + 检测性能）

- **进度区独立成「下载管理器」**：三个组件原来各放一条进度条，挤在同一位置、语义串台，还可能两条一起动。现在整页底部只有一块：有任务时显示组件名 / 阶段 / 进度条 / 已下总量 / 速率 / 剩余 / 取消，一次只显示一个（其余只报「另有 N 个任务在跑」）；空闲收成一行「上次：04:39 客户端 更新 · 已完成 · 用时 20 秒」；从没跑过任务则整块隐藏，不占版面。速率与剩余由 `JobHandle` 从字节进度差分算（0.7/0.3 平滑，避免一秒 8MB 一秒 300KB）。
- **按钮按场景分三组**：`StatusAction` 改为带 `StatusActionKind`（主操作 / 修复 / 低频危险）。主操作全页最多一个、实心品牌蓝、略大一号；修复类（校验、回滚）走描边；重装 / 清缓存 / 还原原文件降为文字按钮，危险项用故障红。空组不占位，所以「已是最新」不会留一块空白。服务端「外部安装」状态的主操作从「重新安装」改为「接管现有安装」——重装是破坏性动作，不该是主位。
- **客户端补丁区降级**：一键打补丁从实心蓝改为描边，避免与状态主操作抢同一屏的强调色。
- **清单读取加缓存与绕缓存**（新增 `Core/TimedCache.cs`、`Core/RemoteText.cs`）：60 秒内同一 URL 只取一次（二次检测从秒级降到毫秒级）；请求 URL 尾附时间戳 + `Cache-Control: no-cache`，绕开 raw.githubusercontent 的 CDN 副本；缓存过期后带 `If-None-Match`，内容没变走 304 只刷新时间戳。用户点「全部检查」时 `force` 绕开缓存，看到的一定是当下值。
- **「检测不到更新」变成可自证**：客户端面板加一行「上次检测 04:36:19 · 清单 v154.8.6 · 清单生成 12-11 19:41」，命中缓存时补「命中 60 秒缓存」。以前只显示版本号，资源传完却检不到更新时，用户没有任何线索判断是本地旧了还是远端没变——现在「清单生成时间」就是 GitHub 那份资产的上传时间（`Last-Modified`），一看便知。
- **服务端静态缓存加就绪校验**：不再只看 `cache` 目录存不存在，递归数文件与体积，并检查 `cache\prdenv\<版本>\staticdata\StaticData.pack`；面板显示「N 个文件 / X MB · 就绪｜缺静态表｜未就绪」，缺静态表时明说「进图会黑屏」。探测结果缓存 30 秒，清理/恢复缓存后立即失效。
- **服务端检查不再让整页陪着等**：包信息与静态缓存一拿到就先刷面板，上游版本那 25 秒超时只影响「上游」一格。
- **修工作台面板的按钮文案错绑**：原「校验并修复」实际调用的是回滚，现在按真实动作写成「回滚上一版本」（低频危险组）。
- **新增 `--dock-demo` 诊断参数**：造一个 20 秒的假下载任务，用于核对下载管理器排版（不带参数不执行）。

## 1.40.7 — 2026-12-12

- **修复：登录后第一批加密包全部 500（`Verification of MAC stored in cipher text failed`）**。根因不在服务端，在客户端 `sodium.dll`：私服客户端必须用「内置 EpinelPS 服务端 X25519 公钥」的定制版 libsodium（358,400 B），而客户端安装 /「校验并修复」会把官方原版（462,848 B，不含该公钥）放回去，补丁包又只有 CA 与启动器。结果握手正常、`ResEnterServer` 成功，随后所有 `gzip,enc` 请求解密必失败，客户端弹「系统错误」。
- **补丁判定补上 sodium**：`ClientPatchStatus` 新增 `SodiumApplied`，`Missing()` / `AllApplied()` 一并纳入。判据是「文件里能不能找到服务端公钥这 32 字节」，不看体积——体积只是构建差异，公钥才决定能不能解开包。
- **新增自动修复 `ClientPatcher.EnsureSodium`**：优先从服务端目录取 `sodium.dll`，其次程序自带 `补丁\sodium.dll`；覆盖前把官方原版备份成 `sodium.dll.bak-时间戳`，复制后复核公钥命中。「一键打补丁」与安装/修复客户端后都会自动跑这一步。
- **「玩私服」前置校验纳入 sodium**：环境全绿但 sodium 未配对时直接拦下并给两种修法，不再让用户盯着「系统错误」猜。
- **「还原原文件」** 同时还原 `sodium.dll`，玩官服时回滚干净。
- 「版本更新」页的 sodium 行从「只读展示」改为必需项三态（已应用 / 官方原版未配对 / 未找到）。

## 1.40.6 — 2026-12-12

- **清理静态缓存改为「先备份再清」**：cache 改名为 `cache.bak-时间戳`，不再直接删除；云端下载失败时可用新增的「恢复缓存备份」一键还原。
- **新增「恢复缓存备份」按钮**（EpinelPS 服务端区）：停服务端 → 把最近一次 `cache.bak-*` 恢复为 `cache`。
- 背景：清缓存后 EpinelPS 会重新下载 `StaticData.pack`；若 cloud.nikke-kr.com 不可达会直接 fatal 退出，所以必须先备份。
## 1.40.5 — 2026-12-12

- **修复 1.40.4 服务端区没显示按钮**：「导入服务端文件…」「清理静态缓存」实际只加了方法、没接到按钮栏；现在两个按钮在 EpinelPS 服务端区正常显示。
## 1.40.4 — 2026-12-12

- **「清理静态缓存」按钮**：版更管理 → EpinelPS 服务端 新增该按钮；确认后自动停服务端、删除 `EpinelPS\cache`，并提示文件数/大小；下次「玩私服」由服务端重新下载静态数据。用于修「登录后加载失败/StaticData.pack 不匹配」。
## 1.40.3 — 2026-12-12

- **日志区复制**：`LogTable` 支持鼠标选中 + `Ctrl+C` + 右键「复制选中/复制全部」；工具栏「复制」保留。
- **服务端日志原生级别配色**：解析 EpinelPS log4net 的 DEBUG/INFO/WARN/ERROR/FATAL，DEBUG 灰、WARN 黄、ERROR 红，异常堆栈整体跟随错误色，不再全白。
- **诊断包包含 EpinelPS 日志**：除 workbench 日志外，打包 `server-logs/`（最近 6 个，>8MB 只取末 2MB）以及 `server/gameconfig.json`、`gameversion.json`、脱敏的 `gamecommon.json`。
## 1.40.2 — 2026-12-12

- **日志面板可直接复制**：工具栏新增「复制」，把当前页（运行/服务端/操作/指标）复制到剪贴板；服务端控制台日志不再只能看。
- **报错标红**：服务端日志级别识别补上中文「错误/失败/警告」与 `[ERR]/[WRN]`，异常行按错误色显示。
- 含 1.40.1 的「重装客户端 · 整包」与启动后游戏进程监视。
## 1.40.1 — 2026-12-12

- **客户端「重装 · 整包」出口**：版本号没变但游戏文件被官服更新覆盖时，UpdatePage 始终提供「重装客户端 · 整包」，不用自己删目录。
- **启动后监视游戏进程**：点完「玩私服」15 秒后如果启动器已退出且没有游戏进程，Toast 明确提示去重装客户端；不再只是「点了没反应」。
- 含 1.40.0 的 ClientGuard（启动器 841 / CA / gameversion 修复）与官服更新回退。
## 1.40.0 — 2026-12-12

官服启动器升级后私服打不开的兜底（CHG-20261212-38）。

- **启动守护（新）**：`ClientGuard` 在「启动私服」前比对客户端启动器版本，不是 `0.0.6.841`（例如被官服换成 `0.0.6.905`）就就地换回内置的 841，并把两个 `intl_cacert.pem` 里的私服 CA 补回去；旧文件留 `.bak-时间戳`。启动器与 CA 内置在 exe 里，断网、不拉客户端整包也能修。
- **gameversion 回正**：同一步检查服务端 `gameversion.json` 的 `launcher_version_info.version_name`，被上游改写时改回 `nikke_launcher_0.0.6.841`（改前自动 `.bak-时间戳`）。
- **客户端回滚**：更新页「客户端」在本地版本比私服新（`ClientNewer`）时，原来的死按钮「服务端需升级」改成「回滚到 154.8.6 · 整包」，直接覆盖回私服版本的文件。
- **验收**：测试 98 → 103（新增 `ClientGuardTests`：版本判定 / 探测 / 修复 / 健康时不重复修）；`build -warnaserror` 0 警告；`架构体检.py --gate` 通过；`--selftest` 62 项全过；publish 后真启动窗口标题为 `Laplacehub`。
## 1.39.4 — 2026-12-12

- **设置改完不生效（官服路径一直「未设置」）**：B11-P1 后 `ConfigStore.Save` 仍按旧逻辑写 `LocalAppData\config.json`，`Load` 读 `%APPDATA%\Laplacehub.json`，两边错位。现在 Save 永远写主配置；启动时若发现旧 fallback 更新，自动回收成主配置。
- **启动自动体检**：外壳启动即跑环境检查；已提权时自动修复 hosts/证书并复检；未提权只提示「N 项待处理」，点侧栏可一键修复（不每次弹 UAC）。
- 含 1.39.3 的 740 自动提权、重装前停服务端、官服目录归一化。
## 1.39.3 — 2026-12-12

- **启动器需要管理员权限（错误码 740）**：`ProcessLauncher` 遇到 740/5 自动改用 ShellExecute `runas` 触发 UAC；UAC 取消时提示原因。
- **服务端重装被占用**：安装/更新前先停掉运行中的 EpinelPS（按目录匹配）；配置指向 `EpinelPS.bak-*` 时先恢复成 `EpinelPS` 再安装；目标缺失但有备份时先把最近备份放回，保住 `db.json`。
- **官服目录选择/扫描**：新增 `OfficialPaths.Normalize`，选 NIKKE 本身或上一级都能识别；设置页选错会明确提示；启动器解析兼容两层布局。
- **安装器提示「已安装」**：Velopack 上游行为，点「修复」覆盖升级（取消不更新）。
## 1.39.2 — 2026-12-12

安装版反馈的 4 个问题修复。

- **服务端路径被带偏到 `.bak` 备份目录**：`FindServerNear` 跳过 `.bak-*`/`.old-*`/`backup`；配置加载时自动把 `EpinelPS.bak-*` 修回 `EpinelPS`（只有备份时改名恢复）；服务端安装失败自动还原最近备份。
- **单实例「结束它」没结束**：Velopack 的 stub 与 current 子进程同名，现在确认后结束所有 Laplacehub 进程并等待最多 3 秒重新抢锁；已在运行而非卡死时文案改为「已经在运行」。
- **环境检查一直卡在「检查中」**：外壳启动时主动跑一次环境检查（8 秒预算）并刷新侧栏；体检窗口关闭后也刷新。
- **首次启动路径页**：去掉重复的「工作目录」标签；输入框加高到 34、统一字号 12.5、支持横向滚动与悬停查看完整路径。
- **启动器失败提示**：`ProcessLauncher` 失败时带 Win32 错误码与系统文案，便于判断是缺失/被拦截还是权限问题。
- Velopack Setup 检测到已安装时，点「修复」即可覆盖升级（取消不会更新）。
## 1.39.1 — 2026-12-12

服务端开箱可用 + 配置目录迁移 + Velopack 安装版试点。

- **服务端**：启动前预检 6 个必需文件（EpinelPS.exe/gameconfig/gamecommon/appsettings/log4net/sodium），缺 `gamecommon.json` 直接给修复指引；重装/更新保留 `db.json`、`gamecommon.json`、`appsettings*.json`、`log4net.config`、`site.pfx` 等；版更页新增「导入服务端文件…」；服务端包 r2 已内置这些文件。
- **配置目录**：配置迁到 `%APPDATA%\Laplacehub`，日志迁到 `%LOCALAPPDATA%\Laplacehub\logs`；旧文件自动迁移并改名 `*.migrated-*`；`portable.txt` 保留便携模式。
- **Velopack**：安装版入口（`VelopackApp`）与版更页安装版更新（检查/下载/重启）接入；CI 增加 Setup/Portable/delta 打包；便携/单文件仍走原自更新。
- **其它**：空 catch 归零、MessageBox 统一、日志增量读、运行指标页、体检/扫描任务化（1.39.0 之后合入）。
## 1.39.0 — 2026-12-12

弹窗/配置/UI/启动四项收口（B3/B4/B6/B7/B5）。

- **弹窗与提示**：WPF-UI `ContentDialog` 接管确认/信息/错误，`Snackbar` 接管导出与保存提示；全仓 `MessageBox` 43→0；无宿主时回退 `AppDialog`。
- **配置合并**：`settings.json` 并入 `Laplacehub.json`（schema v5），旧文件一次性导入并备份为 `settings.json.imported-*`；`BackgroundMode` 统一 `system/image/solid`，填充策略拆到 `BackgroundFit`。
- **日志**：32 处空 catch 全部改为带 `Warn` 的捕获，关键路径给具体文案；门禁新增 `empty_catch`。
- **UI Token**：字号/圆角/状态色全部走 `UiMetrics` / `Tokens.xaml`；启动页新增环境 `InfoBar`；门禁 `ui_hex/ui_font_size/ui_corner_radius` 归零。
- **启动**：发布启用 ReadyToRun（保留单文件压缩），冷启动 4.34s → **2.97s**（均值，包 70.1→76.9MB）。
## 1.38.0 — 2026-12-12

I0–I5 重构里程碑，目录与工程形态一并调整。

- **工程基座**：新增 `Laplacehub.sln` 与 `tests/Laplacehub.Tests`（xUnit，67 条纯逻辑用例）；新增 `核心目录/工具/架构体检.py`（重复文件 / 死代码 / 空 catch / 盘符 / 分层越界 / 旧副本）与基线，`--gate --baseline` 只拦新增。
- **路径与版本**：`PathService`（解析/扫描/采纳/自愈 + Changed）、`VersionService`（客户端 UTF-8/UTF-16LE/偏移多编码；服务端 stamp→gameconfig→exe 来源标注）；客户端目标版本改以客户端清单为准；`ClientStatus/ServerPackageStatus` 增加 `Unknown`，网络失败不再冒充「未安装」；首次引导可设官服路径，体检可「扫描并补全路径」。
- **日志与可观测**：Serilog 双 sink（`runtime-<日期>.log` 人读 + `app-<日期>.jsonl` 机读）、`LogScope`（START/STEP/END+耗时）、诊断包导出、崩溃 JSON；空 catch 79→32。
- **任务与更新链**：`JobManager`（同类型单飞、跨类型并行、取消、进度）；更新页三组件独立进度与取消；服务端等待改「端口 or 进程退出」，秒退 1 秒内报出 exit code、末行输出与日志目录；解压与逐文件修复移出 UI 线程。
- **组合根与配置**：`Microsoft.Extensions.DependencyInjection` + `Options` 组合根（放弃 IHost，实测快约 0.7s）；`ConfigMigrator` v2/v3→v4（迁移前备份 `Laplacehub.v{旧版本}.json`）。
- **UI 基座**：`Theme/Tokens.xaml`（7 级字号、4pt 间距、28/32/38 控件高、2/6/8/12 圆角）；扁平卡 `LhCard`；`BackdropService` Mica→Acrylic→实色三态 + 遮罩自适应；背景图预模糊缓存（`cache/blur-*.png`）；`IDialogService` 统一弹窗。
- **仓库**：仓库根迁到工位根（`src/` + `tests/` + `核心目录/`），产物不入库；发布走 GitHub Release 资产。

验证：build 0 警告、67/67 测试、gate 通过、空闲 CPU 1.66%、冷启动 4.1–4.45s（单文件自解压占大头）。
版本号与 `Laplacehub.csproj` 的 `<Version>` 一致。1.18.4 起为 WPF 版工作台；更早的 2.6.x 属于前身项目 `NIKKE_GM`，记录保留在[往期发布](https://github.com/theifxzx666-blip/Nikke_Laplacehub/releases)里，不再维护。

## 1.37.0 — 2026-12-12

用户一次报了六个问题，逐条修：

- **首次引导点「下一步」闪退**：向导是进程里第一个窗口，WPF 会把它认成 `MainWindow`，关掉它就按 `OnMainWindowClose` 关整个程序。现在从启动到主窗口就位之间一律 `OnExplicitShutdown`，主窗口 `Show()` 之后才切回 `OnMainWindowClose`（顺带消掉 1.36.0 那条 `set_ShutdownMode` 异常）。
- **旧机器找不到已装的私服 + 不能让用户自己选路径**：新增 `PathProbe.Scan()`（按标志文件递归扫盘：`sail_files\sail_version.dat` 认客户端，`EpinelPS.exe` 或 `gameconfig.json + db.json` 认服务端，跳过 `.bak-` / `backup`），首次引导打开就在后台扫描并列出候选，客户端与服务端可以分别选、分别浏览；设置页也只留「工作目录 / 私服客户端 / 服务端 / 官服 / 日志」五项，删掉启动器、补丁、备份、背景图这些派生项。配置里的 `ClientRel/ServerRel` 允许写绝对路径（不在工作目录下也能用），启动时若发现原来的位置没了会自动扫描并接上（日志里留一条「已自动接上原安装」）。
- **一键体检卡死、进程常驻、再开提示已启动**：体检窗构造函数里 `ClientPatcher.CheckAsync(...).GetAwaiter().GetResult()` 在 UI 线程上同步等异步 → 标准死锁，窗口永不出现、单实例锁一直被占。改成窗口先出来，同步检查放 `Task.Run`、补丁检查带 10 秒超时 `await`，结果回来再填表；顺带把 `DataGrid` 改成绑定 `ObservableCollection`。单实例锁被「没响应的旧进程」占着时，启动会问一句「结束它并继续启动吗」，点「是」自动收掉（以前只能去任务管理器，或者以为程序坏了）。
- **运行时没有日志，导出却是 CSV**：`LogService` 现在每条日志同时落盘 `logs\runtime.log`（8 MB 滚动到 `runtime.old.log`，每次启动写一行会话头），崩溃/强杀后还能查到；导出默认 `.log` 纯文本（`2026-12-12 01:33:12 [信息] [UPD-0001] …`），CSV 留成第二个选项，按钮文案也从「导出 CSV」改成「导出日志」。
- **装 EpinelPS 服务端报「调用线程无法访问此对象」**：下载器的进度/日志回调在线程池上跑，`UpdatePage` 直接改 `TextBlock/ProgressBar` → 跨线程异常，还被当成「通道失败」吞掉。新增 `Post()` 统一走 Dispatcher，安装/客户端/自更新三处回调全部改走它；同时把「安装无进展」看门狗在 `finally` 里停掉（以前装完还每 10 秒刷一条）。
- **manifest.json 并入客户端包**：`发布.ps1` 现在先写包内 `manifest.json`（记 exe 的 sha256）再打 zip，另写一份发布清单（记 zip 的 size/sha256）给自更新；版本号只从 csproj 读，JSON 统一 UTF-8 无 BOM。程序启动会读包内清单并在日志里报「包内清单 vX」，更新页「工作台自身」多一行自检（包内 exe 校验值对不对）。
- **顺带修掉一个会丢存档的 bug**：服务端重装先整体备份/移走目录，`keepExisting=[db.json]` 的「不覆盖」因此形同虚设（移完之后目标里没文件可保）。现在覆盖前先从备份把要保留的文件放回来，实测 `db.json` 内容保持原样。

验证：首次引导（UIA 填三个目录 → 下一步 → 主窗口出来，进程不退）、一键体检（14 秒跑完并出截图，含 17 行结果）、服务端安装（本地 HTTP 供 4 MB 包，走真实分卷下载 → 25/50/76% 进度 → 校验 → 覆盖，无跨线程异常、`db.json` 保留）、干净目录跑单文件包（读到包内清单 + 自动接上原安装）。

## 1.29.5 — 2026-12-11

- **图标右下角裁切修净**：1.29.4 的角色身体右下角正好压在 16% 圆角弧上，被削出一道斜边。角色完整包围盒复测为 (180,95)–(535,480)，改取 600 px 方框、中心 (350,300)，四周留白 95~130 px，圆角降到 12% 只吃沙发背景，角色彻底不碰边。仍只换程序内标记，ICO 未动。

## 1.29.4 — 2026-12-11

- **应用内图标放宽留白**：上一版 430 px 方框让角色几乎贴到四边，圆角看着像把角色切掉。改以角色中心取 560 px 方框（四周留明显余量），圆角 16% 只吃沙发背景不碰角色。仍只换程序内标记，ICO 未动。

## 1.29.3 — 2026-12-11

- **应用内图标换用更清晰的新图**：`Resources\laplacehub_mark.png` 从 128 px 提 to 256 px，源图 `下载.jpg` 按角色主体中心 (350,289) 取 430 px 正方形（发髻/蝴蝶结/碗/团子完整不裁切），以 0.22 圆角矩形遮罩 + `#20232A` 底生成，中心对齐；20/26 px 下角色更大更清楚。exe / 任务栏 / 桌面 ICO 未动。

## 1.29.2 — 2026-12-11

- **应用内图标换成用户提供的粉发端碗头像**：`Resources\laplacehub_mark.png` 重做（640 px 源图缩 128，保留原有圆形透明边，垫深色圆角底），标题栏 20 px、侧栏 26 px、登录窗同步。exe / 任务栏 / 桌面图标仍是 1.29.1 的拉普拉斯头像，未动。

## 1.29.1 — 2026-12-11

- **图标重做**：深色圆角底（`#20232A`）+ 圆形头像，ICO 9 种尺寸构图统一；≤24 px 用紧脸裁切（丢掉双马尾与手势），20 px 下也能看出是「金发蓝眼角色」，不再是一张糊掉的浅色照片。
- **标题栏 / 侧栏 / 登录窗改用专用 PNG**：新增 `Resources\laplacehub_mark.png`（128 px，紧脸 + 圆角）。WPF 从 ICO 取图时固定用最大帧再降采样，18~26 px 必然糊成一团，走 PNG 才可控。
- **修复启动页按钮文字重影**：按钮行 `Grid` 只声明了 7 列，而 `Grid.SetColumn` 用到 0~7，「打开客户端目录」和「打开数据目录」被折进同一格完全重叠。补齐第 8 列，star 列保留在复选框位置。

## 1.29.0 — 2026-12-11

- **浅色模式重做分层**：窗口底浅灰（`WindowScrim #EEF0F3`）、面板近白、卡片微灰（`CardBg #F4F6F9`）+ 实色描边（`#E1E5EA`）。原来浅色只是把「白色叠加」换成 96% 白，卡片与页面糊成一片、边框几乎不可见。
- **文字三级改语义色**：新增 `TextPrimaryBrush` / `TextSecondaryBrush` / `TextTertiaryBrush`，去掉深色主题那套 `Opacity 0.55~0.7`（白底上二次衰减直接看不见）；标题栏、左栏状态卡、日志条、启动页副标题全部改用资源。
- **日志表级别配色改触发器**：`LogTable` 的级别→颜色从「转换器返回固定画刷」改为 `DataTrigger + DynamicResource`，浅色下普通行不再残留 `#DDE1E6` 这种白灰字；时间/错误码列用次要色，English 列用第三级色。
- **状态色分两套**：`StatusOk/Warn/Bad/Idle` 深色用亮色、浅色压暗一档（白底对比 ≥ 4.5:1）；版更管理、连接状态点、启动页四格卡同步。
- **主按钮统一品牌蓝**：WPF-UI 的 `Primary` 取系统强调色，本机强调色偏黑、浅色下是一块黑砖；版更页主按钮改为 `AccentBrush` 直给。
- **弹窗跟主题**：`AppDialog` / `HostsWindow` 从写死深色玻璃改成 `DialogBg` / `CardBg` + 主题文字色，浅色下不再是黑板。
- **标题栏与背景**：浅色下标题栏给实色底（`TitleBarBg #F7F8FA`），背景图压到 22% 并改白遮罩，窗口边缘不再露黑边；纯色背景为深色时浅色主题回退到页面浅灰。
- **图标**：换成完整脸部特写（拉普拉斯），9 种尺寸（16–256）。

> 1.29.1 修正：1.29.0 的 ICO 大帧用整图，标题栏 18 px 显示成「整张照片缩小」，1.29.1 已统一构图并改用 PNG。

## 1.25.1 — 2026-12-11

- 更换程序图标：拉普拉斯头像，圆角裁切，打包 7 种尺寸，窗口、任务栏与 exe 资源统一。

## 1.25.0 — 2026-12-11

- **版更管理改双栏**：左侧三个组件（Laplacehub / 私服客户端 / EpinelPS 服务端），右侧详情、状态与日志。
- **私服客户端**：安装（约 830 MB）、按文件清单增量更新、完整性校验与修复；证书 CA 与 841 启动器补丁可单独应用。
- **启动前补丁体检**：客户端补丁缺失或版本与服务端不一致时，启动页先拦一次并给入口，可确认后仍要启动。
- 浅色模式与日志配色修正。

## 1.24.0 — 2026-12-11

- 自更新镜像测速与回退：ghfast / gh-proxy / 配置模板并发 2 秒 Range 探测，取最快通道，失败自动换下一个。
- manifest 自身也走镜像回退，GitHub 直连被 reset 时不再整条更新链失败。

## 1.23.0 — 2026-12-11

- 导航分组箭头与排序修正；悬停不再显示旧的「GM 工具」提示。
- 发道具 / 发角色：补中文→英文反查，英文名列不再整列空白；列宽重排；登录后自动补载列表。
- 玩家数据：新增「音乐与地图遗失物」，可一键开放全部音乐（680 首）。
- 卡池配置重做：卡池名称、UP 角色、检索、仅看开启、表头排序、sick-pull 开关。
- 「联盟 / 射击场」更名「联盟管理」。

## 1.22.0 — 2026-12-11

- 删除「版本核对」页（与版更管理重复），两个修复动作搬进「一键体检」：启动器写入版本改回 0.0.6.841、静态表 pack 就绪检查与本地补齐。
- 体检窗口新增修复条，仅在确实不一致时可点。

## 1.21.0 — 2026-12-11

- 新增 Hosts 管理窗口：查看、编辑、备份、保存并刷新 DNS，区块标记与双服切换工具兼容。
- 启动页：去掉侧栏「服务端日志」页，日志保留在启动页 Tab；玩私服成功后自动切到服务端日志。
- 版更管理：删掉常驻七步清单，实时进度交给进度条；版更日志恢复为本页独立日志。

## 1.20.0 — 2026-12-11

- 「更新与版本对齐」更名「版更管理」。
- 版更弹窗换成应用内对话框，替换全部 8 处系统 MessageBox，按钮顺序与配色统一。

## 1.19.2 — 2026-12-10

- 卡池配置：名称优先角色名、同名去重、状态三态。

## 1.19.1 — 2026-12-10

- 新增卡池配置页，走服务端 `adminapi/gacha`；修静态表行假不一致。

## 1.19.0 — 2026-12-10

- 新增玩家数据页：昵称、指挥官等级与经验、同步器、主线进度、12 项货币，先备份再原子写回 `db.json`。
- 一键体检加入五项安全审计：目录可写、更新源、端口归属、备份时效、同名系统 DLL。
- 配置与存档改为原子写，配置带 `SchemaVersion` 便于迁移。
- 修自动登录连两次。

## 1.18.8 — 2026-12-10

- manifest 自身加镜像回退，GitHub 直连被 reset 时自动走 ghfast / gh-proxy。

## 1.18.7 — 2026-12-10

- 自更新下载链路加镜像回退与重试；下载日志带通道与实测速度。

## 1.18.6 — 2026-12-10

- 修更新页 XAML 崩溃：`Style.Triggers` 里带 `TargetName` 的 Setter 挪进 `ControlTemplate.Triggers`。

## 1.18.5 — 2026-12-10

- 修自更新收尾崩溃：updater 不再依赖下载器的静态构造；替换后校验 SHA256 并强制拉起新版本，回滚同样校验。

## 1.18.4 — 2026-12-10

- 首个 WPF 版：以 `NIKKE_GM` 2.6.5 为底座改名 Laplacehub，左栏折叠、启动页四格状态、更新页双卡；WinForms 版的 hosts / 证书 / 启停 / 更新整段移植，登录不再挡启动。

### 1.40.19 体检修复与补丁交付

- 一键修复后台执行，完成后回读 hosts 与证书状态。只记录本次变化，关闭窗口仅取消该窗口仍在运行的检查。
- 移除版更页补丁包示例。补丁内容变更时，测试与发布均交付匹配清单的可导入 ZIP。

### 1.40.20 界面统一

- 主页面使用共用留白和标题样式。版更卡片使用一致的分区标题与间距。
- 移除界面中的内部层级标签和重复说明，保留生效条件、权限及存档风险提示。

### 1.40.21 布局细化与主题快捷入口

- 卡池仅在批量模式显示勾选列。调整启动选项分组、版更补丁区和侧栏。
- 顶部可切换浅色、深色、跟随系统，采用当前生效主题的图标并保存偏好。

### 1.40.22 初始化反馈与界面可读性

- 启动时发布一份环境检测报告，初始化窗口显示当前步骤和动画。
- 侧栏采用前置箭头及整行选中样式，目录加载显示进度，增强主题文字对比度。
- 背景设置增加预览卡并减少遮罩，启动页布局先提交原型。

### 1.40.23 启动页布局落地

- 常用启动按钮保持同一行，右侧图标分别展开启动选项与运行维护，两组互斥。
- 日志操作使用四个带可访问名称的图标，清空仅在支持的日志页可用。

### 1.40.24 补丁分区与版更修正

- 服务端功能补丁分区显示 01–10，支持已发布服务端 ZIP 的导入和下载，先校验清单与探针。
- 修复分卷百分比计算，客户端适配备份分类收纳并保留近期三份，其余移至回收站。
- 标题栏主题直接切换，调整登录窗背景、版更滚动条和启动检查。

### 1.40.25 独立功能补丁与启动工具

- 功能补丁从独立仓库下载，也可直接导入 ZIP。列表分列显示编号、名称、状态和核验详情。
- 实装右侧工具栏、下拉选项、电源图标。启动路径补齐可查找工作空间外的唯一候选，随后自动检测版更。
- 减轻浅色标题区域和卡片遮盖。初始化卡片另附原型。

### 1.40.26 初始化卡片与补丁应用状态

- 实装三步初始化卡片，显示程序版本、真实进度和加载动画。
- 功能补丁列表单列应用状态，使用应用记录和当前程序摘要复核。旧安装仍可按探针识别。

### 1.40.27 关于与赞助快捷入口

- 侧栏底部设置上方新增关于与赞助，复用现有窗口并保留设置内入口。

### 1.40.28 主窗口圆角

- 普通窗口使用圆角外框，最大化保持直角。Win10 以窗口区域实现圆角，Win11 沿用系统效果。

### 1.40.29 Hosts 模板与测速样本

- 补充 CDN 候选并移除小清单测速兜底。多个节点在限时内验证 HTTPS Range 样本。
- 私服模板规整回环域名；代理模式忽略传入的 CDN 固定地址。

### Laplacehub 1.40.30 已发布（CHG-20261215-14）

- 需求：启动前核验私服补丁，减少重复下载，让版更与体检进度可见。
- 改动：安装前核验服务端包，在线私服启动复核客户端三项和功能探针，缺项按版本补齐。复用摘要匹配的缓存。初始化允许提前进入，体检提供手动登录排障入口。
- 验证：Release 0 警告 0 错误，331 单测、62 包内自检、架构门禁通过。未执行外部清理工具、真实补丁覆盖或游戏登录。离线模式不做云端比对。

### Laplacehub 1.40.31 修正独立服务端窗口误报退出

- 独立控制台模式按本次启动/复用的 PID 判断进程存活，不再用上一次接管进程留下的 LastExitCode 误判新服务端已退出。
- 服务端功能补丁清单加入第 11 项，包内附带 01–11 完整补丁集。
- 验证：Release 0 警告 0 错误，331 单测通过；未发布。
## 2026-12-17 · PVP 不限次数挑战

需求：竞技场战斗提示购买次数且无法进入。改动：新人与特殊竞技场结算回包保持 99 次，服务端重启后继续允许挑战。验证：编译通过，程序 SHA256 与修复构建一致，80/443 正常监听。实机战斗回包待验证。

## 2026-12-17 · PVP 购票接口

需求：新人与特殊竞技场提示购买次数后仍无法战斗。改动：新增 `/wallet/buyticket` 处理器，测试环境直接回填两类竞技场票据各 99，不扣除钻石。验证：服务端编译通过并重启，日志此前已确认缺失接口。

## 2026-12-17 · PVP 战力与冠军决赛

需求：修复 Bot 战力、特殊竞技场队伍显示和冠军决赛入口。改动：战力等级回退、冠军组号默认化、新增决赛列表接口。验证：服务端编译通过并替换，存档与 Bot 配置保留。特殊队伍显示和决赛实机流程待回归。


## 2026-12-17 · PVP Bot 热更新与客户端刷新反馈

需求：游戏运行时修改 Bot 阵容并同步，且刷新客户端数据时必须有明确反馈。
改动：Bot 独立配置写入不再依赖主存档哈希，避免游戏运行时存档被服务端更新导致同步失败。刷新客户端数据沿用现有会话失效接口，并在成功、失败和未选择账号时显示 Snackbar。
验证：待执行工作台构建、单测和运行目录实机验证。

## 2026-12-17 · 修正冠军竞技场补丁探针

14:53 诊断显示决赛页面因缺少 Battle8 分组而中断。测试构建为 Battle8 和 Battle4 提供未开赛占位，保留已发布的 Battle2 对阵。战力按 V2.0 的技能组映射补入魔方和收藏品的内部战力。工作台区分未发布锁阵和未收到模拟结果。服务端构建与工作台 331 项测试通过，运行中的程序待切换，战力预览和战报产出待完成。

按 V2.0 的养成计算顺序计入已确认的装备超载战力，并将好感与研究纳入核心强化前的属性。未压缩服务端构建通过，尚未部署。官服精确值、配队预览和决赛全流程待验证。

本地服务端按好感等级查表，并让有效冠军决赛锁阵触发入口和徽章的决赛阶段。未压缩构建通过。运行服务端的切换被执行策略拦截，官服战力对照与决赛客户端实测仍待验证。

特殊竞技场列表按实际三轮参战角色汇总战力，同时填充对手玩家资料的战力字段。未压缩服务端构建、补丁探针及部署摘要校验通过，本地 HTTPS 返回 200。客户端显示及官服公式待对照。当前冠军赛回包停在小组赛，运行目录无决赛锁阵文件。

V2.0 备份对照发现新人列表同时填玩家资料与队伍战力，已补齐资料字段。特殊竞技场详情外层队号改为与实际轮次队号一致。未压缩构建发布成功，部署摘要一致，已登记探针通过，本地 HTTPS 200。客户端显示、官服战力公式与冠军决赛仍待核验。

13:09 的启动失败来自压缩单文件构建无法通过二进制探针，下载候选包也缺少 11–13 项。重新部署未压缩构建后，实际服务端文件通过全部 11 项已登记探针，监听 80 和 443，本地 HTTPS 返回 200。游戏登录待验证。

诊断包确认服务端已按客户端真实请求使用 /arena/champion/group，工作台仍检查旧路由 /arena/champion/groupresult，导致重启时误报 UPD-2100 并拦截启动。探针已同步到实际路由。

## 本地完整包 · 2027-01-02

- 集成此前的拉普拉斯界面、独立下载管理、实时日志、GM 资源目录、存档引导和竞技场修复，保持工作台版本 1.43.2，客户端与服务端基线为 155.6.11 / 935。
- 补齐迁移时缺失的公开证书构建资源。增加完整包生成和逐文件校验工具，游戏资源从只读来源流式写入 Zip64，现有安装不变。
- 便携模式下，资源缓存、背景、运行指标、路径记忆和旧设置导入均跟随工作台目录，不再迁移系统用户目录里的旧配置或日志。普通安装模式保留原有路径规则。
- 验证记录随本地完整包交付。游戏内实战、冠军决赛模拟和公网下载速度未实测，不据本地检查宣称全部功能已通过。

