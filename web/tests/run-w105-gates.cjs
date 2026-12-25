'use strict';

/**
 * W1-05 Full Security (Anti-Sampling Floor), DeckCodec 12-Class Negative Matrix,
 * Real 79-Division / 3,241-Unit E2E Verification, and W1-04 + W1-05 Mobile CDP Tracing Performance Gate Suite.
 *
 * Usage:
 *   node web/tests/run-w105-gates.cjs [--real-bundle <dir>] [--shots-dir <dir>]
 *
 * Zero external npm dependencies; zero private/VIP data; zero temp residue on exit.
 */

const assert = require('assert');
const fs = require('fs');
const http = require('http');
const os = require('os');
const path = require('path');
const zlib = require('zlib');
const { spawn } = require('child_process');

const BridgeLib = require('../shared/bridge.js');
const DeckCodec = require('../shared/deck-codec.js');
const { XSS_PAYLOADS, generateAllBenchmarks, sha256Hex } = require('./synthetic-bench.cjs');

const WEB_ROOT = path.resolve(__dirname, '..');
const REPO_ROOT = path.resolve(WEB_ROOT, '..');

const LOCAL_CSP = [
  "default-src 'none'",
  "script-src 'self'",
  "style-src 'self'",
  "img-src 'self'",
  "font-src 'self'",
  "connect-src 'self'",
  "object-src 'none'",
  "base-uri 'none'",
  "form-action 'none'",
  "frame-ancestors 'none'",
  "frame-src 'none'",
  "worker-src 'none'",
  "manifest-src 'self'"
].join('; ');

const SECURITY_HEADERS = {
  'Content-Security-Policy': LOCAL_CSP,
  'X-Content-Type-Options': 'nosniff',
  'Referrer-Policy': 'no-referrer',
  'Permissions-Policy': 'camera=(), microphone=(), geolocation=(), payment=(), usb=()',
  'Cross-Origin-Opener-Policy': 'same-origin',
  'Cross-Origin-Resource-Policy': 'same-origin'
};

const MIME_TYPES = {
  '.html': 'text/html; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.js': 'application/javascript; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.svg': 'image/svg+xml; charset=utf-8',
  '.txt': 'text/plain; charset=utf-8'
};

function parseArgs(argv) {
  let realBundleDir = process.env.WARNERD_REAL_BUNDLE_DIR || '';
  let shotsDir = process.env.WARNERD_W105_SHOTS_DIR || '';
  for (let i = 2; i < argv.length; i++) {
    if (argv[i] === '--real-bundle' && argv[i + 1]) {
      realBundleDir = argv[++i];
    } else if (argv[i] === '--shots-dir' && argv[i + 1]) {
      shotsDir = argv[++i];
    }
  }
  if (!realBundleDir) {
    realBundleDir = autoDiscoverRealBundleDir();
  }
  return { realBundleDir, shotsDir };
}

function autoDiscoverRealBundleDir() {
  const runsDir = path.join(REPO_ROOT, 'dev', 'out', 'runs');
  if (!fs.existsSync(runsDir)) return '';
  const dirs = fs.readdirSync(runsDir, { withFileTypes: true })
    .filter(d => d.isDirectory() && d.name.startsWith('W1-04A-verify-'))
    .map(d => d.name)
    .sort()
    .reverse();
  for (const name of dirs) {
    const candidate = path.join(runsDir, name, 'bundle-a');
    if (
      fs.existsSync(path.join(candidate, 'manifest.json')) &&
      fs.existsSync(path.join(candidate, 'units.json')) &&
      fs.existsSync(path.join(candidate, 'codec-map.json'))
    ) {
      return candidate;
    }
  }
  return '';
}

function findChromeBinary() {
  const candidates = [
    process.env.CHROME_BIN,
    'C:/Program Files/Google/Chrome/Application/chrome.exe',
    'C:/Program Files (x86)/Google/Chrome/Application/chrome.exe',
    'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
    'C:/Program Files/Microsoft/Edge/Application/msedge.exe'
  ].filter(Boolean);
  for (const c of candidates) {
    if (fs.existsSync(c)) return c;
  }
  throw new Error('Chrome/Edge binary not found for CDP tests.');
}

function delay(ms) {
  return new Promise(resolve => setTimeout(resolve, ms));
}

function percentile(values, p) {
  const sorted = values.slice().sort((a, b) => a - b);
  if (sorted.length === 0) return 0;
  if (p === 50) {
    const mid = Math.floor(sorted.length / 2);
    return sorted.length % 2 === 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
  }
  const idx = Math.min(sorted.length - 1, Math.ceil((p / 100) * sorted.length) - 1);
  return sorted[Math.max(0, idx)];
}

function round2(n) {
  return Math.round(n * 100) / 100;
}

// --- Local Static Gzip Server with Strict Production CSP ---

function startStaticServer(webDir, mountMap) {
  const requestLog = [];
  const pathDelays = new Map();
  const pathOverrides = new Map();

  const server = http.createServer(async (req, res) => {
    const rawUrl = req.url || '/';
    requestLog.push(rawUrl);

    const parsed = new URL(rawUrl, 'http://127.0.0.1');
    const relPath = parsed.pathname === '/' ? '/index.html' : parsed.pathname;

    if (pathDelays.has(relPath)) {
      await delay(pathDelays.get(relPath));
    }
    if (pathOverrides.has(relPath)) {
      const ov = pathOverrides.get(relPath);
      if (typeof ov === 'function') return ov(req, res);
      const headers = Object.assign({ 'Content-Type': ov.contentType || 'application/json; charset=utf-8' }, SECURITY_HEADERS);
      res.writeHead(ov.status || 200, headers);
      res.end(ov.body || '');
      return;
    }

    let fullPath = null;
    for (const [prefix, dir] of mountMap) {
      if (relPath.startsWith(prefix)) {
        const sub = relPath.slice(prefix.length);
        const resolved = path.resolve(dir, sub);
        if (!resolved.startsWith(path.resolve(dir) + path.sep)) {
          res.writeHead(403, SECURITY_HEADERS);
          res.end('Forbidden');
          return;
        }
        fullPath = resolved;
        break;
      }
    }

    if (!fullPath) {
      const sub = relPath.replace(/^\/+/, '');
      const resolved = path.resolve(webDir, sub);
      if (!resolved.startsWith(path.resolve(webDir) + path.sep)) {
        res.writeHead(403, SECURITY_HEADERS);
        res.end('Forbidden');
        return;
      }
      fullPath = resolved;
    }

    if (!fs.existsSync(fullPath) || !fs.statSync(fullPath).isFile()) {
      res.writeHead(404, SECURITY_HEADERS);
      res.end('Not Found');
      return;
    }

    const ext = path.extname(fullPath).toLowerCase();
    const contentType = MIME_TYPES[ext] || 'application/octet-stream';
    const rawBuf = fs.readFileSync(fullPath);
    const acceptEnc = String(req.headers['accept-encoding'] || '');
    const headers = Object.assign({
      'Content-Type': contentType,
      'Cache-Control': 'no-store'
    }, SECURITY_HEADERS);

    if (acceptEnc.includes('gzip')) {
      const gz = zlib.gzipSync(rawBuf, { level: 6 });
      headers['Content-Encoding'] = 'gzip';
      headers['Content-Length'] = String(gz.byteLength);
      res.writeHead(200, headers);
      res.end(gz);
    } else {
      headers['Content-Length'] = String(rawBuf.byteLength);
      res.writeHead(200, headers);
      res.end(rawBuf);
    }
  });

  return new Promise((resolve, reject) => {
    server.on('error', reject);
    server.listen(0, '127.0.0.1', () => {
      const addr = server.address();
      resolve({
        server,
        port: addr.port,
        origin: 'http://127.0.0.1:' + addr.port,
        requestLog,
        pathDelays,
        pathOverrides,
        close: () => new Promise(r => server.close(() => r()))
      });
    });
  });
}

// --- Chrome Headless CDP Client with Tracing Support ---

async function launchChromeCdp(userDataDir) {
  const bin = findChromeBinary();
  const proc = spawn(bin, [
    '--headless=new',
    '--disable-gpu',
    '--no-first-run',
    '--no-default-browser-check',
    '--disable-background-networking',
    '--disable-component-update',
    '--disable-sync',
    '--metrics-recording-only',
    '--remote-debugging-port=0',
    '--user-data-dir=' + userDataDir,
    'about:blank'
  ], { windowsHide: true, stdio: 'ignore' });

  const portFile = path.join(userDataDir, 'DevToolsActivePort');
  for (let i = 0; i < 150 && !fs.existsSync(portFile); i++) {
    await delay(100);
  }
  if (!fs.existsSync(portFile)) {
    proc.kill();
    throw new Error('Chrome DevToolsActivePort did not appear within timeout.');
  }
  const lines = fs.readFileSync(portFile, 'utf8').trim().split(/\r?\n/);
  const port = lines[0].trim();
  const versionInfo = await (await fetch('http://127.0.0.1:' + port + '/json/version')).json();
  const ws = new WebSocket(versionInfo.webSocketDebuggerUrl);
  await new Promise((resolve, reject) => {
    ws.onopen = resolve;
    ws.onerror = reject;
  });

  let seq = 0;
  const pending = new Map();
  const eventHandlers = new Set();

  ws.onmessage = ev => {
    const msg = JSON.parse(ev.data);
    if (msg.id && pending.has(msg.id)) {
      const { resolve, reject } = pending.get(msg.id);
      pending.delete(msg.id);
      if (msg.error) reject(new Error(msg.error.message || JSON.stringify(msg.error)));
      else resolve(msg.result);
    } else if (msg.method) {
      for (const h of eventHandlers) {
        try { h(msg); } catch (_e) {}
      }
    }
  };

  function send(method, params, sessionId) {
    return new Promise((resolve, reject) => {
      const id = ++seq;
      pending.set(id, { resolve, reject });
      const packet = { id, method, params: params || {} };
      if (sessionId) packet.sessionId = sessionId;
      ws.send(JSON.stringify(packet));
    });
  }

  async function createIsolatedPage() {
    const { browserContextId } = await send('Target.createBrowserContext', { disposeOnDetach: true });
    const { targetId } = await send('Target.createTarget', { url: 'about:blank', browserContextId });
    const { sessionId } = await send('Target.attachToTarget', { targetId, flatten: true });

    const consoleErrors = [];
    const exceptions = [];
    const networkRequests = new Map();
    const networkEvents = [];
    let traceChunks = [];
    let traceCompleteResolver = null;

    const onEvent = msg => {
      if (msg.sessionId === sessionId) {
        if (msg.method === 'Runtime.exceptionThrown') {
          exceptions.push(msg.params.exceptionDetails && msg.params.exceptionDetails.text ? msg.params.exceptionDetails.text : 'exception');
        } else if (msg.method === 'Runtime.consoleAPICalled' && msg.params.type === 'error') {
          consoleErrors.push((msg.params.args || []).map(a => a.value || a.description || '').join(' '));
        } else if (msg.method === 'Network.requestWillBeSent') {
          const rec = {
            requestId: msg.params.requestId,
            url: msg.params.request.url,
            encodedDataLength: 0,
            failed: false,
            status: 0,
            timestamp: msg.params.timestamp
          };
          networkRequests.set(rec.requestId, rec);
          networkEvents.push(rec);
        } else if (msg.method === 'Network.responseReceived') {
          const rec = networkRequests.get(msg.params.requestId);
          if (rec) rec.status = msg.params.response.status;
        } else if (msg.method === 'Network.loadingFinished') {
          const rec = networkRequests.get(msg.params.requestId);
          if (rec) rec.encodedDataLength = msg.params.encodedDataLength || 0;
        } else if (msg.method === 'Network.loadingFailed') {
          const rec = networkRequests.get(msg.params.requestId);
          if (rec) rec.failed = true;
        }
      }
      if (msg.method === 'Tracing.dataCollected' && msg.params && Array.isArray(msg.params.value)) {
        for (const ev of msg.params.value) traceChunks.push(ev);
      } else if (msg.method === 'Tracing.tracingComplete') {
        if (traceCompleteResolver) {
          const r = traceCompleteResolver;
          traceCompleteResolver = null;
          r();
        }
      }
    };
    eventHandlers.add(onEvent);

    await send('Page.enable', {}, sessionId);
    await send('Runtime.enable', {}, sessionId);
    await send('Network.enable', {}, sessionId);

    const evalJs = async expression => {
      const r = await send('Runtime.evaluate', {
        expression,
        awaitPromise: true,
        returnByValue: true,
        userGesture: true
      }, sessionId);
      if (r.exceptionDetails) {
        const desc = (r.exceptionDetails.exception && r.exceptionDetails.exception.description) || r.exceptionDetails.text || 'JS error';
        throw new Error(desc);
      }
      return r.result ? r.result.value : undefined;
    };

    const startTracing = async () => {
      traceChunks = [];
      await send('Tracing.start', {
        categories: 'devtools.timeline,disabled-by-default-devtools.timeline,blink.user_timing,v8.execute',
        transferMode: 'ReportEvents'
      });
    };

    const stopTracing = async () => {
      const donePromise = new Promise(resolve => {
        traceCompleteResolver = resolve;
      });
      await send('Tracing.end', {});
      await Promise.race([donePromise, delay(6000)]);
      return traceChunks.slice();
    };

    const navigateAndWaitReady = async (url, timeoutMs = 20000) => {
      await send('Page.navigate', { url }, sessionId);
      const start = Date.now();
      while (Date.now() - start < timeoutMs) {
        const ready = await evalJs('document.documentElement && document.documentElement.getAttribute("data-warnerd-ready") === "1"').catch(() => false);
        if (ready) {
          await evalJs('new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)))');
          return;
        }
        await delay(20);
      }
      throw new Error('Timed out waiting for data-warnerd-ready on ' + url);
    };

    const captureScreenshot = async filePath => {
      const { data } = await send('Page.captureScreenshot', { format: 'png' }, sessionId);
      fs.mkdirSync(path.dirname(filePath), { recursive: true });
      fs.writeFileSync(filePath, Buffer.from(data, 'base64'));
    };

    const getMainFrameId = async () => {
      try {
        const tree = await send('Page.getFrameTree', {}, sessionId);
        return tree && tree.frameTree && tree.frameTree.frame ? tree.frameTree.frame.id : null;
      } catch (_e) {
        return null;
      }
    };

    const close = async () => {
      eventHandlers.delete(onEvent);
      try { await send('Target.closeTarget', { targetId }); } catch (_e) {}
      try { await send('Target.disposeBrowserContext', { browserContextId }); } catch (_e) {}
    };

    return {
      sessionId,
      send: (method, params) => send(method, params, sessionId),
      evalJs,
      startTracing,
      stopTracing,
      getMainFrameId,
      navigateAndWaitReady,
      captureScreenshot,
      consoleErrors,
      exceptions,
      networkEvents,
      close
    };
  }

  async function shutdown() {
    try { await send('Browser.close'); } catch (_e) {}
    try { ws.close(); } catch (_e) {}
    try { proc.kill(); } catch (_e) {}
  }

  return { createIsolatedPage, shutdown };
}

function analyzeTraceLongTasks(traceEvents, targetFrameId) {
  // Identify CrRendererMain threads, scoped to the target page renderer PID when frameId is known
  // (excludes unrelated Chrome internal UI renderers such as omnibox_popup.js).
  let targetPid = null;
  if (targetFrameId) {
    for (const ev of traceEvents) {
      const a = ev.args;
      if (!a) continue;
      if (
        a.frame === targetFrameId ||
        (a.data && a.data.frame === targetFrameId) ||
        (a.beginData && a.beginData.frame === targetFrameId)
      ) {
        targetPid = ev.pid;
        break;
      }
    }
  }
  const mainThreads = new Set();
  for (const ev of traceEvents) {
    if (ev.ph === 'M' && ev.name === 'thread_name' && ev.args && ev.args.name === 'CrRendererMain') {
      if (targetPid === null || ev.pid === targetPid) {
        mainThreads.add(ev.pid + ':' + ev.tid);
      }
    }
  }
  const longTasksMs = [];
  for (const ev of traceEvents) {
    if (ev.ph !== 'X' || typeof ev.dur !== 'number') continue;
    if (mainThreads.size > 0 && !mainThreads.has(ev.pid + ':' + ev.tid)) continue;
    if (ev.name === 'RunTask' || ev.name === 'ThreadControllerImpl::RunTask') {
      const durMs = ev.dur / 1000;
      if (durMs > 50) {
        longTasksMs.push(durMs);
      }
    }
  }
  const maxLongTaskMs = longTasksMs.length > 0 ? Math.max(...longTasksMs) : 0;
  const tbtMs = longTasksMs.reduce((acc, d) => acc + Math.max(0, d - 50), 0);
  return {
    count: longTasksMs.length,
    maxLongTaskMs: round2(maxLongTaskMs),
    tbtMs: round2(tbtMs)
  };
}

// =========================================================================
// GATE 1: Static Hygiene & Strict CSP Audit
// =========================================================================

function runStaticHygieneAudit() {
  const files = [];
  function walk(dir) {
    for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
      const full = path.join(dir, entry.name);
      if (entry.isDirectory()) {
        if (entry.name === 'tests') continue;
        walk(full);
      } else {
        files.push(full);
      }
    }
  }
  walk(WEB_ROOT);

  for (const f of files) {
    const rel = path.relative(WEB_ROOT, f).replace(/\\/g, '/');
    const content = fs.readFileSync(f, 'utf8');
    const contentForUrlScan = rel.endsWith('.svg')
      ? content.replace(/xmlns="http:\/\/www\.w3\.org\/2000\/svg"/g, '')
      : content;
    assert(!/https?:\/\//i.test(contentForUrlScan), 'External URL found in ' + rel);
    if (rel.endsWith('.html')) {
      const scriptTags = content.match(/<script\b[^>]*>/gi) || [];
      for (const tag of scriptTags) {
        assert(/\bsrc=/i.test(tag), 'Inline <script> without src found in ' + rel);
      }
      assert(!/<style\b/i.test(content), 'Inline <style> found in ' + rel);
      assert(!/\bon[a-z]+\s*=/i.test(content), 'Inline event handler found in ' + rel);
      assert(!/img-src[^;]*data:/i.test(content), 'img-src must not allow data: in ' + rel);
    }
    if (rel.endsWith('.js')) {
      assert(!/\.\s*(?:innerHTML|outerHTML)\s*=/.test(content), 'Dangerous innerHTML/outerHTML write in ' + rel);
      assert(!/insertAdjacentHTML\s*\(/.test(content), 'Dangerous insertAdjacentHTML in ' + rel);
      assert(!/\bdocument\.write\s*\(/.test(content), 'Dangerous document.write in ' + rel);
      assert(!/\beval\s*\(/.test(content), 'Dangerous eval() in ' + rel);
      assert(!/\bnew\s+Function\s*\(/.test(content), 'Dangerous new Function() in ' + rel);
      assert(!/navigator\.userAgent/i.test(content), 'UA sniffing forbidden in ' + rel);
    }
    if (rel.endsWith('.svg')) {
      assert(!/<script\b|<foreignObject\b|\bon[a-z]+\s*=|javascript:/i.test(content), 'Unsafe SVG construct in ' + rel);
    }
  }
  return '[PASS] Static hygiene audit: ' + files.length + ' production files verified (0 external URL, 0 inline script/event, 0 innerHTML, strict img-src self)';
}

// =========================================================================
// GATE 2: DeckCodec v3 Canonical Bitstream, 12-Class Negative Matrix & Boundaries
// =========================================================================

function buildCustomBitstream(bitsArr, extraBytes) {
  const totalBytes = Math.ceil(bitsArr.length / 8);
  const out = new Uint8Array(totalBytes + (extraBytes ? extraBytes.length : 0));
  for (let i = 0; i < bitsArr.length; i++) {
    if (bitsArr[i]) out[i >>> 3] |= (1 << (7 - (i & 7)));
  }
  if (extraBytes) {
    for (let j = 0; j < extraBytes.length; j++) out[totalBytes + j] = extraBytes[j];
  }
  return DeckCodec.encodeBase64(out);
}

function pushBits(arr, val, width) {
  for (let i = width - 1; i >= 0; i--) arr.push((val >>> i) & 1);
}

function pushField(arr, val, forceLen) {
  const len = forceLen !== undefined ? forceLen : DeckCodec.bitLen(val);
  pushBits(arr, len, 5);
  if (len > 0) pushBits(arr, val, len);
}

function pushTrailerV11(arr) {
  // Fixed 6-bit trailer 000010 (len=00001 + val=0)
  pushBits(arr, 1, 5);
  pushBits(arr, 0, 1);
}

function expectCodecErr(fn, expectedCode, label, expectedReason) {
  let err = null;
  try { fn(); } catch (e) { err = e; }
  assert(err && err.code === expectedCode, label + ': expected ' + expectedCode + ', got ' + (err ? err.code + ' (' + err.reason + ')' : 'NO_ERROR'));
  if (expectedReason) {
    assert.strictEqual(err.reason, expectedReason, label + ': expected reason ' + expectedReason + ', got ' + err.reason);
  }
}

function runDeckCodecFullMatrix(realUnits, realCodecMap, realManifest) {
  const checks = [];
  const ctx = DeckCodec.createContext(realUnits, realCodecMap, realManifest);

  // Verify v1.1.0 global max unit code & defaultUnitBits (13 for current 79-div public bundle)
  const expectedMaxGlobalCode = Math.max(...realCodecMap.units.map(u => u.code));
  const expectedGlobalBits = Math.max(12, DeckCodec.bitLen(expectedMaxGlobalCode));
  assert.strictEqual(ctx.maxGlobalUnitCode, expectedMaxGlobalCode, 'ctx.maxGlobalUnitCode must equal max(codecMap.units[].code)');
  assert.strictEqual(ctx.defaultUnitBits, expectedGlobalBits, 'ctx.defaultUnitBits must equal max(12, bitLen(maxGlobalUnitCode))');
  assert(ctx.defaultUnitBits >= 13, 'Current public bundle maxGlobalUnitCode must yield global defaultUnitBits >= 13');

  // Strict div.maxAP Fail-Closed assertions in createContext (no fallback to 50)
  for (const [badLabel, badVal, deleteKey] of [
    ['missing', undefined, true],
    ['null', null, false],
    ['zero', 0, false],
    ['negative', -10, false],
    ['float', 50.5, false],
    ['string', '50', false],
    ['NaN', Number.NaN, false]
  ]) {
    const clonedDivs = realUnits.divisions.map((d, idx) => {
      if (idx !== 0) return d;
      const copy = Object.assign({}, d);
      if (deleteKey) delete copy.maxAP;
      else copy.maxAP = badVal;
      return copy;
    });
    const badUnits = Object.assign({}, realUnits, { divisions: clonedDivs });
    expectCodecErr(
      () => DeckCodec.createContext(badUnits, realCodecMap, realManifest),
      'POLICY_FAIL_CLOSED',
      'createContext div.maxAP ' + badLabel,
      'invalid_division_max_ap'
    );
  }
  // Also verify UnitDb builder engine strictly rejects missing/invalid div.maxAP without 50-AP fallback
  require('../js/unitdb.js');
  const UnitDbLib = globalThis.WARNerdUnitDb;
  {
    const sampleDiv = realUnits.divisions[0];
    const sampleSlot = sampleDiv.slots[0];
    const samplePool = sampleSlot.pool[0];
    const badDivCopy = Object.assign({}, sampleDiv);
    delete badDivCopy.maxAP;
    const fakeModel = { divisionById: new Map([[badDivCopy.divisionId, badDivCopy]]) };
    const badMetrics = UnitDbLib.computeDeckMetrics(fakeModel, badDivCopy.divisionId, []);
    assert.strictEqual(badMetrics.hasValidMaxAP, false);
    assert.strictEqual(badMetrics.maxAP, null);
    const badAdd = UnitDbLib.validateAddCard(fakeModel, badDivCopy.divisionId, [], sampleSlot.slot, samplePool.unitId, 0, null);
    assert.strictEqual(badAdd.ok, false);
    assert.strictEqual(badAdd.errorKey, 'err.policy_fail_closed');
  }

  // Pick a real division with transport-required infantry, low-ID no-transport unit, and real >4095 unit
  let testDiv = null;
  let trRequiredPool = null;
  let noTrPool = null;
  let lowIdNoTrPool = null;
  let highCodePool = null;

  for (const div of realUnits.divisions) {
    let trReq = null;
    let noTr = null;
    let lowNoTr = null;
    for (const s of div.slots) {
      for (const p of s.pool) {
        const uc = ctx.unitIdToCode.get(p.unitId);
        if (!p.withoutTransport && p.allowedTransports.length > 0 && p.quantityByVet.some(q => q > 0)) {
          trReq = { slot: s.slot, pool: p };
        }
        if (p.withoutTransport && p.quantityByVet.some(q => q > 0)) {
          noTr = { slot: s.slot, pool: p };
          if (uc <= 4095 && !lowNoTr) {
            lowNoTr = { slot: s.slot, pool: p };
          }
        }
        if (uc > 4095 && !highCodePool && p.quantityByVet.some(q => q > 0)) {
          highCodePool = { div, slot: s.slot, pool: p, unitCode: uc };
        }
      }
    }
    if (trReq && noTr && lowNoTr && !testDiv) {
      testDiv = div;
      trRequiredPool = trReq;
      noTrPool = noTr;
      lowIdNoTrPool = lowNoTr;
    }
  }
  assert(testDiv && trRequiredPool && noTrPool && lowIdNoTrPool, 'Failed to locate real test division with required pools');
  assert(highCodePool, 'Failed to locate real unit crossing 12-bit code boundary (> 4095)');

  // Positive round-trip with mixed transport/no-transport + multi-vet + ASCII whitespace cleaning + global 13-bit UnitBits
  const vetA = trRequiredPool.pool.quantityByVet.findIndex(q => q > 0);
  const vetB = noTrPool.pool.quantityByVet.findLastIndex(q => q > 0);
  const validDeckInput = {
    divisionId: testDiv.divisionId,
    cards: [
      { vet: vetA, unitId: trRequiredPool.pool.unitId, transportId: trRequiredPool.pool.allowedTransports[0].transportId },
      { vet: vetB, unitId: noTrPool.pool.unitId, transportId: null }
    ]
  };
  const enc = DeckCodec.encode(validDeckInput, ctx);
  assert.strictEqual(enc.deck.unitBits, expectedGlobalBits, 'Public encode must use global UnitBits=' + expectedGlobalBits);
  const dec = DeckCodec.decode('  \t' + enc.code + '\r\n ', ctx);
  assert.deepStrictEqual(dec, enc.deck, 'Decode output must deeply equal canonical encode DTO');
  const reEnc = DeckCodec.encode(dec, ctx);
  assert.strictEqual(reEnc.code, enc.code, 'Re-encode must be char-for-char identical');

  // Verify DeckCodec underlying purity (0-Logistic draft deck still encodes/decodes cleanly) + legal odd-byte 8-bit aligned deck passes
  const lowVet = lowIdNoTrPool.pool.quantityByVet.findIndex(q => q > 0);
  const lowUnitCode = ctx.unitIdToCode.get(lowIdNoTrPool.pool.unitId);
  const testDivCode = ctx.divIdToCode.get(testDiv.divisionId);
  const enc1 = DeckCodec.encode({
    divisionId: testDiv.divisionId,
    cards: [{ vet: lowVet, unitId: lowIdNoTrPool.pool.unitId, transportId: null }]
  }, ctx);
  assert.strictEqual(enc1.deck.unitBits, expectedGlobalBits, 'Even low-ID public encode must emit global 13-bit UnitBits');
  assert.deepStrictEqual(DeckCodec.decode(enc1.code, ctx), enc1.deck);

  // Locate a real legal deck whose v1.1.0 8-bit aligned payload has an ODD byte length and verify round-trip passes
  const oddCandidates = [enc.code, enc1.code];
  const card2Plus = validDeckInput.cards.concat([{ vet: lowVet, unitId: lowIdNoTrPool.pool.unitId, transportId: null }]);
  try {
    oddCandidates.push(DeckCodec.encode({ divisionId: testDiv.divisionId, cards: card2Plus }, ctx).code);
  } catch (_e) {}
  let oddByteCode = oddCandidates.find(c => (DeckCodec.decodeBase64Strict(c).length % 2) === 1);
  if (!oddByteCode) {
    // Fallback across divisions to guarantee a real odd-byte v1.1.0 deck
    for (const d of realUnits.divisions) {
      for (const s of d.slots) {
        const p = s.pool.find(x => x.withoutTransport && x.quantityByVet.some(q => q > 0));
        if (!p) continue;
        const c = DeckCodec.encode({ divisionId: d.divisionId, cards: [{ vet: p.quantityByVet.findIndex(q => q > 0), unitId: p.unitId, transportId: null }] }, ctx).code;
        if ((DeckCodec.decodeBase64Strict(c).length % 2) === 1) {
          oddByteCode = c;
          break;
        }
      }
      if (oddByteCode) break;
    }
  }
  assert(oddByteCode, 'Expected at least one real legal v1.1.0 deck with odd byte length');
  const decOdd = DeckCodec.decode(oddByteCode, ctx);
  assert.strictEqual(DeckCodec.encode(decOdd, ctx).code, oddByteCode, 'Legal odd-byte v1.1.0 deck must round-trip char-for-char');

  // Pure bitstream encodeRaw (no codecMap) degrades to max(12, bitLen(maxUnit)) = 12 for low IDs;
  // Public decode accepts historical 12-bit code (preserving unitBits=12) and re-encode upgrades to global 13-bit.
  const legacy12Raw = DeckCodec.encodeRaw({
    divisionCode: testDivCode,
    cards: [{ vet: lowVet, unitCode: lowUnitCode, transportCode: 0 }]
  });
  assert.strictEqual(legacy12Raw.unitBits, 12, 'Pure encodeRaw without codecMap must use min 12 bits for <=4095 codes');
  const decLegacy12 = DeckCodec.decode(legacy12Raw.code, ctx);
  assert.strictEqual(decLegacy12.unitBits, 12, 'Public decode must preserve historical unitBits=12');
  const upgraded13 = DeckCodec.encode(decLegacy12, ctx);
  assert.strictEqual(upgraded13.deck.unitBits, expectedGlobalBits, 'Public re-encode must upgrade historical 12-bit DTO to global 13-bit');
  assert.deepStrictEqual(DeckCodec.decode(upgraded13.code, ctx).cards, decLegacy12.cards);

  // Positive 13-bit real high-ID unit round-trip
  const hcVet = highCodePool.pool.quantityByVet.findIndex(q => q > 0);
  const hcTr = highCodePool.pool.withoutTransport ? null : (highCodePool.pool.allowedTransports[0] ? highCodePool.pool.allowedTransports[0].transportId : null);
  const encHigh = DeckCodec.encode({
    divisionId: highCodePool.div.divisionId,
    cards: [{ vet: hcVet, unitId: highCodePool.pool.unitId, transportId: hcTr }]
  }, ctx);
  assert(encHigh.deck.unitBits >= 13, 'High-ID unit must require unitBits >= 13, got ' + encHigh.deck.unitBits);
  const decHigh = DeckCodec.decode(encHigh.code, ctx);
  assert.deepStrictEqual(decHigh, encHigh.deck);

  // Synthetic boundary vectors: 24-bit maxUnitCode (16777215), 8-bit maxVet (255), 200 cards
  const raw24 = DeckCodec.encodeRaw({
    divisionCode: 42,
    cards: [{ vet: 255, unitCode: (1 << 24) - 1, transportCode: (1 << 24) - 2 }]
  });
  assert.strictEqual(raw24.xpBits, 8);
  assert.strictEqual(raw24.unitBits, 24);
  const dec24 = DeckCodec.decodeRaw(raw24.code);
  assert.strictEqual(dec24.cards[0].unitCode, (1 << 24) - 1);
  assert.strictEqual(dec24.cards[0].vet, 255);

  const cards200 = Array.from({ length: 200 }, (_, i) => ({ vet: i % 4, unitCode: 100 + i, transportCode: 0 }));
  const raw200 = DeckCodec.encodeRaw({ divisionCode: 7, cards: cards200 });
  assert(raw200.code.length <= 2048, '200-card canonical code must stay <= 2048 chars');
  assert.strictEqual(DeckCodec.decodeRaw(raw200.code).numberCards, 200);
  checks.push('[PASS] DeckCodec v1.1.0 positive suite (global 13-bit encode, legal odd-byte 8-bit align, historical 12-bit decode+upgrade, strict div.maxAP Fail-Closed, 24-bit/8-bit/200-card boundaries)');

  // --- ALL 12 MANDATORY NEGATIVE CLASSES (deck-codec-golden-v1 v1.1.0 §5.4, Anti-Sampling) ---

  // Class 1: Empty / whitespace / non-string / null
  for (const bad of ['', '   \t\r\n  ', null, undefined, 123, {}]) {
    expectCodecErr(() => DeckCodec.decode(bad, ctx), 'DECK_CODEC_INVALID', 'Neg #1 empty/non-string');
  }

  // Class 2: Illegal Base64 (invalid chars, URL-safe -/_, non-multiple-of-4, misplaced '=', non-zero pad bits)
  for (const badB64 of ['abc!', 'AAAA-AAA', 'AAAA_AAA', 'AAA', 'A=AA', 'AA=A', 'AB==', 'AAB=']) {
    // Note: 'AB==' has v1=1 (lower 4 bits != 0); 'AAB=' has v2=1 (lower 2 bits != 0)
    expectCodecErr(() => DeckCodec.decode(badB64, ctx), 'DECK_CODEC_INVALID', 'Neg #2 bad Base64: ' + badB64);
  }

  // Class 3: Oversize (> 8,192 raw or > 2,048 cleaned)
  expectCodecErr(() => DeckCodec.decode('A'.repeat(8193), ctx), 'PAYLOAD_TOO_LARGE', 'Neg #3 raw > 8192');
  expectCodecErr(() => DeckCodec.decode(' '.repeat(4000) + 'A'.repeat(2052), ctx), 'PAYLOAD_TOO_LARGE', 'Neg #3 clean > 2048');

  // Class 4: Wrong version (0/1/2/4/31 & overwide Field(3))
  for (const badVer of [0, 1, 2, 4, 31]) {
    const bits = [];
    pushField(bits, badVer);
    pushBits(bits, 1, 5); pushBits(bits, 0, 1);
    pushField(bits, 1); pushField(bits, 1);
    pushBits(bits, 1, 5); pushBits(bits, 13, 5);
    pushBits(bits, 0, 1); pushBits(bits, 1, 13); pushBits(bits, 0, 13);
    pushTrailerV11(bits);
    expectCodecErr(() => DeckCodec.decode(buildCustomBitstream(bits), ctx), 'DECK_CODEC_INVALID', 'Neg #4 ver=' + badVer);
  }
  {
    const bits = [];
    pushField(bits, 3, 3); // non-minimal version Field (00011 011)
    pushBits(bits, 1, 5); pushBits(bits, 0, 1);
    pushField(bits, 1); pushField(bits, 1);
    pushBits(bits, 1, 5); pushBits(bits, 13, 5);
    pushBits(bits, 0, 1); pushBits(bits, 1, 13); pushBits(bits, 0, 13);
    pushTrailerV11(bits);
    expectCodecErr(() => DeckCodec.decode(buildCustomBitstream(bits), ctx), 'DECK_CODEC_INVALID', 'Neg #4 overwide version Field');
  }

  // Class 5: Non-canonical modded (len=0, len=1 val=1, len=2 val=1, len=2 val=0)
  for (const [mLen, mVal] of [[0, 0], [1, 1], [2, 1], [2, 0]]) {
    const bits = [];
    pushField(bits, 3);
    pushBits(bits, mLen, 5);
    if (mLen > 0) pushBits(bits, mVal, mLen);
    pushField(bits, 1); pushField(bits, 1);
    pushBits(bits, 1, 5); pushBits(bits, 13, 5);
    pushBits(bits, 0, 1); pushBits(bits, 1, 13); pushBits(bits, 0, 13);
    pushTrailerV11(bits);
    expectCodecErr(() => DeckCodec.decode(buildCustomBitstream(bits), ctx), 'DECK_CODEC_INVALID', 'Neg #5 modded len=' + mLen + ' val=' + mVal);
  }

  // Class 6: Non-minimal Field (leading zero in DivisionCode / NumberCards)
  {
    const bits = [];
    pushField(bits, 3); pushBits(bits, 1, 5); pushBits(bits, 0, 1);
    pushField(bits, 1, 3); // leading zeros
    pushField(bits, 1); pushBits(bits, 1, 5); pushBits(bits, 13, 5);
    pushBits(bits, 0, 1); pushBits(bits, 1, 13); pushBits(bits, 0, 13);
    pushTrailerV11(bits);
    expectCodecErr(() => DeckCodec.decode(buildCustomBitstream(bits), ctx), 'DECK_CODEC_INVALID', 'Neg #6 non-minimal DivisionCode');
  }
  {
    const bits = [];
    pushField(bits, 3); pushBits(bits, 1, 5); pushBits(bits, 0, 1);
    pushField(bits, 1);
    pushField(bits, 1, 4); // leading zeros
    pushBits(bits, 1, 5); pushBits(bits, 13, 5);
    pushBits(bits, 0, 1); pushBits(bits, 1, 13); pushBits(bits, 0, 13);
    pushTrailerV11(bits);
    expectCodecErr(() => DeckCodec.decode(buildCustomBitstream(bits), ctx), 'DECK_CODEC_INVALID', 'Neg #6 non-minimal NumberCards');
  }

  // Class 7: Invalid card counts (0, 201)
  for (const badN of [0, 201]) {
    const bits = [];
    pushField(bits, 3); pushBits(bits, 1, 5); pushBits(bits, 0, 1);
    pushField(bits, 1); pushField(bits, badN);
    pushBits(bits, 1, 5); pushBits(bits, 13, 5);
    pushTrailerV11(bits);
    expectCodecErr(() => DeckCodec.decode(buildCustomBitstream(bits), ctx), 'DECK_CODEC_INVALID', 'Neg #7 NumberCards=' + badN);
  }

  // Class 8 (v1.1.0): Legal wide UnitBits in [max(12, BitLen(maxUnit)), 24] ALLOWED;
  // non-minimal XpBits, out-of-range XpBits/UnitBits, and UnitBits narrower than BitLen(maxUnit) STRICTLY REJECTED.
  for (const wideU of [12, 13, 14, 16, 24]) {
    const wideRaw = DeckCodec.encodeRaw({
      divisionCode: testDivCode,
      cards: [{ vet: lowVet, unitCode: lowUnitCode, transportCode: 0 }]
    }, { unitBits: wideU });
    const wideDec = DeckCodec.decode(wideRaw.code, ctx);
    assert.strictEqual(wideDec.unitBits, wideU, 'Class 8: legal UnitBits=' + wideU + ' must pass decode');
    assert.strictEqual(wideDec.cards[0].unitId, lowIdNoTrPool.pool.unitId);
  }
  for (const [xpB, uB, label] of [[0, 12, 'xp=0'], [9, 12, 'xp=9'], [1, 11, 'unit=11'], [1, 25, 'unit=25'], [3, 12, 'non-min xp=3 (vet=0)'], [2, 13, 'non-min xp=2 (vet=1)']]) {
    const bits = [];
    pushField(bits, 3); pushBits(bits, 1, 5); pushBits(bits, 0, 1);
    pushField(bits, testDivCode); pushField(bits, 1);
    pushBits(bits, xpB, 5); pushBits(bits, uB, 5);
    if (xpB > 0 && xpB <= 8 && uB >= 1 && uB <= 24) {
      pushBits(bits, label.includes('vet=1') ? 1 : 0, xpB);
      pushBits(bits, lowUnitCode, uB);
      pushBits(bits, 0, uB);
    }
    pushTrailerV11(bits);
    expectCodecErr(() => DeckCodec.decode(buildCustomBitstream(bits), ctx), 'DECK_CODEC_INVALID', 'Neg #8 ' + label);
  }
  // Explicitly verify encodeRaw rejects UnitBits narrower than BitLen(maxUnit) (e.g. unitCode > 4095 with unitBits=12)
  expectCodecErr(
    () => DeckCodec.encodeRaw({ divisionCode: testDivCode, cards: [{ vet: 0, unitCode: highCodePool.unitCode, transportCode: 0 }] }, { unitBits: 12 }),
    'DECK_CODEC_INVALID',
    'Neg #8 unitBits=12 narrower than BitLen(highUnitCode)',
    'unit_bits_too_narrow'
  );

  // Class 9 (v1.1.0): Truncation across every byte boundary + explicit 5-bit 00001 trailer truncation (missing 6th 0 bit)
  const validBytes = DeckCodec.decodeBase64Strict(enc.code);
  for (let cut = 1; cut < validBytes.length; cut++) {
    const sliced = validBytes.slice(0, cut);
    expectCodecErr(() => DeckCodec.decode(DeckCodec.encodeBase64(sliced), ctx), 'DECK_CODEC_INVALID', 'Neg #9 truncated bytes=' + cut);
  }
  {
    // Construct exact 8-bit boundary bitstream ending right after 5-bit 00001 (67 payload bits + 5 bits = 72 bits = 9 bytes):
    // With 5-bit 00001 only -> MUST reject; appending the 6th 0 bit (73 bits -> 10 bytes) -> MUST pass decodeRaw!
    const bits5 = [];
    pushField(bits5, 3);          // 7
    pushBits(bits5, 1, 5);        // 5
    pushBits(bits5, 0, 1);        // 1
    pushField(bits5, 32);         // 11 (len=6 + 100000)
    pushField(bits5, 1);          // 6
    pushBits(bits5, 1, 5);        // 5 (xpBits=1)
    pushBits(bits5, 13, 5);       // 5 (unitBits=13)
    pushBits(bits5, 0, 1);        // 1 (vet=0)
    pushBits(bits5, 1, 13);       // 13 (unitCode=1)
    pushBits(bits5, 0, 13);       // 13 (transportCode=0)
    pushBits(bits5, 1, 5);        // 5 (ONLY 5-bit 00001, total 72 bits = exact 9 bytes)
    assert.strictEqual(bits5.length, 72);
    expectCodecErr(() => DeckCodec.decode(buildCustomBitstream(bits5), ctx), 'DECK_CODEC_INVALID', 'Neg #9 5-bit 00001 trailer truncation', 'truncated_bitstream');

    const bits6 = bits5.concat([0]); // Complete 6-bit 000010 trailer (73 bits -> 10 bytes)
    const ok6 = DeckCodec.decodeRaw(buildCustomBitstream(bits6));
    assert.strictEqual(ok6.divisionCode, 32);
    assert.strictEqual(ok6.unitBits, 13);
  }

  // Class 10 (v1.1.0): Dirty 6-bit trailer (not 000010), non-zero 8-bit pad bit, extra zero/non-zero whole bytes
  for (const [badT, tLabel] of [[0, '000000'], [1, '000001'], [3, '000011'], [4, '000100'], [63, '111111']]) {
    const bits = [];
    pushField(bits, 3); pushBits(bits, 1, 5); pushBits(bits, 0, 1);
    pushField(bits, testDivCode); pushField(bits, 1);
    pushBits(bits, 1, 5); pushBits(bits, 13, 5);
    pushBits(bits, 0, 1); pushBits(bits, lowUnitCode, 13); pushBits(bits, 0, 13);
    pushBits(bits, badT, 6);
    expectCodecErr(() => DeckCodec.decode(buildCustomBitstream(bits), ctx), 'DECK_CODEC_INVALID', 'Neg #10 bad 6-bit trailer=' + tLabel, 'invalid_trailer');
  }
  {
    // Non-zero 8-bit padding bit (using 73-bit valid frame -> 7 pad bits in byte 10; flip first & last pad bit)
    const base73 = [];
    pushField(base73, 3); pushBits(base73, 1, 5); pushBits(base73, 0, 1);
    pushField(base73, 32); pushField(base73, 1);
    pushBits(base73, 1, 5); pushBits(base73, 13, 5);
    pushBits(base73, 0, 1); pushBits(base73, 1, 13); pushBits(base73, 0, 13);
    pushTrailerV11(base73); // 73 bits -> 10 bytes (bits 73..79 must all be 0)
    assert.strictEqual(base73.length, 73);
    expectCodecErr(() => DeckCodec.decode(buildCustomBitstream(base73.concat([1])), ctx), 'DECK_CODEC_INVALID', 'Neg #10 non-zero 8-bit pad bit (first)', 'non_zero_padding');
    expectCodecErr(() => DeckCodec.decode(buildCustomBitstream(base73.concat([0, 0, 0, 0, 0, 0, 1])), ctx), 'DECK_CODEC_INVALID', 'Neg #10 non-zero 8-bit pad bit (last)', 'non_zero_padding');
  }
  {
    const extraZero1 = new Uint8Array(validBytes.length + 1);
    extraZero1.set(validBytes);
    expectCodecErr(() => DeckCodec.decode(DeckCodec.encodeBase64(extraZero1), ctx), 'DECK_CODEC_INVALID', 'Neg #10 extra 1 zero byte', 'trailing_garbage_bytes');

    const extraZero2 = new Uint8Array(validBytes.length + 2);
    extraZero2.set(validBytes);
    expectCodecErr(() => DeckCodec.decode(DeckCodec.encodeBase64(extraZero2), ctx), 'DECK_CODEC_INVALID', 'Neg #10 extra 2 zero bytes', 'trailing_garbage_bytes');

    const extraNonZero = new Uint8Array(validBytes.length + 1);
    extraNonZero.set(validBytes);
    extraNonZero[extraNonZero.length - 1] = 1;
    expectCodecErr(() => DeckCodec.decode(DeckCodec.encodeBase64(extraNonZero), ctx), 'DECK_CODEC_INVALID', 'Neg #10 extra non-zero byte', 'trailing_garbage_bytes');
  }

  // Class 11: Reserved UnitCode=0 (DECK_CODEC_INVALID) + Unknown Division/Unit/TransportCode (POLICY_FAIL_CLOSED; unknown transport MUST NOT fall back to null)
  {
    const bits = [];
    pushField(bits, 3); pushBits(bits, 1, 5); pushBits(bits, 0, 1);
    pushField(bits, testDivCode); pushField(bits, 1);
    pushBits(bits, 1, 5); pushBits(bits, 13, 5);
    pushBits(bits, 0, 1); pushBits(bits, 0, 13); pushBits(bits, 0, 13); // UnitCode = 0
    pushTrailerV11(bits);
    expectCodecErr(() => DeckCodec.decode(buildCustomBitstream(bits), ctx), 'DECK_CODEC_INVALID', 'Neg #11 UnitCode=0', 'zero_unit_code');
  }
  {
    const unknownDivCode = DeckCodec.encodeRaw({
      divisionCode: 999999,
      cards: [{ vet: 0, unitCode: ctx.unitIdToCode.get(noTrPool.pool.unitId), transportCode: 0 }]
    }).code;
    expectCodecErr(() => DeckCodec.decode(unknownDivCode, ctx), 'POLICY_FAIL_CLOSED', 'Neg #11 unknown DivisionCode');

    const unknownUnitCode = DeckCodec.encodeRaw({
      divisionCode: testDivCode,
      cards: [{ vet: 0, unitCode: 16000001, transportCode: 0 }]
    }).code;
    expectCodecErr(() => DeckCodec.decode(unknownUnitCode, ctx), 'POLICY_FAIL_CLOSED', 'Neg #11 unknown UnitCode');

    const unknownTrCode = DeckCodec.encodeRaw({
      divisionCode: testDivCode,
      cards: [{ vet: vetB, unitCode: ctx.unitIdToCode.get(noTrPool.pool.unitId), transportCode: 16000002 }]
    }).code;
    expectCodecErr(() => DeckCodec.decode(unknownTrCode, ctx), 'POLICY_FAIL_CLOSED', 'Neg #11 unknown TransportCode must fail-closed');
  }

  // Class 12: Public-but-incompatible decks (wrong pool, disallowed transport, missing required transport, unavailable vet, >maxCards, >slot capacity, >maxAP, policy mismatch)
  {
    // 12a: Unit not in division pool
    const foreignUnit = realUnits.units.find(u => !ctx.divisionRulesById.get(testDiv.divisionId).poolByUnitId.has(u.unitId));
    assert(foreignUnit);
    const foreignCode = DeckCodec.encodeRaw({
      divisionCode: testDivCode,
      cards: [{ vet: 0, unitCode: ctx.unitIdToCode.get(foreignUnit.unitId), transportCode: 0 }]
    }).code;
    expectCodecErr(() => DeckCodec.decode(foreignCode, ctx), 'POLICY_FAIL_CLOSED', 'Neg #12a unit not in division pool');

    // 12b: Violating withoutTransport === false by sending transportCode = 0
    const missingTrCode = DeckCodec.encodeRaw({
      divisionCode: testDivCode,
      cards: [{ vet: vetA, unitCode: ctx.unitIdToCode.get(trRequiredPool.pool.unitId), transportCode: 0 }]
    }).code;
    expectCodecErr(() => DeckCodec.decode(missingTrCode, ctx), 'POLICY_FAIL_CLOSED', 'Neg #12b missing required transport');

    // 12c: Disallowed transport (a real public unit not in allowedTransports)
    const badTrCode = DeckCodec.encodeRaw({
      divisionCode: testDivCode,
      cards: [{ vet: vetA, unitCode: ctx.unitIdToCode.get(trRequiredPool.pool.unitId), transportCode: ctx.unitIdToCode.get(noTrPool.pool.unitId) }]
    }).code;
    expectCodecErr(() => DeckCodec.decode(badTrCode, ctx), 'POLICY_FAIL_CLOSED', 'Neg #12c disallowed transport');

    // 12d: Unavailable veterancy tier
    const badVetIdx = trRequiredPool.pool.quantityByVet.findIndex(q => q === 0);
    const badVet = badVetIdx >= 0 ? badVetIdx : trRequiredPool.pool.quantityByVet.length;
    const badVetCode = DeckCodec.encodeRaw({
      divisionCode: testDivCode,
      cards: [{ vet: badVet, unitCode: ctx.unitIdToCode.get(trRequiredPool.pool.unitId), transportCode: ctx.unitIdToCode.get(trRequiredPool.pool.allowedTransports[0].transportId) }]
    }).code;
    expectCodecErr(() => DeckCodec.decode(badVetCode, ctx), 'POLICY_FAIL_CLOSED', 'Neg #12d unavailable vet');

    // 12e: Exceeding maxCards
    const cappedPool = testDiv.slots.flatMap(s => s.pool.map(p => ({ slot: s.slot, pool: p }))).find(x => x.pool.maxCards !== null && x.pool.maxCards > 0 && x.pool.maxCards <= 4 && x.pool.withoutTransport && x.pool.quantityByVet.some(q => q > 0));
    assert(cappedPool);
    const capVet = cappedPool.pool.quantityByVet.findIndex(q => q > 0);
    const overMaxCards = Array.from({ length: cappedPool.pool.maxCards + 1 }, () => ({
      vet: capVet,
      unitCode: ctx.unitIdToCode.get(cappedPool.pool.unitId),
      transportCode: 0
    }));
    expectCodecErr(() => DeckCodec.decode(DeckCodec.encodeRaw({ divisionCode: testDivCode, cards: overMaxCards }).code, ctx), 'POLICY_FAIL_CLOSED', 'Neg #12e maxCards exceeded', 'max_cards_exceeded');

    // 12f: Exceeding slot capacity (permanent assertion: slotUsed >= slotRule.costs.length while respecting maxCards & maxAP)
    let overSlotDiv = null;
    let overSlotCards = null;
    for (const d of realUnits.divisions) {
      for (const s of d.slots) {
        if (!Array.isArray(s.costs) || s.costs.length < 1) continue;
        const fullSlotAp = s.costs.reduce((acc, v) => acc + v, 0);
        if (fullSlotAp > d.maxAP) continue;
        const needed = s.costs.length + 1;
        const picked = [];
        for (const p of s.pool) {
          const v = p.quantityByVet.findIndex((q, idx) => q > 0 && (!Array.isArray(p.xpMultipliers) || idx >= p.xpMultipliers.length || p.xpMultipliers[idx] > 0));
          if (v < 0) continue;
          let tc = 0;
          if (!p.withoutTransport) {
            if (!Array.isArray(p.allowedTransports) || p.allowedTransports.length === 0) continue;
            tc = ctx.unitIdToCode.get(p.allowedTransports[0].transportId);
          }
          const uc = ctx.unitIdToCode.get(p.unitId);
          const cap = p.maxCards === null || p.maxCards === undefined ? needed : p.maxCards;
          for (let k = 0; k < cap && picked.length < needed; k++) {
            picked.push({ vet: v, unitCode: uc, transportCode: tc });
          }
          if (picked.length >= needed) break;
        }
        if (picked.length === needed) {
          overSlotDiv = d;
          overSlotCards = picked;
          break;
        }
      }
      if (overSlotDiv) break;
    }
    assert(overSlotDiv && overSlotCards, 'Failed to construct Class 12f over-slot-capacity real deck');
    expectCodecErr(
      () => DeckCodec.decode(DeckCodec.encodeRaw({ divisionCode: ctx.divIdToCode.get(overSlotDiv.divisionId), cards: overSlotCards }).code, ctx),
      'POLICY_FAIL_CLOSED',
      'Neg #12f slot capacity exceeded',
      'slot_capacity_exceeded'
    );

    // 12g: Exceeding division maxAP (permanent assertion: usedAP > div.maxAP while respecting maxCards & slot capacities)
    let overApDiv = null;
    let overApCards = null;
    for (const d of realUnits.divisions) {
      let usedAp = 0;
      const picked = [];
      for (const s of d.slots) {
        let slotUsed = 0;
        for (const p of s.pool) {
          const v = p.quantityByVet.findIndex((q, idx) => q > 0 && (!Array.isArray(p.xpMultipliers) || idx >= p.xpMultipliers.length || p.xpMultipliers[idx] > 0));
          if (v < 0) continue;
          let tc = 0;
          if (!p.withoutTransport) {
            if (!Array.isArray(p.allowedTransports) || p.allowedTransports.length === 0) continue;
            tc = ctx.unitIdToCode.get(p.allowedTransports[0].transportId);
          }
          const uc = ctx.unitIdToCode.get(p.unitId);
          const cap = p.maxCards === null || p.maxCards === undefined ? s.costs.length : p.maxCards;
          for (let k = 0; k < cap && slotUsed < s.costs.length && picked.length < 200; k++) {
            const cost = s.costs[slotUsed];
            picked.push({ vet: v, unitCode: uc, transportCode: tc });
            usedAp += cost;
            slotUsed += 1;
            if (usedAp > d.maxAP) break;
          }
          if (usedAp > d.maxAP) break;
        }
        if (usedAp > d.maxAP) break;
      }
      if (usedAp > d.maxAP) {
        overApDiv = d;
        overApCards = picked;
        break;
      }
    }
    assert(overApDiv && overApCards, 'Failed to construct Class 12g over-maxAP real deck');
    expectCodecErr(
      () => DeckCodec.decode(DeckCodec.encodeRaw({ divisionCode: ctx.divIdToCode.get(overApDiv.divisionId), cards: overApCards }).code, ctx),
      'POLICY_FAIL_CLOSED',
      'Neg #12g maxAP exceeded',
      'ap_limit_exceeded'
    );

    // 12h: Policy fingerprint mismatch between units.json and codec-map.json
    const badCodecMap = Object.assign({}, realCodecMap, { publicPolicyJsonSha256: '0'.repeat(64) });
    expectCodecErr(() => DeckCodec.createContext(realUnits, badCodecMap, realManifest), 'POLICY_FAIL_CLOSED', 'Neg #12h policy fingerprint mismatch');
  }

  checks.push('[PASS] DeckCodec v1.1.0 12-class mandatory negative matrix (all 12 classes incl. wide UnitBits, 5-bit 00001 truncation, 8-bit pad/trailing, slot capacity & maxAP strictly verified)');
  return checks;
}

// =========================================================================
// GATE 3: Real 79-Division / 3,241-Unit Browser E2E Verification + Key Screenshots
// =========================================================================

async function runReal79BrowserE2E(cdp, serverInfo, realUnits, realCodecMap, realManifest, shotsDir) {
  const checks = [];
  const realCtx = DeckCodec.createContext(realUnits, realCodecMap, realManifest);
  const page = await cdp.createIsolatedPage();
  try {
    await page.send('Emulation.setDeviceMetricsOverride', {
      width: 1280, height: 800, deviceScaleFactor: 1, mobile: false
    });
    await page.navigateAndWaitReady(serverInfo.origin + '/index.html');
    await page.evalJs('window.__cspViolations = []; document.addEventListener("securitypolicyviolation", e => window.__cspViolations.push({ directive: e.violatedDirective, blockedURI: e.blockedURI }));');

    // Switch to Unit Compendium & await real 79-div / 3,241-unit bundle load
    await page.evalJs(`document.querySelector('button[data-module="units-db"]').click()`);
    const udbSummary = await page.evalJs(`(async () => {
      const start = Date.now();
      while (Date.now() - start < 15000) {
        const s = window.__WARNERD_WEB_API__.getUnitDbSummary();
        if (s && s.stats && s.stats.unitCount === 3241) return s;
        await new Promise(r => setTimeout(r, 40));
      }
      throw new Error('Timed out loading real 3,241-unit public bundle');
    })()`);
    assert.strictEqual(udbSummary.stats.divisionCount, 79);
    assert.strictEqual(udbSummary.stats.dlcCount, 16);
    assert.strictEqual(udbSummary.stats.unitCount, 3241);
    assert.strictEqual(udbSummary.stats.fobCount, 17);
    assert.strictEqual(udbSummary.stats.transportOnlyCount, 434);
    assert.strictEqual(udbSummary.codecBound, true);

    // Filter FOB -> exactly 17; Transport Only -> exactly 434
    await page.evalJs(`document.querySelector('button[data-udb-role="FOB"]').click()`);
    await delay(50);
    assert.strictEqual(await page.evalJs(`window.__WARNERD_WEB_API__.getUnitDbSummary().filteredCount`), 17, 'FOB filter must match exactly 17');

    await page.evalJs(`document.querySelector('button[data-udb-role="TRANSPORT"]').click()`);
    await delay(50);
    assert.strictEqual(await page.evalJs(`window.__WARNERD_WEB_API__.getUnitDbSummary().filteredCount`), 434, 'Transport-only filter must match exactly 434');

    await page.evalJs(`document.getElementById('udbClearFiltersBtn').click()`);
    await delay(50);
    assert.strictEqual(await page.evalJs(`window.__WARNERD_WEB_API__.getUnitDbSummary().filteredCount`), 3241, 'Clear filters must restore all 3,241 units');

    // Find a real unit with missile + armor + weapons and verify all 23 ammo + 9 missile keys render
    const missileUnit = realUnits.units.find(u => u.attributes && u.attributes.armorFront && u.weapons && u.weapons.some(w => w.missileId));
    assert(missileUnit, 'Expected a real unit with armorFront and missile weapon');
    const secondUnit = realUnits.units.find(u => u.unitId !== missileUnit.unitId && u.attributes && u.attributes.armorFront && u.weapons && u.weapons.length > 0);
    assert(secondUnit);

    await page.evalJs(`window.__WARNERD_WEB_API__.jumpToUnitDb(${JSON.stringify(missileUnit.unitId)})`);
    await delay(80);
    const detailText = await page.evalJs(`document.getElementById('udbDetailPane').textContent`);
    assert(detailText.includes(missileUnit.attributes.armorFront.family + ' : ' + missileUnit.attributes.armorFront.index), 'Structured armor {family, index} missing in detail');
    for (const ammoKey of ['PhysicalDamages', 'SuppressDamages', 'RadiusSplashSuppressDamagesGRU', 'DispersionAtMinRangeGRU', 'DispersionAtMaxRangeGRU']) {
      assert(detailText.includes(ammoKey), 'Missing ammo parameter key in detail: ' + ammoKey);
    }
    for (const msKey of ['defaultSpeed', 'terminalSpeed', 'cruiseAltitude', 'stressCapacity']) {
      assert(detailText.includes(msKey), 'Missing missile parameter key in detail: ' + msKey);
    }

    if (shotsDir) {
      await page.captureScreenshot(path.join(shotsDir, 'w105-desktop-1280x800-compendium-real79.png'));
    }

    // Dual Unit Head-to-Head Compare
    await page.evalJs(`window.__WARNERD_WEB_API__.openCompare(${JSON.stringify(missileUnit.unitId)}, ${JSON.stringify(secondUnit.unitId)})`);
    await delay(80);
    const cmpHasTable = await page.evalJs(`Boolean(document.getElementById('unitCompareTable'))`);
    assert.strictEqual(cmpHasTable, true, 'Head-to-head unit compare table did not render');
    await page.evalJs(`document.getElementById('compareSwapBtn').click()`);
    await delay(50);
    const swappedSummary = await page.evalJs(`window.__WARNERD_WEB_API__.getUnitDbSummary()`);
    assert.strictEqual(swappedSummary.compareA, secondUnit.unitId);
    assert.strictEqual(swappedSummary.compareB, missileUnit.unitId);

    if (shotsDir) {
      await page.captureScreenshot(path.join(shotsDir, 'w105-desktop-1280x800-compare-real79.png'));
    }

    // Cross-module removed unit fail-safe check (vdt-diff-v1 §5.3)
    const removedJump = await page.evalJs(`window.__WARNERD_WEB_API__.jumpToUnitDb('Unit_Removed_NonExistent_999')`);
    assert.strictEqual(removedJump, false);
    const noticeAfterRemoved = await page.evalJs(`window.__WARNERD_WEB_API__.getNoticeText()`);
    assert(noticeAfterRemoved.length > 0 && !noticeAfterRemoved.includes('Unit_Removed_NonExistent_999'), 'Removed unit notice must be safe and sanitized');

    // Real 79-Division Deck Builder E2E (v1.1.0 + Plan B 0-Logistic UI Hard Guard):
    // 1) Add Infantry card (with explicit transport, 0 Logistic) -> Export disabled + red guard visible
    // 2) Jump to Logistics slot & add 1 Logistic card -> guard clears + Export unlocked -> canonical v1.1.0 code -> clear -> decode restore
    const targetDiv = realUnits.divisions.find(d =>
      d.slots.some(s => s.slot === 'Infantry' && s.pool.some(p => !p.withoutTransport && p.allowedTransports.length > 0 && p.quantityByVet.some(q => q > 0))) &&
      d.slots.some(s => s.slot === 'Logistic' && s.pool.some(p => p.quantityByVet.some(q => q > 0) && (p.withoutTransport || p.allowedTransports.length > 0)))
    );
    assert(targetDiv, 'Failed to find real division with both transport-required Infantry and Logistic pools');
    const targetInfSlot = targetDiv.slots.find(s => s.slot === 'Infantry');
    const targetInfPool = targetInfSlot.pool.find(p => !p.withoutTransport && p.allowedTransports.length > 0 && p.quantityByVet.some(q => q > 0));
    const targetLogSlot = targetDiv.slots.find(s => s.slot === 'Logistic');
    const targetLogPool = targetLogSlot.pool.find(p => p.quantityByVet.some(q => q > 0) && (p.withoutTransport || p.allowedTransports.length > 0));

    await page.evalJs(`window.__WARNERD_WEB_API__.jumpToDeckDivision(${JSON.stringify(targetDiv.divisionId)}, 'Infantry')`);
    await delay(100);

    // Clicking Add Card WITHOUT selecting transport MUST be rejected (no silent default transport)
    await page.evalJs(`(() => {
      const row = document.querySelector('[data-pool-unit-id=${JSON.stringify(targetInfPool.unitId)}]');
      row.querySelector('button[data-action="deck-add-card"]').click();
    })()`);
    await delay(60);
    assert.strictEqual(await page.evalJs(`window.__WARNERD_WEB_API__.getDeckSummary().totalCards`), 0, 'Builder MUST reject adding transport-required unit without explicit transport');

    // Select an explicit allowed transport and add Infantry card (deck now has 1 Infantry, 0 Logistic)
    const chosenInfTrId = targetInfPool.allowedTransports[0].transportId;
    await page.evalJs(`(() => {
      const row = document.querySelector('[data-pool-unit-id=${JSON.stringify(targetInfPool.unitId)}]');
      const sels = row.querySelectorAll('select');
      sels[1].value = ${JSON.stringify(chosenInfTrId)};
      row.querySelector('button[data-action="deck-add-card"]').click();
    })()`);
    await delay(80);
    const afterInfAdd = await page.evalJs(`window.__WARNERD_WEB_API__.getDeckSummary()`);
    assert.strictEqual(afterInfAdd.totalCards, 1);
    assert.strictEqual(afterInfAdd.logisticCards, 0);
    assert.strictEqual(afterInfAdd.canExport, false);
    assert(afterInfAdd.usedAP > 0 && afterInfAdd.maxAP === targetDiv.maxAP);

    // Verify 0-Logistic UI Hard Guard: export button disabled & red alert banner visible (with Go-to-Logistics button)
    const zeroLogGuardState = await page.evalJs(`(() => {
      const btn = document.getElementById('deckExportBtn');
      const guard = document.getElementById('deckLogisticGuard');
      const gotoBtn = document.getElementById('deckGotoLogisticBtn');
      return {
        exportDisabled: Boolean(btn && btn.disabled),
        guardVisible: Boolean(guard && guard.offsetWidth > 0 && guard.offsetHeight > 0),
        guardRole: guard ? guard.getAttribute('role') : null,
        guardText: guard ? guard.textContent : '',
        hasGotoLogistic: Boolean(gotoBtn)
      };
    })()`);
    assert.strictEqual(zeroLogGuardState.exportDisabled, true, 'Export button MUST be disabled when Logistic card count is 0');
    assert.strictEqual(zeroLogGuardState.guardVisible, true, 'Red 0-Logistic guard banner MUST be visible when Logistic count is 0');
    assert.strictEqual(zeroLogGuardState.guardRole, 'alert');
    assert(zeroLogGuardState.guardText.includes('Logistic'), '0-Logistic guard banner must explain WARNO Logistic requirement');
    assert.strictEqual(zeroLogGuardState.hasGotoLogistic, true, 'Go-to-Logistics quick button must appear when viewing non-Logistic slot');

    if (shotsDir) {
      await page.captureScreenshot(path.join(shotsDir, 'w106b-desktop-1280x800-deck-0-logistic-blocked.png'));
    }

    // Verify bilingual (en-US) guard rendering and defensive export guard (even if disabled attribute is stripped)
    await page.evalJs(`document.querySelector('#langGroup button[data-lang="en-US"]').click()`);
    await delay(50);
    const enGuardText = await page.evalJs(`document.getElementById('deckLogisticGuard').textContent`);
    assert(enGuardText.includes('WARNO requires at least 1 card in the Logistics'), 'English 0-Logistic guard text missing: ' + enGuardText);
    await page.evalJs(`document.querySelector('#langGroup button[data-lang="zh-CN"]').click()`);
    await delay(50);

    const defensiveBlock = await page.evalJs(`(() => {
      const btn = document.getElementById('deckExportBtn');
      btn.disabled = false;
      btn.click();
      return {
        codeVal: document.getElementById('deckCodeInput').value,
        feedback: document.getElementById('deckFeedback').textContent
      };
    })()`);
    assert.strictEqual(defensiveBlock.codeVal, '', 'Defensive export guard MUST prevent 0-Logistic export even when disabled is bypassed');
    assert(defensiveBlock.feedback.includes('后勤') || defensiveBlock.feedback.includes('Logistic'), 'Defensive export guard must display clear feedback');

    // Jump to Logistic slot via guard button and add 1 Logistic card -> guard clears & export unlocks
    await page.evalJs(`document.getElementById('deckGotoLogisticBtn').click()`);
    await delay(80);
    const chosenLogTrId = targetLogPool.withoutTransport ? '' : targetLogPool.allowedTransports[0].transportId;
    await page.evalJs(`(() => {
      const row = document.querySelector('[data-pool-unit-id=${JSON.stringify(targetLogPool.unitId)}]');
      const sels = row.querySelectorAll('select');
      if (${JSON.stringify(chosenLogTrId)}) sels[1].value = ${JSON.stringify(chosenLogTrId)};
      row.querySelector('button[data-action="deck-add-card"]').click();
    })()`);
    await delay(80);

    const afterLogAdd = await page.evalJs(`window.__WARNERD_WEB_API__.getDeckSummary()`);
    assert.strictEqual(afterLogAdd.totalCards, 2);
    assert.strictEqual(afterLogAdd.logisticCards, 1);
    assert.strictEqual(afterLogAdd.canExport, true);
    assert(afterLogAdd.usedAP > afterInfAdd.usedAP);

    const unlockedState = await page.evalJs(`({
      exportDisabled: Boolean(document.getElementById('deckExportBtn').disabled),
      guardPresent: Boolean(document.getElementById('deckLogisticGuard'))
    })`);
    assert.strictEqual(unlockedState.exportDisabled, false, 'Export button MUST unlock after adding >= 1 Logistic card');
    assert.strictEqual(unlockedState.guardPresent, false, '0-Logistic guard banner MUST vanish after adding >= 1 Logistic card');

    await page.evalJs(`document.getElementById('deckExportBtn').click()`);
    await delay(80);
    const exportedCode = await page.evalJs(`document.getElementById('deckCodeInput').value`);
    assert(exportedCode && exportedCode.length >= 16, 'Expected non-empty exported v1.1.0 deck code');

    // Verify exported code independently with v1.1.0 DeckCodec (global 13-bit UnitBits, 6-bit trailer, 8-bit align)
    const decodedExport = DeckCodec.decode(exportedCode, realCtx);
    assert.strictEqual(decodedExport.divisionId, targetDiv.divisionId);
    assert.strictEqual(decodedExport.numberCards, 2);
    assert.strictEqual(decodedExport.unitBits, realCtx.defaultUnitBits);

    if (shotsDir) {
      await page.captureScreenshot(path.join(shotsDir, 'w106b-desktop-1280x800-deck-unlocked-exported.png'));
    }

    await page.evalJs(`document.getElementById('deckClearBtn').click()`);
    await delay(60);
    assert.strictEqual(await page.evalJs(`window.__WARNERD_WEB_API__.getDeckSummary().totalCards`), 0);
    assert.strictEqual(await page.evalJs(`Boolean(document.getElementById('deckExportBtn').disabled && document.getElementById('deckLogisticGuard'))`), true, 'Clearing deck must re-engage 0-Logistic guard');

    await page.evalJs(`(() => {
      const inp = document.getElementById('deckCodeInput');
      inp.value = ${JSON.stringify(exportedCode)};
      document.getElementById('deckValidateBtn').click();
    })()`);
    await delay(100);
    const afterReimport = await page.evalJs(`window.__WARNERD_WEB_API__.getDeckSummary()`);
    assert.strictEqual(afterReimport.divisionId, targetDiv.divisionId);
    assert.strictEqual(afterReimport.totalCards, 2);
    assert.strictEqual(afterReimport.logisticCards, 1);
    assert.strictEqual(afterReimport.usedAP, afterLogAdd.usedAP);
    assert.strictEqual(await page.evalJs(`Boolean(!document.getElementById('deckExportBtn').disabled && !document.getElementById('deckLogisticGuard'))`), true, 'Re-importing deck with Logistics must unlock export');

    // Mobile 390x844 viewport screenshot on real 79-division Deck Builder & Compendium
    if (shotsDir) {
      await page.send('Emulation.setDeviceMetricsOverride', {
        width: 390, height: 844, deviceScaleFactor: 2, mobile: true
      });
      await delay(80);
      await page.captureScreenshot(path.join(shotsDir, 'w106b-mobile-390x844-deck-unlocked.png'));
      // Remove the Logistic card on mobile to also verify mobile 0-Logistic red guard layout
      await page.evalJs(`(() => {
        const rmBtns = document.querySelectorAll('button[data-action="deck-remove-card"]');
        if (rmBtns.length > 0) rmBtns[rmBtns.length - 1].click();
      })()`);
      await delay(80);
      assert.strictEqual(await page.evalJs(`Boolean(document.getElementById('deckExportBtn').disabled && document.getElementById('deckLogisticGuard'))`), true, 'Removing last Logistic card must immediately re-engage 0-Logistic guard');
      await page.captureScreenshot(path.join(shotsDir, 'w106b-mobile-390x844-deck-0-logistic-blocked.png'));
      await page.evalJs(`window.__WARNERD_WEB_API__.jumpToUnitDb(${JSON.stringify(missileUnit.unitId)})`);
      await delay(100);
      await page.captureScreenshot(path.join(shotsDir, 'w105-mobile-390x844-compendium-real79.png'));
    }

    const audit = await page.evalJs(`({
      cspViolations: window.__cspViolations.length,
      svgCount: document.querySelectorAll('svg').length,
      brokenImgs: Array.from(document.querySelectorAll('img')).filter(i => !i.complete || i.naturalWidth === 0).length
    })`);
    const extReqs = page.networkEvents.filter(r => !r.url.startsWith(serverInfo.origin) && !r.url.startsWith('about:'));
    assert.strictEqual(audit.cspViolations, 0, 'Real 79-div E2E triggered CSP violations');
    assert.strictEqual(audit.svgCount, 0, 'Inline <svg> detected');
    assert.strictEqual(audit.brokenImgs, 0, 'Broken static images detected');
    assert.strictEqual(page.consoleErrors.length, 0, 'Console errors: ' + JSON.stringify(page.consoleErrors));
    assert.strictEqual(page.exceptions.length, 0, 'Uncaught exceptions: ' + JSON.stringify(page.exceptions));
    assert.strictEqual(extReqs.length, 0, 'External requests detected');

    checks.push('[PASS] Real 79-div / 3,241-unit E2E (17 FOB / 434 transport filters, 4-way armor + 23 ammo + 9 missile detail, head-to-head compare, 0-Logistic UI hard block -> +1 Logistic unlock -> v1.1.0 encode/decode round-trip, 0 CSP/console/external errors)');
  } finally {
    await page.close();
  }
  return checks;
}

// =========================================================================
// GATE 4: 9-Class XSS Across New UnitDB/Compare/Deck Sinks + Strict CSP Neg (incl. img-src data:)
// =========================================================================

function buildXssUnitDbBundle(outDir) {
  const policyJsonSha = sha256Hex(Buffer.from('xss-policy-json', 'utf8'));
  const policyZhSha = sha256Hex(Buffer.from('xss-policy-zh', 'utf8'));
  const policyEnSha = sha256Hex(Buffer.from('xss-policy-en', 'utf8'));
  const common = {
    schemaVersion: '1.0.0',
    audience: 'public',
    policyVersion: 'public-visibility-policy-v1',
    publicPolicyJsonSha256: policyJsonSha,
    publicPolicyZhSha256: policyZhSha,
    publicPolicyEnSha256: policyEnSha,
    datasetVersion: 'xss-unitdb-001'
  };

  const dlcs = Array.from({ length: 16 }, (_, i) => ({
    dlcId: 'DLC_XSS_' + String(i + 1).padStart(2, '0'),
    names: { zh: '拓展 ' + XSS_PAYLOADS[i % 9], en: 'DLC ' + XSS_PAYLOADS[i % 9] }
  }));

  const units = XSS_PAYLOADS.map((p, idx) => ({
    unitId: 'Unit_XSS_DB_' + idx,
    names: { zh: '百科单位 ' + p, en: 'DB Unit ' + p },
    country: 'C' + idx + '_' + p,
    coalition: idx % 3 === 0 ? 'NATO' : (idx % 3 === 1 ? 'PACT' : 'UNKNOWN'),
    slot: idx === 0 ? 'Logistic' : 'Infantry',
    dlcIds: [dlcs[idx].dlcId],
    isTransportOnly: idx === 8,
    isBuilding: idx === 0,
    attributes: {
      armorFront: { family: 'Fam_' + p, index: 10 + idx },
      armorSides: { family: 'Side_' + p, index: 5 },
      armorRear: { family: 'Rear_' + p, index: 2 },
      armorTop: { family: 'Top_' + p, index: 1 },
      era: idx % 2 === 0,
      aaRadar: idx % 2 === 1,
      bombMode: 'Mode_' + p,
      price: 50 + idx * 10,
      hp: 10, speed: 60, roadSpeed: 80, fuelCapacity: 400, fuelMoveDuration: 500,
      concealment: 1, deployTime: 0, packTime: 0, supplyCapacity: 0, dangerousness: 20, ecm: 0,
      visionStandard: 1500, visionLow: 1500, visionHigh: 1500,
      opticStandard: 100, opticLow: 100, opticHigh: 100, opticAntiRadar: null,
      altGRU: null, planeSpeed: null, agilityGRU: null, flyAltGRU: null, nearGroundAltGRU: null, bombDist: null, bombTime: null
    },
    specialties: ['Spec_' + p],
    skills: ['Skill_' + p],
    experienceProfileId: 'XP_' + p,
    weapons: [{
      mountIndex: 0,
      weaponId: 'WPN_' + p,
      ammunitionId: 'AMMO_' + idx,
      missileId: idx === 1 ? 'MSL_0' : null,
      weaponCount: 1, salvoCount: 10, roundsPerSalvo: 2, totalRounds: 20,
      caliber: 'Cal_' + p, type: 'Type_' + p, traits: ['Trait_' + p],
      damageFamily: 'Dmg_' + p, damageFamilyIndex: idx === 0 ? null : idx,
      decayTableId: 'Decay_' + p, penetration: 12
    }]
  }));

  const ammoParams = {};
  for (const k of [
    'PhysicalDamages', 'SuppressDamages', 'Idling', 'Moving', 'MinimumRangeGRU', 'MaximumRangeGRU',
    'MinimumRangeHelicopterGRU', 'MaximumRangeHelicopterGRU', 'MinimumRangeAirplaneGRU', 'MaximumRangeAirplaneGRU',
    'MinimumRangeProjectileGRU', 'MaximumRangeProjectileGRU', 'TimeBetweenTwoShots', 'TimeBetweenTwoSalvos',
    'AimingTime', 'MaxSuccessiveHitCount', 'ShotsCountPerSalvo', 'RadiusSplashPhysicalDamagesGRU',
    'ProjectileSpeedGRU', 'SupplyCost', 'RadiusSplashSuppressDamagesGRU', 'DispersionAtMinRangeGRU', 'DispersionAtMaxRangeGRU'
  ]) {
    ammoParams[k] = 0;
  }
  const ammunition = XSS_PAYLOADS.map((_, idx) => ({ ammunitionId: 'AMMO_' + idx, parameters: ammoParams }));
  const missiles = [{
    missileId: 'MSL_0', defaultSpeed: 300, defaultAcceleration: 50, ascentSpeed: 200,
    ascentAcceleration: 40, terminalSpeed: 400, terminalAcceleration: 60,
    cruiseAltitude: 100, terminalStartDistance: 500, stressCapacity: 'high'
  }];

  const divisions = Array.from({ length: 79 }, (_, i) => {
    const p = XSS_PAYLOADS[i % 9];
    return {
      divisionId: 'DIV_XSS_' + String(i + 1).padStart(2, '0'),
      dlcId: dlcs[i % 16].dlcId,
      names: { zh: '师团 ' + i + ' ' + p, en: 'Div ' + i + ' ' + p },
      country: 'C' + (i % 9),
      coalition: i % 2 === 0 ? 'NATO' : 'PACT',
      maxAP: 50,
      slots: [{
        slot: 'Infantry',
        costs: [1, 1, 2, 2],
        pool: units.slice(1, 8).map(u => ({
          unitId: u.unitId,
          unitPrice: 60,
          maxCards: 2,
          baseQuantity: 6,
          xpMultipliers: [1, 0.75],
          quantityByVet: [6, 4],
          withoutTransport: true,
          allowedTransports: [{ transportId: units[8].unitId, transportPrice: 20 }]
        }))
      }]
    };
  });

  const codecMap = Object.assign({}, common, {
    specialCodes: { divisionCodeOffset: 0, unitCodeOffset: 1, noTransportCode: 0 },
    divisions: divisions.map((d, i) => ({ code: i + 1, divisionId: d.divisionId })),
    units: units.map((u, i) => ({ code: i + 1, unitId: u.unitId }))
  });
  const unitsDoc = Object.assign({}, common, { dlcs, divisions, units, ammunition, missiles });

  fs.mkdirSync(outDir, { recursive: true });
  const cBuf = Buffer.from(JSON.stringify(codecMap), 'utf8');
  const uBuf = Buffer.from(JSON.stringify(unitsDoc), 'utf8');
  fs.writeFileSync(path.join(outDir, 'codec-map.json'), cBuf);
  fs.writeFileSync(path.join(outDir, 'units.json'), uBuf);
  const manifest = Object.assign({}, common, {
    generatedAtUtc: '2026-12-25T00:00:00Z',
    files: [
      { path: 'codec-map.json', sizeBytes: cBuf.byteLength, sha256: sha256Hex(cBuf) },
      { path: 'units.json', sizeBytes: uBuf.byteLength, sha256: sha256Hex(uBuf) }
    ],
    counts: {
      releasedDlcCount: 16, releasedDivisionCount: 79, dlcCount: 16, divisionCount: 79,
      unitCount: units.length, weaponMountCount: units.length, ammunitionCount: ammunition.length, missileCount: missiles.length
    }
  });
  fs.writeFileSync(path.join(outDir, 'manifest.json'), Buffer.from(JSON.stringify(manifest), 'utf8'));
}

async function runW105SecurityXssAndCspGates(cdp, serverInfo) {
  const checks = [];
  const page = await cdp.createIsolatedPage();
  try {
    await page.navigateAndWaitReady(serverInfo.origin + '/index.html?module=units-db&unitdbManifest=data/xss-unit-db/manifest.json&unit=' + encodeURIComponent(XSS_PAYLOADS[0]));
    await page.evalJs('window.__cspViolations = []; document.addEventListener("securitypolicyviolation", e => window.__cspViolations.push(e.violatedDirective));');
    await delay(150);

    // Traverse all 9 XSS units in detail + compare + search + deck builder + deck code error feedback
    for (let i = 0; i < 9; i++) {
      await page.evalJs(`window.__WARNERD_WEB_API__.jumpToUnitDb('Unit_XSS_DB_${i}')`);
      await delay(30);
    }
    await page.evalJs(`window.__WARNERD_WEB_API__.openCompare('Unit_XSS_DB_0', 'Unit_XSS_DB_1')`);
    await delay(60);

    // Search all 9 XSS payloads + regex metachars in Unit DB search input
    await page.evalJs(`document.querySelector('button[data-udb-sub="compendium"]').click()`);
    await delay(40);
    for (const payload of XSS_PAYLOADS.concat(['[(*+?^$'])) {
      await page.evalJs(`(() => {
        const inp = document.getElementById('udbSearchInput');
        inp.value = ${JSON.stringify(payload)};
        inp.dispatchEvent(new Event('input', { bubbles: true }));
      })()`);
    }
    await delay(180);

    // Open Deck Builder with XSS division/unit/transport names + feed all 9 XSS payloads into Deck Code input
    await page.evalJs(`window.__WARNERD_WEB_API__.jumpToDeckDivision('DIV_XSS_01', 'Infantry')`);
    await delay(80);
    await page.evalJs(`document.querySelector('button[data-action="deck-add-card"]').click()`);
    await delay(60);
    for (const payload of XSS_PAYLOADS) {
      await page.evalJs(`(() => {
        const inp = document.getElementById('deckCodeInput');
        inp.value = ${JSON.stringify(payload)};
        document.getElementById('deckValidateBtn').click();
      })()`);
      await delay(15);
    }

    const xssVerdict = await page.evalJs(`(() => {
      let inlineEvents = 0;
      for (const n of document.querySelectorAll('*')) {
        for (const a of n.attributes) {
          if (/^on/i.test(a.name)) inlineEvents++;
        }
      }
      const inlineScripts = Array.from(document.querySelectorAll('script')).filter(s => !s.src && s.type !== 'application/json').length;
      return {
        xssFlag: window.__xss,
        inlineEvents,
        inlineScripts,
        svgCount: document.querySelectorAll('svg').length,
        cspViolations: window.__cspViolations.length
      };
    })()`);

    assert.strictEqual(xssVerdict.xssFlag, undefined, 'XSS executed in UnitDB/Compare/Deck!');
    assert.strictEqual(xssVerdict.inlineEvents, 0);
    assert.strictEqual(xssVerdict.inlineScripts, 0);
    assert.strictEqual(xssVerdict.svgCount, 0);
    assert.strictEqual(xssVerdict.cspViolations, 0);
    assert.strictEqual(page.consoleErrors.length, 0);
    assert.strictEqual(page.exceptions.length, 0);
    checks.push('[PASS] 9-class XSS × all W1-05 sinks (Unit Compendium, 4-way armor/weapons/traits, Compare A vs B, 79-div Deck Builder, Deck Code input & error feedback): 0 execution, 0 on*, 0 CSP violations');

    // Negative CSP Probe including strict img-src 'self' blocking data: URI images
    serverInfo.pathOverrides.set('/__w105-csp-neg.js', {
      contentType: 'application/javascript; charset=utf-8',
      body: [
        '(async function(){',
        '  var viols = [];',
        '  document.addEventListener("securitypolicyviolation", function(e){ viols.push(e.effectiveDirective || e.violatedDirective || "csp"); });',
        '  var evalBlocked = false;',
        '  try { (0, eval)("1+1"); } catch (_e) { evalBlocked = true; }',
        '  var s = document.createElement("script"); s.textContent = "window.__inlineHit=1;"; document.head.appendChild(s);',
        '  var imgDataBlocked = await new Promise(function(resolve){',
        '    var img = new Image();',
        '    img.onload = function(){ resolve(false); };',
        '    img.onerror = function(){ resolve(true); };',
        '    img.src = "data:image/svg+xml,<svg xmlns=http://www.w3.org/2000/svg></svg>";',
        '  });',
        '  var extBlocked = false;',
        '  try { await fetch("https://example.invalid/w105"); } catch (_e) { extBlocked = true; }',
        '  await new Promise(function(r){ setTimeout(r, 150); });',
        '  window.__w105CspNeg = { evalBlocked: evalBlocked, inlineBlocked: window.__inlineHit === undefined, imgDataBlocked: imgDataBlocked, extBlocked: extBlocked, viols: viols };',
        '})();'
      ].join('\n')
    });

    const negRes = await page.evalJs(`(async () => {
      const tag = document.createElement('script');
      tag.src = '/__w105-csp-neg.js';
      document.head.appendChild(tag);
      const t0 = Date.now();
      while (!window.__w105CspNeg && Date.now() - t0 < 4000) await new Promise(r => setTimeout(r, 25));
      return window.__w105CspNeg;
    })()`);
    serverInfo.pathOverrides.delete('/__w105-csp-neg.js');

    assert(negRes && negRes.evalBlocked && negRes.inlineBlocked && negRes.imgDataBlocked && negRes.extBlocked, 'CSP negative probe failed: ' + JSON.stringify(negRes));
    assert(negRes.viols.length >= 4, 'Expected >=4 CSP violations (eval + inline + img data: + external fetch), got ' + JSON.stringify(negRes.viols));
    checks.push('[PASS] Strict production CSP negative self-test (eval + inline <script> + img-src data: + external fetch ALL blocked; ' + negRes.viols.length + ' violations)');
  } finally {
    await page.close();
  }
  return checks;
}

// =========================================================================
// GATE 5: W1-04 (9 Metrics) + W1-05 (5 CDP Tracing Metrics) Mobile Perf Gate
// =========================================================================

async function runW105MobilePerfGate(cdp, serverInfo) {
  const WARMUP_RUNS = 1;
  const MEASURED_RUNS = 5;

  // 5A. Local Gzip + 4x CPU (W1-04 9 metrics + W1-05 cold Long Task/TBT + 3s scroll FPS/drop/freeze + interaction Long Task/count)
  const localSamples = [];
  for (let runIdx = 0; runIdx < WARMUP_RUNS + MEASURED_RUNS; runIdx++) {
    const isWarmup = runIdx < WARMUP_RUNS;
    const page = await cdp.createIsolatedPage();
    try {
      await page.send('Emulation.setDeviceMetricsOverride', {
        width: 390, height: 844, deviceScaleFactor: 2, mobile: true, screenWidth: 390, screenHeight: 844
      });
      await page.send('Emulation.setTouchEmulationEnabled', { enabled: true });
      await page.send('Emulation.setCPUThrottlingRate', { rate: 4 });
      await page.send('Network.setCacheDisabled', { cacheDisabled: true });

      // Inject earliest PerformanceObserver('longtask') for cross-checking CDP Tracing
      await page.send('Page.addScriptToEvaluateOnNewDocument', {
        source: `
          window.__ltEntries = [];
          try {
            new PerformanceObserver(list => {
              for (const e of list.getEntries()) window.__ltEntries.push({ start: e.startTime, dur: e.duration });
            }).observe({ type: 'longtask', buffered: true });
          } catch (_e) {}
        `
      });

      // Cold start with CDP Tracing
      await page.startTracing();
      const navStart = Date.now();
      await page.navigateAndWaitReady(serverInfo.origin + '/index.html');
      const coldTtiMs = Date.now() - navStart;
      const coldTrace = await page.stopTracing();
      const mainFrameId = await page.getMainFrameId();

      const coldTraceLt = analyzeTraceLongTasks(coldTrace, mainFrameId);
      const coldPoLt = await page.evalJs(`(() => {
        const list = window.__ltEntries || [];
        const maxMs = list.length ? Math.max(...list.map(e => e.dur)) : 0;
        const tbt = list.reduce((a, e) => a + Math.max(0, e.dur - 50), 0);
        return { count: list.length, maxMs, tbt };
      })()`);
      const coldMaxLongTaskMs = round2(Math.max(coldTraceLt.maxLongTaskMs, coldPoLt.maxMs));
      const coldTbtMs = round2(Math.max(coldTraceLt.tbtMs, coldPoLt.tbt));

      const jsonReqs = page.networkEvents.filter(r => r.url.endsWith('.json'));
      const detailShardReqs = jsonReqs.filter(r => /\/(units|divisions)\/|units-index\.json|weapons\.json|global-mechanics\.json/.test(r.url));
      const firstScreenGzipKB = round2(jsonReqs.reduce((a, r) => a + (r.encodedDataLength || 0), 0) / 1024);
      const tldrDomNodes = await page.evalJs('document.getElementsByTagName("*").length');

      // Switch to 750-unit virtual list
      await page.evalJs(`document.querySelector('button[data-tab="units"]').click()`);
      await page.evalJs(`new Promise((resolve, reject) => {
        const t0 = performance.now();
        function check() {
          if (document.getElementById('unitsViewport')) return resolve(true);
          if (performance.now() - t0 > 5000) return reject(new Error('unitsViewport timeout'));
          requestAnimationFrame(check);
        }
        check();
      })`);

      // W1-05 Metric: 3-second continuous smooth scroll of 750-unit list (FPS >= 45, >50ms drop <= 5%, 0 freeze >100ms) + interaction tracing
      await page.evalJs('window.__ltEntries = [];');
      await page.startTracing();
      const scrollStats = await page.evalJs(`new Promise(resolve => {
        const vp = document.getElementById('unitsViewport');
        const maxScroll = Math.max(1, vp.scrollHeight - vp.clientHeight);
        const durationMs = 3000;
        const speedPxPerSec = 1800;
        let dir = 1;
        let startTs = 0;
        let prevTs = 0;
        const dts = [];

        function step(ts) {
          if (!startTs) {
            startTs = ts;
            prevTs = ts;
            requestAnimationFrame(step);
            return;
          }
          const dt = ts - prevTs;
          prevTs = ts;
          dts.push(dt);

          let nextTop = vp.scrollTop + dir * speedPxPerSec * (dt / 1000);
          if (nextTop >= maxScroll) { nextTop = maxScroll; dir = -1; }
          else if (nextTop <= 0) { nextTop = 0; dir = 1; }
          vp.scrollTop = nextTop;

          if (ts - startTs < durationMs) {
            requestAnimationFrame(step);
          } else {
            const elapsed = ts - startTs;
            const dropped = dts.filter(d => d > 50).length;
            const freeze = dts.filter(d => d > 100).length;
            resolve({
              frames: dts.length,
              elapsedMs: elapsed,
              avgFps: dts.length / (elapsed / 1000),
              droppedPct: dts.length ? (dropped * 100 / dts.length) : 0,
              freezeCount: freeze,
              maxFrameMs: dts.length ? Math.max(...dts) : 0
            });
          }
        }
        requestAnimationFrame(step);
      })`);
      const scrollTrace = await page.stopTracing();
      const scrollTraceLt = analyzeTraceLongTasks(scrollTrace, mainFrameId);
      const scrollPoLt = await page.evalJs(`(() => {
        const list = window.__ltEntries || [];
        return { count: list.length, maxMs: list.length ? Math.max(...list.map(e => e.dur)) : 0 };
      })()`);
      const scrollInteractionMaxLt = Math.max(scrollTraceLt.maxLongTaskMs, scrollPoLt.maxMs);
      const scrollInteractionLtCount = Math.max(scrollTraceLt.count, scrollPoLt.count);

      // Single interaction 2: Expand tail unit (#750) cold click (W1-04 cold skeleton + detail + W1-05 interaction Long Task)
      await page.evalJs('window.__ltEntries = [];');
      await page.startTracing();
      const coldClick = await page.evalJs(`(async () => {
        window.__WARNERD_WEB_API__.scrollUnitsToBottom();
        await new Promise(r => requestAnimationFrame(r));
        const btn = document.querySelector('button[data-unit-id="Unit_Syn_0750"]');
        const t0 = performance.now();
        btn.click();
        const hasSkeleton = Boolean(document.querySelector('[data-unit-detail-for="Unit_Syn_0750"] [data-skeleton="1"]'));
        const skeletonMs = performance.now() - t0;
        const detailMs = await new Promise((resolve, reject) => {
          const check = () => {
            if (document.querySelector('[data-unit-detail-for="Unit_Syn_0750"][data-detail-ready="1"]')) return resolve(performance.now() - t0);
            if (performance.now() - t0 > 5000) return reject(new Error('cold detail timeout'));
            requestAnimationFrame(check);
          };
          requestAnimationFrame(check);
        });
        return { hasSkeleton, skeletonMs, detailMs, unitsDomNodes: document.getElementsByTagName('*').length };
      })()`);
      const expandTrace = await page.stopTracing();
      const expandTraceLt = analyzeTraceLongTasks(expandTrace, mainFrameId);
      const expandPoLt = await page.evalJs(`(() => {
        const list = window.__ltEntries || [];
        return { count: list.length, maxMs: list.length ? Math.max(...list.map(e => e.dur)) : 0 };
      })()`);
      const expandMaxLt = Math.max(expandTraceLt.maxLongTaskMs, expandPoLt.maxMs);
      const expandLtCount = Math.max(expandTraceLt.count, expandPoLt.count);
      assert.strictEqual(coldClick.hasSkeleton, true);

      // Warm click tail (#750)
      const warmClickMs = await page.evalJs(`(async () => {
        document.querySelector('button[data-unit-id="Unit_Syn_0750"]').click();
        await new Promise(r => requestAnimationFrame(r));
        const t0 = performance.now();
        document.querySelector('button[data-unit-id="Unit_Syn_0750"]').click();
        return await new Promise((resolve, reject) => {
          const check = () => {
            if (document.querySelector('[data-unit-detail-for="Unit_Syn_0750"][data-detail-ready="1"]')) return resolve(performance.now() - t0);
            if (performance.now() - t0 > 2000) return reject(new Error('warm detail timeout'));
            requestAnimationFrame(check);
          };
          requestAnimationFrame(check);
        });
      })()`);

      // 5-perspective switch
      const fiveTabMaxMs = await page.evalJs(`(async () => {
        const tabs = ['divisions', 'weapons', 'mechanics', 'tldr', 'units'];
        const times = [];
        for (const tab of tabs) {
          const t0 = performance.now();
          document.querySelector('button[data-tab="' + tab + '"]').click();
          await new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)));
          while (document.querySelector('#mainContent > .skeleton-box')) {
            await new Promise(r => requestAnimationFrame(r));
          }
          times.push(performance.now() - t0);
        }
        return Math.max(...times);
      })()`);

      // Single interaction 3: Filter 750 -> 1 (with tracing)
      await page.evalJs('window.__ltEntries = [];');
      await page.startTracing();
      const filterRes = await page.evalJs(`(async () => {
        const debounceMs = window.__WARNERD_WEB_API__.getSearchDebounceMs();
        const inp = document.getElementById('searchInput');
        const t0 = performance.now();
        inp.value = 'Unit_Syn_0750';
        inp.dispatchEvent(new Event('input', { bubbles: true }));
        const tDone = await new Promise((resolve, reject) => {
          const check = () => {
            if (window.__WARNERD_WEB_API__.getSessionSummary().filteredUnitsCount === 1) return resolve(performance.now());
            if (performance.now() - t0 > 2000) return reject(new Error('filter timeout'));
            requestAnimationFrame(check);
          };
          requestAnimationFrame(check);
        });
        return { debounceMs, redraw750to1Ms: Math.max(0, (tDone - t0) - debounceMs) };
      })()`);
      const filterTrace = await page.stopTracing();
      const filterTraceLt = analyzeTraceLongTasks(filterTrace, mainFrameId);
      const filterPoLt = await page.evalJs(`(() => {
        const list = window.__ltEntries || [];
        return { count: list.length, maxMs: list.length ? Math.max(...list.map(e => e.dur)) : 0 };
      })()`);
      const filterMaxLt = Math.max(filterTraceLt.maxLongTaskMs, filterPoLt.maxMs);
      const filterLtCount = Math.max(filterTraceLt.count, filterPoLt.count);

      // Single interaction 4: Clear filter 1 -> 750 (with tracing)
      await page.evalJs('window.__ltEntries = [];');
      await page.startTracing();
      const clearRes = await page.evalJs(`(async () => {
        const t0 = performance.now();
        document.getElementById('searchClearBtn').click();
        const tDone = await new Promise((resolve, reject) => {
          const check = () => {
            if (window.__WARNERD_WEB_API__.getSessionSummary().filteredUnitsCount === 750) return resolve(performance.now());
            if (performance.now() - t0 > 2000) return reject(new Error('clear timeout'));
            requestAnimationFrame(check);
          };
          requestAnimationFrame(check);
        });
        return { redraw1to750Ms: tDone - t0 };
      })()`);
      const clearTrace = await page.stopTracing();
      const clearTraceLt = analyzeTraceLongTasks(clearTrace, mainFrameId);
      const clearPoLt = await page.evalJs(`(() => {
        const list = window.__ltEntries || [];
        return { count: list.length, maxMs: list.length ? Math.max(...list.map(e => e.dur)) : 0 };
      })()`);
      const clearMaxLt = Math.max(clearTraceLt.maxLongTaskMs, clearPoLt.maxMs);
      const clearLtCount = Math.max(clearTraceLt.count, clearPoLt.count);

      const interactionMaxLongTaskMs = round2(Math.max(scrollInteractionMaxLt, expandMaxLt, filterMaxLt, clearMaxLt));
      const interactionMaxLongTaskCount = Math.max(scrollInteractionLtCount, expandLtCount, filterLtCount, clearLtCount);

      if (!isWarmup) {
        localSamples.push({
          firstScreenJsonCount: jsonReqs.length,
          firstScreenDetailCount: detailShardReqs.length,
          firstScreenGzipKB,
          coldTtiMs: round2(coldTtiMs),
          warmClickDetailMs: round2(warmClickMs),
          coldClickSkeletonMs: round2(coldClick.skeletonMs),
          coldClickDetailMs: round2(coldClick.detailMs),
          fiveTabSwitchMaxMs: round2(fiveTabMaxMs),
          redraw750to1Ms: round2(filterRes.redraw750to1Ms),
          redraw1to750Ms: round2(clearRes.redraw1to750Ms),
          tldrDomNodes,
          unitsDomNodes: coldClick.unitsDomNodes,
          scrollAvgFps: round2(scrollStats.avgFps),
          scrollDroppedPct: round2(scrollStats.droppedPct),
          scrollFreezeCount: scrollStats.freezeCount,
          coldMaxLongTaskMs,
          coldTbtMs,
          interactionMaxLongTaskMs,
          interactionMaxLongTaskCount
        });
      }
    } finally {
      await page.close();
    }
  }

  // 5B. Fast 3G (1.6 Mbps / 750 Kbps / 150 ms RTT) + 4x CPU Cold Start TTI (1 warmup + 5 cold BrowserContexts)
  const fast3gSamples = [];
  for (let runIdx = 0; runIdx < WARMUP_RUNS + MEASURED_RUNS; runIdx++) {
    const isWarmup = runIdx < WARMUP_RUNS;
    const page = await cdp.createIsolatedPage();
    try {
      await page.send('Emulation.setDeviceMetricsOverride', {
        width: 390, height: 844, deviceScaleFactor: 2, mobile: true, screenWidth: 390, screenHeight: 844
      });
      await page.send('Emulation.setTouchEmulationEnabled', { enabled: true });
      await page.send('Emulation.setCPUThrottlingRate', { rate: 4 });
      await page.send('Network.setCacheDisabled', { cacheDisabled: true });
      await page.send('Network.emulateNetworkConditions', {
        offline: false,
        latency: 150,
        downloadThroughput: 200000, // 1.6 Mbps
        uploadThroughput: 93750     // 750 Kbps
      });

      const navStart = Date.now();
      await page.navigateAndWaitReady(serverInfo.origin + '/index.html');
      const ttiMs = round2(Date.now() - navStart);
      if (!isWarmup) fast3gSamples.push(ttiMs);
    } finally {
      await page.close();
    }
  }

  const combinedSamples = localSamples.map((s, idx) => Object.assign({}, s, { fast3gColdTtiMs: fast3gSamples[idx] }));

  // Gate specifications (web-security-v1 §7.1 & §7.2: P50 <= gate && P95 <= 1.35 * gate; FPS lower-bound gate)
  const specs = [
    // W1-04 9 mandatory metrics
    { key: 'firstScreenJsonCount', label: '[W1-04] First-screen JSON requests', unit: 'req', mode: 'lte', gate: 2, p95Mult: 1.0 },
    { key: 'firstScreenDetailCount', label: '[W1-04] First-screen detail shards', unit: 'req', mode: 'lte', gate: 0, p95Mult: 1.0 },
    { key: 'firstScreenGzipKB', label: '[W1-04] First-screen JSON Gzip', unit: 'KB', mode: 'lte', gate: 45, p95Mult: 1.0 },
    { key: 'coldTtiMs', label: '[W1-04] Cold TTI (local Gzip + 4x CPU)', unit: 'ms', mode: 'lte', gate: 800, p95Mult: 1.35 },
    { key: 'warmClickDetailMs', label: '[W1-04] 750-unit warm click tail (#750)', unit: 'ms', mode: 'lte', gate: 150, p95Mult: 1.35 },
    { key: 'coldClickSkeletonMs', label: '[W1-04] 750-unit cold click skeleton', unit: 'ms', mode: 'lte', gate: 50, p95Mult: 1.35 },
    { key: 'coldClickDetailMs', label: '[W1-04] 750-unit cold click detail (#750)', unit: 'ms', mode: 'lte', gate: 350, p95Mult: 1.35 },
    { key: 'fiveTabSwitchMaxMs', label: '[W1-04] 5-perspective switch (max)', unit: 'ms', mode: 'lte', gate: 200, p95Mult: 1.35 },
    { key: 'redraw750to1Ms', label: '[W1-04] Filter redraw 750->1 (post-debounce)', unit: 'ms', mode: 'lte', gate: 150, p95Mult: 1.35 },
    { key: 'redraw1to750Ms', label: '[W1-04] Filter redraw 1->750 (clear)', unit: 'ms', mode: 'lte', gate: 150, p95Mult: 1.35 },
    { key: 'tldrDomNodes', label: '[W1-04] TLDR DOM nodes', unit: 'nodes', mode: 'lte', gate: 1200, p95Mult: 1.0 },
    { key: 'unitsDomNodes', label: '[W1-04] 750-unit + expanded DOM nodes', unit: 'nodes', mode: 'lte', gate: 2500, p95Mult: 1.0 },
    // W1-05 5 mandatory CDP Tracing metrics
    { key: 'fast3gColdTtiMs', label: '[W1-05] Cold TTI (Fast 3G + 4x CPU)', unit: 'ms', mode: 'lte', gate: 2200, p95Mult: 1.35 },
    { key: 'scrollAvgFps', label: '[W1-05] 750-unit 3s scroll avg FPS', unit: 'FPS', mode: 'gte', gate: 45, p95Mult: 1.0 },
    { key: 'scrollDroppedPct', label: '[W1-05] 3s scroll dropped frames (>50ms)', unit: '%', mode: 'lte', gate: 5, p95Mult: 1.35 },
    { key: 'scrollFreezeCount', label: '[W1-05] 3s scroll freeze frames (>100ms)', unit: 'frames', mode: 'lte', gate: 0, p95Mult: 1.0 },
    { key: 'coldMaxLongTaskMs', label: '[W1-05] Cold start max Long Task (>50ms)', unit: 'ms', mode: 'lte', gate: 200, p95Mult: 1.35 },
    { key: 'coldTbtMs', label: '[W1-05] Cold start TBT', unit: 'ms', mode: 'lte', gate: 300, p95Mult: 1.35 },
    { key: 'interactionMaxLongTaskMs', label: '[W1-05] Single interaction max Long Task', unit: 'ms', mode: 'lte', gate: 150, p95Mult: 1.35 },
    { key: 'interactionMaxLongTaskCount', label: '[W1-05] Single interaction Long Task count', unit: 'tasks', mode: 'lte', gate: 2, p95Mult: 1.0 }
  ];

  const summary = [];
  let allPassed = true;
  for (const sp of specs) {
    const raw = combinedSamples.map(s => s[sp.key]);
    const p50 = round2(percentile(raw, 50));
    const p95 = sp.mode === 'gte' ? round2(percentile(raw, 5)) : round2(percentile(raw, 95));
    let pass;
    let gateText;
    if (sp.mode === 'gte') {
      const minFloor = round2(sp.gate / 1.35);
      pass = p50 >= sp.gate && p95 >= minFloor;
      gateText = '>= ' + sp.gate + ' (P05 >= ' + minFloor + ')';
    } else {
      const p95Limit = round2(sp.gate * sp.p95Mult);
      pass = p50 <= sp.gate && p95 <= p95Limit;
      gateText = '<= ' + sp.gate + ' / <= ' + p95Limit;
    }
    if (!pass) allPassed = false;
    summary.push({
      label: sp.label,
      unit: sp.unit,
      raw,
      p50,
      p95,
      gateText,
      pass
    });
  }

  return { summary, allPassed };
}

// =========================================================================
// MAIN RUNNER
// =========================================================================

async function main() {
  const args = parseArgs(process.argv);
  assert(
    args.realBundleDir && fs.existsSync(path.join(args.realBundleDir, 'units.json')),
    'Real 79-division public bundle not found. Run dev/tools/public-export/run-public-export-verify.bat or pass --real-bundle <dir>.'
  );

  const realManifest = JSON.parse(fs.readFileSync(path.join(args.realBundleDir, 'manifest.json'), 'utf8'));
  const realUnits = JSON.parse(fs.readFileSync(path.join(args.realBundleDir, 'units.json'), 'utf8'));
  const realCodecMap = JSON.parse(fs.readFileSync(path.join(args.realBundleDir, 'codec-map.json'), 'utf8'));

  const tempRoot = fs.mkdtempSync(path.join(os.tmpdir(), 'warnerd-w105-'));
  const tempDataDir = path.join(tempRoot, 'data');
  const xssUnitDbDir = path.join(tempDataDir, 'xss-unit-db');
  const chromeProfileDir = path.join(tempRoot, 'chrome-profile');
  fs.mkdirSync(chromeProfileDir, { recursive: true });

  let serverInfo = null;
  let cdp = null;

  try {
    console.log('=== W1-05 Full Security, Real 79-Division E2E & Mobile CDP Tracing Gate Suite Start ===');
    console.log('Environment: Node ' + process.version + ' | Chrome Headless CDP + Tracing | 390x844 @2x | 4x CPU | CacheDisabled=true');

    // GATE 1: Static Hygiene
    console.log(runStaticHygieneAudit());

    // Generate clean fictional 79-div / 750-unit VDT benchmark + XSS UnitDB fixture
    generateAllBenchmarks(tempDataDir);
    buildXssUnitDbBundle(xssUnitDbDir);

    // GATE 2: DeckCodec v3 12-Class Negative Matrix + Real 79-div & 24-bit Boundary Vectors
    const codecChecks = runDeckCodecFullMatrix(realUnits, realCodecMap, realManifest);
    for (const line of codecChecks) console.log(line);

    // Start local 127.0.0.1 Gzip + Strict Production CSP server mounting:
    //  /data/unit-db/     -> Real 79-div / 3,241-unit public bundle (from ignored dev/out/runs)
    //  /data/xss-unit-db/ -> 9-class XSS UnitDB fixture
    //  /data/vdt/         -> Clean fictional 79-div / 750-unit VDT benchmark
    serverInfo = await startStaticServer(WEB_ROOT, [
      ['/data/unit-db/', args.realBundleDir],
      ['/data/xss-unit-db/', xssUnitDbDir],
      ['/data/vdt/', path.join(tempDataDir, 'vdt')]
    ]);
    console.log('[INFO] Local Gzip + Strict Production CSP server listening at ' + serverInfo.origin);

    // Node Bridge verification against real 79-division public bundle
    const bHttp = BridgeLib.createBridge({
      window: {},
      document: { getElementById: () => null },
      location: { protocol: 'http:', href: serverInfo.origin + '/index.html', origin: serverInfo.origin }
    });
    const udbLoad = await bHttp.loadPublicUnitDbBundle('manifest.json', serverInfo.origin + '/data/unit-db/');
    assert.strictEqual(udbLoad.ok, true, 'Real 79-div bundle failed Bridge SHA-256 & policy verification');
    assert.strictEqual(bHttp.isDeckCodecBound(), true);
    console.log('[PASS] Bridge loadPublicUnitDbBundle verified real 79-div bundle (divisions=79, units=' + udbLoad.data.units.units.length + ', DeckCodec auto-bound)');

    // Launch Chrome Headless CDP
    cdp = await launchChromeCdp(chromeProfileDir);

    // GATE 3: Real 79-Division / 3,241-Unit Browser E2E + Key Desktop/Mobile Screenshots
    const realE2EChecks = await runReal79BrowserE2E(cdp, serverInfo, realUnits, realCodecMap, realManifest, args.shotsDir);
    for (const line of realE2EChecks) console.log(line);

    // GATE 4: 9-Class XSS across W1-05 Sinks + Strict Production CSP Negative Self-Test (incl. img-src data:)
    const xssCspChecks = await runW105SecurityXssAndCspGates(cdp, serverInfo);
    for (const line of xssCspChecks) console.log(line);

    // GATE 5: Full W1-04 (9 metrics) + W1-05 (5 CDP Tracing metrics) Mobile Performance Gate
    console.log('\n=== W1-04 + W1-05 Mobile Performance Gate (1 warmup + 5 cold BrowserContexts, 390x844 @2x, 4x CPU, CDP Tracing) ===');
    const perf = await runW105MobilePerfGate(cdp, serverInfo);
    console.log('Metric | Raw Samples (5 cold runs) | P50 | P95 / P05 | Gate | Verdict');
    console.log('---|---|---|---|---|---');
    for (const row of perf.summary) {
      console.log(
        row.label + ' (' + row.unit + ') | [' + row.raw.join(', ') + '] | ' +
        row.p50 + ' | ' + row.p95 + ' | ' + row.gateText + ' | ' +
        (row.pass ? 'PASS' : 'FAIL')
      );
    }

    if (args.shotsDir) {
      console.log('\n[INFO] W1-05 key viewport screenshots saved to: ' + path.resolve(args.shotsDir));
    }

    if (!perf.allPassed) {
      throw new Error('One or more W1-04 / W1-05 mobile performance gates failed.');
    }

    console.log('\nW1_05_GATES=PASS (DeckCodec 12-Class: ALL PASS | Real 79-Div E2E: ALL PASS | Security XSS/CSP: ALL PASS | Mobile Perf W1-04+W1-05: ALL PASS)');
  } finally {
    if (cdp) await cdp.shutdown();
    if (serverInfo) await serverInfo.close();
    for (let i = 0; i < 15; i++) {
      try {
        fs.rmSync(tempRoot, { recursive: true, force: true });
        if (!fs.existsSync(tempRoot)) break;
      } catch (_e) {
        await delay(150);
      }
    }
    if (fs.existsSync(tempRoot)) {
      console.error('[WARN] Temp directory cleanup incomplete: ' + tempRoot);
    } else {
      console.log('[INFO] Temp fixture cleanup verified: 0 residue');
    }
  }
}

main().catch(err => {
  console.error('\nW1_05_GATES=FAIL:', err && err.stack ? err.stack : err);
  process.exit(1);
});
