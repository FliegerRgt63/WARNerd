# W1-04A 无头公开数据导出与脱敏门禁

本目录实现 `dev/contracts/public-unit-db-export-v1.md` 的正式公开导出 CLI 及一键验证。
所有实现均在本目录内，不修改桌面业务源码、冻结契约或公开策略文件。

## 1. 产物与退出码

CLI 一次调用仅在内存中完成 `W79` 投影、闭包计算、计数、序列化和完整性预检，然后通过同目录
临时 staging 目录整体 `Directory.Move` 发布三份产物：

- `manifest.json`：≤ 1 MiB
- `units.json`：≤ 32 MiB
- `codec-map.json`：≤ 4 MiB

产物严格 UTF-8 无 BOM、LF、无重复键、无原型污染键；顶层数组按稳定 ID 的 C# `StringComparer.Ordinal`
排序。失败时标准输出为空，标准错误仅一行固定脱敏 JSON：

```json
{"ok":false,"error":{"code":"POLICY_FAIL_CLOSED","message":"公开策略校验失败"}}
```

退出码：`0` 成功；`2` 结构/版本/参数；`3` 策略/受众；`4` 完整性；`5` 超限。不存在的目标目录不会
因失败而留下半套文件；失败的 staging 会被清理。CLI 不接受开发模式或私有覆盖参数。

## 2. 命令

```text
PublicExport.exe export ^
  --snapshot <public-stable-snapshot.json> ^
  --deckdata <public-stable-deckdata.zip> ^
  --policy-dir <raw-lf-public-policy-dir> ^
  --output-dir <new-or-empty-directory> ^
  [--weapon-metadata <public-weapon-meta.json>] ^
  [--dataset-version public-dataset-001] ^
  [--generated-at-utc 2026-12-23T00:00:00Z]

PublicExport.exe verify --dir <published-bundle-directory>
```

- `--policy-dir` 的三份文件必须保持公开策略契约要求的原始 LF 字节；CLI 直接计算原始字节的
  64 位小写 SHA-256。若 Git `core.autocrlf` 把工作区转成了 CRLF，CLI 会 Fail-Closed，验证脚本会
  从 `git cat-file blob HEAD:...` 物化精确 LF 字节到忽略目录后传入，绝不改工作区策略文件。
- `--weapon-metadata` 是可选公开元数据，只补充 `damageFamily`、`damageFamilyIndex`、`decayTableId`。
  未提供或来源没有该值时输出显式 `null`，绝不伪造 `0`。验证脚本的公开 Stable 物化流程会同时
  从公开 NDF 解析这些值。
- 弹药参数中的 `RadiusSplashSuppressDamagesGRU`、`DispersionAtMinRangeGRU`、`DispersionAtMaxRangeGRU`
  从快照顶层 `sps`/`dmn`/`dmx` 合入（同时兼容 `pr` 同键）；重复弹药出现值冲突时保持
  `ammunition-parameter-conflict` Fail-Closed。
- `--generated-at-utc` 可注入固定 UTC 时钟；同输入、同固定时钟、同 `datasetVersion` 的输出逐字节一致。
- `--max-manifest-bytes`、`--max-codec-map-bytes`、`--max-units-bytes` 只能降低而不能放大冻结上限，
  用于在隔离验证中快速命中超限分支；生产默认值即契约上限。

稳定 ID 约定：`unitId = "Unit_" + DeckSerializer 后缀`；`divisionId` 直接采用白名单 ID，仅通过显式
精确映射表处理 `RFA_TerrKdo_Sud_multi → RFA_TerrKo_Sud_multi`（**方向：NDF 源名 → 权威输出 ID**；
代码查找表按反方向存为“权威输出 ID → NDF 源名”），不存在模糊匹配。`weaponId` 采用
`WPN_<公开 ammunitionId>`，`missileId` 采用 `MSL_<公开 ammunitionId>`，均为确定性公开标识。

## 3. 输入物化辅助程序

`BuildPublicInput.cs` 只用于从显式指定的公开 WARNO Stable 目录读取 `base/GameData/Generated/Gameplay`
内的公开源，调用现有 public `PatchNotesCore.LoadVersion` 和 `CacheIO.Save`（只读复用，不修改核心源），
把完整公开快照、固定五条目的 `.deckdata.zip` 和可选公开武器元数据写到调用者给定的忽略输出目录。
它不写共享缓存，不写 `data/**`，也不读取任何私有覆盖。

当前共享公开缓存的最新 `20261209v1_Stable` 快照早于当前 79 师政策，缺少 2 个公开师团和部分新增单位；
验证脚本会先尝试该缓存（日志记录 `cache_probe ... exit=3`），随后在忽略目录从只读公开 Stable
`20261221v1_Stable` 物化同源完整输入。此行为的原因与输入来源会在验证日志与回执中明示。

## 4. 一键验证

```bat
dev\tools\public-export\run-public-export-verify.bat
```

脚本使用 Windows PowerShell 执行，完成：

1. `csc.exe /nologo /target:exe /warn:4 /codepage:65001` 编译导出器、输入辅助程序和独立产物审计器，
   三者均要求 0 error / 0 warning。
2. 先探测共享公开缓存，再物化完整公开输入；固定 UTC 时钟导出两次并比较三份文件 SHA-256。
3. 独立 C# 审计器（使用 `JavaScriptSerializer`，不复用导出器解析器）检查：
   - 79 师 / 16 DLC / 全部顶层数组排序与唯一性；
   - `U_pub = 常规池单位 ∪ FOB 建筑 ∪ 可达运输` 闭环、零悬空引用；
   - 23 个弹药参数键、弹药/导弹闭包、`quantityByVet` 的 `MidpointRounding.AwayFromZero` 复算；
   - `codec-map` 特殊码、实体集与 code 范围；
   - 原始字节无 BOM、无 CR、LF 结尾，manifest 大小与 SHA-256 独立复算。
4. 完整负向矩阵（日志仅输出类别，不输出路径/堆栈/原始异常）：
   - 策略文件缺失、策略 JSON 计数损坏、策略表出现合成未发布键 → `exit 3` / `POLICY_FAIL_CLOSED`；
   - 输入快照加入合成未发布实体与 token → 正向投影过滤，产物不包含该 ID；
   - DeckSerializer 映射冲突 → `exit 3` / `POLICY_FAIL_CLOSED`；
   - 压低测试用体积上限 → `exit 5` / `PAYLOAD_TOO_LARGE`；
   - 缺失结构输入 → `exit 2` / `CONTRACT_SCHEMA_INVALID`；
   - 产物字节同长度篡改与追加篡改 → `exit 4`，分别命中 `INTEGRITY_HASH_MISMATCH` /
     `INTEGRITY_SIZE_MISMATCH`；
   - 所有失败目标 0 残留、所有 staging 0 残留、stderr 零路径零堆栈固定 JSON。
5. 打印相对验证日志路径及完整统计；脚本退出码即验证结论。

本目录不提交任何导出 JSON 大产物；它们只落在被 `.gitignore` 忽略的 `dev/out/runs/...`。
