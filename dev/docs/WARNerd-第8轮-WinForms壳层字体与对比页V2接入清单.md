# WARNerd 第 8 轮接入与验收清单（WinForms 壳层离线字体 + 对比页 V2.1 + 第 7 轮 P2-1/P2-2）

> **日期**：2026-12-07  
> **前置基线**：第 7 轮 WebView2 离线字体已由白龙总验收通过（SHA-256 `77fce3f158bc4de8e8e33ebb9cd910fab64a45955396c6ccd5322811822f8bb1`）。  
> **分工**：前端与字库交付（Gemini / 基米氖 — 已完成） → C# 端接入、P2-2 修复与构建（DeepSeek / 大肥鱼 — 待施工） → 总验收与签收（Codex Astra / 白龙 — 休假归来验收）。  
> **范围边界**：本轮**不含**组卡界面重构（已规划至第 9 轮，避免本轮验收面膨胀）。

---

## 一、前端已完成交付（基米氖）

### 1. WinForms 离线 TrueType 字库：`assets/fonts/ttf/`（外置目录，**严禁嵌入 EXE**）
共 7 个官方静态 TrueType (`.ttf`，`sfnt 0x00010000`) 文件，总计 **16.6 MB**，已在本机 .NET Framework 4.x 上通过 `PrivateFontCollection` + Win32 `AddFontResourceEx` 实测验证 Regular / Bold 合并无误：

| 文件名 | 大小 | GDI / GDI+ 家族名 (`FontFamily.Name`) | 用途 |
|---|---:|---|---|
| `IBMPlexSansSC-Regular.ttf` | 8.06 MB | `IBM Plex Sans SC` | 全站中文 & 中英混排 UI 正文、顶栏副标/按钮、左列表、状态栏、输入框 |
| `IBMPlexSansSC-Bold.ttf` | 8.04 MB | `IBM Plex Sans SC` | 顶栏中文面包屑、中文标题、卡片标题、高亮选中行 |
| `IBMPlexMono-Regular.ttf` | 169 KB | `IBM Plex Mono` | 顶栏版本芯片、快照路径、等宽数值 |
| `IBMPlexMono-Bold.ttf` | 171 KB | `IBM Plex Mono` | 强调数字、费用 CP、列表编号 |
| `SpaceGrotesk-Regular.ttf` | 68 KB | `Space Grotesk` | 纯英文展示副标题 |
| `SpaceGrotesk-Bold.ttf` | 68 KB | `Space Grotesk` | 顶栏 `WARNerd` 品牌、主页 `WARNERD` 大标、纯英文标题、GDI `WARNO` 水印 |
| `ShareTechMono-Regular.ttf` | 42 KB | `Share Tech Mono` | 战术印章（`CLASSIFIED`、`FORM WN-09`、主页编号/微标） |

### 2. 正式对比页升级：`compare-handoff/unit-compare-view.html`（待 `build.bat` 重新嵌入）
100% 保持现有 C# ↔ JS 桥接契约（`window.__warnerdCompare` 与 `postToHost` 零破坏性改动），合入以下全部前端升级：
1. **解决白龙第 7 轮 P2-1（双穿深曲线 SVG 右端标注重叠）**：
   - `renderDualApOverlay` 改为 `viewBox="0 0 780 216"`、`padR = 104`，将所有末端穿深（`AP`）和正面装甲参考线（`FAV`）统一引出至右侧独立 Callout 标注槽，彻底脱离曲线本体；
   - 新增 1D 纵向防碰撞避让求解器 `resolveCalloutY`（最小间距 `16`，上下边界夹紧回弹）+ 细折引导线 + 短射程延展虚线 + 实框（AP）/ 虚框（FAV）暗底标牌；
   - 新增 `fitDuelApCallouts()`，在渲染后、`document.fonts.ready` 后以及窗口 `resize` 后按真实 `text.getBBox()` 自适应标牌宽与字号，确保离线字体与系统回退字体下均无重叠、无横向溢出；
   - 悬停读数 `bindDuelApHover` 同步对齐 `W = 780` 坐标系。
2. **玩家反馈 V2.1 — 自动版本新旧识别（不再写死左旧右新）**：
   - `getVersionRoles()` 优先读取可选的 `setInit({ versionTimes })` 真实快照时间戳，其次自动解析 `YYYYMMDD` + 次版本 + 后缀（`stable < beta < VIP`），最后按宿主版本列表升序索引兜底；
   - `verA < verB` 标 `旧版 A / 新版 B`；`verA > verB` 自动翻转为 `新版 A / 旧版 B`；`verA === verB` 标 `同版 A / 同版 B`（同版本双单位保持 `单位 A / 单位 B`）；
   - 跨版本数值差值、布尔项（ERA/APS/雷达）及武器 `NEW / REM` 标记均自动按「新版 − 旧版」方向计算，反选或互换绝不算反。
3. **玩家反馈 V2.1 — 全页新旧标记贯通**：
   - 顶部横幅、滚动吸顶条、武器两栏表头、弹道曲线图例与右侧标注槽、以及全部属性对照行统一同步显示动态 `旧版 A / 新版 B`（或简写 `旧A / 新B`）徽章。
4. **玩家反馈 V2.1 — 保留 6 大板块 + 两竖列上下双条布局（窄屏自动缩单竖列）**：
   - **模块 1（武器配对与弹道）** 保持顶部整宽，下方 20 项武器参数按语义拆成「左竖列 · 伤害与射程」和「右竖列 · 精度、射速与后勤」两竖列自上而下顺读（不再 Z 字横跳）；
   - **模块 2–6** 在宽屏（`> 980px`）排为左右两竖列卡片（左列：视野与射程环 + 装甲与防护；右列：基础与后勤 + 机动与航空 + 侦测与观瞄；仅单侧有显示模块时自动全宽），每卡内部采用**同左起点蓝上橙下双条**直观对照；窄屏（`≤ 980px`）自动折叠为一竖列。

---

## 二、大肥鱼（C# 端 & 构建链路）待办清单

### P0：WinForms 壳层离线 `.ttf` 双通道注册与全站字体统一
> **关键底层防踩坑（已在 .NET 4.x 实测确认）**：
> - WinForms 里全站同时使用 **Win32 GDI**（`TextRenderer.DrawText`、`Button`、`Label`、`TextBox`）和 **GDI+**（`Graphics.DrawString`、`GraphicsPath.AddString`）。
> - 只调 `AddFontResourceEx` 后用 `new Font("IBM Plex Sans SC", ...)` 会静默回退为 `Microsoft Sans Serif`；只调 `PrivateFontCollection` 而不调 `AddFontResourceEx` 则 `TextRenderer` 无效。
> - **唯一正确做法（双通道）**：
>   1. 扫描 `Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "assets", "fonts", "ttf")` 下所有 `*.ttf`；
>   2. 对每个文件**同时**执行：
>      - `AddFontResourceEx(filePath, 0x10 /* FR_PRIVATE */, IntPtr.Zero)`（仅本进程可见，无需管理员权限，不污染注册表）；
>      - `pfc.AddFontFile(filePath)`（持有静态 `PrivateFontCollection`，**生命周期与进程一致，切勿提前 Dispose**）；
>   3. 创建 `Font` 时，先从 `pfc.Families` 按精确名称匹配 `FontFamily` 实例再 `new Font(family, size, style)`；目录或字体不存在时静默回退原系统字体；
>   4. 在 `AppDomain.CurrentDomain.ProcessExit` 调用 `RemoveFontResourceEx(path, 0x10, IntPtr.Zero)` 规范清理。

#### 涉及的 4 处字体入口（保持对 `UnitInspekteurDerWARNOboo` 100% 向后兼容）
1. **`..\UnitInspekteurDerWARNOboo\endfield-theme.cs`**：
   - 内置上述私有字库加载器与 `Endfield.MakeFont(string preferred, float size, FontStyle style, string fallback)`（无 `assets/fonts/ttf/` 目录时静默回退，旧工程零影响）；
   - `FBase / FBold / FSmall / FTiny / FTitle / FTitleBig / FGroup / FName / FBig / FL1 / FL1B / FL1T / FTinyL` → 优先 `IBM Plex Sans SC`（回退 `Microsoft YaHei UI`）；
   - `FMono / FMonoS` → 优先 `IBM Plex Mono`（回退 `Consolas`）；
   - 新增 `Endfield.FBrand`（`Space Grotesk`, `13.5f` 或 `14f`, `FontStyle.Bold`，回退 `Microsoft YaHei UI`）；
   - GDI 水印 `"WARNO"`（L100）→ 优先 `Space Grotesk` Bold（回退 `"Arial Black"`）。
2. **`src/Program.cs`（全局顶栏 & 状态栏）**：
   - `lblBrand.Font = Endfield.FBrand;`（`WARNerd` 品牌名改用 `Space Grotesk` Bold）；
   - `chipVersion.Font = Endfield.FMonoS;`（或 `FMono` 8.5f，让 `VERSION: 20261023_1 · 15 SNAPSHOTS` 呈现等宽数字）；
   - 其余顶栏与状态栏控件自动继承升级后的 `Endfield.FSmall / FBase`（`IBM Plex Sans SC`）。
3. **`src/HomePage.cs`（`HomeUiFonts`）**：
   - `HomeUiFonts.Make(...)` 改为委托 `Endfield.MakeFont(...)`：
   - 原 `"Bahnschrift"` 系列（`HardBig / HardTitle / HardCard / BriefRow / BriefSeries / BriefBrand / BriefLink`）→ `"Space Grotesk"`（回退 `"Bahnschrift"`）；
   - `BriefMeta / BriefLabel` → `"IBM Plex Mono"` / `"Share Tech Mono"`；
   - 原 `"Microsoft YaHei UI"` 系列（`HardBigCjk / HardCardCjk / HardSmall / BriefRowCjk / BriefDesc / BriefMotto / BriefActive / BriefLinkCjk`）→ `"IBM Plex Sans SC"`。
4. **`src/VersionPage.cs` & `src/StartupSplash.cs`**：
   - `VersionPage.cs`：`StampFont`（`CLASSIFIED`）→ `Share Tech Mono`；`TitleFont / SubFont` → `IBM Plex Sans SC` Bold / Regular；
   - `StartupSplash.cs`：`"UNIT INTELLIGENCE DATABASE"` → `IBM Plex Mono`；下方中文提示 → `IBM Plex Sans SC`。

#### 度量与防裁切重点检查
`IBM Plex Sans SC` 在 GDI 下字框行高比 `Microsoft YaHei UI` 略高 **1–2 px**，请务必实拍检查并按需微调高度/边距：
- 顶栏 `WARNerd` + `Over the Frontier, Into the Front` / `跨越边境 直至前线` + `VERSION` 芯片 + `CN/EN` 按钮不贴边、不截断；
- 左侧单位列表（`UnitPage`）行内名称/国家·栏位/价格 CP 不上下裁切；
- 底部状态栏（24px）、主页 `WARNERD` 54pt 大标与 4 卡片、版本管理页不重叠不裁切。

### P1：修复白龙第 7 轮 P2-2（`/fontaudit` 严格校验与非零退出码）
严格对照 [GPT-Feedback.md#font-review-7](./GPT-Feedback.md#font-review-7)：
- 详情页与对比页共用一套探针；对每组 `(font, weight, sampleText)` 等待 `document.fonts.load(font, text)` 完成，**同时要求**：
  1. 返回的 `FontFace[]` 集合非空（`length > 0`）；
  2. 其中每个对象的 `status === 'loaded'`；
  3. 相同参数的 `document.fonts.check(font, text) === true`。
- 每轮清空旧结果、设置超时、输出页面/字体/匹配数/失败原因；**任一项失败、异常、超时或页面未就绪时 `/fontaudit` 必须返回非零退出码**。
- 实测三趟并留日志与退出码：① 正常包两页 5/5（退出码 0）；② 仅缺 `assets/fonts/` 的隔离副本报告缺失并返回非零（同时页面正常回退系统字体）；③ 恢复字库后两页恢复 5/5（退出码 0）。

### P2（可选加分）：`setInit` 透传 `versionTimes`
- 在 `UnitCompareForm.cs` / `UnitCompareWebPanel.cs` 下发 `setInit` 时，若方便可顺手附带 `versionTimes` 字典（`{ [snapshotName]: File.GetLastWriteTimeUtc(path) unixSec }`），前端已就绪自动消费；即使暂不传，前端内置的 `YYYYMMDD` + 列表序兜底也能正常工作。

### P3：构建守卫、重编与复验交付
1. **`build.bat` 守卫**：增加对 `assets\fonts\ttf\IBMPlexSansSC-Regular.ttf` 与 `assets\fonts\ttf\SpaceGrotesk-Bold.ttf` 的存在性检查；**严禁将 `assets/fonts/ttf/` 加入 `/resource:`**（保持 `WARNerd.exe` 维持 ~13.8 MB）。
2. 重编 `WARNerd.exe`，运行 `check.bat` 确认 **10/10 `CHECK OK`**。
3. 补齐实拍与回执（写入 `DS-to-Gemini.md` 和 `DS-Complete.md`）：
   - **WinForms 壳层**：加载日志确认 4 套 `.ttf` 家族加载成功且无 `Microsoft Sans Serif` 回退；顶栏/主页/左列表/版本管理实拍；移走 `assets/fonts/ttf/` 降级启动测试；
   - **对比页 P2-1 复验**：原场景（`1280×800` & `1120×720`，`20261023_1` 同版本 `T-80BV` vs `LEOPARD 2A4(C)`，武陵青/谷地黄，中/英，以及缺字库系统回退字体下），确认右端标注重叠彻底消除且无横向溢出；
   - **对比页 V2.1 复验**：跨版本 `BM-21` 正向与反选/互换（确认 `旧版 A / 新版 B` 自动翻转 + 武器区同步徽章 + 6 大板块两竖列上下双条在 `1280×800` 与窄窗下正常）。

---

## 三、白龙（Codex Astra）第 8 轮总验收表

| 编号 | 验收项 | 通过标准 |
|---|---|---|
| R8-1 | WinForms `.ttf` 双通道真命中 | 4 套私有 `.ttf` 家族在 GDI + GDI+ 均真实命中，无 `Microsoft Sans Serif` 回退；顶栏/左列表/主页/版本管理中英文统一无裁切 |
| R8-2 | P2-1 对比页 SVG 标注彻底防重叠 | `1280×800` & `1120×720`、中/英、黄/青、离线字体与系统回退字体下，`T-80BV vs LEOPARD 2A4(C)` 曲线与右侧标签 0 重叠、0 横向溢出 |
| R8-3 | P2-2 `/fontaudit` 严格校验 | 正常包两页 5/5 退出码 0；缺 `assets/fonts/` 隔离副本准确报缺并返回非零退出码；恢复后 5/5 |
| R8-4 | 对比页 V2.1 玩家反馈三项 | 跨版本自动按时间/版本序标记新旧（含反选/互换翻转与差值方向正确）；武器栏/吸顶条同步新旧徽章；6 大板块保留两竖列上下双条、窄屏自动单列 |
| R8-5 | 零 EXE 膨胀 & 跨工程兼容 | `WARNerd.exe` 仍维持 ~13.8 MB（`.ttf`/`.woff2` 全外置）；`endfield-theme.cs` 保持旧工程兼容 |
| R8-6 | 缺失降级 & 十步回归 | 移走 `assets/fonts/` 与 `assets/fonts/ttf/` 均优雅降级不崩溃；`check.bat` 10/10 `CHECK OK` |
