/* WARNerd Web V1 Bilingual Dictionary (zh-CN / en-US) */
(function (root) {
  'use strict';

  var STRINGS = Object.freeze({
    'zh-CN': Object.freeze({
      brandSub: '公开静态版 · V1',
      modPatch: '补丁说明',
      modUnitDb: '单位库',
      modDeck: '组卡器',
      slotNext: 'W1-05',
      themeValley: '谷地黄',
      themeWuling: '武陵青',
      cornerSharp: '直角',
      cornerRound: '圆角',
      pairLabel: '版本对',
      importBtn: '导入本地 JSON',
      degradedBadge: '离线降级态 / OFFLINE DEGRADED',
      degradedText: '当前通过 file: 协议打开，同源静态分片抓取已禁用。可点击右侧导入本地完整 VDT JSON 包（≤ 20 MiB，仅在本地内存解析）。',
      kpiDivs: '变动师团',
      kpiUnits: '变动单位',
      kpiChanges: '总改动项',
      balBuff: '增强',
      balNeu: '调整',
      balNerf: '削弱',
      tabTldr: '省流版',
      tabUnits: '单位',
      tabDivisions: '师团',
      tabWeapons: '武器',
      tabMechanics: '机制',
      searchPlaceholder: '搜索单位、师团、武器或机制…',
      coalAll: '全部阵营',
      coalOther: '其他',
      impactAll: '全部倾向',
      impactBuff: '增强',
      impactNeu: '调整',
      impactNerf: '削弱',
      impactMixed: '混合',
      tldrHighlights: '关键亮点',
      tldrTopUnits: '重点单位改动',
      tldrTopWeapons: '重点武器改动',
      tldrDisabled: '当前版本对未导出省流版摘要（/no-tldr），已自动切换至师团视角。',
      loadingShard: '正在加载并校验分片…',
      retryBtn: '点击重试',
      shardFailed: '该分片加载失败，主界面及其他已加载数据不受影响。',
      emptyData: '当前筛选条件下无匹配条目。',
      emptyManifest: '当前清单暂无可用版本对，您可导入本地完整 VDT JSON 包浏览。',
      sourceSplit: '静态分片 · 已验签',
      sourceLocal: '本地完整包',
      sourceOffline: '离线单文件快照（只读）',
      unitsShowing: '显示',
      unitsTotal: '总计',
      unitDetailEmpty: '无附加明细项。',
      divUnitsTitle: '关联变动单位',
      mechComplete: '完整未截断',
      unitDbTitle: '公开单位库模块插槽（W1-05 就绪）',
      unitDbDesc: '已通过 WARNerdBridge 打通 public-unit-db-export-v1 三文件静态契约通道（manifest.json / units.json / codec-map.json，严格 79 师白名单与 sizeBytes + SHA-256 强校验）。W1-05 接入真实导出数据后自动激活。',
      unitDbProbeBtn: '检测公开单位库契约状态',
      unitDbProbeEmpty: '当前站点尚未挂载 W1-05 真实公开单位库产物，桥接通道与校验器已就绪。',
      unitDbProbeReady: '公开单位库契约校验通过：',
      deckTitle: '卡组编解码与组卡器插槽（W1-05 / W1-06 就绪）',
      deckDesc: '支持 deck-codec-golden-v1 输入清洗与安全边界校验（原始 ≤ 8,192 UTF-16 码元、清理后 ≤ 2,048 Base64 字符）。完整 79 师可视化组卡器与双向黄金编解码将于 W1-05 / W1-06 接入。',
      deckPlaceholder: '粘贴 WARNO 卡组码以验证格式与安全边界…',
      deckValidateBtn: '校验卡组码边界',
      deckEchoLabel: '已接收输入摘要（纯文本安全回显）：',
      'err.bridge_unavailable': '运行时桥接不可用。',
      'err.capability_unsupported': '当前运行模式或阶段暂不支持该能力。',
      'err.timeout': '数据请求超时，请稍后重试。',
      'err.aborted_stale': '已忽略过期的异步请求。',
      'err.network_offline': '网络不可达或请求失败。',
      'err.file_protocol_restricted': '当前处于 file: 离线降级态，已禁止同源网络请求。',
      'err.contract_version_unsupported': '数据契约主版本不受支持（仅接受 1.x.y）。',
      'err.contract_schema_invalid': '数据结构或安全校验未通过，已按 Fail-Closed 拒绝。',
      'err.audience_forbidden': '非公开受众数据（audience !== "public"），已强制阻断。',
      'err.integrity_hash_mismatch': '数据 SHA-256 完整性校验失败，已清除缓存并拒绝加载。',
      'err.integrity_size_mismatch': '数据字节长度校验失败，已清除缓存并拒绝加载。',
      'err.crypto_unavailable': '浏览器 Web Crypto SHA-256 不可用，生产完整性门禁拒绝继续。',
      'err.policy_fail_closed': '公开可见性策略校验未通过，已触发 Fail-Closed。',
      'err.action_forbidden': '非法或未授权的桥接动作已被阻断。',
      'err.origin_rejected': '路径越界或非同源请求已被拦截。',
      'err.url_scheme_blocked': '危险 URL 协议已被安全策略阻断。',
      'err.shard_not_found': '未找到目标分片文件（HTTP 404）。',
      'err.payload_too_large': '输入或数据文件超过安全体积上限。',
      'err.json_parse_error': 'JSON 解析失败或编码非严格 UTF-8。',
      'err.deck_codec_invalid': '卡组码格式无效或不符合规范 Base64。'
    }),
    'en-US': Object.freeze({
      brandSub: 'PUBLIC STATIC · V1',
      modPatch: 'Patch Notes',
      modUnitDb: 'Unit DB',
      modDeck: 'Deck Builder',
      slotNext: 'W1-05',
      themeValley: 'Valley',
      themeWuling: 'Wuling',
      cornerSharp: 'Sharp',
      cornerRound: 'Round',
      pairLabel: 'Pair',
      importBtn: 'Import Local JSON',
      degradedBadge: 'OFFLINE DEGRADED',
      degradedText: 'Opened over file: protocol. Same-origin shard fetching is disabled. Import a local full VDT JSON bundle (<= 20 MiB, processed strictly in memory).',
      kpiDivs: 'Divisions',
      kpiUnits: 'Units',
      kpiChanges: 'Total Changes',
      balBuff: 'Buff',
      balNeu: 'Adjust',
      balNerf: 'Nerf',
      tabTldr: 'TLDR',
      tabUnits: 'Units',
      tabDivisions: 'Divisions',
      tabWeapons: 'Weapons',
      tabMechanics: 'Mechanics',
      searchPlaceholder: 'Search units, divisions, weapons, mechanics...',
      coalAll: 'All Coalitions',
      coalOther: 'Other',
      impactAll: 'All Impact',
      impactBuff: 'Buff',
      impactNeu: 'Adjust',
      impactNerf: 'Nerf',
      impactMixed: 'Mixed',
      tldrHighlights: 'Key Highlights',
      tldrTopUnits: 'Notable Unit Changes',
      tldrTopWeapons: 'Notable Weapon Changes',
      tldrDisabled: 'TLDR summary was not exported for this version pair (/no-tldr). Switched to Divisions view.',
      loadingShard: 'Loading and verifying shard...',
      retryBtn: 'Retry',
      shardFailed: 'Failed to load this shard. The main page and cached views remain unaffected.',
      emptyData: 'No matching entries for current filters.',
      emptyManifest: 'No version pairs available in manifest. You may import a local full VDT JSON bundle.',
      sourceSplit: 'Static Shards · Verified',
      sourceLocal: 'Local Full Bundle',
      sourceOffline: 'Offline Single-File Snapshot (Read-Only)',
      unitsShowing: 'Showing',
      unitsTotal: 'Total',
      unitDetailEmpty: 'No additional detail entries.',
      divUnitsTitle: 'Affected Division Units',
      mechComplete: 'Complete (Untruncated)',
      unitDbTitle: 'Public Unit DB Module Slot (Ready for W1-05)',
      unitDbDesc: 'WARNerdBridge already implements the public-unit-db-export-v1 3-file contract channel (manifest.json / units.json / codec-map.json with 79-division policy and SHA-256 verification). Automatically activates once W1-05 connects real exports.',
      unitDbProbeBtn: 'Probe Public Unit DB Contract',
      unitDbProbeEmpty: 'No W1-05 public Unit DB artifacts mounted yet. Bridge channel and validators are ready.',
      unitDbProbeReady: 'Public Unit DB contract verified: ',
      deckTitle: 'Deck Codec & Builder Slot (Ready for W1-05 / W1-06)',
      deckDesc: 'Enforces deck-codec-golden-v1 input sanitization and limits (<= 8,192 raw UTF-16 code units, <= 2,048 cleaned Base64 chars). Full 79-division builder and golden codec bind in W1-05 / W1-06.',
      deckPlaceholder: 'Paste a WARNO deck code to validate safety bounds...',
      deckValidateBtn: 'Validate Deck Code Bounds',
      deckEchoLabel: 'Received input summary (safe plain-text echo): ',
      'err.bridge_unavailable': 'Runtime bridge is unavailable.',
      'err.capability_unsupported': 'This capability is unsupported in the current runtime or phase.',
      'err.timeout': 'Data request timed out. Please retry.',
      'err.aborted_stale': 'Superseded asynchronous request ignored.',
      'err.network_offline': 'Network offline or request failed.',
      'err.file_protocol_restricted': 'Same-origin fetch is disabled in file: offline degraded mode.',
      'err.contract_version_unsupported': 'Unsupported contract major version (only ^1.x.y accepted).',
      'err.contract_schema_invalid': 'Schema or security validation failed (Fail-Closed).',
      'err.audience_forbidden': 'Non-public audience blocked (audience !== "public").',
      'err.integrity_hash_mismatch': 'SHA-256 integrity verification failed. Cache cleared.',
      'err.integrity_size_mismatch': 'Byte size verification failed. Cache cleared.',
      'err.crypto_unavailable': 'Web Crypto SHA-256 is unavailable; production integrity gate refused.',
      'err.policy_fail_closed': 'Public visibility policy check failed (Fail-Closed).',
      'err.action_forbidden': 'Unknown or unauthorized bridge action rejected.',
      'err.origin_rejected': 'Path traversal or cross-origin request rejected.',
      'err.url_scheme_blocked': 'Blocked disallowed URL scheme.',
      'err.shard_not_found': 'Target shard was not found (HTTP 404).',
      'err.payload_too_large': 'Input or artifact exceeds safety size limit.',
      'err.json_parse_error': 'JSON parse error or invalid strict UTF-8 encoding.',
      'err.deck_codec_invalid': 'Deck code format is invalid or not standard Base64.'
    })
  });

  function normalizeLang(lang) {
    return lang === 'en-US' ? 'en-US' : 'zh-CN';
  }

  function t(lang, key) {
    var dict = STRINGS[normalizeLang(lang)];
    if (Object.prototype.hasOwnProperty.call(dict, key)) {
      return dict[key];
    }
    return key;
  }

  function locText(lang, obj, fallback) {
    if (typeof obj === 'string') return obj;
    if (obj && typeof obj === 'object') {
      var isEn = lang === 'en-US';
      var primary = isEn ? obj.en : obj.zh;
      var secondary = isEn ? obj.zh : obj.en;
      if (typeof primary === 'string' && primary.length > 0) return primary;
      if (typeof secondary === 'string' && secondary.length > 0) return secondary;
    }
    return typeof fallback === 'string' ? fallback : '';
  }

  root.WARNerdI18n = Object.freeze({
    normalizeLang: normalizeLang,
    t: t,
    locText: locText
  });
})(typeof globalThis !== 'undefined' ? globalThis : this);
