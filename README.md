# WARNerd

**跨越边境，直至前线** · *Over the Frontier, Into the Front*

> **全面、精准、纤毫毕现。**  
> **WARNerd（WARNO + Nerd）** 是专为 *WARNO* 指挥官打造的终极战术数据工作台。在冷战彻底燃成热战之前，将数百种装备的底层参数拆解到底，严谨推演每一套实战战斗群，并将每一次版本更迭中的明改与暗调彻底扒清。**看得更透，算得更细，在第一发炮弹呼啸而出之前便锁定全面胜利。**
>
> **Comprehensive, precise, breathtaking.**  
> **WARNerd (`WARNO + Nerd`)** is the ultimate tactical data workbench for *WARNO* commanders. Before the Cold War turns decisively hot, dissect every unit down to the last millimeter, engineer battle-ready battlegroups, and uncover every single stat shift across patches. **See deeper, calculate sharper, and lead your battlegroup to total victory before the first shot is fired.**

---

## 🧭 指挥台核心模块 / COMMAND THE NUMBERS

### 摸透你的军火库 · *KNOW YOUR ARSENAL* (`01 · Unit Compendium & Compare`)
每一毫米装甲等效、每一档射程的穿深衰减、每一级光学侦测视距，全部摊在你的战术桌上。支持中英双语瞬时检索、国家与栏位筛选、武器穿深曲线与可用师团反查；既能将**同版本双单位拉出来正面硬碰硬**，也能把**同一装备跨版本拉通比对**——谁封神、谁挨刀，不再全凭体感。

### 锻造你的战斗群 · *FORGE YOUR BATTLEGROUP* (`02 · Deck Builder & DeckCodec`)
即便远离游戏客户端，你的师团编制依然严丝合缝。严格按游戏真实师团槽位、AP 点数与老练度配额校验，完整支持运输载具选配与本地卡组库管理；支持 **WARNO 原生 Base64 卡组码双向无损导入/导出**，并可一键渲染 **2× 高清离线卡组海报**，发群讨论、战后复盘一步到位。

### 洞察演变的战局 · *TRACK AN EVOLVING WAR* (`03 · Patch Diff Studio & Snapshot Archive`)
大版本落地，无需在冗长补丁日志里大海捞针。直接抓取本地 `WARNO\Mods\ModData\base.zip` 或导入任意历史版本目录，一键建立并切换多版本快照库；任选两个快照即可生成**字段级改动报告**，应用内自由切换**师级 / 单项 / 省流 TL;DR** 三种视角，支持检索筛选与单文件离线 HTML 导出。

### 扩充你的野战手册 · *EXPAND THE FIELD MANUAL* (`04 · Field Manual · Planned`)
面向硬核数据党的进阶工具箱正在构建中：计划陆续接入**弹药百科**（由武器反查所有装备单位）、**交互式伤害/穿深计算器**与核心机制术语表，并与未来的纯静态 Web 版共享核心前端模块。

---

## ✨ 指挥部最新实装 / LATEST PREVIEW (`v0.1.0-preview.3`)

- **电影感双模式指挥主页 / Dual-Mode Command Home**：默认全屏 `BRIEFING`（简报模式）配轻量化半透明磨砂 `CN / EN` 语言切换；习惯高密度信息的指挥官可随时切至 `HARDCORE` 四卡视图，并支持自定义主页背景与遮罩强度。
- **双配色与圆角持久化 / Themes & Rounded UI**：内置**谷地黄 / 武陵青**两套专属主题配色与**直角 / 圆角**边框切换（GDI+ 抗锯齿闭合边框），所有视觉偏好重启后自动保持。
- **独立部署与自动抓包 / Standalone & Auto-Discovery**：
  - 社区完整预览包内置公开稳定快照与全量正式服兵牌，解压即用，**100% 离线零外网请求**；
  - 独立目录运行即可自动扫描多盘符 Steam 库定位 `WARNO\Mods`（同步记忆手选路径）；
  - 导入或抓取游戏版本数据时自动同步生成 `.deckdata.zip` 组卡数据包，删除快照同步清理，不留脏数据。
- **高 DPI 稳健适配 / High-DPI Ready**：独立高 DPI 窗口适配与内置设置中心，支持窗口尺寸/全屏实时试用及 **15 秒自动回滚保护**。

---

## 📦 战备部署指南 / FIELD DEPLOYMENT

### 标准列装步骤（推荐 / Recommended）
1. 前往本仓库右侧 [**Releases**](../../releases) 获取最新社区完整预览包（`WARNerd-Community-Preview-v0.1.0-preview.3-full.zip`）及对应校验清单 `SHA256SUMS-preview.3-full.txt`。
2. 核验文件完整性（可选但建议执行）：
   ```powershell
   Get-FileHash .\WARNerd-Community-Preview-v0.1.0-preview.3-full.zip -Algorithm SHA256
   ```
3. 解压至任意**独立英文/中文目录**（严禁覆盖游戏本体目录），双击运行 `WARNerd.exe` 即可进入简报台。

> **安全核验提示 / Windows SmartScreen**  
> 当前社区预览版未购置商业代码签名证书，Windows 首次启动可能弹出“Windows 已保护你的电脑 / 发布者未知”。请务必仅从本仓库官方 Releases 获取安装包，并在核对 `SHA256SUMS` 校验值无误后确认放行，**切勿全局关闭系统安全防护**。

> **运行环境要求 / System Requirements**  
> Windows 10 / 11 (x64)，系统需内置或已安装 **Microsoft Edge WebView2 Runtime**（Windows 11 默认自带）。

---

## 🗺️ 后续作战计划 / OPERATIONAL ROADMAP

- [x] **Phase I · Desktop Preview (`v0.1.0-preview.3`)**：独立目录开箱即用、Steam 多库自动发现与 `.deckdata.zip` 同步、双主题与圆角持久化、高 DPI 适配。
- [ ] **Phase II · WARNerd Web V1**：纯静态离线优先网页版（全量数据浏览 + 双端一致校验的组卡与卡组码 + 版本改动对比），支持浏览器零门槛访问与卡组链接直享。
- [ ] **Phase III · Field Manual (`04 战术工具箱`)**：弹药百科专项页、交互式伤害/穿深计算器与详情快捷跳转，桌面端与 Web 端同步列装。

---

## 🛠️ 源码构建 / BUILDING FROM SOURCE

本仓库仅托管项目源码与随仓第三方开源字体及基础构建依赖；受版权与体积限制，游戏快照（`cache/`）、正式服兵牌（`unit-icons/`）及主页背景图（`background/`）不包含在 Git 仓库中。

**构建环境**：Windows + .NET Framework 4.8 (`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`) + Windows PowerShell 5.1。

```powershell
# 构建高 DPI 正式版（输出至 dev/out/runs/...，需工作区干净）
powershell -ExecutionPolicy Bypass -File .\dev\tools\dpi\build.ps1 -Mode dpi

# 构建标准版
powershell -ExecutionPolicy Bypass -File .\dev\tools\dpi\build.ps1 -Mode standard
```

---

## 📬 情报回传与联络 / FEEDBACK & CONTACT

- **Bug 汇报与功能建议（优先）**：请直接提交 [**GitHub Issues**](../../issues)（建议附上版本号、复现步骤或截图）。
- **邮件联络 / 合作授权**：`xaihichandaisuki@gmail.com`
- **Discord**：`@fliegerrgt.63`
- **作者 / Author**：**FliegerRgt63**（GitHub / Discord `@fliegerrgt.63`）

---

## 📄 许可协议与免责声明 / LICENSE & DISCLAIMER

- **Copyright (c) 2026 FliegerRgt63. All Rights Reserved.**
- 本项目采用 **源码可见 · 保留版权许可（Source-Available，非 OSI 开源协议）**（详见 [LICENSE](LICENSE)）：
  - **允许**：个人非商业免费下载使用、源码学习与安全审计、本地自用编译与社区分享官方链接；
  - **禁止（未经 `FliegerRgt63` 书面许可）**：任何商业化使用、换皮二次分发，以及通过人工或 AI/Agent 将本项目代码、卡组编解码、解析逻辑或数据管线接入任何第三方机器人（包括但不限于 QQ / Discord / 微信 Bot）或第三方托管/API 服务。
  - 有诚意的社区开发者如需合作或书面授权，欢迎发邮件至 `xaihichandaisuki@gmail.com` 或通过 Discord (`@fliegerrgt.63`) 联系。
- **第三方组件**：随仓开源字体（SIL OFL 1.1）与 Microsoft Edge WebView2 SDK 均保留其原始上游许可，详见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
- **非官方声明**：*WARNO* 及其单位数据、图标与本地化内容版权归 **Eugen Systems** 所有。WARNerd 为非官方社区粉丝工具，与 Eugen Systems 无任何隶属、合作或背书关系。
