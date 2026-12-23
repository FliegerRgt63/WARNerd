'use strict';

/**
 * W1-04C-FE Automated Verification Suite for Desktop Embedded Templates
 * Targets:
 *   - dev/patch-notes-handoff/studio.html
 *   - dev/settings/settings.html
 *
 * Usage: node web/tests/w104c-desktop-templates.cjs
 *
 * Zero external npm dependencies; clean synthetic fixtures only; zero temp residue on exit.
 */

const assert = require('assert');
const fs = require('fs');
const os = require('os');
const path = require('path');
const { spawn } = require('child_process');
const { pathToFileURL } = require('url');

const REPO_ROOT = path.resolve(__dirname, '..', '..');
const STUDIO_HTML_PATH = path.join(REPO_ROOT, 'dev', 'patch-notes-handoff', 'studio.html');
const SETTINGS_HTML_PATH = path.join(REPO_ROOT, 'dev', 'settings', 'settings.html');

const XSS_BREAKOUT = '</script><script>window.__xss=1</script>';
const XSS_IMG = '<img src=x onerror=window.__xss=1>';
const XSS_SVG = '<svg/onload=window.__xss=1>';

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

function serializeIslandJson(obj) {
  return JSON.stringify(obj)
    .replace(/</g, '\\u003c')
    .replace(/\u2028/g, '\\u2028')
    .replace(/\u2029/g, '\\u2029');
}

function makeSyntheticPatchDoc(oldVer, newVer, opts) {
  const o = opts || {};
  const unitName = o.unitName || ('Synthetic Tank ' + newVer);
  const divZh = o.divZh || ('合成装甲师 ' + newVer);
  const divEn = o.divEn || ('Synthetic Armored Div ' + newVer);
  const unitId = o.unitId || ('SYN_UNIT_' + newVer.replace(/[^A-Za-z0-9]/g, '_'));
  const changeZh = o.changeZh || '价格：120 → 110';
  const changeEn = o.changeEn || 'Price: 120 → 110';
  const tldrZh = o.tldrZh || (unitName + ' 价格下调');
  const tldrEn = o.tldrEn || (unitName + ' price reduced');

  return {
    schemaVersion: 'warnerd-patch-diff-v2.2',
    engine: { devMode: false },
    old: { version: oldVer },
    new: { version: newVer },
    dlcCatalog: [{ id: 'vanilla', zh: '本体', en: 'Vanilla' }],
    stats: {
      divisions: 1,
      divisionsAdded: 0,
      divisionsRemoved: 0,
      units: 1,
      changes: 1,
      good: 1,
      bad: 0,
      neutral: 0
    },
    units: [
      {
        id: unitId,
        name: unitName,
        country: 'US',
        coalition: 'NATO',
        factory: 'Tanks',
        dlc: 'vanilla',
        entityAdded: false,
        entityRemoved: false,
        good: 1,
        bad: 0,
        neutral: 0,
        changes: [{ zh: changeZh, en: changeEn, cls: 'good' }]
      }
    ],
    divisionUnitRefs: [],
    divisions: [
      {
        id: 'SYN_DIV_01',
        zh: divZh,
        en: divEn,
        country: 'US',
        coalition: 'NATO',
        dlc: 'vanilla',
        added: false,
        removed: false,
        slotCosts: [],
        units: [
          {
            id: unitId,
            addedToDiv: false,
            removedFromDiv: false,
            isTransport: false,
            ruleChanges: []
          }
        ]
      }
    ],
    weapons: [],
    tldr: {
      sections: [
        {
          zh: '北约汇总',
          en: 'NATO Highlights',
          coalition: 'NATO',
          entries: [
            {
              legacyUnitName: unitName,
              zh: tldrZh,
              en: tldrEn,
              polarity: 'good',
              dlcs: ['vanilla'],
              changeKind: 'stat_change',
              entityType: 'unit',
              entityCountry: 'US',
              relatedCountries: ['US'],
              compact: true,
              weaponId: ''
            }
          ]
        }
      ]
    }
  };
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
    try { proc.kill(); } catch (_e) {}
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

  async function createPage(preloadScript) {
    const { browserContextId } = await send('Target.createBrowserContext', { disposeOnDetach: true });
    const { targetId } = await send('Target.createTarget', { url: 'about:blank', browserContextId });
    const { sessionId } = await send('Target.attachToTarget', { targetId, flatten: true });

    const consoleErrors = [];
    const exceptions = [];
    const networkUrls = [];
    let loadResolve = null;

    const onEvent = msg => {
      if (msg.sessionId !== sessionId) return;
      if (msg.method === 'Runtime.exceptionThrown') {
        exceptions.push((msg.params.exceptionDetails && msg.params.exceptionDetails.text) || 'exception');
      } else if (msg.method === 'Runtime.consoleAPICalled' && msg.params.type === 'error') {
        consoleErrors.push((msg.params.args || []).map(a => a.value || a.description || '').join(' '));
      } else if (msg.method === 'Network.requestWillBeSent') {
        networkUrls.push(msg.params.request.url);
      } else if (msg.method === 'Page.loadEventFired' && loadResolve) {
        const fn = loadResolve;
        loadResolve = null;
        fn();
      }
    };
    eventHandlers.add(onEvent);

    await send('Page.enable', {}, sessionId);
    await send('Runtime.enable', {}, sessionId);
    await send('Network.enable', {}, sessionId);

    const cspCollectorScript = `
      window.__cspViolations = [];
      document.addEventListener('securitypolicyviolation', function(ev) {
        window.__cspViolations.push({
          violatedDirective: ev.violatedDirective,
          effectiveDirective: ev.effectiveDirective,
          blockedURI: ev.blockedURI
        });
      });
    `;
    await send('Page.addScriptToEvaluateOnNewDocument', { source: cspCollectorScript }, sessionId);
    if (preloadScript) {
      await send('Page.addScriptToEvaluateOnNewDocument', { source: preloadScript }, sessionId);
    }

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

    const navigate = async url => {
      const loaded = new Promise(resolve => { loadResolve = resolve; });
      await send('Page.navigate', { url }, sessionId);
      await Promise.race([loaded, delay(10000)]);
      await evalJs('new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)))');
    };

    const close = async () => {
      eventHandlers.delete(onEvent);
      try { await send('Target.closeTarget', { targetId }); } catch (_e) {}
      try { await send('Target.disposeBrowserContext', { browserContextId }); } catch (_e) {}
    };

    return { evalJs, navigate, consoleErrors, exceptions, networkUrls, close };
  }

  async function shutdown() {
    try { await send('Browser.close'); } catch (_e) {}
    try { ws.close(); } catch (_e) {}
    try { proc.kill(); } catch (_e) {}
  }

  return { createPage, shutdown };
}

const WEBVIEW2_MOCK_PRELOAD = `
(function() {
  const listeners = [];
  const sent = [];
  window.__mockWebView = {
    sent,
    dispatch(data) {
      for (const fn of listeners.slice()) {
        fn({ data });
      }
    },
    clearSent() {
      sent.length = 0;
    }
  };
  window.chrome = window.chrome || {};
  window.chrome.webview = {
    postMessage(msg) {
      sent.push(JSON.parse(JSON.stringify(msg)));
    },
    addEventListener(type, fn) {
      if (type === 'message' && typeof fn === 'function') listeners.push(fn);
    },
    removeEventListener(type, fn) {
      const i = listeners.indexOf(fn);
      if (i >= 0) listeners.splice(i, 1);
    }
  };
})();
`;

// =========================================================================
// 1. Static Template Security & Contract Hygiene Checks
// =========================================================================

function runStaticTemplateChecks() {
  const studioRaw = fs.readFileSync(STUDIO_HTML_PATH, 'utf8');
  const settingsRaw = fs.readFileSync(SETTINGS_HTML_PATH, 'utf8');

  function assertNoPublicUrls(html, name) {
    const urls = html.match(/https?:\/\/[^"'\s<>`;]+/gi) || [];
    for (const u of urls) {
      const m = u.match(/^https?:\/\/([^/:?#;]+)/i);
      const host = m ? m[1].toLowerCase() : '';
      assert(host.endsWith('.local'), name + ' contains non-.local URL: ' + u);
    }
    assert(!/file:\/\/\//i.test(html), name + ' must not contain file:/// paths');
  }

  function assertStrictOfflineCsp(html, name, requiredTokens) {
    const m = html.match(/<meta\s+http-equiv="Content-Security-Policy"\s+content="([^"]+)"/i);
    assert(m, name + ' missing Content-Security-Policy meta tag');
    const csp = m[1];
    for (const tok of [
      "default-src 'none'",
      "connect-src 'none'",
      "object-src 'none'",
      "base-uri 'none'",
      "form-action 'none'",
      "frame-src 'none'"
    ].concat(requiredTokens)) {
      assert(csp.includes(tok), name + ' CSP missing directive/token: ' + tok);
    }
    assert(!csp.includes("'unsafe-eval'"), name + ' CSP must forbid unsafe-eval');
    assert(!/\s\*(?:\s|;|$)/.test(csp), name + ' CSP must not contain wildcard *');
  }

  assertNoPublicUrls(studioRaw, 'studio.html');
  assertNoPublicUrls(settingsRaw, 'settings.html');

  assertStrictOfflineCsp(studioRaw, 'studio.html', [
    'https://warnerd-assets.local',
    'data:'
  ]);
  assertStrictOfflineCsp(settingsRaw, 'settings.html', [
    'https://warnerd-assets.local',
    'https://warnerd-background.local'
  ]);

  assert(
    studioRaw.includes('<script type="application/json" id="warnerd-offline-snapshot">null</script>'),
    'studio.html missing warnerd-offline-snapshot JSON data island placeholder'
  );
  assert(studioRaw.includes('const exportDocument = null;'), 'studio.html must preserve legacy const exportDocument = null; placeholder');
  assert(
    studioRaw.includes('<link rel="stylesheet" href="https://warnerd-assets.local/fonts/warnerd-fonts.css">'),
    'studio.html must preserve font stylesheet link for host export replacement'
  );
  assert(
    settingsRaw.includes('<link rel="stylesheet" href="../../assets/fonts/warnerd-fonts.css">'),
    'settings.html must preserve font stylesheet link for SettingsHost.cs replacement'
  );

  // Verify single centralized WebView2 touchpoint in each template
  const studioChromeRefs = studioRaw.match(/window\.chrome(?:\?\.|\.)webview/g) || [];
  const settingsChromeRefs = settingsRaw.match(/window\.chrome(?:\?\.|\.)webview/g) || [];
  assert(studioChromeRefs.length <= 3, 'studio.html should centralize window.chrome.webview inside WARNerdBridge adapter (found ' + studioChromeRefs.length + ')');
  assert(settingsChromeRefs.length <= 3, 'settings.html should centralize window.chrome.webview inside WARNerdBridge adapter (found ' + settingsChromeRefs.length + ')');

  console.log('[PASS] Static hygiene: studio.html & settings.html offline CSP, zero public/file URLs, data-island + legacy placeholders, centralized bridge');
  return { studioRaw, settingsRaw };
}

// =========================================================================
// 2. Headless Chrome CDP Tests: studio.html
// =========================================================================

async function runStudioTests(cdp, studioRaw, tempDir) {
  const studioOfflineBase = studioRaw.replace(
    '<link rel="stylesheet" href="https://warnerd-assets.local/fonts/warnerd-fonts.css">',
    ''
  );

  // --- Test 2A: Offline JSON Data Island Priority + </script> Breakout Prevention + Read-Only + CSP ---
  {
    const islandDoc = makeSyntheticPatchDoc('v100-island', 'v200-island', {
      unitName: 'Unit ' + XSS_BREAKOUT + ' ' + XSS_IMG,
      divZh: '师团 ' + XSS_SVG,
      divEn: 'Div ' + XSS_SVG,
      changeZh: '火力：10 → 20 ' + XSS_BREAKOUT,
      changeEn: 'Power: 10 → 20 ' + XSS_BREAKOUT,
      tldrZh: '要点 ' + XSS_BREAKOUT,
      tldrEn: 'Note ' + XSS_BREAKOUT
    });
    const decoyLegacyDoc = makeSyntheticPatchDoc('v001-decoy', 'v002-decoy', {
      unitName: 'DECOY_LEGACY_UNIT'
    });

    const html = studioOfflineBase
      .replace(
        '<script type="application/json" id="warnerd-offline-snapshot">null</script>',
        '<script type="application/json" id="warnerd-offline-snapshot">' + serializeIslandJson(islandDoc) + '</script>'
      )
      .replace(
        'const exportDocument = null;',
        'const exportDocument = ' + serializeIslandJson(decoyLegacyDoc) + ';'
      );

    const filePath = path.join(tempDir, 'studio-offline-island.html');
    fs.writeFileSync(filePath, html, 'utf8');

    const page = await cdp.createPage(null);
    try {
      await page.navigate(pathToFileURL(filePath).href);
      const res = await page.evalJs(`(() => {
        const caps = window.WARNerdBridge.getCapabilities();
        const r10 = window.__R10__.getState();
        const app = window.__PATCH_APP__.getState();
        // Open first division to inspect rendered unit card text & read-only controls
        const headBtn = document.querySelector('[data-toggle-div]');
        if (headBtn) headBtn.click();
        const unitNameText = (document.querySelector('.u-name') || {}).textContent || '';
        const detailBtns = document.querySelectorAll('.u-detail-btn').length;
        const htmlExpItem = document.querySelector('[data-exp="html"]');
        const genInvoke = window.WARNerdBridge.invoke('studio.generate', { oldVer: 'a', newVer: 'b' });
        // Switch to TLDR view to verify offline browsing works
        document.querySelector('[data-view="tldr"]').click();
        const tldrText = (document.querySelector('.tldr-item') || {}).textContent || '';
        return {
          xss: typeof window.__xss,
          runtime: caps.runtime,
          transport: caps.transport,
          canFetch: caps.canFetchSameOriginData,
          canExportHtml: caps.canExportOfflineHtml,
          snapshotSource: window.WARNerdBridge.getOfflineSnapshotSource(),
          loadedOld: r10.loadedOld,
          loadedNew: r10.loadedNew,
          offlineExport: r10.offlineExport,
          appKey: app.key,
          unitNameText,
          tldrText,
          detailBtns,
          btnOldDisabled: document.getElementById('btnOld').disabled,
          btnGenDisabled: document.getElementById('btnGenerate').disabled,
          btnGenHidden: document.getElementById('btnGenerate').hidden,
          htmlExpDisabled: htmlExpItem ? htmlExpItem.disabled : false,
          htmlExpHidden: htmlExpItem ? htmlExpItem.hidden : false,
          genInvokeOk: genInvoke.ok,
          genInvokeCode: genInvoke.error ? genInvoke.error.code : null,
          injectedImgs: document.querySelectorAll('img[onerror]').length,
          cspViolations: window.__cspViolations.slice()
        };
      })()`);

      assert.strictEqual(res.xss, 'undefined', 'XSS executed from data island!');
      assert.strictEqual(res.runtime, 'desktop-offline-export');
      assert.strictEqual(res.transport, 'embedded-static');
      assert.strictEqual(res.canFetch, false);
      assert.strictEqual(res.canExportHtml, false);
      assert.strictEqual(res.snapshotSource, 'data-island');
      assert.strictEqual(res.loadedOld, 'v100-island', 'Data island MUST take priority over legacy exportDocument');
      assert.strictEqual(res.loadedNew, 'v200-island');
      assert.strictEqual(res.offlineExport, true);
      assert(res.unitNameText.includes(XSS_BREAKOUT), 'Escaped literal </script> payload should render as safe text');
      assert(res.tldrText.includes('要点'), 'Offline TL;DR view should render');
      assert.strictEqual(res.detailBtns, 0, 'Offline export must hide host-only unit detail buttons');
      assert.strictEqual(res.btnOldDisabled, true);
      assert.strictEqual(res.btnGenDisabled, true);
      assert.strictEqual(res.btnGenHidden, true);
      assert.strictEqual(res.htmlExpDisabled, true);
      assert.strictEqual(res.htmlExpHidden, true);
      assert.strictEqual(res.genInvokeOk, false);
      assert.strictEqual(res.genInvokeCode, 'CAPABILITY_UNSUPPORTED');
      assert.strictEqual(res.injectedImgs, 0);
      assert.strictEqual(res.cspViolations.length, 0, 'Expected 0 CSP violations: ' + JSON.stringify(res.cspViolations));
      assert.strictEqual(page.consoleErrors.length, 0, 'Console errors: ' + JSON.stringify(page.consoleErrors));
      assert.strictEqual(page.exceptions.length, 0, 'Exceptions: ' + JSON.stringify(page.exceptions));
      const externalReqs = page.networkUrls.filter(u => /^https?:/i.test(u));
      assert.strictEqual(externalReqs.length, 0, 'Offline export made external HTTP(S) requests: ' + JSON.stringify(externalReqs));

      // Negative CSP probe executed in an async page macrotask (outside DevTools Runtime.evaluate stack bypass)
      const negCsp = await page.evalJs(`(async () => {
        const s = document.createElement('script');
        s.textContent = \`setTimeout(async function() {
          let evalBlocked = false;
          try { (0, eval)('1+1'); } catch (_e) { evalBlocked = true; }
          let fetchBlocked = false;
          try { await fetch('https://example.invalid/probe'); } catch (_e) { fetchBlocked = true; }
          await new Promise(r => setTimeout(r, 80));
          window.__cspNegResult = { evalBlocked, fetchBlocked, violations: window.__cspViolations.length };
        }, 0);\`;
        document.body.appendChild(s);
        const start = Date.now();
        while (!window.__cspNegResult && Date.now() - start < 3000) {
          await new Promise(r => setTimeout(r, 20));
        }
        return window.__cspNegResult;
      })()`);
      assert(negCsp, 'CSP negative probe did not complete');
      assert.strictEqual(negCsp.evalBlocked, true, 'CSP must block eval()');
      assert.strictEqual(negCsp.fetchBlocked, true, 'CSP connect-src none must block external fetch()');
      assert(negCsp.violations >= 2, 'Expected >=2 CSP violation events from negative probes, got ' + negCsp.violations);
      console.log('[PASS] studio.html offline JSON data island priority, </script> breakout prevention, read-only enforcement, 0 external reqs, CSP pos+neg');
    } finally {
      await page.close();
    }
  }

  // --- Test 2B: Offline JSON Data Island Prototype Pollution Fail-Closed ---
  {
    const html = studioOfflineBase.replace(
      '<script type="application/json" id="warnerd-offline-snapshot">null</script>',
      '<script type="application/json" id="warnerd-offline-snapshot">{"__proto__":{"polluted":true},"schemaVersion":"warnerd-patch-diff-v2.2"}</script>'
    );
    const filePath = path.join(tempDir, 'studio-offline-proto.html');
    fs.writeFileSync(filePath, html, 'utf8');

    const page = await cdp.createPage(null);
    try {
      await page.navigate(pathToFileURL(filePath).href);
      const res = await page.evalJs(`({
        polluted: ({}).polluted,
        loadedOld: window.__R10__.getState().loadedOld,
        offlineExport: window.__R10__.getState().offlineExport,
        runtime: window.WARNerdBridge.getCapabilities().runtime
      })`);
      assert.strictEqual(res.polluted, undefined, 'Object.prototype must not be polluted');
      assert.strictEqual(res.loadedOld, '', 'Poisoned data island must fail closed without loading');
      assert.strictEqual(res.offlineExport, true);
      assert.strictEqual(res.runtime, 'desktop-offline-export');
      assert.strictEqual(page.exceptions.length, 0);
      console.log('[PASS] studio.html offline JSON data island rejects __proto__ pollution fail-closed');
    } finally {
      await page.close();
    }
  }

  // --- Test 2C: Legacy const exportDocument Compatibility Fallback ---
  {
    const legacyDoc = makeSyntheticPatchDoc('v10-legacy', 'v20-legacy', {
      unitName: 'Legacy Compat Unit'
    });
    const html = studioOfflineBase.replace(
      'const exportDocument = null;',
      'const exportDocument = ' + serializeIslandJson(legacyDoc) + ';'
    );
    const filePath = path.join(tempDir, 'studio-offline-legacy.html');
    fs.writeFileSync(filePath, html, 'utf8');

    const page = await cdp.createPage(null);
    try {
      await page.navigate(pathToFileURL(filePath).href);
      const res = await page.evalJs(`({
        runtime: window.WARNerdBridge.getCapabilities().runtime,
        source: window.WARNerdBridge.getOfflineSnapshotSource(),
        r10: window.__R10__.getState(),
        app: window.__PATCH_APP__.getState(),
        csp: window.__cspViolations.length
      })`);
      assert.strictEqual(res.runtime, 'desktop-offline-export');
      assert.strictEqual(res.source, 'legacy-export-document');
      assert.strictEqual(res.r10.loadedOld, 'v10-legacy');
      assert.strictEqual(res.r10.loadedNew, 'v20-legacy');
      assert.strictEqual(res.r10.offlineExport, true);
      assert.strictEqual(res.app.key, 'v10-legacy → v20-legacy');
      assert.strictEqual(res.csp, 0);
      assert.strictEqual(page.consoleErrors.length, 0);
      assert.strictEqual(page.exceptions.length, 0);
      console.log('[PASS] studio.html legacy const exportDocument fallback preserved cleanly');
    } finally {
      await page.close();
    }
  }

  // --- Test 2D: Desktop WebView2 Dual-Track Bridge, Proto Pollution/Protocol Rejection & reqId/seq Stale Protection ---
  {
    const filePath = path.join(tempDir, 'studio-webview2.html');
    fs.writeFileSync(filePath, studioOfflineBase, 'utf8');

    const docV1V2 = makeSyntheticPatchDoc('v1', 'v2', { unitId: 'U_V1V2', unitName: 'Tank V2' });
    const docV2V3 = makeSyntheticPatchDoc('v2', 'v3', { unitId: 'U_V2V3', unitName: 'Tank V3' });
    const docV3V4 = makeSyntheticPatchDoc('v3', 'v4', { unitId: 'U_V3V4', unitName: 'Tank V4' });

    const page = await cdp.createPage(WEBVIEW2_MOCK_PRELOAD);
    try {
      await page.navigate(pathToFileURL(filePath).href);
      const res = await page.evalJs(`(() => {
        const docV1V2 = ${JSON.stringify(docV1V2)};
        const docV2V3 = ${JSON.stringify(docV2V3)};
        const docV3V4 = ${JSON.stringify(docV3V4)};
        const caps = window.WARNerdBridge.getCapabilities();
        const mock = window.__mockWebView;

        // 1. Legacy inbound: versions
        mock.dispatch({
          type: 'versions',
          versions: [
            { id: 'v1', date: '2026-01-01', tag: 'RELEASE' },
            { id: 'v2', date: '2026-02-01', tag: 'RELEASE' },
            { id: 'v3', date: '2026-03-01', tag: 'RELEASE' },
            { id: 'v4', date: '2026-04-01', tag: 'CURRENT' }
          ],
          oldVer: 'v1',
          newVer: 'v2',
          lang: 'zh',
          cyan: false,
          round: false
        });

        // Outbound: generate via UI click
        document.getElementById('btnGenerate').click();
        const sentAfterGen = mock.sent.slice();

        // 2. New warnerd-bridge-v1 inbound: appearance (event) + toast (action)
        mock.dispatch({
          protocol: 'warnerd-bridge-v1',
          type: 'event',
          id: null,
          event: 'studio.appearance',
          seq: 1,
          payload: { lang: 'en', cyan: true, round: true },
          timestampUtc: '2026-12-23T00:00:00.000Z'
        });
        mock.dispatch({
          protocol: 'warnerd-bridge-v1',
          type: 'event',
          id: null,
          action: 'studio.toast',
          seq: 2,
          payload: { message: 'Dual-track toast OK' },
          timestampUtc: '2026-12-23T00:00:01.000Z'
        });
        const afterAppearance = window.__R10__.getState();
        const toastAfterV1 = document.getElementById('toast').textContent;

        // 3. Stale response protection: Legacy reqId out-of-order
        mock.clearSent();
        mock.dispatch({ type: 'loading', reqId: 10, oldVer: 'v1', newVer: 'v2', stageZh: 'old', stageEn: 'old' });
        mock.dispatch({ type: 'loading', reqId: 11, oldVer: 'v2', newVer: 'v3', stageZh: 'new', stageEn: 'new' });
        // Stale reqId=10 loading, report, error MUST all be dropped
        mock.dispatch({ type: 'loading', reqId: 10, oldVer: 'v1', newVer: 'v2', stageZh: 'stale', stageEn: 'stale' });
        mock.dispatch({ type: 'report', reqId: 10, oldVer: 'v1', newVer: 'v2', lang: 'en', cyan: true, round: true, elapsedMs: 12, cacheHit: false, doc: docV1V2 });
        mock.dispatch({ type: 'error', reqId: 10, message: 'stale failure' });
        const midReqIdState = window.__R10__.getState();
        const sentDuringStale = mock.sent.slice();

        // Current reqId=11 report MUST be accepted and emit 'rendered'
        mock.dispatch({ type: 'report', reqId: 11, oldVer: 'v2', newVer: 'v3', lang: 'en', cyan: true, round: true, elapsedMs: 25, cacheHit: true, doc: docV2V3 });
        const afterReq11State = window.__R10__.getState();
        const sentAfterReq11 = mock.sent.slice();

        // Late reqId=10 report after reqId=11 finished MUST still be dropped
        mock.clearSent();
        mock.dispatch({ type: 'report', reqId: 10, oldVer: 'v1', newVer: 'v2', doc: docV1V2 });
        const afterLateReq10 = window.__R10__.getState();

        // 4. Stale response protection: warnerd-bridge-v1 seq out-of-order
        mock.dispatch({ protocol: 'warnerd-bridge-v1', type: 'event', id: null, action: 'studio.loading', seq: 20, payload: { oldVer: 'v1', newVer: 'v2', stageEn: 's20' } });
        mock.dispatch({ protocol: 'warnerd-bridge-v1', type: 'event', id: null, action: 'studio.loading', seq: 22, payload: { oldVer: 'v3', newVer: 'v4', stageEn: 's22' } });
        // Stale seq=21 report & error MUST be dropped
        mock.dispatch({ protocol: 'warnerd-bridge-v1', type: 'event', id: null, action: 'studio.report', seq: 21, payload: { oldVer: 'v1', newVer: 'v2', doc: docV1V2 } });
        mock.dispatch({ protocol: 'warnerd-bridge-v1', type: 'response', id: 'req-000021', seq: 21, action: 'studio.generate', ok: false, data: null, error: { code: 'TIMEOUT', detailSanitized: 'stale timeout' } });
        const midSeqState = window.__R10__.getState();

        // Current seq=23 report MUST be accepted
        mock.clearSent();
        mock.dispatch({ protocol: 'warnerd-bridge-v1', type: 'event', id: null, action: 'studio.report', seq: 23, payload: { oldVer: 'v3', newVer: 'v4', lang: 'en', cyan: true, round: true, elapsedMs: 40, cacheHit: false, doc: docV3V4 } });
        const afterSeq23State = window.__R10__.getState();
        const sentAfterSeq23 = mock.sent.slice();

        // Late seq=22 report MUST be dropped
        mock.dispatch({ protocol: 'warnerd-bridge-v1', type: 'event', id: null, action: 'studio.report', seq: 22, payload: { oldVer: 'v1', newVer: 'v2', doc: docV1V2 } });
        const afterLateSeq22 = window.__R10__.getState();

        // 5. Outbound studio.unit & studio.exportHtml through unified adapter
        mock.clearSent();
        document.querySelector('[data-toggle-div]').click();
        document.querySelector('[data-open-unit]').click();
        document.querySelector('[data-exp="html"]').click();
        const sentUnitAndExport = mock.sent.slice();

        // 6. Legacy unnumbered report fallback (current C# PatchPage sends report without reqId/seq)
        mock.clearSent();
        mock.dispatch({ type: 'report', lang: 'zh', cyan: false, round: false, oldVer: 'v1', newVer: 'v2', elapsedMs: 10, cacheHit: true, doc: docV1V2 });
        const afterUnnumberedLegacy = window.__R10__.getState();

        // 7. Prototype pollution, invalid protocol, unknown action rejections
        const rejBefore = window.WARNerdBridge.getSecurityRejections().length;
        mock.dispatch('{"protocol":"warnerd-bridge-v1","type":"event","id":null,"action":"studio.toast","seq":30,"payload":{"__proto__":{"polluted":true},"message":"x"}}');
        mock.dispatch('{"type":"toast","constructor":{"polluted":true},"message":"x"}');
        mock.dispatch('{"type":"toast","prototype":{"polluted":true},"message":"x"}');
        mock.dispatch({ protocol: 'evil-protocol-v9', type: 'event', id: null, action: 'studio.toast', seq: 31, payload: { message: 'bad' } });
        mock.dispatch({ protocol: 'warnerd-bridge-v1', type: 'event', id: null, action: 'evil.exec', seq: 32, payload: {} });
        const badInvoke = window.WARNerdBridge.invoke('evil.exec', {});
        const badProtoInvoke = window.WARNerdBridge.invoke('studio.generate', JSON.parse('{"__proto__":{"polluted":true}}'));
        const rejAfter = window.WARNerdBridge.getSecurityRejections().length;

        return {
          runtime: caps.runtime,
          sentAfterGen,
          afterAppearance,
          toastAfterV1,
          midReqIdState,
          sentDuringStale,
          afterReq11State,
          sentAfterReq11,
          afterLateReq10,
          midSeqState,
          afterSeq23State,
          sentAfterSeq23,
          afterLateSeq22,
          sentUnitAndExport,
          afterUnnumberedLegacy,
          polluted: ({}).polluted,
          badInvokeCode: badInvoke.error && badInvoke.error.code,
          badProtoInvokeCode: badProtoInvoke.error && badProtoInvoke.error.code,
          rejDelta: rejAfter - rejBefore,
          cspViolations: window.__cspViolations.slice()
        };
      })()`);

      assert.strictEqual(res.runtime, 'desktop-webview2');
      assert.deepStrictEqual(res.sentAfterGen, [{ type: 'generate', oldVer: 'v1', newVer: 'v2' }]);
      assert.strictEqual(res.afterAppearance.lang, 'en');
      assert.strictEqual(res.afterAppearance.theme, 'wuling');
      assert.strictEqual(res.afterAppearance.round, true);
      assert.strictEqual(res.toastAfterV1, 'Dual-track toast OK');

      assert.strictEqual(res.midReqIdState.phase, 'loading');
      assert.strictEqual(res.midReqIdState.oldVer, 'v2');
      assert.strictEqual(res.midReqIdState.newVer, 'v3');
      assert.strictEqual(res.midReqIdState.loadedOld, '');
      assert.strictEqual(res.sentDuringStale.length, 0, 'Stale report must not send rendered');

      assert.strictEqual(res.afterReq11State.loadedOld, 'v2');
      assert.strictEqual(res.afterReq11State.loadedNew, 'v3');
      assert.deepStrictEqual(res.sentAfterReq11, ['rendered']);
      assert.strictEqual(res.afterLateReq10.loadedNew, 'v3', 'Late reqId=10 must not overwrite v3');

      assert.strictEqual(res.midSeqState.phase, 'loading');
      assert.strictEqual(res.midSeqState.oldVer, 'v3');
      assert.strictEqual(res.midSeqState.newVer, 'v4');
      assert.strictEqual(res.afterSeq23State.loadedOld, 'v3');
      assert.strictEqual(res.afterSeq23State.loadedNew, 'v4');
      assert.deepStrictEqual(res.sentAfterSeq23, ['rendered']);
      assert.strictEqual(res.afterLateSeq22.loadedNew, 'v4', 'Late seq=22 must not overwrite seq=23');

      assert.deepStrictEqual(res.sentUnitAndExport[0], { unit: 'U_V3V4', old: false });
      assert.strictEqual(res.sentUnitAndExport[1].type, 'exportHtml');
      assert.strictEqual(res.sentUnitAndExport[1].oldVer, 'v3');
      assert.strictEqual(res.sentUnitAndExport[1].newVer, 'v4');

      assert.strictEqual(res.afterUnnumberedLegacy.loadedOld, 'v1');
      assert.strictEqual(res.afterUnnumberedLegacy.loadedNew, 'v2');
      assert.strictEqual(res.afterUnnumberedLegacy.lang, 'zh');

      assert.strictEqual(res.polluted, undefined);
      assert.strictEqual(res.badInvokeCode, 'ACTION_FORBIDDEN');
      assert.strictEqual(res.badProtoInvokeCode, 'CONTRACT_SCHEMA_INVALID');
      assert(res.rejDelta >= 7, 'Expected >=7 security rejections, got ' + res.rejDelta);
      assert.strictEqual(res.cspViolations.length, 0);
      assert.strictEqual(page.consoleErrors.length, 0, 'Console errors: ' + JSON.stringify(page.consoleErrors));
      assert.strictEqual(page.exceptions.length, 0, 'Exceptions: ' + JSON.stringify(page.exceptions));
      const externalReqs = page.networkUrls.filter(u => /^https?:/i.test(u));
      assert.strictEqual(externalReqs.length, 0, 'Desktop WebView2 studio made external requests: ' + JSON.stringify(externalReqs));

      console.log('[PASS] studio.html desktop dual-track bridge, outbound/inbound parity, proto/protocol rejections, reqId/seq stale drops, 0 CSP violations');
    } finally {
      await page.close();
    }
  }
}

// =========================================================================
// 3. Headless Chrome CDP Tests: settings.html
// =========================================================================

async function runSettingsTests(cdp, settingsRaw, tempDir) {
  // Strip only relative font stylesheet link in temp harness copy so file:// test in tempDir has 0 unrelated 404 console noise
  const settingsHarness = settingsRaw.replace(
    '<link rel="stylesheet" href="../../assets/fonts/warnerd-fonts.css">',
    ''
  );
  const filePath = path.join(tempDir, 'settings-harness.html');
  fs.writeFileSync(filePath, settingsHarness, 'utf8');

  // --- Test 3A: Desktop WebView2 Dual-Track Bridge (v1 + legacy), 9 Fields, 15s Trial/Rollback, Proto Pollution & CSP ---
  {
    const page = await cdp.createPage(WEBVIEW2_MOCK_PRELOAD);
    try {
      await page.navigate(pathToFileURL(filePath).href);
      const res = await page.evalJs(`(async () => {
        const mock = window.__mockWebView;
        const caps = window.WARNerdBridge.getCapabilities();
        const initialSent = mock.sent.slice();

        // 1. New warnerd-bridge-v1 settings.init
        mock.clearSent();
        const initSettings = { mode: 0, size: '1280x800', remember: true, language: 0, theme: 0, corners: 0, layout: 0, art: 0, shade: 75 };
        mock.dispatch({
          protocol: 'warnerd-bridge-v1',
          type: 'event',
          id: null,
          event: 'settings.init',
          seq: 1,
          payload: { files: [''], settings: initSettings, draft: null, recovered: false },
          timestampUtc: '2026-12-23T00:00:00.000Z'
        });
        const sentAfterInit = mock.sent.slice();
        const inertAfterInit = $('app').inert;

        // 2. Dual-track settings.language: warnerd-bridge-v1 (action) -> EN, then legacy -> ZH
        mock.dispatch({
          protocol: 'warnerd-bridge-v1',
          type: 'event',
          id: null,
          action: 'settings.language',
          seq: 2,
          payload: { language: 1 },
          timestampUtc: '2026-12-23T00:00:01.000Z'
        });
        const langAfterV1 = { draftLang: draft.language, docLang: document.documentElement.lang };
        mock.dispatch({ type: 'language', language: 0 });
        const langAfterLegacy = { draftLang: draft.language, docLang: document.documentElement.lang };

        // 3. Edit non-display fields -> draft + apply -> warnerd-bridge-v1 BridgeResponse (settings.apply -> saved)
        mock.clearSent();
        $('theme').children[1].click();
        $('corners').children[1].click();
        $('layout').children[1].click();
        $('remember').click();
        const sentAfterEdits = mock.sent.slice();
        mock.clearSent();
        $('save').click();
        const sentAfterApply = mock.sent.slice();
        const savedPayload = { ...draft };
        mock.dispatch({
          protocol: 'warnerd-bridge-v1',
          type: 'response',
          id: 'req-000005',
          seq: 3,
          action: 'settings.apply',
          ok: true,
          data: { settings: savedPayload },
          error: null,
          timestampUtc: '2026-12-23T00:00:02.000Z'
        });
        const afterSaved = { savedTheme: saved.theme, savedCorners: saved.corners, savedLayout: saved.layout, savedRemember: saved.remember, editsLen: edits().length };

        // 4. 15s display trial -> warnerd-bridge-v1 settings.restore event
        mock.clearSent();
        $('mode').children[1].click();
        $('save').click();
        const duringTrial = { largeHidden: $('large').hidden, trialHidden: $('trial').hidden, hasTrialObj: !!trial, sent: mock.sent.slice() };
        mock.clearSent();
        mock.dispatch({
          protocol: 'warnerd-bridge-v1',
          type: 'event',
          id: null,
          event: 'settings.restore',
          seq: 4,
          payload: {},
          timestampUtc: '2026-12-23T00:00:03.000Z'
        });
        const afterRestore = { largeHidden: $('large').hidden, hasTrialObj: !!trial, draftMode: draft.mode, sent: mock.sent.slice() };

        // 5. Display trial -> warnerd-bridge-v1 failed BridgeResponse (settings.error)
        $('mode').children[1].click();
        $('save').click();
        mock.dispatch({
          protocol: 'warnerd-bridge-v1',
          type: 'response',
          id: 'req-000009',
          seq: 5,
          action: 'settings.trial',
          ok: false,
          data: null,
          error: { code: 'CONTRACT_SCHEMA_INVALID', detailSanitized: 'Display rejected by host' },
          timestampUtc: '2026-12-23T00:00:04.000Z'
        });
        const afterError = { largeHidden: $('large').hidden, hasTrialObj: !!trial, statusText: $('status').textContent };

        // 6. Legacy saved + back -> leave
        mock.dispatch({ type: 'saved', settings: { ...saved, shade: 60 } });
        const shadeAfterLegacySaved = saved.shade;
        mock.clearSent();
        mock.dispatch({ type: 'back' });
        const sentAfterBack = mock.sent.slice();

        // 7. Prototype pollution, invalid protocol, unknown action rejections
        const rejBefore = window.WARNerdBridge.getSecurityRejections().length;
        mock.dispatch('{"protocol":"warnerd-bridge-v1","type":"event","id":null,"event":"settings.language","seq":10,"payload":{"__proto__":{"polluted":true},"language":1}}');
        mock.dispatch('{"type":"language","constructor":{"polluted":true},"language":1}');
        mock.dispatch('{"type":"language","prototype":{"polluted":true},"language":1}');
        mock.dispatch({ protocol: 'bad-proto-v0', type: 'event', id: null, event: 'settings.language', seq: 11, payload: { language: 1 } });
        mock.dispatch({ protocol: 'warnerd-bridge-v1', type: 'event', id: null, event: 'evil.exec', seq: 12, payload: {} });
        const badInvoke = window.WARNerdBridge.invoke('evil.exec', {});
        const badProtoInvoke = window.WARNerdBridge.invoke('settings.draft', JSON.parse('{"__proto__":{"polluted":true}}'));
        const rejAfter = window.WARNerdBridge.getSecurityRejections().length;

        // 8. Negative CSP probes executed in an async page macrotask (outside DevTools Runtime.evaluate stack bypass)
        const cspBeforeNeg = window.__cspViolations.length;
        const probeScript = document.createElement('script');
        probeScript.textContent = \`setTimeout(async function() {
          let evalBlocked = false;
          try { (0, eval)('1+1'); } catch (_e) { evalBlocked = true; }
          let fetchBlocked = false;
          try { await fetch('https://example.invalid/probe'); } catch (_e) { fetchBlocked = true; }
          await new Promise(r => setTimeout(r, 80));
          window.__settingsCspNeg = { evalBlocked, fetchBlocked, violations: window.__cspViolations.length };
        }, 0);\`;
        document.body.appendChild(probeScript);
        const negStart = Date.now();
        while (!window.__settingsCspNeg && Date.now() - negStart < 3000) {
          await new Promise(r => setTimeout(r, 20));
        }
        const evalBlocked = Boolean(window.__settingsCspNeg && window.__settingsCspNeg.evalBlocked);
        const fetchBlocked = Boolean(window.__settingsCspNeg && window.__settingsCspNeg.fetchBlocked);

        return {
          runtime: caps.runtime,
          initialSent,
          sentAfterInit,
          inertAfterInit,
          langAfterV1,
          langAfterLegacy,
          sentAfterEdits,
          sentAfterApply,
          afterSaved,
          duringTrial,
          afterRestore,
          afterError,
          shadeAfterLegacySaved,
          sentAfterBack,
          polluted: ({}).polluted,
          badInvokeCode: badInvoke.error && badInvoke.error.code,
          badProtoInvokeCode: badProtoInvoke.error && badProtoInvoke.error.code,
          rejDelta: rejAfter - rejBefore,
          cspBeforeNeg,
          evalBlocked,
          fetchBlocked,
          cspAfterNeg: window.__cspViolations.length
        };
      })()`);

      assert.strictEqual(res.runtime, 'desktop-webview2');
      assert.deepStrictEqual(res.initialSent, [{ type: 'init' }]);
      assert.deepStrictEqual(res.sentAfterInit, [{ type: 'ready' }]);
      assert.strictEqual(res.inertAfterInit, false);
      assert.strictEqual(res.langAfterV1.draftLang, 1);
      assert.strictEqual(res.langAfterV1.docLang, 'en');
      assert.strictEqual(res.langAfterLegacy.draftLang, 0);
      assert.strictEqual(res.langAfterLegacy.docLang, 'zh-CN');
      assert(res.sentAfterEdits.some(m => m.type === 'draft' && m.settings.theme === 1), 'Expected outbound draft');
      assert.strictEqual(res.sentAfterApply.length, 1);
      assert.strictEqual(res.sentAfterApply[0].type, 'apply');
      assert.strictEqual(res.afterSaved.savedTheme, 1);
      assert.strictEqual(res.afterSaved.savedCorners, 1);
      assert.strictEqual(res.afterSaved.savedLayout, 1);
      assert.strictEqual(res.afterSaved.savedRemember, false);
      assert.strictEqual(res.afterSaved.editsLen, 0);
      assert.strictEqual(res.duringTrial.largeHidden, false);
      assert.strictEqual(res.duringTrial.trialHidden, false);
      assert.strictEqual(res.duringTrial.hasTrialObj, true);
      assert(res.duringTrial.sent.some(m => m.type === 'trial' && m.settings.mode === 1), 'Expected outbound trial');
      assert.strictEqual(res.afterRestore.largeHidden, true);
      assert.strictEqual(res.afterRestore.hasTrialObj, false);
      assert.strictEqual(res.afterRestore.draftMode, 0);
      assert.strictEqual(res.afterError.largeHidden, true);
      assert.strictEqual(res.afterError.hasTrialObj, false);
      assert.strictEqual(res.afterError.statusText, 'Display rejected by host');
      assert.strictEqual(res.shadeAfterLegacySaved, 60);
      assert.deepStrictEqual(res.sentAfterBack, [{ type: 'leave' }]);
      assert.strictEqual(res.polluted, undefined);
      assert.strictEqual(res.badInvokeCode, 'ACTION_FORBIDDEN');
      assert.strictEqual(res.badProtoInvokeCode, 'CONTRACT_SCHEMA_INVALID');
      assert(res.rejDelta >= 7, 'Expected >=7 security rejections, got ' + res.rejDelta);
      assert.strictEqual(res.cspBeforeNeg, 0, 'Expected 0 CSP violations during normal settings interaction');
      assert.strictEqual(res.evalBlocked, true, 'settings.html CSP must block eval()');
      assert.strictEqual(res.fetchBlocked, true, 'settings.html CSP connect-src none must block external fetch()');
      assert(res.cspAfterNeg >= 2, 'Expected >=2 CSP violations from negative probes');
      assert.strictEqual(page.consoleErrors.length, 0, 'Console errors: ' + JSON.stringify(page.consoleErrors));
      assert.strictEqual(page.exceptions.length, 0, 'Exceptions: ' + JSON.stringify(page.exceptions));
      const externalReqs = page.networkUrls.filter(u => /^https?:/i.test(u));
      assert.strictEqual(externalReqs.length, 0, 'settings.html made external HTTP(S) requests: ' + JSON.stringify(externalReqs));

      console.log('[PASS] settings.html desktop dual-track bridge (v1+legacy), 9 fields, 15s trial/rollback, proto/protocol rejections, 0 external reqs, CSP pos+neg');
    } finally {
      await page.close();
    }
  }

  // --- Test 3B: Standalone Preview Mode (no WebView2 host) ---
  {
    const page = await cdp.createPage(null);
    try {
      await page.navigate(pathToFileURL(filePath).href);
      const res = await page.evalJs(`(() => {
        const caps = window.WARNerdBridge.getCapabilities();
        $('theme').children[1].click();
        $('compare').click();
        const comparingNow = $('stage').classList.contains('comparing');
        $('undo').click();
        return {
          runtime: caps.runtime,
          isDesktopHost: window.WARNerdBridge.isDesktopHost,
          comparingNow,
          editsAfterUndo: edits().length,
          cspViolations: window.__cspViolations.length
        };
      })()`);
      assert.strictEqual(res.runtime, 'web-file-fallback');
      assert.strictEqual(res.isDesktopHost, false);
      assert.strictEqual(res.comparingNow, true);
      assert.strictEqual(res.editsAfterUndo, 0);
      assert.strictEqual(res.cspViolations, 0);
      assert.strictEqual(page.exceptions.length, 0);
      const externalReqs = page.networkUrls.filter(u => /^https?:/i.test(u));
      assert.strictEqual(externalReqs.length, 0);
      console.log('[PASS] settings.html standalone preview mode preserved with 0 external reqs & 0 CSP violations');
    } finally {
      await page.close();
    }
  }
}

async function main() {
  console.log('=== W1-04C-FE Desktop Templates Automated Gate Suite Start ===');
  const { studioRaw, settingsRaw } = runStaticTemplateChecks();

  const tempRoot = fs.mkdtempSync(path.join(os.tmpdir(), 'warnerd-w104c-fe-'));
  const chromeProfileDir = path.join(tempRoot, 'chrome-profile');
  fs.mkdirSync(chromeProfileDir, { recursive: true });

  let cdp = null;
  try {
    cdp = await launchChromeCdp(chromeProfileDir);
    await runStudioTests(cdp, studioRaw, tempRoot);
    await runSettingsTests(cdp, settingsRaw, tempRoot);
    console.log('W1_04C_FE_TESTS=PASS');
  } finally {
    if (cdp) {
      try { await cdp.shutdown(); } catch (_e) {}
    }
    await delay(250);
    try {
      fs.rmSync(tempRoot, { recursive: true, force: true });
    } catch (_e) {
      await delay(500);
      try { fs.rmSync(tempRoot, { recursive: true, force: true }); } catch (_e2) {}
    }
    if (!fs.existsSync(tempRoot)) {
      console.log('[INFO] Temp fixture cleanup verified: 0 residue');
    } else {
      console.log('[WARN] Temp directory still locked by OS: ' + tempRoot);
    }
  }
}

main().catch(err => {
  console.error('[FAIL]', err && err.stack ? err.stack : err);
  process.exit(1);
});
