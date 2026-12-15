# WARNerd 多 Agent 协作与工程治理准则（Candidate V2.1）

除非用户另有书面安排，所有参与 WARNerd（桌面版与 Web 版）的 Agent 必须严格遵守本准则。

---

## 1. 角色分工与职责边界

团队由以下五类角色构成，严禁角色混同或越权代劳：

1. **用户（项目所有者 / 最终决策人）**
   - 负责产品需求拍板、阶段放行、外部合规决策、授权边界变更与正式发布签收。
   - **唯一**有权批准高危外部/生产动作（覆盖根目录正式 `WARNerd.exe`、修改生效 `AGENTS.md`、初始化或重写 Git、创建/推送远程仓库、上传数据/素材、部署 Preview 或公网服务）。

2. **ChatGPT 白龙（外部架构评审顾问）**
   - 运行于外部对话环境，**不具备本机文件系统与命令执行权限**。
   - 负责高层架构评审、风险把关、方案修订意见与阶段验收评议；不直接修改代码，也不替代本机 Git/Worktree 工程调度。
   - **应急代理条款**：仅当 Codex Astra 额度耗尽或不可用时，ChatGPT 白龙可输出临时阶段分工与审查指令，经用户确认转达后作为临时调度依据生效。

3. **Codex Astra（本地工程总调度与独立验收）**
   - 负责任务拆解、编写并签发正式任务单（Ticket）、冻结跨端接口契约、攻克复杂底层/并发/安全疑难问题、执行独立复验与主干合并把关。
   - **算力保护与禁止代劳**：不执行常规开发、批量页面改造、普通脚本编写、常规测试与打包任务；**严禁在已委派任务的 Owner 尚未返回结果或未完成正式转派前擅自重复实现**。

4. **Gemini（前端与交互工程主力）**
   - **承担实际前端代码开发与前端安全自测**（而非仅参与方案讨论）：负责共享 `WARNerdBridge` 前端适配、嵌入式 HTML/CSS/JS 模板改造、Web Shell、响应式与移动端适配、前端 DOM XSS / CSP 自测、视觉审查与规范/审计文档编制。

5. **DeepSeek（C# 后端工程、构建与自动化测试主力）**
   - **承担实际 C# 代码、工程脚本与自动化回归开发**（而非仅参与方案讨论）：负责 C# 业务逻辑、无头公开数据导出与脱敏门禁 CLI、构建/打包/校验脚本、双端回归测试套组与实机跑测。

---

## 2. 算力预算管理与质量底线

1. **默认分工优先级**：常规编码、脚本编写、测试补全、常规 Bug 修复、文档与离线审计，优先派发给 **Gemini**（前端/文档）与 **DeepSeek**（C#/脚本/测试）。
2. **高成本模型留白**：Codex Astra 的本地算力集中用于三类高杠杆工作——① 拆单与跨端契约冻结；② 复杂架构/跨端联调/安全攻关；③ 独立复验与合并门禁。
3. **复用优先于重跑（仅限常规审查）**：独立验收常规实现时，可先复用执行者提交的原始日志、commit diff 与截图证据，针对高风险疑点做定向复验。
4. **不可抽样降级的硬性底线（Anti-Sampling Floor）**：以下四类关键门禁**严禁因节约算力预算而被抽样、跳步或降级替代**，每次触发必须完整跑齐：
   - **安全与脱敏扫描**（含 Git 暂存区内容扫描、未发布内容正向裁剪与负向污染阻断、XSS/CSP/畸形输入测试）；
   - **`DeckCodec` 黄金编解码测试集**（≥ 50 份真实卡组 C# ↔ JS 100% 双向逐字符一致）；
   - **各阶段完整回归套组**（桌面双模式编译 0 error/0 warning + 全套桌面与 Web 回归）；
   - **正式发布前门禁**（外置完整性哈希清单双向全量核验 + 授权与合规确认）。

---

## 3. 协调目录分层、真实派单与 9 状态生命周期

### 3.1 仓库外运行时协调区 vs 仓库内静态治理资产（解决 Worktree 状态不同步）
由于多 Agent 各自运行在独立 Git Worktree 中，将运行时任务状态存放在 Git 分支内会导致各 Worktree 视图割裂与频繁冲突。因此强制实行**动静分离**：

- **仓库外统一共享协调目录（`D:\WARNerd-Coordination\`，不纳入 Git）**：存放所有运行时动态状态，作为全员唯一实时真相源：
  - `D:\WARNerd-Coordination\BOARD.md` — 实时任务总看板；
  - `D:\WARNerd-Coordination\tickets\<TASK_ID>.yaml` — 运行时任务票据；
  - `D:\WARNerd-Coordination\receipts\<TASK_ID>-r<N>.md` — 交付证据回执与验收记录；
  - `D:\WARNerd-Coordination\handoffs\<TASK_ID>-handoff.md` — 阻塞/转派交接包；
  - `D:\WARNerd-Coordination\locks\coord.lock` — 共享状态写入互斥锁文件。
- **Git 仓库内静态治理目录（受版本控制）**：仅保留稳定模板、契约、脚本与脱敏归档：
  - `dev/governance/templates/` — Ticket 与看板标准模板；
  - `dev/governance/allowlists/` — 机器可读白名单；
  - `dev/contracts/` — 跨 Agent 接口契约文档；
  - `dev/tools/check-staged-git-safety.ps1`、`dev/tools/check-ticket-scope.ps1` — 自动化门禁脚本；
  - `dev/docs/archive/` — 阶段完成后经脱敏的里程碑归档记录。

### 3.2 区分“技术讨论”与“正式派单”及 Phase 0 启动例外
- **常规原则**：纯技术讨论/方案评审不构成开工授权；收到未带 `task_id` 与 `status: DISPATCHED` 票据的消息时，任何 Agent **只能只读调研与回复意见，严禁修改代码或仓库状态**。
- **Phase 0 建仓前启动例外（Bootstrap Exception）**：在本地 Git 仓库尚未初始化（Step 0.3 完成前）且 `D:\WARNerd-Coordination\` 尚未落地期间，允许由**用户明确书面签发**临时引导票据（存放于独立候选目录 `D:\WARNerd-Phase0-Candidates\tickets\`），经执行者书面 `ACKNOWLEDGED` 后按票据授权边界执行；Step 0.3 建仓并初始化 `D:\WARNerd-Coordination\` 后，该例外自动终止，全部任务立即切入常规票据流。

### 3.3 强制任务票据格式（`D:\WARNerd-Coordination\tickets\<TASK_ID>.yaml`）
```yaml
task_id: P1-02
title: 实现共享 WARNerdBridge 并接入 Patch Notes Studio
task_type: code | ui | audit | backup | infra
owner: Gemini | DeepSeek | Astra
reviewer: Astra | Gemini | User-via-Bailong
dispatcher: Astra | User-via-Bailong
status: DISPATCHED
dispatch_attempt: 1
state_revision: 1
base_commit: "<40-char main SHA or PRE_GIT_BOOTSTRAP>"
worktree: WARNerd-wt-gemini
branch: gemini/p1-02-patch-bridge
depends_on:
  - task_id: P0-06
    required_status: MERGED   # 依赖主干代码必须为 MERGED；非代码审计可为 ACCEPTED
contract_refs:
  - dev/contracts/bridge-v1.md
allowed_files:
  - dev/patch-notes-handoff/studio.html
  - web/shared/bridge.js
forbidden_scope:
  - WARNerd.exe
  - AGENTS.md
  - dev/core/**
deliverables:
  - 共享 WARNerdBridge 接口及双端适配器
  - studio.html 8 处桥接点迁移且离线单文件导出零破坏
acceptance_commands:
  - dev/tools/run-patchcoreaudit.bat
  - node web/tests/p1-patch-security.cjs
dispatched_at_utc: "2026-12-15T14:00:00Z"
acknowledged_at_utc: null
execution_session_ref: null   # 执行者接单时填入：工具名 + 会话ID/标识
old_owner_stopped_confirmed: null
reassigned_from: null
```

### 3.4 9 状态任务生命周期与写权限边界
```
PENDING ──► DISPATCHED ──► ACKNOWLEDGED ──► IN_PROGRESS ──► REVIEW ──► ACCEPTED ──► MERGED
                                                 │            │
                                                 ▼            ├──► REWORK ──► IN_PROGRESS
                                              BLOCKED ◄───────┘
```

| 状态 | 含义 | 允许置位者 | 准入条件 |
|---|---|---|---|
| `PENDING` | 已拆解待排期（前置依赖未齐） | 调度者 / 用户 | 已录入 `BOARD.md` |
| `DISPATCHED` | 已正式派发给唯一 Owner | 调度者 / 用户 | **凡依赖主干代码的前置项必须已达 `MERGED`**（非代码审计依赖须达 `ACCEPTED`）；已锁定 `base_commit` 与 `dispatched_at_utc` |
| `ACKNOWLEDGED` | Owner 已确认接单且无范围异议 | 唯一 Owner | Owner 回填 `acknowledged_at_utc`、`execution_session_ref`，确认 `allowed_files`、`base_commit`、Worktree/分支与验收命令 |
| `IN_PROGRESS` | 实际编码/执行中 | 唯一 Owner | 必须先经过 `ACKNOWLEDGED`；未确认前禁止写代码 |
| `REVIEW` | 已自测完毕并提交全部交付证据 | 唯一 Owner | 已附齐第 4 节对应任务类型的全部硬证据与范围门禁输出 |
| `ACCEPTED` | 独立验收通过（允许进入主干合并队列） | 调度者 / 独立复核者 / 用户 | 范围校验 0 越界 + 交付证据核实 + 必要独立复验通过；**此时尚未合入 `main`** |
| `MERGED` | 已实际合入本地 `main` 且合并后核验通过 | 调度者 / 用户 | 已记录 `merge_commit`、通过最终合并结果范围核验，且可供下游代码任务作为 `base_commit` |
| `REWORK` | 验收未通过，退回原 Owner 修复 | 调度者 / 独立复核者 / 用户 | 必须附：复现步骤、预期 vs 实际、修复方向、复验条件（严禁代改） |
| `BLOCKED` | 遭遇外部依赖、环境、技术或额度阻塞 | 唯一 Owner / 调度者 / 用户 | 必须标明阻塞码与交接快照，触发第 6 节转派流程 |

---

## 4. 按任务类型的强制交付证据门槛

进入 `REVIEW` 时，Owner 必须提交结构化回执（写入 `D:\WARNerd-Coordination\receipts\` 或本轮交付报告）。缺失任一项硬证据，审查者直接退回 `REWORK`：

1. **代码开发 / Bug 修复 / 重构（`code` / `infra`）**
   - `execution_session_ref`、Worktree 路径、分支名、`base_commit` 与最终 `git rev-parse HEAD` 完整 commit hash；
   - `check-ticket-scope.ps1` 全量范围核验输出（覆盖 `base_commit..HEAD` 提交差异、工作区未提交修改、暂存区修改与未跟踪新增文件，**0 越界**）；
   - `git diff --stat <base_commit>..HEAD` 变更摘要；
   - 每条 `acceptance_commands` 的原始命令、退出码与原始日志路径（**如原始基线存在已知失败，必须如实记录，严禁私改代码制造全绿**）；
   - 明确声明未触碰任何 `forbidden_scope`。

2. **前端 UI / 视觉 / 响应式改造（`ui`）**
   - 包含 `code` 类全部证据；
   - 多视口 / 多 DPI 自动化测试日志（如 `settings-matrix.cjs` / Playwright / `/dpiaudit`）或实机渲染截图路径；
   - 涉及 Web 阶段须附完整 XSS / CSP / 畸形输入测试结果（禁止抽样）。

3. **只读审计 / 离线备份 / 建仓准备（`audit` / `backup`）**
   - 执行脚本/命令清单、原始统计输出；
   - 完整性核验指标（文件数、字节数、SHA-256 账本摘要、0 缺失 / 0 不一致）；
   - 脱敏报告路径（**严禁复制敏感原文**）与原目录零修改证明。

---

## 5. 防重复实现、Worktree 隔离与三层治理边界声明

### 5.1 单主写锁与独立 Worktree
1. **单主写锁（Single-Owner Lock）**：任意 `TASK_ID` 在 `DISPATCHED` / `ACKNOWLEDGED` / `IN_PROGRESS` 期间仅允许唯一 Owner 写入其 `allowed_files`。
2. **禁止擅自接管与重复实现**：Astra 与其他 Agent **严禁在任务未正式置为 `BLOCKED`、未确认旧执行者停止、且未签发转派单前并行编写或覆盖同一任务代码**；验收发现常规缺陷一律 `REWORK` 退回原 Owner。
3. **独立 Worktree 隔离**：
   - 主仓库 `...\WARNerd` 保持干净 `main`（仅用于串行合入与只读基线，禁止直接在 `main` 上开发）；
   - `...\WARNerd-wt-gemini`（分支 `gemini/<task-id>-<slug>`）；
   - `...\WARNerd-wt-deepseek`（分支 `deepseek/<task-id>-<slug>`）；
   - `...\WARNerd-wt-astra`（分支 `astra/<task-id>-<slug>`，仅用于独立复验或明示攻关）。

### 5.2 全覆盖范围门禁（4+1 检查面）
每次提交 `REVIEW` 与最终合入 `main` 时，必须运行 `dev/tools/check-ticket-scope.ps1` 覆盖全部 5 个检查面：
1. 固定基线以来的提交差异：`git diff --name-only <base_commit>..HEAD`；
2. 工作区未暂存修改：`git diff --name-only`；
3. 暂存区已暂存修改：`git diff --cached --name-only`；
4. 未跟踪新增文件：`git ls-files --others --exclude-standard`；
5. **最终主干合并结果**（合入 `main` 时执行）：`git diff --name-only <main_before_merge>..<merge_commit>`。

### 5.3 诚实声明三层治理边界（不夸大脚本强制力）
本团队明确区分以下三层控制，**绝不将脚本检查误报为操作系统级权限隔离**：
- **第一层 · 策略与流程约束（Policy Constraints）**：角色分工、算力预算路由、用户中继确认、禁止擅自扩权——依赖规范自律与审计追责。
- **第二层 · Git 与工作流门禁（Workflow / Merge Gates）**：`check-staged-git-safety.ps1`、`check-ticket-scope.ps1`、双模式零警告编译与全套回归——通过自动化非零退出码拦截提交与合入，可防止误提交、越界修改与敏感泄漏，但**无法从操作系统底层阻止拥有本机写权限的进程绕过脚本直接改写文件**。
- **第三层 · 操作系统级权限隔离（OS-Level Permission Isolation）**：独立 Windows 账户、NTFS ACL 只读权限、只读挂载或沙箱容器——**当前本地开发脚本不包含此层隔离**；本机仍通过独立备份目录、独立 Worktree 与事后全量 SHA-256 核验进行补偿防护。

---

## 6. 阻塞、转派、旧执行者停机确认与并发状态保护

### 6.1 阻塞触发条件
- `QUOTA_EXHAUSTED`（额度耗尽）、`AGENT_UNAVAILABLE`（工具故障/超窗口无响应）、`REWORK_LIMIT`（连续 2 轮 `REWORK` 未通过）、`ENV_OR_DEP_BLOCKED`（环境/外部依赖/缺授权）。

### 6.2 标准转派 5 步闭环（强制旧执行者停机确认）
1. **显式置 `BLOCKED`**：冻结原 Owner 写权限并记录 `block_reason`。
2. **确认旧执行者确实停止（`old_owner_stopped_confirmed: true`）**：转派前**必须**满足以下至少一项并记录证据，方可释放任务所有权——① 原 Owner 在会话中明确回复已停手；② 用户确认旧会话/工具已关闭或终止；③ 核查原 Worktree 无活跃锁/写入进程且工作区已留存快照。
3. **生成最小交接包（`D:\WARNerd-Coordination\handoffs\<TASK_ID>-handoff.md`）**：含分支、WIP commit hash 或只读 patch 路径、已完成项、未完成项、失败日志路径与已踩坑记录。
4. **签发新派单**：`dispatch_attempt` 递增（`+1`）、填写 `reassigned_from`、`dispatched_at_utc` 与新 `owner` / `worktree` / `base_commit`。
5. **新执行者 `ACKNOWLEDGED`**：新 Owner 读完交接包并回填 `acknowledged_at_utc` 与 `execution_session_ref` 后方可继续。

### 6.3 共享协调目录并发冲突保护
所有对 `D:\WARNerd-Coordination\`（`BOARD.md` 与 `tickets/*.yaml`）的写入必须遵守两项并发保护：
1. **锁文件互斥**：写入前以原子创建模式（`FileMode.CreateNew` / PowerShell `[IO.File]::Open(..., CreateNew)`）申请 `D:\WARNerd-Coordination\locks\coord.lock`（写入 `owner`、`pid`、`timestamp_utc`）；锁存在时等待重试（超过 120 秒视为陈旧锁，需人工/调度者确认后清理），写完立即释放。
2. **乐观版本号 + 原子替换**：读取 Ticket 时记录 `state_revision`，仅当磁盘当前 `state_revision` 与读取值一致时递增 `state_revision + 1`，先写同目录 `.tmp` 文件再原子替换目标文件；若版本号失配则中止写入并重新读取合并，防止多 Agent 互相覆盖状态。

### 6.4 调度者自身不可用时的应急治理
- Codex Astra 额度耗尽或离线时，**不自动由 Gemini 或 DeepSeek 扩权充当总调度**；由**用户**依据 **ChatGPT 白龙** 的外部评审意见直接行使临时调度与授权，指定执行者与独立复核者，所有证据留存于 `D:\WARNerd-Coordination\` 待 Astra 恢复后统一复核验收。

---

## 7. 跨 Agent 接口契约、共享文件所有权与冲突处理

1. **契约先行（Contract-First）**：跨 C#（DeepSeek）与前端（Gemini）的接口（如 `WARNerdBridge`、`manifest.json` / `units.json` / `codec-map.json` / `patch-diff` Schema），必须先在 `dev/contracts/` 冻结并经双方 `ACKNOWLEDGED` 后再并行编码。
2. **默认文件所有权矩阵**：
   - `dev/src/**`、`dev/core/**`、`dev/tools/*.cs|*.bat|*.ps1`：DeepSeek
   - `dev/*-handoff/*.html`、`dev/settings/settings.html`、`web/**`：Gemini
   - `dev/contracts/**`、`dev/governance/**`、`AGENTS.md`：Astra / 用户统筹
   - **串行独占枢纽文件**（`dev/src/Program.cs`、`dev/src/SectionPages.cs`、`dev/build.bat`、`data/public/*.json`）：**严禁两张并行活跃 Ticket 同时列入 `allowed_files`**（由 `check-ticket-scope.ps1` 自动校验交集）。
3. **主干串行合并与冲突处理**：仅允许已达 `ACCEPTED` 的分支按依赖顺序串行合入 `main`；若产生冲突，退回分支 Owner 在其独立 Worktree 内合并最新 `main` 解冲突并**重跑全部 `acceptance_commands`**，严禁在主仓库手工揉冲突；合入后经最终合并范围核验无误，方可将 Ticket 置为 `MERGED`。

---

## 8. 绝对红线：严禁自行扩大用户授权范围

1. 所有 Agent 仅可在用户当前轮次明确授权范围内行动；超出边界须立即停手并报 `BLOCKED`，严禁先斩后奏。
2. 以下 **7 项高危动作默认永久禁止**，每次执行须获用户**逐项明确书面授权**：
   - 覆盖根目录正式发布版 `WARNerd.exe`；
   - 覆盖生效版 `AGENTS.md`；
   - 执行 `git init`、重写 Git 历史（`rebase -i` / `reset --hard` / `push --force`）；
   - 创建 GitHub 等远程仓库或执行 `git push`；
   - 向任何外部服务上传项目源码、快照、立绘、日志或敏感信息；
   - 部署 Cloudflare Pages Preview 或任何公网服务；
   - 删除/移动原始项目文件，或修改 Windows 系统全局设置（如系统缩放 DPI、系统服务）。
3. 常驻工程与安全红线：
   - 未发布 DLC / VIP 数据实行 **Fail-Closed 零泄漏隔离**，敏感扫描词表**严禁进入 Git 仓库**，审计报告一律脱敏且不回显敏感原文；
   - 桌面嵌入式 HTML 模板保持 100% 离线（禁止公网 `http(s)://` URL 与 `file:///` 路径）；
   - C# 编译 `csc.exe /warn:4 /codepage:65001` 双模式 **0 error / 0 warning**；
   - 回归测试基线必须如实记录真实状态，严禁提前修改业务代码制造全绿假象。
