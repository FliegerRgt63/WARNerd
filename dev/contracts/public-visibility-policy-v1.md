# 公开可见性策略契约 v1（`public-visibility-policy-v1`）

## 1. 目的与授权边界

本契约冻结 WARNerd 桌面单 EXE、外置部署与纯公开审计共同消费的三份公开策略文件：

1. `data/public/released-divisions.json`
2. `data/public/division-names.csv`
3. `data/public/division-en-names.csv`

三份文件均为 UTF-8 无 BOM、LF 换行，只含已经公开发布的 16 个 DLC、79 个已发布师团及公开名称。它们是公开策略的**唯一内建来源**，不得再从历史外部项目、私有目录或未发布词表补全正式模式数据。

## 2. Schema

### 2.1 `released-divisions.json`

- 顶层必须且只能表达：`schemaVersion`、`policyVersion`、`releasedDlcCount`、`releasedDivisionCount`、`releasedDlcs`、`releasedDivisions`。
- `schemaVersion` 与 `policyVersion` 均为 `public-visibility-policy-v1`。
- `releasedDlcCount == 16`；`releasedDlcs` 恰为该数量，元素为 `{id,zh,en}`，均为非空字符串且 `id` 唯一。
- `releasedDivisionCount == 79`；`releasedDivisions` 恰为该数量，元素为 `{id,dlc}`，`id` 唯一，`id` 和 `dlc` 非空，`dlc` 必须引用 `releasedDlcs` 中的 ID。
- JSON 解析失败、类型不符、重复 ID、数量漂移或悬空 DLC 引用均不得降级为空策略。

### 2.2 `division-names.csv`

- 表头 `internal,zh`；每行恰为两列、均非空、键唯一、无 BOM、无额外列。
- 键集必须**恰好等于** JSON 的 79 个已发布师团 ID（完整中文显示名表）。

### 2.3 `division-en-names.csv`

- 表头 `internal,english`；每行恰为两列、均非空、键唯一、无 BOM、无额外列。
- 键集必须为 79 个已发布师团 ID 的**子集**；仅外部公开表提供的已发布英文覆盖记录，其余英文名运行期仍从游戏语言 token 查询。当前冻结表只收录 2 条已发布覆盖，不允许带入未发布师团。

## 3. 信任边界与加载优先级

标准构建必须将三份原始字节同源嵌入为资源：`public.released.divisions.json`、`public.division.names.csv`、`public.division.en.names.csv`。哈希为 SHA-256 原始字节十六进制（大小写不敏感），策略版本为 `public-visibility-policy-v1`。

1. **单 EXE 离线模式**：EXE 旁不存在 `data/public/` 外置目录，且未设置严格环境变量时，从程序集读取三份嵌入资源；三份必须齐全，全部完成 Schema/子集校验，任一缺失或无效即 `InvalidOperationException` Fail-Closed，不输出公开结果、不读缓存。
2. **共置外置模式**：EXE 旁 `data/public/` 目录存在，则三份外置文件必须全部存在且各自 SHA-256 严格等于对应嵌入资源。缺失任意一份、长度/哈希不一致、读取失败均 Fail-Closed；**不得**在某份失配后回退嵌入副本或混合使用。
3. **外置严格模式**：环境变量 `WARNERD_REQUIRE_EXTERNAL_PUBLIC_POLICY=1` 时，即使 `data/public/` 不存在也 Fail-Closed；三份必须存在且哈希逐一等同嵌入资源并通过相同校验。
4. 嵌入三份校验本身在离线模式同样强制；外置文件不是策略来源，只可是嵌入字节的已验签副本。任何正式/开发模式都不查父目录、不查 `VersionDiffTool`、不读私有名称表来补全公开白名单。

`PatchNotesCore.EnsureVisibilityPolicyReady(devMode)` 在比较、导出与缓存访问前执行；异常均携带可定位原因，不返回空结果伪装成功。`LastPolicyError`、`ActivePublicPolicyMode` 与 `ActivePublicPolicyFingerprint` 提供脱敏诊断。`devMode=true` 仍必须先通过公开策略校验，才允许显式注入的私有测试覆盖。

## 4. 私有测试覆盖的显式隔离

- 正式/公开模式不读取任何未发布清单。开发测试仅可通过环境变量 `WARNERD_UNRELEASED_DLC_FILE` 指向显式文件；未设置等同于无覆盖，**不**存在基于 EXE 位置、当前目录或父目录的隐式查找。
- 显式路径为空、文件不存在/不可读/非严格 UTF-8、行格式错误、重复声明、已发布 DLC/师团冲突、引用未声明的私有 DLC 等均 Fail-Closed。异常信息不包含私有规则正文。
- 私有注入只可增加尚未发布的测试映射，不得移除/改写公开白名单或公开名称。`ActivePrivatePolicyPath` 为未设置时必须是 `null`。缓存/输出仍在正式公开投影边界上执行，绝不把未发布名称写入公开构建。

## 5. 缓存失效（`patch-cache-v6`）

- `PatchDiffCache.CacheSchema == "patch-cache-v6"`。
- `PolicyFingerprint(devMode)` 至少包含：`public-visibility-policy-v1`、三份公开策略原始字节 SHA-256（JSON、中文 CSV、英文 CSV）、模式标识（`dev`/`rel`）以及开发覆盖的隔离指纹；与公开策略文件任一字节、版本或模式不同即不同缓存键。
- `CacheDoc` 持久化 `policyVersion` 与三份公开策略哈希；`TryLoad` 除原 checksum/schema/engine/source 校验外，必须逐项比对当前版本与哈希，并在公共策略不合法时直接 Fail-Closed、不可在删除坏缓存后输出未验证结果。
- 旧 `patch-cache-v5` 及无策略字段的缓存必须自然 miss 或失效，不得被当作 v6 复用。

## 6. 构建清单与测试绑定

标准与 DPI_CANDIDATE 构建均由 `dev/tools/dpi/build.ps1` 产出 `dev/out/runs/P0-05-<runId>/build/{standard,dpi}/build-{standard,dpi}.json`。清单固定包含：`git_head`、`git_tree_oid`、`worktree_clean`、`compiler_version`、`compiler_args_sha256`、`public_policy_version`、三份公开策略 SHA-256、`inputs_manifest_sha256`、`compiler_exit_code`、`warning_count`、`error_count`、`exe_sha256`，并包含实际源文件/资源列表供实时重算。

所有阶段 B 测试入口在启动被测 EXE 前强校验清单：HEAD、Tree、工作区干净、编译退出/警告/错误、三份公开策略实时哈希与清单、实时重算输入清单哈希及隔离目录实际 `WARNerd.exe` 哈希。任何不匹配立即非零，不运行历史 EXE；测试开始时输出 `test-inputs-binding.json` 冻结实际只读快照/来源。

## 7. Fail-Closed 与证据

- C# 双模式 `/warn:4` 必须 0 error / 0 warning；禁止以测试专用分支绕过白名单/哈希检查。
- 负向夹具只能写入 `dev/out/runs/P0-05-*/`，合成文件名不得命中 `*unreleased-dlc*` 或 `*VIP*`；`try/finally` 清理并在退出后核验隔离目录外 0 残留。
- 报告与日志只包含版本号、计数、脱敏标签、哈希和错误类别；不得包含私有词表/未发布名称正文。
