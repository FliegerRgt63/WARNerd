#!/usr/bin/env node
'use strict';

const fs = require('fs');
const path = require('path');
const util = require('util');
const crypto = require('crypto');
const { spawnSync } = require('child_process');

const DEFAULT_FIXTURE = path.join(__dirname, 'fixtures', 'golden.json');
const ALLOWED_ERRORS = new Set(['DECK_CODEC_INVALID', 'PAYLOAD_TOO_LARGE', 'POLICY_FAIL_CLOSED']);

function parseArgs(argv) {
  const out = {};
  for (let i = 0; i < argv.length; i += 2) {
    if (!argv[i].startsWith('--') || i + 1 >= argv.length) throw new Error('RUNNER_ARGUMENT_INVALID');
    out[argv[i].slice(2)] = argv[i + 1];
  }
  return out;
}

function loadJsonStrict(file) {
  const text = fs.readFileSync(file, 'utf8');
  if (text.charCodeAt(0) === 0xFEFF) throw new Error('RUNNER_JSON_BOM');
  return JSON.parse(text);
}

function loadJsCodec(modulePath, bundle) {
  const mod = require(path.resolve(modulePath));
  const usable = (v) => v && typeof v.encode === 'function' && typeof v.decode === 'function';
  const attempts = [];
  const tryFactory = (fn, label) => {
    if (typeof fn !== 'function') return null;
    attempts.push(label);
    try { const v = fn(bundle); if (usable(v)) return v; } catch (_) { /* try next adapter */ }
    try { const v = new fn(bundle); if (usable(v)) return v; } catch (_) { /* try next adapter */ }
    return null;
  };
  for (const modof of [mod, mod && mod.default]) {
    if (!modof) continue;
    // W1-06B v1.1.0: connect the unmodified production web/shared/deck-codec.js
    // through its public createContext(units, codecMap, manifest) factory.
    if (typeof modof.createContext === 'function') {
      const ctx = modof.createContext(bundle.units, bundle.codecMap, bundle.manifest);
      return {
        encode: (dto) => {
          const r = modof.encode(dto, ctx);
          return typeof r === 'string' ? r : r.code;
        },
        decode: (code) => modof.decode(code, ctx)
      };
    }
    if (usable(modof)) return modof;
    for (const name of ['createDeckCodec', 'createCodec', 'create', 'createFromBundle']) {
      if (typeof modof[name] === 'function') {
        const v = tryFactory(modof[name], name);
        if (v) return v;
      }
    }
    if (modof.DeckCodec) {
      const dc = modof.DeckCodec;
      if (usable(dc)) return dc;
      if (typeof dc === 'function') {
        for (const name of ['create', 'fromPublicBundle', 'fromBundle']) {
          if (typeof dc[name] === 'function') {
            const v = tryFactory(dc[name], 'DeckCodec.' + name);
            if (v) return v;
          }
        }
        const v = tryFactory(dc, 'DeckCodec');
        if (v) return v;
      }
    }
  }
  throw new Error('JS_CODEC_INTERFACE_UNSUPPORTED');
}

function errorCode(err) {
  if (err && typeof err.code === 'string') return err.code;
  if (err && err.error && typeof err.error.code === 'string') return err.error.code;
  return 'UNCLASSIFIED_ERROR';
}

function run() {
  let args;
  try { args = parseArgs(process.argv.slice(2)); }
  catch (_) {
    process.stderr.write('W106A_PARITY_RUNNER_ERROR code=RUNNER_ARGUMENT_INVALID\n');
    return 2;
  }
  if (!args.bundle || !args['cs-cli']) {
    process.stderr.write('W106A_PARITY_RUNNER_ERROR code=RUNNER_ARGUMENT_MISSING\n');
    return 2;
  }
  const jsPath = args['js-codec'];
  const fixturePath = args.fixture || DEFAULT_FIXTURE;
  const bundleDir = path.resolve(args.bundle);
  const cliPath = path.resolve(args['cs-cli']);
  if (!jsPath) {
    process.stderr.write('W106A_PARITY_RUNNER_ERROR code=JS_CODEC_NOT_SPECIFIED\n');
    return 2;
  }
  let bundle, fixture, codec;
  try {
    const manifestRaw = fs.readFileSync(path.join(bundleDir, 'manifest.json'));
    const unitsRaw = fs.readFileSync(path.join(bundleDir, 'units.json'));
    const codecRaw = fs.readFileSync(path.join(bundleDir, 'codec-map.json'));
    const manifest = loadJsonStrict(path.join(bundleDir, 'manifest.json'));
    if (!Array.isArray(manifest.files) || manifest.files.length !== 2) {
      const e = new Error('BUNDLE_FILES_INVALID'); e.code = 'BUNDLE_FILES_INVALID'; throw e;
    }
    const byPath = new Map(manifest.files.map(f => [f.path, f]));
    for (const pair of [['units.json', unitsRaw], ['codec-map.json', codecRaw]]) {
      const entry = byPath.get(pair[0]);
      const hash = crypto.createHash('sha256').update(pair[1]).digest('hex');
      if (!entry || entry.sizeBytes !== pair[1].length || entry.sha256 !== hash) {
        const e = new Error('BUNDLE_FILE_HASH_MISMATCH'); e.code = 'BUNDLE_FILE_HASH_MISMATCH'; throw e;
      }
    }
    bundle = {
      manifest,
      units: JSON.parse(unitsRaw.toString('utf8')),
      codecMap: JSON.parse(codecRaw.toString('utf8'))
    };
    fixture = loadJsonStrict(path.resolve(fixturePath));
    for (const key of ['schemaVersion', 'audience', 'policyVersion', 'publicPolicyJsonSha256',
      'publicPolicyZhSha256', 'publicPolicyEnSha256', 'datasetVersion']) {
      if (fixture[key] !== manifest[key]) {
        const e = new Error('FIXTURE_POLICY_BINDING_MISMATCH'); e.code = 'FIXTURE_POLICY_BINDING_MISMATCH'; throw e;
      }
    }
    if (manifestRaw.length === 0 || manifest.audience !== 'public') {
      const e = new Error('BUNDLE_POLICY_INVALID'); e.code = 'BUNDLE_POLICY_INVALID'; throw e;
    }
    codec = loadJsCodec(jsPath, bundle);
  } catch (e) {
    process.stderr.write('W106A_PARITY_RUNNER_ERROR code=' + errorCode(e) + '\n');
    return 2;
  }
  const cases = Array.isArray(fixture.cases) ? fixture.cases : [];
  const negatives = Array.isArray(fixture.negativeCases) ? fixture.negativeCases : [];
  const groups = {
    encodeCharacterParity: { total: 0, passed: 0 },
    decodeDeepParity: { total: 0, passed: 0 },
    roundTripCsharp: { total: 0, passed: 0 },
    roundTripJs: { total: 0, passed: 0 },
    crossJsDecodeCsharpEncode: { total: 0, passed: 0 },
    crossCsharpDecodeJsEncode: { total: 0, passed: 0 },
    negativeErrorCodeParity: { total: 0, passed: 0 }
  };
  const failures = [];
  function record(group, ok, caseId, detail) {
    groups[group].total++;
    if (ok) groups[group].passed++;
    else failures.push({ check: group, caseId, detail });
  }
  function csRpc(req) {
    const proc = spawnSync(cliPath, ['rpc', '--bundle', bundleDir], {
      input: JSON.stringify(req), encoding: 'utf8', maxBuffer: 16 * 1024 * 1024, timeout: 45000, windowsHide: true
    });
    if (proc.error || proc.status !== 0 || !proc.stdout || !proc.stdout.trim()) {
      return { ok: false, error: { code: 'CS_RPC_FAILED', reason: 'PROCESS' }, _transport: true };
    }
    try { return JSON.parse(proc.stdout); }
    catch (_) { return { ok: false, error: { code: 'CS_RPC_FAILED', reason: 'JSON' }, _transport: true }; }
  }
  function csRpcBatch(reqs) {
    if (!reqs.length) return [];
    const proc = spawnSync(cliPath, ['rpc', '--bundle', bundleDir], {
      input: JSON.stringify(reqs), encoding: 'utf8', maxBuffer: 64 * 1024 * 1024, timeout: 60000, windowsHide: true
    });
    if (proc.error || proc.status !== 0 || !proc.stdout || !proc.stdout.trim()) return null;
    try {
      const parsed = JSON.parse(proc.stdout);
      return Array.isArray(parsed) && parsed.length === reqs.length ? parsed : null;
    } catch (_) { return null; }
  }
  function jsCall(method, value) {
    try { return { ok: true, data: codec[method](value) }; }
    catch (e) { return { ok: false, code: errorCode(e) }; }
  }
  function csCall(method, value) {
    const req = method === 'encode' ? { op: 'encode', dto: value } : { op: 'decode', code: value };
    const res = csRpc(req);
    if (res.ok === true) return { ok: true, data: res.data };
    const code = res.error && typeof res.error.code === 'string' ? res.error.code : 'UNCLASSIFIED_ERROR';
    return { ok: false, code, hasData: Object.prototype.hasOwnProperty.call(res, 'data') };
  }

  for (const item of cases) {
    const caseId = typeof item.caseId === 'string' ? item.caseId : 'case-without-id';
    if (typeof item.code !== 'string' || !item.expected) {
      record('decodeDeepParity', false, caseId, 'fixture case is missing code or expected');
      continue;
    }
    // 1. Both encoders must reproduce the published code character-for-character.
    const csEnc = csCall('encode', item.expected);
    const jsEnc = jsCall('encode', item.expected);
    record('encodeCharacterParity',
      csEnc.ok && jsEnc.ok && typeof csEnc.data === 'string' && typeof jsEnc.data === 'string' &&
      csEnc.data === item.code && jsEnc.data === item.code,
      caseId, 'encoder output differs from case.code or from each other');

    // 2. Both decoders must match the complete expected DTO, strict types and order.
    const csDec = csCall('decode', item.code);
    const jsDec = jsCall('decode', item.code);
    const csDecOk = csDec.ok && util.isDeepStrictEqual(csDec.data, item.expected);
    const jsDecOk = jsDec.ok && util.isDeepStrictEqual(jsDec.data, item.expected);
    record('decodeDeepParity', csDecOk && jsDecOk, caseId, 'decoded DTO differs (C#=' + csDecOk + ', JS=' + jsDecOk + ')');

    // 3. Each side independently Decode -> Re-Encode must exactly reproduce the original code.
    const csRe = csDec.ok ? csCall('encode', csDec.data) : { ok: false };
    record('roundTripCsharp', csRe.ok && csRe.data === item.code, caseId, 'C# round-trip mismatch');
    const jsRe = jsDec.ok ? jsCall('encode', jsDec.data) : { ok: false };
    record('roundTripJs', jsRe.ok && jsRe.data === item.code, caseId, 'JS round-trip mismatch');

    // 4. Cross-interop both directions using the codes from the opposite encoder.
    const jsDecOfCs = csEnc.ok && typeof csEnc.data === 'string' ? jsCall('decode', csEnc.data) : { ok: false };
    record('crossJsDecodeCsharpEncode', csEnc.ok && jsDecOfCs.ok && util.isDeepStrictEqual(jsDecOfCs.data, item.expected),
      caseId, 'JS(C#(expected)) differs');
    const csDecOfJs = jsEnc.ok && typeof jsEnc.data === 'string' ? csCall('decode', jsEnc.data) : { ok: false };
    record('crossCsharpDecodeJsEncode', jsEnc.ok && csDecOfJs.ok && util.isDeepStrictEqual(csDecOfJs.data, item.expected),
      caseId, 'C#(JS(expected)) differs');
  }

  // 5. Every negative vector must be rejected by both sides with the same top-level code and zero data.
  const negativeCsharp = csRpcBatch(negatives.map(neg => ({ op: 'decode', code: neg.value })));
  for (let negIndex = 0; negIndex < negatives.length; negIndex++) {
    const neg = negatives[negIndex];
    const caseId = typeof neg.caseId === 'string' ? neg.caseId : 'negative-without-id';
    const expected = neg.expectedCode;
    if (!ALLOWED_ERRORS.has(expected)) {
      record('negativeErrorCodeParity', false, caseId, 'fixture expectedCode is not a closed DeckCodec code');
      continue;
    }
    const csRaw = negativeCsharp ? negativeCsharp[negIndex] : null;
    const cs = csRaw && csRaw.ok === true ? { ok: true, data: csRaw.data } : {
      ok: false,
      code: csRaw && csRaw.error && typeof csRaw.error.code === 'string' ? csRaw.error.code : 'CS_RPC_FAILED',
      hasData: csRaw ? Object.prototype.hasOwnProperty.call(csRaw, 'data') : false
    };
    const js = jsCall('decode', neg.value);
    const ok = !cs.ok && !js.ok && cs.code === expected && js.code === expected && cs.code === js.code && cs.hasData !== true;
    record('negativeErrorCodeParity', ok, caseId,
      'negative code mismatch (expected=' + expected + ', C#=' + (cs.ok ? 'ACCEPTED' : cs.code) +
      ', JS=' + (js.ok ? 'ACCEPTED' : js.code) + ', C#data=' + (cs.hasData === true) + ')');
  }

  const classIds = new Set();
  for (const neg of negatives) {
    const m = /^(\d+)_/.exec(typeof neg.classId === 'string' ? neg.classId : '');
    if (m) classIds.add(Number(m[1]));
  }
  const missingClasses = [];
  for (let i = 1; i <= 12; i++) if (!classIds.has(i)) missingClasses.push(i);
  if (missingClasses.length) {
    failures.push({ check: 'negativeMatrixCoverage', caseId: 'matrix', detail: 'missing classes ' + missingClasses.join(',') });
  }
  const groupPass = (g) => g.total > 0 && g.passed === g.total;
  const requiredNonEmpty = ['encodeCharacterParity', 'decodeDeepParity', 'roundTripCsharp', 'roundTripJs',
    'crossJsDecodeCsharpEncode', 'crossCsharpDecodeJsEncode', 'negativeErrorCodeParity'];
  let allPass = failures.length === 0 && cases.length > 0 && negatives.length > 0 && missingClasses.length === 0;
  for (const name of requiredNonEmpty) if (!groupPass(groups[name])) allPass = false;
  const report = {
    runner: 'w106b-node-csharp-parity-v1.1.0',
    fixtureKind: typeof fixture.fixtureKind === 'string' ? fixture.fixtureKind : 'golden',
    datasetVersion: typeof fixture.datasetVersion === 'string' ? fixture.datasetVersion : null,
    positiveCases: cases.length,
    negativeCases: negatives.length,
    negativeClassesCovered: classIds.size,
    groups,
    failures,
    allPass
  };
  if (args.report) {
    try {
      const out = path.resolve(args.report);
      fs.mkdirSync(path.dirname(out), { recursive: true });
      fs.writeFileSync(out, JSON.stringify(report, null, 2) + '\n', 'utf8');
    } catch (_) {
      process.stderr.write('W106A_PARITY_RUNNER_ERROR code=REPORT_WRITE_FAILED\n');
      return 2;
    }
  }
  process.stdout.write(JSON.stringify(report) + '\n');
  return allPass ? 0 : 1;
}

try {
  process.exitCode = run();
} catch (e) {
  process.stderr.write('W106A_PARITY_RUNNER_ERROR code=' + errorCode(e) + '\n');
  process.exitCode = 2;
}
