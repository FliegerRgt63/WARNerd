# WARNO 卡组码双端编解码与黄金测试门禁契约 v1（`deck-codec-golden-v1`）

> **契约状态**：Phase 1 冻结候选终稿（已吸纳独立初审 P0/P1、真实 35 卡样本位流实测印证及架构终审批复，待三专业方同版确认及最终独立复核 `ACCEPTED` 后正式生效）  
> **契约标识**：`contractId: "deck-codec-golden-v1"` ｜ `schemaVersion: "1.0.0"` ｜ 位流协议：`CodeVersion = 3`  
> **关联契约**：[public-visibility-policy-v1.md](public-visibility-policy-v1.md) ｜ [bridge-v1.md](bridge-v1.md) ｜ [web-security-v1.md](web-security-v1.md) ｜ [public-unit-db-export-v1.md](public-unit-db-export-v1.md)

---

## 1. 目的与两层职责划分

本契约冻结 WARNO 卡组码（`CodeVersion = 3`）的二进制位流格式、C# ↔ JS 双端 100% 逐字符一致的编解码行为，以及不可抽样降级（Anti-Sampling Floor）的 ≥ 50 份真实公开卡组黄金测试门禁。编解码校验严格分两层，任一层失败均为原子拒绝，严禁返回部分卡组或静默修复：

1. **位流规范化层**：校验输入类型、长度上限、ASCII 空白清理、标准 Base64、位流布局、范围、最小位宽、尾标与 16-bit 零补齐；失败统一返回 `DECK_CODEC_INVALID`（超长返回 `PAYLOAD_TOO_LARGE`）。
2. **公开语义层**：将数值码映射到同版本 [public-unit-db-export-v1.md](public-unit-db-export-v1.md) 的公开 `codec-map.json` 与 `units.json`，校验 79 师白名单、可达卡池（含 FOB 建筑）、老练度档位、运输规则及 AP/槽位限制；任何未知/非公开/不合规组合统一返回 `POLICY_FAIL_CLOSED`。

---

## 2. 冻结位流格式（`CodeVersion = 3`）

### 2.1 基础位序与变长编码
- 所有多比特整数按 **MSB-first（大端位序）** 写入；字节内首位位于 bit 7（`0x80`）。
- 常量：`CodeVersion = 3`、`FieldLenBits = 5`。
- `BitLen(0) = 0`；正整数 `BitLen(v) = ⌊log2(v)⌋ + 1`（须以整数移位实现，禁止浮点对数）。
- 变长 `Field(v)`（非负整数）：先写 5 位无符号 `BitLen(v)`，再写 `v` 的低 `BitLen(v)` 位；`v = 0` 仅写 `00000`。规范形式必须是最短表示（无前导零过长编码）。
- `XpBits` 与 `UnitBits` 为直接 5 位无符号整数（非 `Field`）。

### 2.2 位流布局（已对照真实 35 卡 WARNO 样本实测印证）

| 顺序 | 字段 | 编码形式 | 约束 |
|---|---|---|---|
| 1 | `CodeVersion` | `Field(3)` → `00010 11`（7 位） | 必须严格为 `3` |
| 2 | `modded` | 固定 6 位：`len=00001` + `val=0` → `000010` | 必须严格为规范 `false`（**不是** 5 位 `00000`）；编码永不输出 `modded=true`，公开解码遇 `modded=true` 或非规范长度一律报 `DECK_CODEC_INVALID` |
| 3 | `DivisionCode` | `Field(dc)` | 非负整数，对应 `DeckSerializer` 师团 ID（偏移 `0`） |
| 4 | `NumberCards` | `Field(n)` | `1 <= n <= 200` |
| 5 | `XpBits` | 5 位无符号 | `1 <= XpBits <= 8`，且等于 `max(1, BitLen(maxVet))` |
| 6 | `UnitBits` | 5 位无符号 | `12 <= UnitBits <= 24`，且等于 `max(12, BitLen(maxUnit))` |
| 7 | `n` 张卡 | 每卡依次写入 `Vet (XpBits)`、`UnitCode (UnitBits)`、`TransportCode (UnitBits)` | 逐卡连续写入，不交错 |
| 8 | 尾部标记 | 固定 5 位 `00001` | 4 个 `0` 后接 1 个 `1` |
| 9 | 16-bit 补齐 | 末尾补 `0` 位至下一个 16 位边界 | 总字节数为偶数；所有补齐位必须严格为 `0` |

### 2.3 数值码、位宽公式与 Base64
- `DivisionCode` = `DeckSerializer` 师团 ID（无偏移）；
- `UnitCode` = `DeckSerializer` 单位 ID `+ 1`（`>= 1`，永不得为 `0`）；
- `TransportCode` = `0` 表示无运输；有运输时为运输单位 `DeckSerializer` ID `+ 1`；
- 设 `maxVet = max(card.vet)`，`maxUnit = max(all card.unitCode, card.transportCode)`：
  - `XpBits = max(1, BitLen(maxVet))`（要求 `maxVet <= 255`）；
  - `UnitBits = max(12, BitLen(maxUnit))`（要求 `maxUnit <= 2^24 - 1`）。
- 字节流采用标准 RFC 4648 Base64（`A-Z a-z 0-9 + /` 与 `=` 补齐），不含换行、空格或 URL-safe 字符。

---

## 3. 输入清洗、统一上限与解码顺序（已裁决冻结）

### 3.1 统一输入上限（对齐 `web-security-v1`）
1. 入参须为字符串；`null`、非字符串、空串或仅空白返回 `DECK_CODEC_INVALID`。
2. **原始输入上限**：原始长度（C# `string.Length` 与 JS `string.length` 统一按 UTF-16 码元计数）超过 **8,192** 立即返回 `PAYLOAD_TOO_LARGE`（先判长度再处理）。
3. **ASCII 空白清理**：仅剥离 4 类 ASCII 空白（`U+0020`、`U+0009`、`U+000A`、`U+000D`），禁止区域敏感的 `Trim`；清理后为空报 `DECK_CODEC_INVALID`。
4. **清理后上限**：清理后 Base64 长度超过 **2,048** 字符立即返回 `PAYLOAD_TOO_LARGE`（规范 v3 最长合法码 ≤ 1,880 字符）。
5. **标准 Base64 校验**：拒绝非 ASCII、URL-safe `-`/`_`、长度非 4 倍数、非法 `=` 位置、非规范 Base64 补位位。

### 3.2 严格解码顺序与 W1-06 实证修订条款（已裁决冻结）
1. 依次执行：输入/长度/ASCII 空白清理/Base64 校验 → 最短规范 `Field(3)` → 精确 `modded=000010` → 最短规范 `DivisionCode` / `NumberCards` → 范围与位宽校验 → 逐卡位流读取（拒绝 `UnitCode == 0`）→ 精确尾标 `00001` → 16-bit 偶数总字节与全零补齐 → 最小规范位宽核验 → 复核 `Encode(decoded) == cleanedInput` → 进入公开语义层（查 `codec-map.json` / `units.json`，校验 79 师与可达规则）。
2. **严格编码、严格解码 + W1-06 实证修订条款（架构终审裁决）**：
   - 双端 **Encode** 永久冻结为上述最小规范格式，保证 `C# Encode === JS Encode` 逐字符一致；
   - 双端 **Decode** 暂按上述严格规范化规则冻结；
   - **实证修订保护**：在 `W1-06` 接入 ≥ 50 份真实公开游戏客户端产出的卡组码时，若实证发现游戏本体（Eugen 客户端）存在某类合法的非最小位宽或尾部补齐变体，**必须**发起契约小版本修订并**双端同步放开**该明确变体，**严禁**单端悄悄放宽，亦**严禁**通过删减困难真实用例来凑过关。

### 3.3 错误码映射
仅使用 [bridge-v1.md](bridge-v1.md) §5 顶层错误码（可附封闭枚举脱敏 `reason` 供测试断言，严禁透传 `DeckCodec.LastError` 原始内部文本或本机路径）：
- `PAYLOAD_TOO_LARGE`：原始长度 > 8,192 或清理后 > 2,048；
- `DECK_CODEC_INVALID`：非字符串/空白、非法 Base64、错误版本、非规范 `modded`（含 `modded=true`）、非最短 `Field`、`NumberCards` 不在 `1..200`、位宽越界或非最小、截断、尾标非 `00001`、补齐非零或奇数字节、`UnitCode == 0`、重编码不一致；
- `POLICY_FAIL_CLOSED`：`DivisionCode` / `UnitCode` / 正 `TransportCode` 不在公开 `codec-map.json`、师团不在 79 师白名单、单位不可达该师团/槽位、老练度档位不可用、运输不在 `allowedTransports` 或违反 `withoutTransport`、超 AP/槽位/卡数限制、或 `codec-map.json` 与 `units.json` 策略指纹不自洽。

---

## 4. C# 与 JS 公共 DTO 模型

双端解码输出与编码输入采用结构等价的公共 DTO（实体 ID 遵循 `public-unit-db-export-v1` 的权威 `divisionId` 与 `Unit_<suffix>`）：

```json
{
  "codeVersion": 3,
  "modded": false,
  "divisionId": "<W79权威师团ID>",
  "divisionCode": 1,
  "numberCards": 2,
  "xpBits": 1,
  "unitBits": 12,
  "cards": [
    {
      "vet": 0,
      "unitId": "Unit_<公开稳定后缀>",
      "unitCode": 1,
      "transportId": null,
      "transportCode": 0
    }
  ]
}
```
- 无运输时 `transportId === null` 且 `transportCode === 0`（禁止 `""` 或 `"NONE"`）；有运输时 `transportId` 为非空公开 `unitId`。
- 前端 `DeckCodec` 仅从当前版本公开 `codec-map.json` / `units.json` 注入只读映射，禁止内置掩盖未知 ID 的兜底表。

---

## 5. Anti-Sampling Floor 黄金测试集门禁

> 本节为**不可抽样降级的硬性底线**，严禁以合成卡组替代真实卡组，严禁抽样或降低门槛。真实用例（`cases`）、负向用例（`negativeCases`）与合成位宽边界向量（`syntheticBoundaryCases`）必须分区分开统计。

### 5.1 黄金夹具结构与来源追溯
夹具文件携带完整公开顶层信封（`schemaVersion`、`audience: "public"`、`policyVersion`、三份公开策略 SHA-256、`datasetVersion`）。每条真实用例包含：`caseId`、`provenance: { kind: "published-public-deck", sourceRef, sourceRecordSha256 }`、`tags`、`divisionId`、`code`（清理 ASCII 空白后的真实公开卡组码）、`expected`（完整规范 DTO）。无公开来源追溯记录或由脚本伪造的条目不得计入真实集。

### 5.2 真实集数量与多样性硬门槛（全部同时满足）
1. **≥ 50 份去重真实公开卡组**：按清理后 `code` 与解码后 `(divisionId, numberCards, cards)` 双重去重，全部来自已发布 79 师。
2. 覆盖 **≥ 10 个不同已发布师团**、**≥ 5 个不同公开国家**，同时包含 **`NATO`** 与 **`PACT`**。
3. **运输多样性**：≥ 1 份全无运输、≥ 1 份全/含运输、≥ 1 份**同卡组混编**有运输与无运输、≥ 1 份经复核确认含空运载具（`airborneTransport`）；如覆盖含 FOB 建筑卡组优先纳入。
4. **老练度多样性**：≥ 1 份同卡组含 ≥ 2 种 `vet`；全真实集覆盖 ≥ 3 种 `vet` 档位。
5. **位宽与满编边界**：≥ 1 份真实用例 `unitBits >= 13`（真实高 ID 跨越 12 位下限，不可靠合成代替；24 位上限另在 `syntheticBoundaryCases` 独立验证）；≥ 1 份真实卡组经 `units.json` 重算 `usedAP / maxAP >= 0.9`（`nearFull`）。
6. 只增不减：修复夹具时严禁通过删除困难真实用例达标。

### 5.3 双端双向校验流程（全量逐条执行）
C# 与 JS 测试进程绑定同一份公开策略指纹、`units.json` 与 `codec-map.json`：
1. **双端编码逐字符一致**：`C# Encode(expected) === JS Encode(expected) === case.code`（严格字符串相等，禁止忽略大小写或重编码掩盖差异）；
2. **双端解码结构等价**：`C# Decode(code)` 与 `JS Decode(code)` 均与 `expected` 深度等价（严格区分数字与字符串、`null` 与 `0`、数组顺序）；
3. **双端往返一致**：两端各自 `Decode → Re-Encode` 逐字符等于原 `code`；
4. **交叉互操作**：`JS Decode(C# Encode)` 与 `C# Decode(JS Encode)` 均与 `expected` 深度等价；
5. **负向失败一致**：下述 12 类负向畸形码矩阵两端必须全部拒绝且返回**相同顶层错误码**与零数据输出。

### 5.4 负向畸形码必测矩阵（12 类全量，禁止抽样）
1. 空及空白（`""`、全空白、非字符串/`null`）→ `DECK_CODEC_INVALID`；
2. 非法 Base64（非法字符、URL-safe `-`/`_`、长度非 4 倍数、`=` 错位、非零补位位）→ `DECK_CODEC_INVALID`；
3. 超限输入（原始 > 8,192 或清理后 > 2,048）→ `PAYLOAD_TOO_LARGE`；
4. 错误版本（`0/1/2/4/31`、版本 `Field` 过宽）→ `DECK_CODEC_INVALID`；
5. 非规范 `modded`（`len=0`、`len=1,val=1`、`len=2,val=1`）→ `DECK_CODEC_INVALID`；
6. 非最短 `Field`（版本/师团/卡数含前导零过长编码）→ `DECK_CODEC_INVALID`；
7. 非法卡数（`NumberCards = 0`、`201`）→ `DECK_CODEC_INVALID`；
8. 越界或非最小位宽（`XpBits` 非 `1..8`、`UnitBits` 非 `12..24`、宽于公式最小值）→ `DECK_CODEC_INVALID`；
9. 逐字段截断（版本/`modded`/师团/卡数/位宽/卡字段/尾标任一边界少位）→ `DECK_CODEC_INVALID`；
10. 尾部脏数据（尾标非 `00001`、补齐位含 `1`、多余零/非零字节、奇数字节）→ `DECK_CODEC_INVALID`；
11. 保留码与未知码：`UnitCode = 0` → `DECK_CODEC_INVALID`；不在公开映射的合成 `DivisionCode` / `UnitCode` / 正 `TransportCode` → `POLICY_FAIL_CLOSED`（并断言未知运输码**不会**退化为无运输）；
12. 公开但不相容卡组（单位不属该师团卡池、运输不在允许列表、违反 `withoutTransport`、老练度不可用、超 AP/槽位/卡数）→ `POLICY_FAIL_CLOSED`。

---

## 6. 现行桌面实现差距备忘（供 `W1-06` 实施对齐）

只读核对 `dev/src/DeckCodec.cs` 与 `dev/src/UnitDeckWebPanel.cs` 后记录实施项（不代表现行代码已满足本冻结目标）：
1. 现行 C# `Decode` 尚未收紧 `NumberCards = 0`、`UnitBits < 12`、最小位宽、精确 `modded=000010`、尾标 `00001`、16-bit 零补齐及重编码一致校验；须在 `W1-06` 同步对齐公开适配层；
2. 现行 `DeckCodec.LastError` 可含内部技术描述，公开适配层须改为顶层错误码与脱敏固定文案；
3. 现行调用层需阻断未知运输码回落默认运输/空串的路径，统一改为原子 `POLICY_FAIL_CLOSED`；
4. ≥ 50 份可追溯真实公开卡组黄金夹具尚未采集，须在 `W1-06` 仅从纯公开来源收集、核验并通过独立复核后方可视为门禁达标。
