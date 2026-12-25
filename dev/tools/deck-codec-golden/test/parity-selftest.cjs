#!/usr/bin/env node
'use strict';

// Runs the real parity runner against the independent JS test oracle, then proves
// that a deliberate one-sided deviation is caught as a non-zero runner failure.
const fs = require('fs');
const path = require('path');
const { spawnSync } = require('child_process');

function parseArgs(argv) {
  const out = {};
  for (let i = 0; i < argv.length; i += 2) {
    if (!argv[i].startsWith('--') || i + 1 >= argv.length) throw new Error('BAD_ARGS');
    out[argv[i].slice(2)] = argv[i + 1];
  }
  return out;
}

function run(argv) {
  let cli;
  try { cli = parseArgs(argv); } catch (_) { process.stderr.write('PARITY_SELFTEST arg error\n'); return 2; }
  for (const key of ['runner', 'js-codec', 'cs-cli', 'bundle', 'fixture', 'out-dir']) {
    if (!cli[key]) return 2;
  }
  const outDir = path.resolve(cli['out-dir']);
  fs.mkdirSync(outDir, { recursive: true });
  const baseArgv = [
    path.resolve(cli.runner),
    '--js-codec', path.resolve(cli['js-codec']),
    '--cs-cli', path.resolve(cli['cs-cli']),
    '--bundle', path.resolve(cli.bundle),
    '--fixture', path.resolve(cli.fixture)
  ];
  const mutations = [
    { name: 'baseline', expectedCheck: null },
    { name: 'encode-char', expectedCheck: 'encodeCharacterParity' },
    { name: 'decode-dto', expectedCheck: 'decodeDeepParity' },
    { name: 'roundtrip-space', expectedCheck: 'roundTripJs' },
    { name: 'cross-decode', expectedCheck: 'crossJsDecodeCsharpEncode' },
    { name: 'negative-map', expectedCheck: 'negativeErrorCodeParity' }
  ];
  const results = [];
  let allPass = true;
  for (const m of mutations) {
    const reportPath = path.join(outDir, 'parity-' + m.name + '.json');
    try { if (fs.existsSync(reportPath)) fs.unlinkSync(reportPath); } catch (_) { /* remover will fail below if still present */ }
    const env = Object.assign({}, process.env, { W106A_STUB_MUTATION: m.name === 'baseline' ? '' : m.name });
    const p = spawnSync(process.execPath, baseArgv.concat(['--report', reportPath]), {
      encoding: 'utf8', env, maxBuffer: 32 * 1024 * 1024, timeout: 180000, windowsHide: true
    });
    let report = null;
    try { report = JSON.parse(fs.readFileSync(reportPath, 'utf8')); } catch (_) { report = null; }
    let ok = false;
    let failedChecks = [];
    if (report && report.groups) {
      failedChecks = Object.keys(report.groups).filter(k => report.groups[k].passed !== report.groups[k].total);
    }
    if (m.name === 'baseline') {
      ok = p.status === 0 && report && report.allPass === true && failedChecks.length === 0 &&
        report.negativeClassesCovered === 12 && report.positiveCases > 0 && report.negativeCases > 0;
    } else {
      ok = p.status === 1 && report && report.allPass === false && failedChecks.indexOf(m.expectedCheck) >= 0 &&
        Array.isArray(report.failures) && report.failures.length > 0;
    }
    if (!ok) allPass = false;
    const line = 'parity_' + m.name + '=' + (ok ? 'PASS' : 'FAIL') + ' exit=' + p.status +
      ' expectedMutationCaught=' + (m.expectedCheck === null ? 'n/a' : (failedChecks.indexOf(m.expectedCheck) >= 0 ? 'true' : 'false')) +
      ' failedChecks=' + (failedChecks.length ? failedChecks.join(',') : 'none') +
      ' negatives=' + (report ? report.negativeCases : 0) + ' classes=' + (report ? report.negativeClassesCovered : 0);
    process.stdout.write(line + '\n');
    results.push({
      mutation: m.name,
      expectedCheck: m.expectedCheck,
      exitCode: p.status,
      failedChecks,
      pass: ok,
      allPassInRunner: report ? report.allPass : null,
      negatives: report ? report.negativeCases : 0,
      classes: report ? report.negativeClassesCovered : 0
    });
  }
  const summary = {
    suite: 'w106a-parity-selftest-anti-proof',
    baselineAndMutations: results.length,
    passed: results.filter(r => r.pass).length,
    mutationsCaught: results.filter(r => r.expectedCheck && r.pass).length,
    results,
    allPass
  };
  if (cli.report) {
    const out = path.resolve(cli.report);
    fs.mkdirSync(path.dirname(out), { recursive: true });
    fs.writeFileSync(out, JSON.stringify(summary, null, 2) + '\n', 'utf8');
  }
  process.stdout.write(JSON.stringify({
    suite: summary.suite, baselineAndMutations: summary.baselineAndMutations,
    passed: summary.passed, mutationsCaught: summary.mutationsCaught, allPass
  }) + '\n');
  return allPass ? 0 : 1;
}

if (require.main === module) process.exitCode = run(process.argv.slice(2));
