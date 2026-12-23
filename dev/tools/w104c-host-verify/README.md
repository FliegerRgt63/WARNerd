# W1-04C-BE 宿主验证套组

入口：`run-w104c-be-verify.bat`（内部以 Windows PowerShell 5.1 运行 `verify-w104c-be.ps1`）。

## 前置条件

- 当前 Worktree 必须已干净提交（`git status --porcelain` 为空），因为 `dev/tools/dpi/build.ps1` 只接受冻结的干净候选构建。
- 原生 Windows PowerShell 5.1 与 `csc.exe`（.NET Framework 4.x）可用。
- 全程不覆盖根目录 `WARNerd.exe`，所有构建产物与日志写入被 `.gitignore` 忽略的 `dev/out/runs/<RunId>/`。

## 执行步骤

1. 依次运行 `dev/tools/dpi/build.ps1 -Mode standard` 与 `-Mode dpi`，校验两份冻结清单（HEAD/Tree 绑定、0 error / 0 warning、EXE SHA-256、根 EXE 未变化）。
2. 以 DPI 冻结构建产物为程序集引用，编译并运行 `HostVerifyHarness.cs`，直接调用生产类型 `W104cHostBridge`：
   - 离线导出数据岛注入、`<` → `\u003c`、`</script>` 防闭合、旧 `const exportDocument = null;` 回退；
   - `sourceDir` 等本机路径字段递归剥离、本机路径/原始异常错误脱敏、`SettingsFailureMessage` 中文映射；
   - `studio.*` / `settings.*` 双轨（v1 信封 + 旧消息）受理，未知 action、非法协议、原型污染键（含转义键名）、超深嵌套拒绝；
   - 脱敏 BridgeError 响应与 `seq` / `reqId` 报告关联字段。
3. 在 `dev/out/runs/<RunId>/verify/regression-dpi/` 隔离目录复制 DPI EXE 与 config、assets、公开策略文件与空的 background/cache，运行 `/dpiaudit` 与 `/settingsaudit`，检查退出码、`dpi-window.log` 的 `valid=True`、`settings-audit.log` 的 `PASS`、无残留新 `WARNerd` 进程。`/settingsaudit` 在负载下偶发基线已有的 15 秒原生计时器竞态（日志精确为 `Native timer rollback failed`）；仅对该精确签名允许一次重试，失败尝试日志保留为 `settings-audit.attempt1.log`，其他任何失败立即判失败。
4. 结束前复核根 `WARNerd.exe` 未被创建或改写、Worktree 仍干净。

## 成功标志与日志

- 控制台最后出现 `W104C_BE_VERIFY=PASS run=<RunId> summary=<path>` 与 `W104C_BE_VERIFY_EXIT=0`。
- 汇总：`dev/out/runs/<RunId>/verify/summary.json`；主日志：`dev/out/runs/<RunId>/verify/verify.log`。
- 双模式构建日志与清单：`dev/out/runs/<RunId>/build/<mode>/build.log`、`build-<mode>.json`。
- 单测：`dev/out/runs/<RunId>/verify/host-tests/host-verify-tests.log`。
- 回归：`dev/out/runs/<RunId>/verify/regression-dpi/dpi-window.log`、`settings-audit.log`。

## 说明

- 标准模式不编译 `SettingsHost.cs`；`Program.SetLang` 通过 `partial void BroadcastSettingsLanguage(bool)` 在 DPI 模式实现广播，标准模式由编译器移除空调用，避免以标准模式缺失成员换取条件编译差异。
- 本套组不读取任何私有/VIP/未发布数据；回归仅使用仓库内公开策略文件与空 background/cache 隔离目录。
