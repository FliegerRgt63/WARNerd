# Third-Party Notices & Asset Provenance (Phase 0, P0-03A revision)

> **文档状态**：建仓前修订稿，拟于 Step 0.3 Commit 2 随治理规范一并纳入**本地** Git 仓库。  
> **核查范围**：本文件记录纳入本地 Git 仓库的原始 Tier B 静态资产/依赖 DLL（254 个文件，34.69 MiB），以及 P0-03A 新增的 5 个许可证/声明原文文件。本文不构成公开再分发授权意见；任何远程推送、公开发布或预览部署仍需用户逐项明确授权。

## 1. 开源字体资产（原始 `assets/fonts/`，237 个文件，22.34 MiB）

以下 5 套字体用于 WARNerd 桌面端（WinForms `.ttf` + WebView2 `.woff2`）与后续 Web 构建（仅 `.woff2`），采用 **SIL Open Font License 1.1（OFL-1.1）**。OFL 允许使用、嵌入、修改及随软件分发，但字体本身不得单独出售，分发时须保留版权声明与许可证；若存在 Reserved Font Name，修改版使用该名称受限制。WARNerd 当前按原始文件纳入，未声明对字体进行改名或修改。

| 字体家族 | 纳入原始资产 | 版权声明（来源于本地字体 name 表 / 上游 OFL） | 许可证原文（P0-03A 新增） |
|---|---|---|---|
| **IBM Plex Mono** | `assets/fonts/ibm-plex-mono-*.woff2`（4 个）+ `assets/fonts/ttf/IBMPlexMono-{Regular,Bold}.ttf`（2 个） | 字体 name 表：`Copyright 2017 IBM Corp. All rights reserved.`；上游 IBM Plex 许可证声明：`Copyright © 2017 IBM Corp. with Reserved Font Name "Plex"` | `assets/fonts/licenses/IBM-Plex-OFL.txt`（IBM Plex Mono 与 Sans SC 共用） |
| **IBM Plex Sans SC** | `assets/fonts/plex-sc/IBMPlexSansSC-Regular-000..216.woff2`（216 片，编号不含 `099`；无 Bold woff2 分片）+ `assets/fonts/ttf/IBMPlexSansSC-{Regular,Bold}.ttf`（2 个） | 字体 name 表：`Copyright 2018 IBM Corp. All rights reserved.`；上游 IBM Plex 许可证声明：`Copyright © 2017 IBM Corp. with Reserved Font Name "Plex"` | 同上 |
| **Space Grotesk** | `assets/fonts/space-grotesk-*.woff2`（4 个）+ `assets/fonts/ttf/SpaceGrotesk-{Regular,Bold}.ttf`（2 个） | 字体 name 表与上游 OFL：`Copyright 2020 The Space Grotesk Project Authors (https://github.com/floriankarsten/space-grotesk)` | `assets/fonts/licenses/Space-Grotesk-OFL.txt` |
| **Archivo** | `assets/fonts/archivo-*.woff2`（4 个） | 上游 OFL：`Copyright 2020 The Archivo Project Authors (https://github.com/Omnibus-Type/Archivo)` | `assets/fonts/licenses/Archivo-OFL.txt` |
| **Share Tech Mono** | `assets/fonts/share-tech-mono-*.woff2`（1 个）+ `assets/fonts/ttf/ShareTechMono-Regular.ttf`（1 个） | 字体 name 表与上游 OFL：`Copyright (c) 2012, Carrois Type Design, Ralph du Carrois (post@carrois.com www.carrois.com), with Reserved Font Name 'Share'` | `assets/fonts/licenses/Share-Tech-Mono-OFL.txt` |

### 许可证原文核对记录（2026-12-15 UTC）

- 4 个新增字体许可证文件均为 UTF-8 文本，包含上游版权行及完整 SIL Open Font License 1.1（2007-02-26）正文，不是仅有链接或摘要。
- IBM Plex Mono / IBM Plex Sans SC：对照 IBM 官方仓库 `IBM/plex` 的 `LICENSE.txt`（https://raw.githubusercontent.com/IBM/plex/master/LICENSE.txt），以及本地 7 个 TTF 的 `name` 表（ID 0/13/14）。IBM/plex 上游保留字体名为 `Plex`；各本地字体 name 表列出的具体版权年份/主体如上。
- Space Grotesk、Archivo、Share Tech Mono：分别对照 Google Fonts 上游 `ofl/spacegrotesk/OFL.txt`、`ofl/archivo/OFL.txt`、`ofl/sharetechmono/OFL.txt` 与本地对应 TTF 元数据；版权行和正文逐字保留。
- 上述许可证文件在机器可读白名单中归入 `additional_license_files`，不计入原始 Tier A/Tier B 分类；精确计数见第 6 节。

## 2. Microsoft Edge WebView2 SDK（原始 `dev/dependencies/WebView2-1.0.2535.41/`，4 个 DLL，0.85 MiB）

### 2.1 来源、版本、签名与官方包逐字节核对

| 文件名 | 本地文件版本 | SHA-256 | 官方 NuGet 包内同一路径/构建的 SHA-256 |
|---|---|---|---|
| `Microsoft.Web.WebView2.Core.dll` | 1.0.2535.41 | `A1E096C6842B9F443679F47E321379D15E1F93C77FD0B6D32B9EB0E93E25AC89` | `lib/net462/Microsoft.Web.WebView2.Core.dll` 完全一致 |
| `Microsoft.Web.WebView2.WinForms.dll` | 1.0.2535.41 | `B12D2C15E93A0FC29A731BEC998E7DDF073B3AE2454F3AFDD9934BBE6A223D4A` | `lib/net462/Microsoft.Web.WebView2.WinForms.dll` 完全一致 |
| `WebView2Loader-x64.dll` | 1.0.2535.41 | `E2004ECD9DDEBD1BB7EDFFF5FA62781FE037ECA4282C2BE3483DC6F78779899C` | `build/native/x64/WebView2Loader.dll` 完全一致 |
| `WebView2Loader-x86.dll` | 1.0.2535.41 | `256510C2872A3A96A8E0A7DB0DB6C6E7B31EBED34CD6B7C430712CA640C73842` | `build/native/x86/WebView2Loader.dll` 完全一致 |

- 本地来源记录：4 个 DLL 从本机已安装的 Microsoft OfficePLUS 所带 WebView2 SDK 复制；本地 Windows `Get-AuthenticodeSignature` 对 4 个文件均返回 `Valid`，签名主体为 Microsoft Corporation（Loader 签名主体为 `CN=Microsoft Windows, O=Microsoft Corporation`）。
- 官方对照：从 NuGet v3 flat container 取得 `Microsoft.Web.WebView2` **1.0.2535.41** 原始包；包 SHA-256 `C9C5518E4D7EFA9079AD87BAFB64F3C8E8EDCA0E95D34DF878034B880A7AF56B`，包内 4 个 DLL 与本地 4 个文件 SHA-256 全部一致。官方包仅保存在仓库外证据缓存，不纳入 Git 或分发物。
- 包元数据 `microsoft.web.webview2.nuspec` 的版本为 `1.0.2535.41`，`<license type="file">LICENSE.txt</license>`；NuGet 包页面同版本许可证记录：https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.2535.41/License 。

### 2.2 许可证记录

- P0-03A 新增 `dev/dependencies/WebView2-1.0.2535.41/LICENSE.txt`：直接取自上述官方 1.0.2535.41 `.nupkg` 的 `LICENSE.txt`（SHA-256 `0AF8F1B807512AAE39C2AC1AA4D0CAE65CABECB6FD554B8439A5162A0D6ECA55`），原文为 Microsoft Corporation 版权声明及三条款 BSD 风格再分发许可，正文完整保留。
- 该许可允许源代码/二进制再分发并附带免责声明，同时限制以 Microsoft 或贡献者名义背书；并未因此扩展为对 WARNerd 项目、游戏素材或未来公开部署的无条件授权。
- **本地 Git 与未来公开托管差异**：本地私有 Git 仓库保留上述 DLL 用于离线多 Worktree `csc.exe` 直编；未来向任何公开仓库推送或公开分发应用前，仍须单独复核适用条款与第三方通知摆放方式，并按届时授权决定是否改为官方 NuGet 构建期拉取。本次仅确认本地建仓所需来源与许可记录，不执行任何上传。

## 3. 项目定制视觉资产（`assets/splash-logo.png` 与 `assets/unit-thumbnails/` 12 张剪影，11.50 MiB）

| 资产路径 | 文件数 | 大小 | 来源、权属与授权范围 |
|---|---:|---:|---|
| `assets/splash-logo.png` | 1 | 0.78 MiB | 用户已确认由 **Image酱** 生成，为 WARNerd 专属开屏字标；允许纳入**本地 Git** 管理。该确认不是无条件公开分发或再许可授权。 |
| `assets/unit-thumbnails/*.png`（`dev/build.bat` 引用的 12 张：`apc`, `building`, `helicopter`, `infantry`, `ks19-left-reference`, `plane`, `rocket_artillery`, `self_propelled_artillery`, `tank`, `towed_artillery`, `truck`, `tunguska-left-reference`） | 12 | 10.71 MiB | 用户已确认由 **Image酱** 生成，为项目定制单位类别战术剪影占位图；允许纳入**本地 Git** 管理。该确认不是无条件公开分发或再许可授权；被引用的 12 张进入基线，未被引用的 5 张历史草图继续排除。 |

## 4. 明确排除出 Git 仓库的受版权/敏感第三方资产声明

以下资产**严禁纳入 Git 仓库**，且不适用本文件的开源/构建随仓范围：
1. **WARNO 游戏原生 2D 单位卡片立绘（`unit-icons/`，3,499 张 PNG）**、**游戏快照与 NDF 原始数据（`cache/`）**、**游戏原生本地化表（`..\ExampleAssets\Localisation\UNITS.csv`）**：版权归 **Eugen Systems** 所有；仅限本地开发提取使用，公网 Web 版再分发须等待 Eugen Systems 书面授权（或启用无游戏立绘降级模式）。
2. **自定义桌面背景图（`background/`）与 AI 生成详情立绘（仓库外私有目录）**：排除出 Git。
3. **未发布 DLC / VIP 快照与隔离词表（`..\VersionDiffTool\unreleased-dlc.txt`、`*VIP*`）**：严格物理隔离于仓库外，永久禁止入库与公开发布。隔离词表及私有扫描参数不入库；本文件只保留脱敏描述。

## 5. 许可文件纳入与通知保留

- 上列 5 个新增许可证/声明原文属于第三方通知与治理资产，随 Commit 2 入库，原始字体文件、DLL、视觉资产本身字节不改。
- 公开部署前若发生代码/资产组合变更，仍须按实际分发物复核各许可证的版权声明和许可证原文保留方式；本文件不替代法律意见。

## 6. 机器可读白名单与精确计数

- `allowlists/git-allowlist.json` 的原始 Tier A/B/C/X 分类保持闭合；新增 `additional_license_files` 5 个，并加入 `commit2_files` 与机器可读 SHA-256 清单。
- **Commit 1：351 个暂存文件**（`.gitignore` 1 + 原始 Tier A 96 + 原始 Tier B 254），与原始许可基线一致。
- **Commit 2：14 个暂存文件**（原治理候选 9 个 + P0-03A 新增许可/声明原文 5 个；其中 `AGENTS.md` 为对 Commit 1 同名文件的替换）。
- **Commit 2 完成后唯一跟踪文件总数：364 个**（351 + 14 - 1 个重叠的 `AGENTS.md`）。不再以旧版“Commit 2 恰好 9 个”作为验收计数。
- 机器可读字段 `tier_b_binary_sha256` 覆盖原始 Tier B 中所有二进制资产（字体、DLL、PNG）；`known_baseline_exceptions` 为 Commit 1 两条历史内容例外提供路径、规则、行号、逐行 SHA-256 与整文件 SHA-256 四重绑定。
