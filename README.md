# NIKKE GM 控制台

EpinelPS 私服配套的 Windows 桌面管理工具。全部操作通过 HTTP 调用服务端既有管理接口完成，不修改服务端程序文件，不接管服务端进程。

- **版本**：2.6.5
- **运行环境**：Windows 10 / 11 x64；单文件自包含发布，目标机无需安装 .NET 运行时
- **技术栈**：.NET 10 · WPF · WPF-UI 4.3.0 · CommunityToolkit.Mvvm 8.4.0

## 下载

| 文件 | 说明 |
| --- | --- |
| [NIKKE_GM-v2.6.5-win-x64.zip](https://github.com/theifxzx666-blip/Nikke_GM_Tool/releases/download/v2.6.5/NIKKE_GM-v2.6.5-win-x64.zip) | 正式版，解压后直接运行 `NIKKE_GM.exe` |
| [历史版本](https://github.com/theifxzx666-blip/Nikke_GM_Tool/releases) | 全部 Release |

当前版本校验值：

| 项目 | 值 |
| --- | --- |
| 文件大小 | 66,167,318 字节 |
| SHA256 | `941ff9bcc1da6c4e01a154b247afbb6f1a1db577d78735571c6f3dc17de89097` |
| 版本资源 | 2.6.5.0 |


## 功能

| 页面 | 主要能力 | 依赖 |
| --- | --- | --- |
| 发道具 | 按名称或 ID 检索物品，显示当前持有数量，支持按列头排序、批量发送 | 原版服务端 |
| 发角色 | 检索角色并发放；列表显示该角色当前等级 | 原版服务端 |
| 装备词条 | 读取存档中的装备，批量修改装备等级与三行词条，写回 `db.json` 后触发热重载 | 本地存档文件 |
| 联盟 / 射击场 | 查看存档中的联盟结构、成员数、射击场记录；支持解绑与清空脏数据 | 本地存档文件 |
| 活动配置 | 按活动横幅或按全量活动清单强制开放活动；设置活动时间偏移 | 需配套服务端补丁 |
| 单人突袭 | 查看各期次难度进度，指定生效期次，开放至指定档位；第 8 档为挑战模式 | 需配套服务端补丁 |
| GM 指令 | 覆盖服务端全部 27 条 GM 命令，表单化填写参数，支持组合成预设批量执行 | 原版服务端 |
| 存档备份 | 将 `db.json` 快照归档，最多保留 20 份，超出后最旧的移入回收目录 | 本地存档文件 |
| 设置 | 服务端地址、账密记忆、主题与自定义背景、缓存有效期、默认邮件模板 | — |

技术特性：

- 名称本地化：内置从客户端 `Locale_*.lss` 导出的中英名称字典，界面显示中文名而非资源代号
- 缓存预热：首次连接后缓存道具 / 角色 / 装备目录，后续启动直接可用
- 主题：深色 / 浅色 / 跟随系统，支持自定义背景图（含高斯模糊与压暗）
- 全局刷新：`F5` 重新拉取当前页数据

## 快速开始

1. 启动 EpinelPS 服务端，确认 `https://localhost` 可访问管理面板。
2. 运行 `NIKKE_GM.exe`。
3. 在登录页填写管理接口地址与管理员账号密码，点击连接。
4. 首次连接后工具会预载道具与角色目录，之后可按需切换到其他页面。

服务端使用自签证书，工具对证书校验一律放行，仅适用于本机或可信内网环境。

## 构建

```bash
# 调试构建
dotnet build -c Release

# 单文件自包含发布
dotnet publish -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true -o ../publish
```

要求 .NET SDK 10.0 及以上。发布前须关闭正在运行的 `NIKKE_GM.exe`，否则文件占用会导致构建失败。

## 目录结构

```
├─ Core/          领域模型、命令目录、服务容器、导航
├─ Data/          存档读写（DbReader / GearStore / UnionService）、目录缓存、备份
├─ Modules/       功能模块声明（反射自动注册到侧边栏）
├─ Services/      HTTP 客户端、会话、设置、主题、背景、邮件
├─ Views/         各功能页与对话框（XAML + code-behind）
├─ Resources/     图标与内置名称字典
└─ name_map.json  怪物名称映射（内嵌资源）
```

## 数据文件说明

| 文件 | 体积 | 来源与用途 |
| --- | --- | --- |
| `Resources/gm_names.json` | 3.5 MB | 由客户端 `Locale_*.lss` 导出，键为资源代号，值为中英文名称 |
| `Resources/gm_char_tids.json` | 76 KB | 角色 Tid 与名称对照 |
| `name_map.json` | 2.8 MB | 由 `Locale_Monster.lss` 导出，用于把 BOSS 的本地化键还原为中文名 |

以上文件为编译期内嵌资源，缺失会导致构建失败。文件内容为游戏客户端本地化数据的摘录，**版权归 SHIFT UP 所有**，仅用于本地显示与个人学习，不作为本项目授权范围的一部分。

## 配套服务端

活动配置、单人突袭期次、刷新客户端三项功能依赖扩展接口，原版 EpinelPS 不具备。配套补丁与服务端说明见：

<https://github.com/theifxzx666-blip/Nikke_EpinelPS_Patched>

其余页面在原版服务端上即可使用。

## 已知限制

- 装备词条与联盟清理直接读写本地 `db.json`，工具与服务端必须运行在同一台机器；写入后依赖服务端 `reload-db` 命令生效。
- 活动名称在静态表中即为占位键（如 `EventStory_event_name_001`），本地无对应翻译，界面以资源代号与 ID 辅助识别。
- 单人突袭的期次指定为全局设置，对所有账号生效。
- 仅支持单服务端实例，未做多环境切换。

## 许可

源代码以 MIT 许可发布，详见 [LICENSE](LICENSE)。游戏名称、图标与本地化数据版权归 SHIFT UP 所有，不在授权范围内。
