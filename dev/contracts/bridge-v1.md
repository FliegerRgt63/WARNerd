# `WARNerdBridge` 跨端桥接契约 v1（`bridge-v1`）

> **契约状态**：Phase 1 冻结候选终稿（已吸纳独立初审 P0/P1 及架构终审批复，待三专业方同版确认及最终独立复核 `ACCEPTED` 后正式生效）  
> **契约标识**：`contractId: "bridge-v1"` ｜ `protocol: "warnerd-bridge-v1"` ｜ `bridgeVersion: "1.0.0"`  
> **关联契约**：[public-visibility-policy-v1.md](public-visibility-policy-v1.md) ｜ [web-security-v1.md](web-security-v1.md) ｜ [vdt-diff-v1.md](vdt-diff-v1.md) ｜ [public-unit-db-export-v1.md](public-unit-db-export-v1.md) ｜ [deck-codec-golden-v1.md](deck-codec-golden-v1.md)

---

## 1. 定位与职责边界

1. **统一运行时抽象**：为 WARNerd 桌面端 WebView2 嵌入式页面（`Patch Notes Studio`、`Settings` 及未来共享视图）、桌面离线单文件 HTML 导出物、以及纯静态 Web 站提供统一的运行时桥接抽象层，屏蔽底层传输差异，确保同一前端业务层在双端与离线导出场景下行为可预测、零外联越界、零未捕获崩溃。
2. **服从公开可见性与安全边界**：
   - 服从 [public-visibility-policy-v1.md](public-visibility-policy-v1.md) 的 79 师公开白名单与 Fail-Closed 原则；
   - 通过数据通道消费 `public-unit-db-export-v1`、`vdt-diff-v1` 与 `deck-codec-golden-v1`，本契约不重复定义其业务 Schema；
   - 遵循 [web-security-v1.md](web-security-v1.md) 的安全 DOM、URL 校验、CSP 与原型污染拒绝要求。

---

## 2. 运行模式与适配矩阵

以下运行模式识别仅允许基于**环境能力特征**，**严禁**依赖 User-Agent 字符串猜测：

| 运行模式（`runtime`） | 触发检测条件 | 传输通道（`transport`） | 外网访问 | 适用场景 |
|---|---|---|---|---|
| `desktop-webview2` | 存在 `window.chrome.webview.postMessage` 且页面不存在离线快照导出标记 | `webview2-postmessage` | **严禁（0 外联）** | WARNerd 桌面端内置 WebView2 页面 |
| `desktop-offline-export` | 无 WebView2 宿主，且页面存在非执行 JSON 数据岛 `<script type="application/json" id="warnerd-offline-snapshot">` 或现网兼容顶层词法绑定 `typeof exportDocument !== "undefined" && exportDocument !== null` | `embedded-static` | **严禁（0 外联）** | Patch Notes Studio 导出的离线单文件 HTML |
| `web-http` | 无 WebView2 宿主、无离线快照，且 `location.protocol` 为 `https:` 或本地联调 `http:` | `same-origin-fetch` | **仅同源公开静态资源** | 静态托管 Web 站与 `127.0.0.1` / `localhost` 联调 |
| `web-file-fallback` | 无 WebView2 宿主、无离线导出快照，且 `location.protocol === "file:"` | `embedded-static` + 内存 `FileReader` | **严禁（0 外联）** | 用户本地双击打开静态页面时的受控离线降级态 |

### 2.1 离线单文件导出零破坏红线与数据岛演进
1. **离线只读初始化**：`desktop-offline-export` 模式下，`WARNerdBridge` 必须自动以只读模式初始化，不抛出宿主缺失异常；所有依赖宿主的写/导出能力通过能力位返回 `false`，前端据此隐藏或禁用宿主专属操作，保留 100% 离线浏览、筛选、折叠与搜索能力。
2. **数据岛优先方案**：新增或迁移的离线单文件导出物**优先采用非执行 JSON 数据岛** `<script type="application/json" id="warnerd-offline-snapshot">...</script>` 注入离线快照，导出序列化时必须将 `<` 安全转义为 `\u003c`（防止内容意外闭合 `</script>` 标签），从而使主逻辑 `<script>` 保持固定构建期 CSP 哈希，无需为动态数据引入复杂的 CSP 哈希重算机制（详见 [web-security-v1.md](web-security-v1.md) §5.2）。
3. **现网兼容期**：适配器同步兼容既有 `studio.html` 离线单文件机制（经典脚本顶层词法绑定 `const exportDocument = <JSON>;`，其中 `<` 已转义为 `\u003c`，非 `window.exportDocument`），直至 Studio 模板完成数据岛迁移并通过回归测试。

### 2.2 `web-file-fallback` 严格准入边界
- **仅当** `location.protocol === "file:"` 时允许进入 `web-file-fallback`，且前端界面必须**持久展示「离线降级态 / Offline Degraded」明确标识**。
- `https:`、`http://127.0.0.1`、`http://localhost` 等 HTTP(S) 上下文**严禁**借降级态跳过 `sizeBytes` 或 SHA-256 完整性校验。

---

## 3. 能力探测接口（`bridge.getCapabilities()`）

前端业务层严禁自行散落判断平台分支，必须统一调用 `getCapabilities()` 读取只读能力快照：

```ts
export interface BridgeCapabilities {
  readonly protocol: "warnerd-bridge-v1";
  readonly bridgeVersion: "1.0.0";
  readonly runtime:
    | "desktop-webview2"
    | "desktop-offline-export"
    | "web-http"
    | "web-file-fallback";
  readonly transport:
    | "webview2-postmessage"
    | "same-origin-fetch"
    | "embedded-static";
  readonly policyMode: "public-only" | "desktop-host-controlled"; // Web 端恒为 "public-only"
  readonly canFetchSameOriginData: boolean;   // desktop-* 恒为 false
  readonly canImportLocalJson: boolean;       // 仅本地内存解析，严禁上传
  readonly canPersistUiPrefs: boolean;        // 仅限非敏感 UI 偏好
  readonly canCopyText: boolean;
  readonly canExportOfflineHtml: boolean;     // 桌面 Studio 可用，Web 默认 false
  readonly canOpenAllowedExternalUrl: boolean;// 桌面默认 false（除非宿主白名单放行）
  readonly canToggleDevMode: boolean;         // Web 公开版永久为 false，前端不可自提权
  readonly supportsSubtleCryptoSha256: boolean; // 决定生产端能否执行必需 SHA-256 校验
  readonly modules: {
    readonly patchDiffs: boolean;
    readonly unitDb: boolean;
    readonly deckCodec: boolean;
    readonly settings: boolean;
  };
}
```

---

## 4. 统一消息信封、动作清单与并发原子性

### 4.1 统一消息信封
- **请求信封 `BridgeRequest`**：
  ```json
  {
    "protocol": "warnerd-bridge-v1",
    "type": "request",
    "id": "req-000123",
    "seq": 123,
    "action": "prefs.get",
    "payload": {},
    "timestampUtc": "2026-12-22T00:00:00.000Z"
  }
  ```
- **响应信封 `BridgeResponse`**（`ok: true` 时仅含 `data` 且 `error: null`；`ok: false` 时仅含 `error` 且 `data: null`，二者互斥）：
  ```json
  {
    "protocol": "warnerd-bridge-v1",
    "type": "response",
    "id": "req-000123",
    "seq": 123,
    "action": "prefs.get",
    "ok": true,
    "data": { "lang": "zh-CN" },
    "error": null,
    "timestampUtc": "2026-12-22T00:00:00.012Z"
  }
  ```
- **宿主推送事件 `BridgeEvent`**：`type: "event"`、`id: null`，含 `event` 名、`seq`、`payload`、`timestampUtc`。
- **严格序列化与原型污染拒绝**：
  - 所有 `payload` / `data` 必须为严格 JSON 可序列化纯对象；
  - 解析端检测到 `__proto__`、`constructor`、`prototype` 键时必须**一律安全拒绝**（返回 `CONTRACT_SCHEMA_INVALID` 或 `ACTION_FORBIDDEN`），**禁止**静默忽略；
  - 桌面宿主仅受理契约白名单内的 `action`，未知 `action` 一律返回 `ACTION_FORBIDDEN`。

### 4.2 标准动作分组

| 命名空间 / Action | Web 适配行为 | 桌面 WebView2 行为 |
|---|---|---|
| `bridge.getCapabilities` | 返回本地静态能力快照 | 与宿主握手后返回冻结能力快照（含脱敏公开策略指纹摘要） |
| `prefs.get` / `prefs.set` | 同源 `localStorage`（带命名空间前缀，仅存非敏感 UI 偏好，异常时优雅降级内存） | 转发至桌面宿主配置存储 |
| `clipboard.writeText` | `navigator.clipboard.writeText`，失败返回 `CAPABILITY_UNSUPPORTED` 由 UI 展示手动复制框 | 转发至宿主剪贴板代理，避免 WebView2 焦点权限失败 |
| `data.loadManifest` / `data.loadIndex` / `data.loadShard` / `data.loadArtifact` | 同源 `fetch` + 强制 `sizeBytes` 与完整 SHA-256（64 位小写十六进制）校验 + 内存缓存；同时覆盖 VDT 分片拓扑（`manifest → index → shards`）与公开单位库三文件模型（`manifest.json` / `units.json` / `codec-map.json`，无 `index.json`） | 桌面离线模式由宿主提供经 `public-visibility-policy-v1` 校验的本地脱敏数据包（禁止外网） |
| `data.importLocalJson` | 内存 `FileReader` + 体积上限（`≤ 20 MiB`）+ 严格 Schema / 版本 / `audience` 校验 | 经宿主安全文件对话框读取（前端不接触本机绝对路径） |
| `deck.encode` / `deck.decode` | 调用纯前端共享 `DeckCodec`（绑定 `codec-map.json` / `units.json`，严格遵循 `deck-codec-golden-v1`） | 共享前端或宿主校验，遵循同一 `deck-codec-golden-v1` |
| `studio.*` / `settings.*` | 返回 `CAPABILITY_UNSUPPORTED` | 承接桌面既有 `studio.html` 与 `settings.html` 宿主调用（见 §7 真实映射表） |

### 4.3 异步原子性与防竞态规范（B-01 / B-02 硬约束）
1. **单调切换令牌（`switchSeq`）**：所有可被覆盖的异步切换（版本对切换、重选当前版本、本地 JSON 导入、切回 Manifest、返回离线兜底）必须调用 `invalidatePendingSwitches()` 递增单调序列号（并可选配合 `AbortController` 取消在途请求）。
2. **过期请求零污染**：任何在途异步响应返回（无论成功、契约拒绝还是网络失败）后，若 `seq !== activeSwitchSeq`，必须立即静默丢弃，**严禁**写入缓存、修改当前状态、更新下拉框 DOM 或弹出错误提示。
3. **两阶段原子提交（Stage & Verify → Commit）**：当页面已有有效数据集时，新数据源必须在暂存区完成元数据、索引、版本窗口、`audience` 与完整性（`sizeBytes` + SHA-256）全部校验通过后，方可原子提交并重置选区/筛选/历史；任一步骤失败必须 100% 保留原有有效数据、版本、视角、选中项、展开项、筛选条件、导航历史与滚动位置，并仅展示非破坏性错误提示。仅在**冷启动且无任何有效数据**时，才允许进入全局错误态。

---

## 5. 标准错误结构与统一顶层错误码

本错误码集为全项目 5 份跨端契约共用的唯一顶层错误码表，不得在子契约中另建第二套顶层错误码：

```ts
export interface BridgeError {
  readonly code: BridgeErrorCode;
  readonly category: "transport" | "contract" | "integrity" | "security" | "input" | "policy";
  readonly retryable: boolean;
  readonly userMessageKey: string;       // 前端 i18n 键（CN/EN）
  readonly detailSanitized: string;      // 脱敏诊断摘要：禁止本机路径、用户名、私有词表/未发布名、原始堆栈
  readonly source: "bridge" | "host" | "network" | "validator";
  readonly reason?: string;              // 可选：封闭枚举脱敏细类（供测试断言与诊断定位）
}
```

- **传输与环境类（`transport`）**：`BRIDGE_UNAVAILABLE`、`CAPABILITY_UNSUPPORTED`、`TIMEOUT`、`ABORTED_STALE`、`NETWORK_OFFLINE`、`FILE_PROTOCOL_RESTRICTED`
- **契约与完整性类（`contract` / `integrity`）**：`CONTRACT_VERSION_UNSUPPORTED`、`CONTRACT_SCHEMA_INVALID`、`AUDIENCE_FORBIDDEN`、`INTEGRITY_HASH_MISMATCH`、`INTEGRITY_SIZE_MISMATCH`、`CRYPTO_UNAVAILABLE`
- **策略与安全类（`policy` / `security`）**：`POLICY_FAIL_CLOSED`、`ACTION_FORBIDDEN`、`ORIGIN_REJECTED`、`URL_SCHEME_BLOCKED`
- **输入与资源类（`input`）**：`SHARD_NOT_FOUND`、`PAYLOAD_TOO_LARGE`、`JSON_PARSE_ERROR`、`DECK_CODEC_INVALID`

---

## 6. 回退策略 vs 强制 Fail-Closed 边界

| 场景 | 允许策略 | 必须行为 |
|---|---|---|
| `file://` 本地打开无宿主 | **允许受控降级** | 走 `web-file-fallback` 加载本地离线样例或引导用户手动导入完整 JSON，并持久展示「离线降级态」标识 |
| 单个按需子分片（如某师团/国家）404 或超时 | **允许局部降级** | 保留主页面与已缓存数据，在对应详情槽位展示可重试错误卡，不缓存失败状态 |
| `localStorage` / 剪贴板 API 不可用 | **允许降级** | 偏好退回内存态；复制退回选中文本手动复制提示 |
| 上游可选展示字典缺键 | **允许受控中性展示** | 仅对已通过公开白名单的实体回退中性短码或稳定 ID，**严禁静默覆写阵营或掩盖数据矛盾** |
| 公开策略校验失败（`public-visibility-policy-v1`） | **强制 Fail-Closed** | 阻断数据渲染与导出，返回 `POLICY_FAIL_CLOSED`，不回退旧缓存或部分数据 |
| `audience !== "public"` 或 `schemaVersion` 不满足主版本窗口 | **强制 Fail-Closed** | 拒绝加载/导入（已有有效数据时原子保持原态） |
| `sizeBytes` 或 SHA-256 校验失配，或 HTTPS 生产端缺失 `crypto.subtle` | **强制 Fail-Closed** | 立即拒绝消费该产物并清除对应缓存，**严禁**跳过哈希或自动拼接 `?` 查询串重试 |
| 未知 `action`、非法 URL 协议、路径穿越或原型污染键 | **强制 Fail-Closed** | 立即阻断并记录脱敏安全事件 |

---

## 7. 桌面既有 `studio.html` 与 `settings.html` 桥接映射与双轨兼容

本节记录桌面端现网 `studio.html`（宿主 `PatchPage`）与 `settings.html`（宿主 `SettingsHost.cs` + `Program.cs`）的真实桥接点及迁移边界。**明确边界**：`UnitDeckWebPanel.cs`、`UnitDetailWebPanel.cs` 与 `UnitCompareWebPanel.cs` 各自持有独立内部协议，不并入 `studio.*` / `settings.*`。

### 7.1 `studio.html` 既有桥接映射

#### 页面 → 宿主
| 现网精确消息形状 | 语义与宿主行为 | `bridge-v1` 映射动作名 |
|---|---|---|
| `{type:"generate", oldVer, newVer}` | 请求对比两版本；忙时排队，非法输入异步返回 `error` | `studio.generate` |
| `{type:"exportHtml", oldVer, newVer, filename}` | 宿主**忽略载荷路径/文件名**，仅导出宿主当前已载入报告并弹保存框（不向页面回传绝对路径） | `studio.exportHtml` |
| `{unit: uid, old: boolean}`（无 `type` 字段） | 若 `uid` 非空且长度 `≤ 250`，切到对应旧/新版本并打开单位详情 | `studio.unit` |
| 裸 JSON 字符串 `"rendered"` | 页面渲染完 `doc` 后回发，宿主清理忙碌态 | `studio.rendered` |

#### 宿主 → 页面
| 现网精确消息形状 | 语义与页面行为 | `bridge-v1` 映射动作名 |
|---|---|---|
| `{type:"appearance", lang, cyan, round}` | 同步语言（`"zh"`/`"en"`）、配色与圆角 | `studio.appearance` |
| `{type:"versions", versions:[{id,date,tag}], oldVer, newVer, lang, cyan, round, forceSelect?}` | 同步归档列表与默认选定版本 | `studio.versions` |
| `{type:"loading", reqId, oldVer, newVer, stageZh, stageEn}` | 加载态双语阶段提示与请求关联号 | `studio.loading` |
| `{type:"report", lang, cyan, round, oldVer, newVer, elapsedMs, cacheHit, doc}` | 下发已反序列化的报告对象（现网为 `warnerd-patch-diff-v2.2`） | `studio.report` |
| `{type:"error", message}` | 恢复空闲、保留旧报告并提示错误 | `studio.error` |
| `{type:"toast", message}` | 兼容保留气泡提示入口 | `studio.toast` |

> **注记**：`round` 并非独立消息类型，而是随 `appearance`、`versions`、`report` 携带的布尔字段，迁移时不得虚构独立的 `{type:"round"}`。

### 7.2 `settings.html` 既有桥接映射

设置对象固定字段：`mode (0|1)`、`size ("WxH", 1120..7680 × 720..4320)`、`remember (bool)`、`language (0|1)`、`theme (0|1)`、`corners (0|1)`、`layout (0|1)`、`art (int >= 0)`、`shade (int 0..100)`，由宿主权威校验并保留原生 15 秒试用回滚机制。

| 方向 | 现网精确消息形状 | `bridge-v1` 映射动作名 |
|---|---|---|
| 页面 → 宿主 | `{type:"init"}` / `{type:"ready"}` / `{type:"draft", settings}` / `{type:"trial", settings}` / `{type:"apply", settings}` / `{type:"restore"}` / `{type:"leave"}` | `settings.init` / `settings.ready` / `settings.draft` / `settings.trial` / `settings.apply` / `settings.restore` / `settings.leave` |
| 宿主 → 页面 | `{type:"init", files, settings, draft, recovered}` / `{type:"language", language}` / `{type:"back"}` / `{type:"saved", settings}` / `{type:"restore"}` / `{type:"error", message}` | `settings.init` / `settings.language` / `settings.back` / `settings.saved` / `settings.restore` / `settings.error` |

### 7.3 双轨兼容、脱敏与双模式一致性要求（已裁决冻结）
1. **Web 端严禁消费旧版 `v2.2`**：Web 公开端只消费 `vdt-diff-v1`，永不消费桌面旧版 `warnerd-patch-diff-v2.2`。
2. **桌面兼容期与宿主出口强制脱敏**：桌面 `studio.html` 在独立迁移完成前保留 `warnerd-patch-diff-v2.2` 与上述既有消息形状（含裸 `{unit, old}`、`"rendered"`）的兼容期；但**宿主侧出口必须强制剥离 `sourceDir` 等本机路径与原始内部异常文本**，新桥统一映射为 `BridgeError` 脱敏结构，严禁依赖前端隐藏字段。
3. **`settings.language` 双模式统一**：宿主必须在**标准模式与 DPI 模式**均统一发出 `settings.language` 事件，消除条件编译分支差异。
4. **请求关联升级**：新桥请求/响应统一以 §4.1 顶层 `id` / `seq` 关联，宿主推送事件（`BridgeEvent`）保持顶层 `id: null` 并以顶层 `seq` 排序（必要时在 `payload` 中携带关联请求 `id`）；`reqId` **仅作为现网旧 `loading` 兼容消息的载荷字段保留**，不新增顶层 `reqId` 字段，防止 `studio.report` / `studio.rendered` 迟到响应覆盖新选择；旧消息无关联号时在兼容期内按原行为降级支持。
