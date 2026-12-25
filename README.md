<p align="center">
  <img src="docs/icon.png" width="112" height="112" alt="Chorus 图标">
</p>

<h1 align="center">Chorus（合唱）</h1>

<p align="center">一个 Windows 原生的 <a href="https://sing-box.sagernet.org/">sing-box</a> 图形客户端 · WinUI 3 / C# / .NET 10</p>

<p align="center">
  <a href="https://github.com/fansa92/Chorus/actions/workflows/ci.yml"><img src="https://github.com/fansa92/Chorus/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
  <a href="https://github.com/fansa92/Chorus/releases"><img src="https://img.shields.io/github/v/release/fansa92/Chorus" alt="Release"></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/fansa92/Chorus" alt="License"></a>
</p>

<p align="center">
  <sub>设计理念来源于 <a href="https://github.com/appshubcc/Bettbox">Bettbox</a>（appshubcc/Bettbox）：界面布局、交互逻辑与视觉风格均参考该项目。</sub>
</p>

> 名字由来：sing-box 的 **sing** → 一组节点像合唱团（chorus）一样协同工作。

核心思路：GUI 不实现代理协议，只做三件事 —— **生成配置、管理 sing-box.exe 进程、消费 Clash API**（流量、策略组切换、测速）。编译全部交给 GitHub Actions，本地只写代码和跑单元测试。

## 界面

界面布局参考 [Bettbox](https://github.com/appshubcc/Bettbox)：左侧导航 + 卡片式内容区。应用图标同样是圆角方形瓦片式的 WinUI 风格（渐变底 + 白色图形），任务栏、托盘和侧栏共用同一套视觉。

**仪表盘** —— 运行开关（显示运行时长）、流量统计（实时上下行 + 走势曲线 + 累计流量）、内核内存（工作集均值/峰值 + 走势）、**内网信息**（本机网卡的 IPv4 / IPv6 地址，VPN / TUN / Hyper-V 等虚拟网卡单独标注）、网络检测（出口国家的国旗 + IP / 地区 / 运营商 / 延迟，核心没开也能测，直连兜底）、出站模式、活动连接（含一键断开）、快捷开关。
![仪表盘](docs/screenshots/dashboard.png)

**策略组** —— 每个策略组一个标签页，组内节点自适应阵列排布；支持搜索、单组/全部测速、点击切换节点，节点上直接显示协议与延迟。标题栏的「自定义」按钮打开**策略组开关**面板（参考 Bettbox 代理页「自定义」）：不想要的组直接关掉，不会写进生成的配置；标题栏的「设置」按钮打开**展示设置**面板（参考 Bettbox 代理页 ProxiesSetting）：风格 / 排序 / 布局 / 尺寸 / 图标样式五个维度自由调，列表模式另有组头吸顶与「显示已关闭的组」。**自动测速组**（`urltest`）也可以像手动组一样点节点临时钉住，再点一次同一节点即取消、交还内核自动选择。
![策略组](docs/screenshots/proxies.png)

**订阅** —— 多订阅管理，点卡片即可切换「当前使用的配置」（Bettbox 的 profile 语义），卡片上带状态徽标、相对更新时间、节点与策略组数量。
![订阅](docs/screenshots/subscriptions.png)

**连接管理** —— 侧栏「连接」页每 2 秒轮询 Clash API `/connections`，逐条列出**目标域名/IP、进程、命中规则、代理链路、上下行总量与实时速率、连接时长**；支持按域名 / IP / 端口 / 进程 / 规则 / 链路搜索，按「代理 / 直连 / 阻断」和 TCP/UDP 过滤，按最近建立 / 下载量 / 上传量 / 进程排序；可逐条断开或一键断开全部。列表按连接 Id **增量更新**（不是每轮重建），滚动位置和鼠标焦点不会跳。配合日志页的「路由链路」可以完整看到「哪个进程、走了哪条规则、经哪几个节点、跑了多少流量」。

**规则** —— 三标签展示真正生成进 `config.json` 的路由规则、规则集与 DNS；条件翻成中文，点行展开原始 JSON。

路由规则：
![路由规则](docs/screenshots/rules-route.png)

规则集（远程 `.srs`，支持一键清缓存重下）：
![规则集](docs/screenshots/rules-ruleset.png)

DNS 服务器与 DNS 规则：
![DNS](docs/screenshots/rules-dns.png)

**日志** —— 核心 stdout 与应用日志合并展示，按来源/级别/模块筛选、关键词搜索，点行展开可看详情、复制、只看此模块。
![日志](docs/screenshots/logs.png)

**设置** —— 分组卡片 + 行式条目，改一项存一项（没有「保存」按钮）：端口、局域网、TUN、系统代理、订阅 UA、是否启用订阅自带的分流规则、日志等级、托盘行为、**IPv6 开关**、**主题（浅色 / 深色 / 跟随系统）**、**语言（跟随系统 / 简体中文 / English）**。
![设置](docs/screenshots/settings.png)

## 功能

**核心**

- 启动 / 停止 sing-box 核心，启动前自动 `sing-box check` 校验配置
- 核心异常退出后按 2s → 5s → 15s 退避自动重启（最多 3 次，稳定运行 60 秒或手动启停后清零），最后一行 FATAL 原因直接显示在状态栏
- 内置 `--start` 参数：带该参数启动时自动拉起核心（开机自启 / 脚本化启动用）
- 托盘图标：关闭到托盘、托盘退出、单实例

**界面**

- 左侧导航：仪表盘 / 策略组 / 规则 / 订阅 / 日志 / 设置
- 仪表盘卡片：运行开关（显示运行时长）、**流量统计**（实时上传/下载速度 + 曲线 + 累计流量，一张卡说完）、**内核内存**（核心进程工作集，每 2 秒采样，给均值与峰值 + 走势）、**内网信息**（本机各网卡的 IPv4 / IPv6 地址一张卡说完，VPN / TUN / Hyper-V 等虚拟网卡单独标注）、**网络检测**（经当前代理端口测出口 IP / 地区 / 运营商 / 延迟，并按国家代码显示国旗，可一键重测；**核心没开也能测**——走直连探测，不再有「未开启内核」的空白提示）、出站模式（规则 / 全局 / 直连，经 Clash API 实时切换）、活动连接（含一键断开全部）、快捷开关（系统代理 / TUN / 允许局域网）
- 多源 IP 查询：ip-api.com、ipwho.is、ipinfo.io、ip.im、iplark.com、ifconfig.co **并行竞速**，第一个成功即采用（单源超时 10 秒）；全部不可用时退回**本地 GeoIP 段表**（内置常用 CIDR，最长前缀匹配）并标注来源，卡片上会显示实际用的是哪个源
- 主题：浅色 / 深色 / 跟随系统三档，设置里改、立即生效（含托盘与弹层）
- 语言：跟随系统 / 简体中文 / English，内置轻量字符串表，改完立即切换
- 提示条（信息 / 警告 / 错误）几秒后自动消失（4 / 6 / 8 秒），也可以手动关掉
- 策略组：**每个策略组一个切换标签，组内节点阵列式排布**；按名称搜索、单组测速、全部测速、点击节点切换；**核心未运行时显示上次读取的策略组快照（只读）**，不再是一片空白
- **自动测速组显示内核当前选中的节点**：组名下面写明「由内核自动选择（当前：xxx）」，被选中的节点卡片用紫色边框标记（与手动选中的蓝色区分）；每 15 秒读一次 `/proxies` 刷新，只读不写。快照里同样保存这份「当前节点」，核心停止后还能看到最后一次的选择
- 切换节点、切换出站模式后**自动重测网络信息**（出口 IP / 地区 / 运营商 / 延迟都跟着新出口走；连续切换会作废旧请求，只采用最新结果）
- IPv6 开关：设置里一键切换，落在生成的 `dns.strategy`（`prefer_ipv6` / `ipv4_only`），重启核心后生效
- 日志页：250ms 合批渲染；来源（核心 / 应用）、级别、关键词 + 模块筛选（空格分隔多个条件 AND）；点行展开看原始负载，可复制 / 只看此模块 / 导出；自动滚动可关，翻上去看历史时不会被打断
- **日志每条都标出走的链路（参考 Bettbox 的请求页）**：`outbound/vless[HK 01]` 这类连接日志会额外挂一个「🚀 节点选择 → HK 01」的链路标记，展开还能看到命中的路由规则，搜索框里敲节点名或策略组名可以把这一条连接的日志全捞出来。实现上是在页面开着时每 2 秒读一次 Clash API 的 `/connections`（sing-box 的 `chains` 是「最终出站 → … → 顶层策略组」，`rule` 是命中的规则），按日志里的目标地址（host:port / ip:port）配对；连接已经结束、配不上时退回日志里的那个出站 tag（灰色标记），不谎报成策略组链路
- 规则页：路由规则 / 规则集 / DNS 三个标签，从**实际生成的配置**解析，条件翻中文，可展开原始 JSON；规则集支持一键清缓存重新下载
- **网络一键诊断**（仪表盘「一键诊断」）：按当前设置跑七项只读检查——本机网络 / 系统 DNS / 核心状态 / Mixed 端口 / API 端口 / TUN 权限 / 经 Mixed 端口的 HTTP 连通性，每项给「通过 / 注意 / 失败 / 跳过」加一句「检查什么」，可中途取消（取消后保留已完成项，未完成项不算通过）。全程不改配置、不动系统代理、不访问订阅服务、不上传结果，只向现有探测站点 `www.gstatic.com` 发请求，每项 5 秒超时。结论基于开始诊断那一刻的设置与核心状态，改过设置要重启核心再测

**订阅**

- 多订阅管理：添加 / 更新 / 全部更新 / 编辑 / 删除（删除有二次确认），每个订阅独立保存节点与更新状态
- **阵列式卡片布局（参考 Bettbox 配置页）**：订阅按可用宽度自动多列排布，状态徽标、失败原因、配置检查结论和「更新 / 检查 / 编辑 / 删除」全部收在卡片内，更新中在操作区原地换成进度环
- **更新订阅不会切换配置**：点「更新」只刷新那份订阅的内容，当前使用的配置保持不变；只有点卡片空白处才切换（新增订阅时若还没有任何配置，才会自动选它）
- **直连更新开关**：开启后拉订阅只走直连，完全不经核心代理——不需要先启动核心，也不受「当前使用的配置」影响（订阅地址在墙外时可能失败，关掉即恢复「代理优先」）
- **订阅自动更新**：订阅页顶部的开关 + 周期（1 / 6 / 12 / 24 小时）。只在应用运行期间跑（收进托盘也算，进程退出即停），定时器每分钟醒一次只看有没有到期的订阅，到点的逐个更新并写明「成功 x，失败 x」。失败保留上一份可用配置，下个周期照常重试；**不会自动切换订阅、也不会重启核心**，新配置要下次启动核心才生效。上次更新 / 尝试时间记在每个订阅上，时钟回拨或手改时间不会让它永久停更
- **用量与到期**：服务端在响应头（`Subscription-Userinfo`）里给出配额时，卡片上直接显示「剩余 x GB / 总量（已用 x%）」和到期时间；额度不足 10%、7 天内到期或已到期时这行字转橙/转红。页顶会汇总一条「用量提醒」列出具体是哪份订阅，约 6 秒后自动收掉，每次进入订阅页重新提示一次（长期挂着的红字没人读，细节始终留在卡片上）。服务端不提供这些信息就完全不显示这一行（不猜、不编）
- **配置检查**：添加或更新订阅后，把这份订阅单独渲染成 `config.json` 交给 sing-box 自带的检查器（`sing-box check`）静态校验——不启动核心、不占端口、不需要额外组件。检查不通过时**保留上一份可用配置**并把原因写在卡片上；卡片上也有手动「检查」按钮（未找到 `sing-box.exe` 时如实标注「已跳过」）
- **选择当前使用的配置**：点卡片即切换，只有选中的那份参与生成配置（节点、策略组、以及它自带的 route/dns 都跟着换），手动节点始终附加；未选择时退回「全部合并」的旧行为
- 订阅自带的 `route` / `dns`（含远程规则集）会合并进生成的配置：校验出站与规则集引用、剔除悬空项、修好 `dns.final` 与 `route.default_domain_resolver`，去掉订阅里的 `clash_mode` 内置规则避免与 Chorus 自己的冲突
- 支持手动粘贴分享链接（`ss` / `vmess` / `vless` / `trojan` / `hysteria2` / `anytls`）与 sing-box 原生 JSON 订阅
- sing-box JSON 订阅的顶层 `endpoints`（MASQUE / OpenVPN / IKEv2 / OpenConnect 等）与 inline `providers` 会展开为节点，未知协议以原始 JSON 保留、生成时原样输出，`detour` 链式代理不断；remote / local provider 原样透传。订阅里不认识的顶层段（`http_clients` / `certificate_providers` / `services` / 额外 inbounds 等）也会保存并带入生成配置
- 支持 `clash://` 与 `sing-box://` 深链导入（`install-config?url=&name=`）；协议已被其他客户端占用时不抢注
- 拉取 UA 可配置（默认 `sing-box`，订阅转换服务据此返回 sing-box JSON 或 Clash YAML）
- 拉取容错链：**核心代理 → 多 DNS 取并集 + IP 竞速 → 普通直连兜底**。竞速会并发查询系统 DNS 与 223.5.5.5 / 119.29.29.29 / 9.9.9.9 / 8.8.8.8，合并去重后对每个 IP 并发做 TCP（HTTPS 则带 SNI 做 TLS 握手）探测，取最快可用的那个并用 `SocketsHttpHandler.ConnectCallback` 钉住 IP 请求（SNI / 证书校验照常，规避 DNS 污染与部分 CDN 边缘 IP 被墙）

**策略组**

- sing-box JSON 订阅里的 `selector` / `urltest` / `loadbalance` 策略组自动导入，支持 `use_all_providers` 与 `include` / `exclude` 正则筛选（地区组可按国旗正则自动匹配）；仪表盘默认生成「🚀 节点选择」（手动）与「♻️ 自动选择」（urltest）
- **自动测速组也能手动选节点**：`urltest` 出站本身没有选择接口（Clash API 对 URLTest 组的 `PUT` 会返回 `Must be a Selector`），Chorus 在生成配置时给它套了一层 selector 包装（外层沿用原组名，内层是 `◈ 自动·<组名>` 的 urltest），于是自动组可以像手动组一样点节点**临时钉住**；再点一次同一节点（或点信息条的「交还内核自动选择」）即取消钉住，交还内核按延迟自动选择。钉住的选择写进 `settings.json` 的 `AutoGroupPicks`，重启后依然保持
- **策略组自定义（参考 Bettbox 代理页「自定义」）**：策略组页标题栏的「自定义」按钮打开组开关面板，不想要的组直接关掉——关掉的组不会写进生成的配置（`settings.json` 的 `DisabledGroups`），也从所有 selector 的成员里移除；第一个非 GLOBAL 组、GLOBAL、MATCH 指向的组锁定不可关。保存时重新校验配置，失败自动回滚
  - 控件对应关系（Bettbox 是 Flutter，WinUI 3 没有一一对应的组件）：Bettbox 的 `AdaptiveSheetScaffold` 自适应底部弹层 → Chorus 用 `ContentDialog` 承载；Bettbox 的 `CommonCard` → `Border` + 卡片背景画刷；Bettbox 的 `ListTile` → `Grid` 左标题右开关；Bettbox 的 `Switch` → `ToggleSwitch`。面板内容用纯代码逐行生成（`StackPanel` + `ScrollViewer`），不用 `ListView` + `DataTemplate`——WinUI 3 的 `DataTemplate` 无法纯代码装载内容（`LoadContent` 非虚拟化、`SetContentPresenter` 不存在），而策略组数量通常只有几十个，一次生成完全够用
- **策略组展示设置（参考 Bettbox 代理页 ProxiesSetting）**：策略组页标题栏的「设置」按钮打开展示设置面板，只影响策略组的**展示方式**、不写进生成的配置、改完立刻生效；五个维度（风格 / 排序 / 布局 / 尺寸 / 图标样式）外加两个开关（组头自动吸顶、显示已关闭的组），全部存进 `settings.json` 的 `Proxies*` 字段，下次启动还原。控件与上面「自定义」面板同一套纯代码生成方式
- 用户可在 JSON 中自定义策略组，支持：
  - 精确引用节点名
  - **嵌套引用其他策略组（在组里选择「节点组」）**
  - `"*"` 展开为全部节点
  - 通配符按节点名筛选（如 `*香港*`）

**高级（设置页）**

- 自定义策略组 / 自定义规则（process / domain / domain_suffix / domain_keyword / ip_cidr）/ 自定义 DNS 的文本行编辑器，不用再手写 `settings.json`
- 覆写配置：填一段 JSON，生成配置的最后一步深合并覆盖任意字段（对象递归、数组整体替换），解析失败忽略、不阻断启动
- 配置导入 / 导出 / 备份（导入先校验能解析才覆盖，导入后退出重启生效）
- 「规则集经代理下载」开关：远程规则集可改走「🚀 节点选择」下载，解决冷启动直连下不到规则集导致核心起不来的问题

**系统集成**

- 系统代理一键开关（写注册表 + WinINET 广播立即生效，仪表盘实时切换）
- TUN 模式（配置开关，需管理员运行）
- 实时上/下行流量（Clash API WebSocket `/traffic`），累计流量按会话统计
- 内核内存：读核心进程工作集（每 2 秒），界面给出当前值、均值与峰值
- 网络检测：走当前代理端口探测出口 IP / 地区 / 运营商并测一次 HTTP 延迟；卡片左侧按出口国家显示国旗（271 面，本地资源、离线可用），查不到归属时退回地球图标；代理链路不通时自动直连兜底并在卡片上标注

## 技术栈

| 层 | 选型 |
| --- | --- |
| 运行时 | .NET 10（`net10.0-windows10.0.19041.0`） |
| UI | WinUI 3 / Windows App SDK 1.8 |
| MVVM | CommunityToolkit.Mvvm 8.4 |
| 托盘 | H.NotifyIcon.WinUI |
| 核心 | reF1nd sing-box 1.15 线（CI 从 `reF1nd/sing-box-releases` 打包最新 1.15 发布，含 prerelease，位于 `core\sing-box.exe`；WARP MASQUE / providers / loadbalance 等为 reF1nd fork 功能，官方核心不认这些字段） |
| 测试 | xUnit（321 个用例，`Chorus.Core` 跨平台可跑） |

## 目录结构

```
Chorus/
├─ .github/workflows/        # CI：单元测试 + 编译发布；Release：打 tag 出 Release
├─ docs/screenshots/         # README 用的界面截图
├─ src/
│  ├─ Chorus.Core/           # 纯 .NET 逻辑库（可跨平台单测）
│  │  ├─ Models/             # NodeEntry / ProxyGroup / AppSettings / SubscriptionEntry
│  │  ├─ Parsing/            # 分享链接、订阅解析、订阅 route/dns 抽取、核心日志清洗
│  │  ├─ Configuration/      # ConfigGenerator、RoutingMerger、ConfigInspector
│  │  ├─ Net/                # 最小 DNS 查询、多 DNS 并集 + IP 竞速、出口 IP 多源查询、本机内网地址与 GeoIP 段表
│  │  ├─ ClashApi/           # Clash API 客户端（HTTP + WebSocket）
│  │  ├─ Interop/            # Job Object（随宿主退出杀核心）
│  │  └─ ...                 # 进程管理、系统代理、订阅下载
│  └─ Chorus.App/            # WinUI 3 应用
│     ├─ Views/              # 七个页面 + 主窗口
│     ├─ ViewModels/
│     └─ Services/           # AppServices、AppRunner（核心生命周期）、ThemeService、Loc
├─ tests/Chorus.Core.Tests/  # xUnit 单元测试
└─ scripts/make-icon.ps1     # 重新生成占位图标
```

## 开发工作流

1. **写代码**：逻辑放 `Chorus.Core`，UI 放 `Chorus.App`。
2. **本地跑测试**（需要 .NET 10 SDK）：
   ```bash
   dotnet test tests/Chorus.Core.Tests/Chorus.Core.Tests.csproj -c Release
   ```
3. **推送**，GitHub Actions 自动完成单元测试 + `dotnet publish`（win-x64），同时产出**自包含**与**框架依赖**两个包：
   `Chorus-win-x64.zip`（内置 .NET 运行时，解压即用）与 `Chorus-win-x64-framework-dependent.zip`（体积小，需先装 .NET 10 运行时）。
4. **本地出包**（可选，需要 Windows + .NET 10 SDK）：
   ```bash
   # 自包含（内置 .NET 运行时）
   dotnet restore src/Chorus.App/Chorus.App.csproj -r win-x64
   dotnet publish src/Chorus.App/Chorus.App.csproj -c Release -r win-x64 \
     --self-contained true -p:PublishSingleFile=false -p:Platform=x64 --no-restore -o dist/app

   # 框架依赖（.NET 运行时由系统提供；Windows App SDK 仍随包内置）
   dotnet restore src/Chorus.App/Chorus.App.csproj -r win-x64 \
     -p:SelfContained=false -p:WindowsAppSDKSelfContained=true
   dotnet publish src/Chorus.App/Chorus.App.csproj -c Release -r win-x64 \
     --self-contained false -p:WindowsAppSDKSelfContained=true -p:Platform=x64 --no-restore -o dist/app-fd
   # publish 不会带上核心，记得把 sing-box.exe 放到 dist/app/core/ 与 dist/app-fd/core/
   ```
   > `SelfContained` 与 `WindowsAppSDKSelfContained` 是两个独立开关：前者控制 .NET 运行时是否打进包，后者控制 Windows App SDK 运行时是否打进包。只把前者设成 `false`，用户就只需要装 .NET 10 运行时，不必再单独装 Windows App Runtime。
5. **发版**：推 tag 触发 Release 工作流：
   ```bash
   git tag -a v0.2.0 -m "v0.2.0 连接管理页 + 日常体验包" && git push origin v0.2.0
   ```

## 用户使用说明

1. 从 [Releases](https://github.com/fansa92/Chorus/releases) 下载并解压（**都已内置 reF1nd sing-box 1.15 线核心**，位于 `core\sing-box.exe`，构建时自动打包该线最新发布），按需选一个：
   - `Chorus-win-x64.zip` —— **自包含**，什么都不用装，解压即用（压缩包约 115 MB）
   - `Chorus-win-x64-framework-dependent.zip` —— **框架依赖**，压缩包更小（约 80 MB），但需要先装 [.NET 10 运行时（桌面运行时 · x64）](https://dotnet.microsoft.com/download/dotnet/10.0)

   两个包功能完全一致，Windows App SDK 运行时都已随包内置，不用另外安装。
2. 启动应用 → 侧边栏「订阅」页添加订阅链接（支持多个，点卡片可切换当前使用的配置）→ 仪表盘打开开关。
3. **首次运行是干净的**：安装包里不带任何订阅链接，`系统代理` / `TUN` / `允许局域网` 全部默认关闭，代理只在你手动打开开关后才生效。
4. 也可以在设置页手动粘贴分享链接补充节点；手动节点会附加到当前选中的订阅上。
5. 设置与节点保存在 `%LOCALAPPDATA%\Chorus\settings.json`（**不在安装目录里**，升级/换包不会把订阅信息带进发布包；卸载时删掉该目录即可清干净），日志在 `%LOCALAPPDATA%\Chorus\crash.log`（异常才写）。
6. 想换核心版本：替换 `core\sing-box.exe`，或把新版放到 `%LOCALAPPDATA%\Chorus\core\`（优先读便携目录）。
   注意：含 WARP MASQUE 前置、`providers`、`loadbalance`、正则筛选组的订阅（如 tg1-sb）必须用 **reF1nd 1.15 线核心**，换成官方核心会因未知字段检查失败；普通订阅对核心的要求是 sing-box 1.12 或更高版本。

### 托盘与开机自启

- **托盘菜单**：右键托盘图标可直接启停核心、切换出站模式（规则 / 全局 / 直连，`●` 标出当前项）、拨动 `系统代理` / `TUN 模式` / `允许局域网`、跳到连接 / 策略组 / 设置页，或退出。菜单每次弹出前按当前运行态与界面语言刷新文案；命令读的是实时状态，不会点错。
  > H.NotifyIcon 的 `PopupMenu` 模式生成的是**原生菜单**：菜单项必须在 XAML 里静态定义、且操作只走 `Command`（`Click` 事件不会触发），`Opening` 事件也不保证触发。运行时增删 `MenuFlyout.Items` 会让整个菜单消失，所以代码只改文本和 `IsEnabled`。
- **开机自动启动**：设置页「其他」分组的开关写 `HKCU\...\CurrentVersion\Run`，值为 `"<Chorus.App.exe>" --start`（启动即拉起核心），不需要管理员权限。状态以注册表为准、不写进 `settings.json`，避免两处状态不一致；关闭时只删本应用写的项，不会动别人占用的同名项。
- **系统代理原值恢复**：开启系统代理前会快照你原本的 `ProxyServer` / `ProxyOverride` / `AutoConfigURL` 到 `%LOCALAPPDATA%\Chorus\system-proxy-backup.json`，关闭时按快照还原，而不是只把开关置 0 —— 否则用户自己配的公司代理或 PAC 会被覆盖后找不回来。恢复前会核对代理是否仍指向本应用端口，中途你自己改过就一律不动。

### 外观与语言（设置页）

- **主题**：设置页「外观」分组可选「浅色 / 深色 / 跟随系统」，改完立即生效（含托盘菜单与弹层）。
  实现上只改窗口根元素的 `FrameworkElement.RequestedTheme`（`ElementTheme`）——WinUI 的 `Application.RequestedTheme` 只有 Light/Dark 两档且必须在 `App` 构造函数里设，运行时改会抛 `COMException`，所以「跟随系统」只能用元素级主题实现。
- **语言**：设置页可选「跟随系统 / 简体中文 / English」，用内置的轻量字符串表（`Chorus.App/Services/Loc.cs`），没有引入额外资源文件，切换即时生效。
- **IPv6**：设置页「启用 IPv6」开关决定生成配置里的 `dns.strategy`——开为 `prefer_ipv6`（有 IPv6 走 IPv6，没有回落 IPv4），关为 `ipv4_only`（只解析 A 记录，避免拿到 AAAA 却连不通）。改完需要重启核心才生效。

### 策略组「自定义」面板

策略组页标题栏的「自定义」按钮打开组开关面板（Bettbox 代理页同名入口的复刻）：

- 关掉的组**不会写进生成的配置**，同时从所有 selector 的成员里移除；
- 第一个非 GLOBAL 组、以及 GLOBAL / MATCH 指向的组**锁定不可关**（关掉会让配置失去出口）；
- 开关拨动后立刻写进 `settings.json` 的 `DisabledGroups`，标题栏会提示「已禁用「× 组」，重启核心后生效」。

### 策略组显示设置（「设置」按钮）

策略组页标题栏的「设置」按钮打开展示设置面板（Bettbox 代理页 ProxiesSetting 的复刻），**只改展示、不动配置、立即生效**，五个维度加两个开关：

- **风格**：`标签`（每个组一个切换标签，默认）/ `列表`（所有组纵向堆叠，每组一个组头）。
- **排序**：`默认`（保持订阅顺序）/ `按延迟`（最快的排前面，未测速或测速失败的自然排到最后）/ `按名称`（中文按拼音、英文按字母）。
- **布局**：`紧凑` / `标准` / `宽松`——控制节点卡片的最小宽高与卡片间距。
- **尺寸**：`展开`（卡片显示组名第三行）/ `收起`（隐藏第三行）/ `最小`（更矮的卡片，列得更密）。
- **图标样式**：`标准` / `无` / `仅图标`（节点协议图标的不同呈现；**仅列表模式显示**）。选「仅图标」时节点名收进悬浮提示，鼠标悬停才看得到。
- **组头自动吸顶**（仅列表模式）：滚动时当前组的组头固定在顶部，方便在长列表里定位。
- **显示已关闭的组**（显示隐藏项）：在「自定义」里关掉的组也会出现在列表里，方便临时查看。

以上设置全部写进 `settings.json` 的 `Proxies*` 字段（如 `ProxiesViewType` / `ProxiesSortType` / `ProxiesLayout` / `ProxiesCardType` / `ProxiesIconStyle` / `ProxiesAutoStickyHeader` / `ProxiesShowHiddenItems`），下次启动自动还原；`SettingsStore.Load()` 会做归一化（非法值回落默认值）并落盘自愈。

### 自定义策略组

编辑 `settings.json` 的 `Profile.Groups`（名称不要用两个内置组的名字）：

```json
"Profile": {
  "Nodes": [],
  "Groups": [
    { "Name": "🇭🇰 香港",  "Type": "selector", "Members": ["*香港*", "*HK*"] },
    { "Name": "🇺🇸 美国",  "Type": "urltest",  "Members": ["*US*"] },
    { "Name": "出口",      "Type": "selector", "Members": ["🇭🇰 香港", "🇺🇸 美国", "♻️ 自动选择"] }
  ]
}
```

- `Type`：`selector`（手动选择）/ `urltest`（按延迟自动）
- `Members` 里写 **精确节点名**、**组名**（组里可以再选组）、`"*"` 或 **通配符**
- 组之间不要互相循环引用（sing-box 校验会拒绝）；不要引用「🚀 节点选择」

### 自动测速组手动钉节点

「♻️ 自动选择」这类 `urltest` 组平时由内核按延迟自动挑最快节点，但也可以手动钉住：

1. 点节点卡片 → 钉住该节点（信息条变成「手动选择 · 节点名」，出现「交还内核自动选择」按钮）；
2. **再点同一个节点** → 取消钉住，交还内核自动选择；点「交还内核自动选择」按钮同理。

钉住的选择写进 `settings.json` 的 `AutoGroupPicks`，重启应用后依然保持。实现细节：`urltest` 出站没有选择接口（Clash API 对 URLTest 组 `PUT` 会返回 `Must be a Selector`），所以 Chorus 生成配置时给它套了一层 selector 包装——外层沿用原组名，内层是 `◈ 自动·<组名>` 的 urltest。

### TUN 模式

TUN 需要管理员权限。请以管理员身份运行应用后启用。

## 已知限制

- 应用被强杀后系统代理可能残留到下次启动；启动时会自动检测「指向本应用端口」的残留并按快照恢复成你原来的设置（含公司代理 / PAC），启动时会在仪表盘提示一次。若期间手动改过代理，应用不会去覆盖它
- 订阅域名落在被封锁的 CDN 边缘 IP 段时，竞速也可能找不到可用 IP，提示里会给出实际尝试的地址与候选数量
- 远程规则集由核心在启动时下载，冷启动可能要几十秒，期间策略组页会显示「正在等待核心就绪…」。下载成功后规则集会缓存在 `%LOCALAPPDATA%\Chorus\data\cache.db`（bbolt 格式），之后启动直接复用缓存，即使断网也能起内核；规则页的「清缓存重新下载」可以强制刷新

## 路线图

- [ ] 核心自动下载/更新（GitHub Releases）；断网检测
- [x] 连接管理页（Clash API `/connections`）
- [x] 策略组 / 规则 / DNS 编辑器（设置页「高级」，文本行格式）
- [ ] MSIX 打包

## License

MIT
