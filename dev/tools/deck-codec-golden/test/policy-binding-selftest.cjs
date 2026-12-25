#!/usr/bin/env node
'use strict';

// Proves that the public engine binds one manifest/units/codec-map tuple and
// fails closed when the policy fingerprints, dataset or special codes drift.
const fs = require('fs');
const path = require('path');
const crypto = require('crypto');
const util = require('util');
const { spawnSync } = require('child_process');

function parseArgs(argv) {
  const out = {};
  for (let i = 0; i < argv.length; i += 2) {
    if (!argv[i].startsWith('--') || i + 1 >= argv.length) throw new Error('BAD_ARGS');
    out[argv[i].slice(2)] = argv[i + 1];
  }
  return out;
}
function sha256(buf) { return crypto.createHash('sha256').update(buf).digest('hex'); }
const FILES = ['manifest.json', 'units.json', 'codec-map.json'];
function copyBundle(src, dest) {
  fs.mkdirSync(dest, { recursive: true });
  for (const f of FILES) fs.copyFileSync(path.join(src, f), path.join(dest, f));
}
function writeJson(file, obj) { fs.writeFileSync(file, JSON.stringify(obj, null, 2) + '\n', 'utf8'); }
function updateEntry(manifest, name, bytes) {
  const entry = manifest.files.find(f => f.path === name);
  if (!entry) throw new Error('MANIFEST_ENTRY_MISSING');
  entry.sizeBytes = bytes.length;
  entry.sha256 = sha256(bytes);
}

function run(argv) {
  let args;
  try { args = parseArgs(argv); } catch (_) { process.stderr.write('POLICY_BINDING_SELFTEST arg error\n'); return 2; }
  for (const k of ['cli', 'bundle', 'fixture', 'out-dir', 'report']) if (!args[k]) return 2;
  const outDir = path.resolve(args['out-dir']);
  fs.mkdirSync(outDir, { recursive: true });
  const source = path.resolve(args.bundle);
  const fixture = JSON.parse(fs.readFileSync(path.resolve(args.fixture), 'utf8'));
  const sample = fixture.cases.find(c => c.caseId === 'selftest-real35-from-program-cs');
  if (!sample) throw new Error('SAMPLE_FIXTURE_MISSING');
  const checks = [];
  const results = [];
  function check(name, ok, detail) { checks.push({ name, pass: !!ok, detail: ok ? '' : detail || 'failed' }); }
  function callCli(bundleDir) {
    const p = spawnSync(path.resolve(args.cli), ['rpc', '--bundle', bundleDir], {
      input: JSON.stringify({ op: 'decode', code: sample.code }), encoding: 'utf8',
      maxBuffer: 32 * 1024 * 1024, timeout: 45000, windowsHide: true
    });
    if (p.status !== 0) {
      try { return JSON.parse(p.stderr); } catch (_) { return { exitBad: true, ok: false }; }
    }
    try { return JSON.parse(p.stdout); } catch (_) { return { exitBad: true, ok: false }; }
  }
  // Control: untouched public bundle must still decode the sample exactly.
  const control = callCli(source);
  check('control_bundle_decodes_sample', control.ok === true && util.isDeepStrictEqual(control.data, sample.expected), 'control failed');
  results.push({ name: 'control', pass: control.ok === true });

  const scenarios = [
    {
      name: 'manifest_policy_fingerprint_tampered', top: 'POLICY_FAIL_CLOSED', reason: 'POLICY_BINDING_MISMATCH',
      mutate: (dir) => {
        const m = JSON.parse(fs.readFileSync(path.join(dir, 'manifest.json'), 'utf8'));
        m.publicPolicyJsonSha256 = '0'.repeat(64);
        writeJson(path.join(dir, 'manifest.json'), m);
      }
    },
    {
      name: 'units_dataset_version_changed_rehashed', top: 'POLICY_FAIL_CLOSED', reason: 'POLICY_BINDING_MISMATCH',
      mutate: (dir) => {
        const m = JSON.parse(fs.readFileSync(path.join(dir, 'manifest.json'), 'utf8'));
        const u = JSON.parse(fs.readFileSync(path.join(dir, 'units.json'), 'utf8'));
        u.datasetVersion = 'public-dataset-tampered';
        const bytes = Buffer.from(JSON.stringify(u, null, 2) + '\n', 'utf8');
        fs.writeFileSync(path.join(dir, 'units.json'), bytes);
        updateEntry(m, 'units.json', bytes);
        writeJson(path.join(dir, 'manifest.json'), m);
      }
    },
    {
      name: 'codec_special_codes_changed_rehashed', top: 'POLICY_FAIL_CLOSED', reason: 'POLICY_BINDING_MISMATCH',
      mutate: (dir) => {
        const m = JSON.parse(fs.readFileSync(path.join(dir, 'manifest.json'), 'utf8'));
        const c = JSON.parse(fs.readFileSync(path.join(dir, 'codec-map.json'), 'utf8'));
        c.specialCodes.unitCodeOffset = 2;
        const bytes = Buffer.from(JSON.stringify(c, null, 2) + '\n', 'utf8');
        fs.writeFileSync(path.join(dir, 'codec-map.json'), bytes);
        updateEntry(m, 'codec-map.json', bytes);
        writeJson(path.join(dir, 'manifest.json'), m);
      }
    },
    {
      name: 'codec_hash_stale', top: 'POLICY_FAIL_CLOSED', reason: 'POLICY_BINDING_MISMATCH',
      mutate: (dir) => {
        const file = path.join(dir, 'codec-map.json');
        fs.appendFileSync(file, ' \n');
      }
    },
    {
      name: 'manifest_released_division_count_tampered', top: 'POLICY_FAIL_CLOSED', reason: 'POLICY_BUNDLE_INVALID',
      mutate: (dir) => {
        const m = JSON.parse(fs.readFileSync(path.join(dir, 'manifest.json'), 'utf8'));
        m.counts.releasedDivisionCount = 78;
        writeJson(path.join(dir, 'manifest.json'), m);
      }
    }
  ];
  for (const s of scenarios) {
    const dir = path.join(outDir, s.name);
    copyBundle(source, dir);
    s.mutate(dir);
    const r = callCli(dir);
    const ok = r.ok === false && r.error && r.error.code === s.top && r.error.reason === s.reason &&
      !Object.prototype.hasOwnProperty.call(r, 'data');
    check(s.name, ok, 'got ' + JSON.stringify(r).slice(0, 160));
    results.push({ name: s.name, pass: ok, code: r && r.error ? r.error.code : null, reason: r && r.error ? r.error.reason : null });
  }
  const missing = callCli(path.join(outDir, 'does-not-exist-bundle'));
  const missingOk = missing.ok === false && missing.error && missing.error.code === 'POLICY_FAIL_CLOSED' &&
    missing.error.reason === 'POLICY_BUNDLE_UNAVAILABLE' && !Object.prototype.hasOwnProperty.call(missing, 'data');
  check('missing_bundle_fails_closed', missingOk, 'got ' + JSON.stringify(missing).slice(0, 160));
  results.push({ name: 'missing_bundle', pass: missingOk });
  const summary = {
    suite: 'w106a-policy-binding-selftest',
    checks: checks.length,
    passed: checks.filter(c => c.pass).length,
    results,
    failures: checks.filter(c => !c.pass),
    allPass: checks.every(c => c.pass)
  };
  fs.writeFileSync(path.resolve(args.report), JSON.stringify(summary, null, 2) + '\n', 'utf8');
  process.stdout.write(JSON.stringify({ suite: summary.suite, checks: summary.checks, passed: summary.passed, allPass: summary.allPass }) + '\n');
  return summary.allPass ? 0 : 1;
}

if (require.main === module) {
  try { process.exitCode = run(process.argv.slice(2)); }
  catch (_) { process.stderr.write('POLICY_BINDING_SELFTEST internal error\n'); process.exitCode = 2; }
}
