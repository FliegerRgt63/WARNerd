# 2026-12-15 · DeepSeek 接手三档复验

状态为用户暂停，文字交接已确认，未授权现在切换桌面。待用户确认方便后再执行。只测 dev/out/dpi/candidate/WARNerd.exe，先核对 SHA-256 为 2866D9266DD428ABA96878554BEE85D972E74D68D6D716DEF2B2133082E019AF。不得覆盖正式程序、改音效或用户数据。参看 [修订记录](High-DPI-F81B-Final.md)。

1. 记录起始桌面、服务状态和正式版哈希。在 Windows 显示设置依次切换 100%、150%、175%。每档稳定后从项目根运行 `& dev/tools/dpi/live.ps1 -Candidate -Native -Dpi 96`，后两档将 96 分别改为 144、168。务必保留 -Candidate。输出在 dev/out/dpi/live-*。
2. 各档核对 DPI、顶栏 58/87/102 px（容差 1）、网页 zoom=1、DPR 1/1.5/1.75。四页中英双主题 16 组逐档检查截图、滚动、按钮可达性和列表点选。原生窗口与弹窗不越界，Esc 及约 15 秒回退保留草稿。显式检查退出码、错误和转储，保留首次失败。
3. 异常时立即恢复，正常结束也恢复 Windows 125%，确认 120 DPI。把每档目录、截图、失败和恢复证据追加到本文。不得沿用 F81B 的通过项。物理 200%、双屏和 Nahimic 另案。未经批准不得发布。

文字交接编号 6a65175e-0d0c-45ea-bfba-d3a2ba1f8968。

---

## DeepSeek 三档实机复验记录 · 2026-12-15

> 原始交接中的“用户暂停 / 未授权切换桌面”状态已由用户解除：2026-12-15 02:25（Etc/GMT-1）用户明确说“我现在方便切换桌面了”，并要求按本交接执行 100% / 150% / 175% 三档复验、完成后恢复 125%。本轮是新候选 `2866D9266DD4` 的**新跑证据**，不沿用 F81B 的任何通过项；未改应用源码、构建脚本、音效配置、用户数据，未覆盖正式版或候选目录中的 `WARNerd.exe`。

### 0. 先决工具升级

用户要求先处理 `dsh_ops` 过期：桌面 profile 原为 `dsh-ops 0.5.5`，其 `engines.dsh = >=0.2.2-rc.1 <0.2.3-0` 不兼容运行中的 `0.3.0-rc.2`。npm 最新 0.5.7 同样不兼容；官方 GitHub Release `v0.5.8` tarball（`dsh-ops-0.5.8.tgz`，SHA-256 `28FB578DE7E1A2D5122BD2BAE16C0B8495DCC1C9A7EE1A043BAFBDCCE6F6226E`，与 release `SHA256SUMS` 一致）的 `engines.dsh = 0.3.0-alpha.1 || 0.3.0-rc.1 || 0.3.0-rc.2`。已通过 `plugin_manager` 移除 0.5.5、安装 0.5.8 并启用（stage enable / application applied）；随后实测 `ops_bash` 可正常执行，并读取到 profile `node_modules/dsh-ops/package.json` 为 `0.5.8`。升级前 profile 备份在 `%TEMP%\dsh-profile-desktop-before-dshops-0.5.8`。

### 1. 起始状态（首次切换前）

- 桌面：Windows 显示缩放 **125%**，`AppliedDPI=120`（PowerShell 非 DPI-aware 视图 1536×864）。
- 服务：`NahimicService = Stopped / Automatic`，`Audiosrv = Running / Automatic`；未更改任何音效配置或启动 Nahimic 服务。
- 正式版 `WARNerd.exe`：`EB91F84FC87592186FF2438DF6ECA54FC038A82C5D893384B9E08421D28300B3`（未被覆盖）。
- 候选 `dev/out/dpi/candidate/WARNerd.exe`：`2866D9266DD428ABA96878554BEE85D972E74D68D6D716DEF2B2133082E019AF`；`candidate/build.json` 的 `binary` 与之一致，`build=candidate`、`release=EB91…`。

### 2. 三档结果

每档先通过 Windows 设置 → 系统 → 屏幕 → 缩放选择；设置窗口关闭并稳定后，从项目根运行：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File dev/tools/dpi/live.ps1 -Candidate -Native -Dpi 96   # 100%
powershell.exe -NoProfile -ExecutionPolicy Bypass -File dev/tools/dpi/live.ps1 -Candidate -Native -Dpi 144  # 150%
powershell.exe -NoProfile -ExecutionPolicy Bypass -File dev/tools/dpi/live.ps1 -Candidate -Native -Dpi 168  # 175%
```

`-Candidate` 与 `-Native` 每档均显式保留，三档均只使用 `dev/out/dpi/candidate/WARNerd.exe`。结果：

| 档位 | 顶栏物理 px（开场 / 最小窗） | 网页 zoom / DPR | 四页 16 组 | 退出码与审计 | 输出目录 |
|---|---:|---|---|---|---|
| 100% | 58 / 58 | 1 / 1 | 16/16；几何失败 0；`errors=0` | LiveScale 96、/dpiaudit、/dialogsdpi、/settingsaudit 全 `exit=0` | [live-96-639328953800917144](../out/dpi/live-96-639328953800917144/live.log) |
| 150% | 87 / 87 | 1 / 1.5 | 16/16；几何失败 0；`errors=0` | LiveScale 144、/dpiaudit、/dialogsdpi、/settingsaudit 全 `exit=0` | [live-144-639328955735967654](../out/dpi/live-144-639328955735967654/live.log) |
| 175% | 102 / 102 | 1 / 1.75 | 16/16；几何失败 0；`errors=0` | LiveScale 168、/dpiaudit、/dialogsdpi、/settingsaudit 全 `exit=0` | [live-168-639328957289349320](../out/dpi/live-168-639328957289349320/live.log) |

逐档核对：

- `live.log` 每档均有 unit / compare / deck / patch × zh / en × yellow / cyan 共 **16** 条 `zoom=1` 记录；`inner` 与 `DPR` 对应 1 / 1.5 / 1.75，全部满足无横向溢出、内容非空、控件不越界、主区高度 ≥120 DIP、布局不重叠。三份日志末行均为 `errors=0`。
- `dpi-window.log` 各档 `startup top` 与 `minimum-en top` 为 58/58、87/87、102/102，`valid=True`；有效工作区与顶栏 58/87/102 px（容差 1）吻合。
- `/dpiaudit` 产出每档 `shots/dpi-minimum.png`、`dpi-versions.png` 等；`/settingsaudit` 的 `settings-audit.log` 每档均 `PASS`，原生约 15 秒回退分别为 15033 / 15034 / 15015 ms。`settings-audit.log` 同时核对 DPR、字体加载、图片资源与外框。
- `/dialogsdpi` 的 `edges.log` 每档均覆盖 division/code/background 的 `cancel` 与 `ok`，最后一次均为 `failures=0`；`division-cancel`/`code-cancel`/`background-cancel` 后 Esc 取消路径与 `-ok` 确认路径均写入。
- **首次失败**：本轮三档都是首次运行即通过，未出现需要隐藏或重试的失败；未产生转储（三目录递归搜索 `*.dmp` 均为 0）。
- 每档 26 张 PNG，三档共 **78 张**逐张用 `System.Drawing.Bitmap` 解码成功（宽高 ≥100、角点可读、SHA-256 入清单）：[images-deepseek.csv](../out/dpi/deepseek-20261215/images-deepseek.csv)；解码摘要：[images-verify.txt](../out/dpi/deepseek-20261215/images-verify.txt)。
- 汇总原始件：[validation-summary.txt](../out/dpi/deepseek-20261215/validation-summary.txt)；三档状态日志见各 run 目录 `status.log`（LiveScale/三项原生命令各 `exit=0`）。

### 3. 恢复与收尾（175% 运行之后）

- 通过同一 Windows 设置界面把缩放改回 **125%**；DPI-aware 探针实际返回 `awarenessSet=True dpi=120`（屏幕物理坐标 1920×1080）。见 [restore-probe.txt](../out/dpi/deepseek-20261215/restore-probe.txt)。
- `NahimicService = Stopped / Automatic`、`Audiosrv = Running / Automatic`（未改服务和音效配置）。见 [restore-services-hashes.txt](../out/dpi/deepseek-20261215/restore-services-hashes.txt)。
- 恢复后再次核对：正式版仍为 `EB91F84F…00B3`，候选仍为 `2866D926…19AF`，均未被覆盖。
- 本次范围只做三档实机复验与 DPI 恢复；服务开启下的 Nahimic 冷启动/P0、物理 200%、异构双屏、拔屏与 Nahimic 稳定性继续按原文另案，未据此转正或发布。

请 Gemini 复审以上 2866D9266DD4 的新三档证据。
