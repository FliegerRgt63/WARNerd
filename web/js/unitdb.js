/* WARNerd Web V1 — Public Unit DB (79 Divisions / 3,241 Units) Model, Compendium, Compare & Deck Builder
 * Strict public-unit-db-export-v1 & deck-codec-golden-v1 compliance.
 * Zero innerHTML, zero inline handlers, zero inline <svg>, Map-based indexes (prototype-pollution proof).
 */
(function (root) {
  'use strict';

  var AMMO_PARAM_KEYS = Object.freeze([
    'PhysicalDamages',
    'SuppressDamages',
    'Idling',
    'Moving',
    'MinimumRangeGRU',
    'MaximumRangeGRU',
    'MinimumRangeHelicopterGRU',
    'MaximumRangeHelicopterGRU',
    'MinimumRangeAirplaneGRU',
    'MaximumRangeAirplaneGRU',
    'MinimumRangeProjectileGRU',
    'MaximumRangeProjectileGRU',
    'TimeBetweenTwoShots',
    'TimeBetweenTwoSalvos',
    'AimingTime',
    'MaxSuccessiveHitCount',
    'ShotsCountPerSalvo',
    'RadiusSplashPhysicalDamagesGRU',
    'ProjectileSpeedGRU',
    'SupplyCost',
    'RadiusSplashSuppressDamagesGRU',
    'DispersionAtMinRangeGRU',
    'DispersionAtMaxRangeGRU'
  ]);

  var MISSILE_PARAM_KEYS = Object.freeze([
    'defaultSpeed',
    'defaultAcceleration',
    'ascentSpeed',
    'ascentAcceleration',
    'terminalSpeed',
    'terminalAcceleration',
    'cruiseAltitude',
    'terminalStartDistance',
    'stressCapacity'
  ]);

  var SLOT_ORDER = Object.freeze([
    'Logistic', 'Infantry', 'Tanks', 'Recons', 'Art', 'DCA', 'Helis', 'Planes', 'Defense'
  ]);

  var ATTR_GROUPS = Object.freeze({
    protection: Object.freeze([
      { key: 'price', i18n: 'attrPrice', kind: 'num' },
      { key: 'hp', i18n: 'attrHp', kind: 'num' },
      { key: 'armorFront', i18n: 'attrArmorFront', kind: 'armor' },
      { key: 'armorSides', i18n: 'attrArmorSides', kind: 'armor' },
      { key: 'armorRear', i18n: 'attrArmorRear', kind: 'armor' },
      { key: 'armorTop', i18n: 'attrArmorTop', kind: 'armor' },
      { key: 'era', i18n: 'attrEra', kind: 'bool' },
      { key: 'aaRadar', i18n: 'attrAaRadar', kind: 'bool' },
      { key: 'ecm', i18n: 'attrEcm', kind: 'num' },
      { key: 'concealment', i18n: 'attrConcealment', kind: 'num' },
      { key: 'dangerousness', i18n: 'attrDangerousness', kind: 'num' },
      { key: 'bombMode', i18n: 'attrBombMode', kind: 'str' }
    ]),
    mobility: Object.freeze([
      { key: 'speed', i18n: 'attrSpeed', kind: 'num' },
      { key: 'roadSpeed', i18n: 'attrRoadSpeed', kind: 'num' },
      { key: 'fuelCapacity', i18n: 'attrFuelCapacity', kind: 'num' },
      { key: 'fuelMoveDuration', i18n: 'attrFuelMoveDuration', kind: 'num' },
      { key: 'deployTime', i18n: 'attrDeployTime', kind: 'num' },
      { key: 'packTime', i18n: 'attrPackTime', kind: 'num' },
      { key: 'supplyCapacity', i18n: 'attrSupplyCapacity', kind: 'num' }
    ]),
    optics: Object.freeze([
      { key: 'visionStandard', i18n: 'attrVisionStandard', kind: 'num' },
      { key: 'visionLow', i18n: 'attrVisionLow', kind: 'num' },
      { key: 'visionHigh', i18n: 'attrVisionHigh', kind: 'num' },
      { key: 'opticStandard', i18n: 'attrOpticStandard', kind: 'num' },
      { key: 'opticLow', i18n: 'attrOpticLow', kind: 'num' },
      { key: 'opticHigh', i18n: 'attrOpticHigh', kind: 'num' },
      { key: 'opticAntiRadar', i18n: 'attrOpticAntiRadar', kind: 'num' }
    ]),
    aviation: Object.freeze([
      { key: 'altGRU', i18n: 'attrAltGRU', kind: 'num' },
      { key: 'planeSpeed', i18n: 'attrPlaneSpeed', kind: 'num' },
      { key: 'agilityGRU', i18n: 'attrAgilityGRU', kind: 'num' },
      { key: 'flyAltGRU', i18n: 'attrFlyAltGRU', kind: 'num' },
      { key: 'nearGroundAltGRU', i18n: 'attrNearGroundAltGRU', kind: 'num' },
      { key: 'bombDist', i18n: 'attrBombDist', kind: 'num' },
      { key: 'bombTime', i18n: 'attrBombTime', kind: 'num' }
    ])
  });

  function formatNullableNum(v) {
    if (v === null || v === undefined) return '—';
    if (typeof v === 'number') return Number.isFinite(v) ? String(v) : '—';
    return String(v);
  }

  function formatArmor(armor) {
    if (!armor || typeof armor !== 'object') return '—';
    var fam = typeof armor.family === 'string' && armor.family.length > 0 ? armor.family : '?';
    var idx = typeof armor.index === 'number' && Number.isFinite(armor.index) ? String(armor.index) : '—';
    return fam + ' : ' + idx;
  }

  function formatBool(v, lang, i18n) {
    if (v === null || v === undefined) return '—';
    return v ? i18n.t(lang, 'udbBoolYes') : i18n.t(lang, 'udbBoolNo');
  }

  function formatAttrValue(attrs, spec, lang, i18n) {
    if (!attrs || typeof attrs !== 'object') return '—';
    var v = attrs[spec.key];
    if (spec.kind === 'armor') return formatArmor(v);
    if (spec.kind === 'bool') return formatBool(v, lang, i18n);
    if (spec.kind === 'str') return (typeof v === 'string' && v.length > 0) ? v : '—';
    return formatNullableNum(v);
  }

  function coalitionIconPath(coal) {
    if (coal === 'NATO') return 'assets/icons/coalition-nato.svg';
    if (coal === 'PACT') return 'assets/icons/coalition-pact.svg';
    return 'assets/icons/coalition-other.svg';
  }

  // --- Data Model Builder (Single-pass Map Indexing) ---

  function createModel(manifest, unitsDoc, codecMap) {
    var dlcById = new Map();
    var dlcs = Array.isArray(unitsDoc.dlcs) ? unitsDoc.dlcs : [];
    for (var i = 0; i < dlcs.length; i++) {
      if (dlcs[i] && typeof dlcs[i].dlcId === 'string') {
        dlcById.set(dlcs[i].dlcId, dlcs[i]);
      }
    }

    var ammoById = new Map();
    var ammos = Array.isArray(unitsDoc.ammunition) ? unitsDoc.ammunition : [];
    for (var a = 0; a < ammos.length; a++) {
      if (ammos[a] && typeof ammos[a].ammunitionId === 'string') {
        ammoById.set(ammos[a].ammunitionId, ammos[a]);
      }
    }

    var missileById = new Map();
    var missiles = Array.isArray(unitsDoc.missiles) ? unitsDoc.missiles : [];
    for (var m = 0; m < missiles.length; m++) {
      if (missiles[m] && typeof missiles[m].missileId === 'string') {
        missileById.set(missiles[m].missileId, missiles[m]);
      }
    }

    var unitById = new Map();
    var unitSearchText = new Map();
    var countrySet = new Set();
    var slotSet = new Set();
    var fobCount = 0;
    var transportOnlyCount = 0;
    var weaponMountCount = 0;
    var units = Array.isArray(unitsDoc.units) ? unitsDoc.units : [];

    for (var u = 0; u < units.length; u++) {
      var unit = units[u];
      if (!unit || typeof unit.unitId !== 'string') continue;
      unitById.set(unit.unitId, unit);
      if (unit.country) countrySet.add(unit.country);
      if (unit.slot) slotSet.add(unit.slot);
      if (unit.isBuilding) fobCount += 1;
      if (unit.isTransportOnly) transportOnlyCount += 1;
      if (Array.isArray(unit.weapons)) weaponMountCount += unit.weapons.length;

      var zh = unit.names && typeof unit.names.zh === 'string' ? unit.names.zh : '';
      var en = unit.names && typeof unit.names.en === 'string' ? unit.names.en : '';
      var specs = Array.isArray(unit.specialties) ? unit.specialties.join(' ') : '';
      var skills = Array.isArray(unit.skills) ? unit.skills.join(' ') : '';
      unitSearchText.set(
        unit.unitId,
        (unit.unitId + ' ' + zh + ' ' + en + ' ' + (unit.country || '') + ' ' + (unit.slot || '') + ' ' + specs + ' ' + skills).toLowerCase()
      );
    }

    var divisionById = new Map();
    var divisionSearchText = new Map();
    var unitDivisionsMap = new Map(); // unitId -> Array<{ divisionId, slot, asTransportForCount, pool }>
    var divisions = Array.isArray(unitsDoc.divisions) ? unitsDoc.divisions : [];

    function pushDivRef(uid, divId, slotName, poolEntry, isTransport) {
      var list = unitDivisionsMap.get(uid);
      if (!list) {
        list = [];
        unitDivisionsMap.set(uid, list);
      }
      for (var r = 0; r < list.length; r++) {
        if (list[r].divisionId === divId && list[r].slot === slotName && list[r].isTransport === isTransport) {
          if (isTransport) list[r].carrierCount += 1;
          return;
        }
      }
      list.push({
        divisionId: divId,
        slot: slotName,
        isTransport: isTransport,
        carrierCount: isTransport ? 1 : 0,
        pool: poolEntry || null
      });
    }

    for (var d = 0; d < divisions.length; d++) {
      var div = divisions[d];
      if (!div || typeof div.divisionId !== 'string') continue;
      divisionById.set(div.divisionId, div);
      var dZh = div.names && typeof div.names.zh === 'string' ? div.names.zh : '';
      var dEn = div.names && typeof div.names.en === 'string' ? div.names.en : '';
      divisionSearchText.set(
        div.divisionId,
        (div.divisionId + ' ' + dZh + ' ' + dEn + ' ' + (div.country || '') + ' ' + (div.coalition || '') + ' ' + (div.dlcId || '')).toLowerCase()
      );

      var slots = Array.isArray(div.slots) ? div.slots : [];
      for (var s = 0; s < slots.length; s++) {
        var slotObj = slots[s];
        if (!slotObj || !Array.isArray(slotObj.pool)) continue;
        for (var p = 0; p < slotObj.pool.length; p++) {
          var pe = slotObj.pool[p];
          if (!pe || typeof pe.unitId !== 'string') continue;
          pushDivRef(pe.unitId, div.divisionId, slotObj.slot, pe, false);
          if (Array.isArray(pe.allowedTransports)) {
            for (var tr = 0; tr < pe.allowedTransports.length; tr++) {
              var te = pe.allowedTransports[tr];
              if (te && typeof te.transportId === 'string') {
                pushDivRef(te.transportId, div.divisionId, slotObj.slot, null, true);
              }
            }
          }
        }
      }
    }

    var countries = Array.from(countrySet).sort();
    var slotsSorted = Array.from(slotSet).sort(function (x, y) {
      var ix = SLOT_ORDER.indexOf(x);
      var iy = SLOT_ORDER.indexOf(y);
      if (ix >= 0 && iy >= 0) return ix - iy;
      if (ix >= 0) return -1;
      if (iy >= 0) return 1;
      return x < y ? -1 : (x > y ? 1 : 0);
    });

    return {
      manifest: manifest,
      unitsDoc: unitsDoc,
      codecMap: codecMap,
      datasetVersion: manifest.datasetVersion,
      dlcs: dlcs,
      dlcById: dlcById,
      divisions: divisions,
      divisionById: divisionById,
      divisionSearchText: divisionSearchText,
      units: units,
      unitById: unitById,
      unitSearchText: unitSearchText,
      ammoById: ammoById,
      missileById: missileById,
      unitDivisionsMap: unitDivisionsMap,
      countries: countries,
      slots: slotsSorted,
      stats: {
        divisionCount: divisions.length,
        dlcCount: dlcs.length,
        unitCount: units.length,
        fobCount: fobCount,
        transportOnlyCount: transportOnlyCount,
        weaponMountCount: weaponMountCount,
        ammoCount: ammos.length,
        missileCount: missiles.length
      }
    };
  }

  function filterPublicUnits(model, filters) {
    if (!model) return [];
    var q = (filters.query || '').trim().toLowerCase();
    var coal = filters.coalition || 'ALL';
    var country = filters.country || 'ALL';
    var slot = filters.slot || 'ALL';
    var dlc = filters.dlc || 'ALL';
    var role = filters.role || 'ALL';

    if (!q && coal === 'ALL' && country === 'ALL' && slot === 'ALL' && dlc === 'ALL' && role === 'ALL') {
      return model.units;
    }

    var out = [];
    var all = model.units;
    for (var i = 0; i < all.length; i++) {
      var u = all[i];
      if (coal !== 'ALL' && u.coalition !== coal) continue;
      if (country !== 'ALL' && u.country !== country) continue;
      if (slot !== 'ALL' && u.slot !== slot) continue;
      if (role === 'FOB' && !u.isBuilding) continue;
      if (role === 'TRANSPORT' && !u.isTransportOnly) continue;
      if (role === 'COMBAT' && (u.isBuilding || u.isTransportOnly)) continue;
      if (dlc !== 'ALL') {
        if (!Array.isArray(u.dlcIds) || u.dlcIds.indexOf(dlc) < 0) continue;
      }
      if (q) {
        var hay = model.unitSearchText.get(u.unitId) || '';
        if (hay.indexOf(q) < 0) continue;
      }
      out.push(u);
    }
    return out;
  }

  // --- Data-Driven 79-Division Deck Builder Engine ---

  function findSlotRule(div, slotName) {
    if (!div || !Array.isArray(div.slots)) return null;
    for (var i = 0; i < div.slots.length; i++) {
      if (div.slots[i].slot === slotName) return div.slots[i];
    }
    return null;
  }

  function findPoolEntry(slotRule, unitId) {
    if (!slotRule || !Array.isArray(slotRule.pool)) return null;
    for (var i = 0; i < slotRule.pool.length; i++) {
      if (slotRule.pool[i].unitId === unitId) return slotRule.pool[i];
    }
    return null;
  }

  function findUnitPoolInDivision(div, unitId) {
    if (!div || !Array.isArray(div.slots)) return null;
    for (var s = 0; s < div.slots.length; s++) {
      var slotRule = div.slots[s];
      var pe = findPoolEntry(slotRule, unitId);
      if (pe) return { slot: slotRule.slot, slotRule: slotRule, pool: pe };
    }
    return null;
  }

  function countLogisticCards(cards) {
    if (!Array.isArray(cards)) return 0;
    var count = 0;
    for (var i = 0; i < cards.length; i++) {
      if (cards[i] && cards[i].slot === 'Logistic') {
        count += 1;
      }
    }
    return count;
  }

  function computeDeckMetrics(model, divisionId, cards) {
    var div = model ? model.divisionById.get(divisionId) : null;
    var hasValidMaxAP = Boolean(div && typeof div.maxAP === 'number' && Number.isInteger(div.maxAP) && div.maxAP > 0);
    var maxAP = hasValidMaxAP ? div.maxAP : null;
    var slotCounts = new Map();
    var unitCounts = new Map();
    var usedAP = 0;
    var totalPoints = 0;
    var totalUnits = 0;
    var enrichedCards = [];

    for (var i = 0; i < cards.length; i++) {
      var card = cards[i];
      var slotRule = div ? findSlotRule(div, card.slot) : null;
      var pool = slotRule ? findPoolEntry(slotRule, card.unitId) : null;
      var prevSlot = slotCounts.get(card.slot) || 0;
      var apCost = (slotRule && Array.isArray(slotRule.costs) && prevSlot < slotRule.costs.length)
        ? slotRule.costs[prevSlot]
        : 0;
      usedAP += apCost;
      slotCounts.set(card.slot, prevSlot + 1);

      var uKey = card.slot + '::' + card.unitId;
      unitCounts.set(uKey, (unitCounts.get(uKey) || 0) + 1);

      var qty = (pool && Array.isArray(pool.quantityByVet) && card.vet < pool.quantityByVet.length)
        ? pool.quantityByVet[card.vet]
        : 0;
      var unitPrice = pool ? pool.unitPrice : 0;
      var trPrice = 0;
      if (card.transportId && pool && Array.isArray(pool.allowedTransports)) {
        for (var t = 0; t < pool.allowedTransports.length; t++) {
          if (pool.allowedTransports[t].transportId === card.transportId) {
            trPrice = pool.allowedTransports[t].transportPrice || 0;
            break;
          }
        }
      }
      var cardPoints = qty * (unitPrice + trPrice);
      totalPoints += cardPoints;
      totalUnits += qty;

      enrichedCards.push({
        index: i,
        slot: card.slot,
        unitId: card.unitId,
        vet: card.vet,
        transportId: card.transportId,
        quantity: qty,
        unitPrice: unitPrice,
        transportPrice: trPrice,
        apCost: apCost,
        cardPoints: cardPoints
      });
    }

    return {
      division: div,
      hasValidMaxAP: hasValidMaxAP,
      maxAP: maxAP,
      usedAP: usedAP,
      totalCards: cards.length,
      logisticCards: slotCounts.get('Logistic') || 0,
      totalPoints: totalPoints,
      totalUnits: totalUnits,
      slotCounts: slotCounts,
      unitCounts: unitCounts,
      enrichedCards: enrichedCards
    };
  }

  function validateAddCard(model, divisionId, cards, slotName, unitId, vet, transportId) {
    var div = model ? model.divisionById.get(divisionId) : null;
    if (!div || typeof div.maxAP !== 'number' || !Number.isInteger(div.maxAP) || div.maxAP <= 0) {
      return { ok: false, errorKey: 'err.policy_fail_closed' };
    }
    var slotRule = findSlotRule(div, slotName);
    if (!slotRule) return { ok: false, errorKey: 'deckErrSlotFull' };
    var pool = findPoolEntry(slotRule, unitId);
    if (!pool) return { ok: false, errorKey: 'err.policy_fail_closed' };

    // 1. Veterancy check via quantityByVet
    if (
      !Number.isInteger(vet) ||
      vet < 0 ||
      !Array.isArray(pool.quantityByVet) ||
      vet >= pool.quantityByVet.length ||
      !(pool.quantityByVet[vet] > 0)
    ) {
      return { ok: false, errorKey: 'deckErrVetUnavailable' };
    }

    // 2. Transport check (strictly forbid silent default)
    var allowedTr = Array.isArray(pool.allowedTransports) ? pool.allowedTransports : [];
    var normTr = (typeof transportId === 'string' && transportId.length > 0) ? transportId : null;
    if (normTr === null) {
      if (!pool.withoutTransport && allowedTr.length > 0) {
        return { ok: false, errorKey: 'deckErrTransportRequired' };
      }
    } else {
      var trAllowed = false;
      for (var t = 0; t < allowedTr.length; t++) {
        if (allowedTr[t].transportId === normTr) {
          trAllowed = true;
          break;
        }
      }
      if (!trAllowed) {
        return { ok: false, errorKey: 'deckErrTransportInvalid' };
      }
    }

    // 3. Capacity, maxCards & maxAP check
    var metrics = computeDeckMetrics(model, divisionId, cards);
    var curSlotCount = metrics.slotCounts.get(slotName) || 0;
    if (curSlotCount >= slotRule.costs.length) {
      return { ok: false, errorKey: 'deckErrSlotFull' };
    }
    var curUnitCount = metrics.unitCounts.get(slotName + '::' + unitId) || 0;
    if (pool.maxCards !== null && pool.maxCards !== undefined && curUnitCount >= pool.maxCards) {
      return { ok: false, errorKey: 'deckErrMaxCards' };
    }
    var nextAp = slotRule.costs[curSlotCount];
    if (!metrics.hasValidMaxAP) {
      return { ok: false, errorKey: 'err.policy_fail_closed' };
    }
    if (metrics.usedAP + nextAp > metrics.maxAP) {
      return { ok: false, errorKey: 'deckErrApExceeded' };
    }

    return { ok: true, apCost: nextAp, transportId: normTr };
  }

  function dtoToBuilderCards(model, decodedDto) {
    var div = model.divisionById.get(decodedDto.divisionId);
    if (!div) return null;
    var out = [];
    for (var i = 0; i < decodedDto.cards.length; i++) {
      var c = decodedDto.cards[i];
      var found = findUnitPoolInDivision(div, c.unitId);
      if (!found) return null;
      out.push({
        slot: found.slot,
        unitId: c.unitId,
        vet: c.vet,
        transportId: c.transportId
      });
    }
    return out;
  }

  // --- Safe DOM Helpers ---

  function clearChildren(node) {
    while (node.firstChild) node.removeChild(node.firstChild);
  }

  function el(tag, className, text) {
    var n = document.createElement(tag);
    if (className) n.className = className;
    if (text !== undefined && text !== null) n.textContent = String(text);
    return n;
  }

  function safeStaticImg(src, alt, className) {
    var img = document.createElement('img');
    img.className = className;
    img.src = src;
    img.alt = alt || '';
    img.dataset.src = src;
    return img;
  }

  // --- Recycled Virtual Scroll Pool for Public Unit Compendium (3,241+ units at 60 FPS) ---

  var COMP_ROW_HEIGHT = 56;
  var COMP_OVERSCAN = 6;

  function mountRecycledUnitList(viewport, spacer, itemsWrap, initialItems, opts) {
    var pool = [];
    var items = initialItems || [];
    var lastStart = -1;
    var lastEnd = -1;
    var lastSelected = '';
    var lastCompareKey = '';
    var lastLang = '';
    var rafScheduled = false;

    function createRowSlot() {
      var row = el('div', 'udb-row');
      var mainBtn = el('button', 'udb-row-main');
      mainBtn.type = 'button';
      mainBtn.dataset.action = 'select-unit';

      var iconImg = safeStaticImg('assets/icons/coalition-other.svg', '', 'icon-sm');
      var textWrap = el('div', 'tldr-item-main');
      var titleEl = el('div', 'unit-row-title');
      var metaEl = el('div', 'unit-row-meta');
      textWrap.appendChild(titleEl);
      textWrap.appendChild(metaEl);

      var badgesWrap = el('div', 'chip-group');
      var roleTag = el('span', 'badge hidden');
      var priceTag = el('span', 'badge');
      badgesWrap.appendChild(roleTag);
      badgesWrap.appendChild(priceTag);

      mainBtn.appendChild(iconImg);
      mainBtn.appendChild(textWrap);
      mainBtn.appendChild(badgesWrap);

      var actionsWrap = el('div', 'udb-row-actions');
      var cmpABtn = el('button', 'btn-mini', 'A');
      cmpABtn.type = 'button';
      cmpABtn.dataset.action = 'set-cmp-a';
      var cmpBBtn = el('button', 'btn-mini', 'B');
      cmpBBtn.type = 'button';
      cmpBBtn.dataset.action = 'set-cmp-b';
      actionsWrap.appendChild(cmpABtn);
      actionsWrap.appendChild(cmpBBtn);

      row.appendChild(mainBtn);
      row.appendChild(actionsWrap);

      return {
        row: row,
        mainBtn: mainBtn,
        iconImg: iconImg,
        titleEl: titleEl,
        metaEl: metaEl,
        roleTag: roleTag,
        priceTag: priceTag,
        cmpABtn: cmpABtn,
        cmpBBtn: cmpBBtn
      };
    }

    function ensurePoolSize(needed) {
      if (pool.length >= needed) return;
      var frag = document.createDocumentFragment();
      while (pool.length < needed) {
        var slot = createRowSlot();
        slot.row.classList.add('hidden');
        pool.push(slot);
        frag.appendChild(slot.row);
      }
      itemsWrap.appendChild(frag);
    }

    function render(force) {
      var total = items.length;
      spacer.style.height = (total * COMP_ROW_HEIGHT) + 'px';
      var curSelected = opts.getSelectedId() || '';
      var curCmpA = opts.getCompareA() || '';
      var curCmpB = opts.getCompareB() || '';
      var curCmpKey = curCmpA + '|' + curCmpB;
      var curLang = opts.getLang();

      if (total === 0) {
        for (var h = 0; h < pool.length; h++) {
          pool[h].row.classList.add('hidden');
        }
        lastStart = 0;
        lastEnd = 0;
        return;
      }

      var scrollTop = viewport.scrollTop;
      var viewH = viewport.clientHeight || 480;
      var start = Math.max(0, Math.floor(scrollTop / COMP_ROW_HEIGHT) - COMP_OVERSCAN);
      var count = Math.ceil(viewH / COMP_ROW_HEIGHT) + COMP_OVERSCAN * 2;
      var end = Math.min(total, start + count);

      if (!force && start === lastStart && end === lastEnd && curSelected === lastSelected && curCmpKey === lastCompareKey && curLang === lastLang) {
        return;
      }
      lastStart = start;
      lastEnd = end;
      lastSelected = curSelected;
      lastCompareKey = curCmpKey;
      lastLang = curLang;

      var visible = end - start;
      ensurePoolSize(visible);
      itemsWrap.style.transform = 'translateY(' + (start * COMP_ROW_HEIGHT) + 'px)';

      for (var i = 0; i < pool.length; i++) {
        var slot = pool[i];
        if (i >= visible) {
          slot.row.classList.add('hidden');
          continue;
        }
        var u = items[start + i];
        slot.row.classList.remove('hidden');
        slot.row.classList.toggle('selected', u.unitId === curSelected);
        slot.mainBtn.dataset.unitId = u.unitId;
        slot.cmpABtn.dataset.unitId = u.unitId;
        slot.cmpBBtn.dataset.unitId = u.unitId;

        var nextIcon = coalitionIconPath(u.coalition);
        if (slot.iconImg.dataset.src !== nextIcon) {
          slot.iconImg.src = nextIcon;
          slot.iconImg.dataset.src = nextIcon;
          slot.iconImg.alt = u.coalition || 'UNKNOWN';
        }
        slot.titleEl.textContent = opts.locText(u.names, u.unitId);
        slot.metaEl.textContent = u.unitId + ' · ' + (u.country || '—') + ' · ' + (u.slot || '—');

        if (u.isBuilding) {
          slot.roleTag.textContent = opts.t('udbTagFob');
          slot.roleTag.className = 'badge badge-buff';
        } else if (u.isTransportOnly) {
          slot.roleTag.textContent = opts.t('udbTagTransportOnly');
          slot.roleTag.className = 'badge badge-neutral';
        } else {
          slot.roleTag.className = 'badge hidden';
        }

        var price = u.attributes && u.attributes.price !== null && u.attributes.price !== undefined
          ? (u.attributes.price + ' pts')
          : '—';
        slot.priceTag.textContent = price;

        slot.cmpABtn.classList.toggle('on', u.unitId === curCmpA);
        slot.cmpBBtn.classList.toggle('on', u.unitId === curCmpB);
      }
    }

    viewport.addEventListener('scroll', function () {
      if (rafScheduled) return;
      rafScheduled = true;
      requestAnimationFrame(function () {
        rafScheduled = false;
        render(false);
      });
    }, { passive: true });

    render(true);

    return {
      updateItems: function (nextItems, resetScroll) {
        items = nextItems || [];
        if (resetScroll) viewport.scrollTop = 0;
        render(true);
      },
      refresh: function () {
        render(true);
      }
    };
  }

  // --- Unit Detail Renderer (Full 4-Way Armor + ERA + AA Radar + 23 Ammo + 9 Missile + Division Reverse Lookup) ---

  function renderUnitDetailPanel(container, model, unit, ctx) {
    clearChildren(container);
    if (!unit) {
      container.appendChild(el('div', 'state-card', ctx.t('udbSelectUnitHint')));
      return;
    }

    var card = el('article', 'udb-detail-card');
    card.dataset.unitDetailId = unit.unitId;

    // Header
    var head = el('div', 'udb-detail-head');
    var headLeft = el('div', 'udb-detail-title-wrap');
    var titleRow = el('div', 'acc-head-left');
    titleRow.appendChild(safeStaticImg(coalitionIconPath(unit.coalition), unit.coalition || 'UNKNOWN', 'icon-sm'));
    titleRow.appendChild(el('h2', 'udb-detail-title', ctx.locText(unit.names, unit.unitId)));
    headLeft.appendChild(titleRow);

    var subLine = el('div', 'unit-row-meta',
      unit.unitId + ' · ' + (unit.coalition || 'UNKNOWN') + ' · ' + (unit.country || '—') + ' · ' + (unit.slot || '—')
    );
    headLeft.appendChild(subLine);

    var tagRow = el('div', 'chip-group');
    if (unit.isBuilding) tagRow.appendChild(el('span', 'badge badge-buff', ctx.t('udbTagFob')));
    if (unit.isTransportOnly) tagRow.appendChild(el('span', 'badge badge-neutral', ctx.t('udbTagTransportOnly')));
    if (unit.attributes && unit.attributes.era === true) tagRow.appendChild(el('span', 'badge badge-nato', 'ERA'));
    if (unit.attributes && unit.attributes.aaRadar === true) tagRow.appendChild(el('span', 'badge badge-pact', 'AA RADAR'));
    if (Array.isArray(unit.dlcIds)) {
      for (var d = 0; d < unit.dlcIds.length; d++) {
        var dlcObj = model.dlcById.get(unit.dlcIds[d]);
        tagRow.appendChild(el('span', 'badge', dlcObj ? ctx.locText(dlcObj.names, dlcObj.dlcId) : unit.dlcIds[d]));
      }
    }
    headLeft.appendChild(tagRow);
    head.appendChild(headLeft);

    var headActions = el('div', 'chip-group');
    var btnA = el('button', ctx.compareA === unit.unitId ? 'btn-primary' : 'btn-action', ctx.t('udbSetCompareA'));
    btnA.type = 'button';
    btnA.addEventListener('click', function () { ctx.onSetCompare('A', unit.unitId); });
    var btnB = el('button', ctx.compareB === unit.unitId ? 'btn-primary' : 'btn-action', ctx.t('udbSetCompareB'));
    btnB.type = 'button';
    btnB.addEventListener('click', function () { ctx.onSetCompare('B', unit.unitId); });
    headActions.appendChild(btnA);
    headActions.appendChild(btnB);

    if (ctx.hasPatchUnit(unit.unitId)) {
      var btnPatch = el('button', 'btn-action', ctx.t('udbJumpToPatch'));
      btnPatch.type = 'button';
      btnPatch.addEventListener('click', function () { ctx.onJumpToPatchUnit(unit.unitId); });
      headActions.appendChild(btnPatch);
    }
    head.appendChild(headActions);
    card.appendChild(head);

    // Specialties & Skills
    if ((Array.isArray(unit.specialties) && unit.specialties.length > 0) || (Array.isArray(unit.skills) && unit.skills.length > 0) || unit.experienceProfileId) {
      var traitBox = el('div', 'udb-subsec');
      traitBox.appendChild(el('div', 'udb-sec-title', ctx.t('udbSecTraits')));
      var chips = el('div', 'chip-group');
      var specs = Array.isArray(unit.specialties) ? unit.specialties : [];
      for (var sp = 0; sp < specs.length; sp++) chips.appendChild(el('span', 'badge', specs[sp]));
      var skills = Array.isArray(unit.skills) ? unit.skills : [];
      for (var sk = 0; sk < skills.length; sk++) chips.appendChild(el('span', 'badge badge-nato', skills[sk]));
      if (unit.experienceProfileId) chips.appendChild(el('span', 'badge', 'XP: ' + unit.experienceProfileId));
      traitBox.appendChild(chips);
      card.appendChild(traitBox);
    }

    // Attribute Grids (Protection, Mobility, Optics, Aviation)
    var attrs = unit.attributes || {};
    var groupDefs = [
      { key: 'protection', title: ctx.t('udbSecProtection'), always: true },
      { key: 'mobility', title: ctx.t('udbSecMobility'), always: true },
      { key: 'optics', title: ctx.t('udbSecOptics'), always: true },
      { key: 'aviation', title: ctx.t('udbSecAviation'), always: false }
    ];

    for (var g = 0; g < groupDefs.length; g++) {
      var gd = groupDefs[g];
      var list = ATTR_GROUPS[gd.key];
      if (!gd.always) {
        var anyNonNull = false;
        for (var chk = 0; chk < list.length; chk++) {
          if (attrs[list[chk].key] !== null && attrs[list[chk].key] !== undefined) {
            anyNonNull = true;
            break;
          }
        }
        if (!anyNonNull) continue;
      }
      var sec = el('div', 'udb-subsec');
      sec.appendChild(el('div', 'udb-sec-title', gd.title));
      var grid = el('div', 'udb-kv-grid');
      for (var k = 0; k < list.length; k++) {
        var item = list[k];
        var cell = el('div', 'udb-kv');
        cell.appendChild(el('span', 'udb-k', ctx.t(item.i18n)));
        cell.appendChild(el('span', 'udb-v', formatAttrValue(attrs, item, ctx.lang, ctx.i18n)));
        grid.appendChild(cell);
      }
      sec.appendChild(grid);
      card.appendChild(sec);
    }

    // Weapon Mounts + All 23 Ammunition Parameters + All 9 Missile Parameters
    var wSec = el('div', 'udb-subsec');
    var weapons = Array.isArray(unit.weapons) ? unit.weapons : [];
    wSec.appendChild(el('div', 'udb-sec-title', ctx.t('udbSecWeapons') + ' (' + weapons.length + ')'));

    if (weapons.length === 0) {
      wSec.appendChild(el('div', 'unit-row-meta', ctx.t('udbNoWeapons')));
    } else {
      for (var w = 0; w < weapons.length; w++) {
        var wpn = weapons[w];
        var wCard = el('div', 'udb-wpn-card');
        var wHead = el('div', 'udb-wpn-head');
        wHead.appendChild(el('span', 'delta-key', '#' + wpn.mountIndex + ' · ' + wpn.weaponId));
        var wBadges = el('div', 'chip-group');
        wBadges.appendChild(el('span', 'badge', '×' + wpn.weaponCount));
        if (wpn.caliber) wBadges.appendChild(el('span', 'badge', wpn.caliber));
        if (wpn.type) wBadges.appendChild(el('span', 'badge', wpn.type));
        if (wpn.penetration !== null && wpn.penetration !== undefined) {
          wBadges.appendChild(el('span', 'badge badge-buff', ctx.t('wpnPenetration') + ' ' + wpn.penetration));
        }
        wHead.appendChild(wBadges);
        wCard.appendChild(wHead);

        var wMeta = el('div', 'udb-kv-grid compact');
        var wFields = [
          [ctx.t('wpnSalvoCount'), formatNullableNum(wpn.salvoCount)],
          [ctx.t('wpnRoundsPerSalvo'), formatNullableNum(wpn.roundsPerSalvo)],
          [ctx.t('wpnTotalRounds'), formatNullableNum(wpn.totalRounds)],
          [ctx.t('wpnDamageFamily'), wpn.damageFamily || '—'],
          [ctx.t('wpnDamageFamilyIdx'), formatNullableNum(wpn.damageFamilyIndex)],
          [ctx.t('wpnDecayTable'), wpn.decayTableId || '—'],
          [ctx.t('wpnTraits'), Array.isArray(wpn.traits) ? (wpn.traits.length > 0 ? wpn.traits.join(', ') : '[]') : '—']
        ];
        for (var wf = 0; wf < wFields.length; wf++) {
          var wc = el('div', 'udb-kv');
          wc.appendChild(el('span', 'udb-k', wFields[wf][0]));
          wc.appendChild(el('span', 'udb-v', wFields[wf][1]));
          wMeta.appendChild(wc);
        }
        wCard.appendChild(wMeta);

        // 23 Ammunition Parameters (all 23 keys explicitly displayed)
        var ammoObj = model.ammoById.get(wpn.ammunitionId);
        if (ammoObj && ammoObj.parameters) {
          var ammoDetails = document.createElement('details');
          ammoDetails.className = 'udb-param-details';
          if (w === 0) ammoDetails.open = true;
          var ammoSum = document.createElement('summary');
          ammoSum.textContent = ctx.t('udbAmmoToggle') + ' · ' + wpn.ammunitionId;
          ammoDetails.appendChild(ammoSum);

          var ammoGrid = el('div', 'udb-kv-grid compact');
          for (var ak = 0; ak < AMMO_PARAM_KEYS.length; ak++) {
            var pKey = AMMO_PARAM_KEYS[ak];
            var ac = el('div', 'udb-kv');
            ac.appendChild(el('span', 'udb-k', pKey));
            ac.appendChild(el('span', 'udb-v', formatNullableNum(ammoObj.parameters[pKey])));
            ammoGrid.appendChild(ac);
          }
          ammoDetails.appendChild(ammoGrid);
          wCard.appendChild(ammoDetails);
        }

        // 9 Missile Parameters (if missileId !== null)
        if (wpn.missileId) {
          var msObj = model.missileById.get(wpn.missileId);
          if (msObj) {
            var msDetails = document.createElement('details');
            msDetails.className = 'udb-param-details';
            msDetails.open = true;
            var msSum = document.createElement('summary');
            msSum.textContent = ctx.t('udbMissileToggle') + ' · ' + wpn.missileId;
            msDetails.appendChild(msSum);

            var msGrid = el('div', 'udb-kv-grid compact');
            for (var mk = 0; mk < MISSILE_PARAM_KEYS.length; mk++) {
              var mKey = MISSILE_PARAM_KEYS[mk];
              var mc = el('div', 'udb-kv');
              mc.appendChild(el('span', 'udb-k', mKey));
              mc.appendChild(el('span', 'udb-v', formatNullableNum(msObj[mKey])));
              msGrid.appendChild(mc);
            }
            msDetails.appendChild(msGrid);
            wCard.appendChild(msDetails);
          }
        }
        wSec.appendChild(wCard);
      }
    }
    card.appendChild(wSec);

    // Available Divisions Reverse Lookup
    var divSec = el('div', 'udb-subsec');
    var refs = model.unitDivisionsMap.get(unit.unitId) || [];
    divSec.appendChild(el('div', 'udb-sec-title', ctx.t('udbSecDivisions') + ' (' + refs.length + ')'));

    if (refs.length === 0) {
      divSec.appendChild(el('div', 'unit-row-meta', ctx.t('udbNoDivisions')));
    } else {
      var refList = el('div', 'delta-list');
      for (var r = 0; r < refs.length; r++) {
        (function (ref) {
          var divObj = model.divisionById.get(ref.divisionId);
          var row = el('div', 'delta-row');
          var left = el('span', 'delta-key', divObj ? ctx.locText(divObj.names, ref.divisionId) : ref.divisionId);
          var infoText = ref.isTransport
            ? (ctx.t('udbAsTransportPrefix') + ' (' + ref.slot + ' ×' + ref.carrierCount + ')')
            : (ctx.t('slot.' + ref.slot) + (ref.pool ? (' · max ' + (ref.pool.maxCards === null ? '∞' : ref.pool.maxCards) + ' · base ' + ref.pool.baseQuantity) : ''));
          var mid = el('span', 'delta-vals', infoText);
          var jumpBtn = el('button', 'btn-mini', ctx.t('udbJumpToDeck'));
          jumpBtn.type = 'button';
          jumpBtn.addEventListener('click', function () {
            ctx.onJumpToDeckDivision(ref.divisionId, ref.slot);
          });
          row.appendChild(left);
          row.appendChild(mid);
          row.appendChild(jumpBtn);
          refList.appendChild(row);
        })(refs[r]);
      }
      divSec.appendChild(refList);
    }
    card.appendChild(divSec);

    container.appendChild(card);
  }

  // --- Head-to-Head Dual Unit Compare Renderer ---

  function renderCompareView(container, model, unitA, unitB, ctx) {
    var wrap = el('section', 'udb-compare-wrap');

    var bar = el('div', 'udb-compare-bar');
    var selA = document.createElement('select');
    selA.className = 'pair-select';
    selA.id = 'compareSelectA';
    selA.setAttribute('aria-label', ctx.t('udbCompareSlotA'));

    var selB = document.createElement('select');
    selB.className = 'pair-select';
    selB.id = 'compareSelectB';
    selB.setAttribute('aria-label', ctx.t('udbCompareSlotB'));

    var optA0 = el('option', '', ctx.t('udbCompareSlotA') + '…');
    optA0.value = '';
    selA.appendChild(optA0);
    var optB0 = el('option', '', ctx.t('udbCompareSlotB') + '…');
    optB0.value = '';
    selB.appendChild(optB0);

    // Populate with currently filtered units (capped for fast dropdown creation) + active A/B
    var poolList = ctx.filteredUnits.slice(0, 120);
    if (unitA && poolList.indexOf(unitA) < 0) poolList.unshift(unitA);
    if (unitB && poolList.indexOf(unitB) < 0) poolList.unshift(unitB);

    for (var i = 0; i < poolList.length; i++) {
      var u = poolList[i];
      var lbl = ctx.locText(u.names, u.unitId) + ' (' + (u.country || '—') + ')';
      var oa = el('option', '', lbl);
      oa.value = u.unitId;
      selA.appendChild(oa);
      var ob = el('option', '', lbl);
      ob.value = u.unitId;
      selB.appendChild(ob);
    }
    selA.value = unitA ? unitA.unitId : '';
    selB.value = unitB ? unitB.unitId : '';

    selA.addEventListener('change', function () { ctx.onSetCompare('A', selA.value || null); });
    selB.addEventListener('change', function () { ctx.onSetCompare('B', selB.value || null); });

    var swapBtn = el('button', 'btn-action', ctx.t('udbSwapCompare'));
    swapBtn.type = 'button';
    swapBtn.id = 'compareSwapBtn';
    swapBtn.addEventListener('click', ctx.onSwapCompare);

    var clearBtn = el('button', 'btn-action', ctx.t('udbClearCompare'));
    clearBtn.type = 'button';
    clearBtn.addEventListener('click', ctx.onClearCompare);

    bar.appendChild(selA);
    bar.appendChild(selB);
    bar.appendChild(swapBtn);
    bar.appendChild(clearBtn);
    wrap.appendChild(bar);

    if (!unitA || !unitB) {
      wrap.appendChild(el('div', 'state-card', ctx.t('udbCompareHint')));
      container.appendChild(wrap);
      return;
    }

    var table = document.createElement('table');
    table.className = 'udb-cmp-table';
    table.id = 'unitCompareTable';
    var thead = document.createElement('thead');
    var hr = document.createElement('tr');
    hr.appendChild(el('th', '', ctx.t('udbCompareMetric')));
    hr.appendChild(el('th', '', ctx.locText(unitA.names, unitA.unitId) + ' [' + (unitA.country || '—') + ']'));
    hr.appendChild(el('th', '', ctx.locText(unitB.names, unitB.unitId) + ' [' + (unitB.country || '—') + ']'));
    thead.appendChild(hr);
    table.appendChild(thead);

    var tbody = document.createElement('tbody');
    var aAttr = unitA.attributes || {};
    var bAttr = unitB.attributes || {};

    var sections = [
      { title: ctx.t('udbSecProtection'), specs: ATTR_GROUPS.protection },
      { title: ctx.t('udbSecMobility'), specs: ATTR_GROUPS.mobility },
      { title: ctx.t('udbSecOptics'), specs: ATTR_GROUPS.optics },
      { title: ctx.t('udbSecAviation'), specs: ATTR_GROUPS.aviation }
    ];

    for (var s = 0; s < sections.length; s++) {
      var sec = sections[s];
      var secTr = document.createElement('tr');
      secTr.className = 'udb-cmp-sec-row';
      var secTd = el('td', '', sec.title);
      secTd.colSpan = 3;
      secTr.appendChild(secTd);
      tbody.appendChild(secTr);

      for (var k = 0; k < sec.specs.length; k++) {
        var sp = sec.specs[k];
        var rawA = aAttr[sp.key];
        var rawB = bAttr[sp.key];
        if (sec.specs === ATTR_GROUPS.aviation && (rawA === null || rawA === undefined) && (rawB === null || rawB === undefined)) {
          continue;
        }
        var tr = document.createElement('tr');
        tr.appendChild(el('td', 'udb-cmp-k', ctx.t(sp.i18n)));

        var textA = formatAttrValue(aAttr, sp, ctx.lang, ctx.i18n);
        var textB = formatAttrValue(bAttr, sp, ctx.lang, ctx.i18n);
        var clsA = 'udb-cmp-v';
        var clsB = 'udb-cmp-v';

        if (sp.kind === 'num' && typeof rawA === 'number' && typeof rawB === 'number' && rawA !== rawB) {
          var lowerIsBetter = sp.key === 'price' || sp.key === 'deployTime' || sp.key === 'packTime' || sp.key === 'agilityGRU';
          var aBetter = lowerIsBetter ? (rawA < rawB) : (rawA > rawB);
          clsA += aBetter ? ' cmp-better' : ' cmp-worse';
          clsB += aBetter ? ' cmp-worse' : ' cmp-better';
        } else if (sp.kind === 'armor' && rawA && rawB && typeof rawA.index === 'number' && typeof rawB.index === 'number' && rawA.index !== rawB.index) {
          clsA += rawA.index > rawB.index ? ' cmp-better' : ' cmp-worse';
          clsB += rawB.index > rawA.index ? ' cmp-better' : ' cmp-worse';
        }

        tr.appendChild(el('td', clsA, textA));
        tr.appendChild(el('td', clsB, textB));
        tbody.appendChild(tr);
      }
    }
    table.appendChild(tbody);
    wrap.appendChild(table);

    // Side-by-side Weapons Compare
    var wGrid = el('div', 'udb-cmp-weapons-grid');
    var pair = [unitA, unitB];
    for (var p = 0; p < 2; p++) {
      var uObj = pair[p];
      var col = el('div', 'panel-card');
      var ch = el('div', 'panel-card-head');
      ch.appendChild(el('span', 'panel-card-title', ctx.locText(uObj.names, uObj.unitId)));
      ch.appendChild(el('span', 'badge', String((uObj.weapons || []).length) + ' ' + ctx.t('udbStatsWeapons')));
      col.appendChild(ch);

      var wList = Array.isArray(uObj.weapons) ? uObj.weapons : [];
      if (wList.length === 0) {
        col.appendChild(el('div', 'unit-row-meta', ctx.t('udbNoWeapons')));
      } else {
        for (var wi = 0; wi < wList.length; wi++) {
          var w = wList[wi];
          var ammo = model.ammoById.get(w.ammunitionId);
          var ap = ammo && ammo.parameters ? ammo.parameters : {};
          var row = el('div', 'delta-row');
          row.appendChild(el('span', 'delta-key', '×' + w.weaponCount + ' ' + w.weaponId + (w.caliber ? (' (' + w.caliber + ')') : '')));
          var summary = 'PEN ' + formatNullableNum(w.penetration)
            + ' · DMG ' + formatNullableNum(ap.PhysicalDamages)
            + ' · SUP ' + formatNullableNum(ap.SuppressDamages)
            + ' · RNG ' + formatNullableNum(ap.MaximumRangeGRU)
            + ' · ACC ' + formatNullableNum(ap.Idling) + '/' + formatNullableNum(ap.Moving)
            + ' · SALVO ' + formatNullableNum(w.salvoCount);
          row.appendChild(el('span', 'delta-vals', summary));
          col.appendChild(row);
        }
      }
      wGrid.appendChild(col);
    }
    wrap.appendChild(wGrid);
    container.appendChild(wrap);
  }

  // --- Module 01 Entry: Compendium & Compare ---

  function renderCompendiumModule(container, udbState, ctx) {
    var model = udbState.model;

    // Header Bar (always includes #unitDbProbeBtn for contract verify/reload & W1-04B compat)
    var topCard = el('section', 'slot-card udb-header-card');
    var topRow = el('div', 'udb-header-row');
    var titleBox = el('div', '');
    titleBox.appendChild(el('h2', 'panel-card-title', ctx.t('unitDbTitle')));
    var statusSummary = model
      ? (ctx.t('unitDbProbeReady') + model.datasetVersion + ' · ' + model.stats.divisionCount + ' ' + ctx.t('udbStatsDivs') + ' / ' + model.stats.unitCount + ' ' + ctx.t('udbStatsUnits') + ' (' + model.stats.fobCount + ' ' + ctx.t('udbStatsFob') + ', ' + model.stats.transportOnlyCount + ' ' + ctx.t('udbStatsTransports') + ')')
      : (udbState.probeText || ctx.t('unitDbDesc'));
    titleBox.appendChild(el('div', 'unit-row-meta', statusSummary));
    topRow.appendChild(titleBox);

    var headControls = el('div', 'chip-group');
    if (model) {
      var subComp = el('button', udbState.subView === 'compendium' ? 'fchip on' : 'fchip', ctx.t('udbSubCompendium'));
      subComp.type = 'button';
      subComp.dataset.udbSub = 'compendium';
      subComp.addEventListener('click', function () { ctx.onSwitchSubView('compendium'); });

      var cmpCount = (udbState.compareA ? 1 : 0) + (udbState.compareB ? 1 : 0);
      var subCmp = el('button', udbState.subView === 'compare' ? 'fchip on' : 'fchip', ctx.t('udbSubCompare') + ' (' + cmpCount + '/2)');
      subCmp.type = 'button';
      subCmp.dataset.udbSub = 'compare';
      subCmp.addEventListener('click', function () { ctx.onSwitchSubView('compare'); });

      headControls.appendChild(subComp);
      headControls.appendChild(subCmp);
    }

    var probeBtn = el('button', 'btn-action', ctx.t('unitDbProbeBtn'));
    probeBtn.type = 'button';
    probeBtn.id = 'unitDbProbeBtn';
    probeBtn.addEventListener('click', ctx.onReloadBundle);
    headControls.appendChild(probeBtn);
    topRow.appendChild(headControls);
    topCard.appendChild(topRow);
    container.appendChild(topCard);

    if (udbState.loading) {
      var sk = el('div', 'panel-card');
      sk.appendChild(el('div', 'unit-row-meta', ctx.t('loadingUnitDb')));
      container.appendChild(sk);
      return;
    }

    if (!model) {
      var emptyCard = el('div', udbState.error ? 'state-card error' : 'state-card');
      emptyCard.appendChild(el('div', '', udbState.probeText || ctx.t('unitDbProbeEmpty')));
      if (udbState.error) {
        emptyCard.appendChild(el('div', 'state-code', '[' + udbState.error.code + '] ' + (udbState.error.detailSanitized || '')));
      }
      container.appendChild(emptyCard);
      return;
    }

    // Filter Bar (Bilingual search, Coalition, Role, Country, Slot, 16 DLC)
    var filterCard = el('section', 'panel-card udb-filter-card');
    var row1 = el('div', 'filter-row');
    var searchWrap = el('div', 'search-wrap');
    var sInput = el('input', 'search-input');
    sInput.id = 'udbSearchInput';
    sInput.type = 'search';
    sInput.autocomplete = 'off';
    sInput.spellcheck = false;
    sInput.placeholder = ctx.t('udbSearchPlaceholder');
    sInput.value = udbState.filters.query;
    searchWrap.appendChild(sInput);
    row1.appendChild(searchWrap);

    var coalWrap = el('div', 'chip-group');
    var coals = [
      ['ALL', ctx.t('coalAll')],
      ['NATO', 'NATO'],
      ['PACT', 'PACT'],
      ['UNKNOWN', ctx.t('coalUnknown')]
    ];
    for (var c = 0; c < coals.length; c++) {
      (function (code, label) {
        var b = el('button', udbState.filters.coalition === code ? 'fchip on' : 'fchip', label);
        b.type = 'button';
        b.dataset.coal = code;
        b.addEventListener('click', function () { ctx.onUpdateFilter('coalition', code); });
        coalWrap.appendChild(b);
      })(coals[c][0], coals[c][1]);
    }
    row1.appendChild(coalWrap);

    var roleWrap = el('div', 'chip-group');
    var roles = [
      ['ALL', ctx.t('udbRoleAll')],
      ['COMBAT', ctx.t('udbRoleCombat')],
      ['TRANSPORT', ctx.t('udbRoleTransport')],
      ['FOB', ctx.t('udbRoleFob')]
    ];
    for (var rl = 0; rl < roles.length; rl++) {
      (function (code, label) {
        var b = el('button', udbState.filters.role === code ? 'fchip on' : 'fchip', label);
        b.type = 'button';
        b.dataset.udbRole = code;
        b.addEventListener('click', function () { ctx.onUpdateFilter('role', code); });
        roleWrap.appendChild(b);
      })(roles[rl][0], roles[rl][1]);
    }
    row1.appendChild(roleWrap);
    filterCard.appendChild(row1);

    var row2 = el('div', 'filter-row udb-select-row');

    var selCountry = document.createElement('select');
    selCountry.className = 'pair-select';
    selCountry.id = 'udbCountrySelect';
    selCountry.appendChild(el('option', '', ctx.t('udbAllCountries'))).value = 'ALL';
    for (var ci = 0; ci < model.countries.length; ci++) {
      var co = el('option', '', model.countries[ci]);
      co.value = model.countries[ci];
      selCountry.appendChild(co);
    }
    selCountry.value = udbState.filters.country;
    selCountry.addEventListener('change', function () { ctx.onUpdateFilter('country', selCountry.value); });

    var selSlot = document.createElement('select');
    selSlot.className = 'pair-select';
    selSlot.id = 'udbSlotSelect';
    selSlot.appendChild(el('option', '', ctx.t('udbAllSlots'))).value = 'ALL';
    for (var si = 0; si < model.slots.length; si++) {
      var sl = model.slots[si];
      var so = el('option', '', ctx.t('slot.' + sl));
      so.value = sl;
      selSlot.appendChild(so);
    }
    selSlot.value = udbState.filters.slot;
    selSlot.addEventListener('change', function () { ctx.onUpdateFilter('slot', selSlot.value); });

    var selDlc = document.createElement('select');
    selDlc.className = 'pair-select';
    selDlc.id = 'udbDlcSelect';
    selDlc.appendChild(el('option', '', ctx.t('udbAllDlcs'))).value = 'ALL';
    for (var di = 0; di < model.dlcs.length; di++) {
      var dl = model.dlcs[di];
      var dlcOpt = el('option', '', ctx.locText(dl.names, dl.dlcId));
      dlcOpt.value = dl.dlcId;
      selDlc.appendChild(dlcOpt);
    }
    selDlc.value = udbState.filters.dlc;
    selDlc.addEventListener('change', function () { ctx.onUpdateFilter('dlc', selDlc.value); });

    var clearBtn = el('button', 'btn-action', ctx.t('udbClearFilters'));
    clearBtn.type = 'button';
    clearBtn.id = 'udbClearFiltersBtn';
    clearBtn.addEventListener('click', ctx.onClearFilters);

    row2.appendChild(selCountry);
    row2.appendChild(selSlot);
    row2.appendChild(selDlc);
    row2.appendChild(clearBtn);
    filterCard.appendChild(row2);
    container.appendChild(filterCard);

    var filtered = filterPublicUnits(model, udbState.filters);
    udbState.filteredUnits = filtered;

    if (udbState.subView === 'compare') {
      var uA = udbState.compareA ? model.unitById.get(udbState.compareA) : null;
      var uB = udbState.compareB ? model.unitById.get(udbState.compareB) : null;
      renderCompareView(container, model, uA, uB, Object.assign({}, ctx, { filteredUnits: filtered }));
      return;
    }

    // Two-column Compendium Layout (Recycled Virtual List + Full Detail Inspector)
    var metaBar = el('div', 'vlist-meta');
    var metaCount = el('span', '', ctx.t('unitsShowing') + ': ' + filtered.length + ' / ' + ctx.t('unitsTotal') + ': ' + model.units.length);
    metaBar.appendChild(metaCount);
    metaBar.appendChild(el('span', '', model.datasetVersion + ' · SHA-256'));
    container.appendChild(metaBar);

    var split = el('div', 'udb-split');
    var listPane = el('div', 'udb-list-pane');
    var viewport = el('div', 'vlist-viewport udb-viewport');
    viewport.id = 'udbUnitsViewport';
    var spacer = el('div', 'vlist-spacer');
    var itemsWrap = el('div', 'vlist-items');
    spacer.appendChild(itemsWrap);
    viewport.appendChild(spacer);
    listPane.appendChild(viewport);

    var detailPane = el('div', 'udb-detail-pane');
    detailPane.id = 'udbDetailPane';
    split.appendChild(listPane);
    split.appendChild(detailPane);
    container.appendChild(split);

    var listController = mountRecycledUnitList(viewport, spacer, itemsWrap, filtered, {
      getSelectedId: function () { return udbState.selectedUnitId; },
      getCompareA: function () { return udbState.compareA; },
      getCompareB: function () { return udbState.compareB; },
      getLang: function () { return ctx.lang; },
      locText: ctx.locText,
      t: ctx.t
    });

    udbState.listController = listController;
    udbState.viewportEl = viewport;

    function syncDetail() {
      var activeUnit = udbState.selectedUnitId ? model.unitById.get(udbState.selectedUnitId) : (filtered[0] || null);
      if (activeUnit && !udbState.selectedUnitId) {
        udbState.selectedUnitId = activeUnit.unitId;
        listController.refresh();
      }
      renderUnitDetailPanel(detailPane, model, activeUnit, Object.assign({}, ctx, {
        compareA: udbState.compareA,
        compareB: udbState.compareB
      }));
    }

    viewport.addEventListener('click', function (ev) {
      var targetBtn = ev.target && ev.target.closest ? ev.target.closest('button[data-action]') : null;
      if (!targetBtn) return;
      var action = targetBtn.dataset.action;
      var uid = targetBtn.dataset.unitId;
      if (!uid) return;
      if (action === 'select-unit') {
        udbState.selectedUnitId = uid;
        listController.refresh();
        syncDetail();
      } else if (action === 'set-cmp-a') {
        ctx.onSetCompare('A', uid);
      } else if (action === 'set-cmp-b') {
        ctx.onSetCompare('B', uid);
      }
    });

    var debounceTimer = null;
    sInput.addEventListener('input', function () {
      var val = sInput.value;
      if (debounceTimer) clearTimeout(debounceTimer);
      debounceTimer = setTimeout(function () {
        debounceTimer = null;
        udbState.filters.query = val;
        var nextFiltered = filterPublicUnits(model, udbState.filters);
        udbState.filteredUnits = nextFiltered;
        metaCount.textContent = ctx.t('unitsShowing') + ': ' + nextFiltered.length + ' / ' + ctx.t('unitsTotal') + ': ' + model.units.length;
        listController.updateItems(nextFiltered, true);
      }, 130);
    });

    syncDetail();
  }

  // --- Module 02 Entry: 79-Division Data-Driven Deck Builder & DeckCodec ---

  function renderDeckModule(container, udbState, deckState, ctx) {
    var model = udbState.model;
    var activeDiv = null;
    var slots = [];
    var metrics = null;

    if (model && !udbState.loading) {
      // Ensure valid selected divisionId (strictly within 79 divisions)
      if (!deckState.divisionId || !model.divisionById.has(deckState.divisionId)) {
        deckState.divisionId = model.divisions[0] ? model.divisions[0].divisionId : null;
        deckState.cards = [];
        deckState.activeSlot = null;
      }
      activeDiv = deckState.divisionId ? model.divisionById.get(deckState.divisionId) : null;
      if (activeDiv) {
        slots = Array.isArray(activeDiv.slots) ? activeDiv.slots : [];
        if (!deckState.activeSlot || !findSlotRule(activeDiv, deckState.activeSlot)) {
          deckState.activeSlot = slots[0] ? slots[0].slot : null;
        }
        metrics = computeDeckMetrics(model, activeDiv.divisionId, deckState.cards);
      }
    }

    var logisticCount = metrics ? metrics.logisticCards : 0;
    var hasLogisticSlot = Boolean(activeDiv && findSlotRule(activeDiv, 'Logistic'));
    var blockedNoLogistic = Boolean(model && !udbState.loading && activeDiv && logisticCount < 1);
    var blockedInvalidMaxAP = Boolean(metrics && !metrics.hasValidMaxAP);

    // Top Deck Code Bar (preserves #deckCodeInput, #deckValidateBtn, #deckFeedback for W1-04B compat)
    var codeCard = el('section', 'slot-card');
    codeCard.appendChild(el('h2', 'panel-card-title', ctx.t('deckTitle')));
    codeCard.appendChild(el('div', 'unit-row-meta', ctx.t('deckDesc')));

    var inputRow = el('div', 'deck-input-row');
    var codeInput = el('input', 'deck-input');
    codeInput.type = 'text';
    codeInput.id = 'deckCodeInput';
    codeInput.placeholder = ctx.t('deckPlaceholder');
    codeInput.value = deckState.codeInputValue;
    codeInput.autocomplete = 'off';
    codeInput.spellcheck = false;

    var decodeBtn = el('button', 'btn-primary', ctx.t('deckValidateBtn'));
    decodeBtn.type = 'button';
    decodeBtn.id = 'deckValidateBtn';

    var exportBtn = el('button', 'btn-action', ctx.t('deckExportBtn'));
    exportBtn.type = 'button';
    exportBtn.id = 'deckExportBtn';
    exportBtn.disabled = !model || udbState.loading || !activeDiv || blockedNoLogistic || blockedInvalidMaxAP;
    exportBtn.setAttribute('aria-disabled', exportBtn.disabled ? 'true' : 'false');
    if (blockedNoLogistic) {
      exportBtn.title = ctx.t('deckWarnNoLogistic');
    }

    var copyBtn = el('button', 'btn-action', ctx.t('deckCopyBtn'));
    copyBtn.type = 'button';
    copyBtn.id = 'deckCopyBtn';

    var clearDeckBtn = el('button', 'btn-action', ctx.t('deckClearBtn'));
    clearDeckBtn.type = 'button';
    clearDeckBtn.id = 'deckClearBtn';
    clearDeckBtn.disabled = !model;

    var feedback = el('div', 'deck-feedback', deckState.feedback || '—');
    feedback.id = 'deckFeedback';

    decodeBtn.addEventListener('click', function () {
      deckState.codeInputValue = codeInput.value;
      ctx.onDecodeDeckCode(codeInput.value);
    });
    exportBtn.addEventListener('click', function () {
      if (!model || !activeDiv) return;
      if (metrics && !metrics.hasValidMaxAP) {
        deckState.feedback = ctx.t('err.policy_fail_closed');
        feedback.textContent = deckState.feedback;
        return;
      }
      if (countLogisticCards(deckState.cards) < 1) {
        deckState.feedback = ctx.t('deckErrNoLogisticExport');
        feedback.textContent = deckState.feedback;
        if (typeof ctx.onExportBlockedNoLogistic === 'function') {
          ctx.onExportBlockedNoLogistic();
        }
        return;
      }
      ctx.onExportDeckCode();
    });
    copyBtn.addEventListener('click', function () {
      deckState.codeInputValue = codeInput.value;
      ctx.onCopyDeckCode(codeInput.value, codeInput);
    });
    clearDeckBtn.addEventListener('click', function () {
      ctx.onClearDeck();
    });

    inputRow.appendChild(codeInput);
    inputRow.appendChild(decodeBtn);
    inputRow.appendChild(exportBtn);
    inputRow.appendChild(copyBtn);
    inputRow.appendChild(clearDeckBtn);
    codeCard.appendChild(inputRow);

    // Plan B: Hard UI foolproof warning when Logistic slot has 0 cards (WARNO requires >= 1 Logistic card)
    if (blockedNoLogistic) {
      var logGuard = el('div', 'deck-logistic-guard');
      logGuard.id = 'deckLogisticGuard';
      logGuard.setAttribute('role', 'alert');
      logGuard.setAttribute('data-guard', 'no-logistic');

      var guardMain = el('div', 'deck-guard-main');
      guardMain.appendChild(el('span', 'deck-guard-badge', ctx.t('deckWarnNoLogisticBadge')));
      guardMain.appendChild(el('span', 'deck-guard-text', ctx.t('deckWarnNoLogistic')));
      logGuard.appendChild(guardMain);

      if (hasLogisticSlot && deckState.activeSlot !== 'Logistic') {
        var gotoLogBtn = el('button', 'btn-mini deck-guard-goto', ctx.t('deckWarnGotoLogistic'));
        gotoLogBtn.type = 'button';
        gotoLogBtn.id = 'deckGotoLogisticBtn';
        gotoLogBtn.addEventListener('click', function () {
          ctx.onSelectDeckSlot('Logistic');
        });
        logGuard.appendChild(gotoLogBtn);
      }
      codeCard.appendChild(logGuard);
    }

    codeCard.appendChild(feedback);
    container.appendChild(codeCard);

    if (udbState.loading) {
      var loadBox = el('div', 'panel-card');
      loadBox.appendChild(el('div', 'unit-row-meta', ctx.t('loadingUnitDb')));
      container.appendChild(loadBox);
      return;
    }

    if (!model) {
      var needCard = el('div', 'state-card');
      needCard.appendChild(el('div', '', ctx.t('deckNeedUnitDb')));
      var loadBtn = el('button', 'btn-action', ctx.t('unitDbProbeBtn'));
      loadBtn.type = 'button';
      loadBtn.addEventListener('click', ctx.onReloadBundle);
      needCard.appendChild(loadBtn);
      container.appendChild(needCard);
      return;
    }

    if (!activeDiv || !metrics) return;

    // Division Picker + AP Budget Header
    var divCard = el('section', 'panel-card deck-div-card');
    var divRow = el('div', 'filter-row');

    var divFilter = el('input', 'search-input deck-div-search');
    divFilter.type = 'search';
    divFilter.id = 'deckDivFilter';
    divFilter.placeholder = ctx.t('deckDivSearchPlaceholder');
    divFilter.value = deckState.divisionQuery || '';

    var divSelect = document.createElement('select');
    divSelect.className = 'pair-select deck-div-select';
    divSelect.id = 'deckDivisionSelect';
    divSelect.setAttribute('aria-label', ctx.t('deckSelectDivLabel'));

    function populateDivOptions(queryText) {
      clearChildren(divSelect);
      var q = (queryText || '').trim().toLowerCase();
      for (var i = 0; i < model.divisions.length; i++) {
        var d = model.divisions[i];
        if (q && (model.divisionSearchText.get(d.divisionId) || '').indexOf(q) < 0) continue;
        var opt = el('option', '', '[' + d.coalition + '/' + (d.country || '—') + '] ' + ctx.locText(d.names, d.divisionId));
        opt.value = d.divisionId;
        divSelect.appendChild(opt);
      }
      divSelect.value = activeDiv.divisionId;
    }
    populateDivOptions(deckState.divisionQuery);

    divFilter.addEventListener('input', function () {
      deckState.divisionQuery = divFilter.value;
      populateDivOptions(divFilter.value);
    });
    divSelect.addEventListener('change', function () {
      if (divSelect.value && divSelect.value !== deckState.divisionId) {
        ctx.onSelectDivision(divSelect.value);
      }
    });

    divRow.appendChild(divFilter);
    divRow.appendChild(divSelect);
    divCard.appendChild(divRow);

    // Data-driven Budget KPI Row (strictly requires positive integer div.maxAP)
    var maxApDisplay = metrics.maxAP !== null ? String(metrics.maxAP) : '—';
    var kpiRow = el('div', 'deck-kpi-row');
    var apCard = el('div', 'kpi-card');
    var apVal = el('div', 'kpi-val', metrics.usedAP + ' / ' + maxApDisplay);
    apVal.id = 'deckApCounter';
    apCard.appendChild(apVal);
    apCard.appendChild(el('div', 'kpi-label', ctx.t('deckApLabel')));

    var cardsKpi = el('div', 'kpi-card');
    cardsKpi.appendChild(el('div', 'kpi-val', String(metrics.totalCards)));
    cardsKpi.appendChild(el('div', 'kpi-label', ctx.t('deckCardsLabel')));

    var ptsKpi = el('div', 'kpi-card');
    ptsKpi.appendChild(el('div', 'kpi-val', String(metrics.totalPoints)));
    ptsKpi.appendChild(el('div', 'kpi-label', ctx.t('deckPointsLabel')));

    var unitsKpi = el('div', 'kpi-card');
    unitsKpi.appendChild(el('div', 'kpi-val', String(metrics.totalUnits)));
    unitsKpi.appendChild(el('div', 'kpi-label', ctx.t('deckUnitsLabel')));

    kpiRow.appendChild(apCard);
    kpiRow.appendChild(cardsKpi);
    kpiRow.appendChild(ptsKpi);
    kpiRow.appendChild(unitsKpi);
    divCard.appendChild(kpiRow);

    // Slot Tabs
    var slotTabs = el('div', 'view-tabs');
    for (var s = 0; s < slots.length; s++) {
      (function (slotObj) {
        var used = metrics.slotCounts.get(slotObj.slot) || 0;
        var cap = Array.isArray(slotObj.costs) ? slotObj.costs.length : 0;
        var nextCost = used < cap ? slotObj.costs[used] : null;
        var tabClass = deckState.activeSlot === slotObj.slot ? 'vtab on' : 'vtab';
        if (slotObj.slot === 'Logistic' && used === 0) {
          tabClass += ' vtab-warn';
        }
        var btn = el('button', tabClass);
        btn.type = 'button';
        btn.dataset.deckSlot = slotObj.slot;
        btn.appendChild(el('span', '', ctx.t('slot.' + slotObj.slot)));
        var badgeTxt = used + '/' + cap + (nextCost !== null ? (' · ' + nextCost + 'AP') : '');
        btn.appendChild(el('span', 'vtab-cnt', badgeTxt));
        btn.addEventListener('click', function () { ctx.onSelectDeckSlot(slotObj.slot); });
        slotTabs.appendChild(btn);
      })(slots[s]);
    }
    divCard.appendChild(slotTabs);
    container.appendChild(divCard);

    // Two-Column Builder Workspace: Left = Active Slot Pool | Right = Selected Deck Cards
    var workspace = el('div', 'deck-workspace');

    // Left: Pool
    var poolPane = el('section', 'panel-card');
    var activeSlotRule = findSlotRule(activeDiv, deckState.activeSlot);
    var slotUsed = activeSlotRule ? (metrics.slotCounts.get(activeSlotRule.slot) || 0) : 0;
    var slotCap = activeSlotRule && Array.isArray(activeSlotRule.costs) ? activeSlotRule.costs.length : 0;
    var nextSlotAp = slotUsed < slotCap ? activeSlotRule.costs[slotUsed] : null;

    var poolHead = el('div', 'panel-card-head');
    poolHead.appendChild(el('h3', 'panel-card-title', ctx.t('deckPoolTitle') + ' · ' + ctx.t('slot.' + deckState.activeSlot)));
    poolHead.appendChild(el('span', 'badge', nextSlotAp !== null ? (ctx.t('deckNextApCost') + ': ' + nextSlotAp) : ctx.t('deckSlotFull')));
    poolPane.appendChild(poolHead);

    var poolList = el('div', 'deck-pool-list');
    var poolEntries = activeSlotRule && Array.isArray(activeSlotRule.pool) ? activeSlotRule.pool : [];
    for (var p = 0; p < poolEntries.length; p++) {
      (function (pe) {
        var unitObj = model.unitById.get(pe.unitId);
        var curUsedCards = metrics.unitCounts.get(activeSlotRule.slot + '::' + pe.unitId) || 0;
        var cardRow = el('div', 'deck-pool-item');
        cardRow.dataset.poolUnitId = pe.unitId;

        var topLine = el('div', 'udb-wpn-head');
        var nameBtn = el('button', 'deck-unit-link', unitObj ? ctx.locText(unitObj.names, pe.unitId) : pe.unitId);
        nameBtn.type = 'button';
        nameBtn.addEventListener('click', function () { ctx.onJumpToUnitDb(pe.unitId); });
        topLine.appendChild(nameBtn);

        var metaBadges = el('div', 'chip-group');
        metaBadges.appendChild(el('span', 'badge', pe.unitPrice + ' pts'));
        var maxLabel = pe.maxCards === null ? ctx.t('deckMaxCardsInf') : String(pe.maxCards);
        metaBadges.appendChild(el('span', 'badge', curUsedCards + '/' + maxLabel));
        if (unitObj && unitObj.isBuilding) metaBadges.appendChild(el('span', 'badge badge-buff', ctx.t('udbTagFob')));
        topLine.appendChild(metaBadges);
        cardRow.appendChild(topLine);

        var controls = el('div', 'deck-pool-controls');

        // Veterancy select strictly from quantityByVet > 0
        var vetSel = document.createElement('select');
        vetSel.className = 'pair-select deck-mini-sel';
        vetSel.setAttribute('aria-label', ctx.t('deckVetLabel'));
        var qList = Array.isArray(pe.quantityByVet) ? pe.quantityByVet : [];
        var firstValidVet = -1;
        for (var v = 0; v < qList.length; v++) {
          if (qList[v] > 0) {
            if (firstValidVet < 0) firstValidVet = v;
            var vo = el('option', '', ctx.t('deckVetLabel') + ' ' + v + ' (×' + qList[v] + ')');
            vo.value = String(v);
            vetSel.appendChild(vo);
          }
        }
        controls.appendChild(vetSel);

        // Transport select (NEVER silently defaults when withoutTransport === false && allowedTransports.length > 0)
        var allowedTr = Array.isArray(pe.allowedTransports) ? pe.allowedTransports : [];
        var trSel = document.createElement('select');
        trSel.className = 'pair-select deck-mini-sel';
        trSel.setAttribute('aria-label', ctx.t('deckTransportLabel'));

        if (pe.withoutTransport || allowedTr.length === 0) {
          var optNone = el('option', '', ctx.t('deckNoTransport'));
          optNone.value = '';
          trSel.appendChild(optNone);
        } else {
          // Mandatory explicit choice — empty sentinel value forbids silent default transport
          var optReq = el('option', '', ctx.t('deckChooseTransport'));
          optReq.value = '';
          trSel.appendChild(optReq);
        }
        for (var ti = 0; ti < allowedTr.length; ti++) {
          var trEntry = allowedTr[ti];
          var trUnit = model.unitById.get(trEntry.transportId);
          var trName = trUnit ? ctx.locText(trUnit.names, trEntry.transportId) : trEntry.transportId;
          var to = el('option', '', trName + ' (+' + trEntry.transportPrice + ')');
          to.value = trEntry.transportId;
          trSel.appendChild(to);
        }
        controls.appendChild(trSel);

        var addBtn = el('button', 'btn-primary deck-add-btn', ctx.t('deckAddCard'));
        addBtn.type = 'button';
        addBtn.dataset.action = 'deck-add-card';
        addBtn.dataset.unitId = pe.unitId;
        var atCardCap = (pe.maxCards !== null && curUsedCards >= pe.maxCards) || nextSlotAp === null || firstValidVet < 0;
        addBtn.disabled = atCardCap;

        addBtn.addEventListener('click', function () {
          var chosenVet = Number(vetSel.value);
          var chosenTr = trSel.value ? trSel.value : null;
          ctx.onAddCard(activeSlotRule.slot, pe.unitId, chosenVet, chosenTr);
        });
        controls.appendChild(addBtn);
        cardRow.appendChild(controls);

        if (!pe.withoutTransport && allowedTr.length > 0) {
          cardRow.appendChild(el('div', 'unit-row-meta', ctx.t('deckTransportRequiredHint')));
        }
        poolList.appendChild(cardRow);
      })(poolEntries[p]);
    }
    poolPane.appendChild(poolList);
    workspace.appendChild(poolPane);

    // Right: Selected Deck Cards
    var selPane = el('section', 'panel-card');
    var selHead = el('div', 'panel-card-head');
    selHead.appendChild(el('h3', 'panel-card-title', ctx.t('deckSelectedTitle')));
    selHead.appendChild(el('span', 'badge', metrics.totalCards + ' · ' + metrics.usedAP + '/' + maxApDisplay + ' AP'));
    selPane.appendChild(selHead);

    if (metrics.enrichedCards.length === 0) {
      selPane.appendChild(el('div', 'state-card', ctx.t('deckEmptyCards')));
    } else {
      var selList = el('div', 'delta-list');
      for (var cIdx = 0; cIdx < metrics.enrichedCards.length; cIdx++) {
        (function (ec) {
          var uObj = model.unitById.get(ec.unitId);
          var trObj = ec.transportId ? model.unitById.get(ec.transportId) : null;
          var row = el('div', 'delta-row deck-selected-row');

          var left = el('div', 'tldr-item-main');
          left.appendChild(el('div', 'delta-key', '[' + ctx.t('slot.' + ec.slot) + '] ' + (uObj ? ctx.locText(uObj.names, ec.unitId) : ec.unitId)));
          var subTxt = ctx.t('deckVetLabel') + ' ' + ec.vet + ' · ×' + ec.quantity
            + (trObj ? (' · + ' + ctx.locText(trObj.names, ec.transportId)) : (' · ' + ctx.t('deckNoTransport')))
            + ' · ' + ec.apCost + ' AP · ' + ec.cardPoints + ' pts';
          left.appendChild(el('div', 'unit-row-meta', subTxt));

          var rmBtn = el('button', 'btn-mini', ctx.t('deckRemoveCard'));
          rmBtn.type = 'button';
          rmBtn.dataset.action = 'deck-remove-card';
          rmBtn.addEventListener('click', function () { ctx.onRemoveCard(ec.index); });

          row.appendChild(left);
          row.appendChild(rmBtn);
          selList.appendChild(row);
        })(metrics.enrichedCards[cIdx]);
      }
      selPane.appendChild(selList);
    }
    workspace.appendChild(selPane);
    container.appendChild(workspace);
  }

  root.WARNerdUnitDb = Object.freeze({
    AMMO_PARAM_KEYS: AMMO_PARAM_KEYS,
    MISSILE_PARAM_KEYS: MISSILE_PARAM_KEYS,
    SLOT_ORDER: SLOT_ORDER,
    ATTR_GROUPS: ATTR_GROUPS,
    formatArmor: formatArmor,
    formatNullableNum: formatNullableNum,
    createModel: createModel,
    filterPublicUnits: filterPublicUnits,
    countLogisticCards: countLogisticCards,
    computeDeckMetrics: computeDeckMetrics,
    validateAddCard: validateAddCard,
    dtoToBuilderCards: dtoToBuilderCards,
    renderCompendiumModule: renderCompendiumModule,
    renderDeckModule: renderDeckModule
  });
})(typeof globalThis !== 'undefined' ? globalThis : this);
