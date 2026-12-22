# 公开单位库静态导出契约 v1（`public-unit-db-export-v1`）

> **契约状态**：Phase 1 冻结候选终稿（已吸纳独立初审 P0/P1 及架构终审批复，待三专业方同版确认及最终独立复核 `ACCEPTED` 后正式生效）  
> **契约标识**：`contractId: "public-unit-db-export-v1"` ｜ `schemaVersion: "1.0.0"`  
> **关联契约**：[public-visibility-policy-v1.md](public-visibility-policy-v1.md) ｜ [bridge-v1.md](bridge-v1.md) ｜ [web-security-v1.md](web-security-v1.md) ｜ [vdt-diff-v1.md](vdt-diff-v1.md) ｜ [deck-codec-golden-v1.md](deck-codec-golden-v1.md)

---

## 1. 目的、边界与版本

本契约规范无头公开数据导出 CLI 为 Web 版及未来共享前端生成的三份静态公开产物：
- `manifest.json`：版本索引、公开策略三指纹绑定、文件完整性清单与实体统计；
- `units.json`：79 个已发布师团及其可达公开单位（含可达运输与 FOB 建筑）、武器、弹药、导弹与组卡规则的完整静态公开数据；
- `codec-map.json`：面向前端 `DeckCodec` 的公开编解码映射。

### 1.1 范围边界
1. 仅允许正式公开模式；开发/测试覆盖、私有映射、未发布名称表与内部诊断严禁进入输入或输出链路。
2. 仅以 [public-visibility-policy-v1.md](public-visibility-policy-v1.md) 的三份公开策略原始字节为白名单与名称权威来源。
3. 严禁输出任何本机绝对路径、盘符、父目录回溯、临时目录、调用栈、原始异常文本、内部规则正文或未发布标识。
4. 导出产物必须由 CLI 在隔离目录完整生成并校验后原子发布；任一校验失败不得留下半套文件。

---

## 2. 公共顶层信封与版本兼容

三份产物根对象均必须包含以下字段：

| 字段 | 类型 | 约束 |
|---|---|---|
| `schemaVersion` | string | `"1.0.0"`；消费者接受主版本窗口 `^1\.\d+\.\d+$`，否则报 `CONTRACT_VERSION_UNSUPPORTED` |
| `audience` | string | 必须严格等于 `"public"`；否则报 `AUDIENCE_FORBIDDEN` |
| `policyVersion` | string | 必须严格等于 `"public-visibility-policy-v1"`；否则报 `POLICY_FAIL_CLOSED` |
| `publicPolicyJsonSha256` | string | `data/public/released-divisions.json` 原始字节的完整 SHA-256（64 位小写十六进制） |
| `publicPolicyZhSha256` | string | `data/public/division-names.csv` 原始字节的完整 SHA-256（64 位小写十六进制） |
| `publicPolicyEnSha256` | string | `data/public/division-en-names.csv` 原始字节的完整 SHA-256（64 位小写十六进制） |
| `datasetVersion` | string | 公开安全版本标签，匹配 `^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$`，不得直接由本机目录名派生 |

- 三份策略摘要必须对**原始文件字节**计算，不得重格式化 JSON 或重编码 CSV。
- 生产者 `1.0.0` 不得输出未在本契约声明的私有字段；同主版本内新增可选字段可被旧消费者忽略，但不得用于权限、路径、展示或覆盖已知必需字段；删除字段、修改枚举或改变布局须升主版本。

---

## 3. 通用数据类型、路径、排序与错误语义

### 3.1 路径、完整性与编码
- 相对路径字段统一定名 `path`，为相对于 `manifest.json` 所在目录的同源相对路径：仅允许 `/` 分隔；禁止前导 `/`、`..`、`.`、反斜杠、盘符、协议前缀、`?`、`#`、`%` 及控制字符；匹配 `^[A-Za-z0-9][A-Za-z0-9._/-]*\.json$` 且长度 **`≤ 128`**。
- 字节数字段统一定名 `sizeBytes`（非负安全整数，等于文件实际 UTF-8 字节数）；哈希字段统一定名 `sha256`（`^[0-9a-f]{64}$`，覆盖完整原始文件字节）。
- 产物必须为严格 UTF-8 无 BOM、LF 换行、无重复键、无 `NaN`/`Infinity`、不含原型污染键（`__proto__` / `constructor` / `prototype`）。
- 所有顶层数组及 ID 列表按 **Unicode 码位/序数比较**确定性排序，不依赖系统区域设置。
- 类型为 `T | null` 的字段键必须存在，缺失时显式输出 `null`。

### 3.2 `null`、`0`、空串与空数组
- `null`：来源缺失、未知或不适用（禁止用 `0`、`""` 或 `"UNKNOWN"` 冒充缺失）；
- `0`：真实测得的零值、零价格、零数量或无运输保留码（禁止解释为缺失）；
- `""`：非空字符串字段中的非法值（禁止用作缺失占位）；
- `[]`：明确确认无成员；`false`：明确为否。

### 3.3 统一顶层错误码与失败输出
复用 [bridge-v1.md](bridge-v1.md) §5 唯一顶层错误码（`POLICY_FAIL_CLOSED`、`CONTRACT_VERSION_UNSUPPORTED`、`CONTRACT_SCHEMA_INVALID`、`AUDIENCE_FORBIDDEN`、`INTEGRITY_HASH_MISMATCH`、`INTEGRITY_SIZE_MISMATCH`、`PAYLOAD_TOO_LARGE`）。
- 校验顺序：存在/可读与大小 → 版本与结构 → 策略绑定与可达闭包 → 哈希；大小与哈希同时失配时报告 `INTEGRITY_SIZE_MISMATCH`。
- CLI 失败必须返回非零退出码（建议：结构/版本 `2`，策略/受众 `3`，完整性 `4`，超限 `5`），标准错误仅输出固定脱敏 JSON 对象（如 `{"ok":false,"error":{"code":"POLICY_FAIL_CLOSED","message":"公开策略校验失败"}}`），不得输出原始异常、堆栈或本机路径。

---

## 4. `manifest.json`

```json
{
  "schemaVersion": "1.0.0",
  "audience": "public",
  "policyVersion": "public-visibility-policy-v1",
  "publicPolicyJsonSha256": "<64hex>",
  "publicPolicyZhSha256": "<64hex>",
  "publicPolicyEnSha256": "<64hex>",
  "datasetVersion": "public-dataset-001",
  "generatedAtUtc": "2026-12-22T00:00:00Z",
  "files": [
    { "path": "codec-map.json", "sizeBytes": 0, "sha256": "<64hex>" },
    { "path": "units.json", "sizeBytes": 0, "sha256": "<64hex>" }
  ],
  "counts": {
    "releasedDlcCount": 16,
    "releasedDivisionCount": 79,
    "dlcCount": 16,
    "divisionCount": 79,
    "unitCount": 0,
    "weaponMountCount": 0,
    "ammunitionCount": 0,
    "missileCount": 0
  }
}
```

- `generatedAtUtc`：RFC 3339 UTC（`YYYY-MM-DDTHH:mm:ssZ`），不含本机时区；测试构建允许注入固定 UTC 时钟以实现字节级可复现。
- `files`：v1 固定恰含 `codec-map.json` 与 `units.json` 两项（按 `path` 升序，不含 `manifest.json` 自身）。
- 计数强约束：`releasedDlcCount == dlcCount == 16`；`releasedDivisionCount == 79`；全量公开导出验收 `divisionCount == units.json.divisions.length == codec-map.json.divisions.length == 79`（结构下限 1，硬上限 79）；`unitCount == units.json.units.length == codec-map.json.units.length`；`weaponMountCount == Σ units[].weapons.length`；`ammunitionCount == units.json.ammunition.length`；`missileCount == units.json.missiles.length`。

---

## 5. `units.json`

顶层数组全部必填且按各自稳定 ID 升序排列：`dlcs[]`、`divisions[]`、`units[]`、`ammunition[]`、`missiles[]`。

### 5.1 稳定实体 ID 权威映射（跨契约冻结）
1. **稳定 `unitId`**：统一冻结为 **`"Unit_" + <DeckSerializer 后缀>`**（与游戏 `Descriptor_Unit_<X>` 形成确定性一一双射，与 VDT V1.0.0 的 `unitId` 100% 同源；FOB 建筑描述符按公开稳定标识收录并在 `codec-map.json` 中建立唯一映射）。导出器在导出阶段一次性完成确定性转换，**前端严禁自行剥离或拼接 `Unit_` 前缀**。
2. **稳定 `divisionId`**：唯一权威键为 `data/public/released-divisions.json` 中的 79 个已发布师团 ID（与 VDT V1.0.0 一致）。历史上游戏 NDF 与公开表之间极少数已知拼写差（如 `RFA_TerrKdo_Sud_multi` → `RFA_TerrKo_Sud_multi`）必须由导出器内置**显式精确白名单映射表**处理，严禁模糊匹配。

### 5.2 公共子对象与跨契约差异说明
- **`names`**：`{ "zh": string | null, "en": string | null }`。两键必填、禁止 `""`；师团 `zh` 必填非空（取自公开中文策略表），单位至少一语非空；真实缺译文时输出 `null`，不得用 ID 或对方语言冒充译文，前端仅做表现层回退。
- **`coalition` 与 `country`**：`coalition` 必填且严格枚举 `"NATO" | "PACT" | "UNKNOWN"`（禁止 `""`）；`country` 为非空国家码或 `null`；二者独立，未知映射到 `"UNKNOWN"`，不隐式猜测阵营。
- **与 `vdt-diff-v1` 差异注记**：上游冻结的 VDT V1.0.0 允许国家默认阵营 `""` 且 `VdtLocalizedText` 为双非空串；本契约采用更严格的新建 Schema（禁 `""`、缺译文显式 `null`），前端校验层须区分两套契约，不可混用同一严格校验器。

### 5.3 `dlcs[]` 与 `divisions[]`
- `dlcs[]`：恰为 16 个已发布 DLC（`dlcId`、`names.zh`、`names.en` 均非空）。
- `divisions[]`：`divisionId`、`dlcId`（引用 `dlcs[]`）、`names`、`country`、`coalition`、`maxAP`（正整数，现行 `50`，数据驱动不硬编码）、`slots[]`。
- `slots[]`：`slot`（`Logistic | Infantry | Tanks | Recons | Art | DCA | Helis | Planes | Defense`）、`costs`（非空非负整数数组，`costs[i]` 为第 `i+1` 张卡 AP 费用）、`pool[]`（按 `unitId` 升序唯一）。
- `pool[]` 组卡规则项：
  - `unitId`（必填，引用 `units[]`）、`unitPrice`（非负整数）、`maxCards`（`integer | null`，区分未知 `null` 与已知 `0`）、`baseQuantity`（非负整数）；
  - `xpMultipliers`（`number[]`，长度 `1..8`，有限非负，`0` 表示该档不可用）；
  - `quantityByVet`（`integer[]`，与 `xpMultipliers` 等长，由 C# 导出器按现网 `MidpointRounding.AwayFromZero` 预计算作为双端唯一权威整数值，不可用档为 `0`）；
  - `withoutTransport`（`boolean`）、`allowedTransports[]`（按 `transportId` 升序唯一，项为 `{ transportId, transportPrice }`）。
  - **运输合法性**：`TransportCode == 0` 仅在 `withoutTransport === true` 或 `allowedTransports` 为空时合法；有可选运输且 `withoutTransport === false` 时必须选择列表内载具，前端禁止静默补默认运输。

### 5.4 `units[]` 单位静态属性（已修正源码字段语义与 FOB 归属）
每项包含：`unitId`、`names`、`country`、`coalition`、`slot`（槽位枚举或 `null`）、`dlcIds`（已发布 DLC 子集）、`isTransportOnly`（`boolean`）、`isBuilding`（`boolean`，标识经 `W79` 可达的 FOB 等建筑描述符，源自 `Gfx/BuildingDescriptors.ndf`）、`attributes`、`specialties`（`string[]`）、`skills`（`string[]`）、`experienceProfileId`（`string | null`）、`weapons[]`（保持公开挂架顺序）。

- **`attributes` 固定键（与现网源码 100% 对齐）**：
  - **四向装甲（结构化复合对象，严禁退化为标量数字）**：`armorFront`、`armorSides`、`armorRear`、`armorTop`，类型均为 **`{ "family": string, "index": integer } | null`**（对齐现网 `Family:Index` 及 VDT `VdtArmorValue`，完整保留步兵/轻甲/重甲/飞机等防护族语义）；
  - **布尔属性**：`era`（**`boolean | null`**，爆炸反应装甲）、`aaRadar`（**`boolean`**，防空雷达标识）；
  - **字符串属性**：`bombMode`（`string | null`）；
  - **数值属性（`number | null`，`price` 为 `integer | null`）**：`price`、`hp`、`speed`、`roadSpeed`、`fuelCapacity`、`fuelMoveDuration`、`concealment`、`deployTime`、`packTime`、`supplyCapacity`、`dangerousness`、`ecm`、`visionStandard`、`visionLow`、`visionHigh`、`opticStandard`、`opticLow`、`opticHigh`、`opticAntiRadar`、`altGRU`、`planeSpeed`、`agilityGRU`、`flyAltGRU`、`nearGroundAltGRU`、`bombDist`、`bombTime`。

- **`weapons[]` 挂架对象（已修正齐射次数与伤害族可空性）**：

| 字段 | 类型 | 说明 |
|---|---|---|
| `mountIndex` | integer | 从 `0` 起单位内连续唯一，保持原始挂架顺序 |
| `weaponId` | string | 与 VDT V1.0.0 对齐的稳定公开武器标识 |
| `ammunitionId` | string | 必填，引用 `ammunition[].ammunitionId` |
| `missileId` | string \| null | 非导弹为 `null`；导弹须引用 `missiles[].missileId` |
| `weaponCount` | integer | `>= 1` |
| `salvoCount` | number \| null | **无量纲齐射次数 / 弹药基数**（对应源码 `Salves`；齐射间隔秒数见弹药表 `TimeBetweenTwoSalvos`） |
| `roundsPerSalvo` | number \| null | 单次齐射显示弹药数；`0` 为真实零，未知为 `null` |
| `totalRounds` | number \| null | `salvoCount × roundsPerSalvo` 公开导出值；任一乘数缺失为 `null` |
| `caliber` / `type` | string \| null | 公开口径与类别文本；未知 `null` |
| `traits` | string[] \| null | `null` 表示未取得，`[]` 表示明确无标签 |
| `damageFamily` | string \| null | 公开伤害族标识；辅助/非穿甲挂架可为 `null` |
| `damageFamilyIndex` | integer \| null | 公开伤害族索引；**来源缺失（如烟雾弹等辅助挂架）时输出 `null`**，不得伪造 `0` 且不得因辅助挂架缺该值而误杀整次公开导出 |
| `decayTableId` | string \| null | 公开穿深衰减表 ID |
| `penetration` | number \| null | 公开穿深值；未知 `null`，明确零保留 `0` |

### 5.5 `ammunition[]`（23 个固定参数键）与 `missiles[]`
- **`ammunition[]`**：每项含唯一 `ammunitionId` 与 `parameters`（23 个固定键全部存在，值均为 `number | null`）：
  - 20 个核心键：`PhysicalDamages`、`SuppressDamages`、`Idling`、`Moving`、`MinimumRangeGRU`、`MaximumRangeGRU`、`MinimumRangeHelicopterGRU`、`MaximumRangeHelicopterGRU`、`MinimumRangeAirplaneGRU`、`MaximumRangeAirplaneGRU`、`MinimumRangeProjectileGRU`、`MaximumRangeProjectileGRU`、`TimeBetweenTwoShots`、`TimeBetweenTwoSalvos`、`AimingTime`、`MaxSuccessiveHitCount`、`ShotsCountPerSalvo`、`RadiusSplashPhysicalDamagesGRU`、`ProjectileSpeedGRU`、`SupplyCost`；
  - 3 个现网散布与压制溅射键（对齐 `CacheIO.cs`）：`RadiusSplashSuppressDamagesGRU`、`DispersionAtMinRangeGRU`、`DispersionAtMaxRangeGRU`。
- **`missiles[]`**：每项含唯一 `missileId` 及 `defaultSpeed`、`defaultAcceleration`、`ascentSpeed`、`ascentAcceleration`、`terminalSpeed`、`terminalAcceleration`、`cruiseAltitude`、`terminalStartDistance`（均 `number | null`）和 `stressCapacity`（`"low" | "mid" | "high" | null`）。
- 仅收录被公开可达单位挂架实际引用的弹药与导弹，禁止悬空引用。

---

## 6. `codec-map.json`

```json
{
  "schemaVersion": "1.0.0",
  "audience": "public",
  "policyVersion": "public-visibility-policy-v1",
  "publicPolicyJsonSha256": "<64hex>",
  "publicPolicyZhSha256": "<64hex>",
  "publicPolicyEnSha256": "<64hex>",
  "datasetVersion": "public-dataset-001",
  "specialCodes": {
    "divisionCodeOffset": 0,
    "unitCodeOffset": 1,
    "noTransportCode": 0
  },
  "divisions": [{ "code": 1, "divisionId": "..." }],
  "units": [{ "code": 1, "unitId": "Unit_..." }]
}
```
- `specialCodes` 在 1.x 内固定为 `{ 0, 1, 0 }`，消费者必须核验。
- `divisions` 恰为 79 个已发布师团（与 `units.json` 的 `divisions[]` ID 集合完全一致），`code` 无偏移；`units` 包含全部公开可达单位（含可达运输与 FOB 建筑，与 `units.json` 的 `units[]` ID 集合完全一致），`code == DeckSerializerId + 1`（`1 <= code <= 2^24 - 1`）。
- `TransportCode` 复用 `units` 映射，`0` 永不映射实体；映射冲突或必需实体缺映射则整次导出 `POLICY_FAIL_CLOSED`。
- 前端解码遇未知/非公开数值码、或 `codec-map.json` 与 `units.json` 的策略指纹/`datasetVersion` 不自洽时，必须原子拒绝并返回 `POLICY_FAIL_CLOSED`。

---

## 7. 79 师公开白名单与 Fail-Closed 投影流水线

令 `W79` = 公开策略 `releasedDivisions[].id`（基数严格等于 `79`），`D16` = 16 个 `releasedDlcs[].id`。  
公开可达单位闭包 `U_pub` 严格定义为以下三者的并集：
1. `d ∈ W79` 公开槽位池中的全部可组卡常规单位 `unitId`；
2. `d ∈ W79` 公开槽位池中引用的可组卡 FOB 建筑描述符（源自 `Gfx/BuildingDescriptors.ndf`）；
3. 上述师团规则 `allowedTransports` 中实际引用且可解析的公开运输载具 `unitId`。

**强制投影流水线**：
1. 读取并校验三份公开策略原始字节与 SHA-256；任一失败即 `POLICY_FAIL_CLOSED`。
2. 仅从正式公开源构建索引，禁止任何开发/私有覆盖。
3. 以 `W79` 构建 79 师全集；任一师团缺失规则或出现非白名单师团即 `POLICY_FAIL_CLOSED`。
4. 正向计算 `U_pub` 及可达弹药/导弹闭包，绝不导出未发布师团独享单位或未引用实体。
5. 写出前执行正向白名单投影 + 负向泄漏断言（检查非白名单 ID、未发布 DLC 标签、本机路径与内部诊断键）；命中即整次失败，严禁静默删改继续。
6. 仅由最终投影后的内存对象计算计数、序列化、重算 `sizeBytes` 与 `sha256` 并复验引用闭环，全部通过后整包原子发布。

### 7.1 体积上限与单文件边界（已裁决冻结）
- v1 固定为单文件 `units.json`，冻结静态产物上限：**`manifest.json ≤ 1 MiB`**、**`codec-map.json ≤ 4 MiB`**、**`units.json ≤ 32 MiB`**（超出即报 `PAYLOAD_TOO_LARGE` 且不发布半套）。该上限针对静态托管产物，独立于 [web-security-v1.md](web-security-v1.md) 浏览器本地导入的 `20 MiB` 上限。
- 未来若实测公开数据逼近 32 MiB，须通过新主/次契约版本正式评审分片模型，不得在 v1 中私自输出未声明分片。
