#!/usr/bin/env node
'use strict';

// W1-06A screen subcommand self-test. All generated decks here are explicitly
// synthetic/self-test inputs; none are counted as published golden decks.
const fs = require('fs');
const path = require('path');
const util = require('util');
const { spawnSync } = require('child_process');
const stubFactory = require('./stub-deck-codec.cjs').createDeckCodec;

function parseArgs(argv) {
  const out = {};
  for (let i = 0; i < argv.length; i += 2) {
    if (!argv[i].startsWith('--') || i + 1 >= argv.length) throw new Error('BAD_ARGS');
    out[argv[i].slice(2)] = argv[i + 1];
  }
  return out;
}

function runSelftest(argv) {
  let args;
  try { args = parseArgs(argv); } catch (_) { process.stderr.write('SCREEN_SELFTEST arg error\n'); return 2; }
  for (const k of ['cli', 'bundle', 'fixture', 'out-dir', 'report']) if (!args[k]) return 2;
  const dir = path.resolve(args['out-dir']);
  fs.mkdirSync(dir, { recursive: true });
  const bundleDir = path.resolve(args.bundle);
  const manifest = JSON.parse(fs.readFileSync(path.join(bundleDir, 'manifest.json'), 'utf8'));
  const units = JSON.parse(fs.readFileSync(path.join(bundleDir, 'units.json'), 'utf8'));
  const codecMap = JSON.parse(fs.readFileSync(path.join(bundleDir, 'codec-map.json'), 'utf8'));
  const fixture = JSON.parse(fs.readFileSync(path.resolve(args.fixture), 'utf8'));
  const codec = stubFactory({ manifest, units, codecMap });
  const checks = [];
  const failures = [];
  function check(name, ok, detail) {
    checks.push({ name, pass: !!ok, detail: ok ? '' : (detail || 'failed') });
    if (!ok) failures.push(name + ': ' + (detail || 'failed'));
  }

  const divById = new Map(units.divisions.map(d => [d.divisionId, d]));
  const divCodeById = new Map(codecMap.divisions.map(d => [d.divisionId, d.code]));
  const unitCodeById = new Map(codecMap.units.map(u => [u.unitId, u.code]));
  const unitRuleById = new Map(units.units.map(u => [u.unitId, u]));
  const sample = fixture.cases.find(c => c.caseId === 'selftest-real35-from-program-cs');

  function chooseVet(rule) {
    for (let i = 0; i < rule.quantityByVet.length; i++) if (rule.quantityByVet[i] > 0) return i;
    return -1;
  }
  const globalUnitBits = Math.max(12, bits(Math.max(...codecMap.units.map(u => u.code))));
  function makeDto(division, cards) {
    let maxVet = 0;
    let maxUnit = 0;
    for (const c of cards) {
      maxVet = Math.max(maxVet, c.vet);
      maxUnit = Math.max(maxUnit, c.unitCode, c.transportCode);
    }
    return {
      codeVersion: 3, modded: false, divisionId: division.divisionId,
      divisionCode: divCodeById.get(division.divisionId), numberCards: cards.length,
      xpBits: Math.max(1, bits(maxVet)), unitBits: globalUnitBits, cards
    };
  }
  function bits(v) { let n = 0; while (v > 0) { n++; v = Math.floor(v / 2); } return n; }
  function cardFor(rule, vet, transportId) {
    return {
      vet, unitId: rule.unitId, unitCode: unitCodeById.get(rule.unitId),
      transportId, transportCode: transportId === null ? 0 : unitCodeById.get(transportId)
    };
  }
  function cardFrom(division, rule, mode) {
    const vet = chooseVet(rule);
    if (vet < 0) return null;
    if (mode === 'noTransport') {
      if (!(rule.withoutTransport || rule.allowedTransports.length === 0)) return null;
      return cardFor(rule, vet, null);
    }
    if (mode === 'airborne') {
      for (const t of rule.allowedTransports) {
        const ur = unitRuleById.get(t.transportId);
        if (ur && (ur.slot === 'Helis' || ur.specialties.indexOf('_airlift') >= 0)) return cardFor(rule, vet, t.transportId);
      }
      return null;
    }
    if (mode === 'fob') {
      const ur = unitRuleById.get(rule.unitId);
      if (!ur || !ur.isBuilding) return null;
    }
    if (mode === 'transport') {
      if (rule.allowedTransports.length > 0) return cardFor(rule, vet, rule.allowedTransports[0].transportId);
      return null;
    }
    if (rule.allowedTransports.length > 0) return cardFor(rule, vet, rule.allowedTransports[0].transportId);
    return cardFor(rule, vet, null);
  }
  function findDeck(mode, divisionPredicate) {
    for (const division of units.divisions) {
      if (divisionPredicate && !divisionPredicate(division)) continue;
      for (const slot of division.slots) {
        for (const rule of slot.pool) {
          const card = cardFrom(division, rule, mode);
          if (!card) continue;
          const dto = makeDto(division, [card]);
          try {
            const code = codec.encode(dto);
            if (!util.isDeepStrictEqual(codec.decode(code), dto)) continue;
            return { dto, code, division };
          } catch (_) { /* find the next valid public one-card deck */ }
        }
      }
    }
    return null;
  }
  const generatedRaw = [];
  if (sample) generatedRaw.push({ label: 'real35-sample', dto: sample.expected, code: sample.code, division: divById.get(sample.expected.divisionId) });
  const seenDiv = new Set(generatedRaw.map(x => x.division.divisionId));
  const wanted = [
    ['noTransport', findDeck('noTransport')],
    ['airborneTransport', findDeck('airborne')],
    ['fob', findDeck('fob')],
    ['nato', findDeck(null, d => d.coalition === 'NATO' && !seenDiv.has(d.divisionId))],
    ['pact', findDeck(null, d => d.coalition === 'PACT' && !seenDiv.has(d.divisionId))]
  ];
  for (const entry of wanted) if (entry[1]) generatedRaw.push(entry[1]);
  for (const division of units.divisions) {
    if (generatedRaw.length >= 9) break;
    if (generatedRaw.some(x => x.division.divisionId === division.divisionId)) continue;
    const found = findDeck(null, d => d.divisionId === division.divisionId);
    if (found) generatedRaw.push(found);
  }
  const uniqueDeck = new Map();
  for (const x of generatedRaw) {
    if (uniqueDeck.has(x.code)) continue;
    uniqueDeck.set(x.code, x);
  }
  const generated = Array.from(uniqueDeck.values());
  check('synthetic_public_decks_generated', generated.length >= 4, 'only ' + generated.length + ' generated');
  check('airborne_fixture_generated', generated.some(x => x.label === 'airborneTransport') || generated.some(x => x.dto.cards.some(c => c.transportId && (unitRuleById.get(c.transportId).slot === 'Helis' || unitRuleById.get(c.transportId).specialties.indexOf('_airlift') >= 0))), 'no airborne transport fixture');
  const deckCodes = generated.map(x => x.code);

  const sourceRef = 'https://example.invalid/w106a-screen-selftest';
  const records = [];
  for (const x of generated) records.push({ code: x.code });
  const first = generated[0].code;
  records.push({ code: first.slice(0, 12) + ' \n\t\r' + first.slice(12) }); // same cleaned code
  const stringNegatives = fixture.negativeCases.filter(n => typeof n.value === 'string');
  for (const neg of stringNegatives) records.push({ code: neg.value });
  const jsonInput = path.join(dir, 'screen-json-input.json');
  fs.writeFileSync(jsonInput, JSON.stringify({ records }, null, 2) + '\n', 'utf8');
  const jsonReport = path.join(dir, 'screen-json-report.json');
  const jsonOut = path.join(dir, 'screen-json-candidates.json');
  function invoke(argsList) {
    return spawnSync(path.resolve(args.cli), argsList, {
      encoding: 'utf8', maxBuffer: 32 * 1024 * 1024, timeout: 60000, windowsHide: true
    });
  }
  const jsonProc = invoke(['screen', '--bundle', bundleDir, '--input', jsonInput, '--source-ref', sourceRef, '--report', jsonReport, '--out', jsonOut]);
  check('json_screen_exit_zero', jsonProc.status === 0, 'exit=' + jsonProc.status + ' stderr=' + (jsonProc.stderr || '').trim().slice(0, 160));
  let report = null, candidates = null, stdoutJson = null;
  try { report = JSON.parse(fs.readFileSync(jsonReport, 'utf8')); } catch (_) { report = null; }
  try { candidates = JSON.parse(fs.readFileSync(jsonOut, 'utf8')); } catch (_) { candidates = null; }
  try { stdoutJson = JSON.parse(jsonProc.stdout); } catch (_) { stdoutJson = null; }
  check('json_screen_report_and_candidates_exist', !!report && !!candidates && !!stdoutJson && stdoutJson.ok === true, 'missing parsed outputs');
  if (report && candidates) {
    check('accepted_equals_unique_public_decks', report.accepted === deckCodes.length, 'accepted=' + report.accepted + ' expected=' + deckCodes.length);
    check('source_record_count', report.sourceRecords === records.length, 'sourceRecords=' + report.sourceRecords + ' expected=' + records.length);
    check('duplicate_cleaned_code_removed', report.dedupe.duplicateCode === 1 && report.dedupe.duplicateStructure === 1, 'dedupe=' + JSON.stringify(report.dedupe));
    check('all_string_negatives_rejected', report.rejected === stringNegatives.length, 'rejected=' + report.rejected + ' expected=' + stringNegatives.length);
    check('rejection_code_counts_sum', Object.values(report.rejections.byCode).reduce((a, b) => a + b, 0) === report.rejected, 'byCode sum mismatch');
    check('rejection_reason_counts_sum', Object.values(report.rejections.byReason).reduce((a, b) => a + b, 0) === report.rejected, 'byReason sum mismatch');
    check('unknown_transport_never_accepted', report.rejections.byReason.TRANSPORT_UNKNOWN >= 1, 'TRANSPORT_UNKNOWN missing');
    check('policy_incompatible_counts_present', report.rejections.byReason.TRANSPORT_NOT_ALLOWED >= 1 && report.rejections.byReason.TRANSPORT_REQUIRED >= 1 && report.rejections.byReason.VET_UNAVAILABLE >= 1 && report.rejections.byReason.MAX_CARDS_EXCEEDED >= 1 && report.rejections.byReason.SLOT_CAPACITY_EXCEEDED >= 1 && report.rejections.byReason.AP_LIMIT_EXCEEDED >= 1, 'one or more policy reasons missing');
    check('payload_too_large_and_base64_counts', report.rejections.byCode.PAYLOAD_TOO_LARGE >= 1 && report.rejections.byCode.DECK_CODEC_INVALID >= 1 && report.rejections.byCode.POLICY_FAIL_CLOSED >= 1, 'top-level rejection code coverage missing');
    const gateIds = report.gates.map(g => g.id);
    const expectedGates = ['deduplicatedDecks', 'distinctDivisions', 'distinctCountries', 'coalitionCoverage', 'transportDiversity', 'veteranDiversity', 'widthAndAP'];
    check('seven_diversity_gates_present', util.isDeepStrictEqual(gateIds, expectedGates), 'gate ids=' + gateIds.join(','));
    check('small_selftest_not_marked_complete', report.allGatesPass === false && report.gates[0].pass === false && report.gaps.length > 0, 'small selftest must not claim all gates pass');
    check('gap_report_names_fifty_shortfall', report.gaps.some(g => g.indexOf('deduplicatedDecks') >= 0 && g.indexOf('< 50') >= 0), 'missing 50 gap');
    check('metrics_all_fields_present', !!report.metrics.coalitions && !!report.metrics.transport && !!report.metrics.veteran && !!report.metrics.width && !!report.metrics.ap, 'metrics shape');
    check('all_transport_and_vet_metrics_exercised', report.metrics.transport.allNoTransport >= 1 && report.metrics.transport.mixedTransport >= 1 && report.metrics.transport.airborneTransport >= 1 && report.metrics.veteran.distinctVetCount >= 3 && report.metrics.width.unitBitsAtLeast13 >= 1, 'diversity inputs not exercised: ' + JSON.stringify({ transport: report.metrics.transport, vet: report.metrics.veteran, width: report.metrics.width }));
    check('fob_counter_exercised', report.metrics.transport.fobDecks >= 1, 'fob counter not exercised');
    check('candidates_envelope_matches_policy', candidates.schemaVersion === manifest.schemaVersion && candidates.audience === 'public' && candidates.policyVersion === manifest.policyVersion && candidates.publicPolicyJsonSha256 === manifest.publicPolicyJsonSha256 && candidates.publicPolicyZhSha256 === manifest.publicPolicyZhSha256 && candidates.publicPolicyEnSha256 === manifest.publicPolicyEnSha256 && candidates.datasetVersion === manifest.datasetVersion, 'candidate envelope mismatch');
    check('candidate_cases_count_and_provenance', Array.isArray(candidates.cases) && candidates.cases.length === report.provenance.goldenCases && candidates.cases.length === report.accepted, 'case count mismatch');
    let casesOk = true;
    for (const c of candidates.cases || []) {
      if (typeof c.caseId !== 'string' || c.caseId.indexOf('public-') !== 0 || !Array.isArray(c.tags) || typeof c.code !== 'string' || !c.provenance || c.provenance.kind !== 'published-public-deck' || c.provenance.sourceRef !== sourceRef || !/^[0-9a-f]{64}$/.test(c.provenance.sourceRecordSha256) || c.divisionId !== c.expected.divisionId) { casesOk = false; break; }
      if (!util.isDeepStrictEqual(codec.decode(c.code), c.expected)) { casesOk = false; break; }
    }
    check('candidate_cases_shape_expected_roundtrip', casesOk, 'candidate case validation failed');
  }
  const jsonText = (fs.existsSync(jsonReport) ? fs.readFileSync(jsonReport, 'utf8') : '') + (fs.existsSync(jsonOut) ? fs.readFileSync(jsonOut, 'utf8') : '');
  check('no_local_path_in_report_or_candidates', jsonText.indexOf('D:') < 0 && jsonText.indexOf('dev/out') < 0 && jsonText.indexOf('\\\\') < 0, 'local path-like text leaked');

  // Text extraction mode with labels and separators.
  const textLines = generated.map((g, i) => 'selftest-' + i + ': ' + g.code);
  const textNegative = stringNegatives.find(n => typeof n.value === 'string' && n.value.indexOf('-') >= 0);
  textLines.push(textNegative ? textNegative.value : (stringNegatives.find(n => typeof n.value === 'string') || { value: generated[0].code }).value);
  const textInput = path.join(dir, 'screen-text-input.txt');
  fs.writeFileSync(textInput, textLines.join('\n') + '\n', 'utf8');
  const textReport = path.join(dir, 'screen-text-report.json');
  const textOut = path.join(dir, 'screen-text-candidates.json');
  const textProc = invoke(['screen', '--bundle', bundleDir, '--input', textInput, '--source-ref', sourceRef, '--report', textReport, '--out', textOut]);
  check('text_screen_exit_zero', textProc.status === 0, 'exit=' + textProc.status);
  let tr = null, tc = null;
  try { tr = JSON.parse(fs.readFileSync(textReport, 'utf8')); tc = JSON.parse(fs.readFileSync(textOut, 'utf8')); } catch (_) { /* checked below */ }
  check('text_mode_accepts_labeled_codes', !!tr && tr.accepted === deckCodes.length && tr.rejected >= 1, 'text accepted=' + (tr ? tr.accepted : 'null') + ' rejected=' + (tr ? tr.rejected : 'null'));
  check('text_mode_candidates_generated', !!tc && Array.isArray(tc.cases) && tc.cases.length === deckCodes.length, 'text candidates count mismatch');

  const summary = {
    suite: 'w106a-screen-selftest',
    checks: checks.length,
    passed: checks.filter(c => c.pass).length,
    accepted: report ? report.accepted : 0,
    rejected: report ? report.rejected : 0,
    duplicateCode: report ? report.dedupe.duplicateCode : 0,
    duplicateStructure: report ? report.dedupe.duplicateStructure : 0,
    goldenCases: report ? report.provenance.goldenCases : 0,
    gates: report ? report.gates.length : 0,
    gaps: report ? report.gaps.length : 0,
    rejectionReasons: report ? Object.keys(report.rejections.byReason).sort() : [],
    failures,
    allPass: failures.length === 0
  };
  fs.writeFileSync(path.resolve(args.report), JSON.stringify(summary, null, 2) + '\n', 'utf8');
  process.stdout.write(JSON.stringify({ suite: summary.suite, checks: summary.checks, passed: summary.passed, accepted: summary.accepted, rejected: summary.rejected, goldenCases: summary.goldenCases, gates: summary.gates, allPass: summary.allPass }) + '\n');
  return summary.allPass ? 0 : 1;
}

if (require.main === module) process.exitCode = runSelftest(process.argv.slice(2));
