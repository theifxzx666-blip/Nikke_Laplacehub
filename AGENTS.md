# Laplacehub · 工位契约

> 平台：`50_客户端运维` ｜ 上位契约：`F:\Codex\Nikke\AGENTS.md` ｜ 记忆：`核心目录\agent\agent.md`
> 形态：**B 型 · 工具开发** ｜ 版本：**1.43.2**（csproj `<Version>` / `<FileVersion>` 1.43.2.0，两者必须同步） ｜ 最后更新：2027-01-01

---

## 边界

**只做**：NIKKE 私服的一体化桌面工作台——双端启动（私服/官服切换）、服务端启停与日志、工作台自更新、EpinelPS 服务端更新（双渠道）、GM 管理页面、私服 ACE 处理（左侧「工具」组「ACE 处理」页）。

**不做**：不修改游戏客户端二进制；不绕过登录；不承载机器人、内容生产等其他工位的职责。私服去 ACE 仅作为本地客户端的可关开关（`AppConfig.AceHookEnabled`，默认开）：磁盘文件不改，只在私服 `nikke.exe` 启动时注入 `acehook2.dll`，官服绝不注入。

**上游依赖**：底座是 `Nikke_GM_Tool`（WPF/net10），启动与更新模块移植自 `双服切换`（WinForms）的 Core。

---

## 协作分工（2026-12-13 加）

| 角色 | 范围 | 说明 |
| :--- | :--- | :--- |
| **用户** | 全部 | **唯一裁决者**：发版、口径、要不要动服务端，都等他明确点头再动 |
| **本工位（WorkBuddy 会话）** | `Nikke_Laplacehub` 全仓 | 客户端工作台；不改 EpinelPS 源码、不改游戏客户端二进制、不碰其它工位 |
| **DSH 会话** | EpinelPS 服务端（`单机版处理`） | 解密日志、GameConfig、路由、上游同步；**不改本工位 `src\`** |
| 其它工位 | 各自目录 | 素材 / 机器人 / 数据管线与本工位无写权限交叉 |

跨界一律**不代改**：在 `核心目录\方案_*.md` 写补丁建议 + 登记到交接文档 §8 待裁决，由用户转交对方会话执行。

---

## 交接入口

接手先读 **`核心目录\方案_接手交接_v2_20261214.md`**（v1 见 `方案_接手交接_v1_20261213.md`，架构与坑仍有效）——会话 ID / 文件地图 / 门禁 / 待裁决 / 第一小时清单都在里面。本契约只管红线与流程，不记进度；进度看根 `PROJECT_STATUS.md`，已发生的事看 `核心目录\agent\agent.md`。

---

## 目录

| 目录 | 内容 |
| :--- | :--- |
| `src\` | WPF 工程源码（Laplacehub.csproj，net10-windows） |
| `20_交付\` | 发布产物：`Laplacehub-v<ver>-win-x64.zip`、`manifest.json` |
| `临时车间\` | 编译输出（`publish\`）、release 暂存、补丁验证树（按需，7 天内清） |
| `核心目录\agent\agent.md` | 决策、踩坑、发布流程 |
| `log\` | 构建与发布日志 |

**运行时部署**（不在本工位内）：`E:\[3]Nikke\Laplacehub\`，含 `Laplacehub.exe` + `补丁\` + `docs\` + `Features\` + `manifest.json` + `Laplacehub.json` + `logs\` + `backup\`。
**完整发布 SOP（1.43.0 实测，下次发版照抄）**：`核心目录\复盘_1.43.0_单角色养成与Hosts选优_20261231.md` §6。

---

## 入口

| 用途 | 命令 |
| :--- | :--- |
| 构建（单文件） | `dotnet publish src\Laplacehub.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o 临时车间\publish` |
| 打包发布 | `pwsh -File src\scripts\发布.ps1 -Version <ver>`（版本号留空则读 csproj；会同时产出**包内** `manifest.json`（记 exe sha）与 release 清单（记 zip sha）） |
| 部署 | 把 `临时车间\publish\Laplacehub.exe` + `manifest.json` + `docs\` + `Features\` 拷到 `E:\[3]Nikke\Laplacehub\`（旧 exe 先改名 `.old-<ts>`） |
| 自更新检查 | 工作台「更新」页 → 检查工作台更新（远端 manifest: GitHub `releases/latest/download/manifest.json`；离线时读 exe 旁包内清单做自检） |

---

## 验证顺序

**硬规矩（2026-12-11 加，两次踩坑后定的）**

1. **UI 改动必须真启动一次**：`dotnet build 0 error` 不代表能起来——`TitleBar.Icon` 里塞 `Border` 会让 `ShellWindow` 构造时抛 XAML 解析异常，进程活着但没有窗口（`MainWindowHandle = 0`）。判断方法：起进程后查 `MainWindowTitle`，空的或不是预期标题就说明窗口没出来。
2. **版本号只从 csproj 出**：`<Version>` / `<FileVersion>` 是唯一来源，不许在别处手写。曾两次出现“agent 报 1.27.0、exe 实际 1.26.1”，直接导致自更新判断错。**两者必须成对改**——2026-12-13 现状是 `<Version>` 1.40.9 / `<FileVersion>` 1.40.8.0（批 4 只改了前一半），发版前先补齐。
3. **首次启动类逻辑要清空配置实测**：删掉 exe 旁 `Laplacehub.json`、`%LOCALAPPDATA%\Laplacehub\{config.json,root.txt}` 再启动，确认走的是新用户路径。

1. `dotnet build src\Laplacehub.sln -c Release -warnaserror` → 0 警告 0 错误；
2. `dotnet test src\Laplacehub.sln -c Release` → 全绿（纯逻辑用例，秒级）；
3. 单文件 publish 后在**干净目录**跑一次（不能只测 bin）——曾经因为 WPF 资源没进单文件包，登录窗崩在 `resources/nikke.ico`；
4. 部署后：冷启动进「启动」页 → 服务端状态四格 → 登录 GM → GM 页可用；
5. 更新链：`--apply-update` 在沙箱验证（真包 + sha256 + 备份 + 替换 + 启动），再验 `--apply-rollback`。

---

## 变更流程（2026-12-12 起，硬规定）

> 细则：`核心目录\流程_变更提案与评审.md` ｜ 框架：`核心目录\开发框架_v1_20261212.md`

1. **先登记再动手**：任何代码 / 配置 / 脚本 / 目录改动，先在 `核心目录\agent\agent.md` 的「变更登记」表加一行 `CHG-YYYYMMDD-NN`（目标 / 影响 / 优先级 / 验收 / 回滚），状态由「提案」推进到「已核对」后才允许实施。
2. **门禁必跑**：`dotnet build` 0 警告 → `python "核心目录\工具\架构体检.py" --gate` → `--selftest` → 相关 UIA 冒烟。任何一项红，不发布。
3. **一变更一 CHANGELOG**，与代码同一 commit；破坏性改动（config schema / 更新链 / 部署目录）必须在提案里写回滚方式。
4. **复用优先（不造车）**：新增能力先查 `核心目录\选型_开源框架评估_20261212.md`——表内已有方案一律直接用，表内没有才允许自写，并在提案里列 3 个候选说明为何不合适。UI 一律用 WPF-UI 原生控件（Card/ContentDialog/Snackbar/InfoBar/ProgressRing）并按 `核心目录\设计语言与交互规范_v1_20261212.md`、`核心目录\选型_UI风格与模糊实现_20261212.md` 执行；新增页面只能是 `Features/<Name>` 切片；禁止新写 HttpClient / JsonSerializerOptions / Sha256File / 版本正则 / MessageBox / 空 catch / `CancellationToken.None` / 盘符字面量 / **硬编码色值与字号 / 活动控件上的 BlurEffect**（架构体检会拦 `ui_*` 计数新增）。
5. **热修**只用于 P0 线上故障：可跳过完整提案，但当天补齐登记、CHANGELOG 与复盘。

---

## 红线

- 改动 `gameversion.json` 的启动器版本会被上游覆盖，**部署后必须改回 `nikke_launcher_0.0.6.841`**，否则下次开启动器被文件校验拦死。
- `正式产物` 不再作为部署位置；运行时文件统一在 `E:\[3]Nikke\Laplacehub\`。
- 不 commit / push 到 `Nikke_Laplacehub` 前，先确认 release 资产与本地构建一致（版本、sha256）。
- **禁止在 `src\bootstrap-1.18.4` 上开发**：那是 1.18.4 的整份旧副本（444 文件 / 247MB，54 个文件与现版逐字节相同），只作取证；任何修复只改现工程。
- **`src\` 不进产物**：zip / exe / publish / release 一律放 `20_交付\` 或 `临时车间\`；`src\release`、`src\publish` 属历史遗留，逐步清出。
- **分层越界即失败**（P0 重构后生效）：`Domain / Platform / Infrastructure` 出现 `using System.Windows` 或直接 `new Process()` 由架构体检判红。
