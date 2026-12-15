# WARNerd 会话压缩摘要（2026-11-04）

## 当前目标

- 单 exe 的 WARNO 工作台，整合单位详情/对比、师团组卡、版本改动、快照库；
- 旧项目 `VersionDiffTool`、`UnitInspekteurDerWARNOboo` 保持只读；
- 当前处于 GPT-Feedback 复审后的 P0/Plan 1–3 收尾阶段。

## 最近完成

- 快照 → 版本目录显式绑定：`_sources.json` 的 `dir`、`SnapshotStore.ResolveVersionDir`、`DivisionCatalog.LoadForSnapshot`；
- 无源/多候选报错，不再静默回退到固定版本；切换快照重建师团/卡池；来源显示在单位页/组卡页/版本列表；
- `DeckStore` 严格 JSON + 同目录临时文件 + `File.Replace` + 唯一备份；删除“删原文件再移动”的不安全回退；失败保留原文件/旧备份，错误包含目标与临时文件路径；
- `SelfTest` 隔离到 `data/_selftest/<guid>`，测试覆盖保存/读回/复制/重命名/覆盖/写入失败/替换失败/损坏 JSON，检查真实卡组 SHA-256 不变；
- `/corecheck` 先置退出码 1，仅本次快照/比较/HTML/fallback==0 全部成功才置 0；
- `check.bat` 只依据各进程退出码，不再扫描累计日志成功行；
- 诊断：`/sourcetest` 13/13，`/switchtest` 87/77 师团，`/deckcode` roundtrip=True，`/deckimport` 35/35 AP50/50，`/deckio` 通过，`/corecheck` fallback=0；
- 构建：`WARNerd.exe` ≈ 9,085,440 B，`build.bat` 增加依赖检查和编译退出码。

## 验证

```bat
build.bat
check.bat
```

正常输出 `CHECK OK`。故障注入：

- `WARNERD_CORE_TEST=missing` → `/corecheck` 非零；
- `WARNERD_CORE_TEST=fallback` → `/corecheck` 非零；
- 保留旧成功日志也不影响退出码判断。

## 仍未完成

- 长任务阶段/取消/关闭行为；
- 未保存状态、撤销/重做、导入预览；
- 对比国家/栏位筛选、无结果状态；
- 全部空 catch 的集中诊断；
- 字号/对比度/白滚动条/DPI；
- 完整 EN、版本改动离线资源；
- `/patch` WebBrowser 完全无头；
- 代码拆分/更细粒度测试；
- 防空分类（tunguska/ks19 两张图）按复审要求暂缓。

## 关键文件

- `src/SnapshotStore.cs`、`src/SnapshotService.cs`、`src/DivisionCatalog.cs`
- `src/DeckStore.cs`、`src/SectionPages.cs`、`src/Program.cs`
- `check.bat`、`build.bat`
- `Feedback-Status-2026-11-04.md`
- `README.md`
