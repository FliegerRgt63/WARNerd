/* WARNerd Web V1 — VDT V1.0.0 Unified Read-Only Model Adapter
 * Handles both split bundles (manifest -> index -> lazy shards) and full bundles.
 * Preserves null ('—') vs numeric 0 ('0'), independent 3-tier coalition semantics, and upstream impact.
 */
(function (root) {
  'use strict';

  var VALID_IMPACTS = Object.freeze({
    buff: 'buff',
    nerf: 'nerf',
    neutral: 'neutral',
    mixed: 'mixed'
  });

  function normalizeCoalition(raw) {
    if (raw === 'NATO' || raw === 'PACT') return raw;
    return 'OTHER'; // Maps "UNKNOWN" and "" to OTHER without overwriting source fields
  }

  function normalizeImpact(raw) {
    return Object.prototype.hasOwnProperty.call(VALID_IMPACTS, raw) ? raw : 'neutral';
  }

  function formatValue(val, unit) {
    if (val === null || val === undefined) {
      return '—';
    }
    if (typeof val === 'boolean') {
      return val ? 'true' : 'false';
    }
    if (typeof val === 'number') {
      var s = Number.isFinite(val) ? String(val) : '—';
      return unit ? (s + ' ' + unit) : s;
    }
    if (typeof val === 'object') {
      if (typeof val.family === 'string' && typeof val.index === 'number') {
        return val.family + ':' + val.index;
      }
      if (Array.isArray(val.slots)) {
        return val.slots.join(' / ') + (typeof val.total === 'number' ? (' (Σ ' + val.total + ')') : '');
      }
      if (Array.isArray(val)) {
        return val.join(', ');
      }
      return '[obj]';
    }
    var text = String(val);
    return unit ? (text + ' ' + unit) : text;
  }

  function coalitionIconPath(coal) {
    if (coal === 'NATO') return 'assets/icons/coalition-nato.svg';
    if (coal === 'PACT') return 'assets/icons/coalition-pact.svg';
    return 'assets/icons/coalition-other.svg';
  }

  function createSessionFromSplit(manifest, pair, indexDoc, pairBaseUrl) {
    var divSummaryMap = new Map();
    var divList = Array.isArray(indexDoc.divisionSummaries) ? indexDoc.divisionSummaries : [];
    for (var i = 0; i < divList.length; i++) {
      if (divList[i] && typeof divList[i].divisionId === 'string') {
        divSummaryMap.set(divList[i].divisionId, divList[i]);
      }
    }

    var countryMap = new Map();
    var dictCountries = indexDoc.dictionaries && indexDoc.dictionaries.countries ? indexDoc.dictionaries.countries : {};
    var cKeys = Object.keys(dictCountries);
    for (var c = 0; c < cKeys.length; c++) {
      countryMap.set(cKeys[c], dictCountries[cKeys[c]]);
    }

    return {
      sourceKind: 'split',
      sourceLabel: pair.pairId,
      pairId: pair.pairId,
      pairBaseUrl: pairBaseUrl,
      meta: indexDoc.meta,
      stats: indexDoc.stats || {},
      tldr: indexDoc.tldr || null,
      hasTldr: Boolean(pair.hasTldr && indexDoc.tldr),
      divisionSummaries: divList,
      divisionSummaryMap: divSummaryMap,
      countryMap: countryMap,
      globalMechanicsSummary: indexDoc.globalMechanicsSummary || { totalEntries: 0, groups: [] },
      chunks: indexDoc.chunks || {},
      // Lazy-loaded shard caches scoped to this committed session
      unitsIndex: null,
      unitCountryShards: new Map(), // countryCode -> units_country doc
      unitDetailMap: new Map(),     // unitId -> full unit diff object
      divisionShards: new Map(),    // divisionId -> division doc
      weaponsDoc: null,
      mechanicsDoc: null
    };
  }

  function createSessionFromFull(fullDoc, sourceKind, sourceLabel) {
    var divList = Array.isArray(fullDoc.divisions) ? fullDoc.divisions : [];
    var divSummaryMap = new Map();
    var divisionShards = new Map();
    var divisionSummaries = [];

    for (var i = 0; i < divList.length; i++) {
      var d = divList[i];
      if (!d || typeof d.divisionId !== 'string') continue;
      var summary = {
        divisionId: d.divisionId,
        name: d.name || { zh: d.divisionId, en: d.divisionId },
        country: d.country || '',
        coalition: d.coalition || 'UNKNOWN',
        dlc: d.dlc || '',
        impact: normalizeImpact(d.impact),
        unitChangeCount: typeof d.unitChangeCount === 'number' ? d.unitChangeCount : (Array.isArray(d.unitChanges) ? d.unitChanges.length : 0),
        ruleChangeCount: typeof d.ruleChangeCount === 'number' ? d.ruleChangeCount : (Array.isArray(d.ruleChanges) ? d.ruleChanges.length : 0),
        changeCount: typeof d.changeCount === 'number' ? d.changeCount : 0
      };
      divisionSummaries.push(summary);
      divSummaryMap.set(d.divisionId, summary);
      divisionShards.set(d.divisionId, {
        bundleType: 'division',
        division: d,
        referencedUnits: fullDoc.referencedUnits || {}
      });
    }

    var countryMap = new Map();
    var dictCountries = fullDoc.dictionaries && fullDoc.dictionaries.countries ? fullDoc.dictionaries.countries : {};
    var cKeys = Object.keys(dictCountries);
    for (var c = 0; c < cKeys.length; c++) {
      countryMap.set(cKeys[c], dictCountries[cKeys[c]]);
    }

    var unitDetailMap = new Map();
    var unitRows = [];
    var rawUnits = Array.isArray(fullDoc.units) ? fullDoc.units : [];
    for (var u = 0; u < rawUnits.length; u++) {
      var unit = rawUnits[u];
      if (!unit || typeof unit.unitId !== 'string') continue;
      unitDetailMap.set(unit.unitId, unit);
      unitRows.push({
        unitId: unit.unitId,
        name: unit.name || { zh: unit.unitId, en: unit.unitId },
        country: unit.country || '',
        coalition: unit.coalition || 'UNKNOWN',
        category: unit.category || '',
        impact: normalizeImpact(unit.impact),
        changeCount: Array.isArray(unit.changes) ? unit.changes.length : (typeof unit.changeCount === 'number' ? unit.changeCount : 0)
      });
    }

    return {
      sourceKind: sourceKind || 'local',
      sourceLabel: sourceLabel || (fullDoc.meta.fromVersion + ' -> ' + fullDoc.meta.toVersion),
      pairId: '__local__',
      pairBaseUrl: '',
      meta: fullDoc.meta,
      stats: fullDoc.stats || {},
      tldr: fullDoc.tldr || null,
      hasTldr: Boolean(fullDoc.tldr),
      divisionSummaries: divisionSummaries,
      divisionSummaryMap: divSummaryMap,
      countryMap: countryMap,
      globalMechanicsSummary: fullDoc.globalMechanicsSummary || {
        totalEntries: fullDoc.globalMechanics && Array.isArray(fullDoc.globalMechanics.entries) ? fullDoc.globalMechanics.entries.length : 0,
        groups: []
      },
      chunks: {},
      unitsIndex: {
        bundleType: 'units_index',
        countries: [],
        units: unitRows
      },
      unitCountryShards: new Map(),
      unitDetailMap: unitDetailMap,
      divisionShards: divisionShards,
      weaponsDoc: {
        bundleType: 'weapons',
        weapons: Array.isArray(fullDoc.weapons) ? fullDoc.weapons : []
      },
      mechanicsDoc: fullDoc.globalMechanics || {
        bundleType: 'global_mechanics',
        totalEntries: 0,
        truncatedCount: 0,
        entries: []
      }
    };
  }

  function matchesPlainQuery(haystackParts, queryLower) {
    if (!queryLower) return true;
    for (var i = 0; i < haystackParts.length; i++) {
      var part = haystackParts[i];
      if (typeof part === 'string' && part.length > 0 && part.toLowerCase().indexOf(queryLower) >= 0) {
        return true;
      }
    }
    return false;
  }

  function filterUnits(units, filters) {
    var q = (filters.query || '').trim().toLowerCase();
    var coal = filters.coalition || 'ALL';
    var impact = filters.impact || 'ALL';
    if (!q && coal === 'ALL' && impact === 'ALL') {
      return units;
    }
    var out = [];
    for (var i = 0; i < units.length; i++) {
      var u = units[i];
      if (coal !== 'ALL' && normalizeCoalition(u.coalition) !== coal) continue;
      if (impact !== 'ALL' && normalizeImpact(u.impact) !== impact) continue;
      if (q) {
        var nameZh = u.name && typeof u.name.zh === 'string' ? u.name.zh : '';
        var nameEn = u.name && typeof u.name.en === 'string' ? u.name.en : '';
        if (!matchesPlainQuery([u.unitId, nameZh, nameEn, u.country, u.category], q)) continue;
      }
      out.push(u);
    }
    return out;
  }

  function filterDivisions(divs, filters) {
    var q = (filters.query || '').trim().toLowerCase();
    var coal = filters.coalition || 'ALL';
    var impact = filters.impact || 'ALL';
    if (!q && coal === 'ALL' && impact === 'ALL') {
      return divs;
    }
    var out = [];
    for (var i = 0; i < divs.length; i++) {
      var d = divs[i];
      if (coal !== 'ALL' && normalizeCoalition(d.coalition) !== coal) continue;
      if (impact !== 'ALL' && normalizeImpact(d.impact) !== impact) continue;
      if (q) {
        var nameZh = d.name && typeof d.name.zh === 'string' ? d.name.zh : '';
        var nameEn = d.name && typeof d.name.en === 'string' ? d.name.en : '';
        if (!matchesPlainQuery([d.divisionId, nameZh, nameEn, d.country, d.dlc], q)) continue;
      }
      out.push(d);
    }
    return out;
  }

  function filterWeapons(weapons, filters) {
    var q = (filters.query || '').trim().toLowerCase();
    var impact = filters.impact || 'ALL';
    if (!q && impact === 'ALL') {
      return weapons;
    }
    var out = [];
    for (var i = 0; i < weapons.length; i++) {
      var w = weapons[i];
      if (impact !== 'ALL' && normalizeImpact(w.impact) !== impact) continue;
      if (q) {
        var nameZh = w.name && typeof w.name.zh === 'string' ? w.name.zh : '';
        var nameEn = w.name && typeof w.name.en === 'string' ? w.name.en : '';
        if (!matchesPlainQuery([w.weaponId, nameZh, nameEn, w.caliber, w.type], q)) continue;
      }
      out.push(w);
    }
    return out;
  }

  function filterMechanics(entries, filters) {
    var q = (filters.query || '').trim().toLowerCase();
    var impact = filters.impact || 'ALL';
    if (!q && impact === 'ALL') {
      return entries;
    }
    var out = [];
    for (var i = 0; i < entries.length; i++) {
      var m = entries[i];
      if (impact !== 'ALL' && normalizeImpact(m.impact) !== impact) continue;
      if (q) {
        var titleZh = m.title && typeof m.title.zh === 'string' ? m.title.zh : '';
        var titleEn = m.title && typeof m.title.en === 'string' ? m.title.en : '';
        var summaryZh = m.summary && typeof m.summary.zh === 'string' ? m.summary.zh : '';
        var summaryEn = m.summary && typeof m.summary.en === 'string' ? m.summary.en : '';
        if (!matchesPlainQuery([m.entryId, m.group, titleZh, titleEn, summaryZh, summaryEn], q)) continue;
      }
      out.push(m);
    }
    return out;
  }

  root.WARNerdVdtModel = Object.freeze({
    normalizeCoalition: normalizeCoalition,
    normalizeImpact: normalizeImpact,
    formatValue: formatValue,
    coalitionIconPath: coalitionIconPath,
    createSessionFromSplit: createSessionFromSplit,
    createSessionFromFull: createSessionFromFull,
    filterUnits: filterUnits,
    filterDivisions: filterDivisions,
    filterWeapons: filterWeapons,
    filterMechanics: filterMechanics
  });
})(typeof globalThis !== 'undefined' ? globalThis : this);
