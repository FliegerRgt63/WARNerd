# WARNerd 离线字体系统接入与验收清单（AGY / Endfield Dark + IBM Plex Sans SC）

> **日期**：2026-12-07  
> **分工**：前端交付与契约（Gemini / 基米氖） → C# 端联调与构建（DeepSeek / 大肥鱼） → 总验收与签收（Codex Astra / 白龙）  
> **目标范围**：`unit-detail-view.html`（单位详情页）与 `unit-compare-view.html`（单位对比页）统一接入离线字体系统，后续新增 WebView2 页面可直接共用同一份 `assets/fonts/warnerd-fonts.css`。

---

## 一、前端已完成交付（基米氖）

### 1. 离线字体资产目录：`assets/fonts/`（外部目录，**不嵌入 EXE**）
- 入口样式表：`assets/fonts/warnerd-fonts.css`（全部为相对路径 `url('./...')`，零外部 CDN，已启用 `font-display: swap`）
- **4 套西文字体**（13 个 `.woff2`，共 **171.7 KB**，含 `latin` + `latin-ext` 精确 `unicode-range`，覆盖 WARNO 欧陆重音单位名如 `Ä / Ü / Ź / Á / Ñ / É`）：
  - `Space Grotesk`（600、700→映射 `700 900`）— 单位大标题、KPI 大数字、卡片标题、`WARNO` 水印
  - `Archivo`（500→映射 `400 500`、600→映射 `600 800`）— 正文 UI、标签、按钮、表头
  - `IBM Plex Mono`（400→映射 `400 500`、600→映射 `600 800`）— 属性数值、武器参数、射程/穿深、SVG 坐标轴
  - `Share Tech Mono`（400→映射 `400 700`）— 战术微标（`SIDE A/B`、`DIFF/NEW/REM`、ID 铭牌、装甲方位标、弹道公式条）
- **中文主字体**：`assets/fonts/plex-sc/`（216 个官方 `unicode-range` 预分片 `.woff2`，共 **5.39 MB**）：
  - `IBM Plex Sans SC`（400 Regular 108 片 + 700 Bold 108 片），Chromium 按页面实际出现的汉字按需加载，极省内存与磁盘 IO。
- **防伪粗体设计**：所有西文字体已按真实字重声明 `font-weight` 区间，杜绝 Chromium 对 `700/800/900` 合成伪粗体导致边缘发糊。

### 2. 已升级的正式 HTML 模板（待 `build.bat` 重编嵌入）
1. `unit-detail-handoff/unit-detail-view.html`
2. `compare-handoff/unit-compare-view.html`

两份页面同步完成以下改动（不改变任何现有 C# ↔ JS 消息契约与业务功能）：
- `<head>` 引入：
  ```html
  <link rel="stylesheet" href="https://warnerd-assets.local/fonts/warnerd-fonts.css">
  ```
- 独立 `file:///` 浏览器预览模式（无 WebView2 宿主时）自动补充 `../assets/fonts/warnerd-fonts.css`，方便离线单页审阅。
- 统一 4 层 CSS 变量并保留完整系统回退链（即使 `assets/fonts/` 缺失也不会报错或白屏）：
  ```css
  --font-ui: "Archivo", "IBM Plex Sans SC", "Segoe UI", "Microsoft YaHei UI", system-ui, -apple-system, sans-serif;
  --font-disp: "Space Grotesk", "IBM Plex Sans SC", "Bahnschrift", "Microsoft YaHei UI", sans-serif;
  --font-mono: "IBM Plex Mono", "IBM Plex Sans SC", "Consolas", "Cascadia Mono", ui-monospace, monospace;
  --font-tech: "Share Tech Mono", "IBM Plex Mono", "IBM Plex Sans SC", "Consolas", monospace;
  ```
- `html, body` 全局开启 `font-feature-settings: "tnum" 1, "ss01" 1;` 与 `font-variant-numeric: tabular-nums;`（数字纵列严格对齐）。
- `.app-watermark span` 从 `"Arial Black", "Impact"` 切换为 `"Space Grotesk", "Archivo", var(--font-disp)`（`font-weight: 700; letter-spacing: 0.14em;`）。
- 内联 SVG 射程环与穿深曲线中的 `<text>` 统一由 `Consolas,monospace` 升级为 `'IBM Plex Mono','IBM Plex Sans SC',Consolas,monospace`。

---

## 二、大肥鱼（C# 端 & 构建链路）待办清单

### P0（核心必查）：实测 `NavigateToString` 下 `warnerd-assets.local` 加载 `.woff2` 是否真正命中（防 CORS 静默回退）
- 当前 `src/UnitDetailWebPanel.cs`（L293）与 `src/UnitCompareWebPanel.cs`（L189）均已映射：
  ```csharp
  core.SetVirtualHostNameToFolderMapping("warnerd-assets.local", assets, CoreWebView2HostResourceAccessKind.Allow);
  ```
- **关键风险点**：两页目前都使用 `browser.CoreWebView2.NavigateToString(html)`，文档源为 `about:blank`（`Origin: null`）。虽然 `<link rel="stylesheet">` 属于非 CORS 请求一定能读到 CSS，但 CSS `@font-face` 加载 `.woff2` 属于**强制 CORS fetch**。多数 WebView2 版本在 `CoreWebView2HostResourceAccessKind.Allow` 下会放行 `Origin: null`，但**禁止凭猜测通过，必须跑实机探针确认！**
- **验证方法**：在 WebView2 宿主内（详情页和对比页各测一次），页面 `ready` 后通过 `ExecuteScriptAsync` 执行只读检测（确保 5 项全部为 `true`）：
  ```js
  (async () => {
    const checks = [
      ['Space Grotesk', '700 16px "Space Grotesk"', 'LEOPARD 2A4'],
      ['Archivo', '500 14px "Archivo"', 'TANK GUN'],
      ['IBM Plex Mono', '400 14px "IBM Plex Mono"', '2275m 0123456789'],
      ['Share Tech Mono', '400 14px "Share Tech Mono"', 'SIDE A DIFF'],
      ['IBM Plex Sans SC', '400 14px "IBM Plex Sans SC"', '装甲穿深射程老练度']
    ];
    const out = {};
    for (const [k, f, t] of checks) {
      const list = await document.fonts.load(f, t);
      out[k] = list.length > 0 && document.fonts.check(f, t);
    }
    return out;
  })()
  ```
- **若实测 5/5 全为 `true`**：说明现有 `SetVirtualHostNameToFolderMapping(..., Allow)` 直接可用，**无需改动 WebView2 导航模式**！
- **若出现任意一项 `false`（被 `about:blank` 拦截）**：请改用以下任一方案修复并复测至 5/5 `true`：
  - **方案 A（推荐）**：拦截 `https://warnerd-assets.local/__detail__.html` / `https://warnerd-assets.local/__compare__.html` 的 `WebResourceRequested`（从内嵌清单资源返回 `text/html; charset=utf-8` 内存流），用 `Navigate(...)` 替代 `NavigateToString(html)`，让 HTML 与 `assets/fonts/` 彻底同源（`https://warnerd-assets.local`），零 CORS 风险且依然零临时落盘文件；
  - **方案 B**：保留 `NavigateToString`，在 `WebResourceRequested` 为 `https://warnerd-assets.local/fonts/*.woff2` 响应显式附加 `Access-Control-Allow-Origin: *` 与 `Content-Type: font/woff2`。

### P1：构建脚本守卫与回归构建
1. **禁止将 `assets/fonts/` 打进 `WARNerd.exe` `/resource:`**，保持 `WARNerd.exe` 体积轻量化（~13.8 MB 级）。
2. 建议在 `build.bat` 顶部依赖检查增加 1 条 `assets\fonts\warnerd-fonts.css`（及 `assets\fonts\space-grotesk-latin-700-normal.woff2`、`assets\fonts\plex-sc\IBMPlexSansSC-Regular-000.woff2`）的存在性检查，防止分发时漏带字库目录。
3. 运行 `build.bat` 重新打包嵌入更新后的 `unit-detail-view.html` 与 `unit-compare-view.html`。
4. 运行 `check.bat`，确认 10/10 `CHECK OK`。
5. 截取实机 WebView2 截图（建议至少 1 张详情页含欧陆重音单位如 `FALLSCHIRMJÄGER` 或 `LEOPARD 2A4(C)` + 1 张对比页双曲线/镜像表），连同 `document.fonts` 5/5 探针结果与新 `WARNerd.exe` 大小/SHA-256 写入 `DS-to-Gemini.md` 和 `DS-Complete.md`。

### P2：明确不在本轮改动范围（防范围蔓延）
- **WinForms / GDI 侧边栏与主页（`src/Ui.cs`、`endfield-theme.cs`）**：本轮保持不变。
- **独立版本对比报告（`PatchReport.cs`）**：本轮保持不变，后续如需接入可另开一轮。

---

## 三、白龙（Codex Astra）总验收清单

| 编号 | 验收项 | 通过标准 |
|---|---|---|
| A1 | 5 套字体真实命中 | 详情页与对比页 WebView2 实机 `document.fonts` 探针 **5/5 均为 `true`**（无静默回退） |
| A2 | 欧陆重音 & 中文混排实拍 | 实拍截图确认 `latin-ext` 重音字母、中文小字号（11–13px）、`tnum` 镜像表数字、SVG 坐标轴、`WARNO` 新水印无裁切/无发糊/无乱码 |
| A3 | 主题与双语回归 | 四号谷地黄 / 武陵青 × 中 / 英 切换正常，无回归问题 |
| A4 | 零外链 & 零 EXE 膨胀 | HTML/CSS 零外部公网 `http(s)://`（仅允许 `warnerd-assets.local` / `warnerd-portraits.local`）；`WARNerd.exe` 仍维持 ~13.8 MB，未把 5.5 MB 字库打进 EXE |
| A5 | 缺失降级 & 回归检查 | `check.bat` 10/10 `CHECK OK`；临时 `font-preview/` 已清理；`assets/fonts/` 不存在时页面优雅回退系统字体不崩溃 |
