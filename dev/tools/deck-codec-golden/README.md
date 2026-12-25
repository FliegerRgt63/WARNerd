# W1-06A / W1-06B｜DeckCodec 严格公开适配引擎、真 JS 对拍与 70 份真实公开黄金夹具（v1.1.0）

本目录在 `W1-06A` 底座上完成 `W1-06B-BE`：C# 严格引擎对齐 `deck-codec-golden-v1` **v1.1.0**，`parity-runner.cjs` 零改动直连主生产版 `web/shared/deck-codec.js`（`createContext` 工厂），并沉淀 70 份真实公开卡组黄金夹具。全部导出 JSON、编译产物、日志只写入被 `.gitignore` 忽略的 `dev/out/runs/...`，不提交 bundle JSON。

## 1. 一键验证

```bat
dev\tools\deck-codec-golden\run-w106a-verify.bat
dev\tools\deck-codec-golden\run-w106b-verify.bat
```

两条脚本均先只读复用已合入的 `dev/tools/public-export/`，从纯公开 `20261221v1_Stable` 现场导出公开 `manifest.json` / `units.json` / `codec-map.json` 到本轮忽略运行目录，再用 `csc.exe /nologo /target:exe /warn:4 /codepage:65001` 编译，均要求 0 error / 0 warning。

### 1.1 `run-w106b-verify.bat`（收官全量门禁）

1. 现场导出并审计纯公开三件套（79 师 / 16 DLC / 3,241 单位，`maxGlobalUnitCode=5348`、`defaultUnitBits=13`）；
2. 编译 `DeckCodecCli.exe` 与 `DeckCodecTests.exe`；
3. 跑 C# 严格引擎自检：12 类负向矩阵（122 条，含 `div.maxAP<=0/缺失/非法` Fail-Closed）、13 条合成位宽边界、12 条 v1.1.0 正向检查（合法宽位宽 `UnitBits=12/13/14/16/24`、历史 12 位解码后重编码升级 13 位、奇偶字节 8-bit 对齐、过窄 `UnitBits` 拒绝）与 `dev/src/Program.cs` 35 卡公开样本；
4. 用 `DeckCodecCli.exe screen` 直接复筛 `fixtures/golden-public-decks-v1.json`：70 份真实公开卡组全部复解码且与提交的 `cases` 逐项一致，7 项 §5.2 硬门槛 `allGatesPass=true`；
5. 用 `parity-runner.cjs --js-codec web/shared/deck-codec.js`（**未改动的生产版真 JS**）与 C# CLI 对全部 70 份真实公开卡组 + 115 条负向（12 类）执行 §5.3 全部 5 项双向对拍；
6. 用独立测试桩 `test/stub-deck-codec.cjs` 执行 1 份基线 + 5 种单端变异反证（`encode-char` / `decode-dto` / `roundtrip-space` / `cross-decode` / `negative-map`），5/5 必被捕获；
7. 成功结尾输出 `W1_06B_VERIFY=PASS`、汇总与 `verify_log=dev/out/runs/.../verify.log`。

### 1.2 `run-w106a-verify.bat`（底座回归，已同步 v1.1.0）

保留原 W1-06A 全流程（导出、编译、C# 自检、策略绑定 7/7、筛选器自测 26/26、独立测试桩对拍基线 + 5/5 变异反证），并升级为 v1.1.0 的 6 位尾标、8-bit 对齐、全局 `UnitBits` 与新增正向检查；输出 `W1_06A_VERIFY=PASS`。

公开 Stable 目录默认为仓库根下的 `..\SteamLibrary\steamapps\common\WARNO\Mods\20261221v1_Stable`，可用 `WARNERD_PUBLIC_STABLE_DIR` 指向同名纯公开目录。本工具从不读取 `ModData\base.zip`、旧 `WARNO\Mods\WARNerd`、任何 `_VIP`/未发布目录，也不读取共享 `/cache`。

## 2. C# 严格引擎（v1.1.0）

实现文件：

- `DeckCodecEngine.cs`：严格位流、公开策略加载/绑定、标准 DTO、语义 AP/槽位规则与封闭错误码；
- `DeckCodecCli.cs`：`decode` / `encode` / `bitstream-decode` / `screen` / `rpc`；
- `DeckScreener.cs`：正式服卡组筛选器、候选夹具输出与黄金夹具定向复筛；
- `tests/DeckCodecTests.cs`：独立位构造器、12 类负向矩阵、13 条合成边界、正向 v1.1.0 检查、策略 `maxAP` 模板自检、真实 35 卡样本与夹具向量报告。

只读复用 `dev/tools/public-export/PublicExportJson.cs` 中已有的严格 JSON 解析器/哈希工具，不修改该文件。编译采用 `.NET Framework 4.8` 的 `csc.exe`（C# 5 兼容写法）。

### 2.1 两层原子校验

- 位流层（`v1.1.0`）：仅接受字符串；原始 UTF-16 长度 `> 8192` 先返回 `PAYLOAD_TOO_LARGE`；仅清理 `0x20/0x09/0x0A/0x0D`；清理后空串 `DECK_CODEC_INVALID`、`> 2048` `PAYLOAD_TOO_LARGE`；严格 RFC 4648 Base64；最短规范 `Field(3)`；精确 6 位 `modded=000010`；最短规范 `DivisionCode` 与 `NumberCards (1..200)`；`XpBits (1..8)`、`UnitBits (12..24)`；拒绝 `UnitCode==0`；每卡 `Vet/UnitCode/TransportCode` 后读取**精确 6 位尾标 `000010`**；总字节数严格等于 `ceil(已消费位数/8)`（接受合法奇偶字节，拒绝任何多余整字节）；`0..7` 位补齐必须全零；`XpBits === max(1,BitLen(maxVet))`；`UnitBits >= max(12,BitLen(maxUnit))` 且 `<=24`（**合法宽位宽放行**，历史 12 位兼容）；最后按**解码所得 `unitBits`** 重编码并与 `cleanedInput` 逐字符一致。
- 公开语义编码：`XpBits=max(1,BitLen(maxVet))`、`UnitBits=max(12,BitLen(maxGlobalUnitCode),BitLen(maxUnit))`；纯位流编码（无 codec-map）退化为 `max(12,BitLen(maxUnit))`。公开 `Encode(dto)` 忽略输入 DTO 的声明位宽并按规范重算，因此解码历史 12 位 DTO 后再编码会升级至当前全局 13 位。
- 公开语义层：先加载并校验同一套公开三件套，再解析 DTO。`manifest.json` 的 79 师/16 DLC/计数/文件大小与哈希、策略三指纹、`policyVersion`、`audience:"public"`、`datasetVersion`、`schemaVersion` 主版本窗口、`specialCodes={0,1,0}` 均需一致；`codec-map.json` 与 `units.json` 的师团/单位集合须一致且唯一。任何绑定/结构异常均在返回数据前原子返回 `POLICY_FAIL_CLOSED`。
- 语义规则：79 师白名单、`div.maxAP` 必须为正整数（缺失/null/0/负数/浮点/字符串一律 `POLICY_FAIL_CLOSED`，禁止默认 50 回退）、单位属于该师团对应槽位卡池（含 FOB 建筑）、`quantityByVet[vet] > 0` 才可用、无运输仅在 `withoutTransport===true` 或允许列表为空时合法、正运输必须在该卡 `allowedTransports` 内、单卡 `maxCards`、各槽位 `costs.Length` 容量（超容量 `POLICY_FAIL_CLOSED`）、逐卡累加 `costs[used]` 不得超过 `maxAP`（超 AP `POLICY_FAIL_CLOSED`）。任一失败返回 `POLICY_FAIL_CLOSED`。
- 未知正运输码先查公开 `codec-map.json`，不存在即 `POLICY_FAIL_CLOSED`，不会退化为 `transportId:null` 或 `transportCode:0`。任何失败均不输出部分 DTO。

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

无运输严格为 `transportId:null` + `transportCode:0`。`decode` 保留码内原始 `unitBits`（12..24）；`encode` 只输出当前公开全局规范位宽与规范 Base64，不接受缺失/多余 DTO 字段或未映射 ID。

### 2.3 直接 CLI

```text
DeckCodecCli.exe decode --bundle <public-bundle-dir> --code <base64> [or stdin]
DeckCodecCli.exe encode --bundle <public-bundle-dir> --dto <json> | --dto-file <file> | stdin
DeckCodecCli.exe bitstream-decode --code <base64>
DeckCodecCli.exe screen --bundle <public-bundle-dir> --input <text-or-json-file|-> [--source-ref <public-ref>] [--out <candidate-json>] [--report <report-json>]
DeckCodecCli.exe rpc --bundle <public-bundle-dir>
```

成功输出 `{"ok":true,"data":...}`。`decode` 的 data 是标准 DTO；`encode` 的 data 是规范卡组字符串。退出码：成功 `0`；`DECK_CODEC_INVALID` `2`；`POLICY_FAIL_CLOSED` `3`；`PAYLOAD_TOO_LARGE` `5`。

`rpc` 从 stdin 读一个 JSON 请求（或请求数组）：`decode` / `encode` / `bitstreamDecode` / `ping`。每条返回 `{"ok":true,"data":...}` 或 `{"ok":false,"error":{"code":"...","reason":"...","message":"..."}}`；策略包加载失败属于进程级 Fail-Closed（非零退出、stderr 固定错误 JSON）。

## 3. 筛选器 `screen` 与黄金夹具

- **输入发现**：文本输入逐行识别原始码与带标签的 Base64 token；JSON 输入递归访问；当根对象具有 `cases[]` 且带 `fixtureKind` 或 `negativeCases` 时（即黄金夹具），只审计 `cases[]`，不会把元数据字符串或负向/合成向量混入真实集。
- **过滤与去重**：每条记录独立经过严格位流层 + 公开语义层；按清理后 `code` 与解码结构双重去重。
- **7 项多样性门槛**：`deduplicatedDecks>=50`、`distinctDivisions>=10`、`distinctCountries>=5`、同时含 `NATO` 与 `PACT`、运输多样性（全无/含运输/混编/空运）、老练度多样性（同卡组≥2 档且全集≥3 档）、位宽与满编（真实 `unitBits>=13` 且 `usedAP/maxAP>=0.9`）。缺 FOB 只写入 advisory gap，不影响 gate 布尔值。
- **公开黄金夹具** `fixtures/golden-public-decks-v1.json`：70 份去重真实公开卡组（69 份仓外公开语料 `public-corpus:20261225` + 1 份 `dev/src/Program.cs` 35 卡公开样本 `public-corpus:program-cs-35`），顶层仅公开信封、匿名 provenance、公开码与公开 expected DTO，不含本机路径/用户名/非公开内容；`cases` 严格 70 条真实用例，`negativeCases`（115 条，12 类）与 `syntheticBoundaryCases`（13 条）独立分区。实测指标：`deduplicatedDecks=70`、`distinctDivisions=69`、`distinctCountries=15`、`NATO=35 / PACT=35`、`allNoTransport=1`、`anyTransport=69`、`mixedTransport=69`、`airborneTransport=7`、`fobDecks=2`、`vetTiers=[0,1,2,3]`、`multiVetDecks=70`、`unitBits=13` 70/70、`nearFullDecks=70`、`allGatesPass=true`。
- `build-golden-fixture.cjs`：将 `screen` 候选、筛选报告与 C# 自检夹具合并为确定性黄金夹具；不复制 bundle 或本机路径。

## 4. Node+C# 双向对拍运行器

```text
node dev/tools/deck-codec-golden/parity-runner.cjs ^
  --js-codec web/shared/deck-codec.js ^
  --cs-cli <built-DeckCodecCli.exe> ^
  --bundle <public-bundle-dir> ^
  --fixture <golden-or-selftest-fixture.json> ^
  --report <parity-report.json>
```

- 运行前校验 bundle 文件大小/SHA-256 与策略信封，并要求 fixture 的 `schemaVersion`、`audience`、`policyVersion`、三策略指纹、`datasetVersion` 与同一 bundle manifest 一致。
- **生产 JS 直连**：`loadJsCodec()` 优先识别 `typeof modof.createContext === 'function'`，调用 `createContext(bundle.units, bundle.codecMap, bundle.manifest)`；`encode(dto)` 调用 `modof.encode(dto, ctx)` 并兼容字符串或 `{code,deck}` 返回值，`decode(code)` 调用 `modof.decode(code, ctx)`。**零改动** `web/shared/deck-codec.js` 即可直接运行；其余旧适配器仅作兼容保留。
- 对每个正向 case 逐条执行并计数：① C# / JS 编码均逐字符等于 `case.code`；② 双端解码与 `expected` 深度严格等价；③ 两端各自 `Decode -> Re-Encode` 逐字符等于原 `code`；④ `JS.Decode(C#.Encode)` 与 `C#.Decode(JS.Encode)` 均与 `expected` 等价；⑤ `negativeCases` 全部双端拒绝、顶层错误码等于 `expectedCode` 且一致、C# 响应无 `data` 字段；矩阵必须覆盖 `1_`…`12_` 前缀。
- `test/stub-deck-codec.cjs` 已同步 v1.1.0，仅作为独立测试 Oracle；`test/parity-selftest.cjs` 对 1 份基线 + 5 种 `W106A_STUB_MUTATION` 驱动 runner，基线 `exit 0`，每种单端偏差 `exit 1` 且对应检查失败（5/5）。真实生产 JS 由 `run-w106b-verify.bat` 独立全量覆盖。

## 5. 自测证据口径

最新实际运行（日志与逐项 JSON 报告位于 `dev/out/runs/W1-06B-verify-.../`）：

- C# 负向矩阵：12 类、122 条逐项断言（115 条可对拍解码向量 + 7 条 `div.maxAP` 策略加载 Fail-Closed 检查）；
- C# 合成位宽边界：13 条独立统计（`XpBits` 1..8、`NumberCards` 1/200、`UnitBits` 12/24、8-bit 对齐极值 ≤1880 字符）；
- C# v1.1.0 正向检查：12/12（5 种合法宽 `UnitBits`、历史 12→13 升级、奇偶字节 8-bit 往返、过窄位宽拒绝等）；
- 真实 35 卡样本：`bitstream=PASS`、`roundTrip=PASS`、`publicSemantic=PASS`；`numberCards=35`、`xpBits=2`、`unitBits=13`、`divisionId=RDA_Rugen_Gruppierung`；
- 策略绑定自检：7/7；筛选器自测：26/26（明确 `allGatesPass=false` 的小型自测集）；
- 真实公开黄金夹具：70/70 复筛通过、7/7 门槛全绿；真 JS ↔ C#：编码/解码/双端往返/双向交叉各 70/70，负向 115/115（12/12 类）；
- 单端变异反证：基线 1/1 + 变异 5/5 捕获。

以上数字均来自忽略运行目录的实际执行；合成位宽边界与负向向量独立分区，不冒充真实公开卡组。
