# nikke-hosts-tool 0.6.0 借鉴分析

> 2026-12-14 ｜ 对照物：`nikke-hosts-tool (2).exe`（PyInstaller 打包 Python 3.12，主模块 `nikke_ping_tool`，版本号 0.6.0）
> 我们 1.40.14 的 hosts 选优参考的是 0.4.x 思路，这份分析它 2026-12 的升级点，评估哪些值得搬进 Laplacehub。
> 解包产物在 `临时车间\hoststool-v2\`（extract.py + out/，含全部常量）。

## 一、它新增了什么（相对 0.4.x）

### 1. 多公共 DNS 并行合并（价值 ★★★）
同时向约 20 台 IPv4 + 12 台 IPv6 公共 DNS **全部**查 A+AAAA，合并去重（v4 在前）：
- v4：Cloudflare 1.1.1.1/1.0.0.1、Google 8.8.8.8/4.4、Quad9 9.9.9.9、阿里 223.5.5.5/6.6、腾讯 119.29.29.29、114、OpenDNS、AdGuard、NextDNS、百度、CNNIC 1.2.4.8、Quad101 等
- v6：Google/Cloudflare/Quad9/阿里/腾讯 2402:4e00::、OpenDNS v6、240c::6644（CNNIC v6）等
- 单台失败只标记那台；结果按（域名,类型）进程内缓存

效果：发现不同 DNS 视角下的多个 CDN 边缘，并绕过本地 DNS 返回 127.0.0.1/0.0.0.1 的污染。

### 2. DoH 兜底（价值 ★★）
自实现 DNS QNAME/压缩指针解析 + 腾讯云 DNSPod `doh.pub` 的 DoH（`application/dns-message` POST），
UDP 被劫持/无响应时加密兜底。NXDOMAIN 视为有效空结果。

### 3. 动态 IPv6 边缘发现（价值 ★★★）
NIKKE 域名常不回 AAAA，它用「捐献者域名」拿同 CDN 的边缘池：
- **CloudFront**：查 `d1.awsstatic.com` / `docs.aws.amazon.com` / `aws.amazon.com` 的 AAAA → 2600:9000:* 边缘池（内置 10 条历史）
- **EdgeOne**：查 `edgeone.ai` 的 AAAA → 2402:4e00:* 边缘池（内置 2 条）；**必须用境外 DNS**（本地 DNS 返回 240e: 国内节点，证书不匹配）
- 池内地址再对目标域名做**严格 TLS 校验**（链+SAN+有效期）才进候选

### 4. 测速目标改为「游戏真实下载通道」（价值 ★）
- 首选：从 Player 日志正则抓真实下载（`"size":…,"url":…` → myqcloud 资源域名 + .pak 分片）
- 备用：`patch ranges` 临时文件拼 `/chunk/<hash>.pak` 当前分片；或 StaticData.pack
- 分级说明给用户：cloud 分片实测=排速度用；asset CDN 实测=仅参考，不参与排序（游戏自己解析）

### 5. 并发分段测速（价值 ★★）
多连接并发 Range 拉不同区段、按墙钟聚合 KB/s —— 比单连接 2MB 更接近启动器并发下载的真实表现。

### 6. 其它加固（价值 ★）
- cloud 是**启动必需**（第 4/7 步 Catalogue resources 靠它拿清单，注释掉会卡 4/7 弹「系统错误」）——与我们结论一致
- hosts 按字节读写（保留 BOM/GBK 注释，surrogateescape）+ 临时文件 `os.replace` 原子写
- IPv6 规范化（最短形式、v4-mapped 还原）；全局单播固定网段表 + `is_global` 兜底
- 写入模式可配：自动（v4/v6 选实测最优）/ 仅 v4 / 仅 v6 / 双栈
- 内置路径更新到 `154-b81bacd0d4`（我们 SpeedPaths 已有更新的 `154-c1495893d5`）

## 二、与 Laplacehub 1.40.14 现状对照

| 能力 | 工具 0.6.0 | 我们 | 差距 |
|---|---|---|---|
| 域名清单 | 17 个游戏域 | 17 个（含 nikke-en/jp.com） | 无缺口 |
| 候选池来源 | A/AAAA 多 DNS 合并 + hosts 现有 + 内置历史 + 手动种子 | 内置种子 + HostSeeds + hosts 现有 + **本机 DNS 单视角** | ★★★ 差距 |
| IPv6 候选 | AAAA + donors 动态发现 | AAAA only | ★★★ 差距 |
| DoH | doh.pub | 无 | ★★ 差距 |
| 吞吐测法 | 多连接分段并发聚合 | 2MB×2 单连接 | ★★ |
| 测速目标 | 日志抓真实分片，自动降级 | 固定 SpeedPaths + Range 探活 | 略逊但够用 |
| 判据 | 延迟(预热)+证书(严格)+吞吐(cloud only) | 相同（我们启发自 0.4.x） | 一致 |
| 过滤 | 全局单播固定表 | IsUsable 私网/链路本地/ULA/映射 | 一致 |

## 三、落地建议（按价值排序）

1. **P1 多 DNS 并行合并**：`HostCatalog` 候选池加一路 `MultiDnsResolver`——纯 socket UDP DNS（拼 QNAME/解 A+AAAA，代码量小）并发查 8~12 台公共 DNS + `Dns.GetHostAddresses` 本机路，合并去重进候选池。国内 DNS 黑洞（black.nikke-kr.com CNAME）场景直接受益。
2. **P1 动态 v6 边缘发现**：donors（awsstatic/aws.amazon.com/edgeone.ai）AAAA → 池 → 复用现有严格 TLS 校验过滤 → 进对应域名的候选。复用 HostPlan 已有证书判据，实现量小。
3. **P2 并发分段吞吐**：cloud 域测速改 4 连接 Range 分段聚合。提升排序真实性，工作量中等。
4. **P3 DoH**：公共 DNS UDP 被运营商劫持环境的兜底，P1 落地后视效果再上。
5. **不做**：hosts 原子写/规范化（已有等价物）、测速目标日志抓取（收益低于维护成本）。

> 决策点：P1 两项一起上，`--host-plan` 候选池数量预计从 ~6 IP/域名 提到 15+ IP/域名（多 DNS 视角 + v6 边缘），国内用户「选优后还是慢」的兜底能力显著变强。
