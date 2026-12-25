# W1-06A｜DeckCodec 严格公开适配引擎与双端对拍底座

本目录只实现 `W1-06A` 授权范围内的工作，不修改桌面业务源码、冻结契约或已合入的公开导出器。全部实测导出 JSON、编译产物、日志与报告只写入被 `.gitignore` 忽略的 `dev/out/runs/...`，不得提交进 Git。

## 1. 一键验证

```bat
dev\tools\deck-codec-golden\run-w106a-verify.bat
```

脚本先编译并调用已合入的 `dev/tools/public-export/`，从纯公开的 `20261221v1_Stable` 现场物化快照并导出公开 `manifest.json` / `units.json` / `codec-map.json`；然后进行：

1. `csc.exe /nologo /target:exe /warn:4 /codepage:65001` 编译严格 CLI 与自检程序，均要求 0 error / 0 warning；
2. C# 严格引擎自检：12 类负向矩阵、合成位宽边界、`dev/src/Program.cs` 既有真实 35 卡样本的位流/往返/公开语义检查；
3. 公开策略绑定篡改自检：三指纹、`datasetVersion`、`specialCodes`、文件哈希/大小、结构计数与缺失包均 Fail-Closed；
4. 筛选器自检：文本/JSON 输入、公开校验、双重去重、7 项多样性门槛与缺口报告、候选夹具输出、拒绝原因计数；
5. Node+C# 对拍自检：基线 5 项检查全绿，并对 5 种单端偏差做反证，每种偏差必须使 runner 以退出码 1 失败。

退出码 `0` 表示本次 `W1-06A` 验证全部通过；`1` 表示断言失败；其它非零表示参数/运行环境错误。标准输出会给出 `W1_06A_VERIFY=PASS`、汇总统计以及 `verify_log=dev/out/runs/.../verify.log`，完整原始日志与逐项 JSON 报告就在该运行目录。

公开 Stable 目录默认为仓库根下的 `..\SteamLibrary\steamapps\common\WARNO\Mods\20261221v1_Stable`，可用 `WARNERD_PUBLIC_STABLE_DIR` 指向同名纯公开目录。本工具从不读取 `ModData\base.zip`、旧 `WARNO\Mods\WARNerd`、任何 `_VIP`/未发布目录，也不读取共享 `/cache`。

## 2. C# 严格引擎

实现文件：

- `DeckCodecEngine.cs`：严格位流、公开策略加载/绑定、标准 DTO、语义 AP/槽位规则与封闭错误码；
- `DeckCodecCli.cs`：`decode` / `encode` / `bitstream-decode` / `screen` / `rpc`；
- `DeckScreener.cs`：正式服卡组筛选器与候选夹具输出；
- `tests/DeckCodecTests.cs`：独立位构造器、负向矩阵、合成边界、真实 35 卡样本与证据报告。

只读复用 `dev/tools/public-export/PublicExportJson.cs` 中已有的严格 JSON 解析器/哈希工具，不修改该文件。`.NET Framework 4.8` 的 `csc.exe`（C# 5 兼容写法）编译。

### 2.1 两层原子校验

- 位流层：仅接受字符串；原始 UTF-16 长度 `> 8192` 先返回 `PAYLOAD_TOO_LARGE`；仅清理 `0x20/0x09/0x0A/0x0D`；清理后空串 `DECK_CODEC_INVALID`、`> 2048` `PAYLOAD_TOO_LARGE`；严格 RFC 4648 Base64（拒绝非规范补位位、URL-safe、非法 `=`）；最短规范 `Field(3)`；精确 6 位 `modded=000010`；最短规范 `DivisionCode` 与 `NumberCards (1..200)`；`XpBits (1..8)`、`UnitBits (12..24)`；拒绝 `UnitCode==0`；精确 5 位尾标 `00001`；16-bit 偶数总字节、全零补齐；最小位宽 `max(1,BitLen(maxVet))` / `max(12,BitLen(maxUnit))`；最后复核 `Encode(decoded)==cleaned`。
- 公开语义层：先加载并校验同一套公开三件套，再解析 DTO。`manifest.json` 的 79 师/16 DLC/计数/文件大小与哈希、策略三指纹、`policyVersion`、`audience:"public"`、`datasetVersion`、`schemaVersion` 主版本窗口、`specialCodes={0,1,0}` 均需一致；`codec-map.json` 与 `units.json` 的师团/单位集合须一致且唯一。任何绑定/结构异常均在返回数据前原子返回 `POLICY_FAIL_CLOSED`。
- 语义规则：79 师白名单、单位属于该师团对应槽位卡池（含 FOB 建筑）、`quantityByVet[vet] > 0` 才可用、无运输仅在 `withoutTransport===true` 或允许列表为空时合法、正运输必须在该卡 `allowedTransports` 内、单卡 `maxCards`（`null` 表示无上限，数值按上限计数）、各槽位 `costs.Length` 容量、逐卡累加 `costs[used]` 不得超过 `maxAP`。任一失败返回 `POLICY_FAIL_CLOSED`。
- 未知正运输码先查公开 `codec-map.json`，不存在即 `POLICY_FAIL_CLOSED/TRANSPORT_UNKNOWN`，不会退化为 `transportId:null` 或 `transportCode:0`。任何失败均不输出部分 DTO。

顶层错误码只有 `DECK_CODEC_INVALID` / `PAYLOAD_TOO_LARGE` / `POLICY_FAIL_CLOSED`，可附封闭枚举 `reason` 与固定脱敏 `message`。CLI 失败时标准输出为空、标准错误仅为固定 JSON，不输出原始异常或本机路径。

### 2.2 标准 DTO

`decode` 与 `encode` 输入输出均使用契约 §4 的字段集合，字段顺序固定：

```json
{
  "codeVersion": 3,
  "modded": false,
  "divisionId": "RDA_Rugen_Gruppierung",
  "divisionCode": 300,
  "numberCards": 1,
  "xpBits": 1,
  "unitBits": 13,
  "cards": [
    { "vet": 0, "unitId": "Unit_...", "unitCode": 1, "transportId": null, "transportCode": 0 }
  ]
}
```

无运输严格为 `transportId:null` + `transportCode:0`。`encode` 只输出最小规范位宽与规范 Base64，不接受缺失/多余 DTO 字段、非最短位宽或未映射 ID。

### 2.3 直接 CLI

```text
DeckCodecCli.exe decode --bundle <public-bundle-dir> --code <base64> [or stdin]
DeckCodecCli.exe encode --bundle <public-bundle-dir> --dto <json> | --dto-file <file> | stdin
DeckCodecCli.exe bitstream-decode --code <base64>
DeckCodecCli.exe screen --bundle <public-bundle-dir> --input <text-or-json-file|-> [--source-ref <public-ref>] [--out <candidate-json>] [--report <report-json>]
DeckCodecCli.exe rpc --bundle <public-bundle-dir>
```

成功输出 `{"ok":true,"data":...}`。`decode` 的 data 是标准 DTO；`encode` 的 data 是规范卡组字符串。退出码：成功 `0`；`DECK_CODEC_INVALID` `2`；`POLICY_FAIL_CLOSED` `3`；`PAYLOAD_TOO_LARGE` `5`。

`rpc` 从 stdin 读一个 JSON 请求（或请求数组，用于批量自检）：

```json
{ "op": "decode", "code": "..." }
{ "op": "encode", "dto": { } }
{ "op": "bitstreamDecode", "code": "..." }
```

每条返回 `{"ok":true,"data":...}` 或 `{"ok":false,"error":{"code":"...","reason":"...","message":"..."}}`，批量请求不会因某条业务拒绝而丢失其它条结果。策略包加载失败属于进程级 Fail-Closed（非零退出、stderr 固定错误 JSON）。

## 3. 正式服筛选器 `screen`

- **输入发现**：文本输入逐行识别原始码与带标签的 Base64 token；JSON 输入递归访问每个字符串值，若对象含 `code` / `deckCode` / `deck_code` 且值为字符串，则只把该值视为一条记录，并读取其 `sourceRef` / `sourceRecordSha256` 或 `provenance`（仅 `kind:"published-public-deck"`）元数据。`null`、数字、布尔、非码字段不会被误当卡组。
- **过滤**：每一条独立经过上述严格位流层 + 正式服公开语义层。任何未发布/非公开/不可达/规则不兼容卡组自动剔除。报告仅含顶层错误码与封闭 `reason` 的计数，不回显原始码与敏感内容。
- **双重去重**：按清理 ASCII 空白后的 `code` 与解码结构 `(divisionId, numberCards, cards)` 两个集合同时去重；报告分别记录 `duplicateCode` / `duplicateStructure`。
- **多样性门槛**：报告固定输出 7 个 gate，并在 `metrics` 给出完整计数：
  1. `deduplicatedDecks >= 50`；
  2. `distinctDivisions >= 10`；
  3. `distinctCountries >= 5`；
  4. `coalitionCoverage`：同时含 `NATO` 与 `PACT`；
  5. `transportDiversity`：至少 1 份全无运输、1 份含运输、1 份同卡组混编、1 份含空运载具；另报 `fobDecks`。按冻结契约 §5.2，FOB 是优先纳入项而非硬门槛；若缺失会写入 `gaps` 的 `advisory:` 条目，不影响 gate 布尔值；
  6. `veteranDiversity`：至少 1 份单卡组含 `>=2` 种 `vet`，且全集覆盖 `>=3` 种 `vet`；
  7. `widthAndAP`：至少 1 份真实 `unitBits>=13`，且至少 1 份用 `units.json` 重算 `usedAP/maxAP >= 0.9`。
- `airborneTransport` 的公开数据判定口径：有运输的卡，其运输单位在 `units.json` 中 `slot === "Helis"` 或 `specialties` 含 `_airlift`。这是候选筛选口径；真实黄金集该标签仍须独立复核确认。
- **候选夹具**：`--out` 输出契约 §5.1 顶层信封（`schemaVersion`/`audience`/`policyVersion`/三策略 SHA-256/`datasetVersion`）与 `cases[]`；每条 case 含 `caseId`、`provenance:{kind:"published-public-deck",sourceRef,sourceRecordSha256}`、自动 `tags`、`divisionId`、`code`、`expected` 完整 DTO。每条记录须有可用来源引用（每条显式提供，或 `--source-ref` 为该次输入统一声明）；缺来源的已通过卡组计入 `provenance.missing`，不会伪造进 `cases`。无 `--source-ref` 时哈希按原始记录文本 UTF-8 计算；逐条显式给出 `sourceRecordSha256` 时校验其为 64 位小写十六进制。`--source-ref` 是调用者对“该记录确实来自公开发布来源”的声明，工具不联网验证公开性，填入真实黄金集前必须独立复核。
- `--report` 写入 JSON 报告；未给 `--out` 时不写候选夹具。`allGatesPass:false` 只表示该批输入尚未满足 §5.2，不使 `screen` 退出非零。

`W1-06A` 只用**明确标注 synthetic/self-test** 的卡组验证筛选器与报告逻辑；不会把自测卡组计入 `cases` 真实公开卡组集合。真实 ≥50 份公开卡组筛选与黄金门禁按票据留给 `W1-06B`。

## 4. Node+C# 双向对拍运行器

```text
node dev/tools/deck-codec-golden/parity-runner.cjs ^
  --js-codec <path-to-web/shared/deck-codec.js> ^
  --cs-cli <built-DeckCodecCli.exe> ^
  --bundle <public-bundle-dir> ^
  --fixture <golden-or-selftest-fixture.json> ^
  --report <parity-report.json>
```

- 运行前校验 bundle 文件大小/SHA-256 与策略信封，并要求 fixture 的 `schemaVersion`、`audience`、`policyVersion`、三策略指纹、`datasetVersion` 与同一 bundle manifest 一致；不一致直接非零。
- 对 fixture 的每个正向 case 逐条执行并计数：① C# Encode 与 JS Encode 都逐字符等于 `case.code`；② C# Decode 与 JS Decode 都与 `expected` 深度严格等价（`util.isDeepStrictEqual`，区分类型、`null`/`0`、数组顺序）；③ 两端各自 `Decode -> Re-Encode` 均逐字符等于原 `code`；④ `JS.Decode(C#.Encode)` 与 `C#.Decode(JS.Encode)` 均与 `expected` 等价；⑤ `negativeCases` 全部两端拒绝、顶层错误码等于 `expectedCode` 且两端一致、C# 响应无 `data` 字段。矩阵必须覆盖 12 个 `classId` 前缀（`1_`…`12_`）。
- **JS 模块接入协议（W1-06B 真引擎）**：模块被 `require` 后需提供 `createDeckCodec(bundle)`（或 `createCodec`/`create`/`createFromBundle`）返回 `{encode(dto),decode(code)}`；也兼容 `module.exports = {DeckCodec}`（类/静态对象，构造或 `create`/`fromPublicBundle`），以及直接导出 `{encode,decode}`。`bundle` 为已解析的 `{manifest, units, codecMap}` 只读对象。`encode` 返回字符串；`decode` 返回 DTO；业务拒绝抛出错，其 `.code` 为三个顶层错误码之一。若 W1-05 的实际导出形状不同，在 W1-06B 通过适配器对齐本协议，不在 runner 内硬编码未发布兜底表。
- **W1-06A 的内置测试桩**：`test/stub-deck-codec.cjs` 是独立的 JavaScript 测试实现，只用于证明 runner 断言/反证真实有效，**不是** `web/shared/deck-codec.js`，也不得作为生产引擎。`test/parity-selftest.cjs` 驱动 runner 运行 1 份基线 + 5 种 `W106A_STUB_MUTATION`：`encode-char`、`decode-dto`、`roundtrip-space`、`cross-decode`、`negative-map`。基线必须退出 `0`；每种单端偏差必须使 runner 退出 `1`，且报告中的相应检查失败。`W1-06B` 直接传真实 `--js-codec web/shared/deck-codec.js` 与真实公开黄金夹具即可。

## 5. 自测证据口径

最新运行以 `verify.log` 与运行目录 JSON 为准。当前自测包含：

- 负向矩阵：12 类、99 条逐项断言（每类独立计数，不抽样）；
- 合成位宽边界：13 条，单独统计，不冒充真实公开卡组；覆盖 `XpBits` 1..8、`NumberCards` 1/200、`UnitBits` 12 下限与 24 上限、`combined_xp8_unit24_n200_transport24`（规范码 ≤1880 字符）；
- 真实 35 卡样本：从 `dev/src/Program.cs` 只读提取，`bitstream=PASS`、`roundTrip=PASS`、`publicSemantic=PASS`（当前公开 Stable 与样本同版有效），`numberCards=35`、`xpBits=2`、`unitBits=13`、`divisionId=RDA_Rugen_Gruppierung`；
- 策略绑定自检：7/7（含缺失包、指纹、dataset、specialCodes、hash/size、结构计数）；
- 筛选器自检：26/26（8 个自测去重卡组、95 条字符串负向拒绝、文本/JSON 双输入、7 项门槛、候选夹具形状/重解码、无本机路径泄漏）；
- 对拍自检：6/6 运行符合预期（基线通过，5/5 偏移被非零失败捕获）。

以上数字均来自当前忽略运行目录的自测；真实 ≥50 份公开卡组的黄金集验收不在 `W1-06A` 完成范围，不会在报告中冒充达标。
