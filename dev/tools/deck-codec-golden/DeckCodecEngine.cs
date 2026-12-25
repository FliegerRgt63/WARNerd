using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

// W1-06A/W1-06B strict public codec (deck-codec-golden-v1 v1.1.0). This file depends
// only on the frozen strict JSON parser in dev/tools/public-export/PublicExportJson.cs
// (compiled unmodified).
internal sealed class CodecFailure : Exception
{
    public readonly string Code;
    public readonly string Reason;

    public CodecFailure(string code, string reason, string message) : base(message)
    {
        Code = code;
        Reason = reason;
    }

    public static CodecFailure Invalid(string reason)
    {
        return new CodecFailure("DECK_CODEC_INVALID", reason, "卡组码校验失败");
    }

    public static CodecFailure TooLarge(string reason)
    {
        return new CodecFailure("PAYLOAD_TOO_LARGE", reason, "卡组码超过输入上限");
    }

    public static CodecFailure Policy(string reason)
    {
        return new CodecFailure("POLICY_FAIL_CLOSED", reason, "公开策略校验失败");
    }
}

internal static class DeckCodecConstants
{
    public const string Invalid = "DECK_CODEC_INVALID";
    public const string TooLarge = "PAYLOAD_TOO_LARGE";
    public const string Policy = "POLICY_FAIL_CLOSED";
    public const int MaxRawChars = 8192;
    public const int MaxCleanedChars = 2048;
    public const int MaxCards = 200;
    public const int MaxUnitCode = 16777215;
    public const int CodeVersion = 3;
}

internal sealed class BitDeck
{
    public int DivisionCode;
    public int NumberCards;
    public int XpBits;
    public int UnitBits;
    public readonly List<BitCard> Cards = new List<BitCard>();
}

internal sealed class BitCard
{
    public int Vet;
    public int UnitCode;
    public int TransportCode;
}

internal sealed class DeckCardDto
{
    public int Vet;
    public string UnitId;
    public int UnitCode;
    public string TransportId;
    public int TransportCode;
}

internal sealed class DeckDto
{
    public int CodeVersion = DeckCodecConstants.CodeVersion;
    public bool Modded;
    public string DivisionId;
    public int DivisionCode;
    public int NumberCards;
    public int XpBits;
    public int UnitBits;
    public readonly List<DeckCardDto> Cards = new List<DeckCardDto>();

    public string ToJson()
    {
        List<string> cards = new List<string>();
        for (int i = 0; i < Cards.Count; i++)
        {
            DeckCardDto c = Cards[i];
            cards.Add(JsonOut.Obj(
                "vet", JsonOut.Num(c.Vet),
                "unitId", JsonOut.Str(c.UnitId),
                "unitCode", JsonOut.Num(c.UnitCode),
                "transportId", c.TransportId == null ? "null" : JsonOut.Str(c.TransportId),
                "transportCode", JsonOut.Num(c.TransportCode)));
        }
        return JsonOut.Obj(
            "codeVersion", JsonOut.Num(CodeVersion),
            "modded", Modded ? "true" : "false",
            "divisionId", JsonOut.Str(DivisionId),
            "divisionCode", JsonOut.Num(DivisionCode),
            "numberCards", JsonOut.Num(NumberCards),
            "xpBits", JsonOut.Num(XpBits),
            "unitBits", JsonOut.Num(UnitBits),
            "cards", "[" + String.Join(",", cards.ToArray()) + "]");
    }
}

internal static class JsonOut
{
    public static string Num(int value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }

    public static string Num(long value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }

    public static string Str(string value)
    {
        if (value == null) return "null";
        StringBuilder sb = new StringBuilder(value.Length + 2);
        sb.Append('"');
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '"') sb.Append("\\\"");
            else if (c == '\\') sb.Append("\\\\");
            else if (c == '\b') sb.Append("\\b");
            else if (c == '\f') sb.Append("\\f");
            else if (c == '\n') sb.Append("\\n");
            else if (c == '\r') sb.Append("\\r");
            else if (c == '\t') sb.Append("\\t");
            else if (c < 0x20 || c == '\u2028' || c == '\u2029')
                sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
            else sb.Append(c);
        }
        sb.Append('"');
        return sb.ToString();
    }

    public static string Obj(params string[] pairs)
    {
        if ((pairs.Length & 1) != 0) throw new ArgumentException("pairs");
        StringBuilder sb = new StringBuilder();
        sb.Append('{');
        for (int i = 0; i < pairs.Length; i += 2)
        {
            if (i > 0) sb.Append(',');
            sb.Append(Str(pairs[i])).Append(':').Append(pairs[i + 1]);
        }
        sb.Append('}');
        return sb.ToString();
    }

    public static string Array(List<string> rawItems)
    {
        return "[" + String.Join(",", rawItems.ToArray()) + "]";
    }

    public static string RawObject(List<string> rawKeyValueEntries)
    {
        return "{" + String.Join(",", rawKeyValueEntries.ToArray()) + "}";
    }

    public static string Ok(string rawData)
    {
        return "{\"ok\":true,\"data\":" + rawData + "}";
    }

    public static string Error(CodecFailure failure)
    {
        return "{\"ok\":false,\"error\":{\"code\":" + Str(failure.Code) +
            ",\"reason\":" + Str(failure.Reason) +
            ",\"message\":" + Str(failure.Message) + "}}";
    }
}

internal static class JsonExact
{
    public static Dictionary<string, object> Object(object value, string reason)
    {
        Dictionary<string, object> d = value as Dictionary<string, object>;
        if (d == null) throw CodecFailure.Invalid(reason);
        return d;
    }

    public static List<object> Array(object value, string reason)
    {
        List<object> a = value as List<object>;
        if (a == null) throw CodecFailure.Invalid(reason);
        return a;
    }

    public static string String(object value, string reason)
    {
        string s = value as string;
        if (s == null) throw CodecFailure.Invalid(reason);
        return s;
    }

    public static int Int(object value, string reason)
    {
        double d;
        if (value is int) return (int)value;
        if (value is long)
        {
            long l = (long)value;
            if (l < Int32.MinValue || l > Int32.MaxValue) throw CodecFailure.Invalid(reason);
            return (int)l;
        }
        if (value is double)
        {
            d = (double)value;
            if (Double.IsNaN(d) || Double.IsInfinity(d) || d != Math.Truncate(d) ||
                d < Int32.MinValue || d > Int32.MaxValue) throw CodecFailure.Invalid(reason);
            return (int)d;
        }
        throw CodecFailure.Invalid(reason);
    }

    public static bool Bool(object value, string reason)
    {
        if (!(value is bool)) throw CodecFailure.Invalid(reason);
        return (bool)value;
    }

    public static Dictionary<string, object> RequireObject(Dictionary<string, object> parent, string key, string reason)
    {
        if (!parent.ContainsKey(key)) throw CodecFailure.Invalid(reason);
        return Object(parent[key], reason);
    }

    public static List<object> RequireArray(Dictionary<string, object> parent, string key, string reason)
    {
        if (!parent.ContainsKey(key)) throw CodecFailure.Invalid(reason);
        return Array(parent[key], reason);
    }

    public static string RequireString(Dictionary<string, object> parent, string key, string reason)
    {
        if (!parent.ContainsKey(key)) throw CodecFailure.Invalid(reason);
        return String(parent[key], reason);
    }

    public static int RequireInt(Dictionary<string, object> parent, string key, string reason)
    {
        if (!parent.ContainsKey(key)) throw CodecFailure.Invalid(reason);
        return Int(parent[key], reason);
    }

    public static bool RequireBool(Dictionary<string, object> parent, string key, string reason)
    {
        if (!parent.ContainsKey(key)) throw CodecFailure.Invalid(reason);
        return Bool(parent[key], reason);
    }

    public static bool HasOnlyKeys(Dictionary<string, object> value, string[] allowed)
    {
        for (int i = 0; i < allowed.Length; i++) if (!value.ContainsKey(allowed[i])) return false;
        if (value.Count != allowed.Length) return false;
        for (int i = 0; i < allowed.Length; i++) if (!value.ContainsKey(allowed[i])) return false;
        return true;
    }

    public static string[] Keys(string[] values)
    {
        return values;
    }
}

internal sealed class BitWriter
{
    private readonly List<byte> bits = new List<byte>();

    public void Fixed(uint value, int count)
    {
        if (count < 0 || count > 31) throw new ArgumentOutOfRangeException("count");
        for (int i = count - 1; i >= 0; i--) bits.Add((byte)((value >> i) & 1U));
    }

    public void Field(uint value)
    {
        int n = StrictBitCodec.BitLen(value);
        Fixed((uint)n, 5);
        if (n > 0) Fixed(value, n);
    }

    public byte[] ToBytes()
    {
        // v1.1.0: 0..7 zero pad bits to the next 8-bit byte boundary (odd or even length).
        int byteCount = (bits.Count + 7) / 8;
        byte[] result = new byte[byteCount];
        for (int i = 0; i < bits.Count; i++)
        {
            if (bits[i] != 0) result[i / 8] |= (byte)(1 << (7 - (i % 8)));
        }
        return result;
    }
}

internal sealed class BitReader
{
    private readonly byte[] data;
    public int Position;

    public BitReader(byte[] bytes)
    {
        data = bytes;
    }

    public int TotalBits
    {
        get { return data.Length * 8; }
    }

    public uint Fixed(int count)
    {
        if (count < 0 || count > 31) throw CodecFailure.Invalid("BIT_WIDTH_INVALID");
        if (Position + count > TotalBits) throw CodecFailure.Invalid("TRUNCATED");
        uint value = 0;
        for (int i = 0; i < count; i++)
        {
            int p = Position + i;
            uint bit = (uint)((data[p / 8] >> (7 - (p % 8))) & 1);
            value = (value << 1) | bit;
        }
        Position += count;
        return value;
    }

    public bool RemainingBitsAreZero()
    {
        for (int p = Position; p < TotalBits; p++)
        {
            if (((data[p / 8] >> (7 - (p % 8))) & 1) != 0) return false;
        }
        Position = TotalBits;
        return true;
    }
}

internal static class StrictBitCodec
{
    public static int BitLen(uint value)
    {
        int n = 0;
        while (value != 0)
        {
            n++;
            value >>= 1;
        }
        return n;
    }

    public static string CleanAndValidateBase64(string raw, out byte[] bytes)
    {
        bytes = null;
        if (raw == null) throw CodecFailure.Invalid("INPUT_NOT_STRING");
        if (raw.Length > DeckCodecConstants.MaxRawChars)
            throw CodecFailure.TooLarge("RAW_INPUT_TOO_LARGE");
        StringBuilder sb = new StringBuilder(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (c == ' ' || c == '\t' || c == '\n' || c == '\r') continue;
            sb.Append(c);
        }
        if (sb.Length == 0) throw CodecFailure.Invalid("INPUT_EMPTY");
        if (sb.Length > DeckCodecConstants.MaxCleanedChars)
            throw CodecFailure.TooLarge("CLEANED_INPUT_TOO_LARGE");
        string cleaned = sb.ToString();
        if ((cleaned.Length & 3) != 0) throw CodecFailure.Invalid("BASE64_INVALID");
        int pad = 0;
        if (cleaned.Length > 0 && cleaned[cleaned.Length - 1] == '=') pad++;
        if (cleaned.Length > 1 && cleaned[cleaned.Length - 2] == '=') pad++;
        if (pad > 2 || cleaned.Length - pad < 2) throw CodecFailure.Invalid("BASE64_INVALID");
        int dataEnd = cleaned.Length - pad;
        for (int i = 0; i < cleaned.Length; i++)
        {
            char c = cleaned[i];
            if (i < dataEnd)
            {
                if (!Base64Value(c).HasValue) throw CodecFailure.Invalid("BASE64_INVALID");
            }
            else if (c != '=') throw CodecFailure.Invalid("BASE64_INVALID");
        }
        int lastValue = Base64Value(cleaned[dataEnd - 1]).Value;
        if (pad == 1 && (lastValue & 0x03) != 0) throw CodecFailure.Invalid("BASE64_INVALID");
        if (pad == 2 && (lastValue & 0x0F) != 0) throw CodecFailure.Invalid("BASE64_INVALID");
        try
        {
            bytes = Convert.FromBase64String(cleaned);
        }
        catch (FormatException)
        {
            throw CodecFailure.Invalid("BASE64_INVALID");
        }
        if (bytes == null || bytes.Length == 0) throw CodecFailure.Invalid("BASE64_INVALID");
        return cleaned;
    }

    private static int? Base64Value(char c)
    {
        if (c >= 'A' && c <= 'Z') return c - 'A';
        if (c >= 'a' && c <= 'z') return c - 'a' + 26;
        if (c >= '0' && c <= '9') return c - '0' + 52;
        if (c == '+') return 62;
        if (c == '/') return 63;
        return null;
    }

    private static uint ReadField(BitReader reader)
    {
        int n = (int)reader.Fixed(5);
        if (n == 0) return 0;
        uint value = reader.Fixed(n);
        if (n != BitLen(value)) throw CodecFailure.Invalid("FIELD_NONCANONICAL");
        return value;
    }

    public static BitDeck DecodeBitstream(string raw)
    {
        byte[] bytes;
        string cleaned = CleanAndValidateBase64(raw, out bytes);
        BitReader reader = new BitReader(bytes);
        uint version = ReadField(reader);
        if (version != (uint)DeckCodecConstants.CodeVersion)
            throw CodecFailure.Invalid("VERSION_INVALID");
        uint modded = reader.Fixed(6);
        if (modded != 2U) throw CodecFailure.Invalid("MODDED_NONCANONICAL");
        uint dc = ReadField(reader);
        if (dc > (uint)Int32.MaxValue) throw CodecFailure.Invalid("FIELD_NONCANONICAL");
        uint nc = ReadField(reader);
        if (nc < 1U || nc > (uint)DeckCodecConstants.MaxCards)
            throw CodecFailure.Invalid("CARD_COUNT_INVALID");
        int xpBits = (int)reader.Fixed(5);
        int unitBits = (int)reader.Fixed(5);
        if (xpBits < 1 || xpBits > 8) throw CodecFailure.Invalid("BIT_WIDTH_INVALID");
        if (unitBits < 12 || unitBits > 24) throw CodecFailure.Invalid("BIT_WIDTH_INVALID");
        BitDeck deck = new BitDeck();
        deck.DivisionCode = (int)dc;
        deck.NumberCards = (int)nc;
        deck.XpBits = xpBits;
        deck.UnitBits = unitBits;
        int maxVet = 0;
        uint maxUnit = 0;
        for (uint i = 0; i < nc; i++)
        {
            BitCard card = new BitCard();
            card.Vet = (int)reader.Fixed(xpBits);
            card.UnitCode = (int)reader.Fixed(unitBits);
            card.TransportCode = (int)reader.Fixed(unitBits);
            if (card.UnitCode == 0) throw CodecFailure.Invalid("UNIT_CODE_RESERVED");
            if (card.Vet > maxVet) maxVet = card.Vet;
            if ((uint)card.UnitCode > maxUnit) maxUnit = (uint)card.UnitCode;
            if ((uint)card.TransportCode > maxUnit) maxUnit = (uint)card.TransportCode;
            deck.Cards.Add(card);
        }
        // v1.1.0: exact 6-bit trailer 000010 (len=1 + val=0), then 0..7 zero pad bits
        // to the next 8-bit byte boundary. Extra whole zero/non-zero bytes are rejected.
        uint trailer = reader.Fixed(6);
        if (trailer != 2U) throw CodecFailure.Invalid("TRAILER_INVALID");
        int expectedBytes = (reader.Position + 7) / 8;
        if (bytes.Length != expectedBytes) throw CodecFailure.Invalid("TRAILING_BYTES");
        if (!reader.RemainingBitsAreZero()) throw CodecFailure.Invalid("PADDING_INVALID");
        int expectedXp = Math.Max(1, BitLen((uint)maxVet));
        int minUnit = Math.Max(12, BitLen(maxUnit));
        if (maxVet > 255) throw CodecFailure.Invalid("BIT_WIDTH_INVALID");
        if (maxUnit > (uint)DeckCodecConstants.MaxUnitCode) throw CodecFailure.Invalid("BIT_WIDTH_INVALID");
        if (xpBits != expectedXp) throw CodecFailure.Invalid("XP_BITS_NOT_MINIMAL");
        if (unitBits < minUnit) throw CodecFailure.Invalid("UNIT_BITS_TOO_NARROW");
        // Re-encode at the decoded unitBits so legal wide widths (e.g. historical 12-bit
        // or future 14..24-bit frames) remain byte-for-byte canonical.
        string reencoded = EncodeBitstream(deck, unitBits);
        if (!String.Equals(reencoded, cleaned, StringComparison.Ordinal))
            throw CodecFailure.Invalid("REENCODE_MISMATCH");
        return deck;
    }

    public static string EncodeBitstream(BitDeck deck)
    {
        return EncodeBitstream(deck, -1);
    }

    // Pure bitstream encoding uses max(12, BitLen(maxUnit)) when unitBitsOverride < 0.
    // Public semantic encoding and decode self-checks pass an explicit legal UnitBits.
    public static string EncodeBitstream(BitDeck deck, int unitBitsOverride)
    {
        if (deck == null || deck.Cards.Count < 1 || deck.Cards.Count > DeckCodecConstants.MaxCards)
            throw CodecFailure.Invalid("CARD_COUNT_INVALID");
        if (deck.DivisionCode < 0) throw CodecFailure.Invalid("FIELD_NONCANONICAL");
        int maxVet = 0;
        uint maxUnit = 0;
        for (int i = 0; i < deck.Cards.Count; i++)
        {
            BitCard card = deck.Cards[i];
            if (card.Vet < 0 || card.Vet > 255) throw CodecFailure.Invalid("VALUE_OUT_OF_RANGE");
            if (card.UnitCode <= 0 || card.UnitCode > DeckCodecConstants.MaxUnitCode)
                throw CodecFailure.Invalid("VALUE_OUT_OF_RANGE");
            if (card.TransportCode < 0 || card.TransportCode > DeckCodecConstants.MaxUnitCode)
                throw CodecFailure.Invalid("VALUE_OUT_OF_RANGE");
            if (card.Vet > maxVet) maxVet = card.Vet;
            if ((uint)card.UnitCode > maxUnit) maxUnit = (uint)card.UnitCode;
            if ((uint)card.TransportCode > maxUnit) maxUnit = (uint)card.TransportCode;
        }
        int xpBits = Math.Max(1, BitLen((uint)maxVet));
        int minUnitBits = Math.Max(12, BitLen(maxUnit));
        int unitBits = unitBitsOverride < 0 ? minUnitBits : unitBitsOverride;
        if (unitBits < minUnitBits || unitBits > 24)
            throw CodecFailure.Invalid("BIT_WIDTH_INVALID");
        BitWriter w = new BitWriter();
        w.Field((uint)DeckCodecConstants.CodeVersion);
        w.Fixed(2U, 6); // exact canonical modded=false: len=1, value=0
        w.Field((uint)deck.DivisionCode);
        w.Field((uint)deck.Cards.Count);
        w.Fixed((uint)xpBits, 5);
        w.Fixed((uint)unitBits, 5);
        for (int i = 0; i < deck.Cards.Count; i++)
        {
            BitCard card = deck.Cards[i];
            w.Fixed((uint)card.Vet, xpBits);
            w.Fixed((uint)card.UnitCode, unitBits);
            w.Fixed((uint)card.TransportCode, unitBits);
        }
        w.Fixed(1U, 5); // v1.1.0 exact 6-bit trailer: len=00001 + val=0 -> 000010
        w.Fixed(0U, 1);
        return Convert.ToBase64String(w.ToBytes());
    }

    public static BitDeck ToBitDeck(DeckDto dto)
    {
        BitDeck deck = new BitDeck();
        deck.DivisionCode = dto.DivisionCode;
        deck.NumberCards = dto.NumberCards;
        deck.XpBits = dto.XpBits;
        deck.UnitBits = dto.UnitBits;
        for (int i = 0; i < dto.Cards.Count; i++)
        {
            BitCard card = new BitCard();
            card.Vet = dto.Cards[i].Vet;
            card.UnitCode = dto.Cards[i].UnitCode;
            card.TransportCode = dto.Cards[i].TransportCode;
            deck.Cards.Add(card);
        }
        return deck;
    }
}

internal sealed class TransportRule
{
    public string TransportId;
}

internal sealed class PoolRule
{
    public string UnitId;
    public int? MaxCards;
    public int[] QuantityByVet;
    public bool WithoutTransport;
    public readonly List<TransportRule> AllowedTransports = new List<TransportRule>();
    public SlotRule Slot;
}

internal sealed class SlotRule
{
    public string Name;
    public int[] Costs;
    public readonly List<PoolRule> Pool = new List<PoolRule>();
}

internal sealed class DivisionRule
{
    public string DivisionId;
    public string Country;
    public string Coalition;
    public int MaxAP;
    public readonly List<SlotRule> Slots = new List<SlotRule>();
    public readonly Dictionary<string, PoolRule> PoolByUnit = new Dictionary<string, PoolRule>(StringComparer.Ordinal);
}

internal sealed class UnitRule
{
    public string UnitId;
    public string Country;
    public string Coalition;
    public string Slot;
    public bool IsBuilding;
    public bool IsTransportOnly;
    public readonly List<string> Specialties = new List<string>();
}

internal static class StrictJsonFile
{
    public static Dictionary<string, object> ReadObject(string path, int maxBytes)
    {
        byte[] bytes;
        try
        {
            if (!File.Exists(path)) throw CodecFailure.Policy("POLICY_BUNDLE_UNAVAILABLE");
            long length = new FileInfo(path).Length;
            if (length < 1 || length > maxBytes) throw CodecFailure.Policy("POLICY_BUNDLE_INVALID");
            bytes = File.ReadAllBytes(path);
        }
        catch (CodecFailure) { throw; }
        catch (Exception) { throw CodecFailure.Policy("POLICY_BUNDLE_UNAVAILABLE"); }
        try
        {
            string text = TextAndHash.DecodeStrict(bytes, true, false);
            object parsed = JsonCodec.Parse(text);
            Dictionary<string, object> obj = parsed as Dictionary<string, object>;
            if (obj == null) throw CodecFailure.Policy("POLICY_BUNDLE_INVALID");
            return obj;
        }
        catch (CodecFailure) { throw; }
        catch (Exception) { throw CodecFailure.Policy("POLICY_BUNDLE_INVALID"); }
    }
}

internal sealed class PublicCodecPolicy
{
    public string SchemaVersion;
    public string DatasetVersion;
    public string JsonSha;
    public string ZhSha;
    public string EnSha;
    public readonly Dictionary<string, DivisionRule> Divisions = new Dictionary<string, DivisionRule>(StringComparer.Ordinal);
    public readonly Dictionary<string, UnitRule> Units = new Dictionary<string, UnitRule>(StringComparer.Ordinal);
    public readonly Dictionary<int, string> DivisionByCode = new Dictionary<int, string>();
    public readonly Dictionary<string, int> DivisionCodeById = new Dictionary<string, int>(StringComparer.Ordinal);
    public readonly Dictionary<int, string> UnitByCode = new Dictionary<int, string>();
    public readonly Dictionary<string, int> UnitCodeById = new Dictionary<string, int>(StringComparer.Ordinal);
    public int MaxGlobalUnitCode;
    public int DefaultUnitBits;

    public static PublicCodecPolicy Load(string directory)
    {
        if (String.IsNullOrEmpty(directory)) throw CodecFailure.Policy("POLICY_BUNDLE_UNAVAILABLE");
        string manifest;
        string units;
        string codec;
        try
        {
            manifest = Path.Combine(directory, "manifest.json");
            units = Path.Combine(directory, "units.json");
            codec = Path.Combine(directory, "codec-map.json");
        }
        catch (Exception) { throw CodecFailure.Policy("POLICY_BUNDLE_UNAVAILABLE"); }
        Dictionary<string, object> man = StrictJsonFile.ReadObject(manifest, 1024 * 1024);
        try
        {
            ValidateManifestFiles(directory, man);
            Dictionary<string, object> u = StrictJsonFile.ReadObject(units, 32 * 1024 * 1024);
            Dictionary<string, object> c = StrictJsonFile.ReadObject(codec, 4 * 1024 * 1024);
            ValidateEnvelope(man, u, "units");
            ValidateEnvelope(man, c, "codec");
            PublicCodecPolicy p = new PublicCodecPolicy();
            ReadEnvelope(p, man);
            ValidateCounts(man, u, c);
            ParseUnitsAndMap(p, u, c);
            return p;
        }
        catch (CodecFailure failure)
        {
            // Any malformed/failed policy binding is a semantic-layer Fail-Closed error.
            if (failure.Code == DeckCodecConstants.Policy) throw;
            throw CodecFailure.Policy("POLICY_BUNDLE_INVALID");
        }
        catch (Exception) { throw CodecFailure.Policy("POLICY_BUNDLE_INVALID"); }
    }

    private static void ValidateManifestFiles(string dir, Dictionary<string, object> man)
    {
        List<object> files = JsonExact.RequireArray(man, "files", "POLICY_BUNDLE_INVALID");
        if (files.Count != 2) throw CodecFailure.Policy("POLICY_BUNDLE_INVALID");
        string[] names = { "codec-map.json", "units.json" };
        Dictionary<string, string> seen = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < files.Count; i++)
        {
            Dictionary<string, object> f = JsonExact.Object(files[i], "POLICY_BUNDLE_INVALID");
            string path = JsonExact.RequireString(f, "path", "POLICY_BUNDLE_INVALID");
            if (Array.IndexOf(names, path) < 0 || seen.ContainsKey(path))
                throw CodecFailure.Policy("POLICY_BUNDLE_INVALID");
            int size = JsonExact.RequireInt(f, "sizeBytes", "POLICY_BUNDLE_INVALID");
            string sha = JsonExact.RequireString(f, "sha256", "POLICY_BUNDLE_INVALID");
            if (!TextAndHash.IsSha256(sha)) throw CodecFailure.Policy("POLICY_BUNDLE_INVALID");
            string full;
            byte[] bytes;
            try
            {
                full = Path.Combine(dir, path);
                long actual = new FileInfo(full).Length;
                if (actual != (long)size) throw CodecFailure.Policy("POLICY_BINDING_MISMATCH");
                bytes = File.ReadAllBytes(full);
            }
            catch (CodecFailure) { throw; }
            catch (Exception) { throw CodecFailure.Policy("POLICY_BUNDLE_UNAVAILABLE"); }
            if (!String.Equals(TextAndHash.Sha256Hex(bytes), sha, StringComparison.Ordinal))
                throw CodecFailure.Policy("POLICY_BINDING_MISMATCH");
            seen[path] = sha;
        }
        if (seen.Count != 2) throw CodecFailure.Policy("POLICY_BUNDLE_INVALID");
    }

    private static void ReadEnvelope(PublicCodecPolicy p, Dictionary<string, object> env)
    {
        p.SchemaVersion = JsonExact.RequireString(env, "schemaVersion", "POLICY_BUNDLE_INVALID");
        p.DatasetVersion = JsonExact.RequireString(env, "datasetVersion", "POLICY_BUNDLE_INVALID");
        p.JsonSha = JsonExact.RequireString(env, "publicPolicyJsonSha256", "POLICY_BUNDLE_INVALID");
        p.ZhSha = JsonExact.RequireString(env, "publicPolicyZhSha256", "POLICY_BUNDLE_INVALID");
        p.EnSha = JsonExact.RequireString(env, "publicPolicyEnSha256", "POLICY_BUNDLE_INVALID");
    }

    private static void ValidateEnvelope(Dictionary<string, object> man, Dictionary<string, object> child, string label)
    {
        string schema = JsonExact.RequireString(man, "schemaVersion", "POLICY_BUNDLE_INVALID");
        if (!Regex.IsMatch(schema, "^1\\.\\d+\\.\\d+$")) throw CodecFailure.Policy("POLICY_BUNDLE_INVALID");
        if (JsonExact.RequireString(man, "audience", "POLICY_BUNDLE_INVALID") != "public" ||
            JsonExact.RequireString(child, "audience", "POLICY_BUNDLE_INVALID") != "public")
            throw CodecFailure.Policy("POLICY_BUNDLE_INVALID");
        if (JsonExact.RequireString(man, "policyVersion", "POLICY_BUNDLE_INVALID") != "public-visibility-policy-v1" ||
            JsonExact.RequireString(child, "policyVersion", "POLICY_BUNDLE_INVALID") != "public-visibility-policy-v1")
            throw CodecFailure.Policy("POLICY_BUNDLE_INVALID");
        string dataset = JsonExact.RequireString(man, "datasetVersion", "POLICY_BUNDLE_INVALID");
        if (!Regex.IsMatch(dataset, "^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$"))
            throw CodecFailure.Policy("POLICY_BUNDLE_INVALID");
        string[] hashKeys = { "publicPolicyJsonSha256", "publicPolicyZhSha256", "publicPolicyEnSha256" };
        for (int i = 0; i < hashKeys.Length; i++)
        {
            string a = JsonExact.RequireString(man, hashKeys[i], "POLICY_BUNDLE_INVALID");
            string b = JsonExact.RequireString(child, hashKeys[i], "POLICY_BUNDLE_INVALID");
            if (!TextAndHash.IsSha256(a) || !String.Equals(a, b, StringComparison.Ordinal))
                throw CodecFailure.Policy("POLICY_BINDING_MISMATCH");
        }
        string[] equalKeys = { "schemaVersion", "audience", "policyVersion", "datasetVersion" };
        for (int i = 0; i < equalKeys.Length; i++)
        {
            string a = JsonExact.RequireString(man, equalKeys[i], "POLICY_BUNDLE_INVALID");
            string b = JsonExact.RequireString(child, equalKeys[i], "POLICY_BUNDLE_INVALID");
            if (!String.Equals(a, b, StringComparison.Ordinal))
                throw CodecFailure.Policy("POLICY_BINDING_MISMATCH");
        }
        if (label == "codec")
        {
            Dictionary<string, object> sc = JsonExact.RequireObject(child, "specialCodes", "POLICY_BUNDLE_INVALID");
            if (sc.Count != 3 ||
                JsonExact.RequireInt(sc, "divisionCodeOffset", "POLICY_BUNDLE_INVALID") != 0 ||
                JsonExact.RequireInt(sc, "unitCodeOffset", "POLICY_BUNDLE_INVALID") != 1 ||
                JsonExact.RequireInt(sc, "noTransportCode", "POLICY_BUNDLE_INVALID") != 0)
                throw CodecFailure.Policy("POLICY_BINDING_MISMATCH");
        }
    }

    private static void ValidateCounts(Dictionary<string, object> man, Dictionary<string, object> u, Dictionary<string, object> c)
    {
        Dictionary<string, object> counts = JsonExact.RequireObject(man, "counts", "POLICY_BUNDLE_INVALID");
        int divisions = JsonExact.RequireArray(u, "divisions", "POLICY_BUNDLE_INVALID").Count;
        int units = JsonExact.RequireArray(u, "units", "POLICY_BUNDLE_INVALID").Count;
        int dlcs = JsonExact.RequireArray(u, "dlcs", "POLICY_BUNDLE_INVALID").Count;
        if (JsonExact.RequireInt(counts, "releasedDivisionCount", "POLICY_BUNDLE_INVALID") != 79 ||
            JsonExact.RequireInt(counts, "divisionCount", "POLICY_BUNDLE_INVALID") != 79 ||
            divisions != 79 || dlcs != 16 ||
            JsonExact.RequireInt(counts, "releasedDlcCount", "POLICY_BUNDLE_INVALID") != 16 ||
            JsonExact.RequireInt(counts, "dlcCount", "POLICY_BUNDLE_INVALID") != 16 ||
            JsonExact.RequireInt(counts, "unitCount", "POLICY_BUNDLE_INVALID") != units ||
            JsonExact.RequireInt(counts, "ammunitionCount", "POLICY_BUNDLE_INVALID") !=
                JsonExact.RequireArray(u, "ammunition", "POLICY_BUNDLE_INVALID").Count ||
            JsonExact.RequireInt(counts, "missileCount", "POLICY_BUNDLE_INVALID") !=
                JsonExact.RequireArray(u, "missiles", "POLICY_BUNDLE_INVALID").Count)
            throw CodecFailure.Policy("POLICY_BUNDLE_INVALID");
        if (JsonExact.RequireArray(c, "divisions", "POLICY_BUNDLE_INVALID").Count != 79 ||
            JsonExact.RequireArray(c, "units", "POLICY_BUNDLE_INVALID").Count != units)
            throw CodecFailure.Policy("POLICY_BUNDLE_INVALID");
        int mounts = 0;
        List<object> unitList = JsonExact.RequireArray(u, "units", "POLICY_BUNDLE_INVALID");
        for (int i = 0; i < unitList.Count; i++)
        {
            Dictionary<string, object> unit = JsonExact.Object(unitList[i], "POLICY_BUNDLE_INVALID");
            mounts += JsonExact.RequireArray(unit, "weapons", "POLICY_BUNDLE_INVALID").Count;
        }
        if (mounts != JsonExact.RequireInt(counts, "weaponMountCount", "POLICY_BUNDLE_INVALID"))
            throw CodecFailure.Policy("POLICY_BUNDLE_INVALID");
    }

    private static void ParseUnitsAndMap(PublicCodecPolicy p, Dictionary<string, object> u, Dictionary<string, object> c)
    {
        const string bad = "POLICY_DATA_INVALID";
        List<object> dlcs = JsonExact.RequireArray(u, "dlcs", bad);
        HashSet<string> dlcIds = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < dlcs.Count; i++)
        {
            Dictionary<string, object> d = JsonExact.Object(dlcs[i], bad);
            string id = JsonExact.RequireString(d, "dlcId", bad);
            if (id.Length == 0 || !dlcIds.Add(id)) throw CodecFailure.Policy(bad);
        }
        List<object> units = JsonExact.RequireArray(u, "units", bad);
        for (int i = 0; i < units.Count; i++)
        {
            Dictionary<string, object> raw = JsonExact.Object(units[i], bad);
            UnitRule rule = new UnitRule();
            rule.UnitId = JsonExact.RequireString(raw, "unitId", bad);
            if (rule.UnitId.Length == 0 || p.Units.ContainsKey(rule.UnitId)) throw CodecFailure.Policy(bad);
            rule.IsBuilding = JsonExact.RequireBool(raw, "isBuilding", bad);
            rule.IsTransportOnly = JsonExact.RequireBool(raw, "isTransportOnly", bad);
            rule.Country = raw.ContainsKey("country") ? (raw["country"] == null ? null : JsonExact.String(raw["country"], bad)) : null;
            rule.Coalition = JsonExact.RequireString(raw, "coalition", bad);
            if (rule.Coalition != "NATO" && rule.Coalition != "PACT" && rule.Coalition != "UNKNOWN")
                throw CodecFailure.Policy(bad);
            if (raw.ContainsKey("slot") && raw["slot"] != null) rule.Slot = JsonExact.String(raw["slot"], bad);
            List<object> specials = JsonExact.RequireArray(raw, "specialties", bad);
            for (int j = 0; j < specials.Count; j++) rule.Specialties.Add(JsonExact.String(specials[j], bad));
            p.Units.Add(rule.UnitId, rule);
        }
        List<object> divisions = JsonExact.RequireArray(u, "divisions", bad);
        HashSet<string> divIds = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < divisions.Count; i++)
        {
            Dictionary<string, object> raw = JsonExact.Object(divisions[i], bad);
            DivisionRule d = new DivisionRule();
            d.DivisionId = JsonExact.RequireString(raw, "divisionId", bad);
            if (d.DivisionId.Length == 0 || !divIds.Add(d.DivisionId)) throw CodecFailure.Policy(bad);
            string dlc = JsonExact.RequireString(raw, "dlcId", bad);
            if (!dlcIds.Contains(dlc)) throw CodecFailure.Policy(bad);
            d.Country = raw.ContainsKey("country") ? (raw["country"] == null ? null : JsonExact.String(raw["country"], bad)) : null;
            d.Coalition = JsonExact.RequireString(raw, "coalition", bad);
            if (!raw.ContainsKey("maxAP")) throw CodecFailure.Policy(bad);
            try { d.MaxAP = JsonExact.Int(raw["maxAP"], bad); }
            catch (CodecFailure) { throw CodecFailure.Policy(bad); }
            if (d.MaxAP <= 0) throw CodecFailure.Policy(bad);
            List<object> slots = JsonExact.RequireArray(raw, "slots", bad);
            HashSet<string> slotNames = new HashSet<string>(StringComparer.Ordinal);
            for (int j = 0; j < slots.Count; j++)
            {
                Dictionary<string, object> sr = JsonExact.Object(slots[j], bad);
                SlotRule s = new SlotRule();
                s.Name = JsonExact.RequireString(sr, "slot", bad);
                if (!PublicExportConstants.IsSlot(s.Name) || !slotNames.Add(s.Name)) throw CodecFailure.Policy(bad);
                List<object> costs = JsonExact.RequireArray(sr, "costs", bad);
                if (costs.Count == 0) throw CodecFailure.Policy(bad);
                s.Costs = new int[costs.Count];
                for (int k = 0; k < costs.Count; k++)
                {
                    s.Costs[k] = JsonExact.Int(costs[k], bad);
                    if (s.Costs[k] < 0) throw CodecFailure.Policy(bad);
                }
                List<object> pool = JsonExact.RequireArray(sr, "pool", bad);
                for (int k = 0; k < pool.Count; k++)
                {
                    Dictionary<string, object> pr = JsonExact.Object(pool[k], bad);
                    PoolRule rule = new PoolRule();
                    rule.Slot = s;
                    rule.UnitId = JsonExact.RequireString(pr, "unitId", bad);
                    if (!p.Units.ContainsKey(rule.UnitId) || d.PoolByUnit.ContainsKey(rule.UnitId))
                        throw CodecFailure.Policy(bad);
                    if (pr.ContainsKey("maxCards") && pr["maxCards"] != null)
                    {
                        rule.MaxCards = JsonExact.Int(pr["maxCards"], bad);
                        if (rule.MaxCards.Value < 0) throw CodecFailure.Policy(bad);
                    }
                    List<object> xp = JsonExact.RequireArray(pr, "xpMultipliers", bad);
                    List<object> qty = JsonExact.RequireArray(pr, "quantityByVet", bad);
                    if (qty.Count < 1 || qty.Count > 8 || xp.Count != qty.Count) throw CodecFailure.Policy(bad);
                    rule.QuantityByVet = new int[qty.Count];
                    for (int q = 0; q < qty.Count; q++)
                    {
                        rule.QuantityByVet[q] = JsonExact.Int(qty[q], bad);
                        if (rule.QuantityByVet[q] < 0) throw CodecFailure.Policy(bad);
                        // Validate finite nonnegative multiplier values without using float math for rules.
                        double multiplier;
                        if (xp[q] is double) multiplier = (double)xp[q];
                        else if (xp[q] is int) multiplier = (double)(int)xp[q];
                        else if (xp[q] is long) multiplier = (double)(long)xp[q];
                        else throw CodecFailure.Policy(bad);
                        if (Double.IsNaN(multiplier) || Double.IsInfinity(multiplier) || multiplier < 0)
                            throw CodecFailure.Policy(bad);
                    }
                    rule.WithoutTransport = JsonExact.RequireBool(pr, "withoutTransport", bad);
                    List<object> transports = JsonExact.RequireArray(pr, "allowedTransports", bad);
                    HashSet<string> transportIds = new HashSet<string>(StringComparer.Ordinal);
                    for (int q = 0; q < transports.Count; q++)
                    {
                        Dictionary<string, object> tr = JsonExact.Object(transports[q], bad);
                        TransportRule t = new TransportRule();
                        t.TransportId = JsonExact.RequireString(tr, "transportId", bad);
                        if (t.TransportId.Length == 0 || !p.Units.ContainsKey(t.TransportId) || !transportIds.Add(t.TransportId))
                            throw CodecFailure.Policy(bad);
                        JsonExact.RequireInt(tr, "transportPrice", bad);
                        rule.AllowedTransports.Add(t);
                    }
                    s.Pool.Add(rule);
                    d.PoolByUnit.Add(rule.UnitId, rule);
                }
                d.Slots.Add(s);
            }
            p.Divisions.Add(d.DivisionId, d);
        }
        if (p.Divisions.Count != 79 || p.Units.Count != units.Count) throw CodecFailure.Policy(bad);
        List<object> mapDivs = JsonExact.RequireArray(c, "divisions", bad);
        for (int i = 0; i < mapDivs.Count; i++)
        {
            Dictionary<string, object> m = JsonExact.Object(mapDivs[i], bad);
            int code = JsonExact.RequireInt(m, "code", bad);
            string id = JsonExact.RequireString(m, "divisionId", bad);
            if (code < 0 || !p.Divisions.ContainsKey(id) || p.DivisionByCode.ContainsKey(code) ||
                p.DivisionCodeById.ContainsKey(id)) throw CodecFailure.Policy("POLICY_BINDING_MISMATCH");
            p.DivisionByCode.Add(code, id);
            p.DivisionCodeById.Add(id, code);
        }
        if (p.DivisionByCode.Count != p.Divisions.Count) throw CodecFailure.Policy("POLICY_BINDING_MISMATCH");
        List<object> mapUnits = JsonExact.RequireArray(c, "units", bad);
        int maxGlobalUnitCode = 0;
        for (int i = 0; i < mapUnits.Count; i++)
        {
            Dictionary<string, object> m = JsonExact.Object(mapUnits[i], bad);
            int code = JsonExact.RequireInt(m, "code", bad);
            string id = JsonExact.RequireString(m, "unitId", bad);
            if (code < 1 || code > DeckCodecConstants.MaxUnitCode || !p.Units.ContainsKey(id) ||
                p.UnitByCode.ContainsKey(code) || p.UnitCodeById.ContainsKey(id))
                throw CodecFailure.Policy("POLICY_BINDING_MISMATCH");
            if (code > maxGlobalUnitCode) maxGlobalUnitCode = code;
            p.UnitByCode.Add(code, id);
            p.UnitCodeById.Add(id, code);
        }
        if (p.UnitByCode.Count != p.Units.Count) throw CodecFailure.Policy("POLICY_BINDING_MISMATCH");
        p.MaxGlobalUnitCode = maxGlobalUnitCode;
        p.DefaultUnitBits = Math.Max(12, StrictBitCodec.BitLen((uint)maxGlobalUnitCode));
        // Close every division reference back to a mapped division before serving any decode.
        for (int i = 0; i < mapDivs.Count; i++)
        {
            Dictionary<string, object> m = JsonExact.Object(mapDivs[i], bad);
            string id = JsonExact.RequireString(m, "divisionId", bad);
            if (!p.DivisionCodeById.ContainsKey(id)) throw CodecFailure.Policy("POLICY_BINDING_MISMATCH");
        }
    }

    public DeckDto ResolveAndValidate(BitDeck bitDeck)
    {
        string divisionId;
        if (!DivisionByCode.TryGetValue(bitDeck.DivisionCode, out divisionId))
            throw CodecFailure.Policy("DIVISION_UNKNOWN");
        DeckDto dto = new DeckDto();
        dto.DivisionId = divisionId;
        dto.DivisionCode = bitDeck.DivisionCode;
        dto.NumberCards = bitDeck.NumberCards;
        dto.XpBits = bitDeck.XpBits;
        dto.UnitBits = bitDeck.UnitBits;
        for (int i = 0; i < bitDeck.Cards.Count; i++)
        {
            BitCard raw = bitDeck.Cards[i];
            DeckCardDto card = new DeckCardDto();
            card.Vet = raw.Vet;
            card.UnitCode = raw.UnitCode;
            string unitId;
            if (!UnitByCode.TryGetValue(raw.UnitCode, out unitId))
                throw CodecFailure.Policy("UNIT_UNKNOWN");
            card.UnitId = unitId;
            card.TransportCode = raw.TransportCode;
            if (raw.TransportCode == 0)
            {
                card.TransportId = null;
            }
            else
            {
                string transportId;
                if (!UnitByCode.TryGetValue(raw.TransportCode, out transportId))
                    throw CodecFailure.Policy("TRANSPORT_UNKNOWN");
                card.TransportId = transportId;
            }
            dto.Cards.Add(card);
        }
        int usedAP;
        ValidateSemantics(dto, out usedAP);
        return dto;
    }

    public void ValidateSemantics(DeckDto dto, out int usedAP)
    {
        DivisionRule division;
        if (!Divisions.TryGetValue(dto.DivisionId, out division))
            throw CodecFailure.Policy("DIVISION_UNKNOWN");
        Dictionary<string, int> unitCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        Dictionary<string, int> slotUsed = new Dictionary<string, int>(StringComparer.Ordinal);
        int ap = 0;
        for (int i = 0; i < dto.Cards.Count; i++)
        {
            DeckCardDto card = dto.Cards[i];
            PoolRule rule;
            if (card.UnitId == null || !division.PoolByUnit.TryGetValue(card.UnitId, out rule))
                throw CodecFailure.Policy("UNIT_NOT_IN_POOL");
            if (card.Vet < 0 || card.Vet >= rule.QuantityByVet.Length ||
                rule.QuantityByVet[card.Vet] <= 0)
                throw CodecFailure.Policy("VET_UNAVAILABLE");
            if (card.TransportCode == 0)
            {
                if (!rule.WithoutTransport && rule.AllowedTransports.Count > 0)
                    throw CodecFailure.Policy("TRANSPORT_REQUIRED");
            }
            else
            {
                if (card.TransportId == null) throw CodecFailure.Policy("TRANSPORT_UNKNOWN");
                bool allowed = false;
                for (int t = 0; t < rule.AllowedTransports.Count; t++)
                {
                    if (String.Equals(rule.AllowedTransports[t].TransportId, card.TransportId, StringComparison.Ordinal))
                    {
                        allowed = true;
                        break;
                    }
                }
                if (!allowed) throw CodecFailure.Policy("TRANSPORT_NOT_ALLOWED");
            }
            int unitCount;
            unitCounts.TryGetValue(card.UnitId, out unitCount);
            if (rule.MaxCards.HasValue && unitCount >= rule.MaxCards.Value)
                throw CodecFailure.Policy("MAX_CARDS_EXCEEDED");
            int usedSlot;
            slotUsed.TryGetValue(rule.Slot.Name, out usedSlot);
            if (usedSlot >= rule.Slot.Costs.Length)
                throw CodecFailure.Policy("SLOT_CAPACITY_EXCEEDED");
            ap += rule.Slot.Costs[usedSlot];
            if (ap > division.MaxAP) throw CodecFailure.Policy("AP_LIMIT_EXCEEDED");
            unitCounts[card.UnitId] = unitCount + 1;
            slotUsed[rule.Slot.Name] = usedSlot + 1;
        }
        usedAP = ap;
    }
}

internal sealed class DeckCodecService
{
    public readonly PublicCodecPolicy Policy;

    private DeckCodecService(PublicCodecPolicy policy)
    {
        Policy = policy;
    }

    public static DeckCodecService Load(string bundleDir)
    {
        return new DeckCodecService(PublicCodecPolicy.Load(bundleDir));
    }

    public DeckDto Decode(string code)
    {
        BitDeck bitDeck = StrictBitCodec.DecodeBitstream(code);
        return Policy.ResolveAndValidate(bitDeck);
    }

    public DeckDto DecodeObject(object codeNode)
    {
        string code = codeNode as string;
        if (code == null) throw CodecFailure.Invalid("INPUT_NOT_STRING");
        return Decode(code);
    }

    public BitDeck DecodeBitstreamOnly(string code)
    {
        return StrictBitCodec.DecodeBitstream(code);
    }

    public BitDeck DecodeBitstreamObject(object codeNode)
    {
        string code = codeNode as string;
        if (code == null) throw CodecFailure.Invalid("INPUT_NOT_STRING");
        return DecodeBitstreamOnly(code);
    }

    public string Encode(object dtoNode)
    {
        DeckDto dto = ParseDto(dtoNode);
        int outputUnitBits = ValidateDtoMappingsAndWidths(dto);
        int usedAP;
        Policy.ValidateSemantics(dto, out usedAP);
        BitDeck bits = StrictBitCodec.ToBitDeck(dto);
        return StrictBitCodec.EncodeBitstream(bits, outputUnitBits);
    }

    private int ValidateDtoMappingsAndWidths(DeckDto dto)
    {
        if (dto.CodeVersion != DeckCodecConstants.CodeVersion || dto.Modded)
            throw CodecFailure.Invalid("DTO_INVALID");
        if (dto.Cards.Count != dto.NumberCards || dto.NumberCards < 1 || dto.NumberCards > DeckCodecConstants.MaxCards)
            throw CodecFailure.Invalid("CARD_COUNT_INVALID");
        // Input width fields must still be well-typed DTO integers. Their declared values
        // are not echoed: like the JS engine, public encode always emits the canonical
        // global UnitBits and minimal XpBits (so a historical 12-bit decode DTO upgrades to 13).
        if (dto.XpBits < 1 || dto.XpBits > 8 || dto.UnitBits < 12 || dto.UnitBits > 24)
            throw CodecFailure.Invalid("BIT_WIDTH_INVALID");
        int mappedDivisionCode;
        if (dto.DivisionId == null || !Policy.DivisionCodeById.TryGetValue(dto.DivisionId, out mappedDivisionCode))
            throw CodecFailure.Policy("DIVISION_UNKNOWN");
        if (dto.DivisionCode != mappedDivisionCode)
            throw CodecFailure.Policy("CODE_MAPPING_MISMATCH");
        uint maxUnit = 0;
        for (int i = 0; i < dto.Cards.Count; i++)
        {
            DeckCardDto c = dto.Cards[i];
            if (c.UnitCode == 0) throw CodecFailure.Invalid("UNIT_CODE_RESERVED");
            if (c.Vet < 0 || c.Vet > 255 || c.UnitCode < 0 || c.UnitCode > DeckCodecConstants.MaxUnitCode ||
                c.TransportCode < 0 || c.TransportCode > DeckCodecConstants.MaxUnitCode)
                throw CodecFailure.Invalid("VALUE_OUT_OF_RANGE");
            int mappedUnitCode;
            if (c.UnitId == null || !Policy.UnitCodeById.TryGetValue(c.UnitId, out mappedUnitCode))
                throw CodecFailure.Policy("UNIT_UNKNOWN");
            if (c.UnitCode != mappedUnitCode) throw CodecFailure.Policy("CODE_MAPPING_MISMATCH");
            if (c.TransportCode == 0)
            {
                if (c.TransportId != null) throw CodecFailure.Policy("CODE_MAPPING_MISMATCH");
            }
            else
            {
                int mappedTransportCode;
                if (c.TransportId == null || !Policy.UnitCodeById.TryGetValue(c.TransportId, out mappedTransportCode))
                    throw CodecFailure.Policy("TRANSPORT_UNKNOWN");
                if (mappedTransportCode != c.TransportCode)
                    throw CodecFailure.Policy("CODE_MAPPING_MISMATCH");
            }
            if ((uint)c.UnitCode > maxUnit) maxUnit = (uint)c.UnitCode;
            if ((uint)c.TransportCode > maxUnit) maxUnit = (uint)c.TransportCode;
        }
        int expectedUnit = Math.Max(Math.Max(12, StrictBitCodec.BitLen((uint)Policy.MaxGlobalUnitCode)),
            StrictBitCodec.BitLen(maxUnit));
        if (expectedUnit < 12 || expectedUnit > 24) throw CodecFailure.Invalid("BIT_WIDTH_INVALID");
        return expectedUnit;
    }

    private static DeckDto ParseDto(object node)
    {
        const string bad = "DTO_INVALID";
        Dictionary<string, object> raw = JsonExact.Object(node, bad);
        string[] topKeys = { "codeVersion", "modded", "divisionId", "divisionCode", "numberCards", "xpBits", "unitBits", "cards" };
        if (!JsonExact.HasOnlyKeys(raw, topKeys)) throw CodecFailure.Invalid(bad);
        DeckDto dto = new DeckDto();
        dto.CodeVersion = JsonExact.RequireInt(raw, "codeVersion", bad);
        dto.Modded = JsonExact.RequireBool(raw, "modded", bad);
        dto.DivisionId = JsonExact.RequireString(raw, "divisionId", bad);
        dto.DivisionCode = JsonExact.RequireInt(raw, "divisionCode", bad);
        dto.NumberCards = JsonExact.RequireInt(raw, "numberCards", bad);
        dto.XpBits = JsonExact.RequireInt(raw, "xpBits", bad);
        dto.UnitBits = JsonExact.RequireInt(raw, "unitBits", bad);
        List<object> cards = JsonExact.RequireArray(raw, "cards", bad);
        string[] cardKeys = { "vet", "unitId", "unitCode", "transportId", "transportCode" };
        for (int i = 0; i < cards.Count; i++)
        {
            Dictionary<string, object> cr = JsonExact.Object(cards[i], bad);
            if (!JsonExact.HasOnlyKeys(cr, cardKeys)) throw CodecFailure.Invalid(bad);
            DeckCardDto c = new DeckCardDto();
            c.Vet = JsonExact.RequireInt(cr, "vet", bad);
            c.UnitId = JsonExact.RequireString(cr, "unitId", bad);
            c.UnitCode = JsonExact.RequireInt(cr, "unitCode", bad);
            if (!cr.ContainsKey("transportId")) throw CodecFailure.Invalid(bad);
            c.TransportId = cr["transportId"] == null ? null : JsonExact.String(cr["transportId"], bad);
            c.TransportCode = JsonExact.RequireInt(cr, "transportCode", bad);
            dto.Cards.Add(c);
        }
        return dto;
    }
}
