# Web 安全渲染、CSP、全量安全门禁与移动端性能契约 v1（`web-security-v1`）

> **契约状态**：Phase 1 冻结候选终稿（已吸纳独立初审 P0/P1 及架构终审批复，待三专业方同版确认及最终独立复核 `ACCEPTED` 后正式生效）  
> **契约标识**：`contractId: "web-security-v1"` ｜ `securityPolicyVersion: "1.0.0"`  
> **关联契约**：[public-visibility-policy-v1.md](public-visibility-policy-v1.md) ｜ [bridge-v1.md](bridge-v1.md) ｜ [vdt-diff-v1.md](vdt-diff-v1.md) ｜ [public-unit-db-export-v1.md](public-unit-db-export-v1.md) ｜ [deck-codec-golden-v1.md](deck-codec-golden-v1.md)

---

## 1. 治理边界诚实声明

依据项目工程治理准则三层边界定义：本契约规定的前端安全 DOM 渲染、URL 过滤、CSP、自动化安全回归与性能门禁属于**浏览器执行层与工作流/合并门禁（第二层）**，不替代上游公开数据白名单裁剪（[public-visibility-policy-v1.md](public-visibility-policy-v1.md)）、Git 暂存区安全扫描或操作系统级权限隔离（第三层）。

---

## 2. 信任边界模型与统一输入上限

全部 6 条边界遵循**默认不可信（Untrusted by Default）**原则：

1. **边界 T1 · 公开静态数据产物（Manifest / VDT 分片 / 公开单位库 `units.json` / `codec-map.json`）**：即便上游已通过 79 师公开白名单过滤，前端仍视为不可信外部数据——必须校验 `audience === "public"`、对应协议版本规则、必填结构/类型、体积上限与完整性（`sizeBytes` + 完整 SHA-256 64 位小写十六进制），且所有字符串字段仅作纯文本渲染。
   - **版本校验统一口径**：SemVer 数据契约（`vdt-diff-v1`、`public-unit-db-export-v1`）接受主版本兼容窗口 `^1\.\d+\.\d+$`；非 SemVer 策略标识（`policyVersion === "public-visibility-policy-v1"`）要求精确等值匹配。
2. **边界 T2 · 用户交互与本地输入（本地导入 JSON、搜索输入、URL Hash/Query、Deck Code 粘贴文本）**：视为高危不可信输入，仅在本地内存处理，**严禁**向任何外部地址发送遥测、日志或文件内容。
3. **边界 T3 · 桌面 WebView2 宿主 ↔ 前端页面**：双向最小权限——宿主仅受理白名单 `action`、忽略前端提交的本机路径/文件名、出口强制剥离 `sourceDir` 与内部异常原文；前端仅纯文本渲染且零外网访问。
4. **边界 T4 · 公开可见性与脱敏边界**：Web 公开版永久关闭 `devMode` 与任何私有覆盖入口；用户可见错误、诊断面板与测试报告只输出版本号、错误码、计数与脱敏哈希，**严禁**包含私有词表、未发布师团/DLC 名称、原始异常堆栈或本机绝对路径。
5. **边界 T5 · 静态资源与供应链边界**：零第三方 CDN 脚本、零外域字体/图片/统计、零权属待核壁纸；所有运行时脚本、样式与图形资产均来自同源静态构建产物或编译期受控内联模板。
6. **边界 T6 · 同源存储边界**：`localStorage` 仅存非敏感 UI 偏好（语言、主题、圆角、视图密度等），读取后须经白名单枚举校验。

### 2.1 跨契约统一输入与产物上限（已裁决冻结）

| 场景 / 对象 | 冻结上限 | 超限错误码 | 说明 |
|---|---|---|
| 卡组码原始文本输入 | **≤ 8,192 UTF-16 码元** | `PAYLOAD_TOO_LARGE` | 先检原始长度，再剥离 4 类 ASCII 空白 |
| 卡组码清理后 Base64 字符串 | **≤ 2,048 字符** | `PAYLOAD_TOO_LARGE` | 与 `deck-codec-golden-v1` 完全一致 |
| 浏览器本地 JSON 文件导入 | **≤ 20 MiB** | `PAYLOAD_TOO_LARGE` | `FileReader` 读入前先校验 `file.size` |
| 静态托管 `manifest.json` | **≤ 1 MiB** | `PAYLOAD_TOO_LARGE` | 与 `public-unit-db-export-v1` 完全一致 |
| 静态托管 `codec-map.json` | **≤ 4 MiB** | `PAYLOAD_TOO_LARGE` | 与 `public-unit-db-export-v1` 完全一致 |
| 静态托管 `units.json` | **≤ 32 MiB** | `PAYLOAD_TOO_LARGE` | 与 `public-unit-db-export-v1` 完全一致 |
| 任意 JSON 嵌套深度 | **≤ 64 层** | `CONTRACT_SCHEMA_INVALID` | 防栈溢出与恶意深层对象 |

---

## 3. 安全 DOM 渲染与原型污染防护

1. **默认纯文本渲染**：所有来自数据产物、宿主消息、URL 参数或用户输入的字符串，必须通过 `textContent`、`document.createTextNode()` 或前端框架默认转义文本插值渲染，禁止拼接为 HTML。
2. **严禁危险执行与注入 Sink**：
   - 严禁 `eval()`、`new Function()`、字符串形式的 `setTimeout`/`setInterval`、`document.write()`、`srcdoc`；
   - 严禁将任何运行期数据拼接写入 `innerHTML`、`outerHTML`、`insertAdjacentHTML`、`dangerouslySetInnerHTML`、`v-html`；
   - **正式工程化事件绑定**：严禁生成内联事件属性（`onclick`、`onerror`、`onchange` 等），自 `W1-04` 起统一使用 `addEventListener` / 事件委托以支撑严格 `script-src 'self'`；
   - 严禁将不可信数据拼入内联 `style="..."` 或 `<style>` 文本；动态布局数值（如进度条/占比宽度）仅允许经 `Number.isFinite` 与 `[0, 100]` 夹逼后通过标准 DOM 属性或受控 CSS 自定义属性写入。
3. **SVG 与图形安全**：运行期严禁解析来自 JSON 或用户输入的原始 `<svg>` 字符串；国旗、师徽、APP-6 标号仅限同源静态资源或编译期受控常量模板，禁止 `<script>`、`<foreignObject>`、`on*` 属性或 `javascript:` 链接。
4. **原型污染一律安全拒绝**：JSON 解析或消息接收后检测到 `__proto__`、`constructor`、`prototype` 键必须**立即安全拒绝**（`CONTRACT_SCHEMA_INVALID` / `ACTION_FORBIDDEN`），**禁止**静默忽略；所有内存字典索引统一使用 `Map` 或 `Object.create(null)`。

---

## 4. URL、路径与路由安全

1. **静态数据与分片相对路径校验**：来自 `manifest.json` / `index.json` 的相对路径必须同时满足：
   - 仅使用 `/` 分隔，不以 `/`、`//`、`http:`、`https:`、`file:`、`data:` 开头；
   - 不包含 `..` 段、`.` 段、反斜杠 `\`、盘符、NUL `\0`、控制字符、查询串 `?`、片段 `#` 或百分号编码 `%`；
   - 匹配 `^[A-Za-z0-9][A-Za-z0-9._/-]*\.json$`，静态产物路径长度 **`≤ 128`**（常规路由参数解析上限 `≤ 256`）；
   - 经 `new URL(relPath, baseUrl)` 解析后，其 `origin === location.origin` 且路径严格位于当前数据源根前缀之下。
2. **外部链接协议白名单**：仅当确需外链时允许 `https://` 且命中配置域名白名单，强制附加 `rel="noopener noreferrer"` 与 `target="_blank"`；永久拒绝 `javascript:`、`vbscript:`、`file:`、`data:`（不可信输入）及作为导航/脚本源的 `blob:`（受控内存下载触发后须立即 `URL.revokeObjectURL`）。
3. **Hash / Query 路由安全**：解析路由参数须用 `try/catch` 包裹 `decodeURIComponent`；`tab` 严格枚举校验；实体 ID 仅作内存字典键查询，绝不直接拼入 `fetch` URL 或 DOM HTML。

---

## 5. CSP 与安全响应头规范

### 5.1 Web 静态站点生产 CSP（HTTP 响应头为主，已裁决冻结）
```http
Content-Security-Policy: default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; font-src 'self'; connect-src 'self'; object-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'; frame-src 'none'; worker-src 'none'; manifest-src 'self'; upgrade-insecure-requests
X-Content-Type-Options: nosniff
Referrer-Policy: no-referrer
Permissions-Policy: camera=(), microphone=(), geolocation=(), payment=(), usb=()
Cross-Origin-Opener-Policy: same-origin
Cross-Origin-Resource-Policy: same-origin
```
- **已裁决红线**：Web 生产端严格锁定 **`img-src 'self'`**（所有图标/SVG 打包为同源静态资源，不放行 `data:`）。
- 本地 `http://127.0.0.1` 联调环境仅移除 `upgrade-insecure-requests`，其余指令完全一致；`<meta>` 兜底同步保持一致（去除 `<meta>` 不支持的 `frame-ancestors`）。若未来确需 Web Worker，须经评审将 `worker-src` 调整为 `'self'`。

### 5.2 桌面离线嵌入式 HTML 与离线单文件导出 CSP（已裁决冻结）
```html
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'self' 'sha256-<BUILD_FIXED_MAIN_SCRIPT_HASH>'; style-src 'self' 'sha256-<BUILD_FIXED_STYLE_HASH>'; img-src 'self' data:; font-src 'self'; connect-src 'none'; object-src 'none'; base-uri 'none'; form-action 'none'; frame-src 'none'">
```
- **核心红线**：`connect-src 'none'`（桌面离线页面严格 0 网络请求）、严禁 `'unsafe-eval'`、严禁通配 `*` 或任何 `http(s)://` 外域；仅桌面离线单文件导出允许 `img-src 'self' data:`（用于离线预嵌国旗/师徽）。
- **JSON 数据岛方案（架构终审强制要求）**：
  - 离线单文件导出的动态报告 JSON **必须**写入非执行数据岛 `<script type="application/json" id="warnerd-offline-snapshot">...</script>`，由固定主逻辑脚本通过 `JSON.parse(el.textContent)` 读取；
  - 导出序列化时**必须将 `<` 安全转义为 `\u003c`**，防止数据文本意外闭合 `</script>` 标签；
  - 因 `type="application/json"` 不被浏览器作为可执行脚本求值，主逻辑 `<script>` 保持固定构建期 SHA-256 哈希，**无需**为动态数据引入复杂的导出期 CSP 脚本哈希重算机制；
  - 离线导出模板样式统一收敛至固定构建期 `<style>` 块（静态固定哈希）或外部虚拟主机样式表，动态旗帜/师徽数据以受控同源/离线 data URI 资源呈现，禁止动态拼接不可信 CSS 文本。

---

## 6. 全量 XSS / CSP / 畸形输入测试门禁（Anti-Sampling Floor）

> 本节全部测试项属于**不可抽样降级的硬性底线**，每次阶段验收与发布前必须 100% 全量执行，严禁抽样、跳过或人工目测替代；所有测试仅使用授权虚构数据与合成负向夹具（不含敏感词或 VIP 命名，退出后零残留）。

### 6.1 XSS 全量回归矩阵（9 类载荷 × 全部落点）
- **必测载荷（9 类全量）**：
  1. `<script>window.__xss=1</script>`
  2. `<img src=x onerror=window.__xss=1>`
  3. `<svg/onload=window.__xss=1>`
  4. `" autofocus onfocus="window.__xss=1`
  5. `' onclick='window.__xss=1`
  6. `javascript:window.__xss=1`
  7. `</script><script>window.__xss=1</script>`（同步覆盖离线 JSON 数据岛 `<` 转义防闭合测试）
  8. 双重编码 `&lt;img src=x onerror=window.__xss=1&gt;`
  9. Unicode 双向控制字符（`U+202E` RLO）与控制字符混入
- **必测落点**：单位名、师团名、武器名、国家名、属性键/新旧值、TLDR 摘要、搜索框、URL Hash/Query、Deck Code 输入框、本地导入 JSON 文件名与字段、错误提示/诊断区、离线单文件数据岛。
- **通过标准**：`window.__xss === undefined`；0 恶意标签/事件属性入 DOM；原始文本正确转义呈现；0 `securitypolicyviolation`；0 Console 报错。

### 6.2 CSP 正向 + 负向双验矩阵
- **正向全路径**：在携带完整生产 CSP 响应头的本地 `127.0.0.1` HTTP 服务下自动遍历全部页面与视角，断言 `securitypolicyviolation === 0`、Console Error `=== 0`、外域请求 `=== 0`。
- **负向生效自检**：在测试上下文注入受控探针尝试 `eval("1")`、动态内联 `<script>`、外域 `fetch("https://example.invalid/")`，断言全部被拦截并触发对应 `securitypolicyviolation`。

### 6.3 畸形输入、完整性与并发状态全量矩阵
| 测试组 | 必测用例（禁止抽样） | 期望结果 |
|---|---|---|
| JSON 与原型污染 | 截断 JSON、BOM/非 UTF-8、顶层 `null`/数组/数字、超深嵌套（>64 层）、本地导入超 `20 MiB`、含 `__proto__` / `constructor` / `prototype` 键 | 一律安全拒绝（`CONTRACT_SCHEMA_INVALID` / `PAYLOAD_TOO_LARGE`），`Object.prototype` 零污染，不崩溃 |
| 契约版本与受众 | SemVer 测 `0.9.0` / `2.0.0` / `"v1"` / 缺失 / 非字符串（并正向验证 `1.0.0` 与 `1.1.0` 合法兼容）；`policyVersion !== "public-visibility-policy-v1"`；`audience` 为 `internal` / `private` / 缺失；完整包导入收到 `bundleType: "index"` 或 `"division"` | 统一拒绝并返回规范错误码（`CONTRACT_VERSION_UNSUPPORTED` / `AUDIENCE_FORBIDDEN` / `CONTRACT_SCHEMA_INVALID`），脱敏展示 |
| 完整性与路径安全 | `index.json` / `units.json` / `codec-map.json` / 子分片 `sizeBytes` 或 SHA-256 篡改、404 缺失、路径含 `../` / `\` / `//evil` / `https://` / `?` / `#` / `%` / 长度 > 128 | 立即 Fail-Closed 阻断，不发越界请求，不自动拼 `?` 重试，主页面完好 |
| 原子性与竞态（B-01 / B-02） | 有效态切非法版本/哈希失配版本；`A→慢B→A`、`A→慢B→本地导入`、`A→慢B→快C`、过期慢请求失败 | 已有有效数据/滚动/筛选/下拉框 100% 无损，过期响应零污染 |
| 路由、搜索与卡组码 | 畸形 URL 编码（`%E0%A4%A`）、非法 `tab`/`unitId`、超长卡组码（原始 > 8,192 或清理后 > 2,048）、正则元字符（`[(*+?^$`）、损坏 Base64 | 安全回退或明确错误码，0 未捕获异常，0 ReDoS 卡死 |
| 桌面离线零外联 | 桌面嵌入式与离线单文件导出打开并全交互 | 捕获外部 `http(s):` 与 `file:` 协议网络请求数严格为 **0** |

---

## 7. 移动端性能与防 DoS 回归门禁（`390×844` · 750 单位）

### 7.1 固定测试环境与统计口径（架构终审强制要求）
为避免因设备负载或单次测量波动造成无意义返工，所有性能验收**必须**严格固定以下环境与统计口径，**严禁**混报模拟结果与真机结果：

1. **基准数据集**：采用干净虚构 79 师团 / 750 单位 / 60 武器 / 16 国静态分片基准包（`site_bench_clean` 同等规模）。
2. **CI / 本机固定回归环境**：
   - Chrome Headless CDP：`390×844 @2x`（`deviceScaleFactor: 2`, `mobile: true`, `hasTouch: true`）；
   - **`4× CPU` 降速**、`Network.setCacheDisabled(true)`、本地 `127.0.0.1` 静态 Gzip 服务；
   - 冷启动严格区分 **无网络节流本地 Gzip** 与 **Fast 3G 节流（1.6 Mbps / 750 Kbps / 150 ms RTT）** 两组；
   - 采样前执行 1 次预热以排除浏览器冷进程启动抖动，随后采集 **≥ 5 次独立冷上下文（全新 BrowserContext）** 样本；
   - **统计判定口径**：同时记录原始样本、**中位数（P50）**与 **P95**；门禁以 **P50 ≤ 冻结门禁值** 为准，且单次 P95 不得超过冻结门禁值的 **`1.35×`**（防止严重长尾毛刺）。
3. **真机补充采样**：发布前在真实 iOS Safari 与 Android Chrome 补充实机采样并单独列报，不替代 CI 回归，CI 模拟亦不得冒充真机实测。

### 7.2 分阶段生效的冻结门禁值 vs 建议优化目标（已裁决冻结）

| 生效阶段 | 维度 | 具体可复测指标（`390×844`，750 单位，4× CPU，≥5 次 P50） | **冻结硬门禁值** | **建议优化目标**（非阻断） |
|---|---|---|---:|---:|
| **`W1-04` 起强制** | 首屏网络 | 首屏（TLDR）JSON 请求数 / 明细业务分片数 | **`≤ 2` JSON / `0` 明细** | `2` JSON / `0` 明细 |
| **`W1-04` 起强制** | 首屏体积 | 首屏 JSON Gzip 传输量 | **`≤ 45 KB`** | `≤ 35 KB` |
| **`W1-04` 起强制** | 首屏可交互 | 移动端冷启动 TTI（本地 Gzip + 4× CPU） | **`≤ 800 ms`** | `≤ 500 ms` |
| **`W1-04` 起强制** | 交互响应 | 750 单位列表**温点击**末端项至详情完成（分片已缓存） | **`≤ 150 ms`** | `≤ 60 ms` |
| **`W1-04` 起强制** | 交互响应 | 750 单位列表**冷点击**末端项至详情完成（本地 Gzip + 4× CPU） | **`≤ 350 ms`**（且 **`≤ 50 ms`** 现骨架） | `≤ 180 ms` |
| **`W1-04` 起强制** | 交互响应 | 五视角切换耗时（TLDR ↔ 单位 ↔ 师团 ↔ 武器 ↔ 机制） | **`≤ 200 ms`** | `≤ 100 ms` |
| **`W1-04` 起强制** | 筛选延时 | 搜索防抖间隔 / 防抖后双向重绘（750→1 与 1→750 恢复） | 防抖 **`120–150 ms`**（芯片 `0 ms`）；重绘 **`≤ 150 ms`** | 防抖 `120 ms`；重绘 `≤ 80 ms` |
| **`W1-04` 起强制** | DOM 上限 | 首屏（TLDR）总 DOM 节点数 | **`≤ 1,200`** | `≤ 900` |
| **`W1-04` 起强制** | DOM 上限 | 750 单位常规/全量浏览态（含单卡展开明细）总 DOM 节点数 | **`≤ 2,500`** | `≤ 1,500` |
| **`W1-05` 起强制** | 首屏可交互 | 移动端冷启动 TTI（Fast 3G + 4× CPU） | **`≤ 2,200 ms`** | `≤ 1,500 ms` |
| **`W1-05` 起强制** | 滚动帧率 | 750 单位列表连续匀速滚动 3 秒平均 FPS（4× CPU） | **`≥ 45 FPS`** | `≥ 55 FPS`（真机 60 Hz 目标 `60 FPS`） |
| **`W1-05` 起强制** | 滚动流畅度 | 连续滚动 3 秒掉帧（单帧 > 50 ms）占比 | **`≤ 5%`**（且 0 次 > 100 ms 冻结帧） | `≤ 1%` |
| **`W1-05` 起强制** | 主线程长任务 | 首屏冷启动：单次最大 Long Task（> 50 ms）/ TBT | 单次 **`≤ 200 ms`** / TBT **`≤ 300 ms`** | 单次 `≤ 100 ms` / TBT `≤ 150 ms` |
| **`W1-05` 起强制** | 主线程长任务 | 单次交互（展开/筛选/清空/滚动）：最大 Long Task / 次数 | 单次 **`≤ 150 ms`** / **`≤ 2` 次** | 单次 `≤ 80 ms` / `0–1` 次 |
