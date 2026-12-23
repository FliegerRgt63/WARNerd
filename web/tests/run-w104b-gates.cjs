'use strict';

/**
 * W1-04B Full Security (Anti-Sampling Floor) & W1-04 Mobile Performance Gate Suite
 * Usage: node web/tests/run-w104b-gates.cjs [--shots-dir <path>]
 *
 * Zero external npm dependencies; zero private/VIP data; zero temp residue on exit.
 */

const assert = require('assert');
const crypto = require('crypto');
const fs = require('fs');
const http = require('http');
const os = require('os');
const path = require('path');
const zlib = require('zlib');
const { spawn } = require('child_process');
const { pathToFileURL } = require('url');

const BridgeLib = require('../shared/bridge.js');
const { XSS_PAYLOADS, generateAllBenchmarks, buildXssFullVdtDocument, sha256Hex } = require('./synthetic-bench.cjs');

const WEB_ROOT = path.resolve(__dirname, '..');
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
  let shotsDir = process.env.WARNERD_W104B_SHOTS_DIR || '';
  for (let i = 2; i < argv.length; i++) {
    if (argv[i] === '--shots-dir' && argv[i + 1]) {
      shotsDir = argv[++i];
    }
  }
  return { shotsDir };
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

// --- Static Local HTTP Gzip Server with Production CSP Headers ---

function startStaticServer(webDir, tempDataDir) {
  const requestLog = [];
  const pathDelays = new Map();
  const pathOverrides = new Map();

  const server = http.createServer(async (req, res) => {
    const rawUrl = req.url || '/';
    requestLog.push(rawUrl);

    const parsed = new URL(rawUrl, 'http://127.0.0.1');
    let relPath = parsed.pathname === '/' ? '/index.html' : parsed.pathname;
    if (pathDelays.has(relPath)) {
      await delay(pathDelays.get(relPath));
    }
    if (pathOverrides.has(relPath)) {
      const ov = pathOverrides.get(relPath);
      if (typeof ov === 'function') {
        return ov(req, res);
      }
      const headers = Object.assign({ 'Content-Type': ov.contentType || 'application/json; charset=utf-8' }, SECURITY_HEADERS);
      res.writeHead(ov.status || 200, headers);
      res.end(ov.body || '');
      return;
    }

    // Resolve under tempDataDir for /data/* else under webDir
    let fullPath;
    if (relPath.startsWith('/data/')) {
      const sub = relPath.slice('/data/'.length);
      fullPath = path.resolve(tempDataDir, sub);
      if (!fullPath.startsWith(path.resolve(tempDataDir) + path.sep)) {
        res.writeHead(403, SECURITY_HEADERS);
        res.end('Forbidden');
        return;
      }
    } else {
      const sub = relPath.replace(/^\/+/, '');
      fullPath = path.resolve(webDir, sub);
      if (!fullPath.startsWith(path.resolve(webDir) + path.sep)) {
        res.writeHead(403, SECURITY_HEADERS);
        res.end('Forbidden');
        return;
      }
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

// --- Minimal Chrome Headless CDP Client ---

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

    const onEvent = msg => {
      if (msg.sessionId !== sessionId) return;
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

    const navigateAndWaitReady = async (url, timeoutMs = 15000) => {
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

    const close = async () => {
      eventHandlers.delete(onEvent);
      try { await send('Target.closeTarget', { targetId }); } catch (_e) {}
      try { await send('Target.disposeBrowserContext', { browserContextId }); } catch (_e) {}
    };

    return {
      sessionId,
      send: (method, params) => send(method, params, sessionId),
      evalJs,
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

// =========================================================================
// GATE 1: Static Engineering Hygiene Audit
// =========================================================================

function runStaticHygieneAudit() {
  const results = [];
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
    // Zero external CDN / http(s) URLs in production web files (allow standard SVG XML namespace only)
    const contentForUrlScan = rel.endsWith('.svg')
      ? content.replace(/xmlns="http:\/\/www\.w3\.org\/2000\/svg"/g, '')
      : content;
    assert(!/https?:\/\//i.test(contentForUrlScan), 'External URL found in ' + rel);
    if (rel.endsWith('.html')) {
      // Zero inline <script> (only script with src= allowed)
      const scriptTags = content.match(/<script\b[^>]*>/gi) || [];
      for (const tag of scriptTags) {
        assert(/\bsrc=/i.test(tag), 'Inline <script> without src found in ' + rel + ': ' + tag);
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

  const headersFile = fs.readFileSync(path.join(WEB_ROOT, 'security-headers.txt'), 'utf8');
  assert(headersFile.includes("script-src 'self'"), 'security-headers.txt missing script-src self');
  assert(headersFile.includes("style-src 'self'"), 'security-headers.txt missing style-src self');
  assert(headersFile.includes("img-src 'self';"), 'security-headers.txt must lock img-src self without data:');
  assert(headersFile.includes('upgrade-insecure-requests'), 'security-headers.txt missing upgrade-insecure-requests');

  results.push('Static hygiene audit: ' + files.length + ' production files verified (0 external URL, 0 inline script/event, 0 innerHTML, strict CSP img-src self)');
  return results;
}

// =========================================================================
// GATE 2: Bridge v1.0.0 Contract, Security & Race Full Matrix (Node)
// =========================================================================

async function runBridgeContractMatrix(serverInfo, bench) {
  const checks = [];
  const ok = name => checks.push('[PASS] ' + name);

  // 2.1 Four Runtime Modes via Capability Detection Only
  const bWebView2 = BridgeLib.createBridge({
    window: { chrome: { webview: { postMessage: () => {}, addEventListener: () => {} } } },
    location: { protocol: 'https:', href: 'https://warnerd.local/index.html' },
    document: { getElementById: () => null }
  });
  assert.strictEqual(bWebView2.getCapabilities().runtime, 'desktop-webview2');
  assert.strictEqual(bWebView2.getCapabilities().transport, 'webview2-postmessage');
  assert.strictEqual(bWebView2.getCapabilities().canFetchSameOriginData, false);
  assert.strictEqual(bWebView2.getCapabilities().canExportOfflineHtml, true);

  const sampleOfflineDoc = buildXssFullVdtDocument();
  const serializedIsland = BridgeLib.serializeJsonDataIsland(sampleOfflineDoc);
  assert(!serializedIsland.includes('</script>'), 'Data island serialization must escape < to \\u003c');
  assert(serializedIsland.includes('\\u003c/script>'), 'Expected \\u003c/script> escape');
  const bOfflineIsland = BridgeLib.createBridge({
    window: { chrome: { webview: { postMessage: () => {} } } }, // Offline marker takes precedence over webview2
    document: {
      getElementById: id => id === 'warnerd-offline-snapshot'
        ? { tagName: 'SCRIPT', getAttribute: a => a === 'type' ? 'application/json' : null, textContent: serializedIsland }
        : null
    }
  });
  assert.strictEqual(bOfflineIsland.getCapabilities().runtime, 'desktop-offline-export');
  assert.strictEqual(bOfflineIsland.getCapabilities().transport, 'embedded-static');
  assert.strictEqual(bOfflineIsland.getCapabilities().canFetchSameOriginData, false);
  assert.strictEqual(bOfflineIsland.getCapabilities().canExportOfflineHtml, false);
  const parsedIsland = bOfflineIsland.readOfflineSnapshot();
  assert.strictEqual(parsedIsland.bundleType, 'full');
  assert.strictEqual(parsedIsland.units[6].name.en, 'Unit ' + XSS_PAYLOADS[6]);

  const bOfflineLegacy = BridgeLib.createBridge({
    window: {},
    document: { getElementById: () => null },
    getLegacyExportDocument: () => ({ legacy: true, title: 'compat' })
  });
  assert.strictEqual(bOfflineLegacy.getCapabilities().runtime, 'desktop-offline-export');
  assert.strictEqual(bOfflineLegacy.readOfflineSnapshot().legacy, true);

  const bHttp = BridgeLib.createBridge({
    window: {},
    document: { getElementById: () => null },
    location: { protocol: 'http:', href: serverInfo.origin + '/index.html', origin: serverInfo.origin }
  });
  assert.strictEqual(bHttp.getCapabilities().runtime, 'web-http');
  assert.strictEqual(bHttp.getCapabilities().transport, 'same-origin-fetch');
  assert.strictEqual(bHttp.getCapabilities().policyMode, 'public-only');
  assert.strictEqual(bHttp.getCapabilities().canToggleDevMode, false);

  const bFile = BridgeLib.createBridge({
    window: {},
    document: { getElementById: () => null },
    location: { protocol: 'file:', href: 'file:///D:/test/index.html', origin: 'null' }
  });
  assert.strictEqual(bFile.getCapabilities().runtime, 'web-file-fallback');
  assert.strictEqual(bFile.getCapabilities().canFetchSameOriginData, false);
  const fileFetchResp = await bFile.invoke('data.loadManifest', { path: 'data/vdt/manifest.json', baseUrl: 'file:///D:/test/index.html' });
  assert.strictEqual(fileFetchResp.ok, false);
  assert.strictEqual(fileFetchResp.error.code, 'FILE_PROTOCOL_RESTRICTED');
  ok('4 runtime modes (desktop-webview2 / desktop-offline-export [island + legacy] / web-http / web-file-fallback)');

  // 2.2 Unified Envelopes & Action Allowlist
  const capResp = await bHttp.invoke('bridge.getCapabilities', {});
  assert.strictEqual(capResp.protocol, 'warnerd-bridge-v1');
  assert.strictEqual(capResp.type, 'response');
  assert(/^req-\d{6}$/.test(capResp.id));
  assert(typeof capResp.seq === 'number' && capResp.seq > 0);
  assert.strictEqual(capResp.ok, true);
  assert.strictEqual(capResp.error, null);
  assert(capResp.data !== null);

  let capturedEvent = null;
  bHttp.on('test.ping', ev => { capturedEvent = ev; });
  bHttp.emitEvent('test.ping', { hello: 'world' });
  assert.strictEqual(capturedEvent.protocol, 'warnerd-bridge-v1');
  assert.strictEqual(capturedEvent.type, 'event');
  assert.strictEqual(capturedEvent.id, null); // BridgeEvent MUST keep top-level id: null
  assert.strictEqual('reqId' in capturedEvent, false);
  assert(typeof capturedEvent.seq === 'number' && capturedEvent.seq >= 1);

  const unknownResp = await bHttp.invoke('evil.exec', {});
  assert.strictEqual(unknownResp.ok, false);
  assert.strictEqual(unknownResp.data, null);
  assert.strictEqual(unknownResp.error.code, 'ACTION_FORBIDDEN');

  const studioOnWeb = await bHttp.invoke('studio.generate', { oldVer: 'a', newVer: 'b' });
  assert.strictEqual(studioOnWeb.ok, false);
  assert.strictEqual(studioOnWeb.error.code, 'CAPABILITY_UNSUPPORTED');
  ok('Unified BridgeRequest/BridgeResponse/BridgeEvent envelopes & action allowlist');

  // 2.3 Malformed JSON, BOM, Depth > 64, >20 MiB, Prototype Pollution (Anti-Sampling)
  const expectErr = (fn, expectedCode, label) => {
    let threw = null;
    try { fn(); } catch (e) { threw = e; }
    assert(threw && threw.code === expectedCode, label + ': expected ' + expectedCode + ', got ' + (threw ? threw.code : 'NO_ERROR'));
  };

  expectErr(() => BridgeLib.parseJsonStrictText('{"a":'), 'JSON_PARSE_ERROR', 'truncated JSON');
  expectErr(() => BridgeLib.parseJsonStrictBytes(Buffer.from([0xEF, 0xBB, 0xBF, 0x7B, 0x7D])), 'CONTRACT_SCHEMA_INVALID', 'UTF-8 BOM');
  expectErr(() => BridgeLib.parseJsonStrictBytes(Buffer.from([0xFF, 0xFE, 0x7B, 0x00, 0x7D, 0x00])), 'CONTRACT_SCHEMA_INVALID', 'UTF-16 BOM');
  expectErr(() => BridgeLib.parseJsonStrictBytes(Buffer.from([0xC0, 0xAF])), 'JSON_PARSE_ERROR', 'invalid UTF-8');
  expectErr(() => BridgeLib.parseJsonStrictText('null'), 'CONTRACT_SCHEMA_INVALID', 'root null');
  expectErr(() => BridgeLib.parseJsonStrictText('[1,2,3]'), 'CONTRACT_SCHEMA_INVALID', 'root array');
  expectErr(() => BridgeLib.parseJsonStrictText('42'), 'CONTRACT_SCHEMA_INVALID', 'root number');

  const deep64 = '{"a":'.repeat(64) + '1' + '}'.repeat(64);
  const deep65 = '{"a":'.repeat(65) + '1' + '}'.repeat(65);
  assert(BridgeLib.parseJsonStrictText(deep64), 'depth 64 must pass');
  expectErr(() => BridgeLib.parseJsonStrictText(deep65), 'CONTRACT_SCHEMA_INVALID', 'depth 65');

  for (const key of ['__proto__', 'constructor', 'prototype']) {
    expectErr(() => BridgeLib.parseJsonStrictText('{"' + key + '":{"polluted":true}}'), 'CONTRACT_SCHEMA_INVALID', 'proto key ' + key);
    const badObj = JSON.parse('{"' + key + '":1}');
    const invokeBad = await bHttp.invoke('prefs.set', { key: 'x', value: badObj });
    assert.strictEqual(invokeBad.ok, false);
    assert.strictEqual(invokeBad.error.code, 'CONTRACT_SCHEMA_INVALID');
  }
  assert.strictEqual(({}).polluted, undefined, 'Object.prototype must remain clean');

  const over20MiB = await bHttp.invoke('data.importLocalJson', {
    file: { name: 'huge.json', size: BridgeLib.LIMITS.LOCAL_IMPORT_MAX_BYTES + 1 }
  });
  assert.strictEqual(over20MiB.ok, false);
  assert.strictEqual(over20MiB.error.code, 'PAYLOAD_TOO_LARGE');
  ok('Malformed JSON / BOM / invalid UTF-8 / root non-object / depth>64 / >20MiB / prototype pollution (all 3 keys)');

  // 2.4 Contract Version Window (^1.x.y), policyVersion, audience, bundleType mismatch
  const makeBaseVdt = overrides => Object.assign({
    schemaVersion: '1.0.0',
    audience: 'public',
    bundleType: 'full',
    meta: { generator: 'VersionDiffTool', comparisonScope: 'gameplay_core', fromVersion: 'v1', toVersion: 'v2' },
    stats: {},
    divisions: []
  }, overrides);

  assert(BridgeLib.validateVdtDocument(makeBaseVdt({ schemaVersion: '1.0.0' }), 'full'));
  assert(BridgeLib.validateVdtDocument(makeBaseVdt({ schemaVersion: '1.1.0' }), 'full'));
  for (const badVer of ['0.9.0', '2.0.0', 'v1', '', 1, null, undefined]) {
    expectErr(() => BridgeLib.validateVdtDocument(makeBaseVdt({ schemaVersion: badVer }), 'full'), 'CONTRACT_VERSION_UNSUPPORTED', 'bad ver ' + String(badVer));
  }
  for (const badAud of ['internal', 'private', '', null, undefined]) {
    expectErr(() => BridgeLib.validateVdtDocument(makeBaseVdt({ audience: badAud }), 'full'), 'AUDIENCE_FORBIDDEN', 'bad audience ' + String(badAud));
  }
  expectErr(() => BridgeLib.validateVdtDocument(makeBaseVdt({ bundleType: 'index', chunks: {}, divisionSummaries: [] }), 'full'), 'CONTRACT_SCHEMA_INVALID', 'full import rejects index');
  expectErr(() => BridgeLib.validateVdtDocument(makeBaseVdt({ bundleType: 'division' }), 'full'), 'CONTRACT_SCHEMA_INVALID', 'full import rejects division');
  expectErr(() => BridgeLib.validateVdtDocument(makeBaseVdt({ meta: { generator: 'Other', comparisonScope: 'gameplay_core', fromVersion: 'v1', toVersion: 'v2' } }), 'full'), 'CONTRACT_SCHEMA_INVALID', 'bad generator');
  expectErr(() => BridgeLib.validateVdtDocument(makeBaseVdt({ bundleType: 'division' }), 'division', { fromVersion: 'v1', toVersion: 'v999' }), 'CONTRACT_SCHEMA_INVALID', 'R7 cross-pair mismatch');

  const badPolicyManifest = Object.assign({}, bench.unitDb.manifest, { policyVersion: 'wrong-policy-v0' });
  expectErr(() => BridgeLib.validatePublicUnitDbManifest(badPolicyManifest), 'POLICY_FAIL_CLOSED', 'bad policyVersion');
  ok('Version window (1.0.0/1.1.0 pass; 0.9.0/2.0.0/v1/missing/number reject), policyVersion, audience, bundleType, R4 & R7');

  // 2.5 Path Security, Integrity Tampering (index, units, codec-map, shard), Zero '?' Retry & Missing Crypto
  const baseUrl = serverInfo.origin + '/data/vdt/';
  const badPaths = [
    '../secret.json',
    'a\\b.json',
    '//evil.test/a.json',
    'https://evil.test/a.json',
    'http://127.0.0.1/a.json',
    'file:///C:/a.json',
    'javascript:alert(1)',
    'a.json?x=1',
    'a.json#frag',
    'a%2fb.json',
    'a'.repeat(125) + '.json' // length 130 > 128
  ];
  const reqCountBeforePaths = serverInfo.requestLog.length;
  for (const bp of badPaths) {
    const r = await bHttp.invoke('data.loadShard', { path: bp, baseUrl, rootPrefixUrl: baseUrl });
    assert.strictEqual(r.ok, false, 'Expected path rejection for ' + bp);
    assert(r.error.code === 'ORIGIN_REJECTED' || r.error.code === 'URL_SCHEME_BLOCKED', 'Wrong error code for ' + bp + ': ' + r.error.code);
  }
  assert.strictEqual(serverInfo.requestLog.length, reqCountBeforePaths, 'Rejected paths must send ZERO network requests');

  // External URL allowlist check
  for (const badExt of ['javascript:alert(1)', 'vbscript:msgbox(1)', 'file:///C:/x', 'data:text/html,x', 'blob:https://example.com/1', 'http://example.com/']) {
    expectErr(() => BridgeLib.validateExternalUrl(badExt, ['example.com']), 'URL_SCHEME_BLOCKED', 'bad external URL ' + badExt);
  }
  assert.strictEqual(BridgeLib.validateExternalUrl('https://docs.example.com/guide', ['example.com']), 'https://docs.example.com/guide');

  // Integrity tamper checks across index.json, units.json, codec-map.json, and VDT shard + ZERO '?' retry
  const reqLogStart = serverInfo.requestLog.length;
  const idxSizeTamper = await bHttp.invoke('data.loadIndex', {
    pairId: 'pair-v1-v2',
    path: bench.primaryPair.pairEntry.indexPath,
    baseUrl,
    rootPrefixUrl: baseUrl,
    expectedSizeBytes: bench.primaryPair.pairEntry.indexSizeBytes + 1,
    expectedSha256: bench.primaryPair.pairEntry.indexSha256
  });
  assert.strictEqual(idxSizeTamper.ok, false);
  assert.strictEqual(idxSizeTamper.error.code, 'INTEGRITY_SIZE_MISMATCH');

  const idxHashTamper = await bHttp.invoke('data.loadIndex', {
    pairId: 'pair-v1-v2',
    path: bench.primaryPair.pairEntry.indexPath,
    baseUrl,
    rootPrefixUrl: baseUrl,
    expectedSizeBytes: bench.primaryPair.pairEntry.indexSizeBytes,
    expectedSha256: 'f'.repeat(64)
  });
  assert.strictEqual(idxHashTamper.ok, false);
  assert.strictEqual(idxHashTamper.error.code, 'INTEGRITY_HASH_MISMATCH');
  assert.strictEqual(bHttp.hasCachedKey('pair-v1-v2::' + bench.primaryPair.pairEntry.indexPath), false, 'Hash mismatch must clear cache');

  // Sub-shard tamper + 404
  const shardBase = serverInfo.origin + '/data/vdt/pairs/pair-v1-v2/';
  const shardHashTamper = await bHttp.invoke('data.loadShard', {
    pairId: 'pair-v1-v2',
    path: 'units-index.json',
    pairBaseUrl: shardBase,
    rootPrefixUrl: shardBase,
    expectedSizeBytes: bench.primaryPair.unitsIndexInfo.sizeBytes,
    expectedSha256: 'e'.repeat(64),
    expectedBundleType: 'units_index'
  });
  assert.strictEqual(shardHashTamper.ok, false);
  assert.strictEqual(shardHashTamper.error.code, 'INTEGRITY_HASH_MISMATCH');

  const shard404 = await bHttp.invoke('data.loadShard', {
    pairId: 'pair-v1-v2',
    path: 'missing-shard.json',
    pairBaseUrl: shardBase,
    rootPrefixUrl: shardBase
  });
  assert.strictEqual(shard404.ok, false);
  assert.strictEqual(shard404.error.code, 'SHARD_NOT_FOUND');

  // Public Unit DB 3-file channel: valid load + units.json & codec-map.json integrity tamper
  const unitDbBase = serverInfo.origin + '/data/unit-db/';
  const udbOk = await bHttp.loadPublicUnitDbBundle('manifest.json', unitDbBase);
  assert.strictEqual(udbOk.ok, true);
  assert.strictEqual(udbOk.data.manifest.counts.divisionCount, 79);
  assert.strictEqual(udbOk.data.units.divisions.length, 79);
  assert.strictEqual(udbOk.data.codecMap.divisions.length, 79);

  const unitsHashTamper = await bHttp.invoke('data.loadArtifact', {
    artifactKind: 'units',
    path: 'units.json',
    baseUrl: unitDbBase,
    rootPrefixUrl: unitDbBase,
    expectedSizeBytes: bench.unitDb.unitsInfo.sizeBytes,
    expectedSha256: 'a'.repeat(64),
    manifest: bench.unitDb.manifest
  });
  assert.strictEqual(unitsHashTamper.ok, false);
  assert.strictEqual(unitsHashTamper.error.code, 'INTEGRITY_HASH_MISMATCH');

  const codecSizeTamper = await bHttp.invoke('data.loadArtifact', {
    artifactKind: 'codec-map',
    path: 'codec-map.json',
    baseUrl: unitDbBase,
    rootPrefixUrl: unitDbBase,
    expectedSizeBytes: bench.unitDb.codecInfo.sizeBytes + 5,
    expectedSha256: bench.unitDb.codecInfo.sha256,
    manifest: bench.unitDb.manifest
  });
  assert.strictEqual(codecSizeTamper.ok, false);
  assert.strictEqual(codecSizeTamper.error.code, 'INTEGRITY_SIZE_MISMATCH');

  // Verify ZERO '?' query retries on any integrity failure
  const integrityRequests = serverInfo.requestLog.slice(reqLogStart);
  assert(integrityRequests.every(u => !u.includes('?')), 'Integrity failures MUST NEVER auto-retry with ? query string: ' + JSON.stringify(integrityRequests));

  // Missing crypto.subtle on web-http -> CRYPTO_UNAVAILABLE
  const bNoCrypto = BridgeLib.createBridge({
    window: {},
    document: { getElementById: () => null },
    location: { protocol: 'https:', href: serverInfo.origin + '/index.html', origin: serverInfo.origin },
    crypto: {}
  });
  const noCryptoRes = await bNoCrypto.invoke('data.loadIndex', {
    path: bench.primaryPair.pairEntry.indexPath,
    baseUrl,
    rootPrefixUrl: baseUrl,
    expectedSizeBytes: bench.primaryPair.pairEntry.indexSizeBytes,
    expectedSha256: bench.primaryPair.pairEntry.indexSha256
  });
  assert.strictEqual(noCryptoRes.ok, false);
  assert.strictEqual(noCryptoRes.error.code, 'CRYPTO_UNAVAILABLE');
  ok('Path security, 4-target integrity tamper (size+SHA-256), zero ? retry, 404, missing crypto, Public Unit DB 3-file model');

  // 2.6 Deck Code Input Bounds (deck-codec-golden-v1 / web-security-v1 §2.1)
  const deckOverRaw = await bHttp.invoke('deck.decode', { code: 'A'.repeat(8193) });
  assert.strictEqual(deckOverRaw.error.code, 'PAYLOAD_TOO_LARGE');
  const deckOverClean = await bHttp.invoke('deck.decode', { code: 'A'.repeat(2052) });
  assert.strictEqual(deckOverClean.error.code, 'PAYLOAD_TOO_LARGE');
  const deckBadB64 = await bHttp.invoke('deck.decode', { code: 'not-valid_url-safe!' });
  assert.strictEqual(deckBadB64.error.code, 'DECK_CODEC_INVALID');
  const deckEmpty = await bHttp.invoke('deck.decode', { code: '   \t\r\n  ' });
  assert.strictEqual(deckEmpty.error.code, 'DECK_CODEC_INVALID');
  ok('Deck code bounds (>8192 raw, >2048 clean, bad Base64, whitespace-only)');

  // 2.7 B-01 / B-02 Monotonic switchSeq & Race Matrix (A->slowB->A, A->slowB->local, A->slowB->fastC, slowFail->C)
  let committed = { tag: 'A' };
  const errorsShown = [];
  async function simSwitch(label, ms, shouldFail) {
    const r = await bHttp.runAtomicSwitch(
      async ctx => {
        await delay(ms);
        ctx.assertCurrent();
        if (shouldFail) throw BridgeLib.createBridgeError('INTEGRITY_HASH_MISMATCH', 'fail ' + label, 'validator');
        return { tag: label };
      },
      staged => { committed = staged; }
    );
    if (!r.ok && !r.stale) errorsShown.push(label + ':' + r.error.code);
    return r;
  }

  // Case 1: A -> slow B -> A
  const rSlowB1 = simSwitch('B1', 120, false);
  await delay(15);
  const rFastA = await simSwitch('A', 10, false);
  const resB1 = await rSlowB1;
  assert.strictEqual(rFastA.ok, true);
  assert.strictEqual(resB1.stale, true);
  assert.strictEqual(committed.tag, 'A');

  // Case 2: A -> slow B -> local import
  const rSlowB2 = simSwitch('B2', 120, false);
  await delay(15);
  const rLocal = await simSwitch('LOCAL', 10, false);
  const resB2 = await rSlowB2;
  assert.strictEqual(rLocal.ok, true);
  assert.strictEqual(resB2.stale, true);
  assert.strictEqual(committed.tag, 'LOCAL');

  // Case 3: A -> slow B -> fast C
  const rSlowB3 = simSwitch('B3', 120, false);
  await delay(15);
  const rFastC = await simSwitch('C', 10, false);
  const resB3 = await rSlowB3;
  assert.strictEqual(rFastC.ok, true);
  assert.strictEqual(resB3.stale, true);
  assert.strictEqual(committed.tag, 'C');

  // Case 4: slow failing B -> fast D (stale failure must produce 0 error notice)
  const errCountBefore = errorsShown.length;
  const rSlowFail = simSwitch('B_FAIL', 120, true);
  await delay(15);
  const rFastD = await simSwitch('D', 10, false);
  const resFail = await rSlowFail;
  assert.strictEqual(rFastD.ok, true);
  assert.strictEqual(resFail.stale, true);
  assert.strictEqual(committed.tag, 'D');
  assert.strictEqual(errorsShown.length, errCountBefore, 'Stale failure must not surface error');

  // Case 5: Valid D -> failing E preserves D and surfaces non-destructive error
  const rCurFail = await simSwitch('E_FAIL', 10, true);
  assert.strictEqual(rCurFail.ok, false);
  assert.strictEqual(rCurFail.stale, false);
  assert.strictEqual(committed.tag, 'D', 'Active failure must 100% preserve previous valid state');
  assert.strictEqual(errorsShown.length, errCountBefore + 1);
  ok('B-01/B-02 race matrix (A->slowB->A, A->slowB->local, A->slowB->fastC, stale-fail silent, active-fail preserves state)');

  return checks;
}

// =========================================================================
// GATE 3: Real Chrome Headless CDP Browser Security & UI Gates
// =========================================================================

async function runBrowserSecurityGates(cdp, serverInfo, bench, tempRoot, shotsDir) {
  const checks = [];
  const ok = name => checks.push('[PASS] ' + name);

  // 3.1 Positive CSP Traversal + Dual Theme / Dual Corners / Bilingual + Live B-01/B-02
  const page = await cdp.createIsolatedPage();
  try {
    await page.send('Emulation.setDeviceMetricsOverride', {
      width: 1280, height: 800, deviceScaleFactor: 1, mobile: false
    });
    await page.evalJs('window.__cspViolations = []; document.addEventListener("securitypolicyviolation", e => window.__cspViolations.push({ directive: e.violatedDirective, blockedURI: e.blockedURI }));');
    await page.navigateAndWaitReady(serverInfo.origin + '/index.html');
    await page.evalJs('window.__cspViolations = []; document.addEventListener("securitypolicyviolation", e => window.__cspViolations.push({ directive: e.violatedDirective, blockedURI: e.blockedURI }));');

    // Traverse all 5 VDT perspectives + Unit DB + Deck Builder + appearance toggles
    for (const tab of ['tldr', 'units', 'divisions', 'weapons', 'mechanics']) {
      await page.evalJs(`document.querySelector('button[data-tab="${tab}"]').click()`);
      await delay(120);
    }
    // Expand first division & first weapon to verify lazy division shard & deltas
    await page.evalJs(`document.querySelector('button[data-tab="divisions"]').click()`);
    await delay(60);
    await page.evalJs(`document.querySelector('button[data-action="toggle-div"]').click()`);
    await delay(150);

    if (shotsDir) {
      await page.evalJs(`document.querySelector('button[data-tab="tldr"]').click()`);
      await delay(80);
      await page.captureScreenshot(path.join(shotsDir, 'desktop-1280x800-valley-zh.png'));
    }

    // Switch to Wuling Cyan + Round corners + English
    await page.evalJs(`
      document.querySelector('button[data-theme="wuling"]').click();
      document.querySelector('button[data-corners="round"]').click();
      document.querySelector('button[data-lang="en-US"]').click();
    `);
    await delay(80);
    const appearanceOk = await page.evalJs(`
      document.body.classList.contains('theme-wuling') &&
      document.body.classList.contains('corners-round') &&
      document.documentElement.lang === 'en-US'
    `);
    assert.strictEqual(appearanceOk, true, 'Theme/Corner/Language toggle failed');

    if (shotsDir) {
      await page.captureScreenshot(path.join(shotsDir, 'desktop-1280x800-wuling-round-en.png'));
    }

    // Visit W1-05 slots (Unit DB probe & Deck Builder)
    await page.evalJs(`document.querySelector('button[data-module="units-db"]').click()`);
    await delay(50);
    await page.evalJs(`document.getElementById('unitDbProbeBtn').click()`);
    await delay(250);
    const unitDbText = await page.evalJs(`document.getElementById('mainContent').textContent`);
    assert(unitDbText.includes('syn-public-dataset-001') && unitDbText.includes('79'), 'Unit DB 3-file contract probe did not succeed: ' + unitDbText);

    await page.evalJs(`document.querySelector('button[data-module="deck"]').click()`);
    await delay(50);
    await page.evalJs(`document.querySelector('button[data-module="patch"]').click()`);
    await delay(60);

    // Live browser B-01/B-02 check: switch to bad-hash pair preserves current pair-v1-v2 & dropdown
    await page.evalJs(`window.__WARNERD_WEB_API__.switchPair('pair-bad-hash')`);
    await delay(200);
    const afterBadHash = await page.evalJs(`({
      summary: window.__WARNERD_WEB_API__.getSessionSummary(),
      selectVal: document.getElementById('pairSelect').value,
      notice: window.__WARNERD_WEB_API__.getNoticeText()
    })`);
    assert.strictEqual(afterBadHash.summary.pairId, 'pair-v1-v2', 'Bad-hash pair switch must preserve previous valid pair');
    assert.strictEqual(afterBadHash.selectVal, 'pair-v1-v2', 'Dropdown must revert to preserved valid pair');
    assert(afterBadHash.notice.includes('INTEGRITY_HASH_MISMATCH'), 'Expected INTEGRITY_HASH_MISMATCH notice');

    // Live browser race: A -> slow pair-v2-v3 -> A
    serverInfo.pathDelays.set('/data/vdt/pairs/pair-v2-v3/index.json', 250);
    const raceResult = await page.evalJs(`(async () => {
      const pSlow = window.__WARNERD_WEB_API__.switchPair('pair-v2-v3');
      await new Promise(r => setTimeout(r, 30));
      const pFast = await window.__WARNERD_WEB_API__.switchPair('pair-v1-v2');
      const slowRes = await pSlow;
      return { fastOk: pFast.ok, slowStale: slowRes.stale, pairId: window.__WARNERD_WEB_API__.getSessionSummary().pairId };
    })()`);
    serverInfo.pathDelays.delete('/data/vdt/pairs/pair-v2-v3/index.json');
    assert.strictEqual(raceResult.fastOk, true);
    assert.strictEqual(raceResult.slowStale, true);
    assert.strictEqual(raceResult.pairId, 'pair-v1-v2');

    // Verify all <img> loaded from same-origin and 0 CSP violations / 0 console errors / 0 external requests
    const posAudit = await page.evalJs(`({
      cspViolations: window.__cspViolations.length,
      brokenImgs: Array.from(document.querySelectorAll('img')).filter(i => !i.complete || i.naturalWidth === 0).length
    })`);
    const externalReqs = page.networkEvents.filter(r => !r.url.startsWith(serverInfo.origin) && !r.url.startsWith('about:'));
    assert.strictEqual(posAudit.cspViolations, 0, 'Positive traversal triggered CSP violations');
    assert.strictEqual(posAudit.brokenImgs, 0, 'Broken static icons detected');
    assert.strictEqual(page.consoleErrors.length, 0, 'Console errors on positive traversal: ' + JSON.stringify(page.consoleErrors));
    assert.strictEqual(page.exceptions.length, 0, 'Uncaught exceptions on positive traversal: ' + JSON.stringify(page.exceptions));
    assert.strictEqual(externalReqs.length, 0, 'External requests detected: ' + JSON.stringify(externalReqs));
    ok('CSP positive full traversal (5 VDT views + W1-05 slots + themes/corners/i18n + live B-01/B-02 race): 0 CSP violations, 0 console errors, 0 external requests');

    // 3.2 CSP Negative Self-Test Probes (eval, dynamic inline <script>, external fetch)
    // Served as a real same-origin test-only script via pathOverrides so eval() runs in page CSP context (not DevTools console bypass).
    serverInfo.pathOverrides.set('/__csp-neg-probe.js', {
      contentType: 'application/javascript; charset=utf-8',
      body: [
        '(async function(){',
        '  var violations = [];',
        '  document.addEventListener("securitypolicyviolation", function(e){ violations.push(e.violatedDirective || e.effectiveDirective || "csp"); });',
        '  var evalBlocked = false;',
        '  try { (0, eval)("1+1"); } catch (_e) { evalBlocked = true; }',
        '  var s = document.createElement("script");',
        '  s.textContent = "window.__cspInlineProbe = 1;";',
        '  document.head.appendChild(s);',
        '  var extFetchBlocked = false;',
        '  try { await fetch("https://example.invalid/probe"); } catch (_e) { extFetchBlocked = true; }',
        '  await new Promise(function(r){ setTimeout(r, 150); });',
        '  window.__cspNegResult = {',
        '    evalBlocked: evalBlocked,',
        '    inlineBlocked: window.__cspInlineProbe === undefined,',
        '    extFetchBlocked: extFetchBlocked,',
        '    violationCount: violations.length,',
        '    violations: violations',
        '  };',
        '})();'
      ].join('\n')
    });
    const negRes = await page.evalJs(`(async () => {
      const tag = document.createElement('script');
      tag.src = '/__csp-neg-probe.js';
      document.head.appendChild(tag);
      const start = Date.now();
      while (!window.__cspNegResult && Date.now() - start < 4000) {
        await new Promise(r => setTimeout(r, 25));
      }
      return window.__cspNegResult;
    })()`);
    serverInfo.pathOverrides.delete('/__csp-neg-probe.js');
    assert(negRes, 'CSP negative probe script did not complete');
    assert.strictEqual(negRes.evalBlocked, true, 'CSP failed to block eval()');
    assert.strictEqual(negRes.inlineBlocked, true, 'CSP failed to block dynamic inline <script>');
    assert.strictEqual(negRes.extFetchBlocked, true, 'CSP failed to block external fetch');
    assert(negRes.violationCount >= 3, 'Expected >=3 securitypolicyviolation events, got ' + negRes.violationCount + ': ' + JSON.stringify(negRes.violations));
    ok('CSP negative self-test probes (eval + inline <script> + external fetch all blocked with ' + negRes.violationCount + ' violations)');
  } finally {
    await page.close();
  }

  // 3.3 Full 9-Class XSS × All Sinks Matrix (URL, Search, Deck, Local Import Filename & Data, Notice)
  const xssPage = await cdp.createIsolatedPage();
  try {
    const xssDoc = buildXssFullVdtDocument();
    const xssUrl = serverInfo.origin + '/index.html?q=' + encodeURIComponent(XSS_PAYLOADS[0]) + '&tab=tldr#%E0%A4%A&q=' + encodeURIComponent(XSS_PAYLOADS[1]);
    await xssPage.navigateAndWaitReady(xssUrl);
    await xssPage.evalJs('window.__cspViolations = []; document.addEventListener("securitypolicyviolation", e => window.__cspViolations.push(e.violatedDirective));');

    // Import XSS full bundle with XSS filename
    const xssFileName = 'xss_' + XSS_PAYLOADS[1] + '.json';
    await xssPage.evalJs(`window.__WARNERD_WEB_API__.importLocalText(${JSON.stringify(JSON.stringify(xssDoc))}, ${JSON.stringify(xssFileName)})`);
    await delay(100);

    // Clear query so all 9 XSS items render across every perspective
    await xssPage.evalJs(`document.getElementById('searchClearBtn').click()`);
    await delay(60);

    for (const tab of ['tldr', 'units', 'divisions', 'weapons', 'mechanics']) {
      await xssPage.evalJs(`document.querySelector('button[data-tab="${tab}"]').click()`);
      await delay(80);
      if (tab === 'units') {
        await xssPage.evalJs(`document.querySelector('button[data-action="toggle-unit"]').click()`);
        await delay(50);
      } else if (tab === 'divisions') {
        await xssPage.evalJs(`document.querySelector('button[data-action="toggle-div"]').click()`);
        await delay(50);
      } else if (tab === 'weapons') {
        await xssPage.evalJs(`document.querySelector('button[data-action="toggle-weapon"]').click()`);
        await delay(50);
      }
    }

    // Test all 9 payloads + regex metacharacters in Search box
    for (const payload of XSS_PAYLOADS.concat(['[(*+?^$'])) {
      await xssPage.evalJs(`(() => {
        const inp = document.getElementById('searchInput');
        inp.value = ${JSON.stringify(payload)};
        inp.dispatchEvent(new Event('input', { bubbles: true }));
      })()`);
    }
    await delay(180);

    // Test all 9 payloads in Deck Code input
    await xssPage.evalJs(`document.querySelector('button[data-module="deck"]').click()`);
    await delay(40);
    for (const payload of XSS_PAYLOADS) {
      await xssPage.evalJs(`(() => {
        const inp = document.getElementById('deckCodeInput');
        inp.value = ${JSON.stringify(payload)};
        document.getElementById('deckValidateBtn').click();
      })()`);
      await delay(15);
    }

    const xssVerdict = await xssPage.evalJs(`(() => {
      const allEls = Array.from(document.querySelectorAll('*'));
      let inlineEventAttrs = 0;
      for (const node of allEls) {
        for (const attr of Array.from(node.attributes)) {
          if (/^on/i.test(attr.name)) inlineEventAttrs++;
        }
      }
      const inlineScripts = Array.from(document.querySelectorAll('script')).filter(s => !s.src && s.type !== 'application/json').length;
      const svgCount = document.querySelectorAll('svg').length;
      return {
        xssFlag: window.__xss,
        inlineEventAttrs,
        inlineScripts,
        svgCount,
        cspViolations: window.__cspViolations.length,
        deckText: document.getElementById('deckFeedback').textContent
      };
    })()`);

    assert.strictEqual(xssVerdict.xssFlag, undefined, 'XSS executed! window.__xss !== undefined');
    assert.strictEqual(xssVerdict.inlineEventAttrs, 0, 'Injected inline on* attribute detected');
    assert.strictEqual(xssVerdict.inlineScripts, 0, 'Injected inline <script> detected');
    assert.strictEqual(xssVerdict.svgCount, 0, 'Injected <svg> element detected');
    assert.strictEqual(xssVerdict.cspViolations, 0, 'XSS rendering caused CSP violations');
    assert.strictEqual(xssPage.consoleErrors.length, 0, 'XSS matrix console errors: ' + JSON.stringify(xssPage.consoleErrors));
    assert.strictEqual(xssPage.exceptions.length, 0, 'XSS matrix uncaught exceptions: ' + JSON.stringify(xssPage.exceptions));
    ok('9-class XSS × all sinks (units/divisions/weapons/countries/deltas/TLDR/search/URL+malformed%E0%A4%A/deck/import-filename/notice) + ReDoS regex chars');
  } finally {
    await xssPage.close();
  }

  // 3.4 Offline Single-File Export HTML (Data Island with </script> payload #7) + Zero External Network
  const offlineHtmlPath = path.join(tempRoot, 'offline-export-test.html');
  const xssDoc = buildXssFullVdtDocument();
  const baseHtml = fs.readFileSync(path.join(WEB_ROOT, 'index.html'), 'utf8');
  const offlineHtml = baseHtml
    .replace('href="styles/tokens.css"', 'href="' + pathToFileURL(path.join(WEB_ROOT, 'styles/tokens.css')).href + '"')
    .replace('href="styles/app.css"', 'href="' + pathToFileURL(path.join(WEB_ROOT, 'styles/app.css')).href + '"')
    .replace('src="shared/bridge.js"', 'src="' + pathToFileURL(path.join(WEB_ROOT, 'shared/bridge.js')).href + '"')
    .replace('src="js/i18n.js"', 'src="' + pathToFileURL(path.join(WEB_ROOT, 'js/i18n.js')).href + '"')
    .replace('src="js/vdt-model.js"', 'src="' + pathToFileURL(path.join(WEB_ROOT, 'js/vdt-model.js')).href + '"')
    .replace('src="js/app.js"', 'src="' + pathToFileURL(path.join(WEB_ROOT, 'js/app.js')).href + '"')
    .replace('src="assets/icons/brand-mark.svg"', 'src="' + pathToFileURL(path.join(WEB_ROOT, 'assets/icons/brand-mark.svg')).href + '"')
    .replace('</body>', BridgeLib.buildOfflineDataIslandTag(xssDoc) + '\n</body>');
  fs.writeFileSync(offlineHtmlPath, offlineHtml, 'utf8');

  const offPage = await cdp.createIsolatedPage();
  try {
    await offPage.navigateAndWaitReady(pathToFileURL(offlineHtmlPath).href);
    const offCheck = await offPage.evalJs(`({
      runtime: window.__WARNERD_WEB_API__.getRuntime(),
      xssFlag: window.__xss,
      sourceKind: window.__WARNERD_WEB_API__.getSessionSummary().sourceKind,
      hasPayload7Text: document.getElementById('mainContent').textContent.includes('</script><script>window.__xss=1</script>')
    })`);
    const httpReqs = offPage.networkEvents.filter(r => /^https?:/i.test(r.url));
    assert.strictEqual(offCheck.runtime, 'desktop-offline-export');
    assert.strictEqual(offCheck.xssFlag, undefined, 'Data island </script> breakout executed XSS!');
    assert.strictEqual(offCheck.sourceKind, 'offline');
    assert.strictEqual(offCheck.hasPayload7Text, true, 'Payload #7 literal text must render safely');
    assert.strictEqual(httpReqs.length, 0, 'Offline export made external HTTP requests: ' + JSON.stringify(httpReqs));
    ok('Offline single-file export JSON data island (</script> breakout prevented, 0 HTTP requests, read-only)');
  } finally {
    await offPage.close();
  }

  // 3.5 file: Protocol Persistent Degraded Banner Verification
  const filePage = await cdp.createIsolatedPage();
  try {
    await filePage.send('Emulation.setDeviceMetricsOverride', {
      width: 390, height: 844, deviceScaleFactor: 2, mobile: true
    });
    await filePage.navigateAndWaitReady(pathToFileURL(path.join(WEB_ROOT, 'index.html')).href);
    const fileCheck = await filePage.evalJs(`({
      runtime: window.__WARNERD_WEB_API__.getRuntime(),
      bannerVisible: !document.getElementById('degradedBanner').classList.contains('hidden'),
      badgeText: document.getElementById('degradedBadge').textContent
    })`);
    const httpReqs = filePage.networkEvents.filter(r => /^https?:/i.test(r.url));
    assert.strictEqual(fileCheck.runtime, 'web-file-fallback');
    assert.strictEqual(fileCheck.bannerVisible, true, 'file: degraded banner must be persistently visible');
    assert(fileCheck.badgeText.includes('离线降级态') || fileCheck.badgeText.includes('OFFLINE DEGRADED'));
    assert.strictEqual(httpReqs.length, 0, 'file: degraded mode must make 0 HTTP requests');
    if (shotsDir) {
      await filePage.captureScreenshot(path.join(shotsDir, 'mobile-390x844-file-degraded.png'));
    }
    ok('file: protocol web-file-fallback persistent degraded banner & 0 HTTP requests');
  } finally {
    await filePage.close();
  }

  return checks;
}

// =========================================================================
// GATE 4: W1-04 Deterministic Mobile Performance Gate (390x844 @2x, 4x CPU)
// =========================================================================

async function runMobilePerfGate(cdp, serverInfo, shotsDir) {
  const WARMUP_RUNS = 1;
  const MEASURED_RUNS = 5;
  const samples = [];

  for (let runIdx = 0; runIdx < WARMUP_RUNS + MEASURED_RUNS; runIdx++) {
    const isWarmup = runIdx < WARMUP_RUNS;
    const page = await cdp.createIsolatedPage();
    try {
      await page.send('Emulation.setDeviceMetricsOverride', {
        width: 390,
        height: 844,
        deviceScaleFactor: 2,
        mobile: true,
        screenWidth: 390,
        screenHeight: 844
      });
      await page.send('Emulation.setTouchEmulationEnabled', { enabled: true });
      await page.send('Emulation.setCPUThrottlingRate', { rate: 4 });
      await page.send('Network.setCacheDisabled', { cacheDisabled: true });

      const navStart = Date.now();
      await page.navigateAndWaitReady(serverInfo.origin + '/index.html');
      const coldTtiMs = Date.now() - navStart;

      // First-screen JSON metrics (before any tab click)
      const jsonReqs = page.networkEvents.filter(r => r.url.endsWith('.json'));
      const detailShardReqs = jsonReqs.filter(r => /\/(units|divisions)\/|units-index\.json|weapons\.json|global-mechanics\.json/.test(r.url));
      const firstScreenGzipBytes = jsonReqs.reduce((acc, r) => acc + (r.encodedDataLength || 0), 0);
      const tldrDomNodes = await page.evalJs('document.getElementsByTagName("*").length');

      if (!isWarmup && runIdx === WARMUP_RUNS && shotsDir) {
        await page.captureScreenshot(path.join(shotsDir, 'mobile-390x844-tldr.png'));
      }

      // Switch to Units tab (loads units-index.json)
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

      // Scroll to tail item (#750: Unit_Syn_0750 in C16.json) & measure COLD click skeleton + detail completion
      const coldClick = await page.evalJs(`(async () => {
        window.__WARNERD_WEB_API__.scrollUnitsToBottom();
        await new Promise(r => requestAnimationFrame(r));
        const btn = document.querySelector('button[data-unit-id="Unit_Syn_0750"]');
        if (!btn) throw new Error('Tail unit Unit_Syn_0750 not rendered in virtual viewport');

        const t0 = performance.now();
        btn.click();
        const hasSkeletonSync = Boolean(document.querySelector('[data-unit-detail-for="Unit_Syn_0750"] [data-skeleton="1"]'));
        const skeletonMs = performance.now() - t0;

        const detailMs = await new Promise((resolve, reject) => {
          const check = () => {
            const slot = document.querySelector('[data-unit-detail-for="Unit_Syn_0750"][data-detail-ready="1"]');
            if (slot) return resolve(performance.now() - t0);
            if (performance.now() - t0 > 5000) return reject(new Error('Cold detail timeout'));
            requestAnimationFrame(check);
          };
          requestAnimationFrame(check);
        });
        const unitsDomNodes = document.getElementsByTagName('*').length;
        return { hasSkeletonSync, skeletonMs, detailMs, unitsDomNodes };
      })()`);
      assert.strictEqual(coldClick.hasSkeletonSync, true, 'Cold click must mount skeleton synchronously');

      if (!isWarmup && runIdx === WARMUP_RUNS && shotsDir) {
        await page.captureScreenshot(path.join(shotsDir, 'mobile-390x844-units-expanded.png'));
      }

      // Measure WARM click on tail item (#750) (collapse -> reopen from verified cache)
      const warmClickMs = await page.evalJs(`(async () => {
        document.querySelector('button[data-unit-id="Unit_Syn_0750"]').click();
        await new Promise(r => requestAnimationFrame(r));
        const t0 = performance.now();
        document.querySelector('button[data-unit-id="Unit_Syn_0750"]').click();
        return await new Promise((resolve, reject) => {
          const check = () => {
            const slot = document.querySelector('[data-unit-detail-for="Unit_Syn_0750"][data-detail-ready="1"]');
            if (slot) return resolve(performance.now() - t0);
            if (performance.now() - t0 > 2000) return reject(new Error('Warm detail timeout'));
            requestAnimationFrame(check);
          };
          requestAnimationFrame(check);
        });
      })()`);

      // Measure 5-perspective switching (TLDR <-> Units <-> Divisions <-> Weapons <-> Mechanics)
      // Pre-touch weapons & mechanics once so steady-state 5-perspective switching is cleanly measured,
      // AND verify initial lazy switch is also fast.
      const fiveTab = await page.evalJs(`(async () => {
        const tabs = ['divisions', 'weapons', 'mechanics', 'tldr', 'units'];
        const times = [];
        for (const tab of tabs) {
          const t0 = performance.now();
          document.querySelector('button[data-tab="' + tab + '"]').click();
          await new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)));
          // Wait if shard loading skeleton active
          while (document.querySelector('#mainContent > .skeleton-box')) {
            await new Promise(r => requestAnimationFrame(r));
          }
          times.push(performance.now() - t0);
        }
        return { times, maxMs: Math.max(...times) };
      })()`);

      // Measure Search Debounce (120-150 ms), 0 ms Chip Filter, and Post-Debounce Bidirectional Redraw (750->1 and 1->750)
      const filterMetrics = await page.evalJs(`(async () => {
        const debounceConfigMs = window.__WARNERD_WEB_API__.getSearchDebounceMs();
        // Verify 0 ms chip filter synchronously updates filtered count
        const tChip0 = performance.now();
        document.querySelector('button[data-coal="NATO"]').click();
        const natoCount = window.__WARNERD_WEB_API__.getSessionSummary().filteredUnitsCount;
        const chipSyncMs = performance.now() - tChip0;
        document.querySelector('button[data-coal="ALL"]').click();

        // Measure 750 -> 1 debounce + redraw
        const inp = document.getElementById('searchInput');
        const tInput0 = performance.now();
        inp.value = 'Unit_Syn_0750';
        inp.dispatchEvent(new Event('input', { bubbles: true }));
        const countImmediatelyAfterInput = window.__WARNERD_WEB_API__.getSessionSummary().filteredUnitsCount;
        const tNarrowDone = await new Promise((resolve, reject) => {
          const check = () => {
            if (window.__WARNERD_WEB_API__.getSessionSummary().filteredUnitsCount === 1) {
              return resolve(performance.now());
            }
            if (performance.now() - tInput0 > 2000) return reject(new Error('Narrow search timeout'));
            requestAnimationFrame(check);
          };
          requestAnimationFrame(check);
        });
        const narrowTotalMs = tNarrowDone - tInput0;
        const narrowRedrawAfterDebounceMs = Math.max(0, narrowTotalMs - debounceConfigMs);

        // Measure 1 -> 750 restore redraw via search input clear (debounced)
        const tRestore0 = performance.now();
        inp.value = '';
        inp.dispatchEvent(new Event('input', { bubbles: true }));
        const tRestoreDone = await new Promise((resolve, reject) => {
          const check = () => {
            if (window.__WARNERD_WEB_API__.getSessionSummary().filteredUnitsCount === 750) {
              return resolve(performance.now());
            }
            if (performance.now() - tRestore0 > 2000) return reject(new Error('Restore search timeout'));
            requestAnimationFrame(check);
          };
          requestAnimationFrame(check);
        });
        const restoreTotalMs = tRestoreDone - tRestore0;
        const restoreRedrawAfterDebounceMs = Math.max(0, restoreTotalMs - debounceConfigMs);

        return {
          debounceConfigMs,
          natoCount,
          chipSyncMs,
          countImmediatelyAfterInput,
          narrowRedrawAfterDebounceMs,
          restoreRedrawAfterDebounceMs
        };
      })()`);

      assert.strictEqual(filterMetrics.countImmediatelyAfterInput, 750, 'Search must be debounced, not firing at 0 ms');
      assert(filterMetrics.natoCount > 0 && filterMetrics.natoCount < 750, 'Chip filter must narrow synchronously at 0 ms');

      if (!isWarmup) {
        samples.push({
          run: runIdx - WARMUP_RUNS + 1,
          firstScreenJsonCount: jsonReqs.length,
          firstScreenDetailCount: detailShardReqs.length,
          firstScreenGzipKB: round2(firstScreenGzipBytes / 1024),
          coldTtiMs: round2(coldTtiMs),
          coldClickSkeletonMs: round2(coldClick.skeletonMs),
          coldClickDetailMs: round2(coldClick.detailMs),
          warmClickDetailMs: round2(warmClickMs),
          fiveTabSwitchMaxMs: round2(fiveTab.maxMs),
          debounceMs: filterMetrics.debounceConfigMs,
          chipSyncMs: round2(filterMetrics.chipSyncMs),
          redraw750to1Ms: round2(filterMetrics.narrowRedrawAfterDebounceMs),
          redraw1to750Ms: round2(filterMetrics.restoreRedrawAfterDebounceMs),
          tldrDomNodes,
          unitsDomNodes: coldClick.unitsDomNodes
        });
      }
    } finally {
      await page.close();
    }
  }

  // Evaluate P50 <= gate AND P95 <= 1.35 * gate (web-security-v1 §7.1 & §7.2)
  const metricsSpec = [
    { key: 'firstScreenJsonCount', label: 'First-screen JSON requests', unit: 'req', gate: 2, p95Multiplier: 1.0 },
    { key: 'firstScreenDetailCount', label: 'First-screen detail shards', unit: 'req', gate: 0, p95Multiplier: 1.0 },
    { key: 'firstScreenGzipKB', label: 'First-screen JSON Gzip', unit: 'KB', gate: 45, p95Multiplier: 1.0 },
    { key: 'coldTtiMs', label: 'Cold TTI (local Gzip + 4x CPU)', unit: 'ms', gate: 800, p95Multiplier: 1.35 },
    { key: 'warmClickDetailMs', label: '750-unit warm click tail (#750)', unit: 'ms', gate: 150, p95Multiplier: 1.35 },
    { key: 'coldClickSkeletonMs', label: '750-unit cold click skeleton', unit: 'ms', gate: 50, p95Multiplier: 1.35 },
    { key: 'coldClickDetailMs', label: '750-unit cold click detail (#750)', unit: 'ms', gate: 350, p95Multiplier: 1.35 },
    { key: 'fiveTabSwitchMaxMs', label: '5-perspective switch (max)', unit: 'ms', gate: 200, p95Multiplier: 1.35 },
    { key: 'redraw750to1Ms', label: 'Filter redraw 750->1 (post-debounce)', unit: 'ms', gate: 150, p95Multiplier: 1.35 },
    { key: 'redraw1to750Ms', label: 'Filter redraw 1->750 (post-debounce)', unit: 'ms', gate: 150, p95Multiplier: 1.35 },
    { key: 'tldrDomNodes', label: 'TLDR DOM nodes', unit: 'nodes', gate: 1200, p95Multiplier: 1.0 },
    { key: 'unitsDomNodes', label: '750-unit + expanded DOM nodes', unit: 'nodes', gate: 2500, p95Multiplier: 1.0 }
  ];

  const summary = [];
  let allPassed = true;

  for (const spec of metricsSpec) {
    const raw = samples.map(s => s[spec.key]);
    const p50 = round2(percentile(raw, 50));
    const p95 = round2(percentile(raw, 95));
    const p95Limit = round2(spec.gate * spec.p95Multiplier);
    const pass = p50 <= spec.gate && p95 <= p95Limit;
    if (!pass) allPassed = false;
    summary.push({
      label: spec.label,
      unit: spec.unit,
      raw,
      p50,
      p95,
      gate: spec.gate,
      p95Limit,
      pass
    });
  }

  // Verify debounce range 120-150 ms
  const debounceVal = samples[0].debounceMs;
  const debouncePass = debounceVal >= 120 && debounceVal <= 150;
  if (!debouncePass) allPassed = false;

  return { samples, summary, debounceVal, debouncePass, allPassed };
}

// =========================================================================
// MAIN RUNNER
// =========================================================================

async function main() {
  const args = parseArgs(process.argv);
  const tempRoot = fs.mkdtempSync(path.join(os.tmpdir(), 'warnerd-w104b-'));
  const tempDataDir = path.join(tempRoot, 'data');
  const chromeProfileDir = path.join(tempRoot, 'chrome-profile');
  fs.mkdirSync(chromeProfileDir, { recursive: true });

  let serverInfo = null;
  let cdp = null;

  try {
    console.log('=== W1-04B Gate Suite Start ===');
    console.log('Environment: Node ' + process.version + ' | Chrome Headless CDP | 390x844 @2x | 4x CPU | CacheDisabled=true | Local Gzip');

    // 1. Static Hygiene Audit
    const hygieneResults = runStaticHygieneAudit();
    for (const r of hygieneResults) console.log('[PASS] ' + r);

    // 2. Generate Clean Fictional 79-div / 750-unit / 60-weapon / 16-country Benchmark Fixtures
    const bench = generateAllBenchmarks(tempDataDir);
    const manifestGz = zlib.gzipSync(bench.manifestInfo.buffer, { level: 6 }).byteLength;
    const indexGz = zlib.gzipSync(bench.primaryPair.indexInfo.buffer, { level: 6 }).byteLength;
    console.log(
      '[INFO] Synthetic benchmark generated (79 divs / 750 units / 60 weapons / 16 countries): ' +
      'manifest.json=' + bench.manifestInfo.sizeBytes + 'B (' + manifestGz + 'B gz), ' +
      'index.json=' + bench.primaryPair.indexInfo.sizeBytes + 'B (' + indexGz + 'B gz), ' +
      'first-screen gz=' + round2((manifestGz + indexGz) / 1024) + ' KB'
    );

    // 3. Start Local 127.0.0.1 Gzip Server with Full Production CSP Headers
    serverInfo = await startStaticServer(WEB_ROOT, tempDataDir);
    console.log('[INFO] Local Gzip + CSP server listening at ' + serverInfo.origin);

    // 4. Bridge v1.0.0 Contract & Security Matrix
    const bridgeChecks = await runBridgeContractMatrix(serverInfo, bench);
    for (const line of bridgeChecks) console.log(line);

    // 5. Launch Chrome Headless CDP & Run Browser Security Gates
    cdp = await launchChromeCdp(chromeProfileDir);
    const browserChecks = await runBrowserSecurityGates(cdp, serverInfo, bench, tempRoot, args.shotsDir);
    for (const line of browserChecks) console.log(line);

    // 6. Run W1-04 Deterministic Mobile Performance Gate (1 warmup + 5 cold contexts)
    console.log('\n=== W1-04 Mobile Performance Gate (1 warmup + 5 cold BrowserContexts, 390x844 @2x, 4x CPU) ===');
    const perf = await runMobilePerfGate(cdp, serverInfo, args.shotsDir);
    console.log('[INFO] Search debounce = ' + perf.debounceVal + ' ms (gate 120-150 ms): ' + (perf.debouncePass ? 'PASS' : 'FAIL'));
    console.log('Metric | Raw Samples (5 cold runs) | P50 | P95 | Gate (P50 / P95) | Verdict');
    console.log('---|---|---|---|---|---');
    for (const row of perf.summary) {
      console.log(
        row.label + ' (' + row.unit + ') | [' + row.raw.join(', ') + '] | ' +
        row.p50 + ' | ' + row.p95 + ' | <= ' + row.gate + ' / <= ' + row.p95Limit + ' | ' +
        (row.pass ? 'PASS' : 'FAIL')
      );
    }

    if (args.shotsDir) {
      console.log('\n[INFO] Key viewport screenshots saved to: ' + path.resolve(args.shotsDir));
    }

    if (!perf.allPassed) {
      throw new Error('One or more W1-04 mobile performance gates failed.');
    }

    console.log('\nW1_04B_GATES=PASS (Security Anti-Sampling Floor: ALL PASS | Mobile Perf W1-04: ALL PASS)');
  } finally {
    if (cdp) await cdp.shutdown();
    if (serverInfo) await serverInfo.close();
    // Retry cleanup briefly on Windows in case Chrome is releasing profile locks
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
  console.error('\nW1_04B_GATES=FAIL:', err && err.stack ? err.stack : err);
  process.exit(1);
});
