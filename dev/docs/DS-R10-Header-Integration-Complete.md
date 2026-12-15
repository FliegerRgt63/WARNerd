# WARNerd R10 · 版本改动页头与导航正式集成结项报告

> 执行：DeepSeek（大肥鱼）  
> 依据：`dev/docs/Gemini-to-DS-R10-PatchNotes-Integration.md`  
> 状态：**Stage 2 / R10 集成完成，待 Gemini 复审。**  
> 红线确认：只修改了白名单内的 `dev/patch-notes-handoff/studio.html` 与 `dev/src/SectionPages.cs`（仅 `PatchPage` 类）；未触碰任何已验收数据层、WinForms/WebView2 其他页面或根目录 EXE。

---

## 1. 交付物与哈希

| 交付物 | 路径 / 哈希 |
|---|---|
| 修改前备份 | `dev/out/r10-header-candidate/backups/studio.html.orig`、`SectionPages.cs.orig` |
| unified diff | `dev/out/r10-header-candidate/phase1-changes.diff`（2,475 行，SHA-256 `baa320879b707787fd284e07819b9e908fe822f968d5ee45bbb8e7018b11b1fd`） |
| 候选 EXE | `dev/out/r10-header-candidate/WARNerd.exe`（14,327,808 B，SHA-256 `ae7d01f33031a3b062133d98f7e4bbacf6e6068443236f6b6b78bb37c946c7e3`） |
| 编译日志 | `dev/out/r10-header-candidate/build.log`（`exit=0`，无 error / warning 输出） |
| 10 项回归日志 | `dev/out/r10-header-candidate/check.log`（`CHECK OK`） |
| 核心审计日志 | `dev/out/r10-header-candidate/patchcoreaudit.log`（`failed=0`） |
| 截图目录 | `dev/out/r10-header-candidate/shots/` |

**根目录正式 EXE 未被覆盖**：

```text
973C886FA9338CECC040881DCFD16F97D1624D6DDDF7D525E2B0E4E68AD30357  WARNerd.exe
```

**Phase 2 候选 EXE 未被覆盖**：

```text
BCA22124046CCE57910D7E19B67A50A04992E356448148028C0E9B1D8D3F1EE2  dev/out/phase2-20261209-164746/candidate/WARNerd.exe
```

---

## 2. 修改文件清单

### 2.1 `dev/src/SectionPages.cs`（仅 `PatchPage` 类）

- 移除 `PatchPage` 顶部原生 `cmbOld / cmbNew / 生成改动 / 导出 HTML / LoadingBar` 及 `Draw()` 旧标题/副文案；WebView2 直接铺满页面客户区（`Dock = Fill` + `BringToFront`）。
- 页面进入时即初始化并常驻 WebView2；初始 `?shell=1` 页面显示新版指挥栏与未选空态，不再等生成后冷启动。
- 新增宿主↔前端消息：
  - `versions`：快照列表 `[{id,date,tag}]` + 推荐 `oldVer/newVer` + 当前 `theme/lang`。
  - `loading`：`{reqId,oldVer,newVer,stageZh,stageEn}`。
  - `report`：v2.2 doc + 实测 `elapsedMs` + `cacheHit`。
  - `error`：保留旧报告，只解除加载态。
  - 前端 `generate` / `exportHtml`；旧 `openUnitDetail` 兼容。
- 生成任务带 `revision` 丢弃过期回调；生成中改选/重新生成会排队，旧回调不覆盖新报告。
- `exportHtml` 使用当前已加载的 `reportOld/reportNew`，不使用草稿选框值；复用 `SaveFileDialog` 与 `ExportDocument`。
- 保留缓存、`/patchdev`、主题/语言同步、单位详情跳转。
- 新增 `/patch ... <scenario>` 截图辅助（`ready / stale / loading / same / nav`），仅测试命令使用；截图时把候选窗口置于最前以保证 WebView2 不被 Windows 结束进程。

### 2.2 `dev/patch-notes-handoff/studio.html`

- 移除旧双顶栏、主题/语言按钮、`对比样本 ☑完整记录`、重复 `导出 ▾`。
- 接入已签收样品的指挥栏：
  - 左 `旧档案 / OLD ARCHIVE` 自定义暗色选择器（版本号 + 日期 + RELEASE/VIP/CURRENT 标签）。
  - 中 `⇄` 交换按钮，`aria-label` + `title`，保留原生按钮 Enter/Space 行为。
  - 右 `新档案 / NEW ARCHIVE`（主题色左轨）+ `生成改动 / 重新生成 / 刷新对比` + 统一 `导出 ▾`。
- 新增报告上下文条、未选/同版本/加载态画布、底边 3px 进度轨。
- **三处当前报告锁定**：
  - 顶条 `当前报告：A → B`；
  - 导出菜单 header `当前报告：A → B` + 琥珀提示；
  - HTML / JSON / TXT 三项文件名全部使用 `A-to-B`。
  - 只有新报告成功 `acceptDocument` 后，三处才原子更新为 `C → D`。
- **加载态**：两版本号保持可读，按钮旋转忙碌态，只显示一处真实阶段提示；删除所有 `0.2s` 演示文案；完成后显示宿主 `elapsedMs`（`实测耗时 xx.xs` / `缓存命中 · 总耗时 xx.xs`）。
- **Toast**：`startGeneration()` 与 `appearance` 语言切换时调用 `clearToast()`，加载态截图不再残留 `Report updated`。
- **左侧导航**：按 `阵营 NATO/PACT → 国家（国旗+双语国名+计数）→ 师团胶囊` 分组；点击已展开师团直接 `setDivisionOpen(id,false)` 收起，未展开则 `setDivisionOpen(id,true)` 并滚动；不调全局 `render()`。导航验证结果：

```json
{"opened":1,"closed":0,"renderTokenSame":true}
```

- 保留 `UnitVirtualScroller`、`mountMoreDivisionUnits`、三视角筛选、导出数据构建逻辑，未重写。
- 摘要口径 `紧凑 / 完整` 移到筛选行右侧；旧 `fullRecords` 逻辑由 `state.scope` 取代。
- 兼容谷地黄/武陵青、CN/EN、1280/1120；离线检查：0 条 `file:///`，仅 `warnerd-assets.local` 虚拟字库地址，JS `node --check` PASS。

---

## 3. 编译与回归

### 3.1 编译

- 候选构建脚本：`dev/out/r10-build.bat`（由 `dev/build.bat` 派生，只改 `-out` 为 `dev/out/r10-header-candidate/WARNerd.exe`）。
- `csc.exe /warn:4 /codepage:65001`，`build.log` 仅 `exit=0`，**0 error / 0 warning**。
- `studio.html` UTF-8 无 BOM；`SectionPages.cs` 保留原文件 BOM（仅内容修改）。
- 未运行 `dev/build.bat` 正式输出，未覆盖根 EXE 与 Phase 2 候选。

### 3.2 既有 10 项回归

在隔离运行目录（junction root `cache/assets/data/background`）上运行等价 `check.bat`：

```text
[1/10] source binding
[2/10] version switch
[3/10] deck codec
[4/10] deck import
[5/10] deck store
[6/10] core compare
[7/10] unit list audit
[8/10] compare audit
[9/10] deck audit
[10/10] snapshot delete audit
CHECK OK
```

日志：`dev/out/r10-header-candidate/check.log`。

### 3.3 核心审计

`dev/tools/run-patchcoreaudit.bat`：`compile exit=0 run exit=0`、`RESULT PASS failed=0`。  
数据层文件（`WARNOPatchNotes.cs`、`PatchDiff*.cs`、`PatchNotesTldr.cs`、`SnapshotService.cs`、`PatchReport.cs`）未修改；此审计为候选基线复核。

---

## 4. 截图证据

路径：`dev/out/r10-header-candidate/shots/`

| 文件 | 客户区 / 图像 | 内容 |
|---|---|---|
| `r10-1280-ready-zh.png` | 1280 / 1296×759 | 谷地黄中文，生成完成 + 阵营/国家/师侧栏 |
| `r10-1280-stale-export-zh.png` | 1280 / 1296×759 | 已改选 `1023→1127` 未生成，旧报告 `1127→base` 可读，导出菜单锁定旧报告 |
| `r10-1120-stale-export-en.png` | 1120 / 1136×759 | 武陵青英文，1120 宽，导出菜单锁定旧报告 |
| `r10-1120-loading-zh.png` | 1120 / 1136×759 | 加载态：两版本号清晰、单一阶段提示、无旧 Toast |
| `r10-1280-same-zh.png` | 1280 / 1296×759 | 同版本告警态 |
| `r10-nav.png` | 1280 / 1296×759 | 侧栏导航展开/收起测试辅助截图 |

说明：图像含 Windows 窗口边框，故比客户区宽 16px；WebView2 内容宽度分别为 1280 / 1120。

---

## 5. 实机验证结论

已验证：

- 未选空态 → 默认推荐 `20261127_1 → base` → 生成完成（截图 ready）。
- 生成后改选 `20261023_1 → 20261127_1`，旧报告仍可阅读；顶条、导出菜单、3 个文件名均锁定 `1127→base`（截图 stale 1280/1120）。
- 加载态保留旧报告、无旧 Toast、无 0.2s 假文案（截图 loading）。
- 同版本两侧选择显示同版本告警（截图 same）。
- 左侧 NATO/PACT → 国家 → 师团分组渲染；点击展开/再点收起，`openDivCount` 1→0，`renderToken` 不变（`r10-nav-test.txt`）。
- 主题/语言：1280 谷地黄中文、1120 武陵青英文均通过候选宿主同步。

未完全自动化 / 需人工复核：

- 原生 `SaveFileDialog` 的物理点击与真实导出文件落盘（代码路径复用旧 `ExportDocument` + `reportOld/reportNew`）。
- 物理键盘 `Enter/Space` 触发 `⇄`（HTML 原生 `button`，已设 `aria-label`/`title`；未在真实键盘事件下抓图）。
- 单位详情跳转的物理鼠标链路（消息处理保留，未在本次截图脚本中触发）。
- 本机 Windows 会话中 DSH 浮层/离屏 `/patch` 会使 WebView2 浏览器进程被系统结束；截图脚本通过 `PrepareShotWindow` 将候选窗口置前并 `TopMost` 解决。真实用户前台窗口路径未在无浮层桌面单独复测，作为交付风险如实列出。

---

## 6. 遗留项与 Codex 集成要点

1. **候选 EXE 不是签收 EXE**：仅用于 R10 验证，Codex 正式集成后仍需重新编译并走签收流程。
2. **`/patch` 截图辅助代码** 留在 `PatchPage` 内，仅在带 scenario 参数时启用；如 Codex 不希望生产代码含测试入口，可在正式集成时移入独立 harness。
3. **数据层仍为 Phase 1/2 签收版本**：截图里的 `724` 全局单位 / `216` 变更条数来自当前 Phase 2 `StudioDocument` 数据，本 R10 未改数据层，不能按 Stage 1 的旧 DS2 统计去对照。
4. **导出 HTML** 仍用当前已加载 `html` 和 `reportOld/reportNew`；改选未重算时不会导出草稿 `C→D`。
5. **侧栏**：分组顺序由 `COUNTRY_ORDER` + 国家标签驱动；如未来新增国家，需同时补 `COUNTRY_LABEL`/`COUNTRY_ORDER`。
6. **`render()` 边界**：侧栏展开/收起只操作局部 DOM，不调 `render()`；验证 `renderTokenSame=true`。

---

## 7. 复现命令

```bat
rem 候选编译（不覆盖根 EXE）
dev\out\r10-build.bat

rem 10 项回归（隔离运行目录）
check-phase1.bat

rem 核心审计
dev\tools\run-patchcoreaudit.bat

rem 截图（示例；需在含 cache/assets/data 的运行目录）
WARNerd.exe /patch shots\r10-1280-ready-zh.png ready 1280 yellow zh
WARNerd.exe /patch shots\r10-1280-stale-export-zh.png stale 1280 yellow zh
WARNerd.exe /patch shots\r10-1120-stale-export-en.png stale 1120 cyan en
WARNerd.exe /patch shots\r10-1120-loading-zh.png loading 1120 yellow zh
WARNerd.exe /patch shots\r10-1280-same-zh.png same 1280 yellow zh
WARNerd.exe /patch shots\r10-nav.png nav 1280 yellow zh
```


---

## 8. R10 复审快修（2026-12-10）

已按《R10 页头与导航集成一轮复审与返修清单》完成 4 项快修：

### 8.1 P0 `type == "generate"`

- `WebMessageReceived` 已补回 `type == "generate"` 分支：读取 `oldVer/newVer` 后调用 `StartGeneration`。
- `CompleteGeneration` 空结果/过期 revision/异常路径、`StartGeneration` 空值/同版本/快照失效路径、`PostReport` 失败路径均显式 `UseWaitCursor = false`。
- **真实前端点击闭环**：`#btnGenerate.click()` → `WebMessageReceived` → `StartGeneration` → `PostReport` → `acceptDocument`，结果写入 `dev/out/r10-header-candidate/r10-gen-click-test.txt`：

```json
{"oldVer":"20261023_1","newVer":"20261127_1","loadedOld":"20261023_1","loadedNew":"20261127_1","phase":"ready","lang":"zh","theme":"valley","stale":false,"scope":"compact"}
```

### 8.2 P1 英文筛选栏

- `#coalGroup`：`NATO` / `PACT`。
- `#polGroup`：`↑ Buff` / `≈ Adj` / `↓ Nerf` / `+ Added` / `- Removed`。
- 重拍 `r10-1120-stale-export-en.png`，筛选栏已无中文残留。

### 8.3 P1 禁用态按钮

- 新增 `.btn-generate:disabled:not(.is-loading)`：`opacity .42`、`grayscale(.55)`、暗底、`cursor: not-allowed`。
- 重拍 `r10-1280-same-zh.png`，同版本下「生成改动」已明显降灰。

### 8.4 P2 文件名 & 离线只读

- `ExportLoaded()` 文件名改为 `patch-notes-<old>-to-<new>.html`。
- `exportDocument != null` 时：
  - 预填 `state.versions`（避免「选择归档…」落空）；
  - 禁用旧/新选择器、交换、生成/刷新、独立 HTML 导出项；保留 Diff JSON 与 TL;DR 复制；
  - 报告上下文条显示「离线报告 · 只读」。
- 删除 `renderHeaderState()` 中重复的 `rcDemoNote` 赋值。

### 8.5 快修后验证

- `csc /warn:4 /codepage:65001`：0 error / 0 warning；候选 EXE 14,327,808 B，SHA-256 `ae7d01f33031a3b062133d98f7e4bbacf6e6068443236f6b6b78bb37c946c7e3`。
- 10 项回归：`CHECK OK`；核心审计：`failed=0`。
- diff：`dev/out/r10-header-candidate/phase1-changes.diff`（2,475 行，SHA-256 `baa320879b707787fd284e07819b9e908fe822f968d5ee45bbb8e7018b11b1fd`）。
- 根 EXE `973C886F…30357`、Phase 2 `BCA22124…1EE2` 均未变。
- 快修截图保留在 `dev/out/r10-header-candidate/shots/`；`r10-gen-click-test.txt` 为真实点击记录。
