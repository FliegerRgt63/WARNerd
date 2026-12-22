# VDT V1.0.0 消费端兼容说明（`vdt-diff-v1`）

> **契约状态**：Phase 1 冻结候选终稿（已吸纳独立初审 P0/P1 及架构终审批复，待三专业方同版确认及最终独立复核 `ACCEPTED` 后正式生效）  
> **契约标识**：`contractId: "vdt-diff-v1"` ｜ 上游权威基线：`VersionDiffTool@V1.0.0`（`schemaVersion: "1.0.0"`）  
> **关联契约**：[public-visibility-policy-v1.md](public-visibility-policy-v1.md) ｜ [bridge-v1.md](bridge-v1.md) ｜ [web-security-v1.md](web-security-v1.md) ｜ [public-unit-db-export-v1.md](public-unit-db-export-v1.md) ｜ [deck-codec-golden-v1.md](deck-codec-golden-v1.md)

---

## 1. 定位与职责边界

1. **适用范围**：本契约规范 WARNerd 桌面端（离线单文件完整包）与 Web/移动端（静态分片按需加载）消费 **VersionDiffTool（VDT）V1.0.0 公开结构化差异数据**（Patch Notes）的权威来源锁定、语义约定、兼容策略、与公开可见性策略的闭环衔接及 Fail-Closed 拒绝规则。
2. **明确不代替完整单位库**：
   - VDT 仅产出**两个游戏版本之间存在差异（及直接受引用）的增量变更数据**，服务于 Patch Notes 对比展示；
   - **禁止**将 VDT 产物中的 `units`、`referencedUnits`、`dictionaries.unitIndex` 或 `divisionSummaries` 当作游戏全量单位库、全量师团目录或卡组编解码字典使用；完整单位库与编解码契约由 [public-unit-db-export-v1.md](public-unit-db-export-v1.md) 与 [deck-codec-golden-v1.md](deck-codec-golden-v1.md) 独立承担。
3. **双形态语义等价**：单文件完整包（`bundleType: "full"`）与静态分片包（`/split` 的 7 类文档）严格遵守同一 V1.0.0 权威契约，**完整包与分片包重组后语义等价**。消费端应通过统一只读适配层向五大视角屏蔽底层装载差异。
4. **Web 端唯一补丁格式**：Web 公开端只消费 VDT `vdt-diff-v1`，**永不**消费桌面旧版 `warnerd-patch-diff-v2.2`。

---

## 2. 冻结权威来源与版本锁定

1. **单一权威来源（严禁复制或分叉 Schema）**：
   - VDT 差异数据结构、字段类型、判别联合与合法枚举的唯一权威定义位于独立上游工程 `VersionDiffTool` 已正式冻结的 **V1.0.0 契约基线**；
   - **禁止**在 WARNerd 仓库内复制、摘抄重构或自行修改冻结 JSON Schema 副本；任何字段增删或语义调整均须走上游 VDT 正式版本化变更评审流程，不得静默改动。
2. **冻结权威文件逻辑标识与校验基线**（不包含任何本机绝对路径）：
   - **JSON Schema（Draft 2020-12，`schemaVersion: "1.0.0"`，`$id`: `https://warno-vdt.local/schemas/vdt-diff-v1.schema.json`）**
     - 逻辑上游引用：`VersionDiffTool@V1.0.0 :: docs/vdt-diff-v1.schema.json`
     - 完整 SHA-256（256 位、64 个十六进制字符）：`7126354b6bce7f5d4fcad2291c89ead4ff0404432ca80d852fa14d2656d3a59e`
   - **TypeScript 权威类型声明（`V1.0.0`）**
     - 逻辑上游引用：`VersionDiffTool@V1.0.0 :: docs/vdt-diff-v1.d.ts`
     - 完整 SHA-256（256 位、64 个十六进制字符）：`36e2298e664e06722ad4814d84b26b86e79e293baa56a06fd0a3c6a14f60fe91`
   - **Web 静态分片接入参考规范（`V1.0.0`）**
     - 逻辑上游引用：`VersionDiffTool@V1.0.0 :: docs/VDT-Web-Integration-Guide-V1.md`
     - 完整 SHA-256（256 位、64 个十六进制字符）：`d93d0e85762a0ec8efc36e0b90301a016e065b213b9790e09fe56b25509119e0`
3. **版本基线注记**：上游 VDT 已在不改变上述任何冻结契约文件及完整 SHA-256（256 位、64 个十六进制字符）的前提下完成单位阵营一致性专项缺陷修复；消费端联调与性能回归应以修复后的干净 79 师 / 750 单位虚构压测包为推荐基线。

---

## 3. Patch Notes 差异消费模型与版本兼容规则

### 3.1 文档类型（`bundleType`）与按需消费拓扑
消费端仅识别冻结 Schema 声明的 8 类顶层文档：
- **单文件完整包（1 类）**：`full`（桌面端离线对比或用户本地单包导入）。
- **静态分片包（7 类）**：`manifest`、`index`、`division`、`units_index`、`units_country`、`weapons`、`global_mechanics`（Web/移动端默认模式）。

静态分片模式下按以下顺序懒加载，避免首屏全量拉取：
1. **首屏引导（2 次请求）**：读取 `manifest` → 选定目标版本对 `pairId`（默认 `latestPairId`）→ 按 `pair.indexPath` 读取 `index`。首屏即具备统计概览、词典、`divisionSummaries`、`globalMechanicsSummary` 与 `tldr`（若启用），支持零额外请求全局检索。
2. **五大视角按需加载**：
   - **省流版（TLDR）**：随 `index.tldr` 首屏就绪；若以 `/no-tldr` 导出则 `tldr === null` 且 `pair.hasTldr === false`；
   - **师团视角**：首屏展示 `divisionSummaries`；展开单师时请求 `chunks.divisions[divisionId].path`（自包含 `division` 与 `referencedUnits`，单次请求闭环）；
   - **单位视角**：切入时请求 `chunks.unitsIndex.path`；展开国家/单位明细时按需请求对应 `units_country` 分片；
   - **武器视角**：切入时请求 `chunks.weapons.path`；
   - **全局机制视角**：首屏展示 `globalMechanicsSummary`；展开或切入时请求 `chunks.globalMechanics.path`。

### 3.2 路径解析与缓存兼容规则
- **禁止硬编码目录结构**：设 `BASE_URL` 为 `manifest.json` 所在目录，`index.json` 由 `pair.indexPath` 相对 `BASE_URL` 解析，其所在目录为 `PAIR_BASE_URL`；`index.json` 内的 `chunks.*`、`divisionSummaries[].chunkPath` 及 `units_index` 中的 `countries[].chunkPath` 均须相对 `PAIR_BASE_URL` 解析，并严格遵守 [web-security-v1.md](web-security-v1.md) §4 的相对路径白名单（长度 `≤ 128`、禁 `?`/`#`/`..`/`\`/外域）。
- **并发去重与缓存键**：按 `pairId + "::" + chunkPath` 缓存进行中的请求与已通过校验的文档对象；`manifest.json` 采用短缓存，其余带完整 SHA-256（256 位、64 个十六进制字符）的分片文件可按哈希长缓存。

### 3.3 SemVer 兼容规则（`schemaVersion`）
- 冻结基线为 `1.0.0`，主版本兼容窗口为 `1.x.y`（正则 `^1\.\d+\.\d+$`），与 [web-security-v1.md](web-security-v1.md) 及 [public-unit-db-export-v1.md](public-unit-db-export-v1.md) 保持一致。
- 遇到非 `1.x.y`（如 `0.9.0`、`2.0.0`、`"v1"`、缺失或非字符串）必须立即拒绝（`CONTRACT_VERSION_UNSUPPORTED`），不得降级猜测解析。
- 消费端在 V1 阶段不得依赖或臆造未在 V1.0.0 权威 Schema 中声明的私有字段。

---

## 4. 核心差异数据语义约定

1. **单侧缺失 `null` 与数值 `0` 严格区分**：
   - `oldValue === null && newValue !== null` 表示新增，`oldValue !== null && newValue === null` 表示移除，展示层渲染为缺失占位（如 `—`），**严禁**转为 `0`；
   - 数值 `0`（如 `MinimumRangeGRU: 0`、`ecm: 0`）为有效数值，必须原样显示。
2. **阵营语义分层与跨契约差异说明**：
   - 在已冻结的 VDT V1.0.0 中，`coalition` 值域为 `"NATO" | "PACT" | "UNKNOWN" | ""`（仅未登记国家默认阵营可为 `""`），展示层将 `"UNKNOWN"` 与 `""` 统一归入「其他 / Other」；
   - **三层阵营语义独立，禁止互相覆写**：单位级（`units[].coalition`、`referencedUnits[].coalition`、`dictionaries.unitIndex[uid].coalition` 及全部 `tldr.*` 单位条目）、国家级（`dictionaries.countries[cc].coalition`、`units_index.countries[].coalition`）、师团级（`divisions[].coalition`、`divisionSummaries[].coalition`）各自独立，**严禁**用国家或师团阵营覆盖单位 `coalition`；
   - **与 `public-unit-db-export-v1` 的合理差异**：冻结版 VDT V1.0.0 使用 `VdtCoalition`（含 `""`）与 `VdtLocalizedText = { zh: string, en: string }`，而 `public-unit-db-export-v1` 收紧为 `coalition: "NATO" | "PACT" | "UNKNOWN"` 且 `names: { zh: string | null, en: string | null }`。前端应分别按各自 Schema 校验，严禁混用同一严格校验器。
3. **增强/削弱判定（`impact`）由上游权威计算**：合法值为 `"buff" | "nerf" | "neutral" | "mixed"`（原子项为 `buff | nerf | neutral`）；消费端必须直接信任上游 `impact`，不得自行按数值大小覆写方向。
4. **判别联合、标准单位与多槽分布**：`PropertyDiff`、`WeaponParamDiff`、`DivRuleDiff` 必须按冻结 Schema 判别字段（`valueType` / `group` / `fieldKey`）分支处理；物理单位由 `unit` 字段提供；`slot_distribution` 含降序 `slots`、`total`、`slotCount`。
5. **全局机制完整不截断**：上游在 `global_mechanics`（及 `full.globalMechanics`）保证 `entries.length === totalEntries`、`truncatedCount === 0`，前端折叠/分页不得误判为截断。
6. **纯数据文本边界**：VDT JSON 中的所有文本、ID 与机制条目均视为不可信纯文本，须按 [web-security-v1.md](web-security-v1.md) §3 安全渲染。

---

## 5. 与 `public-visibility-policy-v1` 的闭环衔接及拒绝规则

### 5.1 公开可见性策略闭环（不修改冻结 V1.0.0 Schema）
上游冻结的 VDT V1.0.0 Schema 不包含 [public-visibility-policy-v1.md](public-visibility-policy-v1.md) 的三份公开策略哈希字段。为保持上游 V1.0.0 零改动同时严守 79 师公开白名单与零泄漏红线，建立以下三层闭环：
1. **发布前门禁**：所有拟部署至 Web 公开站点的 VDT 产物必须由上游公开模式导出，并在入库/发布前通过 CI `Strict` 安全与白名单扫描（验证仅含已发布 79 师与公开单位，零私有/未发布标识）。
2. **前端装载硬门禁**：前端消费任何 VDT 文档时必须强制校验 `audience === "public"`、主版本窗口 `^1\.\d+\.\d+$`、`sizeBytes` 与完整 SHA-256（256 位、64 个十六进制字符）。
3. **跨模块跳转白名单约束**：从 Patch Notes 向完整单位库/组卡器跳转（通过稳定 `unitId` / `divisionId`）时，目标视图严格受 `W79` 公开白名单与 `U_pub` 闭包约束，**严禁**渲染或外泄任何非白名单标签。

### 5.2 硬拒绝规则（Fail-Closed，统一映射到 `bridge-v1` 顶层错误码）

出现以下任一情况，消费端必须立即中止、禁止渲染、禁止写入缓存，并返回对应的 `bridge-v1` 顶层错误码：

| 编号 | 拒绝触发条件 | 映射顶层错误码 | 强制处理动作 |
|---|---|---|---|
| **R1** | `audience !== "public"`（缺失、非字符串或其他值） | `AUDIENCE_FORBIDDEN` | 立即中止加载与渲染，严禁缓存 |
| **R2** | `schemaVersion` 缺失、非字符串或不匹配 `^1\.\d+\.\d+$` | `CONTRACT_VERSION_UNSUPPORTED` | 立即中止，严禁降级解析 |
| **R3** | `bundleType` 缺失、不在 8 类合法枚举内或与请求预期不符 | `CONTRACT_SCHEMA_INVALID` | 拦截为协议错误，严禁缓存 |
| **R4** | `meta.generator !== "VersionDiffTool"` 或 `meta.comparisonScope !== "gameplay_core"`（`manifest` 校验顶层 `generator === "VersionDiffTool"`） | `CONTRACT_SCHEMA_INVALID` | 视为非权威载荷立即拒绝 |
| **R5** | 完整性失配：响应实际字节数与 `indexSizeBytes` / `sizeBytes` 不符，或响应字节的完整 SHA-256（256 位、64 个十六进制字符）与清单 `indexSha256` / `sha256` 不符 | `INTEGRITY_SIZE_MISMATCH` / `INTEGRITY_HASH_MISMATCH` | **立即 Fail-Closed**，清除对应缓存，**严禁**自动拼接 `?` 查询串重试（由用户手动触发重载；若未来经评审允许 1 次重试，仅限 `fetch(..., { cache: "reload" })` 且绝不带查询串，重试失配仍硬拒绝） |
| **R6** | 分片路径越界或非法 URL（含协议前缀、`//`、`..`、`.`、`\`、`?`、`#`、`%`、控制字符、超 128 字符或相对解析超出根前缀） | `ORIGIN_REJECTED` / `URL_SCHEME_BLOCKED` | 发起请求前直接拒绝 |
| **R7** | 跨版本对混用：同一 `pairId` 下分片 `meta.fromVersion` / `meta.toVersion` 与当前 `index.meta` 不一致 | `CONTRACT_SCHEMA_INVALID` | 判定版本错配，硬拒绝并清缓存 |
| **R8** | 非法 JSON、含原型污染键（`__proto__` / `constructor` / `prototype`）或核心枚举/必填根字段违背 | `JSON_PARSE_ERROR` / `CONTRACT_SCHEMA_INVALID` | 拒绝文档，禁止写入缓存 |

### 5.3 可恢复异常与局部降级规则（不阻断主界面）

| 场景 | 检测条件 | 标准降级行为 |
|---|---|---|
| **单分片网络/读取失败** | `fetch` 超时、断网或 HTTP 状态码 `>= 400` | 仅在当前展开的师团卡、国家组或视角槽内展示「加载失败，点击重试」，不影响首屏与其他已加载视角，且不缓存失败状态 |
| **未启用 TLDR** | `index.tldr === null` 或 `pair.hasTldr === false` | 隐藏/提示无省流摘要，默认激活「师团」视角 |
| **空版本对 / 零改动视角** | `manifest.pairs.length === 0` / `latestPairId === null` 或某视角为空 | 展示空态提示，不向不存在的分片发请求 |
| **缺失图标或图片加载失败** | `emblemKey === null`、`flagKey === null` 或 `onerror` | 降级显示国家/阵营文字徽章占位 |
| **词典索引偶发未命中** | `dictionaries.unitIndex[uid]` 或 `divisionSummaryMap.get(divId)` 为 `undefined` | **仅限已通过 `audience === "public"` 与公开白名单的 ID** 才允许回退显示原始稳定 ID，禁止抛空引用异常，严禁渲染未发布 ID |
| **跨模块跳转至已移除单位** | 从 Patch Notes 点击 `removed` / `removed_from_game` 单位跳转完整单位库 | 提示「该单位已在新版本中移除，完整单位库无当前条目」，而非报系统异常 |
