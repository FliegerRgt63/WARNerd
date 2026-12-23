/* WARNerd Web V1 Main Application Controller
 * Pure static, zero innerHTML/outerHTML/insertAdjacentHTML, zero inline handlers,
 * strict CSP (script-src 'self', style-src 'self', img-src 'self'),
 * B-01/B-02 monotonic switchSeq atomic commit, virtualized 750-unit viewport.
 */
(function (root) {
  'use strict';

  var BridgeLib = root.WARNerdBridge;
  var I18n = root.WARNerdI18n;
  var Model = root.WARNerdVdtModel;

  var SEARCH_DEBOUNCE_MS = 130; // Strictly within W1-04 gate 120-150 ms
  var UNIT_ROW_HEIGHT = 55;
  var UNIT_EXPANDED_EXTRA_HEIGHT = 175;
  var UNIT_OVERSCAN = 8;
  var VALID_MODULES = Object.freeze({ patch: true, 'units-db': true, deck: true });
  var VALID_TABS = Object.freeze({ tldr: true, units: true, divisions: true, weapons: true, mechanics: true });

  var state = {
    bridge: null,
    caps: null,
    lang: 'zh-CN',
    theme: 'valley',
    corners: 'sharp',
    module: 'patch',
    tab: 'tldr',
    filters: {
      query: '',
      coalition: 'ALL',
      impact: 'ALL'
    },
    manifest: null,
    manifestBaseUrl: '',
    session: null,
    coldError: null,
    expandedUnitId: null,
    expandedDivIds: new Set(),
    expandedWeaponIds: new Set(),
    unitShardErrors: new Map(),
    divShardErrors: new Map(),
    viewLoading: false,
    viewError: null,
    searchTimer: null,
    vlist: {
      filtered: [],
      viewportEl: null,
      spacerEl: null,
      itemsEl: null,
      metaEl: null,
      lastRangeKey: '',
      rafScheduled: false
    },
    unitDbProbeText: '',
    deckFeedback: '',
    deckInputValue: '',
    bootReady: false,
    ttiMs: null
  };

  var bootStartMark = typeof performance !== 'undefined' ? performance.now() : Date.now();
  var els = {};

  function $(id) {
    return document.getElementById(id);
  }

  function clearChildren(node) {
    while (node.firstChild) {
      node.removeChild(node.firstChild);
    }
  }

  function el(tag, className, text) {
    var node = document.createElement(tag);
    if (className) node.className = className;
    if (text !== undefined && text !== null) node.textContent = String(text);
    return node;
  }

  function safeStaticImg(src, alt, className, fallbackBadgeText) {
    var img = document.createElement('img');
    img.className = className;
    img.src = src;
    img.alt = alt || '';
    img.addEventListener('error', function () {
      var badge = el('span', 'badge', fallbackBadgeText || alt || 'N/A');
      if (img.parentNode) {
        img.parentNode.replaceChild(badge, img);
      }
    }, { once: true });
    return img;
  }

  function t(key) {
    return I18n.t(state.lang, key);
  }

  function locText(obj, fallback) {
    return I18n.locText(state.lang, obj, fallback);
  }

  function clampPct(n) {
    if (!Number.isFinite(n)) return 0;
    if (n < 0) return 0;
    if (n > 100) return 100;
    return Math.round(n * 100) / 100;
  }

  // --- Safe Hash / Query Router (web-security-v1 §4.3) ---

  function parseSafeRouteParams() {
    var params = Object.create(null);
    var sources = [];
    if (location.search && location.search.length > 1) {
      sources.push(location.search.slice(1));
    }
    if (location.hash && location.hash.length > 1) {
      var h = location.hash.slice(1);
      if (h.charAt(0) === '?') h = h.slice(1);
      sources.push(h);
    }
    for (var s = 0; s < sources.length; s++) {
      var pairs = sources[s].split('&');
      for (var i = 0; i < pairs.length; i++) {
        var kv = pairs[i];
        if (!kv) continue;
        var eq = kv.indexOf('=');
        var rawKey = eq >= 0 ? kv.slice(0, eq) : kv;
        var rawVal = eq >= 0 ? kv.slice(eq + 1) : '';
        try {
          var key = decodeURIComponent(rawKey).slice(0, 64);
          var val = decodeURIComponent(rawVal.replace(/\+/g, ' ')).slice(0, BridgeLib.LIMITS.ROUTE_PARAM_MAX_LEN);
          if (key === 'module' || key === 'tab' || key === 'pair' || key === 'q' || key === 'unit' || key === 'div' || key === 'manifest') {
            params[key] = val;
          }
        } catch (_e) {
          // Malformed URI encoding safely ignored
        }
      }
    }
    return params;
  }

  // --- Notice Banner (Non-Destructive Error / Status) ---

  function showNotice(text, isInfo) {
    els.noticeText.textContent = String(text || '');
    els.noticeBar.classList.toggle('info', Boolean(isInfo));
    els.noticeBar.classList.remove('hidden');
  }

  function hideNotice() {
    els.noticeBar.classList.add('hidden');
    els.noticeText.textContent = '';
  }

  function formatBridgeError(err) {
    if (!err) return t('err.contract_schema_invalid');
    var base = t(err.userMessageKey || 'err.contract_schema_invalid');
    return '[' + err.code + '] ' + base;
  }

  // --- Theme / Corner / Language Application ---

  function applyAppearance() {
    document.documentElement.lang = state.lang;
    document.body.classList.toggle('theme-wuling', state.theme === 'wuling');
    document.body.classList.toggle('corners-round', state.corners === 'round');

    syncSegmented(els.langGroup, 'lang', state.lang);
    syncSegmented(els.themeGroup, 'theme', state.theme);
    syncSegmented(els.cornerGroup, 'corners', state.corners);
    updateStaticLabels();
  }

  function syncSegmented(groupEl, dataKey, activeVal) {
    if (!groupEl) return;
    var btns = groupEl.querySelectorAll('button');
    for (var i = 0; i < btns.length; i++) {
      var b = btns[i];
      var on = b.dataset[dataKey] === activeVal;
      b.classList.toggle('on', on);
      b.setAttribute('aria-pressed', on ? 'true' : 'false');
    }
  }

  function updateStaticLabels() {
    els.brandSub.textContent = t('brandSub');
    els.modBtnPatch.textContent = t('modPatch');
    clearChildren(els.modBtnUnitDb);
    els.modBtnUnitDb.appendChild(document.createTextNode(t('modUnitDb')));
    els.modBtnUnitDb.appendChild(el('span', 'mod-tag', t('slotNext')));
    clearChildren(els.modBtnDeck);
    els.modBtnDeck.appendChild(document.createTextNode(t('modDeck')));
    els.modBtnDeck.appendChild(el('span', 'mod-tag', t('slotNext')));

    els.themeBtnValley.textContent = t('themeValley');
    els.themeBtnWuling.textContent = t('themeWuling');
    els.cornerBtnSharp.textContent = t('cornerSharp');
    els.cornerBtnRound.textContent = t('cornerRound');
    els.pairLabel.textContent = t('pairLabel');
    els.importBtn.textContent = t('importBtn');
    els.degradedBadge.textContent = t('degradedBadge');
    els.degradedText.textContent = ' ' + t('degradedText');
    els.degradedImportBtn.textContent = t('importBtn');

    els.kpiDivsLabel.textContent = t('kpiDivs');
    els.kpiUnitsLabel.textContent = t('kpiUnits');
    els.kpiChangesLabel.textContent = t('kpiChanges');

    els.tabBtnTldr.querySelector('.vtab-label').textContent = t('tabTldr');
    els.tabBtnUnits.querySelector('.vtab-label').textContent = t('tabUnits');
    els.tabBtnDivisions.querySelector('.vtab-label').textContent = t('tabDivisions');
    els.tabBtnWeapons.querySelector('.vtab-label').textContent = t('tabWeapons');
    els.tabBtnMechanics.querySelector('.vtab-label').textContent = t('tabMechanics');

    els.searchInput.placeholder = t('searchPlaceholder');
    els.coalAll.textContent = t('coalAll');
    els.coalOther.textContent = t('coalOther');
    els.impactAll.textContent = t('impactAll');
    els.impactBuff.textContent = t('impactBuff');
    els.impactNeu.textContent = t('impactNeu');
    els.impactNerf.textContent = t('impactNerf');
  }

  function updateKpiAndTabs() {
    var sess = state.session;
    var stats = sess ? (sess.stats || {}) : {};
    var divsCount = typeof stats.changedDivisions === 'number'
      ? stats.changedDivisions
      : (sess ? sess.divisionSummaries.length : 0);
    var unitsCount = typeof stats.changedUnits === 'number'
      ? stats.changedUnits
      : (sess && sess.unitsIndex ? sess.unitsIndex.units.length : 0);
    var changesCount = typeof stats.totalChanges === 'number' ? stats.totalChanges : 0;
    var buff = typeof stats.buffCount === 'number' ? stats.buffCount : 0;
    var neu = typeof stats.neutralCount === 'number' ? stats.neutralCount : 0;
    var nerf = typeof stats.nerfCount === 'number' ? stats.nerfCount : 0;
    var totalBal = buff + neu + nerf;

    els.kpiDivs.textContent = String(divsCount);
    els.kpiUnits.textContent = String(unitsCount);
    els.kpiChanges.textContent = String(changesCount);

    els.balBuff.textContent = t('balBuff') + ' ' + buff;
    els.balNeu.textContent = t('balNeu') + ' ' + neu;
    els.balNerf.textContent = t('balNerf') + ' ' + nerf;

    els.barBuff.style.width = clampPct(totalBal > 0 ? (buff * 100 / totalBal) : 0) + '%';
    els.barNeu.style.width = clampPct(totalBal > 0 ? (neu * 100 / totalBal) : 0) + '%';
    els.barNerf.style.width = clampPct(totalBal > 0 ? (nerf * 100 / totalBal) : 0) + '%';

    var tldrCount = sess && sess.tldr && Array.isArray(sess.tldr.highlights) ? sess.tldr.highlights.length : 0;
    var weaponsCount = typeof stats.changedWeapons === 'number'
      ? stats.changedWeapons
      : (sess && sess.weaponsDoc ? sess.weaponsDoc.weapons.length : 0);
    var mechCount = sess && sess.globalMechanicsSummary && typeof sess.globalMechanicsSummary.totalEntries === 'number'
      ? sess.globalMechanicsSummary.totalEntries
      : 0;

    els.cntTldr.textContent = String(tldrCount);
    els.cntUnits.textContent = String(unitsCount);
    els.cntDivisions.textContent = String(divsCount);
    els.cntWeapons.textContent = String(weaponsCount);
    els.cntMechanics.textContent = String(mechCount);

    if (sess) {
      var kindText = sess.sourceKind === 'split'
        ? t('sourceSplit')
        : (sess.sourceKind === 'offline' ? t('sourceOffline') : t('sourceLocal'));
      els.sourceMeta.textContent = sess.meta.fromVersion + ' → ' + sess.meta.toVersion + ' · ' + kindText;
    } else {
      els.sourceMeta.textContent = '';
    }

    var tabBtns = els.viewTabs.querySelectorAll('.vtab');
    for (var i = 0; i < tabBtns.length; i++) {
      var btn = tabBtns[i];
      var on = btn.dataset.tab === state.tab;
      btn.classList.toggle('on', on);
      btn.setAttribute('aria-selected', on ? 'true' : 'false');
    }
  }

  function populatePairSelect() {
    clearChildren(els.pairSelect);
    var pairs = state.manifest && Array.isArray(state.manifest.pairs) ? state.manifest.pairs : [];
    if (pairs.length === 0) {
      var optEmpty = el('option', '', '—');
      optEmpty.value = '';
      els.pairSelect.appendChild(optEmpty);
      els.pairSelect.disabled = true;
      return;
    }
    els.pairSelect.disabled = false;
    for (var i = 0; i < pairs.length; i++) {
      var p = pairs[i];
      var label = (p.fromVersion && p.toVersion) ? (p.fromVersion + ' → ' + p.toVersion) : p.pairId;
      var opt = el('option', '', label);
      opt.value = p.pairId;
      els.pairSelect.appendChild(opt);
    }
    if (state.session && state.session.sourceKind === 'split') {
      els.pairSelect.value = state.session.pairId;
    }
  }

  // --- Atomic Data Loading (B-01 / B-02) ---

  function resolvePairBaseUrl(manifestBaseUrl, indexPath) {
    var resolved = new URL(indexPath, manifestBaseUrl).href;
    return resolved.replace(/[^/]*$/, '');
  }

  async function switchToManifestPair(pairId) {
    if (!state.manifest || !Array.isArray(state.manifest.pairs)) return { ok: false };
    var pair = null;
    for (var i = 0; i < state.manifest.pairs.length; i++) {
      if (state.manifest.pairs[i].pairId === pairId) {
        pair = state.manifest.pairs[i];
        break;
      }
    }
    if (!pair) {
      var missingErr = BridgeLib.createBridgeError('SHARD_NOT_FOUND', 'Requested pairId not found in manifest.', 'validator', 'pair_not_found');
      showNotice(formatBridgeError(missingErr), false);
      if (state.session && state.session.sourceKind === 'split') {
        els.pairSelect.value = state.session.pairId;
      }
      return { ok: false, error: missingErr };
    }

    var result = await state.bridge.runAtomicSwitch(
      async function stage(ctx) {
        var idxResp = await state.bridge.invoke('data.loadIndex', {
          pairId: pair.pairId,
          path: pair.indexPath,
          baseUrl: state.manifestBaseUrl,
          rootPrefixUrl: state.manifestBaseUrl,
          expectedSizeBytes: pair.indexSizeBytes,
          expectedSha256: pair.indexSha256,
          signal: ctx.signal
        });
        ctx.assertCurrent();
        if (!idxResp.ok) {
          throw idxResp.error;
        }
        var pairBaseUrl = resolvePairBaseUrl(state.manifestBaseUrl, pair.indexPath);
        return Model.createSessionFromSplit(state.manifest, pair, idxResp.data.data, pairBaseUrl);
      },
      function commit(newSession) {
        state.session = newSession;
        state.coldError = null;
        state.expandedUnitId = null;
        state.expandedDivIds.clear();
        state.expandedWeaponIds.clear();
        state.unitShardErrors.clear();
        state.divShardErrors.clear();
        state.viewError = null;
        state.viewLoading = false;
        if (!newSession.hasTldr && state.tab === 'tldr') {
          state.tab = 'divisions';
        }
        els.pairSelect.value = newSession.pairId;
        hideNotice();
        renderAll();
      }
    );

    if (!result.ok && !result.stale) {
      // B-01/B-02: Preserve existing valid data, selection, scroll & dropdown!
      if (state.session) {
        if (state.session.sourceKind === 'split') {
          els.pairSelect.value = state.session.pairId;
        }
        showNotice(formatBridgeError(result.error), false);
      } else {
        state.coldError = result.error;
        renderAll();
      }
    }
    return result;
  }

  async function importLocalJsonPayload(payload) {
    var result = await state.bridge.runAtomicSwitch(
      async function stage(ctx) {
        var resp = await state.bridge.invoke('data.importLocalJson', payload);
        ctx.assertCurrent();
        if (!resp.ok) {
          throw resp.error;
        }
        return {
          session: Model.createSessionFromFull(resp.data.document, 'local', resp.data.fileName),
          fileName: resp.data.fileName
        };
      },
      function commit(staged) {
        state.session = staged.session;
        state.coldError = null;
        state.expandedUnitId = null;
        state.expandedDivIds.clear();
        state.expandedWeaponIds.clear();
        state.unitShardErrors.clear();
        state.divShardErrors.clear();
        state.viewError = null;
        state.viewLoading = false;
        if (!staged.session.hasTldr && state.tab === 'tldr') {
          state.tab = 'divisions';
        }
        showNotice(t('sourceLocal') + ': ' + staged.fileName, true);
        renderAll();
      }
    );

    if (!result.ok && !result.stale) {
      if (state.session) {
        showNotice(formatBridgeError(result.error), false);
      } else {
        state.coldError = result.error;
        showNotice(formatBridgeError(result.error), false);
        renderAll();
      }
    }
    return result;
  }

  // --- Lazy Shard Loaders (On-Demand Per Perspective / Entity) ---

  async function ensurePerspectiveShardLoaded(tabName) {
    var sess = state.session;
    if (!sess || sess.sourceKind !== 'split') return;
    var activeSeqAtStart = state.bridge.getActiveSwitchSeq();

    if (tabName === 'units' && !sess.unitsIndex) {
      var chunk = sess.chunks && sess.chunks.unitsIndex;
      if (!chunk || !chunk.path) return;
      state.viewLoading = true;
      state.viewError = null;
      renderMainContent();

      var resp = await state.bridge.invoke('data.loadShard', {
        pairId: sess.pairId,
        path: chunk.path,
        pairBaseUrl: sess.pairBaseUrl,
        rootPrefixUrl: sess.pairBaseUrl,
        expectedSizeBytes: chunk.sizeBytes,
        expectedSha256: chunk.sha256,
        expectedBundleType: 'units_index',
        expectedPairMeta: sess.meta
      });
      if (state.bridge.getActiveSwitchSeq() !== activeSeqAtStart || state.session !== sess) return;
      state.viewLoading = false;
      if (!resp.ok) {
        state.viewError = resp.error;
      } else {
        sess.unitsIndex = resp.data.data;
        state.viewError = null;
      }
      renderMainContent();
      return;
    }

    if (tabName === 'weapons' && !sess.weaponsDoc) {
      var wChunk = sess.chunks && sess.chunks.weapons;
      if (!wChunk || !wChunk.path) return;
      state.viewLoading = true;
      state.viewError = null;
      renderMainContent();

      var wResp = await state.bridge.invoke('data.loadShard', {
        pairId: sess.pairId,
        path: wChunk.path,
        pairBaseUrl: sess.pairBaseUrl,
        rootPrefixUrl: sess.pairBaseUrl,
        expectedSizeBytes: wChunk.sizeBytes,
        expectedSha256: wChunk.sha256,
        expectedBundleType: 'weapons',
        expectedPairMeta: sess.meta
      });
      if (state.bridge.getActiveSwitchSeq() !== activeSeqAtStart || state.session !== sess) return;
      state.viewLoading = false;
      if (!wResp.ok) {
        state.viewError = wResp.error;
      } else {
        sess.weaponsDoc = wResp.data.data;
        state.viewError = null;
      }
      renderMainContent();
      return;
    }

    if (tabName === 'mechanics' && !sess.mechanicsDoc) {
      var mChunk = sess.chunks && sess.chunks.globalMechanics;
      if (!mChunk || !mChunk.path) return;
      state.viewLoading = true;
      state.viewError = null;
      renderMainContent();

      var mResp = await state.bridge.invoke('data.loadShard', {
        pairId: sess.pairId,
        path: mChunk.path,
        pairBaseUrl: sess.pairBaseUrl,
        rootPrefixUrl: sess.pairBaseUrl,
        expectedSizeBytes: mChunk.sizeBytes,
        expectedSha256: mChunk.sha256,
        expectedBundleType: 'global_mechanics',
        expectedPairMeta: sess.meta
      });
      if (state.bridge.getActiveSwitchSeq() !== activeSeqAtStart || state.session !== sess) return;
      state.viewLoading = false;
      if (!mResp.ok) {
        state.viewError = mResp.error;
      } else {
        sess.mechanicsDoc = mResp.data.data;
        state.viewError = null;
      }
      renderMainContent();
    }
  }

  async function loadUnitCountryShard(unitItem, detailSlotEl) {
    var sess = state.session;
    if (!sess) return;
    var uid = unitItem.unitId;
    var cc = unitItem.country || '';

    // Already in detail map (warm hit)
    if (sess.unitDetailMap.has(uid)) {
      renderUnitDetailInto(detailSlotEl, sess.unitDetailMap.get(uid));
      return;
    }

    if (sess.sourceKind !== 'split') {
      renderUnitDetailInto(detailSlotEl, null);
      return;
    }

    // Synchronously mount skeleton BEFORE awaiting fetch (<= 50 ms skeleton gate)
    mountSkeleton(detailSlotEl);

    var countryEntry = null;
    var countries = sess.unitsIndex && Array.isArray(sess.unitsIndex.countries) ? sess.unitsIndex.countries : [];
    for (var i = 0; i < countries.length; i++) {
      if (countries[i].country === cc) {
        countryEntry = countries[i];
        break;
      }
    }
    if (!countryEntry || !countryEntry.chunkPath) {
      renderShardErrorInto(detailSlotEl, BridgeLib.createBridgeError('SHARD_NOT_FOUND', 'Country shard descriptor missing.', 'validator'), function () {
        loadUnitCountryShard(unitItem, detailSlotEl);
      });
      return;
    }

    var activeSeqAtStart = state.bridge.getActiveSwitchSeq();
    var resp = await state.bridge.invoke('data.loadShard', {
      pairId: sess.pairId,
      path: countryEntry.chunkPath,
      pairBaseUrl: sess.pairBaseUrl,
      rootPrefixUrl: sess.pairBaseUrl,
      expectedSizeBytes: countryEntry.sizeBytes,
      expectedSha256: countryEntry.sha256,
      expectedBundleType: 'units_country',
      expectedPairMeta: sess.meta
    });

    if (state.bridge.getActiveSwitchSeq() !== activeSeqAtStart || state.session !== sess) return;

    if (!resp.ok) {
      state.unitShardErrors.set(uid, resp.error);
      if (state.expandedUnitId === uid && detailSlotEl.isConnected) {
        renderShardErrorInto(detailSlotEl, resp.error, function () {
          state.unitShardErrors.delete(uid);
          loadUnitCountryShard(unitItem, detailSlotEl);
        });
      }
      return;
    }

    var shardDoc = resp.data.data;
    sess.unitCountryShards.set(cc, shardDoc);
    var shardUnits = Array.isArray(shardDoc.units) ? shardDoc.units : [];
    for (var u = 0; u < shardUnits.length; u++) {
      if (shardUnits[u] && typeof shardUnits[u].unitId === 'string') {
        sess.unitDetailMap.set(shardUnits[u].unitId, shardUnits[u]);
      }
    }
    state.unitShardErrors.delete(uid);

    if (state.expandedUnitId === uid && detailSlotEl.isConnected) {
      renderUnitDetailInto(detailSlotEl, sess.unitDetailMap.get(uid) || null);
    }
  }

  async function loadDivisionShard(divId, bodyEl) {
    var sess = state.session;
    if (!sess) return;
    if (sess.divisionShards.has(divId)) {
      renderDivisionBodyInto(bodyEl, sess.divisionShards.get(divId));
      return;
    }
    if (sess.sourceKind !== 'split') return;

    mountSkeleton(bodyEl);
    var chunkMap = sess.chunks && sess.chunks.divisions ? sess.chunks.divisions : {};
    var chunk = Object.prototype.hasOwnProperty.call(chunkMap, divId) ? chunkMap[divId] : null;
    if (!chunk || !chunk.path) {
      renderShardErrorInto(bodyEl, BridgeLib.createBridgeError('SHARD_NOT_FOUND', 'Division shard descriptor missing.', 'validator'), function () {
        loadDivisionShard(divId, bodyEl);
      });
      return;
    }

    var activeSeqAtStart = state.bridge.getActiveSwitchSeq();
    var resp = await state.bridge.invoke('data.loadShard', {
      pairId: sess.pairId,
      path: chunk.path,
      pairBaseUrl: sess.pairBaseUrl,
      rootPrefixUrl: sess.pairBaseUrl,
      expectedSizeBytes: chunk.sizeBytes,
      expectedSha256: chunk.sha256,
      expectedBundleType: 'division',
      expectedPairMeta: sess.meta
    });

    if (state.bridge.getActiveSwitchSeq() !== activeSeqAtStart || state.session !== sess) return;

    if (!resp.ok) {
      state.divShardErrors.set(divId, resp.error);
      if (state.expandedDivIds.has(divId) && bodyEl.isConnected) {
        renderShardErrorInto(bodyEl, resp.error, function () {
          state.divShardErrors.delete(divId);
          loadDivisionShard(divId, bodyEl);
        });
      }
      return;
    }

    sess.divisionShards.set(divId, resp.data.data);
    state.divShardErrors.delete(divId);
    if (state.expandedDivIds.has(divId) && bodyEl.isConnected) {
      renderDivisionBodyInto(bodyEl, resp.data.data);
    }
  }

  // --- Pure Safe DOM Renderers (ZERO innerHTML) ---

  function mountSkeleton(container) {
    clearChildren(container);
    var box = el('div', 'skeleton-box');
    box.setAttribute('data-skeleton', '1');
    box.appendChild(el('div', 'skeleton-line'));
    box.appendChild(el('div', 'skeleton-line short'));
    box.appendChild(el('div', 'unit-row-meta', t('loadingShard')));
    container.appendChild(box);
  }

  function renderShardErrorInto(container, err, onRetry) {
    clearChildren(container);
    var card = el('div', 'state-card error');
    card.appendChild(el('div', '', t('shardFailed')));
    card.appendChild(el('div', 'state-code', formatBridgeError(err)));
    var btn = el('button', 'btn-action', t('retryBtn'));
    btn.type = 'button';
    btn.addEventListener('click', onRetry);
    card.appendChild(btn);
    container.appendChild(card);
  }

  function impactBadge(impact) {
    var norm = Model.normalizeImpact(impact);
    var labelKey = norm === 'buff' ? 'impactBuff' : (norm === 'nerf' ? 'impactNerf' : (norm === 'mixed' ? 'impactMixed' : 'impactNeu'));
    return el('span', 'badge badge-' + norm, t(labelKey));
  }

  function renderDeltaList(changes) {
    var list = el('div', 'delta-list');
    if (!Array.isArray(changes) || changes.length === 0) {
      list.appendChild(el('div', 'unit-row-meta', t('unitDetailEmpty')));
      return list;
    }
    for (var i = 0; i < changes.length; i++) {
      var ch = changes[i];
      var row = el('div', 'delta-row');
      var keyText = locText(ch.label, ch.fieldKey || ch.key || 'change');
      row.appendChild(el('span', 'delta-key', keyText));
      var valText = Model.formatValue(ch.oldValue, ch.unit) + ' → ' + Model.formatValue(ch.newValue, ch.unit);
      row.appendChild(el('span', 'delta-vals', valText));
      row.appendChild(impactBadge(ch.impact));
      list.appendChild(row);
    }
    return list;
  }

  function renderUnitDetailInto(slotEl, unitDetail) {
    clearChildren(slotEl);
    slotEl.setAttribute('data-detail-ready', '1');
    if (!unitDetail) {
      slotEl.appendChild(el('div', 'unit-row-meta', t('unitDetailEmpty')));
      return;
    }
    var head = el('div', 'unit-row-meta', unitDetail.unitId + ' · ' + (unitDetail.country || 'N/A') + ' · ' + (unitDetail.coalition || 'UNKNOWN'));
    slotEl.appendChild(head);
    slotEl.appendChild(renderDeltaList(unitDetail.changes || []));
  }

  function renderDivisionBodyInto(bodyEl, divDoc) {
    clearChildren(bodyEl);
    var div = divDoc && divDoc.division ? divDoc.division : divDoc;
    if (!div) {
      bodyEl.appendChild(el('div', 'unit-row-meta', t('unitDetailEmpty')));
      return;
    }
    if (Array.isArray(div.ruleChanges) && div.ruleChanges.length > 0) {
      bodyEl.appendChild(renderDeltaList(div.ruleChanges));
    }
    var units = Array.isArray(div.unitChanges) ? div.unitChanges : [];
    if (units.length > 0) {
      bodyEl.appendChild(el('div', 'unit-row-meta', t('divUnitsTitle') + ' (' + units.length + ')'));
      var list = el('div', 'delta-list');
      var limit = Math.min(units.length, 30);
      for (var i = 0; i < limit; i++) {
        var u = units[i];
        var r = el('div', 'delta-row');
        r.appendChild(el('span', 'delta-key', locText(u.name, u.unitId)));
        r.appendChild(el('span', 'delta-vals', u.unitId));
        r.appendChild(impactBadge(u.impact));
        list.appendChild(r);
      }
      bodyEl.appendChild(list);
    } else if (!div.ruleChanges || div.ruleChanges.length === 0) {
      bodyEl.appendChild(el('div', 'unit-row-meta', t('unitDetailEmpty')));
    }
  }

  // --- Perspective 1: TLDR (0 Detail Shards) ---

  function renderTldrView(container) {
    var sess = state.session;
    if (!sess.hasTldr || !sess.tldr) {
      var card = el('div', 'state-card');
      card.appendChild(el('div', '', t('tldrDisabled')));
      container.appendChild(card);
      return;
    }

    var grid = el('div', 'section-grid');
    var q = state.filters.query.trim().toLowerCase();
    var coal = state.filters.coalition;
    var impact = state.filters.impact;

    // Highlights Card
    var hCard = el('section', 'panel-card');
    var hHead = el('div', 'panel-card-head');
    hHead.appendChild(el('h2', 'panel-card-title', t('tldrHighlights')));
    var highlights = Array.isArray(sess.tldr.highlights) ? sess.tldr.highlights : [];
    var hFiltered = highlights.filter(function (item) {
      if (impact !== 'ALL' && Model.normalizeImpact(item.impact) !== impact) return false;
      if (q) {
        var zh = item.summary && item.summary.zh ? item.summary.zh : '';
        var en = item.summary && item.summary.en ? item.summary.en : '';
        var titleZh = item.title && item.title.zh ? item.title.zh : '';
        var titleEn = item.title && item.title.en ? item.title.en : '';
        if ((zh + ' ' + en + ' ' + titleZh + ' ' + titleEn).toLowerCase().indexOf(q) < 0) return false;
      }
      return true;
    });
    hHead.appendChild(el('span', 'badge', String(hFiltered.length)));
    hCard.appendChild(hHead);

    var hList = el('ul', 'tldr-list');
    for (var i = 0; i < hFiltered.length; i++) {
      var hi = hFiltered[i];
      var li = el('li', 'tldr-item');
      var main = el('div', 'tldr-item-main');
      main.appendChild(el('div', 'tldr-item-title', locText(hi.title, hi.id || 'Highlight')));
      main.appendChild(el('div', 'tldr-item-sub', locText(hi.summary, '')));
      li.appendChild(main);
      li.appendChild(impactBadge(hi.impact));
      hList.appendChild(li);
    }
    if (hFiltered.length === 0) {
      hList.appendChild(el('li', 'unit-row-meta', t('emptyData')));
    }
    hCard.appendChild(hList);
    grid.appendChild(hCard);

    // Top Units Card
    var uCard = el('section', 'panel-card');
    var uHead = el('div', 'panel-card-head');
    uHead.appendChild(el('h2', 'panel-card-title', t('tldrTopUnits')));
    var topUnits = Array.isArray(sess.tldr.topUnits) ? sess.tldr.topUnits : [];
    var uFiltered = topUnits.filter(function (u) {
      if (coal !== 'ALL' && Model.normalizeCoalition(u.coalition) !== coal) return false;
      if (impact !== 'ALL' && Model.normalizeImpact(u.impact) !== impact) return false;
      if (q) {
        var txt = [u.unitId, u.name && u.name.zh, u.name && u.name.en, u.country, u.summary && u.summary.zh, u.summary && u.summary.en].join(' ').toLowerCase();
        if (txt.indexOf(q) < 0) return false;
      }
      return true;
    });
    uHead.appendChild(el('span', 'badge', String(uFiltered.length)));
    uCard.appendChild(uHead);

    var uList = el('ul', 'tldr-list');
    for (var j = 0; j < uFiltered.length; j++) {
      var tu = uFiltered[j];
      var uli = el('li', 'tldr-item');
      uli.appendChild(safeStaticImg(Model.coalitionIconPath(tu.coalition), tu.coalition || 'OTHER', 'icon-sm', tu.coalition || 'OTHER'));
      var uMain = el('div', 'tldr-item-main');
      uMain.appendChild(el('div', 'tldr-item-title', locText(tu.name, tu.unitId)));
      uMain.appendChild(el('div', 'tldr-item-sub', (tu.country || '') + ' · ' + locText(tu.summary, tu.unitId)));
      uli.appendChild(uMain);
      uli.appendChild(impactBadge(tu.impact));
      uList.appendChild(uli);
    }
    if (uFiltered.length === 0) {
      uList.appendChild(el('li', 'unit-row-meta', t('emptyData')));
    }
    uCard.appendChild(uList);
    grid.appendChild(uCard);

    // Top Weapons Card
    var wCard = el('section', 'panel-card');
    var wHead = el('div', 'panel-card-head');
    wHead.appendChild(el('h2', 'panel-card-title', t('tldrTopWeapons')));
    var topWeapons = Array.isArray(sess.tldr.topWeapons) ? sess.tldr.topWeapons : [];
    var wFiltered = topWeapons.filter(function (w) {
      if (impact !== 'ALL' && Model.normalizeImpact(w.impact) !== impact) return false;
      if (q) {
        var txt = [w.weaponId, w.name && w.name.zh, w.name && w.name.en, w.summary && w.summary.zh, w.summary && w.summary.en].join(' ').toLowerCase();
        if (txt.indexOf(q) < 0) return false;
      }
      return true;
    });
    wHead.appendChild(el('span', 'badge', String(wFiltered.length)));
    wCard.appendChild(wHead);

    var wList = el('ul', 'tldr-list');
    for (var k = 0; k < wFiltered.length; k++) {
      var tw = wFiltered[k];
      var wli = el('li', 'tldr-item');
      var wMain = el('div', 'tldr-item-main');
      wMain.appendChild(el('div', 'tldr-item-title', locText(tw.name, tw.weaponId)));
      wMain.appendChild(el('div', 'tldr-item-sub', tw.weaponId + ' · ' + locText(tw.summary, '')));
      wli.appendChild(wMain);
      wli.appendChild(impactBadge(tw.impact));
      wList.appendChild(wli);
    }
    if (wFiltered.length === 0) {
      wList.appendChild(el('li', 'unit-row-meta', t('emptyData')));
    }
    wCard.appendChild(wList);
    grid.appendChild(wCard);

    container.appendChild(grid);
  }

  // --- Perspective 2: Virtualized 750-Unit List ---

  function getUnitRowTop(index, expandedIndex) {
    var base = index * UNIT_ROW_HEIGHT;
    if (expandedIndex >= 0 && index > expandedIndex) {
      return base + UNIT_EXPANDED_EXTRA_HEIGHT;
    }
    return base;
  }

  function renderUnitsVirtualSlice(force) {
    var vl = state.vlist;
    if (!vl.viewportEl || !vl.spacerEl || !vl.itemsEl) return;

    var items = vl.filtered;
    var total = items.length;
    var expandedIndex = -1;
    if (state.expandedUnitId) {
      for (var e = 0; e < total; e++) {
        if (items[e].unitId === state.expandedUnitId) {
          expandedIndex = e;
          break;
        }
      }
    }

    var totalHeight = total * UNIT_ROW_HEIGHT + (expandedIndex >= 0 ? UNIT_EXPANDED_EXTRA_HEIGHT : 0);
    vl.spacerEl.style.height = totalHeight + 'px';

    if (total === 0) {
      clearChildren(vl.itemsEl);
      vl.itemsEl.style.transform = 'translateY(0px)';
      vl.itemsEl.appendChild(el('div', 'state-card', t('emptyData')));
      vl.lastRangeKey = 'empty';
      return;
    }

    var scrollTop = vl.viewportEl.scrollTop;
    var viewHeight = vl.viewportEl.clientHeight || 500;
    var approxStart = Math.floor(scrollTop / UNIT_ROW_HEIGHT) - UNIT_OVERSCAN;
    var start = Math.max(0, approxStart);
    var visibleCount = Math.ceil(viewHeight / UNIT_ROW_HEIGHT) + UNIT_OVERSCAN * 2;
    var end = Math.min(total, start + visibleCount);

    var rangeKey = start + ':' + end + ':' + (state.expandedUnitId || '') + ':' + state.lang + ':' + total;
    if (!force && rangeKey === vl.lastRangeKey) {
      return;
    }
    vl.lastRangeKey = rangeKey;

    var topOffset = getUnitRowTop(start, expandedIndex);
    vl.itemsEl.style.transform = 'translateY(' + topOffset + 'px)';

    var frag = document.createDocumentFragment();
    var sess = state.session;

    for (var i = start; i < end; i++) {
      var u = items[i];
      var isExpanded = u.unitId === state.expandedUnitId;
      var row = el('div', isExpanded ? 'unit-row expanded' : 'unit-row');
      row.dataset.unitId = u.unitId;
      row.dataset.index = String(i);

      var btn = el('button', 'unit-row-btn');
      btn.type = 'button';
      btn.dataset.action = 'toggle-unit';
      btn.dataset.unitId = u.unitId;
      btn.setAttribute('aria-expanded', isExpanded ? 'true' : 'false');

      var left = el('div', 'unit-row-left');
      left.appendChild(safeStaticImg(Model.coalitionIconPath(u.coalition), u.coalition || 'OTHER', 'icon-sm', u.coalition || 'OTHER'));
      var titleBox = el('div', 'tldr-item-main');
      titleBox.appendChild(el('div', 'unit-row-title', locText(u.name, u.unitId)));
      titleBox.appendChild(el('div', 'unit-row-meta', '#' + (i + 1) + ' · ' + u.unitId + ' · ' + (u.country || 'N/A')));
      left.appendChild(titleBox);
      btn.appendChild(left);

      var right = el('div', 'chip-group');
      right.appendChild(el('span', 'badge', String(u.changeCount || 0)));
      right.appendChild(impactBadge(u.impact));
      btn.appendChild(right);
      row.appendChild(btn);

      if (isExpanded) {
        var detailSlot = el('div', 'unit-detail-slot');
        detailSlot.dataset.unitDetailFor = u.unitId;
        row.appendChild(detailSlot);
        if (sess && sess.unitDetailMap.has(u.unitId)) {
          renderUnitDetailInto(detailSlot, sess.unitDetailMap.get(u.unitId));
        } else if (state.unitShardErrors.has(u.unitId)) {
          (function (unitObj, slotRef) {
            renderShardErrorInto(slotRef, state.unitShardErrors.get(unitObj.unitId), function () {
              state.unitShardErrors.delete(unitObj.unitId);
              loadUnitCountryShard(unitObj, slotRef);
            });
          })(u, detailSlot);
        } else {
          // Synchronously mount skeleton and trigger async shard fetch
          mountSkeleton(detailSlot);
          loadUnitCountryShard(u, detailSlot);
        }
      }

      frag.appendChild(row);
    }

    clearChildren(vl.itemsEl);
    vl.itemsEl.appendChild(frag);
  }

  function renderUnitsView(container) {
    var sess = state.session;
    if (state.viewLoading) {
      mountSkeleton(container);
      return;
    }
    if (state.viewError) {
      renderShardErrorInto(container, state.viewError, function () {
        ensurePerspectiveShardLoaded('units');
      });
      return;
    }
    if (!sess.unitsIndex) {
      mountSkeleton(container);
      ensurePerspectiveShardLoaded('units');
      return;
    }

    var allUnits = Array.isArray(sess.unitsIndex.units) ? sess.unitsIndex.units : [];
    var filtered = Model.filterUnits(allUnits, state.filters);
    state.vlist.filtered = filtered;

    var meta = el('div', 'vlist-meta');
    meta.appendChild(el('span', '', t('unitsShowing') + ': ' + filtered.length + ' / ' + t('unitsTotal') + ': ' + allUnits.length));
    meta.appendChild(el('span', '', sess.sourceKind === 'split' ? t('sourceSplit') : t('sourceLocal')));
    container.appendChild(meta);

    var viewport = el('div', 'vlist-viewport');
    viewport.id = 'unitsViewport';
    var spacer = el('div', 'vlist-spacer');
    var itemsWrap = el('div', 'vlist-items');
    spacer.appendChild(itemsWrap);
    viewport.appendChild(spacer);
    container.appendChild(viewport);

    state.vlist.viewportEl = viewport;
    state.vlist.spacerEl = spacer;
    state.vlist.itemsEl = itemsWrap;
    state.vlist.metaEl = meta;
    state.vlist.lastRangeKey = '';

    viewport.addEventListener('scroll', function () {
      if (state.vlist.rafScheduled) return;
      state.vlist.rafScheduled = true;
      requestAnimationFrame(function () {
        state.vlist.rafScheduled = false;
        renderUnitsVirtualSlice(false);
      });
    }, { passive: true });

    viewport.addEventListener('click', function (ev) {
      var btn = ev.target && ev.target.closest ? ev.target.closest('button[data-action="toggle-unit"]') : null;
      if (!btn) return;
      var uid = btn.dataset.unitId;
      if (!uid) return;
      var expanding = state.expandedUnitId !== uid;
      state.expandedUnitId = expanding ? uid : null;
      renderUnitsVirtualSlice(true);
      if (expanding && state.vlist.viewportEl) {
        var expandedRow = state.vlist.viewportEl.querySelector('.unit-row.expanded');
        if (expandedRow && typeof expandedRow.scrollIntoView === 'function') {
          expandedRow.scrollIntoView({ block: 'nearest' });
        }
      }
    });

    renderUnitsVirtualSlice(true);
  }

  // --- Perspective 3: Divisions (79 Summary Cards -> On-Demand Division Shard) ---

  function renderDivisionsView(container) {
    var sess = state.session;
    var filtered = Model.filterDivisions(sess.divisionSummaries, state.filters);
    if (filtered.length === 0) {
      container.appendChild(el('div', 'state-card', t('emptyData')));
      return;
    }

    var list = el('div', 'accordion-list');
    var frag = document.createDocumentFragment();
    for (var i = 0; i < filtered.length; i++) {
      var d = filtered[i];
      var isOpen = state.expandedDivIds.has(d.divisionId);
      var card = el('article', 'acc-card');
      card.dataset.divisionId = d.divisionId;

      var headBtn = el('button', 'acc-head');
      headBtn.type = 'button';
      headBtn.dataset.action = 'toggle-div';
      headBtn.dataset.divisionId = d.divisionId;
      headBtn.setAttribute('aria-expanded', isOpen ? 'true' : 'false');

      var left = el('div', 'acc-head-left');
      left.appendChild(safeStaticImg('assets/icons/emblem-default.svg', d.country || 'DIV', 'icon-sm', d.country || 'DIV'));
      left.appendChild(safeStaticImg(Model.coalitionIconPath(d.coalition), d.coalition || 'OTHER', 'icon-sm', d.coalition || 'OTHER'));
      left.appendChild(el('span', 'acc-title', locText(d.name, d.divisionId)));
      headBtn.appendChild(left);

      var right = el('div', 'chip-group');
      right.appendChild(el('span', 'badge', d.country || 'N/A'));
      right.appendChild(impactBadge(d.impact));
      headBtn.appendChild(right);
      card.appendChild(headBtn);

      if (isOpen) {
        var body = el('div', 'acc-body');
        card.appendChild(body);
        if (sess.divisionShards.has(d.divisionId)) {
          renderDivisionBodyInto(body, sess.divisionShards.get(d.divisionId));
        } else {
          loadDivisionShard(d.divisionId, body);
        }
      }
      frag.appendChild(card);
    }
    list.appendChild(frag);

    list.addEventListener('click', function (ev) {
      var btn = ev.target && ev.target.closest ? ev.target.closest('button[data-action="toggle-div"]') : null;
      if (!btn) return;
      var divId = btn.dataset.divisionId;
      if (!divId) return;
      if (state.expandedDivIds.has(divId)) {
        state.expandedDivIds.delete(divId);
      } else {
        state.expandedDivIds.add(divId);
      }
      renderMainContent();
    });

    container.appendChild(list);
  }

  // --- Perspective 4: Weapons (60 Weapons Lazy Shard) ---

  function renderWeaponsView(container) {
    var sess = state.session;
    if (state.viewLoading) {
      mountSkeleton(container);
      return;
    }
    if (state.viewError) {
      renderShardErrorInto(container, state.viewError, function () {
        ensurePerspectiveShardLoaded('weapons');
      });
      return;
    }
    if (!sess.weaponsDoc) {
      mountSkeleton(container);
      ensurePerspectiveShardLoaded('weapons');
      return;
    }

    var weapons = Model.filterWeapons(sess.weaponsDoc.weapons || [], state.filters);
    if (weapons.length === 0) {
      container.appendChild(el('div', 'state-card', t('emptyData')));
      return;
    }

    var list = el('div', 'accordion-list');
    var frag = document.createDocumentFragment();
    for (var i = 0; i < weapons.length; i++) {
      var w = weapons[i];
      var isOpen = state.expandedWeaponIds.has(w.weaponId);
      var card = el('article', 'acc-card');

      var headBtn = el('button', 'acc-head');
      headBtn.type = 'button';
      headBtn.dataset.action = 'toggle-weapon';
      headBtn.dataset.weaponId = w.weaponId;
      headBtn.setAttribute('aria-expanded', isOpen ? 'true' : 'false');

      var left = el('div', 'acc-head-left');
      left.appendChild(el('span', 'acc-title', locText(w.name, w.weaponId)));
      left.appendChild(el('span', 'unit-row-meta', w.weaponId));
      headBtn.appendChild(left);

      var right = el('div', 'chip-group');
      if (w.caliber) right.appendChild(el('span', 'badge', w.caliber));
      right.appendChild(impactBadge(w.impact));
      headBtn.appendChild(right);
      card.appendChild(headBtn);

      if (isOpen) {
        var body = el('div', 'acc-body');
        body.appendChild(renderDeltaList(w.changes || []));
        card.appendChild(body);
      }
      frag.appendChild(card);
    }
    list.appendChild(frag);

    list.addEventListener('click', function (ev) {
      var btn = ev.target && ev.target.closest ? ev.target.closest('button[data-action="toggle-weapon"]') : null;
      if (!btn) return;
      var wid = btn.dataset.weaponId;
      if (!wid) return;
      if (state.expandedWeaponIds.has(wid)) {
        state.expandedWeaponIds.delete(wid);
      } else {
        state.expandedWeaponIds.add(wid);
      }
      renderMainContent();
    });

    container.appendChild(list);
  }

  // --- Perspective 5: Global Mechanics (Complete Untruncated) ---

  function renderMechanicsView(container) {
    var sess = state.session;
    if (state.viewLoading) {
      mountSkeleton(container);
      return;
    }
    if (state.viewError) {
      renderShardErrorInto(container, state.viewError, function () {
        ensurePerspectiveShardLoaded('mechanics');
      });
      return;
    }
    if (!sess.mechanicsDoc) {
      mountSkeleton(container);
      ensurePerspectiveShardLoaded('mechanics');
      return;
    }

    var entries = Model.filterMechanics(sess.mechanicsDoc.entries || [], state.filters);
    var hdr = el('div', 'vlist-meta');
    hdr.appendChild(el('span', '', t('mechComplete') + ' · ' + entries.length + ' / ' + (sess.mechanicsDoc.totalEntries || entries.length)));
    container.appendChild(hdr);

    if (entries.length === 0) {
      container.appendChild(el('div', 'state-card', t('emptyData')));
      return;
    }

    var list = el('div', 'accordion-list');
    var frag = document.createDocumentFragment();
    for (var i = 0; i < entries.length; i++) {
      var m = entries[i];
      var card = el('article', 'panel-card');
      var head = el('div', 'panel-card-head');
      head.appendChild(el('span', 'panel-card-title', locText(m.title, m.entryId)));
      head.appendChild(impactBadge(m.impact));
      card.appendChild(head);
      card.appendChild(el('div', 'unit-row-meta', (m.group || 'general') + ' · ' + locText(m.summary, '')));
      if (Array.isArray(m.changes) && m.changes.length > 0) {
        card.appendChild(renderDeltaList(m.changes));
      }
      frag.appendChild(card);
    }
    list.appendChild(frag);
    container.appendChild(list);
  }

  // --- W1-05 Module Slots (Unit DB & Deck Builder) ---

  function renderUnitDbSlot(container) {
    var card = el('section', 'slot-card');
    card.appendChild(el('h2', 'panel-card-title', t('unitDbTitle')));
    card.appendChild(el('p', '', t('unitDbDesc')));

    var btn = el('button', 'btn-action', t('unitDbProbeBtn'));
    btn.type = 'button';
    btn.id = 'unitDbProbeBtn';
    btn.addEventListener('click', async function () {
      var resp = await state.bridge.loadPublicUnitDbBundle('data/unit-db/manifest.json', location.href);
      if (resp.ok) {
        state.unitDbProbeText = t('unitDbProbeReady') + resp.data.manifest.datasetVersion + ' (' + resp.data.manifest.counts.divisionCount + ' divs / ' + resp.data.manifest.counts.unitCount + ' units)';
      } else {
        state.unitDbProbeText = t('unitDbProbeEmpty') + ' [' + resp.error.code + ']';
      }
      renderMainContent();
    });
    card.appendChild(btn);

    if (state.unitDbProbeText) {
      card.appendChild(el('div', 'deck-feedback', state.unitDbProbeText));
    }
    container.appendChild(card);
  }

  function renderDeckSlot(container) {
    var card = el('section', 'slot-card');
    card.appendChild(el('h2', 'panel-card-title', t('deckTitle')));
    card.appendChild(el('p', '', t('deckDesc')));

    var row = el('div', 'deck-input-row');
    var input = el('input', 'deck-input');
    input.type = 'text';
    input.id = 'deckCodeInput';
    input.placeholder = t('deckPlaceholder');
    input.value = state.deckInputValue;
    input.autocomplete = 'off';
    input.spellcheck = false;

    var btn = el('button', 'btn-primary', t('deckValidateBtn'));
    btn.type = 'button';
    btn.id = 'deckValidateBtn';

    var feedback = el('div', 'deck-feedback', state.deckFeedback || '—');
    feedback.id = 'deckFeedback';

    btn.addEventListener('click', async function () {
      state.deckInputValue = input.value;
      var resp = await state.bridge.invoke('deck.decode', { code: input.value });
      var preview = input.value.length > 96 ? (input.value.slice(0, 96) + '…') : input.value;
      var statusText = resp.ok ? 'OK' : formatBridgeError(resp.error);
      state.deckFeedback = statusText + ' | ' + t('deckEchoLabel') + preview;
      feedback.textContent = state.deckFeedback;
    });

    row.appendChild(input);
    row.appendChild(btn);
    card.appendChild(row);
    card.appendChild(feedback);
    container.appendChild(card);
  }

  // --- Main Render Dispatcher ---

  function renderMainContent() {
    var container = els.mainContent;
    clearChildren(container);

    var isPatch = state.module === 'patch';
    els.patchToolbar.classList.toggle('hidden', !isPatch);
    els.patchDeck.classList.toggle('hidden', !isPatch);

    var modBtns = els.moduleNav.querySelectorAll('.mod-btn');
    for (var i = 0; i < modBtns.length; i++) {
      modBtns[i].classList.toggle('on', modBtns[i].dataset.module === state.module);
    }

    if (state.module === 'units-db') {
      renderUnitDbSlot(container);
      return;
    }
    if (state.module === 'deck') {
      renderDeckSlot(container);
      return;
    }

    if (!state.session) {
      var card = el('div', state.coldError ? 'state-card error' : 'state-card');
      if (state.coldError) {
        card.appendChild(el('div', '', formatBridgeError(state.coldError)));
        card.appendChild(el('div', 'state-code', state.coldError.detailSanitized || state.coldError.code));
      } else {
        card.appendChild(el('div', '', t('emptyManifest')));
      }
      container.appendChild(card);
      return;
    }

    if (state.tab === 'tldr') {
      renderTldrView(container);
    } else if (state.tab === 'units') {
      renderUnitsView(container);
    } else if (state.tab === 'divisions') {
      renderDivisionsView(container);
    } else if (state.tab === 'weapons') {
      renderWeaponsView(container);
    } else if (state.tab === 'mechanics') {
      renderMechanicsView(container);
    }
  }

  function renderAll() {
    updateKpiAndTabs();
    renderMainContent();
  }

  function refreshActiveViewAfterFilter() {
    if (state.module !== 'patch' || !state.session) return;
    if (state.tab === 'units' && state.session.unitsIndex && state.vlist.viewportEl) {
      var allUnits = Array.isArray(state.session.unitsIndex.units) ? state.session.unitsIndex.units : [];
      state.vlist.filtered = Model.filterUnits(allUnits, state.filters);
      if (state.vlist.metaEl && state.vlist.metaEl.firstChild) {
        state.vlist.metaEl.firstChild.textContent = t('unitsShowing') + ': ' + state.vlist.filtered.length + ' / ' + t('unitsTotal') + ': ' + allUnits.length;
      }
      state.vlist.viewportEl.scrollTop = 0;
      renderUnitsVirtualSlice(true);
      return;
    }
    renderMainContent();
  }

  // --- Event Wiring (Strict Event Delegation, ZERO Inline Attributes) ---

  function bindEvents() {
    els.noticeCloseBtn.addEventListener('click', hideNotice);

    els.moduleNav.addEventListener('click', function (ev) {
      var btn = ev.target && ev.target.closest ? ev.target.closest('button[data-module]') : null;
      if (!btn) return;
      var mod = btn.dataset.module;
      if (!Object.prototype.hasOwnProperty.call(VALID_MODULES, mod) || mod === state.module) return;
      state.module = mod;
      renderMainContent();
    });

    els.langGroup.addEventListener('click', function (ev) {
      var btn = ev.target && ev.target.closest ? ev.target.closest('button[data-lang]') : null;
      if (!btn) return;
      var next = I18n.normalizeLang(btn.dataset.lang);
      if (next === state.lang) return;
      state.lang = next;
      state.bridge.invoke('prefs.set', { key: 'lang', value: next });
      applyAppearance();
      renderAll();
    });

    els.themeGroup.addEventListener('click', function (ev) {
      var btn = ev.target && ev.target.closest ? ev.target.closest('button[data-theme]') : null;
      if (!btn) return;
      var next = btn.dataset.theme === 'wuling' ? 'wuling' : 'valley';
      if (next === state.theme) return;
      state.theme = next;
      state.bridge.invoke('prefs.set', { key: 'theme', value: next });
      applyAppearance();
    });

    els.cornerGroup.addEventListener('click', function (ev) {
      var btn = ev.target && ev.target.closest ? ev.target.closest('button[data-corners]') : null;
      if (!btn) return;
      var next = btn.dataset.corners === 'round' ? 'round' : 'sharp';
      if (next === state.corners) return;
      state.corners = next;
      state.bridge.invoke('prefs.set', { key: 'corners', value: next });
      applyAppearance();
    });

    els.pairSelect.addEventListener('change', function () {
      var pairId = els.pairSelect.value;
      if (pairId) {
        switchToManifestPair(pairId);
      }
    });

    function triggerImportPicker() {
      els.importFileInput.value = '';
      els.importFileInput.click();
    }

    els.importBtn.addEventListener('click', triggerImportPicker);
    els.degradedImportBtn.addEventListener('click', triggerImportPicker);

    els.importFileInput.addEventListener('change', function () {
      var file = els.importFileInput.files && els.importFileInput.files[0];
      if (!file) return;
      importLocalJsonPayload({ file: file, kind: 'vdt-full' });
    });

    els.viewTabs.addEventListener('click', function (ev) {
      var btn = ev.target && ev.target.closest ? ev.target.closest('button[data-tab]') : null;
      if (!btn) return;
      var nextTab = btn.dataset.tab;
      if (!Object.prototype.hasOwnProperty.call(VALID_TABS, nextTab) || nextTab === state.tab) return;
      state.tab = nextTab;
      state.viewError = null;
      state.viewLoading = false;
      updateKpiAndTabs();
      renderMainContent();
    });

    // Search with exact 130 ms debounce (W1-04 gate: 120-150 ms)
    els.searchInput.addEventListener('input', function () {
      var val = els.searchInput.value;
      els.searchClearBtn.classList.toggle('hidden', val.length === 0);
      if (state.searchTimer) {
        clearTimeout(state.searchTimer);
      }
      state.searchTimer = setTimeout(function () {
        state.searchTimer = null;
        state.filters.query = val;
        refreshActiveViewAfterFilter();
      }, SEARCH_DEBOUNCE_MS);
    });

    els.searchClearBtn.addEventListener('click', function () {
      if (state.searchTimer) {
        clearTimeout(state.searchTimer);
        state.searchTimer = null;
      }
      els.searchInput.value = '';
      els.searchClearBtn.classList.add('hidden');
      state.filters.query = '';
      refreshActiveViewAfterFilter();
    });

    // Instant 0 ms coalition filter chips
    els.coalChips.addEventListener('click', function (ev) {
      var btn = ev.target && ev.target.closest ? ev.target.closest('button[data-coal]') : null;
      if (!btn) return;
      var val = btn.dataset.coal;
      if (val !== 'ALL' && val !== 'NATO' && val !== 'PACT' && val !== 'OTHER') return;
      state.filters.coalition = val;
      var chips = els.coalChips.querySelectorAll('.fchip');
      for (var i = 0; i < chips.length; i++) {
        chips[i].classList.toggle('on', chips[i].dataset.coal === val);
      }
      refreshActiveViewAfterFilter();
    });

    // Instant 0 ms impact filter chips
    els.impactChips.addEventListener('click', function (ev) {
      var btn = ev.target && ev.target.closest ? ev.target.closest('button[data-impact]') : null;
      if (!btn) return;
      var val = btn.dataset.impact;
      if (val !== 'ALL' && val !== 'buff' && val !== 'neutral' && val !== 'nerf') return;
      state.filters.impact = val;
      var chips = els.impactChips.querySelectorAll('.fchip');
      for (var i = 0; i < chips.length; i++) {
        chips[i].classList.toggle('on', chips[i].dataset.impact === val);
      }
      refreshActiveViewAfterFilter();
    });
  }

  // --- Boot Sequence ---

  async function boot() {
    els = {
      degradedBanner: $('degradedBanner'),
      degradedBadge: $('degradedBadge'),
      degradedText: $('degradedText'),
      degradedImportBtn: $('degradedImportBtn'),
      noticeBar: $('noticeBar'),
      noticeText: $('noticeText'),
      noticeCloseBtn: $('noticeCloseBtn'),
      brandSub: $('brandSub'),
      runtimePill: $('runtimePill'),
      moduleNav: $('moduleNav'),
      modBtnPatch: $('modBtnPatch'),
      modBtnUnitDb: $('modBtnUnitDb'),
      modBtnDeck: $('modBtnDeck'),
      langGroup: $('langGroup'),
      themeGroup: $('themeGroup'),
      themeBtnValley: $('themeBtnValley'),
      themeBtnWuling: $('themeBtnWuling'),
      cornerGroup: $('cornerGroup'),
      cornerBtnSharp: $('cornerBtnSharp'),
      cornerBtnRound: $('cornerBtnRound'),
      patchToolbar: $('patchToolbar'),
      pairLabel: $('pairLabel'),
      pairSelect: $('pairSelect'),
      importBtn: $('importBtn'),
      importFileInput: $('importFileInput'),
      sourceMeta: $('sourceMeta'),
      patchDeck: $('patchDeck'),
      kpiDivs: $('kpiDivs'),
      kpiDivsLabel: $('kpiDivsLabel'),
      kpiUnits: $('kpiUnits'),
      kpiUnitsLabel: $('kpiUnitsLabel'),
      kpiChanges: $('kpiChanges'),
      kpiChangesLabel: $('kpiChangesLabel'),
      balBuff: $('balBuff'),
      balNeu: $('balNeu'),
      balNerf: $('balNerf'),
      barBuff: $('barBuff'),
      barNeu: $('barNeu'),
      barNerf: $('barNerf'),
      viewTabs: $('viewTabs'),
      tabBtnTldr: $('tabBtnTldr'),
      tabBtnUnits: $('tabBtnUnits'),
      tabBtnDivisions: $('tabBtnDivisions'),
      tabBtnWeapons: $('tabBtnWeapons'),
      tabBtnMechanics: $('tabBtnMechanics'),
      cntTldr: $('cntTldr'),
      cntUnits: $('cntUnits'),
      cntDivisions: $('cntDivisions'),
      cntWeapons: $('cntWeapons'),
      cntMechanics: $('cntMechanics'),
      searchInput: $('searchInput'),
      searchClearBtn: $('searchClearBtn'),
      coalChips: $('coalChips'),
      coalAll: $('coalAll'),
      coalOther: $('coalOther'),
      impactChips: $('impactChips'),
      impactAll: $('impactAll'),
      impactBuff: $('impactBuff'),
      impactNeu: $('impactNeu'),
      impactNerf: $('impactNerf'),
      mainContent: $('mainContent')
    };

    state.bridge = BridgeLib.getDefaultBridge();
    state.caps = state.bridge.getCapabilities();
    els.runtimePill.textContent = state.caps.runtime;

    // Load persisted non-sensitive UI prefs with strict allowlist validation
    var pLang = await state.bridge.invoke('prefs.get', { key: 'lang' });
    if (pLang.ok && (pLang.data.value === 'zh-CN' || pLang.data.value === 'en-US')) {
      state.lang = pLang.data.value;
    }
    var pTheme = await state.bridge.invoke('prefs.get', { key: 'theme' });
    if (pTheme.ok && (pTheme.data.value === 'valley' || pTheme.data.value === 'wuling')) {
      state.theme = pTheme.data.value;
    }
    var pCorners = await state.bridge.invoke('prefs.get', { key: 'corners' });
    if (pCorners.ok && (pCorners.data.value === 'sharp' || pCorners.data.value === 'round')) {
      state.corners = pCorners.data.value;
    }

    // Parse safe route params
    var route = parseSafeRouteParams();
    if (route.module && Object.prototype.hasOwnProperty.call(VALID_MODULES, route.module)) {
      state.module = route.module;
    }
    if (route.tab && Object.prototype.hasOwnProperty.call(VALID_TABS, route.tab)) {
      state.tab = route.tab;
    }
    if (route.q) {
      state.filters.query = route.q;
      els.searchInput.value = route.q;
      els.searchClearBtn.classList.remove('hidden');
    }

    applyAppearance();
    bindEvents();

    // Persistent Offline Degraded banner under file: protocol (bridge-v1 §2.2)
    if (state.caps.runtime === 'web-file-fallback') {
      els.degradedBanner.classList.remove('hidden');
      els.pairSelect.disabled = true;
      renderAll();
      finishBoot();
      return;
    }

    // Offline single-file export snapshot (data island preferred, legacy exportDocument compat)
    if (state.caps.runtime === 'desktop-offline-export') {
      els.importBtn.classList.add('hidden');
      els.pairSelect.disabled = true;
      try {
        var snap = state.bridge.readOfflineSnapshot();
        BridgeLib.validateVdtDocument(snap, 'full', null);
        state.session = Model.createSessionFromFull(snap, 'offline', 'offline-snapshot');
        if (!state.session.hasTldr && state.tab === 'tldr') {
          state.tab = 'divisions';
        }
      } catch (err) {
        state.coldError = BridgeLib.isBridgeError(err) ? err : BridgeLib.createBridgeError('CONTRACT_SCHEMA_INVALID', 'Offline snapshot validation failed.', 'validator');
      }
      renderAll();
      finishBoot();
      return;
    }

    // Web HTTP(S): load manifest + latest (or route-selected) index (2 JSON requests, 0 detail shards)
    if (state.caps.canFetchSameOriginData) {
      var manifestPath = (route.manifest && /^[A-Za-z0-9][A-Za-z0-9._/-]*\.json$/.test(route.manifest) && route.manifest.length <= 128)
        ? route.manifest
        : 'data/vdt/manifest.json';
      var baseUrl = location.href.replace(/[?#].*$/, '');
      var mResp = await state.bridge.invoke('data.loadManifest', {
        channel: 'vdt',
        path: manifestPath,
        baseUrl: baseUrl,
        rootPrefixUrl: baseUrl
      });

      if (!mResp.ok) {
        state.coldError = mResp.error;
        populatePairSelect();
        renderAll();
        finishBoot();
        return;
      }

      state.manifest = mResp.data.data;
      state.manifestBaseUrl = mResp.data.url.replace(/[^/]*$/, '');
      populatePairSelect();

      var pairs = Array.isArray(state.manifest.pairs) ? state.manifest.pairs : [];
      var targetPairId = route.pair || state.manifest.latestPairId || (pairs[0] ? pairs[0].pairId : null);
      if (targetPairId) {
        await switchToManifestPair(targetPairId);
      } else {
        renderAll();
      }
    }

    finishBoot();
  }

  function finishBoot() {
    state.bootReady = true;
    state.ttiMs = Math.round(((typeof performance !== 'undefined' ? performance.now() : Date.now()) - bootStartMark) * 100) / 100;
    document.documentElement.setAttribute('data-warnerd-ready', '1');
  }

  // Read-only test & diagnostics interface (never allows privilege/devMode escalation)
  root.__WARNERD_WEB_API__ = Object.freeze({
    isReady: function () { return state.bootReady; },
    getTtiMs: function () { return state.ttiMs; },
    getRuntime: function () { return state.caps ? state.caps.runtime : null; },
    getCapabilities: function () { return state.caps; },
    getTab: function () { return state.tab; },
    getModule: function () { return state.module; },
    getSessionSummary: function () {
      if (!state.session) return null;
      return {
        sourceKind: state.session.sourceKind,
        sourceLabel: state.session.sourceLabel,
        pairId: state.session.pairId,
        fromVersion: state.session.meta.fromVersion,
        toVersion: state.session.meta.toVersion,
        hasTldr: state.session.hasTldr,
        filteredUnitsCount: state.vlist.filtered.length,
        expandedUnitId: state.expandedUnitId,
        cachedUnitDetails: state.session.unitDetailMap.size
      };
    },
    getFilters: function () {
      return { query: state.filters.query, coalition: state.filters.coalition, impact: state.filters.impact };
    },
    getNoticeText: function () {
      return els.noticeBar && !els.noticeBar.classList.contains('hidden') ? els.noticeText.textContent : '';
    },
    getDomNodeCount: function () {
      return document.getElementsByTagName('*').length;
    },
    getSearchDebounceMs: function () {
      return SEARCH_DEBOUNCE_MS;
    },
    switchPair: function (pairId) {
      return switchToManifestPair(pairId);
    },
    importLocalText: function (text, fileName) {
      return importLocalJsonPayload({ text: text, fileName: fileName || 'imported.json', kind: 'vdt-full' });
    },
    scrollUnitsToBottom: function () {
      if (!state.vlist.viewportEl) return false;
      state.vlist.viewportEl.scrollTop = state.vlist.viewportEl.scrollHeight;
      renderUnitsVirtualSlice(true);
      return true;
    }
  });

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', boot, { once: true });
  } else {
    boot();
  }
})(typeof globalThis !== 'undefined' ? globalThis : this);
