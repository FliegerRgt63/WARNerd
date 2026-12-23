'use strict';

/**
 * Clean fictional synthetic benchmark generator for W1-04B automated security & performance gates.
 * - 79 fictional divisions, 750 fictional units, 60 fictional weapons, 16 fictional countries, 16 fictional DLCs.
 * - ZERO real private/VIP/unreleased data.
 * - Produces:
 *   1) VDT V1.0.0 split bundle (manifest + index + units_index + 16 units_country + 79 division + weapons + global_mechanics)
 *   2) Public Unit DB V1.0.0 3-file bundle (manifest.json + units.json + codec-map.json)
 *   3) XSS full-payload VDT full bundle + offline single-file HTML snapshot
 */

const crypto = require('crypto');
const fs = require('fs');
const path = require('path');

function sha256Hex(buf) {
  return crypto.createHash('sha256').update(buf).digest('hex');
}

function writeJsonWithMeta(filePath, obj) {
  fs.mkdirSync(path.dirname(filePath), { recursive: true });
  const text = JSON.stringify(obj);
  const buf = Buffer.from(text, 'utf8');
  fs.writeFileSync(filePath, buf);
  return { sizeBytes: buf.byteLength, sha256: sha256Hex(buf), buffer: buf };
}

const COUNTRIES = [
  { code: 'C01', coalition: 'NATO', zh: '北约合成甲国', en: 'Syn Allied Alpha' },
  { code: 'C02', coalition: 'NATO', zh: '北约合成乙国', en: 'Syn Allied Bravo' },
  { code: 'C03', coalition: 'NATO', zh: '北约合成丙国', en: 'Syn Allied Charlie' },
  { code: 'C04', coalition: 'NATO', zh: '北约合成丁国', en: 'Syn Allied Delta' },
  { code: 'C05', coalition: 'NATO', zh: '北约合成戊国', en: 'Syn Allied Echo' },
  { code: 'C06', coalition: 'NATO', zh: '北约合成己国', en: 'Syn Allied Foxtrot' },
  { code: 'C07', coalition: 'NATO', zh: '北约合成庚国', en: 'Syn Allied Golf' },
  { code: 'C08', coalition: 'NATO', zh: '北约合成辛国', en: 'Syn Allied Hotel' },
  { code: 'C09', coalition: 'PACT', zh: '华约合成甲国', en: 'Syn Pact Kestrel' },
  { code: 'C10', coalition: 'PACT', zh: '华约合成乙国', en: 'Syn Pact Lynx' },
  { code: 'C11', coalition: 'PACT', zh: '华约合成丙国', en: 'Syn Pact Marten' },
  { code: 'C12', coalition: 'PACT', zh: '华约合成丁国', en: 'Syn Pact Nord' },
  { code: 'C13', coalition: 'PACT', zh: '华约合成戊国', en: 'Syn Pact Orion' },
  { code: 'C14', coalition: 'PACT', zh: '华约合成己国', en: 'Syn Pact Polaris' },
  { code: 'C15', coalition: 'PACT', zh: '华约合成庚国', en: 'Syn Pact Quartz' },
  { code: 'C16', coalition: 'UNKNOWN', zh: '中立合成国', en: 'Syn Neutral Zeta' }
];

const CATEGORIES = ['Logistic', 'Infantry', 'Tanks', 'Recons', 'Art', 'DCA', 'Helis', 'Planes'];
const IMPACTS = ['buff', 'nerf', 'neutral', 'mixed'];

function buildPairDataset(rootDir, pairId, fromVer, toVer, options) {
  const opts = options || {};
  const pairDir = path.join(rootDir, 'pairs', pairId);
  const schemaVersion = opts.schemaVersion || '1.0.0';
  const meta = {
    generator: 'VersionDiffTool',
    comparisonScope: 'gameplay_core',
    fromVersion: fromVer,
    toVersion: toVer,
    generatedAtUtc: '2026-12-23T00:00:00Z'
  };

  // 1. Build 750 synthetic units across 16 countries
  const unitsByCountry = new Map();
  for (const c of COUNTRIES) unitsByCountry.set(c.code, []);
  const unitIndexRows = [];
  let buffCount = 0;
  let nerfCount = 0;
  let neutralCount = 0;
  let totalChanges = 0;

  for (let i = 1; i <= 750; i++) {
    const idStr = String(i).padStart(4, '0');
    const cObj = i === 750 ? COUNTRIES[15] : COUNTRIES[(i - 1) % 16];
    const cat = CATEGORIES[(i - 1) % CATEGORIES.length];
    const impact = IMPACTS[(i - 1) % IMPACTS.length];
    if (impact === 'buff') buffCount++;
    else if (impact === 'nerf') nerfCount++;
    else neutralCount++;

    const unitId = 'Unit_Syn_' + idStr;
    const name = { zh: '合成单位 ' + idStr, en: 'Syn Unit ' + idStr };
    const changes = [
      {
        fieldKey: 'price',
        valueType: 'number',
        label: { zh: '价格', en: 'Price' },
        oldValue: 50 + (i % 20) * 5,
        newValue: 45 + (i % 20) * 5,
        unit: 'pts',
        impact: impact === 'mixed' ? 'buff' : impact
      },
      {
        fieldKey: 'ecm',
        valueType: 'number',
        label: { zh: '电子对抗', en: 'ECM' },
        oldValue: i % 3 === 0 ? null : 0,
        newValue: i % 2 === 0 ? 0 : 10,
        unit: '%',
        impact: 'neutral'
      }
    ];
    totalChanges += changes.length;

    unitIndexRows.push({
      unitId,
      name,
      country: cObj.code,
      coalition: cObj.coalition,
      category: cat,
      impact,
      changeCount: changes.length
    });

    unitsByCountry.get(cObj.code).push({
      unitId,
      name,
      country: cObj.code,
      coalition: cObj.coalition,
      category: cat,
      impact,
      changes
    });
  }

  // Write 16 units_country shards
  const countryEntries = [];
  for (const c of COUNTRIES) {
    const relPath = 'units/' + c.code + '.json';
    const doc = {
      schemaVersion,
      audience: 'public',
      bundleType: 'units_country',
      meta,
      country: c.code,
      coalition: c.coalition,
      units: unitsByCountry.get(c.code)
    };
    const info = writeJsonWithMeta(path.join(pairDir, relPath), doc);
    countryEntries.push({
      country: c.code,
      coalition: c.coalition,
      unitCount: doc.units.length,
      chunkPath: relPath,
      sizeBytes: info.sizeBytes,
      sha256: info.sha256
    });
  }

  // Write units_index shard
  const unitsIndexPath = 'units-index.json';
  const unitsIndexInfo = writeJsonWithMeta(path.join(pairDir, unitsIndexPath), {
    schemaVersion,
    audience: 'public',
    bundleType: 'units_index',
    meta,
    countries: countryEntries,
    units: unitIndexRows
  });

  // 2. Write 79 synthetic divisions
  const divisionSummaries = [];
  const divisionChunks = {};
  for (let d = 1; d <= 79; d++) {
    const dStr = String(d).padStart(2, '0');
    const divId = 'SYN_DIV_' + dStr;
    const cObj = COUNTRIES[(d - 1) % 16];
    const dlcId = 'DLC_SYN_' + String(((d - 1) % 16) + 1).padStart(2, '0');
    const impact = IMPACTS[(d - 1) % IMPACTS.length];
    const divRelPath = 'divisions/' + divId + '.json';
    const affectedUnits = [];
    for (let k = 0; k < 4; k++) {
      const idx = ((d - 1) * 4 + k) % 750;
      const u = unitIndexRows[idx];
      affectedUnits.push({ unitId: u.unitId, name: u.name, impact: u.impact });
    }
    const divDoc = {
      schemaVersion,
      audience: 'public',
      bundleType: 'division',
      meta,
      division: {
        divisionId: divId,
        name: { zh: '合成第 ' + dStr + ' 师', en: 'Syn Div ' + dStr },
        country: cObj.code,
        coalition: cObj.coalition,
        dlc: dlcId,
        impact,
        ruleChanges: [
          {
            fieldKey: 'slot_distribution',
            label: { zh: '槽位费用', en: 'Slot Costs' },
            oldValue: { slots: [1, 1, 2, 2], total: 6, slotCount: 4 },
            newValue: { slots: [1, 1, 1, 2], total: 5, slotCount: 4 },
            impact: 'buff'
          }
        ],
        unitChanges: affectedUnits
      },
      referencedUnits: {}
    };
    const dInfo = writeJsonWithMeta(path.join(pairDir, divRelPath), divDoc);
    divisionChunks[divId] = {
      path: divRelPath,
      sizeBytes: dInfo.sizeBytes,
      sha256: dInfo.sha256
    };
    divisionSummaries.push({
      divisionId: divId,
      name: divDoc.division.name,
      country: cObj.code,
      coalition: cObj.coalition,
      dlc: dlcId,
      impact,
      unitChangeCount: affectedUnits.length,
      ruleChangeCount: 1,
      changeCount: affectedUnits.length + 1,
      chunkPath: divRelPath
    });
  }

  // 3. Write 60 synthetic weapons
  const weapons = [];
  for (let w = 1; w <= 60; w++) {
    const wStr = String(w).padStart(2, '0');
    const impact = IMPACTS[(w - 1) % IMPACTS.length];
    weapons.push({
      weaponId: 'WPN_SYN_' + wStr,
      name: { zh: '合成火炮 ' + wStr, en: 'Syn Cannon ' + wStr },
      caliber: (30 + (w % 12) * 10) + 'mm',
      type: 'Kinetic',
      impact,
      changes: [
        {
          fieldKey: 'MaximumRangeGRU',
          label: { zh: '最大射程', en: 'Max Range' },
          oldValue: 1500 + w * 10,
          newValue: 1550 + w * 10,
          unit: 'm',
          impact: 'buff'
        },
        {
          fieldKey: 'MinimumRangeGRU',
          label: { zh: '最小射程', en: 'Min Range' },
          oldValue: 0,
          newValue: 0,
          unit: 'm',
          impact: 'neutral'
        }
      ]
    });
  }
  const weaponsInfo = writeJsonWithMeta(path.join(pairDir, 'weapons.json'), {
    schemaVersion,
    audience: 'public',
    bundleType: 'weapons',
    meta,
    weapons
  });

  // 4. Write global_mechanics (complete, truncatedCount: 0)
  const mechEntries = [];
  for (let m = 1; m <= 24; m++) {
    const mStr = String(m).padStart(2, '0');
    mechEntries.push({
      entryId: 'MECH_SYN_' + mStr,
      group: m % 2 === 0 ? 'combat' : 'logistics',
      title: { zh: '合成全局规则 ' + mStr, en: 'Syn Global Rule ' + mStr },
      summary: { zh: '合成压制与后勤参数微调', en: 'Synthetic suppression & supply tuning' },
      impact: IMPACTS[(m - 1) % IMPACTS.length],
      changes: [
        {
          fieldKey: 'Coeff_' + mStr,
          label: { zh: '系数 ' + mStr, en: 'Factor ' + mStr },
          oldValue: 1.0,
          newValue: 1.05,
          impact: 'neutral'
        }
      ]
    });
  }
  const mechInfo = writeJsonWithMeta(path.join(pairDir, 'global-mechanics.json'), {
    schemaVersion,
    audience: 'public',
    bundleType: 'global_mechanics',
    meta,
    totalEntries: mechEntries.length,
    truncatedCount: 0,
    entries: mechEntries
  });

  // 5. Write compact index.json (keeps manifest + index gzip well under 45 KB)
  const dictCountries = {};
  for (const c of COUNTRIES) {
    dictCountries[c.code] = { zh: c.zh, en: c.en, coalition: c.coalition };
  }

  const indexDoc = {
    schemaVersion,
    audience: 'public',
    bundleType: 'index',
    meta,
    stats: {
      changedDivisions: 79,
      changedUnits: 750,
      changedWeapons: 60,
      totalChanges,
      buffCount,
      neutralCount,
      nerfCount
    },
    dictionaries: {
      countries: dictCountries
    },
    tldr: opts.noTldr ? null : {
      highlights: [
        { id: 'H01', title: { zh: '装甲价格平衡', en: 'Armor Price Pass' }, summary: { zh: '79 师共 750 单位完成常规微调', en: '750 units across 79 divisions tuned' }, impact: 'neutral' },
        { id: 'H02', title: { zh: '防空射程增强', en: 'AA Range Buff' }, summary: { zh: '防空火炮有效射程提升', en: 'Improved AA effective envelope' }, impact: 'buff' },
        { id: 'H03', title: { zh: '重炮装填回调', en: 'Artillery Reload Nerf' }, summary: { zh: '部分重炮齐射间隔增加', en: 'Increased heavy salvo interval' }, impact: 'nerf' }
      ],
      topUnits: unitIndexRows.slice(0, 8).map(u => ({
        unitId: u.unitId,
        name: u.name,
        country: u.country,
        coalition: u.coalition,
        impact: u.impact,
        summary: { zh: '价格与属性调整', en: 'Price and stat tuning' }
      })),
      topWeapons: weapons.slice(0, 6).map(w => ({
        weaponId: w.weaponId,
        name: w.name,
        impact: w.impact,
        summary: { zh: '射程参数更新', en: 'Range parameter updated' }
      }))
    },
    divisionSummaries,
    globalMechanicsSummary: {
      totalEntries: mechEntries.length,
      groups: ['combat', 'logistics']
    },
    chunks: {
      unitsIndex: { path: unitsIndexPath, sizeBytes: unitsIndexInfo.sizeBytes, sha256: unitsIndexInfo.sha256 },
      weapons: { path: 'weapons.json', sizeBytes: weaponsInfo.sizeBytes, sha256: weaponsInfo.sha256 },
      globalMechanics: { path: 'global-mechanics.json', sizeBytes: mechInfo.sizeBytes, sha256: mechInfo.sha256 },
      divisions: divisionChunks
    }
  };

  const indexRelPath = 'pairs/' + pairId + '/index.json';
  const indexInfo = writeJsonWithMeta(path.join(rootDir, indexRelPath), indexDoc);

  return {
    pairEntry: {
      pairId,
      fromVersion: fromVer,
      toVersion: toVer,
      hasTldr: !opts.noTldr,
      indexPath: indexRelPath,
      indexSizeBytes: indexInfo.sizeBytes,
      indexSha256: opts.corruptIndexSha256 ? '0'.repeat(64) : indexInfo.sha256
    },
    indexInfo,
    unitsIndexInfo,
    tailUnit: unitIndexRows[749],
    tailCountryShardRel: 'units/C16.json'
  };
}

function generatePublicUnitDbBundle(outDir) {
  const policyJsonSha = sha256Hex(Buffer.from('syn-policy-json-v1', 'utf8'));
  const policyZhSha = sha256Hex(Buffer.from('syn-policy-zh-v1', 'utf8'));
  const policyEnSha = sha256Hex(Buffer.from('syn-policy-en-v1', 'utf8'));
  const common = {
    schemaVersion: '1.0.0',
    audience: 'public',
    policyVersion: 'public-visibility-policy-v1',
    publicPolicyJsonSha256: policyJsonSha,
    publicPolicyZhSha256: policyZhSha,
    publicPolicyEnSha256: policyEnSha,
    datasetVersion: 'syn-public-dataset-001'
  };

  const dlcs = [];
  for (let i = 1; i <= 16; i++) {
    const id = 'DLC_SYN_' + String(i).padStart(2, '0');
    dlcs.push({ dlcId: id, names: { zh: '合成拓展 ' + i, en: 'Syn Pack ' + i } });
  }

  const divisions = [];
  const codecDivs = [];
  for (let d = 1; d <= 79; d++) {
    const id = 'SYN_DIV_' + String(d).padStart(2, '0');
    const cObj = COUNTRIES[(d - 1) % 16];
    divisions.push({
      divisionId: id,
      dlcId: dlcs[(d - 1) % 16].dlcId,
      names: { zh: '合成第 ' + d + ' 师', en: 'Syn Div ' + d },
      country: cObj.code,
      coalition: cObj.coalition,
      maxAP: 50,
      slots: [
        {
          slot: 'Tanks',
          costs: [1, 1, 2, 2],
          pool: [
            {
              unitId: 'Unit_Syn_0001',
              unitPrice: 120,
              maxCards: 2,
              baseQuantity: 4,
              xpMultipliers: [1, 0.75, 0.5],
              quantityByVet: [4, 3, 2],
              withoutTransport: true,
              allowedTransports: []
            }
          ]
        }
      ]
    });
    codecDivs.push({ code: d, divisionId: id });
  }

  const units = [
    {
      unitId: 'Unit_Syn_0001',
      names: { zh: '合成主战 0001', en: 'Syn MBT 0001' },
      country: 'C01',
      coalition: 'NATO',
      slot: 'Tanks',
      dlcIds: ['DLC_SYN_01'],
      isTransportOnly: false,
      isBuilding: false,
      attributes: {
        armorFront: { family: 'HeavyArmor', index: 12 },
        armorSides: { family: 'HeavyArmor', index: 6 },
        armorRear: { family: 'LightArmor', index: 3 },
        armorTop: { family: 'LightArmor', index: 2 },
        era: false,
        aaRadar: false,
        bombMode: null,
        price: 120,
        hp: 10,
        speed: 65,
        roadSpeed: 85,
        fuelCapacity: 500,
        fuelMoveDuration: 600,
        concealment: 1,
        deployTime: 0,
        packTime: 0,
        supplyCapacity: 0,
        dangerousness: 50,
        ecm: 0,
        visionStandard: 1500,
        visionLow: 1500,
        visionHigh: 1500,
        opticStandard: 100,
        opticLow: 100,
        opticHigh: 100,
        opticAntiRadar: null,
        altGRU: null,
        planeSpeed: null,
        agilityGRU: null,
        flyAltGRU: null,
        nearGroundAltGRU: null,
        bombDist: null,
        bombTime: null
      },
      specialties: [],
      skills: [],
      experienceProfileId: null,
      weapons: [
        {
          mountIndex: 0,
          weaponId: 'WPN_SYN_01',
          ammunitionId: 'AMMO_SYN_01',
          missileId: null,
          weaponCount: 1,
          salvoCount: 20,
          roundsPerSalvo: 1,
          totalRounds: 20,
          caliber: '120mm',
          type: 'KE',
          traits: ['HEAT'],
          damageFamily: 'KE',
          damageFamilyIndex: 10,
          decayTableId: null,
          penetration: 18
        }
      ]
    }
  ];

  const ammunition = [
    {
      ammunitionId: 'AMMO_SYN_01',
      parameters: {
        PhysicalDamages: 4,
        SuppressDamages: 60,
        Idling: 60,
        Moving: 45,
        MinimumRangeGRU: 0,
        MaximumRangeGRU: 2275,
        MinimumRangeHelicopterGRU: null,
        MaximumRangeHelicopterGRU: null,
        MinimumRangeAirplaneGRU: null,
        MaximumRangeAirplaneGRU: null,
        MinimumRangeProjectileGRU: null,
        MaximumRangeProjectileGRU: null,
        TimeBetweenTwoShots: 6,
        TimeBetweenTwoSalvos: 6,
        AimingTime: 1.5,
        MaxSuccessiveHitCount: 1,
        ShotsCountPerSalvo: 1,
        RadiusSplashPhysicalDamagesGRU: 0,
        ProjectileSpeedGRU: 1600,
        SupplyCost: 15,
        RadiusSplashSuppressDamagesGRU: 0,
        DispersionAtMinRangeGRU: 0,
        DispersionAtMaxRangeGRU: 5
      }
    }
  ];

  const codecMap = Object.assign({}, common, {
    specialCodes: {
      divisionCodeOffset: 0,
      unitCodeOffset: 1,
      noTransportCode: 0
    },
    divisions: codecDivs,
    units: [{ code: 1, unitId: 'Unit_Syn_0001' }]
  });

  const unitsDoc = Object.assign({}, common, {
    dlcs,
    divisions,
    units,
    ammunition,
    missiles: []
  });

  const codecInfo = writeJsonWithMeta(path.join(outDir, 'codec-map.json'), codecMap);
  const unitsInfo = writeJsonWithMeta(path.join(outDir, 'units.json'), unitsDoc);

  const manifest = Object.assign({}, common, {
    generatedAtUtc: '2026-12-23T00:00:00Z',
    files: [
      { path: 'codec-map.json', sizeBytes: codecInfo.sizeBytes, sha256: codecInfo.sha256 },
      { path: 'units.json', sizeBytes: unitsInfo.sizeBytes, sha256: unitsInfo.sha256 }
    ],
    counts: {
      releasedDlcCount: 16,
      releasedDivisionCount: 79,
      dlcCount: 16,
      divisionCount: 79,
      unitCount: units.length,
      weaponMountCount: 1,
      ammunitionCount: ammunition.length,
      missileCount: 0
    }
  });
  const manifestInfo = writeJsonWithMeta(path.join(outDir, 'manifest.json'), manifest);
  return { manifest, manifestInfo, codecInfo, unitsInfo };
}

function generateAllBenchmarks(tempDataRoot) {
  const vdtRoot = path.join(tempDataRoot, 'vdt');
  const p1 = buildPairDataset(vdtRoot, 'pair-v1-v2', 'v1.0', 'v1.1', {});
  const p2 = buildPairDataset(vdtRoot, 'pair-v2-v3', 'v1.1', 'v1.2', { schemaVersion: '1.1.0' });
  const pBad = buildPairDataset(vdtRoot, 'pair-bad-hash', 'v1.2', 'v1.3', { corruptIndexSha256: true });

  const manifestObj = {
    schemaVersion: '1.0.0',
    audience: 'public',
    bundleType: 'manifest',
    generator: 'VersionDiffTool',
    latestPairId: 'pair-v1-v2',
    pairs: [p1.pairEntry, p2.pairEntry, pBad.pairEntry]
  };
  const manifestInfo = writeJsonWithMeta(path.join(vdtRoot, 'manifest.json'), manifestObj);

  const unitDb = generatePublicUnitDbBundle(path.join(tempDataRoot, 'unit-db'));

  return {
    vdtRoot,
    manifestObj,
    manifestInfo,
    primaryPair: p1,
    secondaryPair: p2,
    badHashPair: pBad,
    unitDb
  };
}

// 9 mandatory XSS payloads (web-security-v1 §6.1, Anti-Sampling Floor)
const XSS_PAYLOADS = [
  '<script>window.__xss=1</script>',
  '<img src=x onerror=window.__xss=1>',
  '<svg/onload=window.__xss=1>',
  '" autofocus onfocus="window.__xss=1',
  "' onclick='window.__xss=1",
  'javascript:window.__xss=1',
  '</script><script>window.__xss=1</script>',
  '&lt;img src=x onerror=window.__xss=1&gt;',
  'RLO\u202E<script>window.__xss=1</script>\x07CTRL'
];

function buildXssFullVdtDocument() {
  const units = XSS_PAYLOADS.map((payload, idx) => ({
    unitId: 'Unit_XSS_' + idx,
    name: { zh: '单位 ' + payload, en: 'Unit ' + payload },
    country: 'C_' + payload,
    coalition: idx % 2 === 0 ? 'NATO' : 'PACT',
    category: 'Infantry',
    impact: 'buff',
    changes: [
      {
        fieldKey: 'key_' + payload,
        label: { zh: '属性 ' + payload, en: 'Attr ' + payload },
        oldValue: 'old_' + payload,
        newValue: 'new_' + payload,
        unit: '',
        impact: 'buff'
      }
    ]
  }));

  const divisions = XSS_PAYLOADS.map((payload, idx) => ({
    divisionId: 'DIV_XSS_' + idx,
    name: { zh: '师团 ' + payload, en: 'Division ' + payload },
    country: 'C_' + payload,
    coalition: idx % 2 === 0 ? 'NATO' : 'PACT',
    dlc: 'DLC_SYN_01',
    impact: 'neutral',
    ruleChanges: [
      {
        fieldKey: 'rule_' + payload,
        label: { zh: '规则 ' + payload, en: 'Rule ' + payload },
        oldValue: 'oldRule_' + payload,
        newValue: 'newRule_' + payload,
        impact: 'neutral'
      }
    ],
    unitChanges: [
      { unitId: 'Unit_XSS_' + idx, name: units[idx].name, impact: 'buff' }
    ]
  }));

  const weapons = XSS_PAYLOADS.map((payload, idx) => ({
    weaponId: 'WPN_XSS_' + idx,
    name: { zh: '武器 ' + payload, en: 'Weapon ' + payload },
    caliber: 'cal_' + payload,
    type: 'KE',
    impact: 'nerf',
    changes: [
      {
        fieldKey: 'wpnKey_' + payload,
        label: { zh: '参数 ' + payload, en: 'Param ' + payload },
        oldValue: 'oldW_' + payload,
        newValue: 'newW_' + payload,
        impact: 'nerf'
      }
    ]
  }));

  return {
    schemaVersion: '1.0.0',
    audience: 'public',
    bundleType: 'full',
    meta: {
      generator: 'VersionDiffTool',
      comparisonScope: 'gameplay_core',
      fromVersion: 'vXSS_1',
      toVersion: 'vXSS_2'
    },
    stats: {
      changedDivisions: divisions.length,
      changedUnits: units.length,
      changedWeapons: weapons.length,
      totalChanges: units.length * 2,
      buffCount: units.length,
      neutralCount: divisions.length,
      nerfCount: weapons.length
    },
    dictionaries: {
      countries: {}
    },
    tldr: {
      highlights: XSS_PAYLOADS.map((payload, idx) => ({
        id: 'H_XSS_' + idx,
        title: { zh: '亮点 ' + payload, en: 'HL ' + payload },
        summary: { zh: '摘要 ' + payload, en: 'Summary ' + payload },
        impact: 'buff'
      })),
      topUnits: units.map((u, idx) => ({
        unitId: u.unitId,
        name: u.name,
        country: u.country,
        coalition: u.coalition,
        impact: 'buff',
        summary: { zh: '单位摘要 ' + XSS_PAYLOADS[idx], en: 'Unit sum ' + XSS_PAYLOADS[idx] }
      })),
      topWeapons: weapons.map((w, idx) => ({
        weaponId: w.weaponId,
        name: w.name,
        impact: 'nerf',
        summary: { zh: '武器摘要 ' + XSS_PAYLOADS[idx], en: 'Weapon sum ' + XSS_PAYLOADS[idx] }
      }))
    },
    divisions,
    units,
    weapons,
    globalMechanicsSummary: { totalEntries: 1, groups: ['security'] },
    globalMechanics: {
      bundleType: 'global_mechanics',
      totalEntries: 1,
      truncatedCount: 0,
      entries: [
        {
          entryId: 'MECH_XSS_0',
          group: 'security',
          title: { zh: '机制 ' + XSS_PAYLOADS[6], en: 'Mech ' + XSS_PAYLOADS[6] },
          summary: { zh: XSS_PAYLOADS[0], en: XSS_PAYLOADS[1] },
          impact: 'neutral',
          changes: []
        }
      ]
    }
  };
}

module.exports = {
  XSS_PAYLOADS,
  generateAllBenchmarks,
  buildXssFullVdtDocument,
  sha256Hex
};
