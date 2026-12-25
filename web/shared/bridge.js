/*
 * WARNerdBridge v1.0.0 (contractId: "bridge-v1", protocol: "warnerd-bridge-v1")
 * Pure static shared runtime bridge for WARNerd Web V1, Desktop WebView2, and Desktop Offline Exports.
 * Zero external dependencies, zero UA sniffing, Fail-Closed integrity & prototype-pollution defenses.
 */
(function (root, factory) {
  'use strict';
  var api = factory(root);
  if (typeof module === 'object' && module && typeof module.exports === 'object') {
    module.exports = api;
  }
  if (root && typeof root === 'object') {
    try {
      Object.defineProperty(root, 'WARNerdBridge', {
        value: api,
        writable: false,
        enumerable: true,
        configurable: false
      });
    } catch (_e) {
      root.WARNerdBridge = api;
    }
  }
})(typeof globalThis !== 'undefined' ? globalThis : this, function (globalObj) {
  'use strict';

  var PROTOCOL = 'warnerd-bridge-v1';
  var BRIDGE_VERSION = '1.0.0';
  var OFFLINE_SNAPSHOT_ELEMENT_ID = 'warnerd-offline-snapshot';

  // Frozen cross-contract limits (web-security-v1 §2.1 & public-unit-db-export-v1 §7.1)
  var LIMITS = Object.freeze({
    DECK_CODE_RAW_MAX: 8192,
    DECK_CODE_CLEAN_MAX: 2048,
    LOCAL_IMPORT_MAX_BYTES: 20 * 1024 * 1024,
    MANIFEST_MAX_BYTES: 1 * 1024 * 1024,
    CODEC_MAP_MAX_BYTES: 4 * 1024 * 1024,
    UNITS_MAX_BYTES: 32 * 1024 * 1024,
    SHARD_MAX_BYTES: 20 * 1024 * 1024,
    MAX_JSON_DEPTH: 64,
    STATIC_PATH_MAX_LEN: 128,
    ROUTE_PARAM_MAX_LEN: 256
  });

  var SEMVER_V1_RE = /^1\.\d+\.\d+$/;
  var SHA256_HEX_RE = /^[0-9a-f]{64}$/;
  var RELATIVE_JSON_PATH_RE = /^[A-Za-z0-9][A-Za-z0-9._/-]*\.json$/;
  var DATASET_VERSION_RE = /^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$/;
  var POLICY_VERSION_EXPECTED = 'public-visibility-policy-v1';
  var FORBIDDEN_KEYS = Object.freeze({
    __proto__: true,
    constructor: true,
    prototype: true
  });

  var VDT_BUNDLE_TYPES = Object.freeze({
    full: true,
    manifest: true,
    index: true,
    division: true,
    units_index: true,
    units_country: true,
    weapons: true,
    global_mechanics: true
  });

  // Frozen action allowlist (bridge-v1 §4.2 & §7)
  var ALLOWED_ACTIONS = Object.freeze({
    'bridge.getCapabilities': true,
    'prefs.get': true,
    'prefs.set': true,
    'clipboard.writeText': true,
    'data.loadManifest': true,
    'data.loadIndex': true,
    'data.loadShard': true,
    'data.loadArtifact': true,
    'data.importLocalJson': true,
    'deck.encode': true,
    'deck.decode': true,
    'studio.generate': true,
    'studio.exportHtml': true,
    'studio.unit': true,
    'studio.rendered': true,
    'settings.init': true,
    'settings.ready': true,
    'settings.draft': true,
    'settings.trial': true,
    'settings.apply': true,
    'settings.restore': true,
    'settings.leave': true
  });

  // Unique top-level error code table (bridge-v1 §5)
  var ERROR_META = Object.freeze({
    BRIDGE_UNAVAILABLE: { category: 'transport', retryable: false, userMessageKey: 'err.bridge_unavailable' },
    CAPABILITY_UNSUPPORTED: { category: 'transport', retryable: false, userMessageKey: 'err.capability_unsupported' },
    TIMEOUT: { category: 'transport', retryable: true, userMessageKey: 'err.timeout' },
    ABORTED_STALE: { category: 'transport', retryable: false, userMessageKey: 'err.aborted_stale' },
    NETWORK_OFFLINE: { category: 'transport', retryable: true, userMessageKey: 'err.network_offline' },
    FILE_PROTOCOL_RESTRICTED: { category: 'transport', retryable: false, userMessageKey: 'err.file_protocol_restricted' },
    CONTRACT_VERSION_UNSUPPORTED: { category: 'contract', retryable: false, userMessageKey: 'err.contract_version_unsupported' },
    CONTRACT_SCHEMA_INVALID: { category: 'contract', retryable: false, userMessageKey: 'err.contract_schema_invalid' },
    AUDIENCE_FORBIDDEN: { category: 'contract', retryable: false, userMessageKey: 'err.audience_forbidden' },
    INTEGRITY_HASH_MISMATCH: { category: 'integrity', retryable: false, userMessageKey: 'err.integrity_hash_mismatch' },
    INTEGRITY_SIZE_MISMATCH: { category: 'integrity', retryable: false, userMessageKey: 'err.integrity_size_mismatch' },
    CRYPTO_UNAVAILABLE: { category: 'integrity', retryable: false, userMessageKey: 'err.crypto_unavailable' },
    POLICY_FAIL_CLOSED: { category: 'policy', retryable: false, userMessageKey: 'err.policy_fail_closed' },
    ACTION_FORBIDDEN: { category: 'security', retryable: false, userMessageKey: 'err.action_forbidden' },
    ORIGIN_REJECTED: { category: 'security', retryable: false, userMessageKey: 'err.origin_rejected' },
    URL_SCHEME_BLOCKED: { category: 'security', retryable: false, userMessageKey: 'err.url_scheme_blocked' },
    SHARD_NOT_FOUND: { category: 'input', retryable: true, userMessageKey: 'err.shard_not_found' },
    PAYLOAD_TOO_LARGE: { category: 'input', retryable: false, userMessageKey: 'err.payload_too_large' },
    JSON_PARSE_ERROR: { category: 'input', retryable: false, userMessageKey: 'err.json_parse_error' },
    DECK_CODEC_INVALID: { category: 'input', retryable: false, userMessageKey: 'err.deck_codec_invalid' }
  });

  function nowUtc() {
    return new Date().toISOString();
  }

  function sanitizeDetail(text) {
    if (typeof text !== 'string' || !text) {
      return '';
    }
    var s = text
      .replace(/[A-Za-z]:\\[^\s"'<>]+/g, '[redacted-path]')
      .replace(/[A-Za-z]:\/[^\s"'<>]+/g, '[redacted-path]')
      .replace(/\/(?:Users|home|tmp|var|etc)\/[^\s"'<>]+/g, '[redacted-path]')
      .replace(/[\r\n\t]+/g, ' ')
      .replace(/[\x00-\x1f\x7f]/g, '')
      .trim();
    if (s.length > 220) {
      s = s.slice(0, 220) + '...';
    }
    return s;
  }

  function createBridgeError(code, detail, source, reason) {
    var safeCode = Object.prototype.hasOwnProperty.call(ERROR_META, code) ? code : 'CONTRACT_SCHEMA_INVALID';
    var meta = ERROR_META[safeCode];
    var validSource = (source === 'bridge' || source === 'host' || source === 'network' || source === 'validator')
      ? source
      : 'bridge';
    var err = {
      code: safeCode,
      category: meta.category,
      retryable: meta.retryable,
      userMessageKey: meta.userMessageKey,
      detailSanitized: sanitizeDetail(detail || safeCode),
      source: validSource
    };
    if (typeof reason === 'string' && reason.length > 0 && /^[a-z0-9_.-]{1,64}$/i.test(reason)) {
      err.reason = reason;
    }
    return Object.freeze(err);
  }

  function isBridgeError(obj) {
    return Boolean(
      obj &&
      typeof obj === 'object' &&
      typeof obj.code === 'string' &&
      Object.prototype.hasOwnProperty.call(ERROR_META, obj.code) &&
      typeof obj.category === 'string' &&
      typeof obj.userMessageKey === 'string'
    );
  }

  function isForbiddenKey(key) {
    return key === '__proto__' || key === 'constructor' || key === 'prototype';
  }

  // Linear-time nesting depth scanner before JSON.parse so >64 nested inputs never overflow call stack.
  function scanJsonDepth(jsonText, maxDepth) {
    var depth = 0;
    var inStr = false;
    var escape = false;
    for (var i = 0; i < jsonText.length; i++) {
      var ch = jsonText.charCodeAt(i);
      if (inStr) {
        if (escape) {
          escape = false;
        } else if (ch === 92) { // '\\'
          escape = true;
        } else if (ch === 34) { // '"'
          inStr = false;
        }
        continue;
      }
      if (ch === 34) {
        inStr = true;
      } else if (ch === 123 || ch === 91) { // '{' or '['
        depth++;
        if (depth > maxDepth) {
          return false;
        }
      } else if (ch === 125 || ch === 93) { // '}' or ']'
        depth--;
        if (depth < 0) {
          return true; // Let JSON.parse report syntax error
        }
      }
    }
    return true;
  }

  // Iterative DFS inspection for prototype pollution keys, depth <= maxDepth, and true ancestor cycles.
  // Parallel typed/plain stacks avoid per-node wrapper allocation on multi-MB public units.json.
  function assertSafeObjectGraph(value, maxDepth, source) {
    var limit = typeof maxDepth === 'number' ? maxDepth : LIMITS.MAX_JSON_DEPTH;
    var src = source || 'validator';
    if (value === null || typeof value !== 'object') {
      return;
    }
    var nodeStack = [value];
    var depthStack = [1];
    var exitStack = [0];
    var ancestors = new Set();
    while (nodeStack.length > 0) {
      var node = nodeStack.pop();
      var depth = depthStack.pop();
      var isExit = exitStack.pop();
      if (isExit) {
        ancestors.delete(node);
        continue;
      }
      if (depth > limit) {
        throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'JSON nesting depth exceeds maximum allowed (' + limit + ').', src, 'max_depth_exceeded');
      }
      if (ancestors.has(node)) {
        throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'Circular reference is not JSON-serializable.', src, 'circular_reference');
      }
      ancestors.add(node);
      nodeStack.push(node);
      depthStack.push(depth);
      exitStack.push(1);

      var nextDepth = depth + 1;
      if (Array.isArray(node)) {
        for (var i = 0; i < node.length; i++) {
          var item = node[i];
          if (typeof item === 'number') {
            if (!Number.isFinite(item)) {
              throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'Non-finite number in payload.', src, 'non_finite_number');
            }
          } else if (item !== null && typeof item === 'object') {
            nodeStack.push(item);
            depthStack.push(nextDepth);
            exitStack.push(0);
          }
        }
      } else {
        var keys = Object.getOwnPropertyNames(node);
        for (var k = 0; k < keys.length; k++) {
          var key = keys[k];
          if (key === '__proto__' || key === 'constructor' || key === 'prototype') {
            throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'Forbidden prototype pollution key rejected.', src, 'prototype_pollution_key');
          }
          var val = node[key];
          if (typeof val === 'number') {
            if (!Number.isFinite(val)) {
              throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'Non-finite number in payload.', src, 'non_finite_number');
            }
          } else if (val !== null && typeof val === 'object') {
            nodeStack.push(val);
            depthStack.push(nextDepth);
            exitStack.push(0);
          }
        }
      }
    }
  }

  function decodeStrictUtf8NoBom(bytes, source) {
    var src = source || 'validator';
    var u8 = bytes instanceof Uint8Array ? bytes : new Uint8Array(bytes);
    if (u8.byteLength >= 3 && u8[0] === 0xEF && u8[1] === 0xBB && u8[2] === 0xBF) {
      throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'UTF-8 BOM is forbidden in strict JSON artifacts.', src, 'bom_forbidden');
    }
    if (u8.byteLength >= 2 && ((u8[0] === 0xFF && u8[1] === 0xFE) || (u8[0] === 0xFE && u8[1] === 0xFF))) {
      throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'UTF-16 BOM is forbidden in strict JSON artifacts.', src, 'bom_forbidden');
    }
    try {
      var decoder = new TextDecoder('utf-8', { fatal: true, ignoreBOM: true });
      return decoder.decode(u8);
    } catch (_e) {
      throw createBridgeError('JSON_PARSE_ERROR', 'Invalid UTF-8 byte sequence.', src, 'invalid_utf8');
    }
  }

  function parseJsonStrictText(text, opts) {
    var options = opts || {};
    var requireObjectRoot = options.requireObjectRoot !== false;
    var maxDepth = typeof options.maxDepth === 'number' ? options.maxDepth : LIMITS.MAX_JSON_DEPTH;
    var src = options.source || 'validator';

    if (typeof text !== 'string') {
      throw createBridgeError('JSON_PARSE_ERROR', 'JSON input must be a string.', src, 'not_a_string');
    }
    if (text.length > 0 && text.charCodeAt(0) === 0xFEFF) {
      throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'BOM character is forbidden in strict JSON input.', src, 'bom_forbidden');
    }
    if (!scanJsonDepth(text, maxDepth)) {
      throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'JSON nesting depth exceeds maximum allowed (' + maxDepth + ').', src, 'max_depth_exceeded');
    }

    var pollutionDetected = false;
    var parsed;
    try {
      parsed = JSON.parse(text, function (key, val) {
        if (key && isForbiddenKey(key)) {
          pollutionDetected = true;
          throw new Error('__PROTO_POLLUTION__');
        }
        return val;
      });
    } catch (e) {
      if (pollutionDetected || (e && e.message === '__PROTO_POLLUTION__')) {
        throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'Forbidden prototype pollution key rejected.', src, 'prototype_pollution_key');
      }
      throw createBridgeError('JSON_PARSE_ERROR', 'Malformed JSON syntax.', src, 'json_syntax_error');
    }

    if (requireObjectRoot) {
      if (parsed === null || typeof parsed !== 'object' || Array.isArray(parsed)) {
        throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'Top-level JSON value must be a plain object.', src, 'root_not_object');
      }
    }
    assertSafeObjectGraph(parsed, maxDepth, src);
    return parsed;
  }

  function parseJsonStrictBytes(bytes, opts) {
    var text = decodeStrictUtf8NoBom(bytes, opts && opts.source);
    return parseJsonStrictText(text, opts);
  }

  // Safe JSON data island serialization (bridge-v1 §2.1 & web-security-v1 §5.2)
  function serializeJsonDataIsland(value) {
    assertSafeObjectGraph(value, LIMITS.MAX_JSON_DEPTH, 'validator');
    return JSON.stringify(value)
      .replace(/</g, '\\u003c')
      .replace(/\u2028/g, '\\u2028')
      .replace(/\u2029/g, '\\u2029');
  }

  function buildOfflineDataIslandTag(value, id) {
    var safeId = (typeof id === 'string' && /^[A-Za-z0-9_-]{1,64}$/.test(id)) ? id : OFFLINE_SNAPSHOT_ELEMENT_ID;
    return '<script type="application/json" id="' + safeId + '">' + serializeJsonDataIsland(value) + '</script>';
  }

  // URL & relative path security (web-security-v1 §4 & vdt-diff-v1 §3.2)
  function validateRelativeJsonPath(relPath, baseUrlStr, rootPrefixUrlStr) {
    if (typeof relPath !== 'string' || relPath.length === 0) {
      throw createBridgeError('ORIGIN_REJECTED', 'Relative JSON path is empty or invalid.', 'validator', 'empty_path');
    }
    if (/^[A-Za-z][A-Za-z0-9+.-]*:/i.test(relPath)) {
      throw createBridgeError('URL_SCHEME_BLOCKED', 'URL scheme is forbidden in relative artifact path.', 'validator', 'scheme_in_relpath');
    }
    if (relPath.length > LIMITS.STATIC_PATH_MAX_LEN) {
      throw createBridgeError('ORIGIN_REJECTED', 'Relative JSON path exceeds 128-character limit.', 'validator', 'path_too_long');
    }
    if (relPath.indexOf('\0') >= 0 || /[\x00-\x1f\x7f]/.test(relPath)) {
      throw createBridgeError('ORIGIN_REJECTED', 'Control characters are forbidden in artifact path.', 'validator', 'control_char_in_path');
    }
    if (relPath.indexOf('\\') >= 0 || relPath.indexOf('?') >= 0 || relPath.indexOf('#') >= 0 || relPath.indexOf('%') >= 0) {
      throw createBridgeError('ORIGIN_REJECTED', 'Disallowed characters (\\, ?, #, %) in artifact path.', 'validator', 'disallowed_path_char');
    }
    if (relPath.charAt(0) === '/' || relPath.indexOf('//') === 0) {
      throw createBridgeError('ORIGIN_REJECTED', 'Leading slash or protocol-relative path is forbidden.', 'validator', 'leading_slash');
    }
    if (!RELATIVE_JSON_PATH_RE.test(relPath)) {
      throw createBridgeError('ORIGIN_REJECTED', 'Artifact path does not match strict relative .json allowlist.', 'validator', 'path_regex_mismatch');
    }
    var segments = relPath.split('/');
    for (var i = 0; i < segments.length; i++) {
      var seg = segments[i];
      if (seg === '' || seg === '.' || seg === '..') {
        throw createBridgeError('ORIGIN_REJECTED', 'Path traversal or empty segment rejected.', 'validator', 'path_traversal');
      }
    }

    var baseUrl;
    var rootUrl;
    var resolved;
    try {
      baseUrl = new URL(baseUrlStr);
      rootUrl = new URL(rootPrefixUrlStr || baseUrlStr);
      resolved = new URL(relPath, baseUrl);
    } catch (_e) {
      throw createBridgeError('ORIGIN_REJECTED', 'Unable to resolve artifact URL against base origin.', 'validator', 'url_resolve_failed');
    }

    if (resolved.origin !== rootUrl.origin) {
      throw createBridgeError('ORIGIN_REJECTED', 'Resolved artifact origin differs from same-origin root.', 'validator', 'cross_origin_rejected');
    }
    if (resolved.search !== '' || resolved.hash !== '') {
      throw createBridgeError('ORIGIN_REJECTED', 'Query string or hash fragment forbidden in resolved artifact URL.', 'validator', 'query_or_hash_rejected');
    }
    var rootDirPath = rootUrl.pathname.endsWith('/') ? rootUrl.pathname : rootUrl.pathname.replace(/[^/]*$/, '');
    if (resolved.pathname.indexOf(rootDirPath) !== 0) {
      throw createBridgeError('ORIGIN_REJECTED', 'Resolved path escapes dataset root prefix.', 'validator', 'root_prefix_escape');
    }
    return resolved.href;
  }

  function validateExternalUrl(urlStr, allowedDomains) {
    if (typeof urlStr !== 'string' || !urlStr.trim()) {
      throw createBridgeError('URL_SCHEME_BLOCKED', 'External URL must be a non-empty string.', 'validator', 'empty_url');
    }
    var trimmed = urlStr.trim();
    if (/^(?:javascript|vbscript|file|data|blob):/i.test(trimmed)) {
      throw createBridgeError('URL_SCHEME_BLOCKED', 'Blocked dangerous URL scheme.', 'validator', 'dangerous_scheme');
    }
    var parsed;
    try {
      parsed = new URL(trimmed);
    } catch (_e) {
      throw createBridgeError('URL_SCHEME_BLOCKED', 'Malformed external URL.', 'validator', 'malformed_url');
    }
    if (parsed.protocol !== 'https:') {
      throw createBridgeError('URL_SCHEME_BLOCKED', 'Only HTTPS external URLs are allowed.', 'validator', 'non_https_scheme');
    }
    var host = parsed.hostname.toLowerCase();
    var list = Array.isArray(allowedDomains) ? allowedDomains : [];
    var matched = false;
    for (var i = 0; i < list.length; i++) {
      var d = String(list[i] || '').toLowerCase();
      if (d && (host === d || host.endsWith('.' + d))) {
        matched = true;
        break;
      }
    }
    if (!matched) {
      throw createBridgeError('ORIGIN_REJECTED', 'External domain is not on the allowlist.', 'validator', 'domain_not_allowed');
    }
    return parsed.href;
  }

  function bytesToHexLower(buffer) {
    var u8 = buffer instanceof Uint8Array ? buffer : new Uint8Array(buffer);
    var hex = '';
    for (var i = 0; i < u8.length; i++) {
      var b = u8[i].toString(16);
      hex += b.length === 1 ? '0' + b : b;
    }
    return hex;
  }

  async function computeSha256Hex(bytes, cryptoImpl) {
    var cryptoObj = cryptoImpl || (globalObj && globalObj.crypto);
    if (!cryptoObj || !cryptoObj.subtle || typeof cryptoObj.subtle.digest !== 'function') {
      throw createBridgeError('CRYPTO_UNAVAILABLE', 'Web Crypto SHA-256 subtle.digest is unavailable.', 'validator', 'subtle_crypto_missing');
    }
    var u8 = bytes instanceof Uint8Array ? bytes : new Uint8Array(bytes);
    var digest = await cryptoObj.subtle.digest('SHA-256', u8);
    return bytesToHexLower(digest);
  }

  // --- Contract Validators ---

  function assertAudienceAndSemver(doc, source) {
    var src = source || 'validator';
    if (typeof doc.audience !== 'string' || doc.audience !== 'public') {
      throw createBridgeError('AUDIENCE_FORBIDDEN', 'Document audience must strictly equal "public".', src, 'audience_not_public');
    }
    if (typeof doc.schemaVersion !== 'string' || !SEMVER_V1_RE.test(doc.schemaVersion)) {
      throw createBridgeError('CONTRACT_VERSION_UNSUPPORTED', 'Unsupported schemaVersion outside ^1.x.y window.', src, 'semver_unsupported');
    }
  }

  function validateVdtDocument(doc, expectedBundleType, expectedPairMeta) {
    if (!doc || typeof doc !== 'object' || Array.isArray(doc)) {
      throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'VDT document must be a JSON object.', 'validator', 'not_object');
    }
    assertAudienceAndSemver(doc, 'validator');

    if (typeof doc.bundleType !== 'string' || !Object.prototype.hasOwnProperty.call(VDT_BUNDLE_TYPES, doc.bundleType)) {
      throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'Missing or unknown VDT bundleType.', 'validator', 'invalid_bundle_type');
    }
    if (expectedBundleType && doc.bundleType !== expectedBundleType) {
      throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'VDT bundleType does not match expected type.', 'validator', 'unexpected_bundle_type');
    }

    if (doc.bundleType === 'manifest') {
      if (doc.generator !== 'VersionDiffTool') {
        throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'VDT manifest generator must equal "VersionDiffTool".', 'validator', 'invalid_generator');
      }
      if (!Array.isArray(doc.pairs)) {
        throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'VDT manifest pairs must be an array.', 'validator', 'missing_pairs');
      }
      for (var i = 0; i < doc.pairs.length; i++) {
        var pair = doc.pairs[i];
        if (!pair || typeof pair !== 'object' || typeof pair.pairId !== 'string' || typeof pair.indexPath !== 'string') {
          throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'VDT manifest pair entry is malformed.', 'validator', 'malformed_pair');
        }
        if (typeof pair.indexSizeBytes !== 'number' || !Number.isInteger(pair.indexSizeBytes) || pair.indexSizeBytes < 0) {
          throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'VDT manifest pair indexSizeBytes must be a non-negative integer.', 'validator', 'invalid_size_bytes');
        }
        if (typeof pair.indexSha256 !== 'string' || !SHA256_HEX_RE.test(pair.indexSha256)) {
          throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'VDT manifest pair indexSha256 must be 64 lowercase hex chars.', 'validator', 'invalid_sha256_format');
        }
      }
      return doc;
    }

    if (!doc.meta || typeof doc.meta !== 'object') {
      throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'VDT document missing meta object.', 'validator', 'missing_meta');
    }
    if (doc.meta.generator !== 'VersionDiffTool' || doc.meta.comparisonScope !== 'gameplay_core') {
      throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'VDT document meta generator or comparisonScope invalid.', 'validator', 'invalid_meta_authority');
    }
    if (typeof doc.meta.fromVersion !== 'string' || typeof doc.meta.toVersion !== 'string') {
      throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'VDT document meta version labels missing.', 'validator', 'missing_meta_versions');
    }

    // R7 cross-pair check
    if (expectedPairMeta) {
      if (doc.meta.fromVersion !== expectedPairMeta.fromVersion || doc.meta.toVersion !== expectedPairMeta.toVersion) {
        throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'Shard version pair does not match active index meta.', 'validator', 'cross_pair_mismatch');
      }
    }

    if (doc.bundleType === 'index') {
      if (!doc.stats || typeof doc.stats !== 'object' || !doc.chunks || typeof doc.chunks !== 'object') {
        throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'VDT index missing required stats or chunks.', 'validator', 'invalid_index_shape');
      }
      if (!Array.isArray(doc.divisionSummaries)) {
        throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'VDT index divisionSummaries must be an array.', 'validator', 'missing_division_summaries');
      }
    } else if (doc.bundleType === 'full') {
      if (!doc.stats || typeof doc.stats !== 'object' || !Array.isArray(doc.divisions)) {
        throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'VDT full bundle missing stats or divisions.', 'validator', 'invalid_full_shape');
      }
    } else if (doc.bundleType === 'global_mechanics') {
      if (!Array.isArray(doc.entries) || typeof doc.totalEntries !== 'number' || doc.entries.length !== doc.totalEntries || doc.truncatedCount !== 0) {
        throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'VDT global_mechanics must be complete and untruncated.', 'validator', 'truncated_global_mechanics');
      }
    }
    return doc;
  }

  function validatePublicPolicyEnvelope(doc) {
    if (!doc || typeof doc !== 'object' || Array.isArray(doc)) {
      throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'Public Unit DB artifact must be an object.', 'validator', 'not_object');
    }
    assertAudienceAndSemver(doc, 'validator');
    if (doc.policyVersion !== POLICY_VERSION_EXPECTED) {
      throw createBridgeError('POLICY_FAIL_CLOSED', 'Invalid public policyVersion.', 'validator', 'policy_version_mismatch');
    }
    if (
      typeof doc.publicPolicyJsonSha256 !== 'string' || !SHA256_HEX_RE.test(doc.publicPolicyJsonSha256) ||
      typeof doc.publicPolicyZhSha256 !== 'string' || !SHA256_HEX_RE.test(doc.publicPolicyZhSha256) ||
      typeof doc.publicPolicyEnSha256 !== 'string' || !SHA256_HEX_RE.test(doc.publicPolicyEnSha256)
    ) {
      throw createBridgeError('POLICY_FAIL_CLOSED', 'Missing or malformed public policy SHA-256 fingerprint.', 'validator', 'policy_hash_invalid');
    }
    if (typeof doc.datasetVersion !== 'string' || !DATASET_VERSION_RE.test(doc.datasetVersion)) {
      throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'Invalid datasetVersion label.', 'validator', 'invalid_dataset_version');
    }
    return doc;
  }

  function validatePublicUnitDbManifest(doc) {
    validatePublicPolicyEnvelope(doc);
    if (!Array.isArray(doc.files) || doc.files.length !== 2) {
      throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'Public Unit DB manifest must list exactly 2 files.', 'validator', 'invalid_manifest_files');
    }
    var seen = Object.create(null);
    for (var i = 0; i < doc.files.length; i++) {
      var f = doc.files[i];
      if (!f || typeof f !== 'object' || (f.path !== 'codec-map.json' && f.path !== 'units.json')) {
        throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'Unexpected file entry in Public Unit DB manifest.', 'validator', 'unexpected_manifest_file');
      }
      if (seen[f.path]) {
        throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'Duplicate file entry in Public Unit DB manifest.', 'validator', 'duplicate_manifest_file');
      }
      if (typeof f.sizeBytes !== 'number' || !Number.isInteger(f.sizeBytes) || f.sizeBytes < 0) {
        throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'Manifest file sizeBytes must be a non-negative integer.', 'validator', 'invalid_size_bytes');
      }
      if (typeof f.sha256 !== 'string' || !SHA256_HEX_RE.test(f.sha256)) {
        throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'Manifest file sha256 must be 64 lowercase hex chars.', 'validator', 'invalid_sha256_format');
      }
      seen[f.path] = true;
    }
    if (!doc.counts || typeof doc.counts !== 'object') {
      throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'Public Unit DB manifest missing counts.', 'validator', 'missing_counts');
    }
    if (doc.counts.releasedDlcCount !== 16 || doc.counts.releasedDivisionCount !== 79) {
      throw createBridgeError('POLICY_FAIL_CLOSED', 'Public visibility policy counts must equal 16 DLC / 79 divisions.', 'validator', 'policy_count_drift');
    }
    return doc;
  }

  function validatePublicCodecMap(doc, manifest) {
    validatePublicPolicyEnvelope(doc);
    if (manifest) {
      if (
        doc.datasetVersion !== manifest.datasetVersion ||
        doc.publicPolicyJsonSha256 !== manifest.publicPolicyJsonSha256 ||
        doc.publicPolicyZhSha256 !== manifest.publicPolicyZhSha256 ||
        doc.publicPolicyEnSha256 !== manifest.publicPolicyEnSha256
      ) {
        throw createBridgeError('POLICY_FAIL_CLOSED', 'codec-map.json policy fingerprint or datasetVersion disagrees with manifest.', 'validator', 'cross_artifact_policy_mismatch');
      }
    }
    if (!doc.specialCodes || doc.specialCodes.divisionCodeOffset !== 0 || doc.specialCodes.unitCodeOffset !== 1 || doc.specialCodes.noTransportCode !== 0) {
      throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'codec-map.json specialCodes must equal {0, 1, 0}.', 'validator', 'invalid_special_codes');
    }
    if (!Array.isArray(doc.divisions) || !Array.isArray(doc.units)) {
      throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'codec-map.json divisions and units must be arrays.', 'validator', 'invalid_codec_arrays');
    }
    return doc;
  }

  function validatePublicUnits(doc, manifest) {
    validatePublicPolicyEnvelope(doc);
    if (manifest) {
      if (
        doc.datasetVersion !== manifest.datasetVersion ||
        doc.publicPolicyJsonSha256 !== manifest.publicPolicyJsonSha256 ||
        doc.publicPolicyZhSha256 !== manifest.publicPolicyZhSha256 ||
        doc.publicPolicyEnSha256 !== manifest.publicPolicyEnSha256
      ) {
        throw createBridgeError('POLICY_FAIL_CLOSED', 'units.json policy fingerprint or datasetVersion disagrees with manifest.', 'validator', 'cross_artifact_policy_mismatch');
      }
    }
    if (!Array.isArray(doc.dlcs) || !Array.isArray(doc.divisions) || !Array.isArray(doc.units) || !Array.isArray(doc.ammunition) || !Array.isArray(doc.missiles)) {
      throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'units.json missing required top-level arrays.', 'validator', 'invalid_units_arrays');
    }
    if (doc.divisions.length < 1 || doc.divisions.length > 79) {
      throw createBridgeError('POLICY_FAIL_CLOSED', 'units.json division count outside public 1..79 bounds.', 'validator', 'division_count_bounds');
    }
    return doc;
  }

  // --- Runtime Capability Detection (ZERO UA Sniffing) ---

  function probeOfflineSnapshot(docObj, legacyGetter) {
    if (docObj && typeof docObj.getElementById === 'function') {
      var el = docObj.getElementById(OFFLINE_SNAPSHOT_ELEMENT_ID);
      if (el && String(el.tagName || '').toUpperCase() === 'SCRIPT' && String(el.getAttribute('type') || '').toLowerCase() === 'application/json') {
        return { kind: 'data-island', element: el };
      }
    }
    if (typeof legacyGetter === 'function') {
      try {
        var legacyVal = legacyGetter();
        if (legacyVal !== undefined && legacyVal !== null) {
          return { kind: 'legacy-export-document', value: legacyVal };
        }
      } catch (_e) {
        // Ignore unavailable lexical binding
      }
    } else {
      // Safe probe for classic top-level lexical `const exportDocument = ...` without ReferenceError
      try {
        if (typeof exportDocument !== 'undefined' && exportDocument !== null) {
          return { kind: 'legacy-export-document', value: exportDocument };
        }
      } catch (_e) {
        // Not defined
      }
    }
    return null;
  }

  function detectRuntimeEnvironment(env) {
    var win = env.window || (typeof window !== 'undefined' ? window : null);
    var doc = env.document || (typeof document !== 'undefined' ? document : null);
    var loc = env.location || (win && win.location) || (typeof location !== 'undefined' ? location : null);
    var cryptoObj = env.crypto || (globalObj && globalObj.crypto) || null;
    var hasWebView2 = Boolean(
      win && win.chrome && win.chrome.webview && typeof win.chrome.webview.postMessage === 'function'
    );
    var offlineProbe = probeOfflineSnapshot(doc, env.getLegacyExportDocument);

    var runtime;
    var transport;
    if (offlineProbe) {
      runtime = 'desktop-offline-export';
      transport = 'embedded-static';
    } else if (hasWebView2) {
      runtime = 'desktop-webview2';
      transport = 'webview2-postmessage';
    } else if (loc && (loc.protocol === 'https:' || loc.protocol === 'http:')) {
      runtime = 'web-http';
      transport = 'same-origin-fetch';
    } else {
      runtime = 'web-file-fallback';
      transport = 'embedded-static';
    }

    var supportsSubtle = Boolean(cryptoObj && cryptoObj.subtle && typeof cryptoObj.subtle.digest === 'function');
    var canPersist = runtime === 'desktop-webview2';
    if (!canPersist && runtime !== 'desktop-offline-export') {
      try {
        var ls = env.storage || (win && win.localStorage);
        if (ls && typeof ls.setItem === 'function') {
          var probeKey = '__warnerd_probe__';
          ls.setItem(probeKey, '1');
          ls.removeItem(probeKey);
          canPersist = true;
        }
      } catch (_e) {
        canPersist = false;
      }
    }
    var canCopy = runtime === 'desktop-webview2' || Boolean(
      env.clipboard || (typeof navigator !== 'undefined' && navigator.clipboard && typeof navigator.clipboard.writeText === 'function')
    );

    var caps = Object.freeze({
      protocol: PROTOCOL,
      bridgeVersion: BRIDGE_VERSION,
      runtime: runtime,
      transport: transport,
      policyMode: runtime === 'desktop-webview2' ? 'desktop-host-controlled' : 'public-only',
      canFetchSameOriginData: runtime === 'web-http',
      canImportLocalJson: runtime === 'web-http' || runtime === 'web-file-fallback' || runtime === 'desktop-webview2',
      canPersistUiPrefs: canPersist,
      canCopyText: canCopy,
      canExportOfflineHtml: runtime === 'desktop-webview2',
      canOpenAllowedExternalUrl: runtime === 'web-http',
      canToggleDevMode: false, // Permanently false on Web; desktop host controls its own flag
      supportsSubtleCryptoSha256: supportsSubtle,
      modules: Object.freeze({
        patchDiffs: true,
        unitDb: true,
        deckCodec: true,
        settings: runtime === 'desktop-webview2'
      })
    });

    return {
      capabilities: caps,
      offlineProbe: offlineProbe,
      hasWebView2: hasWebView2
    };
  }

  function resolveDeckCodecLib() {
    if (globalObj && globalObj.WARNerdDeckCodec) {
      return globalObj.WARNerdDeckCodec;
    }
    if (typeof require === 'function') {
      try {
        return require('./deck-codec.js');
      } catch (_e) {
        return null;
      }
    }
    return null;
  }

  // --- Bridge Instance Factory ---

  function createBridge(options) {
    var env = options || {};
    var detected = detectRuntimeEnvironment(env);
    var capabilities = detected.capabilities;
    var win = env.window || (typeof window !== 'undefined' ? window : null);
    var loc = env.location || (win && win.location) || (typeof location !== 'undefined' ? location : null);
    var fetchImpl = env.fetch || (typeof fetch === 'function' ? fetch.bind(globalObj) : null);
    var cryptoImpl = env.crypto || (globalObj && globalObj.crypto) || null;
    var prefsPrefix = typeof env.prefsPrefix === 'string' && env.prefsPrefix ? env.prefsPrefix : 'warnerd.web.v1.';
    var memoryPrefs = Object.create(null);
    var deckCodecContext = null;

    var requestSeq = 0;
    var eventSeq = 0;
    var activeSwitchSeq = 0;
    var activeSwitchAbort = null;
    var listeners = new Map();

    // Verified cache + in-flight deduplication (key -> verified parsed object / promise)
    var verifiedCache = new Map();
    var inflightCache = new Map();

    // Desktop host pending requests map (for desktop-webview2 mode)
    var hostPending = new Map();
    var hostMessageHandler = null;

    if (capabilities.runtime === 'desktop-webview2' && win && win.chrome && win.chrome.webview && typeof win.chrome.webview.addEventListener === 'function') {
      hostMessageHandler = function (ev) {
        try {
          var raw = ev && ev.data;
          var msg = typeof raw === 'string' ? parseJsonStrictText(raw, { requireObjectRoot: false, source: 'host' }) : raw;
          if (msg && typeof msg === 'object') {
            assertSafeObjectGraph(msg, LIMITS.MAX_JSON_DEPTH, 'host');
          }
          if (msg && typeof msg === 'object' && msg.protocol === PROTOCOL && msg.type === 'response' && typeof msg.id === 'string' && hostPending.has(msg.id)) {
            var resolver = hostPending.get(msg.id);
            hostPending.delete(msg.id);
            resolver(msg);
            return;
          }
          var eventName = (msg && typeof msg === 'object' && typeof msg.type === 'string') ? ('host.' + msg.type) : 'host.message';
          emitEvent(eventName, msg);
        } catch (err) {
          emitEvent('bridge.security', isBridgeError(err) ? err : createBridgeError('CONTRACT_SCHEMA_INVALID', 'Rejected malformed host message.', 'host'));
        }
      };
      win.chrome.webview.addEventListener('message', hostMessageHandler);
    }

    function nextRequestMeta(action, payload) {
      requestSeq += 1;
      var id = 'req-' + String(requestSeq).padStart(6, '0');
      return Object.freeze({
        protocol: PROTOCOL,
        type: 'request',
        id: id,
        seq: requestSeq,
        action: action,
        payload: payload === undefined ? {} : payload,
        timestampUtc: nowUtc()
      });
    }

    function makeSuccessResponse(req, data) {
      return Object.freeze({
        protocol: PROTOCOL,
        type: 'response',
        id: req.id,
        seq: req.seq,
        action: req.action,
        ok: true,
        data: data === undefined ? null : data,
        error: null,
        timestampUtc: nowUtc()
      });
    }

    function makeErrorResponse(req, error) {
      var bridgeErr = isBridgeError(error)
        ? error
        : createBridgeError('CONTRACT_SCHEMA_INVALID', error && error.message ? error.message : 'Unexpected bridge failure.', 'bridge');
      return Object.freeze({
        protocol: PROTOCOL,
        type: 'response',
        id: req.id,
        seq: req.seq,
        action: req.action,
        ok: false,
        data: null,
        error: bridgeErr,
        timestampUtc: nowUtc()
      });
    }

    function emitEvent(eventName, payload) {
      eventSeq += 1;
      var envelope = Object.freeze({
        protocol: PROTOCOL,
        type: 'event',
        id: null, // BridgeEvent MUST keep top-level id: null (bridge-v1 §4.1 & §7.3)
        event: String(eventName),
        seq: eventSeq,
        payload: payload === undefined ? null : payload,
        timestampUtc: nowUtc()
      });
      var set = listeners.get(eventName);
      if (set) {
        set.forEach(function (fn) {
          try { fn(envelope); } catch (_e) {}
        });
      }
      var wild = listeners.get('*');
      if (wild) {
        wild.forEach(function (fn) {
          try { fn(envelope); } catch (_e) {}
        });
      }
      return envelope;
    }

    function on(eventName, handler) {
      if (typeof handler !== 'function') return function () {};
      var key = String(eventName || '*');
      if (!listeners.has(key)) listeners.set(key, new Set());
      listeners.get(key).add(handler);
      return function unsubscribe() {
        var set = listeners.get(key);
        if (set) set.delete(handler);
      };
    }

    // --- B-01 / B-02 Monotonic Switch Token & Two-Phase Atomic Commit ---

    function invalidatePendingSwitches() {
      activeSwitchSeq += 1;
      if (activeSwitchAbort) {
        try { activeSwitchAbort.abort(); } catch (_e) {}
      }
      activeSwitchAbort = typeof AbortController === 'function' ? new AbortController() : null;
      return {
        switchSeq: activeSwitchSeq,
        signal: activeSwitchAbort ? activeSwitchAbort.signal : undefined
      };
    }

    function getActiveSwitchSeq() {
      return activeSwitchSeq;
    }

    function isCurrentSwitch(seq) {
      return seq === activeSwitchSeq;
    }

    async function runAtomicSwitch(stageFn, commitFn) {
      var token = invalidatePendingSwitches();
      var seq = token.switchSeq;
      var assertCurrent = function () {
        if (seq !== activeSwitchSeq) {
          throw createBridgeError('ABORTED_STALE', 'Superseded by a newer switch sequence.', 'bridge', 'stale_switch');
        }
      };
      try {
        var staged = await stageFn({
          switchSeq: seq,
          signal: token.signal,
          assertCurrent: assertCurrent
        });
        if (seq !== activeSwitchSeq) {
          return {
            ok: false,
            stale: true,
            switchSeq: seq,
            data: null,
            error: createBridgeError('ABORTED_STALE', 'Stale response discarded before commit.', 'bridge', 'stale_switch')
          };
        }
        if (typeof commitFn === 'function') {
          commitFn(staged, seq);
        }
        emitEvent('switch.committed', { switchSeq: seq });
        return {
          ok: true,
          stale: false,
          switchSeq: seq,
          data: staged,
          error: null
        };
      } catch (err) {
        if (seq !== activeSwitchSeq || (err && err.code === 'ABORTED_STALE') || (err && err.name === 'AbortError' && seq !== activeSwitchSeq)) {
          return {
            ok: false,
            stale: true,
            switchSeq: seq,
            data: null,
            error: createBridgeError('ABORTED_STALE', 'Stale failure discarded silently.', 'bridge', 'stale_switch')
          };
        }
        var bridgeErr = isBridgeError(err)
          ? err
          : createBridgeError('NETWORK_OFFLINE', err && err.message ? err.message : 'Switch staging failed.', 'network');
        return {
          ok: false,
          stale: false,
          switchSeq: seq,
          data: null,
          error: bridgeErr
        };
      }
    }

    // --- Same-Origin Verified Fetch Engine (Fail-Closed, ZERO '?' Retry) ---

    function resolveBaseUrl(overrideBaseUrl) {
      if (typeof overrideBaseUrl === 'string' && overrideBaseUrl.length > 0) {
        return overrideBaseUrl;
      }
      if (loc && typeof loc.href === 'string') {
        return loc.href;
      }
      throw createBridgeError('ORIGIN_REJECTED', 'No valid origin base URL available.', 'bridge', 'missing_base_url');
    }

    async function fetchVerifiedJson(params) {
      if (capabilities.runtime === 'web-file-fallback') {
        throw createBridgeError('FILE_PROTOCOL_RESTRICTED', 'Same-origin fetch is disabled under file: offline degraded mode.', 'bridge', 'file_protocol_degraded');
      }
      if (!capabilities.canFetchSameOriginData) {
        throw createBridgeError('CAPABILITY_UNSUPPORTED', 'Current runtime does not permit same-origin network fetches.', 'bridge', 'fetch_disabled_in_runtime');
      }
      if (!fetchImpl) {
        throw createBridgeError('BRIDGE_UNAVAILABLE', 'Fetch API is unavailable.', 'bridge', 'fetch_missing');
      }
      var requireHash = params.expectedSha256 !== undefined && params.expectedSha256 !== null;
      if (requireHash && (!cryptoImpl || !cryptoImpl.subtle || typeof cryptoImpl.subtle.digest !== 'function')) {
        throw createBridgeError('CRYPTO_UNAVAILABLE', 'Web Crypto SHA-256 is required for artifact integrity verification.', 'validator', 'subtle_crypto_missing');
      }

      var baseUrl = resolveBaseUrl(params.baseUrl);
      var rootPrefixUrl = resolveBaseUrl(params.rootPrefixUrl || params.baseUrl);
      var resolvedUrl = validateRelativeJsonPath(params.path, baseUrl, rootPrefixUrl);
      var maxBytes = typeof params.maxBytes === 'number' ? params.maxBytes : LIMITS.SHARD_MAX_BYTES;
      var cacheKey = params.cacheKey || null;

      if (cacheKey && !params.bypassCache && verifiedCache.has(cacheKey)) {
        return { data: verifiedCache.get(cacheKey), cacheHit: true, url: resolvedUrl, byteLength: 0 };
      }

      var doFetchAndVerify = async function () {
        var controller = typeof AbortController === 'function' ? new AbortController() : null;
        var timeoutMs = typeof params.timeoutMs === 'number' && params.timeoutMs > 0 ? params.timeoutMs : 15000;
        var timer = null;
        var onExternalAbort = null;
        if (controller && params.signal) {
          if (params.signal.aborted) {
            throw createBridgeError('ABORTED_STALE', 'Request aborted before dispatch.', 'bridge', 'aborted');
          }
          onExternalAbort = function () { controller.abort(); };
          params.signal.addEventListener('abort', onExternalAbort, { once: true });
        }
        if (controller) {
          timer = setTimeout(function () { controller.abort(); }, timeoutMs);
        }

        var response;
        try {
          // Strict same-origin fetch; NEVER appends '?' query string or auto-retries on mismatch.
          response = await fetchImpl(resolvedUrl, {
            method: 'GET',
            credentials: 'same-origin',
            redirect: 'error',
            signal: controller ? controller.signal : undefined
          });
        } catch (netErr) {
          if (params.signal && params.signal.aborted) {
            throw createBridgeError('ABORTED_STALE', 'In-flight request aborted due to newer switch.', 'bridge', 'aborted');
          }
          if (netErr && netErr.name === 'AbortError') {
            throw createBridgeError('TIMEOUT', 'Network request timed out.', 'network', 'request_timeout');
          }
          throw createBridgeError('NETWORK_OFFLINE', 'Network request failed or unreachable.', 'network', 'fetch_failed');
        } finally {
          if (timer) clearTimeout(timer);
          if (params.signal && onExternalAbort) {
            params.signal.removeEventListener('abort', onExternalAbort);
          }
        }

        if (!response.ok) {
          if (response.status === 404) {
            throw createBridgeError('SHARD_NOT_FOUND', 'Requested JSON resource was not found (HTTP 404).', 'network', 'http_404');
          }
          throw createBridgeError('NETWORK_OFFLINE', 'HTTP error status ' + response.status + '.', 'network', 'http_error');
        }

        var contentLengthHeader = response.headers && typeof response.headers.get === 'function'
          ? response.headers.get('content-length')
          : null;
        if (contentLengthHeader !== null && /^\d+$/.test(contentLengthHeader.trim())) {
          var declaredLen = Number(contentLengthHeader.trim());
          if (declaredLen > maxBytes) {
            throw createBridgeError('PAYLOAD_TOO_LARGE', 'Declared Content-Length exceeds safety limit.', 'validator', 'content_length_exceeded');
          }
        }

        var buf = await response.arrayBuffer();
        var bytes = new Uint8Array(buf);

        // 1. Hard size limit check
        if (bytes.byteLength > maxBytes) {
          if (cacheKey) verifiedCache.delete(cacheKey);
          throw createBridgeError('PAYLOAD_TOO_LARGE', 'Artifact byte size exceeds contract limit.', 'validator', 'artifact_size_exceeded');
        }

        // 2. Exact sizeBytes integrity check (checked before hash per public-unit-db-export-v1 §3.3)
        if (params.expectedSizeBytes !== undefined && params.expectedSizeBytes !== null) {
          if (bytes.byteLength !== params.expectedSizeBytes) {
            if (cacheKey) verifiedCache.delete(cacheKey);
            throw createBridgeError(
              'INTEGRITY_SIZE_MISMATCH',
              'Artifact byte length mismatch (expected ' + params.expectedSizeBytes + ', got ' + bytes.byteLength + ').',
              'validator',
              'size_bytes_mismatch'
            );
          }
        }

        // 3. Full 64-hex lowercase SHA-256 integrity check (Fail-Closed, ZERO '?' retry)
        if (requireHash) {
          if (typeof params.expectedSha256 !== 'string' || !SHA256_HEX_RE.test(params.expectedSha256)) {
            if (cacheKey) verifiedCache.delete(cacheKey);
            throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'Expected SHA-256 digest is malformed.', 'validator', 'invalid_expected_sha256');
          }
          var actualHash = await computeSha256Hex(bytes, cryptoImpl);
          if (actualHash !== params.expectedSha256) {
            if (cacheKey) verifiedCache.delete(cacheKey);
            throw createBridgeError('INTEGRITY_HASH_MISMATCH', 'Artifact SHA-256 digest verification failed.', 'validator', 'sha256_mismatch');
          }
        }

        // 4. Strict UTF-8 no-BOM + depth <= 64 + prototype pollution rejection + JSON parse
        var parsed = parseJsonStrictBytes(bytes, { requireObjectRoot: true, source: 'validator' });

        // 5. Contract-specific validator
        if (typeof params.validator === 'function') {
          params.validator(parsed);
        }

        if (cacheKey) {
          verifiedCache.set(cacheKey, parsed);
        }
        return { data: parsed, cacheHit: false, url: resolvedUrl, byteLength: bytes.byteLength };
      };

      // Deduplicate concurrent identical verified requests (only when not carrying an external abort signal that could cancel shared listeners)
      if (cacheKey && !params.signal) {
        if (inflightCache.has(cacheKey)) {
          return inflightCache.get(cacheKey);
        }
        var sharedPromise = doFetchAndVerify().finally(function () {
          inflightCache.delete(cacheKey);
        });
        inflightCache.set(cacheKey, sharedPromise);
        return sharedPromise;
      }

      return doFetchAndVerify();
    }

    // --- Offline Snapshot Reader ---

    function readOfflineSnapshot() {
      if (!detected.offlineProbe) {
        return null;
      }
      if (detected.offlineProbe.kind === 'data-island') {
        var rawText = detected.offlineProbe.element.textContent || '';
        return parseJsonStrictText(rawText, { requireObjectRoot: true, source: 'validator' });
      }
      if (detected.offlineProbe.kind === 'legacy-export-document') {
        var legacyDoc = detected.offlineProbe.value;
        if (legacyDoc === null || typeof legacyDoc !== 'object' || Array.isArray(legacyDoc)) {
          throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'Legacy exportDocument must be an object.', 'validator', 'legacy_not_object');
        }
        assertSafeObjectGraph(legacyDoc, LIMITS.MAX_JSON_DEPTH, 'validator');
        return legacyDoc;
      }
      return null;
    }

    // --- Preferences Store ---

    function readPref(key) {
      var safeKey = String(key || '');
      if (!/^[A-Za-z0-9._-]{1,64}$/.test(safeKey)) {
        throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'Invalid preference key.', 'validator', 'invalid_pref_key');
      }
      if (capabilities.canPersistUiPrefs && capabilities.runtime !== 'desktop-webview2') {
        try {
          var ls = env.storage || (win && win.localStorage);
          if (ls) {
            var raw = ls.getItem(prefsPrefix + safeKey);
            if (raw !== null) {
              return parseJsonStrictText(raw, { requireObjectRoot: false, source: 'bridge' });
            }
          }
        } catch (_e) {
          // Graceful fallback to in-memory prefs
        }
      }
      return Object.prototype.hasOwnProperty.call(memoryPrefs, safeKey) ? memoryPrefs[safeKey] : null;
    }

    function writePref(key, value) {
      var safeKey = String(key || '');
      if (!/^[A-Za-z0-9._-]{1,64}$/.test(safeKey)) {
        throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'Invalid preference key.', 'validator', 'invalid_pref_key');
      }
      assertSafeObjectGraph(value, 8, 'validator');
      memoryPrefs[safeKey] = value;
      if (capabilities.canPersistUiPrefs && capabilities.runtime !== 'desktop-webview2') {
        try {
          var ls = env.storage || (win && win.localStorage);
          if (ls) {
            ls.setItem(prefsPrefix + safeKey, JSON.stringify(value));
          }
        } catch (_e) {
          // Graceful fallback to in-memory prefs
        }
      }
      return { key: safeKey, persisted: capabilities.canPersistUiPrefs };
    }

    // --- Local File JSON Import (<= 20 MiB, strictly memory-only) ---

    async function importLocalJson(payload) {
      if (!capabilities.canImportLocalJson) {
        throw createBridgeError('CAPABILITY_UNSUPPORTED', 'Local JSON import is not supported in this runtime.', 'bridge', 'import_disabled');
      }
      var bytes;
      var fileName = 'local.json';
      if (payload && payload.file) {
        var file = payload.file;
        fileName = typeof file.name === 'string' ? file.name : 'local.json';
        if (typeof file.size === 'number' && file.size > LIMITS.LOCAL_IMPORT_MAX_BYTES) {
          throw createBridgeError('PAYLOAD_TOO_LARGE', 'Local JSON file exceeds 20 MiB limit.', 'validator', 'local_file_too_large');
        }
        if (typeof file.arrayBuffer === 'function') {
          bytes = new Uint8Array(await file.arrayBuffer());
        } else if (typeof FileReader !== 'undefined') {
          bytes = await new Promise(function (resolve, reject) {
            var reader = new FileReader();
            reader.onload = function () { resolve(new Uint8Array(reader.result)); };
            reader.onerror = function () { reject(createBridgeError('JSON_PARSE_ERROR', 'Failed to read local file.', 'bridge', 'file_read_error')); };
            reader.readAsArrayBuffer(file);
          });
        } else {
          throw createBridgeError('BRIDGE_UNAVAILABLE', 'No local file reader available.', 'bridge', 'file_reader_missing');
        }
      } else if (payload && payload.bytes) {
        bytes = payload.bytes instanceof Uint8Array ? payload.bytes : new Uint8Array(payload.bytes);
        if (typeof payload.fileName === 'string') fileName = payload.fileName;
      } else if (payload && typeof payload.text === 'string') {
        bytes = new TextEncoder().encode(payload.text);
        if (typeof payload.fileName === 'string') fileName = payload.fileName;
      } else {
        throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'importLocalJson requires file, bytes, or text.', 'validator', 'missing_import_source');
      }

      if (bytes.byteLength > LIMITS.LOCAL_IMPORT_MAX_BYTES) {
        throw createBridgeError('PAYLOAD_TOO_LARGE', 'Local JSON payload exceeds 20 MiB limit.', 'validator', 'local_file_too_large');
      }

      var parsed = parseJsonStrictBytes(bytes, { requireObjectRoot: true, source: 'validator' });
      var expectedKind = payload && payload.kind ? payload.kind : 'vdt-full';
      if (expectedKind === 'vdt-full') {
        validateVdtDocument(parsed, 'full', null);
      } else if (expectedKind === 'public-unit-db-manifest') {
        validatePublicUnitDbManifest(parsed);
      }
      return {
        fileName: fileName,
        sizeBytes: bytes.byteLength,
        document: parsed
      };
    }

    // --- Desktop Dual-Track Action Dispatch (bridge-v1 §7) ---

    function forwardToDesktopHost(req) {
      if (capabilities.runtime !== 'desktop-webview2') {
        return Promise.resolve(makeErrorResponse(
          req,
          createBridgeError('CAPABILITY_UNSUPPORTED', 'Desktop host action is unavailable in ' + capabilities.runtime + '.', 'bridge', 'desktop_only_action')
        ));
      }
      var webview = win.chrome.webview;
      // Legacy dual-track mapping for studio.* / settings.* during desktop migration
      var payload = req.payload || {};
      var legacyMsg = null;
      if (req.action === 'studio.generate') {
        legacyMsg = { type: 'generate', oldVer: payload.oldVer, newVer: payload.newVer };
      } else if (req.action === 'studio.exportHtml') {
        legacyMsg = { type: 'exportHtml', oldVer: payload.oldVer, newVer: payload.newVer, filename: payload.filename || '' };
      } else if (req.action === 'studio.unit') {
        if (typeof payload.unit !== 'string' || payload.unit.length === 0 || payload.unit.length > 250) {
          return Promise.resolve(makeErrorResponse(req, createBridgeError('CONTRACT_SCHEMA_INVALID', 'studio.unit requires non-empty unit id <= 250 chars.', 'validator', 'invalid_unit_id')));
        }
        legacyMsg = { unit: payload.unit, old: Boolean(payload.old) };
      } else if (req.action === 'studio.rendered') {
        legacyMsg = 'rendered';
      } else if (req.action.indexOf('settings.') === 0) {
        var sub = req.action.slice('settings.'.length);
        legacyMsg = payload.settings !== undefined ? { type: sub, settings: payload.settings } : { type: sub };
      }

      try {
        webview.postMessage(legacyMsg !== null ? legacyMsg : req);
        return Promise.resolve(makeSuccessResponse(req, { dispatched: true }));
      } catch (_e) {
        return Promise.resolve(makeErrorResponse(req, createBridgeError('BRIDGE_UNAVAILABLE', 'Failed to post message to WebView2 host.', 'host', 'post_message_failed')));
      }
    }

    // --- Unified Action Router (bridge-v1 §4.1 & §4.2) ---

    async function invoke(action, payload) {
      var req = nextRequestMeta(String(action || ''), payload === undefined ? {} : payload);

      // Reject prototype pollution keys in request payload immediately
      try {
        assertSafeObjectGraph(req.payload, LIMITS.MAX_JSON_DEPTH, 'validator');
      } catch (err) {
        return makeErrorResponse(req, err);
      }

      if (!Object.prototype.hasOwnProperty.call(ALLOWED_ACTIONS, req.action)) {
        return makeErrorResponse(req, createBridgeError('ACTION_FORBIDDEN', 'Unknown or disallowed bridge action.', 'bridge', 'action_not_in_allowlist'));
      }

      try {
        if (req.action === 'bridge.getCapabilities') {
          return makeSuccessResponse(req, capabilities);
        }

        if (req.action === 'prefs.get') {
          return makeSuccessResponse(req, { value: readPref(req.payload.key) });
        }

        if (req.action === 'prefs.set') {
          return makeSuccessResponse(req, writePref(req.payload.key, req.payload.value));
        }

        if (req.action === 'clipboard.writeText') {
          var text = req.payload.text;
          if (typeof text !== 'string') {
            throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'clipboard.writeText requires string text.', 'validator', 'invalid_clipboard_text');
          }
          var clip = env.clipboard || (typeof navigator !== 'undefined' && navigator.clipboard);
          if (!clip || typeof clip.writeText !== 'function') {
            throw createBridgeError('CAPABILITY_UNSUPPORTED', 'Clipboard write API is unavailable.', 'bridge', 'clipboard_unavailable');
          }
          try {
            await clip.writeText(text);
            return makeSuccessResponse(req, { copied: true });
          } catch (_e) {
            throw createBridgeError('CAPABILITY_UNSUPPORTED', 'Clipboard write permission denied.', 'bridge', 'clipboard_denied');
          }
        }

        if (req.action === 'data.loadManifest') {
          var kind = req.payload.channel === 'unit-db' ? 'unit-db' : 'vdt';
          var mPath = req.payload.path || 'manifest.json';
          var mRes = await fetchVerifiedJson({
            path: mPath,
            baseUrl: req.payload.baseUrl,
            rootPrefixUrl: req.payload.rootPrefixUrl || req.payload.baseUrl,
            maxBytes: LIMITS.MANIFEST_MAX_BYTES,
            expectedSizeBytes: req.payload.expectedSizeBytes,
            expectedSha256: req.payload.expectedSha256,
            signal: req.payload.signal,
            timeoutMs: req.payload.timeoutMs,
            validator: function (doc) {
              if (kind === 'unit-db') {
                validatePublicUnitDbManifest(doc);
              } else {
                validateVdtDocument(doc, 'manifest', null);
              }
            }
          });
          return makeSuccessResponse(req, mRes);
        }

        if (req.action === 'data.loadIndex') {
          var iRes = await fetchVerifiedJson({
            path: req.payload.path,
            baseUrl: req.payload.baseUrl,
            rootPrefixUrl: req.payload.rootPrefixUrl || req.payload.baseUrl,
            maxBytes: LIMITS.SHARD_MAX_BYTES,
            expectedSizeBytes: req.payload.expectedSizeBytes,
            expectedSha256: req.payload.expectedSha256,
            cacheKey: req.payload.pairId ? (req.payload.pairId + '::' + req.payload.path) : null,
            signal: req.payload.signal,
            timeoutMs: req.payload.timeoutMs,
            validator: function (doc) {
              validateVdtDocument(doc, 'index', null);
            }
          });
          return makeSuccessResponse(req, iRes);
        }

        if (req.action === 'data.loadShard') {
          var sRes = await fetchVerifiedJson({
            path: req.payload.path,
            baseUrl: req.payload.pairBaseUrl || req.payload.baseUrl,
            rootPrefixUrl: req.payload.rootPrefixUrl || req.payload.pairBaseUrl || req.payload.baseUrl,
            maxBytes: LIMITS.SHARD_MAX_BYTES,
            expectedSizeBytes: req.payload.expectedSizeBytes,
            expectedSha256: req.payload.expectedSha256,
            cacheKey: req.payload.pairId ? (req.payload.pairId + '::' + req.payload.path) : null,
            signal: req.payload.signal,
            timeoutMs: req.payload.timeoutMs,
            validator: function (doc) {
              validateVdtDocument(doc, req.payload.expectedBundleType || null, req.payload.expectedPairMeta || null);
            }
          });
          return makeSuccessResponse(req, sRes);
        }

        if (req.action === 'data.loadArtifact') {
          var artifactKind = req.payload.artifactKind;
          var maxArtifactBytes = artifactKind === 'units'
            ? LIMITS.UNITS_MAX_BYTES
            : (artifactKind === 'codec-map' ? LIMITS.CODEC_MAP_MAX_BYTES : LIMITS.MANIFEST_MAX_BYTES);
          var aRes = await fetchVerifiedJson({
            path: req.payload.path,
            baseUrl: req.payload.baseUrl,
            rootPrefixUrl: req.payload.rootPrefixUrl || req.payload.baseUrl,
            maxBytes: maxArtifactBytes,
            expectedSizeBytes: req.payload.expectedSizeBytes,
            expectedSha256: req.payload.expectedSha256,
            cacheKey: req.payload.cacheKey || null,
            signal: req.payload.signal,
            timeoutMs: req.payload.timeoutMs,
            validator: function (doc) {
              if (artifactKind === 'manifest') {
                validatePublicUnitDbManifest(doc);
              } else if (artifactKind === 'codec-map') {
                validatePublicCodecMap(doc, req.payload.manifest || null);
              } else if (artifactKind === 'units') {
                validatePublicUnits(doc, req.payload.manifest || null);
              } else {
                throw createBridgeError('CONTRACT_SCHEMA_INVALID', 'Unknown public artifactKind.', 'validator', 'unknown_artifact_kind');
              }
            }
          });
          return makeSuccessResponse(req, aRes);
        }

        if (req.action === 'data.importLocalJson') {
          var imported = await importLocalJson(req.payload);
          return makeSuccessResponse(req, imported);
        }

        if (req.action === 'deck.encode' || req.action === 'deck.decode') {
          var codecLib = resolveDeckCodecLib();
          var activeCtx = (req.payload && req.payload.codecContext) || deckCodecContext;

          if (req.action === 'deck.decode') {
            var code = req.payload.code;
            if (codecLib && typeof codecLib.sanitizeRawCodeInput === 'function') {
              var cleanedByLib = codecLib.sanitizeRawCodeInput(code);
              if (!activeCtx) {
                // Validate Base64 strictly even when unbound (preserves W1-04B input bounds contract)
                codecLib.decodeBase64Strict(cleanedByLib);
                throw createBridgeError('CAPABILITY_UNSUPPORTED', 'DeckCodec mapping is not bound yet.', 'bridge', 'deck_codec_unbound');
              }
              var decodedDto = codecLib.decode(code, activeCtx);
              return makeSuccessResponse(req, decodedDto);
            }
            if (typeof code !== 'string') {
              throw createBridgeError('DECK_CODEC_INVALID', 'Deck code must be a string.', 'validator', 'not_string');
            }
            if (code.length > LIMITS.DECK_CODE_RAW_MAX) {
              throw createBridgeError('PAYLOAD_TOO_LARGE', 'Raw deck code exceeds 8,192 UTF-16 code units.', 'validator', 'deck_code_raw_too_long');
            }
            var cleaned = code.replace(/[ \t\r\n]/g, '');
            if (cleaned.length === 0) {
              throw createBridgeError('DECK_CODEC_INVALID', 'Deck code is empty after ASCII whitespace removal.', 'validator', 'deck_code_empty');
            }
            if (cleaned.length > LIMITS.DECK_CODE_CLEAN_MAX) {
              throw createBridgeError('PAYLOAD_TOO_LARGE', 'Cleaned deck code exceeds 2,048 Base64 characters.', 'validator', 'deck_code_clean_too_long');
            }
            if (!/^[A-Za-z0-9+/]+={0,2}$/.test(cleaned) || (cleaned.length % 4) !== 0) {
              throw createBridgeError('DECK_CODEC_INVALID', 'Deck code is not valid standard RFC 4648 Base64.', 'validator', 'invalid_base64');
            }
            throw createBridgeError('CAPABILITY_UNSUPPORTED', 'DeckCodec library is unavailable.', 'bridge', 'deck_codec_unbound');
          }

          if (!codecLib || !activeCtx) {
            throw createBridgeError('CAPABILITY_UNSUPPORTED', 'DeckCodec mapping is not bound yet.', 'bridge', 'deck_codec_unbound');
          }
          var deckInput = req.payload && req.payload.deck ? req.payload.deck : req.payload;
          var encodedRes = codecLib.encode(deckInput, activeCtx);
          return makeSuccessResponse(req, encodedRes);
        }

        if (req.action.indexOf('studio.') === 0 || req.action.indexOf('settings.') === 0) {
          return forwardToDesktopHost(req);
        }

        throw createBridgeError('ACTION_FORBIDDEN', 'Unhandled action rejected.', 'bridge', 'unhandled_action');
      } catch (err) {
        return makeErrorResponse(req, err);
      }
    }

    // Convenience helper to load & cross-verify the 3-file public Unit DB bundle atomically
    async function loadPublicUnitDbBundle(manifestPath, baseUrl, signal) {
      var mResp = await invoke('data.loadManifest', {
        channel: 'unit-db',
        path: manifestPath || 'manifest.json',
        baseUrl: baseUrl,
        rootPrefixUrl: baseUrl,
        signal: signal
      });
      if (!mResp.ok) return mResp;

      var manifest = mResp.data.data;
      var manifestDirUrl = mResp.data.url.replace(/[^/]*$/, '');
      var codecEntry = manifest.files.find(function (f) { return f.path === 'codec-map.json'; });
      var unitsEntry = manifest.files.find(function (f) { return f.path === 'units.json'; });

      var results = await Promise.all([
        invoke('data.loadArtifact', {
          artifactKind: 'codec-map',
          path: codecEntry.path,
          baseUrl: manifestDirUrl,
          rootPrefixUrl: manifestDirUrl,
          expectedSizeBytes: codecEntry.sizeBytes,
          expectedSha256: codecEntry.sha256,
          manifest: manifest,
          cacheKey: 'unit-db::' + manifest.datasetVersion + '::codec-map.json',
          signal: signal
        }),
        invoke('data.loadArtifact', {
          artifactKind: 'units',
          path: unitsEntry.path,
          baseUrl: manifestDirUrl,
          rootPrefixUrl: manifestDirUrl,
          expectedSizeBytes: unitsEntry.sizeBytes,
          expectedSha256: unitsEntry.sha256,
          manifest: manifest,
          cacheKey: 'unit-db::' + manifest.datasetVersion + '::units.json',
          signal: signal
        })
      ]);

      if (!results[0].ok) return results[0];
      if (!results[1].ok) return results[1];

      var codecMap = results[0].data.data;
      var unitsDoc = results[1].data.data;

      // Cross-file count & ID set closure check
      if (codecMap.divisions.length !== unitsDoc.divisions.length || codecMap.units.length !== unitsDoc.units.length) {
        var req = nextRequestMeta('data.loadArtifact', {});
        return makeErrorResponse(req, createBridgeError('POLICY_FAIL_CLOSED', 'codec-map.json and units.json entity counts disagree.', 'validator', 'cross_file_count_mismatch'));
      }
      if (manifest.counts.divisionCount !== unitsDoc.divisions.length || manifest.counts.unitCount !== unitsDoc.units.length) {
        var req2 = nextRequestMeta('data.loadArtifact', {});
        return makeErrorResponse(req2, createBridgeError('POLICY_FAIL_CLOSED', 'manifest counts disagree with units.json.', 'validator', 'manifest_count_mismatch'));
      }

      var codecLibBind = resolveDeckCodecLib();
      if (codecLibBind && typeof codecLibBind.createContext === 'function') {
        try {
          deckCodecContext = codecLibBind.createContext(unitsDoc, codecMap, manifest);
        } catch (bindErr) {
          deckCodecContext = null;
          var reqBind = nextRequestMeta('data.loadArtifact', {});
          return makeErrorResponse(reqBind, bindErr);
        }
      }

      var reqOk = nextRequestMeta('data.loadArtifact', {});
      return makeSuccessResponse(reqOk, {
        manifest: manifest,
        codecMap: codecMap,
        units: unitsDoc
      });
    }

    function bindDeckCodec(unitsDoc, codecMap, manifest) {
      var codecLib = resolveDeckCodecLib();
      if (!codecLib || typeof codecLib.createContext !== 'function') {
        throw createBridgeError('CAPABILITY_UNSUPPORTED', 'DeckCodec library is unavailable.', 'bridge', 'deck_codec_missing');
      }
      deckCodecContext = null;
      deckCodecContext = codecLib.createContext(unitsDoc, codecMap, manifest);
      return deckCodecContext;
    }

    function clearDeckCodec() {
      deckCodecContext = null;
    }

    function isDeckCodecBound() {
      return deckCodecContext !== null;
    }

    function clearCache() {
      verifiedCache.clear();
      inflightCache.clear();
    }

    function getCacheSize() {
      return verifiedCache.size;
    }

    function hasCachedKey(key) {
      return verifiedCache.has(key);
    }

    function destroy() {
      if (hostMessageHandler && win && win.chrome && win.chrome.webview && typeof win.chrome.webview.removeEventListener === 'function') {
        win.chrome.webview.removeEventListener('message', hostMessageHandler);
      }
      invalidatePendingSwitches();
      clearCache();
      listeners.clear();
    }

    return Object.freeze({
      protocol: PROTOCOL,
      bridgeVersion: BRIDGE_VERSION,
      getCapabilities: function () { return capabilities; },
      invoke: invoke,
      on: on,
      emitEvent: emitEvent,
      invalidatePendingSwitches: invalidatePendingSwitches,
      getActiveSwitchSeq: getActiveSwitchSeq,
      isCurrentSwitch: isCurrentSwitch,
      runAtomicSwitch: runAtomicSwitch,
      readOfflineSnapshot: readOfflineSnapshot,
      loadPublicUnitDbBundle: loadPublicUnitDbBundle,
      bindDeckCodec: bindDeckCodec,
      clearDeckCodec: clearDeckCodec,
      isDeckCodecBound: isDeckCodecBound,
      clearCache: clearCache,
      getCacheSize: getCacheSize,
      hasCachedKey: hasCachedKey,
      destroy: destroy
    });
  }

  var defaultBridgeInstance = null;

  function getDefaultBridge() {
    if (!defaultBridgeInstance) {
      defaultBridgeInstance = createBridge();
    }
    return defaultBridgeInstance;
  }

  return Object.freeze({
    PROTOCOL: PROTOCOL,
    BRIDGE_VERSION: BRIDGE_VERSION,
    OFFLINE_SNAPSHOT_ELEMENT_ID: OFFLINE_SNAPSHOT_ELEMENT_ID,
    LIMITS: LIMITS,
    ERROR_META: ERROR_META,
    ALLOWED_ACTIONS: ALLOWED_ACTIONS,
    createBridge: createBridge,
    getDefaultBridge: getDefaultBridge,
    createBridgeError: createBridgeError,
    isBridgeError: isBridgeError,
    parseJsonStrictText: parseJsonStrictText,
    parseJsonStrictBytes: parseJsonStrictBytes,
    assertSafeObjectGraph: assertSafeObjectGraph,
    serializeJsonDataIsland: serializeJsonDataIsland,
    buildOfflineDataIslandTag: buildOfflineDataIslandTag,
    validateRelativeJsonPath: validateRelativeJsonPath,
    validateExternalUrl: validateExternalUrl,
    validateVdtDocument: validateVdtDocument,
    validatePublicUnitDbManifest: validatePublicUnitDbManifest,
    validatePublicCodecMap: validatePublicCodecMap,
    validatePublicUnits: validatePublicUnits,
    computeSha256Hex: computeSha256Hex
  });
});
