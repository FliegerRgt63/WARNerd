#!/usr/bin/env node
'use strict';

// Deterministic assembler for fixtures/golden-public-decks-v1.json.
// Inputs:
//   - candidates JSON emitted by `DeckCodecCli.exe screen` over the real public corpus
//   - screen report for the same run (all 7 diversity gates must pass)
//   - parity selftest fixture emitted by DeckCodecTests.exe (negative matrix + synthetic boundaries)
// No bundle, local path, username or non-public data is copied into the golden fixture.
const fs = require('fs');
const path = require('path');

function parseArgs(argv) {
  const out = {};
  for (let i = 0; i < argv.length; i += 2) {
    if (!argv[i].startsWith('--') || i + 1 >= argv.length) throw new Error('BAD_ARGS');
    out[argv[i].slice(2)] = argv[i + 1];
  }
  return out;
}

function requireArgs(args, names) {
  for (const name of names) if (!args[name]) throw new Error('MISSING_ARG_' + name);
}

function run(argv) {
  const args = parseArgs(argv);
  requireArgs(args, ['candidates', 'report', 'selftest-fixture', 'out']);
  const candidates = JSON.parse(fs.readFileSync(args.candidates, 'utf8'));
  const report = JSON.parse(fs.readFileSync(args.report, 'utf8'));
  const selftest = JSON.parse(fs.readFileSync(args['selftest-fixture'], 'utf8'));

  const envelopeKeys = ['schemaVersion', 'audience', 'policyVersion', 'publicPolicyJsonSha256',
    'publicPolicyZhSha256', 'publicPolicyEnSha256', 'datasetVersion'];
  for (const key of envelopeKeys) {
    if (typeof candidates[key] !== 'string' || candidates[key] !== report[key]) {
      throw new Error('ENVELOPE_MISMATCH_' + key);
    }
  }
  if (candidates.audience !== 'public' || report.audience !== 'public') throw new Error('AUDIENCE_INVALID');
  if (!Array.isArray(candidates.cases) || candidates.cases.length !== 70) throw new Error('CASE_COUNT_NOT_70');
  if (report.allGatesPass !== true || !Array.isArray(report.gates) || report.gates.length !== 7 ||
      !report.gates.every(g => g.pass === true)) throw new Error('SCREEN_GATES_NOT_7_OF_7');
  if (report.metrics.deduplicatedDecks !== 70 || report.accepted !== 70 || report.rejected !== 0 ||
      report.sourceRecords !== 71) throw new Error('SCREEN_COUNTS_INVALID');
  if (!Array.isArray(selftest.negativeCases) || selftest.negativeCases.length === 0) throw new Error('NEGATIVE_MATRIX_MISSING');
  if (!Array.isArray(selftest.syntheticBoundaryCases) || selftest.syntheticBoundaryCases.length !== 13) {
    throw new Error('SYNTHETIC_BOUNDARY_COUNT_NOT_13');
  }
  for (const key of envelopeKeys) {
    if (selftest[key] !== candidates[key]) throw new Error('SELFTEST_ENVELOPE_MISMATCH_' + key);
  }
  const allowedRefs = new Set(['public-corpus:20261225', 'public-corpus:program-cs-35']);
  const seenIds = new Set();
  const seenCodes = new Set();
  for (const c of candidates.cases) {
    if (!c || typeof c.code !== 'string' || !c.expected || typeof c.caseId !== 'string') throw new Error('CASE_SHAPE_INVALID');
    if (seenIds.has(c.caseId) || seenCodes.has(c.code)) throw new Error('CASE_NOT_UNIQUE');
    seenIds.add(c.caseId);
    seenCodes.add(c.code);
    const p = c.provenance;
    if (!p || p.kind !== 'published-public-deck' || !allowedRefs.has(p.sourceRef) ||
        !/^[0-9a-f]{64}$/.test(p.sourceRecordSha256 || '')) throw new Error('PROVENANCE_INVALID');
    if (c.divisionId !== c.expected.divisionId || !Array.isArray(c.tags)) throw new Error('CASE_EXPECTED_MISMATCH');
    if (c.code.length > 2048 || !/^[A-Za-z0-9+/=]+$/.test(c.code)) throw new Error('CASE_CODE_NOT_PUBLIC_CANONICAL');
  }
  const fixture = {
    fixtureKind: 'golden-public-decks-v1',
    schemaVersion: candidates.schemaVersion,
    audience: candidates.audience,
    policyVersion: candidates.policyVersion,
    publicPolicyJsonSha256: candidates.publicPolicyJsonSha256,
    publicPolicyZhSha256: candidates.publicPolicyZhSha256,
    publicPolicyEnSha256: candidates.publicPolicyEnSha256,
    datasetVersion: candidates.datasetVersion,
    allGatesPass: true,
    gates: report.gates,
    metrics: report.metrics,
    realCaseCount: candidates.cases.length,
    negativeCaseCount: selftest.negativeCases.length,
    syntheticBoundaryCount: selftest.syntheticBoundaryCases.length,
    cases: candidates.cases,
    negativeCases: selftest.negativeCases,
    syntheticBoundaryCases: selftest.syntheticBoundaryCases
  };
  const out = path.resolve(args.out);
  fs.mkdirSync(path.dirname(out), { recursive: true });
  fs.writeFileSync(out, JSON.stringify(fixture, null, 2) + '\n', 'utf8');
  process.stdout.write(JSON.stringify({
    fixtureKind: fixture.fixtureKind,
    realCases: fixture.cases.length,
    negativeCases: fixture.negativeCases.length,
    syntheticBoundaryCases: fixture.syntheticBoundaryCases.length,
    allGatesPass: fixture.allGatesPass
  }) + '\n');
  return 0;
}

try { process.exitCode = run(process.argv.slice(2)); }
catch (e) { process.stderr.write('BUILD_GOLDEN_FIXTURE_ERROR ' + (e && e.message ? e.message : 'UNKNOWN') + '\n'); process.exitCode = 2; }
