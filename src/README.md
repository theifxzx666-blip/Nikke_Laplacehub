# Laplacehub

NIKKE 私服的一体化桌面工作台。装客户端、起服务端、切官服 / 私服、改 GM 数据、升版本，都在一个程序里。

- **当前版本**：1.25.1
- **运行环境**：Windows 10 / 11 x64；单文件自包含，目标机无需安装 .NET 运行时
- **技术栈**：.NET 10 · WPF · WPF-UI 4.3 · CommunityToolkit.Mvvm 8.4
- **配套服务端**：EpinelPS（当前适配客户端 155.6.11 / 启动器 0.0.6.935）

## 下载

| 文件 | 说明 |
| --- | --- |
| [Laplacehub-v1.25.0-win-x64.zip](https://github.com/theifxzx666-blip/Nikke_Laplacehub/releases/download/v1.25.0/Laplacehub-v1.25.0-win-x64.zip) | 完整包（约 60 MB），解压后直接运行 `Laplacehub.exe` |
| [manifest.json](https://github.com/theifxzx666-blip/Nikke_Laplacehub/releases/download/v1.25.0/manifest.json) | 自更新清单，程序自动读取，无需手动下载 |
| [全部发布](https://github.com/theifxzx666-blip/Nikke_Laplacehub/releases) | 版本历史与客户端离线包 |

> v1.25.1 只更换了程序图标，没有单独出包；安装 v1.25.0 后按提示更新即可。

v1.25.0 安装包校验：

| 项目 | 值 |
| --- | --- |
| 文件 | `Laplacehub-v1.25.0-win-x64.zip` |
| 大小 | 62,619,798 字节 |
| SHA256 | `a7aa2034b4afc0f8115fcdd17476905550acf22219cec387a9b20221eefd282c` |
| 版本资源 | 1.25.0.0 |

## 功能

左侧导航分四组，功能都在这四处。

### 启动器

- **四格状态**：服务端、端口 443、客户端版本、启动器版本，一次看全
- **玩私服 / 玩官服**：一键切换。自动处理 hosts 私服区块、根证书、服务端拉起、客户端与启动器启动；官服侧会先收回私服设置
- **一键体检**：客户端目录可写、更新源、443 端口归属、存档备份时效、同名系统 DLL 五项检查；版本不一致时可就地修复启动器版本与静态表
- **日志三合一**：运行日志、服务端输出、操作记录分 Tab，支持着色与导出 CSV
- **Hosts 管理**：查看、编辑、备份并刷新 DNS，区块标记与双服切换工具兼容
- **一键结束**：一次收掉客户端、启动器与 EpinelPS 进程，改数据前清场用

### 版更管理

左侧选组件，右侧看状态与操作。

- **Laplacehub**：读取 release 的 `manifest.json`，对 ghfast / gh-proxy 等镜像做 2 秒测速择优；下载 → SHA256 校验 → 备份旧 exe → 替换 → 重启。失败可回滚到上一版
- **私服客户端**：安装（约 830 MB）、按文件清单增量更新、完整性校验与修复、证书 CA 与 935 启动器补丁；版本与服务端不一致时启动页会拦一次
- **EpinelPS 服务端**：比对上游版本，在本机 `dotnet publish` 后备份现有部署并替换，保留 `data` 与 `wwwroot\admin`

### GM 页面

| 页面 | 主要能力 | 依赖 |
| --- | --- | --- |
| 玩家数据 | 改昵称、指挥官等级与经验、同步器等级、主线进度、12 项货币；一键开放全部音乐 | 本地 `db.json` |
| 发道具 | 按中英文名或 ID 检索，显示持有数量，列头排序、批量与逐行数量、邮件发放 | 原版服务端 |
| 发角色 | 检索角色并发放，列表显示当前等级，可改为邮件发放 | 原版服务端 |
| 活动配置 | 勾选开放哪些活动，按日期解锁的关卡一次性全开（时间偏移） | 配套补丁 |
| 装备词条 | 读改装备等级与三行词条，多选批量修改，一键 15 阶 | 本地 `db.json` |
| 单人突袭 | 查看各期次进度，切到任意历史期次，难度直开至第 8 档挑战模式 | 配套补丁 |
| 联盟管理 | 查看联盟结构与射击场记录，解绑、清空脏数据并热重载 | 本地 `db.json` |
| 卡池配置 | 卡池名称与 UP 角色、检索、仅看开启、排序，sick-pull 开关 | 配套补丁 |
| GM 指令 | 覆盖服务端 27 条命令，表单化参数，4 套一键预设串行执行 | 原版服务端 |
| 存档备份 | 快照 `db.json`，带时间戳，删除进回收目录 | 本地 `db.json` |
| 设置 | 主题与背景（Mica / 自定义图片 / 纯色）、数据预载入与缓存、存档路径、GM 账号记忆（DPAPI 加密） | — |

界面细节：名称本地化（道具 / 角色 / BOSS 显示中文名）、列表缓存预热、深色 / 浅色 / 跟随系统、自定义背景（压暗与模糊可调）、`F5` 刷新当前页。

## 快速开始

1. 解压发布包，运行 `Laplacehub.exe`。
2. 进「版更管理 → 私服客户端」，安装客户端。首次进游戏还会从官方 CDN 拉约 28 GB 资源，边下边玩。
3. 回「启动」，点「玩私服」。服务端、端口、客户端、启动器四格转绿后游戏会自己起来。
4. 右上角填管理员账号密码登录 GM，GM 页面才可用。
5. 不放心就跑一次「一键体检」，风险项会标红并给修复入口。

## 构建

```bash
# 调试构建
dotnet build -c Release

# 单文件自包含发布
dotnet publish -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true -o ../publish
```

要求 .NET SDK 10.0 及以上。发布前关闭正在运行的 `Laplacehub.exe`，否则文件占用会导致构建失败。

服务端更新的「本机编译」同样调用 `dotnet publish`，所以做服务端升级的机器也要有 SDK。

## 目录结构

```
├─ Core/          环境控制、hosts、证书、启停、更新流水线、客户端管理、GM 命令目录
├─ Data/          存档读写（PlayerSave / GearStore / UnionService）、目录缓存、备份
├─ Modules/       功能模块声明（反射自动注册到侧边栏）
├─ Services/      HTTP 客户端、会话、设置、日志、主题、背景、安全体检
├─ Views/         各页面与对话框
├─ Resources/     图标与内置名称字典
├─ docs/          随包文档
└─ name_map.json  怪物名称映射（内嵌资源）
```

## 数据文件

| 文件 | 体积 | 来源与用途 |
| --- | --- | --- |
| `Resources/gm_names.json` | 3.4 MB | 由客户端 `Locale_*.lss` 导出，键为资源代号，值为中英文名称 |
| `Resources/gm_char_tids.json` | 77 KB | 角色 Tid 与名称对照 |
| `Resources/gacha_catalog.json` | 77 KB | 卡池类型、事件与 UP 角色表 |
| `Resources/jukebox_ids.json` | 4 KB | 音乐曲目 ID 清单，用于一键全开 |
| `name_map.json` | 2.8 MB | 由 `Locale_Monster.lss` 导出，把 BOSS 的本地化键还原为中文名 |

以上文件为编译期内嵌资源，缺失会导致构建失败。内容为游戏客户端本地化数据的摘录，**版权归 SHIFT UP 所有**，仅用于本地显示与个人学习，不在本项目授权范围内。

## 配套服务端

活动配置、单人突袭、联盟管理、卡池配置依赖扩展接口，原版 EpinelPS 不具备。补丁随包分发在发布包的 `补丁\` 目录，服务端侧说明见：

<https://github.com/theifxzx666-blip/Nikke_EpinelPS_Patched>

其余页面在原版服务端上即可使用。

## 已知限制

- 直接改 `db.json` 的页面（玩家数据、装备词条、联盟管理）要求工作台与服务端在同一台机器；写入后依赖服务端 `reload-db` 生效。
- 活动名称在静态表中就是占位键（如 `EventStory_event_name_001`），本地无对应翻译，界面以资源代号与 ID 辅助识别。
- 单人突袭的期次指定是全局设置，对所有账号生效。
- 只支持单服务端实例，未做多环境切换。
- 服务端使用自签证书，工作台对证书校验一律放行，仅适用于本机或可信内网。
- 客户端本体只分发核心文件，28 GB 资源缓存仍走官方 CDN。

## 许可

源代码以 MIT 许可发布，详见 [LICENSE](LICENSE)。游戏名称、图标与本地化数据版权归 SHIFT UP 所有，不在授权范围内。
