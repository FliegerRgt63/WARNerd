# WARNerd

## 当前正式版

2026-12-10 起，根目录 `WARNerd.exe` 已转为 R10 离线组卡版。三份预置 Stable 快照可通过配套编制包离线组卡和使用卡组码；生成版本改动报告仍需源目录。选择旧、新归档后可在同一窗口生成报告，并切换师级、单项和省流视角。中文说明使用随应用分发的 IBM Plex Sans SC。

> **WARNerd = WARNO + Nerd** —— “查数据的书呆子”。2026-10-27 定名。
>
> 副标题：中文“跨越边境 直至前线” / 英文“Over the Frontier, Into the Front”。

在**不动 `VersionDiffTool` / `UnitInspekteurDerWARNOboo`** 的前提下，把“单位查数据 + 师团组卡 + 版本改动”整合成一个单 exe workbench。

2026-11-04 对 GPT 反馈的执行状态见 [`Feedback-Status-2026-11-04.md`](Feedback-Status-2026-11-04.md)。

2026-11-05 Plan A–D 的验收清单见 [`DS-Complete.md`](DS-Complete.md)。

## 运行与 SmartScreen

- 运行 `WARNerd.exe`，或使用同目录下的 `启动 WARNerd.lnk` / `启动 WARNerd.cmd`。启动器只负责启动程序，**不保证**消除 SmartScreen 提示。
- 当前构建未签名，Windows 可能显示“发布者未知”。本次检查的 EXE 没有 `Zone.Identifier` 下载标记，因此解除锁定不能解决此问题。请先确认文件来源及完整性，再自行决定是否运行；不要全局关闭安全保护。
- 面向发布者：使用受信任的代码签名证书为每个正式版本签名并加时间戳。签名可以显示经过验证的发布者，但新文件或证书仍可能因信誉不足触发提示；EV 证书也不再保证立即获得信誉。Microsoft Store 分发是另一种选择。[Microsoft 的 SmartScreen 信誉说明](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation)。
- 可选签名：先构建，再选择具有私钥的可信代码签名证书，使用 Windows SDK 的 SignTool 和证书服务商提供的 RFC 3161 时间戳地址。在命令提示符中运行（将尖括号内容替换为实际值）：

  ```cmd
  "<signtool.exe完整路径>" sign /sha1 <证书指纹> /fd SHA256 /tr <时间戳HTTPS地址> /td SHA256 WARNerd.exe
  "<signtool.exe完整路径>" verify /pa /v WARNerd.exe
  ```

  两步都成功后再发布；签名后不要修改 EXE。签名不保证 SmartScreen 立即停止警告。

- 重新编译：`build.bat`（csc 4.8，C# 5，单 exe）；需要相邻旧项目的主题源码、`assets\unit-thumbnails` 中的图片以及 `dependencies\WebView2-1.0.2535.41` 的 SDK 文件。首次启动会将 `..\UnitInspekteurDerWARNOboo\cache\*.json` 只读复制到 `WARNerd\cache`，之后读写自己的缓存。

## 已实现

- **快照库（版本管理）**：13 份迁移快照；导入版本目录、抓取 `ModData\base.zip`、刷新、删除、设为当前；后台导入、同名拒绝覆盖；删除时若来源记录读取或更新失败，恢复快照并报告错误；
- **数据源绑定**：快照名通过 `_sources.json` 的 `dir` 字段绑定到唯一版本目录；缺失或多候选时明确报错，不再静默回退到固定版本；切换快照会重建师团与卡池，并在底部显示实际数据源；
- **卡组持久化**：严格校验 schema/必填字段/价格/老练度；同目录临时文件 + 原子替换 + `.bak` 备份；损坏文件拒绝读取并在卡组库显示错误；`/deckio` 使用隔离临时目录，校验真实卡组字节未变；
- **单位详情**：快照 units/tokens 真实列表，搜索名称/代号/国家/栏位 + 国家/栏位筛选；右侧 `UnitDetailPanel` 首屏为名称/CP/HP、`阵营 · 国家 · 栏位`、特性与老练度独立行，长名省略/悬停、特性 `+N` 换行展开；类别概览（防空/步兵/坦克/直升机/固定翼）只列首屏关键字段，航空不显示地面速度，详细卡仍含装甲、机动、侦测、其他、飞行；武器按记录显示 `#序号`、`×Nb`、备弹，选中项才展开伤害/射程/精度/弹药，同名记录不去重，鼠标/键盘可切换，返回对比可恢复选择；宽窗概览/武器并列，窄窗单列按头部→概览→武器→详细卡；可用师团按当前快照精确匹配并展开；水印由窗体/详情共享的固定背景缓存绘制，卡片只叠半透明色，滚动时不会错位或抖动；

- **单位列表**：每单位单行四列“单位名｜国家｜栏位｜价格 CP”；行高 44 逻辑像素；名称列伸缩并省略，国家/栏位用 `UnitDetailPanel.CN/FAC_CN` 的短中文映射，未映射保留原始代码，缺失价格显示 `—`；价格右对齐；选中行柔和底色 + 左侧黄色标记；支持中文国家名/原始国家代码/名称/ID 搜索；筛选按单位 ID 恢复选中并滚动到可见位置；滚动条支持轨道点击和拖动；空结果清除详情并提供“清除筛选”；名称截断时悬停显示完整名称。
- **单位对比**：已并入主窗体，形成“单位详情 → 对比”页面并可返回恢复原列表状态；跨版本同单位强制同一 ID，同版本双单位共用目标版本且两侧独立；任何版本/单位变动立即清空旧结果；可编辑单位文本未确认时立即失效；版本缺失时保留已确认 ID，切回后按 ID 恢复；两侧标题整合“阵营 · 国家 · 栏位 + 版本”；武器多列支持横向滚动和完整名称提示，字段/分组/武器筛选中文化并支持三态分组；AA 只按有效标记显示；ECM 按详情页百分比显示、架设时间统一为秒、齐射发数/落弹时间使用详情页名称；不修改武器性质量化/最优最差规则；
- **版本管理**：双栏快照库；正文 `SNAPSHOT ARCHIVE` 18 pt + 副标题 9.5 pt，左栏 `导入目录… / 抓取 base.zip / 刷新` 与四列原生 37 px 行高清单，右栏选中快照档案与操作；右栏宽按可用宽度约 1/3（1120 实测 348、1280 实测 402、1536 实测 487）；25 条快照刷新后列宽等于实际可见宽度，无横向滚动条。`当前`/`ACTIVE` 徽标由全局当前版本驱动，选中行独立高亮；支持 CN/EN、两套主题、85% 压暗底图上的地图网格与等高线、金属清单表头。谷地黄使用暖色档案纸，武陵青使用深青钢板；右栏斜切页签、档案编号、状态章和 `CLASSIFIED` 印章随所选快照展示。`设为当前` 留在本页；当前版不可删除；`对比改动` 为禁用占位。程序化审计 `/versionaudit`。
- **主页双模式**：默认 `BRIEFING`，设置「首页：简报/硬核」切换并持久化到 `data/home-ui.json`。BRIEFING 为全屏模式，进入主页隐藏应用顶栏/状态栏，由主页绘制 `WARNERD` 字标、BUILD/快照、右侧编号菜单、当前项标题说明、版本/设置入口、底部快捷键与格言；`HomeChapterRow` 保留整行热区、Tab 焦点、方向键/1–4/Enter/Space。HARDCORE 恢复顶栏并保留四卡、粗黑标题、键盘焦点。背景选择预览按当前布局/尺寸/活动项复用 `HomePage.DrawScene`。从子页返回、设置关闭及背景预览（应用/取消/Esc/关闭）后恢复原入口焦点；硬核 Tab 的卡片焦会同步入口，子页搜索框通过 `Page.PreferredFocus` 恢复。
- **主页背景**：齿轮设置「主页背景…」提供本地 `background` 目录缩略图与「无背景」；独立窗口以当前主页内容区实际尺寸为基准预览图片、遮罩强度和四张卡片，滑杆越大越暗（无配置默认 75%），预览即时更新；Apply 保存文件名与强度，Cancel/Esc/关闭不保存。主页按比例裁剪填满图片与遮罩，替代大水印，卡片可读可点；无背景恢复原底色/水印；谷地黄/武陵青共用插画。预览与主页共用 `HomePage.DrawChrome`、`ComputeTileRects`、`Tile.PaintCard`，实际卡片控件保留独立点击/悬停。配置保存在 `data\home-background.json`，先完整解析 JSON 并校验文件名/0–100 整数遮罩；截断、类型错误、越界、路径穿越均回退默认且不覆盖原文件；缺图/损坏/空目录也回退，设置仍可打开。
- **师团组卡**：真实师团编制；左池显示“卡数 剩/限”，正数上限用尽后从当前栏位隐藏，移除后立即恢复；`MaxPack` 为 0 或缺失显示 `—`，不当作已用尽；支持名称/ID 搜索、无结果/全部选满空状态、清除搜索；左右滚动条可拖动/轨道点击，滚轮与命中均按可见列表；窄窗口（页面宽 ≤1120）切换“卡池 / 我的卡组”，切换不丢栏位、搜索、滚动和卡组；左行高 40、右卡行 34；保存/载入/导入/切换师团或快照前保护未保存修改；数量 `Nx = round(NumberOfUnitInPack × XP 乘数)`；运输/老练度可点选；运输价计入单位价；保存/卡组库/重命名/复制；
- **卡组代码**：导入/导出 base64；位流编解码、单位/运输 `id−1`、师 id 不偏移；样例 176 字符逐字节 round-trip，35/35 在编，AP 50/50；
- **版本改动**：旧/新快照选择，后台生成；内嵌 WebView2 显示师级/单项/省流，支持搜索、筛选及语言切换；生成期间锁定版本选择，显示当前状态与循环加载条（不表示实际百分比），切换版本会清除旧报告；报告使用与应用一致的纯色背景，保留可用的国旗和师徽，预览与导出使用同一份 HTML；
- **启动画面与主题**：启动时显示与当前配色一致的谷地黄或武陵青开屏，包含标志、装备线稿扫描和启动状态；主界面准备好后关闭。配色保存在当前用户的 `%LOCALAPPDATA%\WARNerd\palette.txt`，下次启动恢复；设置面板支持切换配色、圆角及 CN/EN 副标题。

## 数据来源

- 单位/武器/师团/规则：当前快照绑定到 `_sources.json` 的版本目录（现有为 20261023v1_VIP）；
- FOB 额外读 `BuildingDescriptors.ndf`（`Factory/Logistic`，175 点），不在 `TacticalUnits.ndf`；
- 中文师名：`VersionDiffTool\division-names.csv`（76/77 + `TerrKdo`/`TerrKo` 别名）；
- 卡组库：`data\decks\*.json`；快照：`cache\*.json`；不写游戏目录、不改旧项目。

## 无头命令

```
WARNerd.exe /shot <page> <out.png>
WARNerd.exe /picker <out.png> [搜索词]
WARNerd.exe /library <out.png>
WARNerd.exe /option <out.png>
WARNerd.exe /compare <out.png>
WARNerd.exe /patch <out.png>
WARNerd.exe /deckio
WARNerd.exe /deckdata [师团 id]
WARNerd.exe /corecheck
WARNerd.exe /deckcode
WARNerd.exe /deckimport [代码]
WARNerd.exe /deckimportui <代码>
WARNerd.exe /sourcetest
WARNerd.exe /switchtest
WARNerd.exe /unitaudit
WARNerd.exe /compareaudit
WARNerd.exe /deckaudit
WARNerd.exe /snapshotdeleteaudit
WARNerd.exe /homebgsettings
WARNerd.exe /homebgdialog
WARNerd.exe /homebgaudit
WARNerd.exe /homefocusaudit
WARNerd.exe /importdir <版本目录>
WARNerd.exe /importzip <base.zip> [快照名]
```

`page`：`home|homebrief|homehard|homeen|homebgdark|homebglight|homebg75|homebgmin|homebgcyan|homebgnone|homebg0|versions|unit|unit:<ID>|unitavail:<ID>|unitnarrow|unitsingle|deck|decknarrow|deckfilled|patch|other|settings`。`/corecheck` 对比 20261016→20261023，`/deckcode` 跑样例 round-trip，`/deckimport` 校验代码，`/deckimportui` 走真实组卡页导入路径；`/unitaudit`、`/compareaudit`、`/deckaudit`、`/snapshotdeleteaudit` 为列表/对比/组卡/隔离删除回归入口；`/homebgaudit` 验证主页背景配置，`/homebgsettings` 生成设置窗口截图。

完整回归脚本：`check.bat`（依次跑 `/sourcetest`、`/switchtest`、`/deckcode`、`/deckimport`、`/deckio`、`/corecheck`、`/unitaudit`、`/compareaudit`、`/deckaudit`、`/snapshotdeleteaudit`，失败返回非零）。

组卡收尾专项回归：先构建，再执行 `tools\check-deck-fixes.bat`；在隔离目录测试快照和来源文件被占用、来源格式损坏、正常删除及列表半行裁剪。

版本改动专项回归：先构建，再执行 `tools\check-patch.bat`；它在 `_audit\patch-regression` 中使用复制的 EXE 和两个快照，检查界面响应、加载动画、三视角、搜索、语言切换、报告背景和图片、正反版本、快照刷新与失败状态。需要已安装 WebView2 Runtime 和两个对应的版本源目录。

诊断入口默认**离屏启动**：不进任务栏，结束后把前台还给原窗口；`/patch` 使用 WebView2 自身的截图接口合成报告区域。诊断截图不替代真实鼠标、键盘和高 DPI 验证。

## 验证摘要

- P0/P1：两对 HTML/weapons 逐字节（第二对仅 token Trim 少 18 字节）；20261023 Inspector 缓存逐字节一致；
- 跨版本显示名：20261016 独有 528 个黑鸟单位，目录模式 528 个回退 ID，快照 token 模式 0 个；
- 快照导入：目录导入缓存除 `name` 外与旧缓存逐字节一致；base.zip payload 一致；
- 组卡：BEL 8 栏 / 59 单位 / 3358 单位池；77 师团、77 预置卡组审计 0 错误；
- 卡组码：样例 `FhJlhox…` 176 字符 round-trip=true，35/35，AP 50/50；
- 单位列表：`/unitaudit` 验证中文“美国”506 条、代码“US”可搜、国家/栏位筛选、无结果、清除筛选、滚动条拖动映射、返回后搜索/筛选/选中/滚动保持；`unit-single-row`、`unit-cnsearch`、`unit-empty`、`unit-narrow`、`unit-20261016` 为实际截图。
- 单位对比：`/compareaudit` 验证跨版本有效/缺失、B 版本变化清空旧结果、同版本版本同步、单位 2 独立、AA、架设时间/齐射发数、字段三态、横向滚动；`compare-cross/same/missing/narrow` 为实际截图。
- 主页背景：`/homebgaudit` 验证 7 文件/7 缩略图、保存 40% 遮罩后重载、无背景保存、缺失/损坏图片拒绝、截断/类型错误/越界配置回退且保留原文件；`homebgdark/light/75/min/cyan/none` 为实际主页截图，`homebgsettings` 为设置窗口截图，`homebgdialog` 为实际主页尺寸预览，`homebgdialognone` 为无背景水印，`home-configured` 为保存后重启截图。未自动验证真实窗口 Apply/Cancel/Esc 与 DPI。
- 主页双模式：默认 BRIEFING；`home-briefing`/`home-en`/`home-hardcore` 为实际截图；`settings-ui-mode` 显示首页切换；无 `home-ui.json` 启动为简报，写入 hardcore 配置重启验证硬核；`homebg0` 验证 0% 遮罩亮图可读性；`homebgmin` 为 1120 输入尺寸截图；`homebgdialog` 预览复用当前布局。未做真实鼠标/Tab/Enter 与 DPI 手工验证。
- 单位详情：`/unitaudit` 样本 2K11 1 武器、SAS 4、M1 ABRAMS CP 6、Mi-8 3、F-16 3、Stalwart 0；验证类别概览、可用师团、武器选择与对比返回保留；`unit-M1A1-new`、`unit-K11-new`、`unit-SAS-new`、`unit-Mi8-new`、`unit-F16-new`、`unit-Stalwart-new`、`unit-detail-narrow`、`unit-single-column`、`unit-cyan-new`、`unit-avail-new`、`unit-en-new`、`unit-traits-new` 为实际截图。已接入 EN 详情/师团状态；点击、滚动、键盘和卡片折叠已做控件级回归，真实系统鼠标/键盘、125%/150%/200% 缩放及合成多特性 `+N` 边界仍未验证。
- 组卡复验：重复选择当前版本保持卡组/`dirty`；左池“+”完整位于列表内并可按中心点击；导入失败恢复原 `dirty`/搜索/滚动；明确 `UnitId` 不按名称替换，空 ID 不回退混算；删除当前快照前保护、删除失败不切换版本。隔离删除审计见 `/snapshotdeleteaudit`。
- 组卡：`/deckaudit` 验证 `MaxPack=3` 单位 `0/3 → 3/3 → 隐藏 → 移除后 1/3`、搜索/清除、空搜索、窄窗卡池/卡组切换；`deck-count-full`、`deck-search-empty`、`deck-narrow-pool`、`deck-narrow-new`、`deck-new` 为实际截图。未自动验证真实鼠标/键盘、未保存提示三个分支和 150%/200% DPI。
- 缩略图：20261023 版本 18 个代表单位分类抽样通过，包含原有类别和防空的履带、轮式、两栖、牵引、MANPAD 与直升机；构建后检查到 12 张嵌入资源。`shots\thumbnail-test.png` 展示 M1A1 装甲布局，`_audit\thumbnail-ui-check` 保存防空单位离屏绘制结果。未进行全单位分类、高 DPI 或完整交互验证。

## 截图

`shots\`：`home / versions / unit / unit-single-row / unit-cnsearch / unit-empty / unit-narrow / unit-20261016 / compare-cross / compare-same / compare-missing / compare-narrow / compare / unit-M1A1-new / unit-K11-new / unit-SAS-new / unit-Mi8-new / unit-F16-new / unit-Stalwart-new / unit-detail-narrow / unit-single-column / unit-cyan-new / unit-avail-new / unit-en-new / unit-traits-new / home-briefing / home-en / home-hardcore / homebg0 / homebgdark / homebglight / homebg75 / homebgmin / homebgcyan / homebgnone / homebgsettings / homebgdialog / homebgdialognone / home-configured / deck / deck-new / deck-narrow-pool / deck-narrow-new / deck-count-full / deck-search-empty / deckfilled / patch / other / settings / divisions / library / options`。

## 已知限制

- 版本改动需要 Microsoft Edge WebView2 Runtime；SDK 已嵌入 EXE，首次使用会在 `cache\webview2` 创建加载器和浏览器数据目录。若运行时缺失或初始化失败，界面显示错误，可在安装/修复运行时后重试。参见 [Microsoft WebView2 分发说明](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/distribution)。
- 版本报告图片优先从 WARNerd 本地资源读取，其次只读使用相邻 `VersionDiffTool` 的资源；缺图时状态栏显示缺失数量。预览文件存放在 `cache\patch-preview`，正常切换、重试或关闭程序时清理；异常退出可能留下临时文件。导出的 HTML 内嵌找到的图片，缺失资源无法自动补齐。
- EN 只切换副标题，界面文本仍中文；
- 单位对比使用可输入下拉查找，尚无独立国家/栏位筛选；
- 卡组代码导出按“栏位顺序”重排卡片，不保证与原始回放卡序逐字节一致，但可被游戏读取；
- 快照源目录缺失或有多个候选时需要人工选择；当前快照库均有唯一映射；
- 组卡：卡数用尽隐藏、搜索/清除、滚动条与窄窗口切换已做控件级回归；真实鼠标拖拽/键盘输入、150%/200% DPI、保存/载入/导入/切师团/切快照的未保存提示需在真实界面补测；`MaxPack` 缺失/0 的源数据语义未逐单位核对，界面统一显示 `—` 且不隐藏。
- 150%/200% DPI 未在真实缩放环境验证；完整 EN、离线报告内嵌资源仍未完成；
- 高分屏缩放未处理；ListView 原生白边 1px。



## 单位缩略图与装甲方向

单位详情的装甲卡使用侧视布局：上方为顶部装甲、左侧为正面、右侧为后部、下方为侧面。缩略图是类别示意图，并非每个单位的真实外观。12 张由内置 imagegen 生成的透明线稿保存在 `assets\unit-thumbnails`，构建时嵌入单 EXE。生成提示：深色界面用白色高对比简洁线稿、透明背景、居中、无文字或边框；分别绘制步兵、T-72、幻影 F1、AH-1F、FH-70、M109A2、BM-21、URAL-4320、工厂、M113、通古斯卡及 KS-19，车辆和飞机使用侧视图。

分类优先读取所选快照对应版本目录中的 `TacticalUnits.ndf` 的 `TagSet` 和移动类型：牵引式火炮使用 FH-70，机动火箭炮使用 BM-21，其余自行火炮使用 M109A2；防空栏中先识别飞机、直升机和步兵 MANPAD，再按可运输标签及移动类型区分 KS-19 牵引炮与通古斯卡自行防空。其他类别依据步兵、飞机、直升机、坦克、车辆标签及装甲类型识别。若版本目录无法找到，则按快照现有栏位和装甲信息粗略回退，可能无法准确区分特殊单位；无法辨别的防空单位不显示缩略图，ID 明确为 MANPAD 的仍使用步兵图。快照名称到目录的映射由 _sources.json 的 dir 字段显式绑定；缺失/多候选会报错；建筑缩略图仅在单位数据含建筑时显示，现有单位快照通常不含 FOB。
