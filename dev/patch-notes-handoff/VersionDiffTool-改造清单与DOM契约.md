# VersionDiffTool 新版补丁说明页面：改造清单与 DOM 契约

> **协作分工（方案 A）**
> - **前端模板（已定稿，由基米氖交付）**：同目录 `report-template.html`（含全套 CSS + JS + 响应式 + 筛选/目录/三段比例条逻辑）。
> - **后端代码改造（交由大肥鱼执行）**：改造 `VersionDiffTool\src\cs\WARNOPatchNotes.cs`（及编译构建），按本文档的 DOM 契约输出 HTML 片段并注入 `report-template.html`。
> - **终验**：大肥鱼跑出真实全量版本 HTML（正式模式 + `/embed`）后，交回基米氖做大数据量下的 UI/交互终验。

---

## 一、硬性约束（开工前必读）

1. **先备份再改（无 Git）**：`VersionDiffTool` 目录没有 git 仓库。开工前先备份：
   - `src\cs\WARNOPatchNotes.cs` → `src\cs\WARNOPatchNotes.cs.bak-<日期>`
   - `WARNO版本对比器.exe` → `WARNO版本对比器.exe.bak-<日期>`
2. **文件编码不变**：`src\cs\WARNOPatchNotes.cs` 必须保持 **UTF-8 无 BOM**（禁止存成 UTF-8-BOM 或 GBK）。
3. **C# 5 语法与 0 告警**：使用 .NET Framework 4.x `csc.exe /warn:4` 编译，必须 **0 错误 0 告警**；不使用 `?.`、`$""`、`nameof`、表达式体成员等 C# 6+ 语法。
4. **保持底层引擎与核心业务口径不动**：
   - 不改动 NDF 解析逻辑、`Re()` 正则缓存优化、`ParseCostMatrix`；
   - 不破坏 `unreleased-dlc.txt` / `devMode` 未发布 DLC 防泄密逻辑（正式模式下未发布师团、独占单位、DLC 选项、未分发国旗规则均不可泄漏）；
   - 不破坏 `ExportWeaponRowsTxt()` 导出的 `-weapons.txt` 格式（`zh|en|cls`）。
5. **严格遵守资源路径约定（兼容 `EmbedImages()` 和 `deploy-github.bat`）**：
   - 所有图片引用一律使用 **单引号** + `__RES__/` 前缀：
     - 背景图：`url('__RES__/assets/WARNOanime.jpg')`（模板内已写好）
     - 国旗 CSS：`url('__RES__/Country_Flags/xxx.png')`
     - 师徽内联样式：`style="background-image:url('__RES__/Division_Emblems/xxx.png')"`
   - 如此可确保现有 `EmbedImages()` 正则和 `deploy-github.bat` 第 73 行的路径剥离逻辑 **一行不改直接兼容**。
6. **保留原始 NDF 武器代码**：禁止把武器名替换成自定义友好别名，所有武器位统一直接输出原始 NDF 代码（如 `Canon_AP_105mm_L7_Centurion_5_2`），确保同口径多变体精确可辨。
7. **不要擅自修改 `report-template.html` 的 CSS/JS 逻辑**：如后端确实需要新增占位符，请先记录并在交接时同步。

---

## 二、模板接入方式与占位符清单

### 2.1 推荐接入方式（嵌入式资源，单文件零外部依赖）
把 `report-template.html` 放到 `VersionDiffTool\src\templates\report-template.html`，编译命令增加 `/resource:` 参数：

```bat
"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /warn:4 /target:winexe ^
  /resource:src\templates\report-template.html,WARNO.report-template.html ^
  /out:"_new-build.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll ^
  src\cs\WARNOPatchNotes.cs src\cs\WARNOVersionDiff.cs
```

在 `WARNOPatchNotes.cs` 中读取模板（C# 5 写法）：

```csharp
static string LoadReportTemplate() {
    var asm = typeof(PatchNotesCore).Assembly;
    using (var s = asm.GetManifestResourceStream("WARNO.report-template.html")) {
        if (s == null) throw new InvalidOperationException("Missing embedded resource: WARNO.report-template.html");
        using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
    }
}
```

### 2.2 全部 13 个模板占位符说明（另含资源前缀 `__RES__`）

| 占位符 | 填充内容 | 示例 |
|---|---|---|
| `__TITLE__` | 页面 `<title>`（已转义） | `WARNO 补丁说明 · v2026.10.23 → v2026.11.27` |
| `__VERSION_BADGE__` | 顶部版本号胶囊（从 `oldDir`/`newDir` 目录名提取，去掉 `_VIP` 等后缀） | `v2026.10.23 → v2026.11.27` |
| `__SUBTITLE__` | 标题副文（保留作者署名） | `Created by FliegerRgt63` |
| `__DIVS__` | `r.StatDivs` | `71` |
| `__DIVS_SUB__` | 师团卡副文案（若存在新增师团可展示数量） | `<span class="t-zh">含 6 个新增师团</span><span class="t-en">Incl. 6 new divisions</span>`（无新增可留空） |
| `__UNITS__` | `r.StatUnits` | `544` |
| `__CHANGES__` | `r.StatChanges` | `490` |
| `__FLAGCONTAINCSS__` | 保持原逻辑兼容（新版 `.div-flag` 已默认 `contain`，可留空或沿用原输出） | `""` |
| `__FLAGCSS__` | 动态国旗样式 `.flag-xxx{background-image:url('__RES__/Country_Flags/xxx.png');}` | 同原版 |
| `__DLCOPTIONS__` | DLC 多选框列表（见 §4.5） | `<label>...</label>` |
| `__DIVCARDS__` | 师级视角卡片列表（见 §4.1） | `<details class="div" ...>...</details>` |
| `__UNITCARDS__` | 单项视角国家分组列表（见 §4.2） | `<div class="country-section" ...>...</div>` |
| `__TLDRCARDS__` | 省流版三张卡片（无内容时输出 `.none` 提示，见 §4.3） | `<div class="tldr-card ...">...</div>` |

---

## 三、后端 C# 改动清单（按优先级排序）

### 改动 1：彻底移除「特别旗帜」逻辑
- 删除 `SPECIAL_FLAGS` 字典（`WARNOPatchNotes.cs` L1306–L1314）。
- `BuildHtml` 中不再生成 `flag-special` / `flag-generic` 双份节点，所有师团统一只输出一份 `.div-flag` 和 `.div-flag-big`。
- `LoadFlagData()` 扫描国旗目录时可忽略或从 `Country_Flags/` 移除那 3 张 `.jpg`（`country_usa_usmc.jpg`、`country_ussr_airborne.jpg`、`country_ussr_naval.jpg`）。

### 改动 2：扩展 `Chg` 数据结构，支持结构化胶囊渲染
当前 `Chg` 只有 `Zh` / `En` / `Cls`。建议新增轻量可选字段（不影响已有代码平滑迁移）：

```csharp
public class DeltaItem {
    public string KeyZh = "", KeyEn = "", OldVal = "", NewVal = "";
}
public class Chg {
    public string Zh = "", En = "", Cls = "";   // Cls: "good" | "bad" | "neutral" | ""
    public string WeaponId = "";                // 非空时渲染 <code class="wpn-code">
    public List<DeltaItem> Deltas = null;       // 非空时渲染 .delta-pill 胶囊；为空回退纯文本 Zh/En
}
```

- **单位属性对比**（价格、生命、速度、装甲、观测、架设/收起、飞行高度、回转半径等）：填入 `Deltas`（1 条或多条）。
- **武器参数对比**（`DiffUnits` L840–L920）：`WeaponId = kv.Key`，各项改动填入 `Deltas`（同时仍生成 `Zh`/`En` 供 `ExportWeaponRowsTxt()` 和 TLDR 复用，避免破坏 `-weapons.txt` 导出）。
- **编制规则改动**（`DiffDivRule`：卡数、基础数量、数量曲线）：填入 `Deltas`；`UnitHtml` 渲染时附带 `rule` 标记。

### 改动 3：抽出「增强 / 调整 / 削弱」判定规则表（支持后续按社区反馈迭代）
当前 `DiffUnits`（L761–L922）与 `ParamCls` 里把所有方向硬编码成了 `good` / `bad`。建议抽成统一枚举与字典，并允许可选读取程序同目录 `judge-rules.csv`（不存在时用内置默认值）：

```csharp
enum JudgeDir { HigherIsBetter, LowerIsBetter, Neutral }
```

**首批建议默认归为 `Neutral`（输出 `Cls = "neutral"`，界面显示 `≈ 调整`）的争议字段**：
- 固定翼 `AltGRU`（飞行高度）、直升机 `FlyAltGRU` / `NearGroundAltGRU`（低高各有利弊）
- `Dangerousness`（威胁度，受 AI 集火和威胁评估影响，玩家视角存在争议）
- `BombMode`（平飞/俯冲投弹）、`AaRadar` 增删（有争议可先标 `neutral`，后续按反馈定）
- `Caliber` / `Type` / `Traits` / `ArmeFam` / `DecayRef` / `XpPack` / `msdStress` 等枚举或切换类属性
- 同一武器或同一 TLDR 条目下 **既有 `good` 又有 `bad` 且无法单向归类（如 `goods == bads` 或增减混合）** 时，输出 `"neutral"`（而非空字符串），以便前端的 `≈ 调整` 筛选器和三段比例条能够准确统计。

### 改动 4：修复原版 3 处数据侧 Bug
1. **移出编制单位的空白 `.cat` 分组**（`GroupUnitsHtml` L1471–L1501）：
   - 当 `u.Factory` 为空且 `u.RemovedFromDiv` 时，归入专用分组键 `"__REMOVED__"`（排序置底），标题渲染 `<div class="cat cat-removed"><span class="t-zh">移出编制 · REMOVED</span><span class="t-en">REMOVED FROM ROSTER</span></div>`。
2. **省流版多武器拼接中英混杂 + 展开清单**（`JoinNames` L1758–L1766 & `TldrHtml` L2070–L2081）：
   - 保留 `JoinNames` 给 `ExportWeaponRowsTxt` 用；HTML 渲染不再拼接中文 `、` 和 `等N 个：` 塞进 `.t-en`。
   - 当 `m.Names.Count > 2` 时，主行只展示前 2 个 `<code class="wpn-code">`，后面接可点击按钮 `<button class="tldr-more-btn" type="button" data-more><span class="t-zh">共 N 项 ▾</span><span class="t-en">N weapons ▾</span></button>`，并在同一 `.tldr-item` 底部附完整代码清单 `<div class="tldr-more-list">code1 · code2 · ...</div>`。
3. **省流版单位条目重复段去重**（`TldrHtml` L1910–L1928 & L2045–L2064）：
   - `e.PartsZh` / `e.PartsEn` 添加前做去重（同条 `zh|en` 不重复追加），修复类似 `Mi-24P [AT1]` 同一改动出现两遍的问题。
   - 同步确认新发布 DLC（如 `tropicstorm`）已从 `unreleased-dlc.txt` 转正到 `DLC_DEFS`（未发布期间仍严格保留在 `unreleased-dlc.txt`）。

---

## 四、DOM 契约规范（C# 输出必须严格匹配）

前端 `report-template.html` 的筛选、搜索、目录跳转、计数和样式依赖以下 DOM 结构与属性。

### 4.1 师级视角卡片（`__DIVCARDS__`）

```html
<!--
  id: 唯一锚点，如 div-US_101st_Airmobile_multi（仅字母数字下划线连字符）
  data-coal: "NATO" | "PACT" | ""（用 TldrCoal(div) 计算）
  data-dlc: 该师团 DLC id（如 "nemesis1"，无则 ""）
  data-div-status: 可选，"added"（新增师团且无单位明细）| "removed"（师团移除）| ""
-->
<details class="div" id="div-US_101st_Airmobile_multi" open data-coal="NATO" data-dlc="nemesis1" data-div-status="">
  <span class="div-flag-big flag-country_usa_modern"></span>
  <summary>
    <span class="chev">▶</span>
    <span class="div-flag flag-country_usa_modern"></span>
    <span class="div-emblem" style="background-image:url('__RES__/Division_Emblems/US_101AB.png')"></span>
    <span class="div-title-block">
      <span class="dname">
        <span class="t-zh">美国第101空中突击师</span>
        <span class="t-en">101ST AIRBORNE DIVISION</span>
        <!-- 仅师团新增或移除时追加 head 标签：<span class="tag add/del">...</span> -->
      </span>
      <span class="div-sub-meta">
        <span class="dlc-pill">Nemesis #1</span> <!-- 无 DLC 可省略 -->
      </span>
    </span>
    <!-- 空容器即可，JS 会自动填入 ▲/≈/▼/单位数 -->
    <span class="div-counters"></span>
  </summary>

  <div class="body">
    <!-- 每个兵种分组必须包在 .cat-block 内，否则筛空无法自动隐藏 -->
    <div class="cat-block">
      <div class="cat"><span class="t-zh">步兵 · INF</span><span class="t-en">INFANTRY</span></div>

      <!-- 卡槽费用变动（有则放在该栏位单位之前）
           data-kind: 全降费/增槽 -> "good rule"；全涨费/删槽 -> "bad rule"；混合 -> "neutral rule" -->
      <div class="cost-banner" data-kind="good rule">
        <span class="cost-lbl">◆ <span class="t-zh">卡槽费用</span><span class="t-en">AP Cost</span></span>
        <span class="cost-vals">1/1/2/3 → 1/1/<span class="cost-down">1</span>/<span class="cost-down">2</span></span>
      </div>

      <!-- 单位卡片（见 §4.4） -->
      <div class="unit" data-country="US">...</div>
    </div>
  </div>
</details>
```

> 若为无明细的新增/移除师团，`.body` 内直接输出 `<div class="none">...</div>`，同时在 `<details class="div">` 上务必设置 `data-div-status="added"` 或 `"removed"`，前端会自动保留显示并参与筛选。

### 4.2 单项视角国家分组（`__UNITCARDS__`）

按 `COUNTRY_ORDER` 顺序将同一国家的单位包裹在 `.country-section` 中：

```html
<div class="country-section" id="ctry-US" data-coal="NATO" data-country="US">
  <div class="country-head">
    <span class="flag-mini flag-country_usa_modern"></span>
    <h2><span class="t-zh">美国</span><span class="t-en">USA</span></h2>
    <span class="cnt"></span> <!-- JS 自动填入 (N) -->
  </div>
  <div class="unit" data-country="US">...</div>
</div>
```

### 4.3 省流版三张卡片（`__TLDRCARDS__`）

有内容才渲染对应卡片；若三张全空则整体回退 `<div class="none">...</div>`。

```html
<!-- 1) 北约要点：id="tldr-nato" class="tldr-card nato" data-coal="NATO" -->
<!-- 2) 华约要点：id="tldr-pact" class="tldr-card pact" data-coal="PACT" -->
<!-- 3) 全局武器：id="tldr-weapons" class="tldr-card weapons" data-coal="all" -->
<div class="tldr-card weapons" id="tldr-weapons" data-coal="all">
  <div class="tldr-card-head">
    <h2><span class="t-zh">全局武器改动 · Weapons</span><span class="t-en">Global Weapon Changes</span></h2>
    <span class="result-meta" data-tldr-cnt></span> <!-- JS 自动填入 N 条 -->
  </div>
  <div class="tldr-list">
    <div class="chg chg-bad tldr-item" data-dlc="vanilla northag" data-kind="bad">
      <span class="chg-icon">▼</span>
      <span>
        <code class="wpn-code">Mortier_2B14_82mm_SMOKE_TOWED</code>
        <code class="wpn-code">Mortier_81mm_SMOKE</code>
        <button class="tldr-more-btn" type="button" data-more>
          <span class="t-zh">共 14 项 ▾</span><span class="t-en">14 weapons ▾</span>
        </button>
      </span>
      <span class="deltas">
        <span class="delta-pill">
          <span class="k"><span class="t-zh">齐射间隔</span><span class="t-en">Salvo int.</span></span>
          <span class="v"><span class="old">5s</span><span class="arr">→</span><span class="new">8s</span></span>
        </span>
      </span>
      <div class="tldr-more-list">Mortier_2B14_82mm_SMOKE_TOWED · ...</div>
    </div>
  </div>
</div>
```

### 4.4 单位卡片与改动条目（`.unit` / `.chg` / 新增单位）

**标准改动条目**：
- `class` 与 `data-kind`、`chg-icon` 对应关系：
  - 增强：`class="chg chg-good"`、`data-kind="good"`、图标 `▲`
  - 调整：`class="chg chg-neutral"`、`data-kind="neutral"`、图标 `≈`
  - 削弱：`class="chg chg-bad"`、`data-kind="bad"`、图标 `▼`
  - 编制/卡槽规则叠加：额外加 `chg-rule` 且 `data-kind` 含 `rule`（如 `"good rule"` / `"bad rule"` / `"neutral rule"`），增强/中性编制图标用 `◆`，削弱/移除编制用 `▼`。

```html
<div class="unit" data-country="US">
  <div class="uname">
    <span class="uname-main">
      MP PATROL
      <!-- 可选标签：<span class="tag add|del|tr">...</span> -->
    </span>
    <span class="country-tag"><span class="t-zh">美国</span><span class="t-en">USA</span></span>
  </div>
  <div class="unit-body">
    <div class="chg chg-good" data-kind="good">
      <span class="chg-icon">▲</span>
      <code class="wpn-code">MMG_M60_7_62mm</code> <!-- 武器改动才输出 -->
      <span class="deltas">
        <span class="delta-pill">
          <span class="k"><span class="t-zh">齐射间隔</span><span class="t-en">Salvo int.</span></span>
          <span class="v"><span class="old">2.8s</span><span class="arr">→</span><span class="new">2.3s</span></span>
        </span>
      </span>
    </div>
  </div>
</div>
```

**新增单位 / 新加入该师团（`UnitSummary` 紧凑档案卡）**：
```html
<div class="unit-body" data-kind="good rule">
  <div class="new-unit-grid">
    <div class="nu-kv"><span class="k"><span class="t-zh">价格</span><span class="t-en">Price</span></span><span class="v">55</span></div>
    <div class="nu-kv"><span class="k"><span class="t-zh">生命</span><span class="t-en">HP</span></span><span class="v">10</span></div>
    <!-- 速度 / 卡数 / 基础数量 / 数量曲线 同理 -->
  </div>
  <div class="nu-line"><span class="k"><span class="t-zh">武器：</span><span class="t-en">Weapons:</span></span><code class="wpn-code">FM_G3KA4</code> <code class="wpn-code">MMG_inf__MG3_7_62mm</code></div>
  <div class="nu-line"><span class="k"><span class="t-zh">专长 / 运输：</span><span class="t-en">Traits / Transports:</span></span><span class="t-zh">...</span><span class="t-en">...</span></div>
</div>
```

### 4.5 DLC 选项（`__DLCOPTIONS__`）
沿用 `DlcOptionsHtml(bool devMode)` 原有分组排序和 `unreleased-dlc.txt` 过滤逻辑，每项输出格式不变：
```html
<label><input type="checkbox" data-dlc="vanilla"><span class="t-zh">本体</span><span class="t-en">Vanilla</span></label>
```
（最新一期刚发布的 DLC 可选追加 `<span class="dlc-new">NEW</span>` 徽章。）

---

## 五、自检与交付验收清单

大肥鱼完成编码后，请按顺序跑完以下检查，再将生成的 HTML 发给基米氖做 UI/交互终验：

1. **零告警编译**：`csc.exe /warn:4` 产出临时 `_new-build.exe`，确认 **0 告警 0 错误**。
2. **正式模式冒烟**：跑一对真实版本（不含 `test-build-` 前缀），确认：
   - `patchnotes-error.log` 为空；
   - 未发布 DLC 师团/单位/DLC 选项**零泄漏**；
   - `-weapons.txt` 正常导出且格式与旧版一致；
   - HTML 内所有路径仍是 `__RES__/` 替换后的相对路径（无残留 `__PLACEHOLDER__`）。
3. **开发者模式 + `/embed` 单文件冒烟**：确认 `EmbedImages()` 把背景图、国旗、师徽全部成功转为 `data:image/...;base64,...`，零残余 `__RES__/`。
4. **`deploy-github.bat` 路径兼容检查**：用脚本步骤 1 抽查复制到 `github-site\` 后的 HTML，确认 `WARNOanime.jpg`、`Country_Flags/`、`Division_Emblems/` 路径全部有效。
5. **交回 UI 终验**：提供一份真实全量版本产出的 HTML（如 71 师 / 544 单位级别），由基米氖在浏览器核对长列表性能、目录联动、中英切换、三段比例条与窄屏表现。
