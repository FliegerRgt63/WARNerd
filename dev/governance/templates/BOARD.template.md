# WARNerd Runtime Coordination Board (`D:\WARNerd-Coordination\BOARD.md`)

> **真相源说明**：本文件存放在 Git 仓库外的共享协调目录 `D:\WARNerd-Coordination\`，供主仓库与全部独立 Git Worktree 共享读取；写入前须遵循 `AGENTS.md` §6.3 锁文件（`locks/coord.lock`）与乐观版本控制规则。  
> **状态枚举**：`PENDING` → `DISPATCHED` → `ACKNOWLEDGED` → `IN_PROGRESS` → `REVIEW` → `ACCEPTED` → `MERGED`（分支：`REWORK` / `BLOCKED`）。

| Task ID | Title | Owner | Reviewer | Status | Attempt | Base Commit | Merge Commit | Updated (UTC) |
|---|---|---|---|---|---:|---|---|---|
| `P0-01` | 全目录离线备份与 SHA-256 核验 | Gemini | User/Bailong | `ACCEPTED` | 1 | `PRE_GIT_BOOTSTRAP` | `N/A (Backup)` | 2026-12-15T12:53Z |
| `P0-02` | 敏感信息与外部依赖只读审计 + 候选门禁 | Gemini | User/Bailong | `ACCEPTED` | 2 | `PRE_GIT_BOOTSTRAP` | `N/A (Audit)` | 2026-12-15T13:20Z |
| `P0-03` | 本地 Git 建仓（Commit 1 基线 + Commit 2 治理） | DeepSeek | Gemini / Astra | `PENDING` | 1 | `PRE_GIT_BOOTSTRAP` | — | — |
| `P0-04` | 原始私有运行基线桌面回归锁定（只测不改） | DeepSeek | Gemini / Astra | `PENDING` | 1 | `<Commit 1 SHA>` | `N/A (Baseline)` | — |
| `P0-05` | 外部依赖脱敏内化与白名单外置重构 | DeepSeek | Astra | `PENDING` | 1 | `<Commit 2 SHA>` | — | — |
| `P0-06` | 干净 Worktree 全量回归验收与主干合入 | DeepSeek | Astra | `PENDING` | 1 | `<P0-05 SHA>` | — | — |
