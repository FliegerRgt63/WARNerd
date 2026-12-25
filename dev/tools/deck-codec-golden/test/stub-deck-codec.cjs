'use strict';
// W1-06A/W1-06B test-only independent JavaScript oracle (v1.1.0). This is NOT
// web/shared/deck-codec.js. It consumes injected public bundle objects and exists
// only to exercise the parity runner and its five one-sided mutation anti-proofs.

class CodecError extends Error {
  constructor(code, reason) {
    super(code + '/' + reason);
    this.name = 'CodecError';
    this.code = code;
    this.reason = reason;
  }
}

const INVALID = 'DECK_CODEC_INVALID';
const TOO_LARGE = 'PAYLOAD_TOO_LARGE';
const POLICY = 'POLICY_FAIL_CLOSED';

function fail(code, reason) { throw new CodecError(code, reason); }
function bitLen(v) { let n = 0; while (v > 0) { n++; v = Math.floor(v / 2); } return n; }

class BitWriter {
  constructor() { this.bits = []; }
  put(value, count) {
    for (let i = count - 1; i >= 0; i--) this.bits.push(Math.floor(value / Math.pow(2, i)) % 2);
  }
  field(value) {
    const n = bitLen(value);
    this.put(n, 5);
    if (n > 0) this.put(value, n);
  }
  toBytes() {
    // v1.1.0: 0..7 zero pad bits to the next 8-bit byte boundary (odd/even bytes legal).
    const bytes = new Uint8Array(Math.ceil(this.bits.length / 8));
    for (let i = 0; i < this.bits.length; i++) {
      if (this.bits[i]) bytes[Math.floor(i / 8)] |= 1 << (7 - (i % 8));
    }
    return Buffer.from(bytes);
  }
}

class BitReader {
  constructor(bytes) { this.bytes = bytes; this.pos = 0; }
  get total() { return this.bytes.length * 8; }
  fixed(count) {
    if (count < 0 || count > 31) fail(INVALID, 'BIT_WIDTH_INVALID');
    if (this.pos + count > this.total) fail(INVALID, 'TRUNCATED');
    let v = 0;
    for (let i = 0; i < count; i++) {
      const p = this.pos + i;
      v = v * 2 + ((this.bytes[Math.floor(p / 8)] >> (7 - (p % 8))) & 1);
    }
    this.pos += count;
    return v;
  }
  remainingZero() {
    for (let p = this.pos; p < this.total; p++) {
      if (((this.bytes[Math.floor(p / 8)] >> (7 - (p % 8))) & 1) !== 0) return false;
    }
    this.pos = this.total;
    return true;
  }
}

function b64Value(c) {
  if (c >= 'A' && c <= 'Z') return c.charCodeAt(0) - 65;
  if (c >= 'a' && c <= 'z') return c.charCodeAt(0) - 97 + 26;
  if (c >= '0' && c <= '9') return c.charCodeAt(0) - 48 + 52;
  if (c === '+') return 62;
  if (c === '/') return 63;
  return -1;
}

function cleanAndDecode(raw) {
  if (typeof raw !== 'string') fail(INVALID, 'INPUT_NOT_STRING');
  if (raw.length > 8192) fail(TOO_LARGE, 'RAW_INPUT_TOO_LARGE');
  const cleaned = raw.replace(/[ \t\n\r]/g, '');
  if (cleaned.length === 0) fail(INVALID, 'INPUT_EMPTY');
  if (cleaned.length > 2048) fail(TOO_LARGE, 'CLEANED_INPUT_TOO_LARGE');
  if (cleaned.length % 4 !== 0) fail(INVALID, 'BASE64_INVALID');
  let pad = 0;
  if (cleaned.endsWith('=')) pad++;
  if (cleaned.length > 1 && cleaned[cleaned.length - 2] === '=') pad++;
  const dataEnd = cleaned.length - pad;
  if (pad > 2 || dataEnd < 2) fail(INVALID, 'BASE64_INVALID');
  for (let i = 0; i < cleaned.length; i++) {
    const c = cleaned[i];
    if (i < dataEnd) { if (b64Value(c) < 0) fail(INVALID, 'BASE64_INVALID'); }
    else if (c !== '=') fail(INVALID, 'BASE64_INVALID');
  }
  const last = b64Value(cleaned[dataEnd - 1]);
  if (pad === 1 && (last & 3) !== 0) fail(INVALID, 'BASE64_INVALID');
  if (pad === 2 && (last & 15) !== 0) fail(INVALID, 'BASE64_INVALID');
  const bytes = Buffer.from(cleaned, 'base64');
  if (bytes.length === 0) fail(INVALID, 'BASE64_INVALID');
  return { cleaned, bytes };
}

function readField(reader) {
  const n = reader.fixed(5);
  if (n === 0) return 0;
  const v = reader.fixed(n);
  if (n !== bitLen(v)) fail(INVALID, 'FIELD_NONCANONICAL');
  return v;
}

function encodeBits(deck, forcedUnitBits) {
  if (!deck || !Array.isArray(deck.cards) || deck.cards.length < 1 || deck.cards.length > 200) fail(INVALID, 'CARD_COUNT_INVALID');
  if (!Number.isInteger(deck.divisionCode) || deck.divisionCode < 0) fail(INVALID, 'FIELD_NONCANONICAL');
  let maxVet = 0;
  let maxUnit = 0;
  for (const c of deck.cards) {
    if (!Number.isInteger(c.vet) || !Number.isInteger(c.unitCode) || !Number.isInteger(c.transportCode)) fail(INVALID, 'DTO_INVALID');
    if (c.vet < 0 || c.vet > 255) fail(INVALID, 'VALUE_OUT_OF_RANGE');
    if (c.unitCode <= 0 || c.unitCode > 16777215) fail(INVALID, 'VALUE_OUT_OF_RANGE');
    if (c.transportCode < 0 || c.transportCode > 16777215) fail(INVALID, 'VALUE_OUT_OF_RANGE');
    maxVet = Math.max(maxVet, c.vet);
    maxUnit = Math.max(maxUnit, c.unitCode, c.transportCode);
  }
  const xpBits = Math.max(1, bitLen(maxVet));
  const minUnitBits = Math.max(12, bitLen(maxUnit));
  let unitBits = minUnitBits;
  if (forcedUnitBits !== undefined && forcedUnitBits !== null) {
    if (!Number.isInteger(forcedUnitBits) || forcedUnitBits < 12 || forcedUnitBits > 24 || forcedUnitBits < minUnitBits) {
      fail(INVALID, 'BIT_WIDTH_INVALID');
    }
    unitBits = forcedUnitBits;
  }
  const w = new BitWriter();
  w.field(3);
  w.put(2, 6);
  w.field(deck.divisionCode);
  w.field(deck.cards.length);
  w.put(xpBits, 5);
  w.put(unitBits, 5);
  for (const c of deck.cards) {
    w.put(c.vet, xpBits);
    w.put(c.unitCode, unitBits);
    w.put(c.transportCode, unitBits);
  }
  w.put(1, 5);
  w.put(0, 1); // v1.1.0 exact 6-bit trailer 000010
  return w.toBytes().toString('base64');
}

function decodeBits(raw) {
  const { cleaned, bytes } = cleanAndDecode(raw);
  const r = new BitReader(bytes);
  const version = readField(r);
  if (version !== 3) fail(INVALID, 'VERSION_INVALID');
  if (r.fixed(6) !== 2) fail(INVALID, 'MODDED_NONCANONICAL');
  const divisionCode = readField(r);
  if (divisionCode > 2147483647) fail(INVALID, 'FIELD_NONCANONICAL');
  const numberCards = readField(r);
  if (numberCards < 1 || numberCards > 200) fail(INVALID, 'CARD_COUNT_INVALID');
  const xpBits = r.fixed(5);
  const unitBits = r.fixed(5);
  if (xpBits < 1 || xpBits > 8) fail(INVALID, 'BIT_WIDTH_INVALID');
  if (unitBits < 12 || unitBits > 24) fail(INVALID, 'BIT_WIDTH_INVALID');
  const cards = [];
  let maxVet = 0;
  let maxUnit = 0;
  for (let i = 0; i < numberCards; i++) {
    const vet = r.fixed(xpBits);
    const unitCode = r.fixed(unitBits);
    const transportCode = r.fixed(unitBits);
    if (unitCode === 0) fail(INVALID, 'UNIT_CODE_RESERVED');
    maxVet = Math.max(maxVet, vet);
    maxUnit = Math.max(maxUnit, unitCode, transportCode);
    cards.push({ vet, unitCode, transportCode });
  }
  if (r.fixed(6) !== 2) fail(INVALID, 'TRAILER_INVALID');
  const expectedBytes = Math.ceil(r.pos / 8);
  if (bytes.length !== expectedBytes) fail(INVALID, 'TRAILING_BYTES');
  if (!r.remainingZero()) fail(INVALID, 'PADDING_INVALID');
  if (maxVet > 255 || maxUnit > 16777215) fail(INVALID, 'BIT_WIDTH_INVALID');
  if (xpBits !== Math.max(1, bitLen(maxVet))) fail(INVALID, 'XP_BITS_NOT_MINIMAL');
  if (unitBits < Math.max(12, bitLen(maxUnit))) fail(INVALID, 'UNIT_BITS_TOO_NARROW');
  const deck = { divisionCode, numberCards, xpBits, unitBits, cards };
  if (encodeBits(deck, unitBits) !== cleaned) fail(INVALID, 'REENCODE_MISMATCH');
  return deck;
}

function isObject(v) { return v !== null && typeof v === 'object' && !Array.isArray(v); }
function objectKeysExact(v, keys) {
  if (!isObject(v)) return false;
  const own = Object.keys(v);
  if (own.length !== keys.length) return false;
  for (const k of keys) if (!Object.prototype.hasOwnProperty.call(v, k)) return false;
  return true;
}
const TOP_KEYS = ['codeVersion', 'modded', 'divisionId', 'divisionCode', 'numberCards', 'xpBits', 'unitBits', 'cards'];
const CARD_KEYS = ['vet', 'unitId', 'unitCode', 'transportId', 'transportCode'];

class StubDeckCodec {
  constructor(bundle) {
    if (!bundle || !bundle.codecMap || !bundle.units) throw new CodecError(POLICY, 'POLICY_BUNDLE_INVALID');
    const c = bundle.codecMap;
    const u = bundle.units;
    if (!c.specialCodes || c.specialCodes.divisionCodeOffset !== 0 || c.specialCodes.unitCodeOffset !== 1 || c.specialCodes.noTransportCode !== 0) fail(POLICY, 'POLICY_BINDING_MISMATCH');
    this.unitByCode = new Map(c.units.map(x => [x.code, x.unitId]));
    this.unitCodeById = new Map(c.units.map(x => [x.unitId, x.code]));
    this.divByCode = new Map(c.divisions.map(x => [x.code, x.divisionId]));
    this.divCodeById = new Map(c.divisions.map(x => [x.divisionId, x.code]));
    this.divisions = new Map(u.divisions.map(x => [x.divisionId, x]));
    this.units = new Map(u.units.map(x => [x.unitId, x]));
    this.maxGlobalUnitCode = 0;
    for (const entry of c.units) if (entry.code > this.maxGlobalUnitCode) this.maxGlobalUnitCode = entry.code;
    this.defaultUnitBits = Math.max(12, bitLen(this.maxGlobalUnitCode));
    for (const d of this.divisions.values()) {
      if (typeof d.maxAP !== 'number' || !Number.isInteger(d.maxAP) || d.maxAP <= 0) {
        fail(POLICY, 'POLICY_DATA_INVALID');
      }
    }
    this.mutation = process.env.W106A_STUB_MUTATION || '';
    this.decodeCounts = new Map();
    this.totalDecodes = 0;
  }

  validate(dto) {
    if (!objectKeysExact(dto, TOP_KEYS)) fail(INVALID, 'DTO_INVALID');
    if (dto.codeVersion !== 3 || dto.modded !== false) fail(INVALID, 'DTO_INVALID');
    if (!Number.isInteger(dto.divisionCode) || !Number.isInteger(dto.numberCards) || !Number.isInteger(dto.xpBits) || !Number.isInteger(dto.unitBits)) fail(INVALID, 'DTO_INVALID');
    if (typeof dto.divisionId !== 'string' || !Array.isArray(dto.cards)) fail(INVALID, 'DTO_INVALID');
    if (dto.cards.length !== dto.numberCards || dto.numberCards < 1 || dto.numberCards > 200) fail(INVALID, 'CARD_COUNT_INVALID');
    if (dto.xpBits < 1 || dto.xpBits > 8 || dto.unitBits < 12 || dto.unitBits > 24) fail(INVALID, 'BIT_WIDTH_INVALID');
    const mappedDc = this.divCodeById.get(dto.divisionId);
    if (mappedDc === undefined) fail(POLICY, 'DIVISION_UNKNOWN');
    if (mappedDc !== dto.divisionCode) fail(POLICY, 'CODE_MAPPING_MISMATCH');
    let maxVet = 0;
    let maxUnit = 0;
    for (let i = 0; i < dto.cards.length; i++) {
      const card = dto.cards[i];
      if (!objectKeysExact(card, CARD_KEYS)) fail(INVALID, 'DTO_INVALID');
      if (!Number.isInteger(card.vet) || !Number.isInteger(card.unitCode) || !Number.isInteger(card.transportCode)) fail(INVALID, 'DTO_INVALID');
      if (typeof card.unitId !== 'string') fail(INVALID, 'DTO_INVALID');
      if (card.transportId !== null && typeof card.transportId !== 'string') fail(INVALID, 'DTO_INVALID');
      if (card.unitCode === 0) fail(INVALID, 'UNIT_CODE_RESERVED');
      if (card.vet < 0 || card.vet > 255 || card.unitCode < 0 || card.unitCode > 16777215 || card.transportCode < 0 || card.transportCode > 16777215) fail(INVALID, 'VALUE_OUT_OF_RANGE');
      const mappedUnit = this.unitCodeById.get(card.unitId);
      if (mappedUnit === undefined) fail(POLICY, 'UNIT_UNKNOWN');
      if (mappedUnit !== card.unitCode) fail(POLICY, 'CODE_MAPPING_MISMATCH');
      if (card.transportCode === 0) {
        if (card.transportId !== null) fail(POLICY, 'CODE_MAPPING_MISMATCH');
      } else {
        if (card.transportId === null) fail(POLICY, 'TRANSPORT_UNKNOWN');
        const mappedTransport = this.unitCodeById.get(card.transportId);
        if (mappedTransport === undefined) fail(POLICY, 'TRANSPORT_UNKNOWN');
        if (mappedTransport !== card.transportCode) fail(POLICY, 'CODE_MAPPING_MISMATCH');
      }
      maxVet = Math.max(maxVet, card.vet);
      maxUnit = Math.max(maxUnit, card.unitCode, card.transportCode);
    }
    // v1.1.0: public encode always emits global max(12, bitLen(maxGlobalUnitCode), bitLen(maxUnit));
    // dto.unitBits/xpBits are accepted as historical values and canonicalized on encode.
    const division = this.divisions.get(dto.divisionId);
    const pool = new Map();
    for (const slot of division.slots) for (const rule of slot.pool) pool.set(rule.unitId, { rule, slot });
    const unitCounts = new Map();
    const slotUsed = new Map();
    let ap = 0;
    for (const card of dto.cards) {
      const entry = pool.get(card.unitId);
      if (!entry) fail(POLICY, 'UNIT_NOT_IN_POOL');
      const { rule, slot } = entry;
      if (card.vet < 0 || card.vet >= rule.quantityByVet.length || rule.quantityByVet[card.vet] <= 0) fail(POLICY, 'VET_UNAVAILABLE');
      if (card.transportCode === 0) {
        if (!rule.withoutTransport && rule.allowedTransports.length > 0) fail(POLICY, 'TRANSPORT_REQUIRED');
      } else {
        if (card.transportId === null) fail(POLICY, 'TRANSPORT_UNKNOWN');
        if (!rule.allowedTransports.some(t => t.transportId === card.transportId)) fail(POLICY, 'TRANSPORT_NOT_ALLOWED');
      }
      const uc = unitCounts.get(card.unitId) || 0;
      if (rule.maxCards !== null && uc >= rule.maxCards) fail(POLICY, 'MAX_CARDS_EXCEEDED');
      const used = slotUsed.get(slot.slot) || 0;
      if (used >= slot.costs.length) fail(POLICY, 'SLOT_CAPACITY_EXCEEDED');
      ap += slot.costs[used];
      if (ap > division.maxAP) fail(POLICY, 'AP_LIMIT_EXCEEDED');
      unitCounts.set(card.unitId, uc + 1);
      slotUsed.set(slot.slot, used + 1);
    }
  }

  _encodeCore(dto) {
    this.validate(dto);
    return encodeBits(dto, this.defaultUnitBits);
  }

  encode(dto) {
    let result = this._encodeCore(dto);
    if (this.mutation === 'roundtrip-space' && this.totalDecodes > 0) result += ' ';
    if (this.mutation === 'encode-char') {
      let idx = result.length - 1;
      while (idx >= 0 && result[idx] === '=') idx--;
      if (idx >= 0) result = result.slice(0, idx) + (result[idx] === 'A' ? 'B' : 'A') + result.slice(idx + 1);
    }
    return result;
  }

  _decodeCore(code) {
    const raw = decodeBits(code);
    const divisionId = this.divByCode.get(raw.divisionCode);
    if (divisionId === undefined) fail(POLICY, 'DIVISION_UNKNOWN');
    const cards = [];
    for (const c of raw.cards) {
      const unitId = this.unitByCode.get(c.unitCode);
      if (unitId === undefined) fail(POLICY, 'UNIT_UNKNOWN');
      let transportId = null;
      if (c.transportCode !== 0) {
        transportId = this.unitByCode.get(c.transportCode);
        if (transportId === undefined) fail(POLICY, 'TRANSPORT_UNKNOWN');
      }
      cards.push({ vet: c.vet, unitId, unitCode: c.unitCode, transportId, transportCode: c.transportCode });
    }
    const dto = {
      codeVersion: 3, modded: false, divisionId, divisionCode: raw.divisionCode,
      numberCards: raw.numberCards, xpBits: raw.xpBits, unitBits: raw.unitBits, cards
    };
    this.validate(dto);
    return dto;
  }

  decode(code) {
    try {
      const dto = this._decodeCore(code);
      this.totalDecodes++;
      if (typeof code === 'string') this.decodeCounts.set(code, (this.decodeCounts.get(code) || 0) + 1);
      if (this.mutation === 'decode-dto' && dto.cards.length > 0) {
        dto.cards[0].transportId = dto.cards[0].transportId === null ? 'NONE' : 'Unit_Mutation';
      }
      if (this.mutation === 'cross-decode' && typeof code === 'string' && this.decodeCounts.get(code) > 1 && dto.cards.length > 0) {
        dto.cards[0].vet = dto.cards[0].vet === 0 ? 1 : 0;
      }
      return dto;
    } catch (error) {
      if (this.mutation === 'negative-map' && error && error.code === TOO_LARGE) throw new CodecError(INVALID, error.reason);
      throw error;
    }
  }
}

function createDeckCodec(bundle) { return new StubDeckCodec(bundle); }
module.exports = { createDeckCodec, DeckCodec: StubDeckCodec, CodecError };
