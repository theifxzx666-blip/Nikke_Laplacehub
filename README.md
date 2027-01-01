# Laplacehub

NIKKE 私服一体化桌面工作台（WPF / .NET 10）：双端启动、EpolPS 服务端启停与日志、客户端与服务端更新、GM 管理页面。

> 仓库根 = 工位根：源码在 `src/`，测试在 `tests/`，契约/方案/记忆在 `核心目录/`。

## 构建与测试

```powershell
python "核心目录\工具\准备构建资源.py"
dotnet build src\Laplacehub.sln -c Release -warnaserror
dotnet test  src\Laplacehub.sln -c Release
python "核心目录\工具\架构体检.py" --gate --baseline "核心目录\工具\架构基线.json"
```

首次构建会下载约 2.1 MB 的固定版本资源并逐文件校验 SHA-256，包含启动器、内置客户端补丁、种子存档清单和 16 个服务端补丁。已有资源摘要一致时直接复用，同名不同内容的本地文件会保留并报错。可用 --offline 只检查已有资源。

## 打包发布

```powershell
pwsh -File src\scripts\发布.ps1            # 版本号从 src\Laplacehub.csproj 读
pwsh -File src\scripts\发布.ps1 -Upload    # 建 GitHub Release（zip + manifest）
```

产物在 `临时车间\publish` 与 `临时车间\release\<ver>`；`20_交付/`、`临时车间/`、`bin/`、`obj/` 不入库，发布走 Release 资产。

## 目录

| 路径 | 内容 |
| :--- | :--- |
| `src/` | WPF 工程（`Laplacehub.csproj`）、Core/Data/Services/Views/Theme、脚本与文档 |
| `tests/` | xUnit 测试工程 |
| `核心目录/` | 工位契约、实施计划、设计语言、选型评估、记忆与工具 |
| `AGENTS.md` | 工位契约（协作与验证规则） |

## 文档

- 实施计划：`核心目录/实施计划_v1_20261212.md`
- 开发框架：`核心目录/开发框架_v1_20261212.md`
- 待办与路线图：`核心目录/待办与路线图_v2_20261212.md`
- 设计语言：`核心目录/设计语言与交互规范_v1_20261212.md`

## 许可

见 `LICENSE`。
