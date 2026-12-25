/*
 * WARNerdDeckCodec v1.1.0 (contractId: "deck-codec-golden-v1", schemaVersion: "1.1.0", CodeVersion: 3)
 * Pure static JS WARNO Deck Code encoder/decoder with strict canonical bitstream
 * validation and Fail-Closed public-unit-db-export-v1 semantic verification.
 * Zero external dependencies; identical behavior across Node.js and browsers.
 */
(function (root, factory) {
  'use strict';
  var api = factory(root);
  if (typeof module === 'object' && module && typeof module.exports === 'object') {
    module.exports = api;
  }
  if (root && typeof root === 'object') {
    try {
      Object.defineProperty(root, 'WARNerdDeckCodec', {
        value: api,
        writable: false,
        enumerable: true,
        configurable: false
      });
    } catch (_e) {
      root.WARNerdDeckCodec = api;
    }
  }
})(typeof globalThis !== 'undefined' ? globalThis : this, function (globalObj) {
  'use strict';

  var SCHEMA_VERSION = '1.1.0';
  var CODE_VERSION = 3;
  var FIELD_LEN_BITS = 5;
  var RAW_MAX_LEN = 8192;
  var CLEAN_MAX_LEN = 2048;
  var MIN_CARDS = 1;
  var MAX_CARDS = 200;
  var MIN_XP_BITS = 1;
  var MAX_XP_BITS = 8;
  var MIN_UNIT_BITS = 12;
  var MAX_UNIT_BITS = 24;
  var MAX_UNIT_CODE = (1 << MAX_UNIT_BITS) - 1; // 16777215
  var MAX_VET = (1 << MAX_XP_BITS) - 1;         // 255
  var MAX_FIELD_BITS = 24;

  var SEMVER_V1_RE = /^1\.\d+\.\d+$/;
  var SHA256_HEX_RE = /^[0-9a-f]{64}$/;
  var POLICY_VERSION_EXPECTED = 'public-visibility-policy-v1';

  var B64_ALPHABET = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/';
  var B64_LOOKUP = (function () {
    var table = new Int16Array(128);
    table.fill(-1);
    for (var i = 0; i < B64_ALPHABET.length; i++) {
      table[B64_ALPHABET.charCodeAt(i)] = i;
    }
    return table;
  })();

  function makeError(code, detail, reason) {
    var bridge = globalObj && globalObj.WARNerdBridge;
    if (bridge && typeof bridge.createBridgeError === 'function') {
      return bridge.createBridgeError(code, detail, 'validator', reason);
    }
    var category = code === 'POLICY_FAIL_CLOSED'
      ? 'policy'
      : (code === 'CONTRACT_SCHEMA_INVALID' ? 'contract' : 'input');
    var keyMap = {
      DECK_CODEC_INVALID: 'err.deck_codec_invalid',
      PAYLOAD_TOO_LARGE: 'err.payload_too_large',
      POLICY_FAIL_CLOSED: 'err.policy_fail_closed',
      CONTRACT_SCHEMA_INVALID: 'err.contract_schema_invalid'
    };
    var err = {
      code: code,
      category: category,
      retryable: false,
      userMessageKey: keyMap[code] || 'err.contract_schema_invalid',
      detailSanitized: String(detail || code),
      source: 'validator'
    };
    if (reason) err.reason = reason;
    return Object.freeze(err);
  }

  // Integer-shift bit length (deck-codec-golden-v1 §2.1: forbids Math.log2)
  function bitLen(v) {
    if (!Number.isInteger(v) || v < 0) {
      throw makeError('DECK_CODEC_INVALID', 'Bit length requires a non-negative integer.', 'negative_int');
    }
    var n = 0;
    var x = v >>> 0;
    while (x > 0) {
      n += 1;
      x >>>= 1;
    }
    return n;
  }

  // Strict RFC 4648 Standard Base64 encoder (no newlines, no URL-safe alphabet)
  function encodeBase64(bytes) {
    var u8 = bytes instanceof Uint8Array ? bytes : new Uint8Array(bytes);
    var out = '';
    var i = 0;
    for (; i + 2 < u8.length; i += 3) {
      var n = (u8[i] << 16) | (u8[i + 1] << 8) | u8[i + 2];
      out += B64_ALPHABET[(n >>> 18) & 63]
        + B64_ALPHABET[(n >>> 12) & 63]
        + B64_ALPHABET[(n >>> 6) & 63]
        + B64_ALPHABET[n & 63];
    }
    var rem = u8.length - i;
    if (rem === 1) {
      var n1 = u8[i] << 16;
      out += B64_ALPHABET[(n1 >>> 18) & 63] + B64_ALPHABET[(n1 >>> 12) & 63] + '==';
    } else if (rem === 2) {
      var n2 = (u8[i] << 16) | (u8[i + 1] << 8);
      out += B64_ALPHABET[(n2 >>> 18) & 63] + B64_ALPHABET[(n2 >>> 12) & 63] + B64_ALPHABET[(n2 >>> 6) & 63] + '=';
    }
    return out;
  }

  // Strict RFC 4648 Standard Base64 decoder (rejects URL-safe, wrong '=', non-zero pad bits)
  function decodeBase64Strict(str) {
    if (typeof str !== 'string' || str.length === 0) {
      throw makeError('DECK_CODEC_INVALID', 'Deck code is empty.', 'deck_code_empty');
    }
    if ((str.length % 4) !== 0) {
      throw makeError('DECK_CODEC_INVALID', 'Base64 length is not a multiple of 4.', 'invalid_base64_length');
    }
    var pad = 0;
    if (str.charCodeAt(str.length - 1) === 61) { // '='
      pad += 1;
      if (str.charCodeAt(str.length - 2) === 61) {
        pad += 1;
      }
    }
    var dataLen = str.length - pad;
    var outLen = (str.length / 4) * 3 - pad;
    var out = new Uint8Array(outLen);
    var outIdx = 0;

    for (var i = 0; i < str.length; i += 4) {
      var c0 = str.charCodeAt(i);
      var c1 = str.charCodeAt(i + 1);
      var c2 = str.charCodeAt(i + 2);
      var c3 = str.charCodeAt(i + 3);
      var isLastQuad = (i + 4 === str.length);

      if (c0 >= 128 || c1 >= 128 || c2 >= 128 || c3 >= 128) {
        throw makeError('DECK_CODEC_INVALID', 'Non-ASCII character in Base64 deck code.', 'invalid_base64_char');
      }
      var v0 = B64_LOOKUP[c0];
      var v1 = B64_LOOKUP[c1];
      if (v0 < 0 || v1 < 0) {
        throw makeError('DECK_CODEC_INVALID', 'Illegal Base64 character in deck code.', 'invalid_base64_char');
      }

      if (isLastQuad && pad === 2) {
        if (c2 !== 61 || c3 !== 61) {
          throw makeError('DECK_CODEC_INVALID', 'Malformed Base64 padding.', 'invalid_base64_padding');
        }
        // Canonical Base64: unused lower 4 bits of v1 MUST be zero
        if ((v1 & 0x0F) !== 0) {
          throw makeError('DECK_CODEC_INVALID', 'Non-canonical non-zero Base64 pad bits rejected.', 'non_canonical_base64_pad_bits');
        }
        out[outIdx++] = ((v0 << 2) | (v1 >>> 4)) & 0xFF;
      } else if (isLastQuad && pad === 1) {
        if (c3 !== 61) {
          throw makeError('DECK_CODEC_INVALID', 'Malformed Base64 padding.', 'invalid_base64_padding');
        }
        var v2p = B64_LOOKUP[c2];
        if (v2p < 0) {
          throw makeError('DECK_CODEC_INVALID', 'Illegal Base64 character before padding.', 'invalid_base64_char');
        }
        // Canonical Base64: unused lower 2 bits of v2 MUST be zero
        if ((v2p & 0x03) !== 0) {
          throw makeError('DECK_CODEC_INVALID', 'Non-canonical non-zero Base64 pad bits rejected.', 'non_canonical_base64_pad_bits');
        }
        out[outIdx++] = ((v0 << 2) | (v1 >>> 4)) & 0xFF;
        out[outIdx++] = (((v1 & 0x0F) << 4) | (v2p >>> 2)) & 0xFF;
      } else {
        if (i + 2 >= dataLen || i + 3 >= dataLen) {
          throw makeError('DECK_CODEC_INVALID', 'Misplaced Base64 padding character.', 'invalid_base64_padding');
        }
        var v2 = B64_LOOKUP[c2];
        var v3 = B64_LOOKUP[c3];
        if (v2 < 0 || v3 < 0) {
          throw makeError('DECK_CODEC_INVALID', 'Illegal Base64 character in deck code.', 'invalid_base64_char');
        }
        out[outIdx++] = ((v0 << 2) | (v1 >>> 4)) & 0xFF;
        out[outIdx++] = (((v1 & 0x0F) << 4) | (v2 >>> 2)) & 0xFF;
        out[outIdx++] = (((v2 & 0x03) << 6) | v3) & 0xFF;
      }
    }
    return out;
  }

  function sanitizeRawCodeInput(code) {
    if (typeof code !== 'string') {
      throw makeError('DECK_CODEC_INVALID', 'Deck code must be a string.', 'not_string');
    }
    // Check raw UTF-16 length BEFORE any stripping (deck-codec-golden-v1 §3.1)
    if (code.length > RAW_MAX_LEN) {
      throw makeError('PAYLOAD_TOO_LARGE', 'Raw deck code exceeds 8,192 UTF-16 code units.', 'deck_code_raw_too_long');
    }
    // Strip ONLY the 4 ASCII whitespace chars: space, tab, LF, CR
    var cleaned = code.replace(/[ \t\r\n]/g, '');
    if (cleaned.length === 0) {
      throw makeError('DECK_CODEC_INVALID', 'Deck code is empty after ASCII whitespace removal.', 'deck_code_empty');
    }
    if (cleaned.length > CLEAN_MAX_LEN) {
      throw makeError('PAYLOAD_TOO_LARGE', 'Cleaned deck code exceeds 2,048 Base64 characters.', 'deck_code_clean_too_long');
    }
    return cleaned;
  }

  // --- Canonical Bitstream Writer & Reader (MSB-first) ---

  function createBitWriter() {
    var bits = [];
    return {
      fixed: function (value, width) {
        for (var i = width - 1; i >= 0; i--) {
          bits.push((value >>> i) & 1);
        }
      },
      field: function (value) {
        var len = bitLen(value);
        this.fixed(len, FIELD_LEN_BITS);
        if (len > 0) {
          this.fixed(value, len);
        }
      },
      toBytes8Aligned: function () {
        var byteLen = Math.ceil(bits.length / 8);
        var out = new Uint8Array(byteLen);
        for (var i = 0; i < bits.length; i++) {
          if (bits[i]) {
            out[i >>> 3] |= (1 << (7 - (i & 7)));
          }
        }
        return out;
      },
      bitCount: function () {
        return bits.length;
      }
    };
  }

  function createBitReader(bytes) {
    var totalBits = bytes.length * 8;
    var pos = 0;

    function readBit() {
      if (pos >= totalBits) {
        throw makeError('DECK_CODEC_INVALID', 'Unexpected end of deck code bitstream.', 'truncated_bitstream');
      }
      var b = (bytes[pos >>> 3] >>> (7 - (pos & 7))) & 1;
      pos += 1;
      return b;
    }

    function readFixed(width) {
      if (pos + width > totalBits) {
        throw makeError('DECK_CODEC_INVALID', 'Unexpected end of deck code bitstream.', 'truncated_bitstream');
      }
      var val = 0;
      for (var i = 0; i < width; i++) {
        val = (val * 2) + readBit();
      }
      return val;
    }

    function readFieldMinimal() {
      var len = readFixed(FIELD_LEN_BITS);
      if (len === 0) return 0;
      if (len > MAX_FIELD_BITS) {
        throw makeError('DECK_CODEC_INVALID', 'Variable field bit width exceeds allowed maximum.', 'field_width_overflow');
      }
      var val = readFixed(len);
      // Canonical shortest representation: MSB must be 1 (bitLen(val) === len)
      if (bitLen(val) !== len) {
        throw makeError('DECK_CODEC_INVALID', 'Non-minimal leading-zero field encoding rejected.', 'non_minimal_field');
      }
      return val;
    }

    return {
      readFixed: readFixed,
      readFieldMinimal: readFieldMinimal,
      getPos: function () { return pos; },
      getTotalBits: function () { return totalBits; },
      assertRemainingAllZero: function () {
        while (pos < totalBits) {
          if (readBit() !== 0) {
            throw makeError('DECK_CODEC_INVALID', 'Non-zero trailing padding bit detected.', 'non_zero_padding');
          }
        }
      }
    };
  }

  // --- Layer 1: Pure Bitstream Encode / Decode (No Policy Map Required) ---

  function encodeRaw(rawDeck, options) {
    if (!rawDeck || typeof rawDeck !== 'object' || Array.isArray(rawDeck)) {
      throw makeError('DECK_CODEC_INVALID', 'Raw deck input must be an object.', 'invalid_deck_object');
    }
    var dc = rawDeck.divisionCode;
    if (!Number.isInteger(dc) || dc < 0 || dc > MAX_UNIT_CODE) {
      throw makeError('DECK_CODEC_INVALID', 'DivisionCode must be a valid non-negative integer.', 'invalid_division_code');
    }
    if (!Array.isArray(rawDeck.cards) || rawDeck.cards.length < MIN_CARDS || rawDeck.cards.length > MAX_CARDS) {
      throw makeError('DECK_CODEC_INVALID', 'Card count must be within 1..200.', 'invalid_card_count');
    }

    var maxVet = 0;
    var maxUnit = 0;
    var normalizedCards = [];

    for (var i = 0; i < rawDeck.cards.length; i++) {
      var c = rawDeck.cards[i];
      if (!c || typeof c !== 'object') {
        throw makeError('DECK_CODEC_INVALID', 'Card entry must be an object.', 'invalid_card_entry');
      }
      var vet = c.vet;
      var uc = c.unitCode;
      var tc = c.transportCode === undefined || c.transportCode === null ? 0 : c.transportCode;
      if (!Number.isInteger(vet) || vet < 0 || vet > MAX_VET) {
        throw makeError('DECK_CODEC_INVALID', 'Card vet out of 0..255 bounds.', 'invalid_vet');
      }
      if (!Number.isInteger(uc) || uc < 1 || uc > MAX_UNIT_CODE) {
        throw makeError('DECK_CODEC_INVALID', 'Card unitCode must be within 1..16777215.', 'invalid_unit_code');
      }
      if (!Number.isInteger(tc) || tc < 0 || tc > MAX_UNIT_CODE) {
        throw makeError('DECK_CODEC_INVALID', 'Card transportCode out of 0..16777215 bounds.', 'invalid_transport_code');
      }
      if (vet > maxVet) maxVet = vet;
      if (uc > maxUnit) maxUnit = uc;
      if (tc > maxUnit) maxUnit = tc;
      normalizedCards.push({ vet: vet, unitCode: uc, transportCode: tc });
    }

    var xpBits = Math.max(MIN_XP_BITS, bitLen(maxVet));
    var minNeededUnitBits = Math.max(MIN_UNIT_BITS, bitLen(maxUnit));
    var unitBits = minNeededUnitBits;
    if (options && typeof options === 'object') {
      if (options.minUnitBits !== undefined && options.minUnitBits !== null) {
        if (!Number.isInteger(options.minUnitBits) || options.minUnitBits < MIN_UNIT_BITS || options.minUnitBits > MAX_UNIT_BITS) {
          throw makeError('DECK_CODEC_INVALID', 'minUnitBits out of 12..24 bounds.', 'invalid_unit_bits');
        }
        if (options.minUnitBits > unitBits) {
          unitBits = options.minUnitBits;
        }
      }
      if (options.unitBits !== undefined && options.unitBits !== null) {
        if (!Number.isInteger(options.unitBits) || options.unitBits < MIN_UNIT_BITS || options.unitBits > MAX_UNIT_BITS) {
          throw makeError('DECK_CODEC_INVALID', 'unitBits out of 12..24 bounds.', 'invalid_unit_bits');
        }
        if (options.unitBits < minNeededUnitBits) {
          throw makeError('DECK_CODEC_INVALID', 'unitBits narrower than required BitLen(maxUnit).', 'unit_bits_too_narrow');
        }
        unitBits = options.unitBits;
      }
    }

    var w = createBitWriter();
    // 1. CodeVersion = Field(3) -> 00010 11
    w.field(CODE_VERSION);
    // 2. modded = false -> fixed 6 bits 000010 (len=1, val=0)
    w.fixed(1, FIELD_LEN_BITS);
    w.fixed(0, 1);
    // 3. DivisionCode
    w.field(dc);
    // 4. NumberCards
    w.field(normalizedCards.length);
    // 5. XpBits (5-bit unsigned)
    w.fixed(xpBits, FIELD_LEN_BITS);
    // 6. UnitBits (5-bit unsigned)
    w.fixed(unitBits, FIELD_LEN_BITS);
    // 7. Cards
    for (var j = 0; j < normalizedCards.length; j++) {
      var card = normalizedCards[j];
      w.fixed(card.vet, xpBits);
      w.fixed(card.unitCode, unitBits);
      w.fixed(card.transportCode, unitBits);
    }
    // 8. Trailer: fixed 6 bits 000010 (len=00001 + val=0)
    w.fixed(1, FIELD_LEN_BITS);
    w.fixed(0, 1);
    // 9. Zero pad 0..7 bits to 8-bit byte boundary (odd or even byte lengths allowed)
    var bytes = w.toBytes8Aligned();
    var code = encodeBase64(bytes);

    return {
      code: code,
      codeVersion: CODE_VERSION,
      modded: false,
      divisionCode: dc,
      numberCards: normalizedCards.length,
      xpBits: xpBits,
      unitBits: unitBits,
      cards: normalizedCards
    };
  }

  function decodeRaw(code) {
    var cleaned = sanitizeRawCodeInput(code);
    var bytes = decodeBase64Strict(cleaned);
    var r = createBitReader(bytes);

    // 1. CodeVersion (strict canonical Field(3))
    var ver = r.readFieldMinimal();
    if (ver !== CODE_VERSION) {
      throw makeError('DECK_CODEC_INVALID', 'Unsupported deck code version (only v3 accepted).', 'unsupported_version');
    }

    // 2. modded: MUST be exact 6 bits 000010 (len=1, val=0)
    var moddedLen = r.readFixed(FIELD_LEN_BITS);
    if (moddedLen !== 1) {
      throw makeError('DECK_CODEC_INVALID', 'Non-canonical modded field length rejected.', 'invalid_modded');
    }
    var moddedVal = r.readFixed(1);
    if (moddedVal !== 0) {
      throw makeError('DECK_CODEC_INVALID', 'Modded decks are forbidden in public mode.', 'modded_forbidden');
    }

    // 3. DivisionCode (shortest Field)
    var divisionCode = r.readFieldMinimal();

    // 4. NumberCards (shortest Field, 1..200)
    var numberCards = r.readFieldMinimal();
    if (numberCards < MIN_CARDS || numberCards > MAX_CARDS) {
      throw makeError('DECK_CODEC_INVALID', 'Card count must be within 1..200.', 'invalid_card_count');
    }

    // 5. XpBits (5-bit unsigned, 1..8)
    var xpBits = r.readFixed(FIELD_LEN_BITS);
    if (xpBits < MIN_XP_BITS || xpBits > MAX_XP_BITS) {
      throw makeError('DECK_CODEC_INVALID', 'XpBits out of 1..8 bounds.', 'invalid_xp_bits');
    }

    // 6. UnitBits (5-bit unsigned, 12..24)
    var unitBits = r.readFixed(FIELD_LEN_BITS);
    if (unitBits < MIN_UNIT_BITS || unitBits > MAX_UNIT_BITS) {
      throw makeError('DECK_CODEC_INVALID', 'UnitBits out of 12..24 bounds.', 'invalid_unit_bits');
    }

    // 7. Read n cards sequentially
    var cards = [];
    var maxVet = 0;
    var maxUnit = 0;
    for (var i = 0; i < numberCards; i++) {
      var vet = r.readFixed(xpBits);
      var unitCode = r.readFixed(unitBits);
      var transportCode = r.readFixed(unitBits);
      if (unitCode === 0) {
        throw makeError('DECK_CODEC_INVALID', 'UnitCode 0 is reserved and invalid.', 'zero_unit_code');
      }
      if (vet > maxVet) maxVet = vet;
      if (unitCode > maxUnit) maxUnit = unitCode;
      if (transportCode > maxUnit) maxUnit = transportCode;
      cards.push({ vet: vet, unitCode: unitCode, transportCode: transportCode });
    }

    // 8. Exact 6-bit trailer 000010 (len=00001 + val=0)
    var trailerLen = r.readFixed(FIELD_LEN_BITS);
    var trailerVal = r.readFixed(1);
    if (trailerLen !== 1 || trailerVal !== 0) {
      throw makeError('DECK_CODEC_INVALID', 'Deck code trailer must equal 6-bit 000010.', 'invalid_trailer');
    }

    // 9. Exact 8-bit byte boundary alignment (0..7 zero pad bits; odd/even lengths allowed; forbid extra whole bytes)
    var consumedBits = r.getPos();
    var expectedByteLen = Math.ceil(consumedBits / 8);
    if (bytes.length !== expectedByteLen) {
      throw makeError('DECK_CODEC_INVALID', 'Unexpected trailing bytes after 8-bit alignment boundary.', 'trailing_garbage_bytes');
    }
    r.assertRemainingAllZero();

    // 10. Canonical bit-width verification (v1.1.0):
    // XpBits strictly equals max(1, BitLen(maxVet)); UnitBits in [max(12, BitLen(maxUnit)), 24].
    var expectedXpBits = Math.max(MIN_XP_BITS, bitLen(maxVet));
    var minRequiredUnitBits = Math.max(MIN_UNIT_BITS, bitLen(maxUnit));
    if (xpBits !== expectedXpBits) {
      throw makeError('DECK_CODEC_INVALID', 'Non-minimal XpBits rejected.', 'non_minimal_xp_bits');
    }
    if (unitBits < minRequiredUnitBits || unitBits > MAX_UNIT_BITS) {
      throw makeError('DECK_CODEC_INVALID', 'UnitBits narrower than BitLen(maxUnit) or out of 12..24 bounds.', 'invalid_unit_bits');
    }

    // 11. Re-encode self-consistency check at decoded unitBits (deck-codec-golden-v1 §3.2)
    var reEncoded = encodeRaw({ divisionCode: divisionCode, cards: cards }, { unitBits: unitBits });
    if (reEncoded.code !== cleaned) {
      throw makeError('DECK_CODEC_INVALID', 'Re-encoded canonical string differs from cleaned input.', 'reencode_mismatch');
    }

    return {
      cleanedCode: cleaned,
      codeVersion: CODE_VERSION,
      modded: false,
      divisionCode: divisionCode,
      numberCards: numberCards,
      xpBits: xpBits,
      unitBits: unitBits,
      cards: cards
    };
  }

  // --- Layer 2: Fail-Closed Public Semantic Context & Validator ---

  function assertValidEnvelope(doc, label) {
    if (!doc || typeof doc !== 'object' || Array.isArray(doc)) {
      throw makeError('POLICY_FAIL_CLOSED', label + ' is missing or invalid.', 'missing_artifact');
    }
    if (typeof doc.schemaVersion !== 'string' || !SEMVER_V1_RE.test(doc.schemaVersion)) {
      throw makeError('POLICY_FAIL_CLOSED', label + ' schemaVersion invalid.', 'invalid_schema_version');
    }
    if (doc.audience !== 'public' || doc.policyVersion !== POLICY_VERSION_EXPECTED) {
      throw makeError('POLICY_FAIL_CLOSED', label + ' failed public policy envelope check.', 'policy_envelope_failed');
    }
    if (
      typeof doc.publicPolicyJsonSha256 !== 'string' || !SHA256_HEX_RE.test(doc.publicPolicyJsonSha256) ||
      typeof doc.publicPolicyZhSha256 !== 'string' || !SHA256_HEX_RE.test(doc.publicPolicyZhSha256) ||
      typeof doc.publicPolicyEnSha256 !== 'string' || !SHA256_HEX_RE.test(doc.publicPolicyEnSha256) ||
      typeof doc.datasetVersion !== 'string' || doc.datasetVersion.length === 0
    ) {
      throw makeError('POLICY_FAIL_CLOSED', label + ' policy fingerprint or datasetVersion invalid.', 'policy_fingerprint_invalid');
    }
  }

  function createContext(unitsDoc, codecMap, manifest) {
    assertValidEnvelope(unitsDoc, 'units.json');
    assertValidEnvelope(codecMap, 'codec-map.json');
    if (manifest) {
      assertValidEnvelope(manifest, 'manifest.json');
    }

    if (
      unitsDoc.datasetVersion !== codecMap.datasetVersion ||
      unitsDoc.publicPolicyJsonSha256 !== codecMap.publicPolicyJsonSha256 ||
      unitsDoc.publicPolicyZhSha256 !== codecMap.publicPolicyZhSha256 ||
      unitsDoc.publicPolicyEnSha256 !== codecMap.publicPolicyEnSha256
    ) {
      throw makeError('POLICY_FAIL_CLOSED', 'units.json and codec-map.json policy fingerprints disagree.', 'cross_artifact_policy_mismatch');
    }
    if (manifest && (
      manifest.datasetVersion !== unitsDoc.datasetVersion ||
      manifest.publicPolicyJsonSha256 !== unitsDoc.publicPolicyJsonSha256 ||
      manifest.publicPolicyZhSha256 !== unitsDoc.publicPolicyZhSha256 ||
      manifest.publicPolicyEnSha256 !== unitsDoc.publicPolicyEnSha256
    )) {
      throw makeError('POLICY_FAIL_CLOSED', 'manifest.json policy fingerprint disagrees with artifacts.', 'cross_artifact_policy_mismatch');
    }

    if (
      !codecMap.specialCodes ||
      codecMap.specialCodes.divisionCodeOffset !== 0 ||
      codecMap.specialCodes.unitCodeOffset !== 1 ||
      codecMap.specialCodes.noTransportCode !== 0
    ) {
      throw makeError('POLICY_FAIL_CLOSED', 'codec-map.json specialCodes must equal {0, 1, 0}.', 'invalid_special_codes');
    }

    if (!Array.isArray(unitsDoc.divisions) || !Array.isArray(unitsDoc.units) || !Array.isArray(codecMap.divisions) || !Array.isArray(codecMap.units)) {
      throw makeError('POLICY_FAIL_CLOSED', 'Required divisions/units arrays missing.', 'missing_arrays');
    }
    if (unitsDoc.divisions.length < 1 || unitsDoc.divisions.length > 79) {
      throw makeError('POLICY_FAIL_CLOSED', 'Division count outside 1..79 public bounds.', 'division_count_bounds');
    }

    var divisionById = new Map();
    var divisionRulesById = new Map();
    for (var d = 0; d < unitsDoc.divisions.length; d++) {
      var div = unitsDoc.divisions[d];
      if (!div || typeof div.divisionId !== 'string' || divisionById.has(div.divisionId)) {
        throw makeError('POLICY_FAIL_CLOSED', 'Duplicate or invalid division in units.json.', 'invalid_division_entry');
      }
      divisionById.set(div.divisionId, div);

      var slotRuleMap = new Map();
      var poolByUnitId = new Map();
      var slots = Array.isArray(div.slots) ? div.slots : [];
      for (var s = 0; s < slots.length; s++) {
        var slotObj = slots[s];
        if (!slotObj || typeof slotObj.slot !== 'string' || !Array.isArray(slotObj.costs)) continue;
        slotRuleMap.set(slotObj.slot, slotObj);
        var pool = Array.isArray(slotObj.pool) ? slotObj.pool : [];
        for (var p = 0; p < pool.length; p++) {
          var pe = pool[p];
          if (!pe || typeof pe.unitId !== 'string') continue;
          var trMap = new Map();
          var allowedTr = Array.isArray(pe.allowedTransports) ? pe.allowedTransports : [];
          for (var t = 0; t < allowedTr.length; t++) {
            if (allowedTr[t] && typeof allowedTr[t].transportId === 'string') {
              trMap.set(allowedTr[t].transportId, allowedTr[t]);
            }
          }
          var entry = {
            slot: slotObj.slot,
            slotRule: slotObj,
            pool: pe,
            allowedTransportMap: trMap
          };
          if (!poolByUnitId.has(pe.unitId)) {
            poolByUnitId.set(pe.unitId, [entry]);
          } else {
            poolByUnitId.get(pe.unitId).push(entry);
          }
        }
      }
      if (typeof div.maxAP !== 'number' || !Number.isInteger(div.maxAP) || div.maxAP <= 0) {
        throw makeError('POLICY_FAIL_CLOSED', 'Division maxAP is missing or not a positive integer.', 'invalid_division_max_ap');
      }
      divisionRulesById.set(div.divisionId, {
        division: div,
        maxAP: div.maxAP,
        slotRuleMap: slotRuleMap,
        poolByUnitId: poolByUnitId
      });
    }

    var unitById = new Map();
    for (var u = 0; u < unitsDoc.units.length; u++) {
      var unit = unitsDoc.units[u];
      if (!unit || typeof unit.unitId !== 'string' || unitById.has(unit.unitId)) {
        throw makeError('POLICY_FAIL_CLOSED', 'Duplicate or invalid unit in units.json.', 'invalid_unit_entry');
      }
      unitById.set(unit.unitId, unit);
    }

    var divCodeToId = new Map();
    var divIdToCode = new Map();
    for (var cd = 0; cd < codecMap.divisions.length; cd++) {
      var dMap = codecMap.divisions[cd];
      if (!dMap || !Number.isInteger(dMap.code) || dMap.code < 0 || typeof dMap.divisionId !== 'string') {
        throw makeError('POLICY_FAIL_CLOSED', 'Invalid division entry in codec-map.json.', 'invalid_codec_division');
      }
      if (divCodeToId.has(dMap.code) || divIdToCode.has(dMap.divisionId) || !divisionById.has(dMap.divisionId)) {
        throw makeError('POLICY_FAIL_CLOSED', 'Division mapping conflict or non-public division in codec-map.json.', 'codec_division_conflict');
      }
      divCodeToId.set(dMap.code, dMap.divisionId);
      divIdToCode.set(dMap.divisionId, dMap.code);
    }
    if (divIdToCode.size !== divisionById.size) {
      throw makeError('POLICY_FAIL_CLOSED', 'codec-map.json divisions do not match units.json.', 'codec_division_count_mismatch');
    }

    var unitCodeToId = new Map();
    var unitIdToCode = new Map();
    var maxGlobalUnitCode = 0;
    for (var cu = 0; cu < codecMap.units.length; cu++) {
      var uMap = codecMap.units[cu];
      if (!uMap || !Number.isInteger(uMap.code) || uMap.code < 1 || uMap.code > MAX_UNIT_CODE || typeof uMap.unitId !== 'string') {
        throw makeError('POLICY_FAIL_CLOSED', 'Invalid unit entry in codec-map.json.', 'invalid_codec_unit');
      }
      if (unitCodeToId.has(uMap.code) || unitIdToCode.has(uMap.unitId) || !unitById.has(uMap.unitId)) {
        throw makeError('POLICY_FAIL_CLOSED', 'Unit mapping conflict or non-public unit in codec-map.json.', 'codec_unit_conflict');
      }
      unitCodeToId.set(uMap.code, uMap.unitId);
      unitIdToCode.set(uMap.unitId, uMap.code);
      if (uMap.code > maxGlobalUnitCode) {
        maxGlobalUnitCode = uMap.code;
      }
    }
    if (unitIdToCode.size !== unitById.size) {
      throw makeError('POLICY_FAIL_CLOSED', 'codec-map.json units do not match units.json.', 'codec_unit_count_mismatch');
    }

    var defaultUnitBits = Math.max(MIN_UNIT_BITS, bitLen(maxGlobalUnitCode));

    return Object.freeze({
      datasetVersion: unitsDoc.datasetVersion,
      publicPolicyJsonSha256: unitsDoc.publicPolicyJsonSha256,
      publicPolicyZhSha256: unitsDoc.publicPolicyZhSha256,
      publicPolicyEnSha256: unitsDoc.publicPolicyEnSha256,
      maxGlobalUnitCode: maxGlobalUnitCode,
      defaultUnitBits: defaultUnitBits,
      divisionById: divisionById,
      divisionRulesById: divisionRulesById,
      unitById: unitById,
      divCodeToId: divCodeToId,
      divIdToCode: divIdToCode,
      unitCodeToId: unitCodeToId,
      unitIdToCode: unitIdToCode
    });
  }

  function validatePublicDeckSemantics(divisionId, cardSpecs, ctx) {
    if (!ctx || !(ctx.divisionRulesById instanceof Map)) {
      throw makeError('POLICY_FAIL_CLOSED', 'Public codec context is not initialized.', 'context_missing');
    }
    var rules = ctx.divisionRulesById.get(divisionId);
    if (!rules) {
      throw makeError('POLICY_FAIL_CLOSED', 'Division is not in the 79-division public policy.', 'unknown_division');
    }
    if (!Array.isArray(cardSpecs) || cardSpecs.length < MIN_CARDS || cardSpecs.length > MAX_CARDS) {
      throw makeError('DECK_CODEC_INVALID', 'Deck card count must be within 1..200.', 'invalid_card_count');
    }

    var slotCounts = new Map();
    var unitCounts = new Map();
    var usedAP = 0;

    for (var i = 0; i < cardSpecs.length; i++) {
      var spec = cardSpecs[i];
      var candidates = rules.poolByUnitId.get(spec.unitId);
      if (!candidates || candidates.length === 0) {
        throw makeError('POLICY_FAIL_CLOSED', 'Unit is not reachable in this division pool.', 'unit_not_in_division_pool');
      }

      // Select matching pool candidate (supports unique slot in W79 and graceful multi-slot lookup)
      var chosen = null;
      var lastReason = 'unit_not_in_division_pool';
      for (var k = 0; k < candidates.length; k++) {
        var cand = candidates[k];
        var pe = cand.pool;
        // 1. Veterancy check
        if (
          !Number.isInteger(spec.vet) ||
          spec.vet < 0 ||
          !Array.isArray(pe.quantityByVet) ||
          spec.vet >= pe.quantityByVet.length ||
          !(pe.quantityByVet[spec.vet] > 0) ||
          (Array.isArray(pe.xpMultipliers) && spec.vet < pe.xpMultipliers.length && !(pe.xpMultipliers[spec.vet] > 0))
        ) {
          lastReason = 'vet_unavailable';
          continue;
        }
        // 2. Transport rule check (NEVER silently default transport)
        var allowedTr = Array.isArray(pe.allowedTransports) ? pe.allowedTransports : [];
        if (spec.transportId === null) {
          if (!pe.withoutTransport && allowedTr.length > 0) {
            lastReason = 'transport_required';
            continue;
          }
        } else {
          if (!cand.allowedTransportMap.has(spec.transportId)) {
            lastReason = 'transport_not_allowed';
            continue;
          }
        }
        chosen = cand;
        break;
      }

      if (!chosen) {
        throw makeError('POLICY_FAIL_CLOSED', 'Card violates division veterancy or transport rules.', lastReason);
      }

      var poolKey = chosen.slot + '::' + spec.unitId;
      var nextUnitCount = (unitCounts.get(poolKey) || 0) + 1;
      if (chosen.pool.maxCards !== null && chosen.pool.maxCards !== undefined && nextUnitCount > chosen.pool.maxCards) {
        throw makeError('POLICY_FAIL_CLOSED', 'Card count exceeds division unit maxCards limit.', 'max_cards_exceeded');
      }
      unitCounts.set(poolKey, nextUnitCount);

      var prevSlotCount = slotCounts.get(chosen.slot) || 0;
      if (prevSlotCount >= chosen.slotRule.costs.length) {
        throw makeError('POLICY_FAIL_CLOSED', 'Slot card count exceeds division slot capacity.', 'slot_capacity_exceeded');
      }
      var cardApCost = chosen.slotRule.costs[prevSlotCount];
      if (!Number.isInteger(cardApCost) || cardApCost < 0) {
        throw makeError('POLICY_FAIL_CLOSED', 'Invalid slot AP cost in division rules.', 'invalid_slot_cost');
      }
      usedAP += cardApCost;
      if (usedAP > rules.maxAP) {
        throw makeError('POLICY_FAIL_CLOSED', 'Deck exceeds division maxAP limit.', 'ap_limit_exceeded');
      }
      slotCounts.set(chosen.slot, prevSlotCount + 1);
    }

    return {
      usedAP: usedAP,
      maxAP: rules.maxAP,
      slotCounts: slotCounts
    };
  }

  function decode(code, ctx) {
    // Layer 1: strict canonical bitstream decode
    var raw = decodeRaw(code);

    // Layer 2: Fail-Closed public semantic mapping & validation
    if (!ctx || !(ctx.divCodeToId instanceof Map) || !(ctx.unitCodeToId instanceof Map)) {
      throw makeError('POLICY_FAIL_CLOSED', 'Public codec-map context is required for decode.', 'context_missing');
    }

    var divisionId = ctx.divCodeToId.get(raw.divisionCode);
    if (!divisionId) {
      throw makeError('POLICY_FAIL_CLOSED', 'DivisionCode is not in public 79-division codec-map.', 'unknown_division_code');
    }

    var dtoCards = [];
    for (var i = 0; i < raw.cards.length; i++) {
      var rc = raw.cards[i];
      var unitId = ctx.unitCodeToId.get(rc.unitCode);
      if (!unitId) {
        throw makeError('POLICY_FAIL_CLOSED', 'UnitCode is not in public codec-map.', 'unknown_unit_code');
      }
      var transportId = null;
      if (rc.transportCode !== 0) {
        transportId = ctx.unitCodeToId.get(rc.transportCode) || null;
        if (!transportId) {
          // NEVER degrade unknown transport code to null/no-transport
          throw makeError('POLICY_FAIL_CLOSED', 'TransportCode is not in public codec-map.', 'unknown_transport_code');
        }
      }
      dtoCards.push({
        vet: rc.vet,
        unitId: unitId,
        unitCode: rc.unitCode,
        transportId: transportId,
        transportCode: rc.transportCode
      });
    }

    validatePublicDeckSemantics(divisionId, dtoCards, ctx);

    return {
      codeVersion: raw.codeVersion,
      modded: false,
      divisionId: divisionId,
      divisionCode: raw.divisionCode,
      numberCards: raw.numberCards,
      xpBits: raw.xpBits,
      unitBits: raw.unitBits,
      cards: dtoCards
    };
  }

  function encode(deckInput, ctx) {
    if (!ctx || !(ctx.divIdToCode instanceof Map) || !(ctx.unitIdToCode instanceof Map)) {
      throw makeError('POLICY_FAIL_CLOSED', 'Public codec-map context is required for encode.', 'context_missing');
    }
    if (!deckInput || typeof deckInput !== 'object' || Array.isArray(deckInput)) {
      throw makeError('DECK_CODEC_INVALID', 'Deck encode input must be an object.', 'invalid_deck_object');
    }
    if (deckInput.modded === true) {
      throw makeError('DECK_CODEC_INVALID', 'Public encoder never emits modded=true decks.', 'modded_forbidden');
    }
    if (deckInput.codeVersion !== undefined && deckInput.codeVersion !== CODE_VERSION) {
      throw makeError('DECK_CODEC_INVALID', 'Unsupported codeVersion (only 3 accepted).', 'unsupported_version');
    }

    var divisionId = deckInput.divisionId;
    if (typeof divisionId !== 'string' || !ctx.divIdToCode.has(divisionId)) {
      throw makeError('POLICY_FAIL_CLOSED', 'DivisionId is not in public 79-division codec-map.', 'unknown_division');
    }
    var divisionCode = ctx.divIdToCode.get(divisionId);

    if (!Array.isArray(deckInput.cards) || deckInput.cards.length < MIN_CARDS || deckInput.cards.length > MAX_CARDS) {
      throw makeError('DECK_CODEC_INVALID', 'Deck card count must be within 1..200.', 'invalid_card_count');
    }

    var rawCards = [];
    var dtoCards = [];
    for (var i = 0; i < deckInput.cards.length; i++) {
      var c = deckInput.cards[i];
      if (!c || typeof c !== 'object') {
        throw makeError('DECK_CODEC_INVALID', 'Card entry must be an object.', 'invalid_card_entry');
      }
      if (typeof c.unitId !== 'string' || !ctx.unitIdToCode.has(c.unitId)) {
        throw makeError('POLICY_FAIL_CLOSED', 'UnitId is not in public codec-map.', 'unknown_unit_id');
      }
      var unitCode = ctx.unitIdToCode.get(c.unitId);
      var transportId = c.transportId === undefined ? null : c.transportId;
      var transportCode = 0;
      if (transportId !== null) {
        if (typeof transportId !== 'string' || transportId.length === 0) {
          throw makeError('DECK_CODEC_INVALID', 'Invalid transportId (use null for no transport).', 'invalid_transport_id');
        }
        if (!ctx.unitIdToCode.has(transportId)) {
          throw makeError('POLICY_FAIL_CLOSED', 'TransportId is not in public codec-map.', 'unknown_transport_id');
        }
        transportCode = ctx.unitIdToCode.get(transportId);
      }
      if (!Number.isInteger(c.vet) || c.vet < 0 || c.vet > MAX_VET) {
        throw makeError('DECK_CODEC_INVALID', 'Card vet must be an integer within 0..255.', 'invalid_vet');
      }
      rawCards.push({ vet: c.vet, unitCode: unitCode, transportCode: transportCode });
      dtoCards.push({
        vet: c.vet,
        unitId: c.unitId,
        unitCode: unitCode,
        transportId: transportId,
        transportCode: transportCode
      });
    }

    validatePublicDeckSemantics(divisionId, dtoCards, ctx);
    var globalMax = Number.isInteger(ctx.maxGlobalUnitCode) && ctx.maxGlobalUnitCode > 0 ? ctx.maxGlobalUnitCode : 0;
    var minUnitBits = Math.max(MIN_UNIT_BITS, bitLen(globalMax));
    var encoded = encodeRaw({ divisionCode: divisionCode, cards: rawCards }, { minUnitBits: minUnitBits });

    return {
      code: encoded.code,
      deck: {
        codeVersion: CODE_VERSION,
        modded: false,
        divisionId: divisionId,
        divisionCode: divisionCode,
        numberCards: dtoCards.length,
        xpBits: encoded.xpBits,
        unitBits: encoded.unitBits,
        cards: dtoCards
      }
    };
  }

  return Object.freeze({
    SCHEMA_VERSION: SCHEMA_VERSION,
    CODE_VERSION: CODE_VERSION,
    RAW_MAX_LEN: RAW_MAX_LEN,
    CLEAN_MAX_LEN: CLEAN_MAX_LEN,
    bitLen: bitLen,
    encodeBase64: encodeBase64,
    decodeBase64Strict: decodeBase64Strict,
    sanitizeRawCodeInput: sanitizeRawCodeInput,
    encodeRaw: encodeRaw,
    decodeRaw: decodeRaw,
    createContext: createContext,
    validatePublicDeckSemantics: validatePublicDeckSemantics,
    encode: encode,
    decode: decode
  });
});
