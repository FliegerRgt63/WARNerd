using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

internal sealed class RawBits
{
    public readonly List<int> Bits = new List<int>();

    public void Put(uint value, int count)
    {
        for (int i = count - 1; i >= 0; i--) Bits.Add((int)((value >> i) & 1U));
    }

    public void Field(uint value)
    {
        int n = RawBitLen(value);
        Put((uint)n, 5);
        if (n > 0) Put(value, n);
    }

    public RawBits Prefix(int count)
    {
        RawBits result = new RawBits();
        int limit = Math.Min(count, Bits.Count);
        for (int i = 0; i < limit; i++) result.Bits.Add(Bits[i]);
        return result;
    }

    public byte[] ToBytes()
    {
        int byteCount = (Bits.Count + 7) / 8;
        byte[] bytes = new byte[byteCount];
        for (int i = 0; i < Bits.Count; i++) if (Bits[i] != 0) bytes[i / 8] |= (byte)(1 << (7 - (i % 8)));
        return bytes;
    }

    public string ToBase64()
    {
        return Convert.ToBase64String(ToBytes());
    }

    public RawBits Copy()
    {
        RawBits result = new RawBits();
        for (int i = 0; i < Bits.Count; i++) result.Bits.Add(Bits[i]);
        return result;
    }

    public static int RawBitLen(uint value)
    {
        int n = 0;
        while (value != 0) { n++; value >>= 1; }
        return n;
    }
}

internal sealed class SyntheticCase
{
    public string Name;
    public string Code;
    public BitDeck Deck;
}

internal sealed class NamedCase
{
    public string ClassId;
    public string Name;
    public object Value;
    public string ExpectedCode;
}

internal sealed class EngineSelfTest
{
    private readonly Dictionary<string, int> totals = new Dictionary<string, int>(StringComparer.Ordinal);
    private readonly Dictionary<string, int> passed = new Dictionary<string, int>(StringComparer.Ordinal);
    private readonly List<string> failures = new List<string>();
    private readonly List<NamedCase> negativeFixture = new List<NamedCase>();
    private readonly List<SyntheticCase> syntheticFixture = new List<SyntheticCase>();
    private readonly DeckCodecService service;
    private int syntheticTotal;
    private int syntheticPassed;
    private int positiveTotal;
    private int positivePassed;
    private string currentClass = "";

    public EngineSelfTest(DeckCodecService service)
    {
        this.service = service;
    }

    private void Begin(string id)
    {
        currentClass = id;
        if (!totals.ContainsKey(id)) { totals[id] = 0; passed[id] = 0; }
    }

    private void AddPass(bool ok, string name, string detail)
    {
        totals[currentClass] = totals[currentClass] + 1;
        if (ok) passed[currentClass] = passed[currentClass] + 1;
        else failures.Add(currentClass + "/" + name + ": " + detail);
    }

    private void Positive(bool ok, string name, string detail)
    {
        positiveTotal++;
        if (ok) positivePassed++;
        else failures.Add("positive/" + name + ": " + detail);
    }

    private static string Invoke(DeckCodecService service, object input)
    {
        try
        {
            DeckDto dto = service.DecodeObject(input);
            return "ACCEPTED:" + dto.NumberCards.ToString(CultureInfo.InvariantCulture);
        }
        catch (CodecFailure failure)
        {
            return failure.Code + ":" + failure.Reason;
        }
        catch (Exception)
        {
            return "UNEXPECTED_EXCEPTION";
        }
    }

    private void ExpectInvalid(string name, object input, string expectedTop)
    {
        Begin(currentClass);
        string result = Invoke(service, input);
        bool ok = result.StartsWith(expectedTop + ":", StringComparison.Ordinal);
        AddPass(ok, name, "expected " + expectedTop + " got " + (result.StartsWith("ACCEPTED:", StringComparison.Ordinal) ? "ACCEPTED" : result));
        NamedCase c = new NamedCase();
        c.ClassId = currentClass;
        c.Name = name;
        c.Value = input;
        c.ExpectedCode = expectedTop;
        negativeFixture.Add(c);
    }

    private void ExpectPolicyReason(string name, object input, string expectedReason)
    {
        Begin(currentClass);
        string result = Invoke(service, input);
        bool ok = result == "POLICY_FAIL_CLOSED:" + expectedReason;
        AddPass(ok, name, "expected POLICY_FAIL_CLOSED/" + expectedReason + " got " + (result.StartsWith("ACCEPTED:", StringComparison.Ordinal) ? "ACCEPTED" : result));
        NamedCase c = new NamedCase();
        c.ClassId = currentClass;
        c.Name = name;
        c.Value = input;
        c.ExpectedCode = "POLICY_FAIL_CLOSED";
        negativeFixture.Add(c);
    }

    private void ExpectBitBoundary(string name, string code, Func<BitDeck, string> assert)
    {
        Begin("syntheticBoundary");
        syntheticTotal++;
        try
        {
            BitDeck deck = StrictBitCodec.DecodeBitstream(code);
            string reencoded = StrictBitCodec.EncodeBitstream(deck, deck.UnitBits);
            string problem = assert(deck);
            if (reencoded != code) problem = "reencode mismatch";
            if (problem == null)
            {
                syntheticPassed++;
                SyntheticCase sc = new SyntheticCase();
                sc.Name = name;
                sc.Code = code;
                sc.Deck = deck;
                syntheticFixture.Add(sc);
                return;
            }
            failures.Add("syntheticBoundary/" + name + ": " + problem);
        }
        catch (CodecFailure failure)
        {
            failures.Add("syntheticBoundary/" + name + ": " + failure.Code + "/" + failure.Reason);
        }
        catch (Exception)
        {
            failures.Add("syntheticBoundary/" + name + ": unexpected exception");
        }
    }

    private static string RawDeck(int dc, int[][] cards, int forceXp, int forceUb, int tail)
    {
        RawBits w = new RawBits();
        w.Field(3U);
        w.Put(2U, 6);
        WriteBody(w, dc, cards, forceXp, forceUb, tail);
        return w.ToBase64();
    }

    private static void WriteBody(RawBits w, int dc, int[][] cards, int forceXp, int forceUb, int tail)
    {
        w.Field((uint)dc);
        WriteSection(w, cards, forceXp, forceUb, tail);
    }

    private static void WriteSection(RawBits w, int[][] cards, int forceXp, int forceUb, int tail)
    {
        int maxVet = 0;
        uint maxUnit = 0;
        for (int i = 0; i < cards.Length; i++)
        {
            if (cards[i][0] > maxVet) maxVet = cards[i][0];
            if ((uint)cards[i][1] > maxUnit) maxUnit = (uint)cards[i][1];
            if ((uint)cards[i][2] > maxUnit) maxUnit = (uint)cards[i][2];
        }
        int xp = forceXp >= 0 ? forceXp : Math.Max(1, RawBits.RawBitLen((uint)maxVet));
        int ub = forceUb >= 0 ? forceUb : Math.Max(12, RawBits.RawBitLen(maxUnit));
        w.Field((uint)cards.Length);
        w.Put((uint)xp, 5);
        w.Put((uint)ub, 5);
        for (int i = 0; i < cards.Length; i++)
        {
            w.Put((uint)cards[i][0], xp);
            w.Put((uint)cards[i][1], ub);
            w.Put((uint)cards[i][2], ub);
        }
        w.Put((uint)tail, 6);
    }

    private static string RawDeck(int dc, int[][] cards)
    {
        return RawDeck(dc, cards, -1, -1, 2);
    }

    private static int[][] CardList(params int[] triples)
    {
        if (triples.Length % 3 != 0) throw new ArgumentException("triples");
        int[][] cards = new int[triples.Length / 3][];
        for (int i = 0; i < cards.Length; i++)
            cards[i] = new int[] { triples[i * 3], triples[i * 3 + 1], triples[i * 3 + 2] };
        return cards;
    }

    private static string B64(byte[] bytes)
    {
        return Convert.ToBase64String(bytes);
    }

    private static void AppendByte(ref byte[] bytes, byte[] extra)
    {
        byte[] next = new byte[bytes.Length + extra.Length];
        Buffer.BlockCopy(bytes, 0, next, 0, bytes.Length);
        Buffer.BlockCopy(extra, 0, next, bytes.Length, extra.Length);
        bytes = next;
    }

    public void RunAll(string realSourcePath, string outputDir)
    {
        int[][] one = CardList(0, 1, 0);
        string valid = RawDeck(300, one);
        RawBits validWriter = new RawBits();
        validWriter.Field(3U); validWriter.Put(2U, 6); WriteBody(validWriter, 300, one, -1, -1, 2);
        RawBits validBits = validWriter;

        // 1. Empty, blank, non-string.
        Begin("1_emptyBlankNonString");
        ExpectInvalid("empty", "", "DECK_CODEC_INVALID");
        ExpectInvalid("ascii_spaces", " \t\r\n ", "DECK_CODEC_INVALID");
        ExpectInvalid("whitespace_inside_only", "  \t \r\n  ", "DECK_CODEC_INVALID");
        ExpectInvalid("nonbreaking_space_not_whitespace", "\u00A0", "DECK_CODEC_INVALID");
        ExpectInvalid("null_value", null, "DECK_CODEC_INVALID");
        ExpectInvalid("number_value", 123, "DECK_CODEC_INVALID");
        ExpectInvalid("boolean_value", true, "DECK_CODEC_INVALID");
        ExpectInvalid("array_value", new List<object>(), "DECK_CODEC_INVALID");

        // 2. Standard Base64 strictness.
        Begin("2_base64");
        ExpectInvalid("illegal_at_char", "@@@@", "DECK_CODEC_INVALID");
        ExpectInvalid("url_safe_dash", valid.Substring(0, 1) + "-" + valid.Substring(2), "DECK_CODEC_INVALID");
        ExpectInvalid("url_safe_underscore", valid.Substring(0, 1) + "_" + valid.Substring(2), "DECK_CODEC_INVALID");
        ExpectInvalid("length_mod4_one", valid.Substring(0, valid.Length - 1), "DECK_CODEC_INVALID");
        ExpectInvalid("length_mod4_two", valid.Substring(0, valid.Length - 2), "DECK_CODEC_INVALID");
        ExpectInvalid("length_mod4_three", valid.Substring(0, valid.Length - 3), "DECK_CODEC_INVALID");
        ExpectInvalid("equals_in_middle", "Fh=JAX==", "DECK_CODEC_INVALID");
        ExpectInvalid("leading_equals", "=FhJAX", "DECK_CODEC_INVALID");
        ExpectInvalid("all_equals", "====", "DECK_CODEC_INVALID");
        ExpectInvalid("nonzero_pad_bits_two", "AB==", "DECK_CODEC_INVALID");
        ExpectInvalid("nonzero_pad_bits_one", "AAB=", "DECK_CODEC_INVALID");
        ExpectInvalid("non_ascii_input", "FhJl\u4E2D==", "DECK_CODEC_INVALID");
        ExpectInvalid("invalid_utf16_surrogate", "FhJl\uD800==", "DECK_CODEC_INVALID");

        // 3. Raw and cleaned input limits with boundary checks.
        Begin("3_payloadLimits");
        ExpectInvalid("raw_8193", new string('A', 8193), "PAYLOAD_TOO_LARGE");
        ExpectInvalid("raw_8192_whitespace_is_cleaned_empty", new string(' ', 8192), "DECK_CODEC_INVALID");
        ExpectInvalid("raw_8193_whitespace_is_too_large_first", new string(' ', 8193), "PAYLOAD_TOO_LARGE");
        ExpectInvalid("cleaned_2049", new string('A', 2049), "PAYLOAD_TOO_LARGE");
        ExpectInvalid("cleaned_2048_not_too_large", new string('A', 2048), "DECK_CODEC_INVALID");
        ExpectInvalid("raw_spaces_plus_2049_data", new string(' ', 100) + new string('A', 2049), "PAYLOAD_TOO_LARGE");

        // 4. Version values and overwide version Field.
        Begin("4_version");
        uint[] versions = { 0U, 1U, 2U, 4U, 31U };
        for (int i = 0; i < versions.Length; i++)
        {
            RawBits w = new RawBits(); w.Field(versions[i]); w.Put(2U, 6); WriteBody(w, 300, one, -1, -1, 2);
            ExpectInvalid("version_" + versions[i], w.ToBase64(), "DECK_CODEC_INVALID");
        }
        RawBits overwideVersion = new RawBits();
        overwideVersion.Put(3U, 5); overwideVersion.Put(3U, 3); overwideVersion.Put(2U, 6);
        WriteBody(overwideVersion, 300, one, -1, -1, 2);
        ExpectInvalid("version_field_overwide", overwideVersion.ToBase64(), "DECK_CODEC_INVALID");

        // 5. Exact six-bit modded=000010; every noncanonical variant.
        Begin("5_modded");
        RawBits m0 = new RawBits(); m0.Field(3U); m0.Put(0U, 5); WriteBody(m0, 300, one, -1, -1, 2);
        ExpectInvalid("modded_len0", m0.ToBase64(), "DECK_CODEC_INVALID");
        RawBits m1 = new RawBits(); m1.Field(3U); m1.Put(1U, 5); m1.Put(1U, 1); WriteBody(m1, 300, one, -1, -1, 2);
        ExpectInvalid("modded_len1_value1", m1.ToBase64(), "DECK_CODEC_INVALID");
        RawBits m2 = new RawBits(); m2.Field(3U); m2.Put(2U, 5); m2.Put(1U, 2); WriteBody(m2, 300, one, -1, -1, 2);
        ExpectInvalid("modded_len2_value1", m2.ToBase64(), "DECK_CODEC_INVALID");
        RawBits m2zero = new RawBits(); m2zero.Field(3U); m2zero.Put(2U, 5); m2zero.Put(0U, 2); WriteBody(m2zero, 300, one, -1, -1, 2);
        ExpectInvalid("modded_len2_value0", m2zero.ToBase64(), "DECK_CODEC_INVALID");
        RawBits mtrue = new RawBits(); mtrue.Field(3U); mtrue.Put(1U, 5); mtrue.Put(1U, 1); WriteBody(mtrue, 300, one, -1, -1, 2);
        ExpectInvalid("modded_true_five_bit_form", mtrue.ToBase64(), "DECK_CODEC_INVALID");

        // 6. Minimal canonical Field for version, division and count.
        Begin("6_nonMinimalField");
        RawBits fdiv = new RawBits(); fdiv.Field(3U); fdiv.Put(2U, 6);
        fdiv.Put(2U, 5); fdiv.Put(1U, 2); WriteSection(fdiv, one, -1, -1, 2);
        ExpectInvalid("division_leading_zero_overwide", fdiv.ToBase64(), "DECK_CODEC_INVALID");
        RawBits fcount = new RawBits(); fcount.Field(3U); fcount.Put(2U, 6); fcount.Field(300U);
        fcount.Put(3U, 5); fcount.Put(1U, 3);
        fcount.Put(1U, 5); fcount.Put(12U, 5);
        fcount.Put(0U, 1); fcount.Put(1U, 12); fcount.Put(0U, 12); fcount.Put(2U, 6);
        ExpectInvalid("numberCards_leading_zero_overwide", fcount.ToBase64(), "DECK_CODEC_INVALID");
        RawBits fver = new RawBits(); fver.Put(3U, 5); fver.Put(3U, 3); fver.Put(2U, 6); WriteBody(fver, 300, one, -1, -1, 2);
        ExpectInvalid("version_leading_zero_overwide", fver.ToBase64(), "DECK_CODEC_INVALID");

        // 7. NumberCards range.
        Begin("7_numberCards");
        RawBits n0 = new RawBits(); n0.Field(3U); n0.Put(2U, 6); n0.Field(300U); n0.Field(0U);
        n0.Put(1U, 5); n0.Put(12U, 5); n0.Put(2U, 6);
        ExpectInvalid("numberCards_0", n0.ToBase64(), "DECK_CODEC_INVALID");
        RawBits n201 = new RawBits(); n201.Field(3U); n201.Put(2U, 6); n201.Field(300U); n201.Field(201U);
        n201.Put(1U, 5); n201.Put(12U, 5); n201.Put(2U, 6);
        ExpectInvalid("numberCards_201", n201.ToBase64(), "DECK_CODEC_INVALID");

        // 8. v1.1.0: XpBits minimal and UnitBits legal range / narrower-than-minimum.
        // Legal wider UnitBits (12,13,14,16,24) are asserted as positive checks below.
        Begin("8_widths");
        int[] badXp = { 0, 9, 31 };
        for (int i = 0; i < badXp.Length; i++)
            ExpectInvalid("xpBits_" + badXp[i], RawDeck(300, one, badXp[i], 12, 2), "DECK_CODEC_INVALID");
        int[] badUb = { 0, 11, 25, 31 };
        for (int i = 0; i < badUb.Length; i++)
            ExpectInvalid("unitBits_" + badUb[i], RawDeck(300, one, 1, badUb[i], 2), "DECK_CODEC_INVALID");
        ExpectInvalid("xpBits_wider_than_formula_vet0", RawDeck(300, CardList(0, 1, 0), 2, 12, 2), "DECK_CODEC_INVALID");
        ExpectInvalid("xpBits_wider_than_formula_vet1", RawDeck(300, CardList(1, 1, 0), 2, 12, 2), "DECK_CODEC_INVALID");
        ExpectInvalid("unitBits_wider_than_24_16bit_card", RawDeck(300, one, 1, 25, 2), "DECK_CODEC_INVALID");

        // 9. v1.1.0: byte-boundary/field truncation + exact 5-bit 00001 trailer truncation.
        Begin("9_truncation");
        int[] cuts = { 1, 3, 6, 8, 10, 15, 18, 24, 29, 30, 33, 35, 38, 41, 43, 44, 48, 50, 56, 60, 67, 68, 69, 72 };
        for (int i = 0; i < cuts.Length; i++)
            ExpectInvalid("truncate_to_bits_" + cuts[i], validBits.Prefix(cuts[i]).ToBase64(), "DECK_CODEC_INVALID");
        byte[] fullBytes = validBits.ToBytes();
        for (int keep = 1; keep < fullBytes.Length; keep++)
        {
            byte[] sliced = new byte[keep];
            Buffer.BlockCopy(fullBytes, 0, sliced, 0, keep);
            ExpectInvalid("truncate_to_bytes_" + keep, B64(sliced), "DECK_CODEC_INVALID");
        }
        byte[] noLastWord = new byte[fullBytes.Length - 2];
        Buffer.BlockCopy(fullBytes, 0, noLastWord, 0, noLastWord.Length);
        ExpectInvalid("truncate_last_16bit_word", B64(noLastWord), "DECK_CODEC_INVALID");
        byte[] noLastByte = new byte[fullBytes.Length - 1];
        Buffer.BlockCopy(fullBytes, 0, noLastByte, 0, noLastByte.Length);
        ExpectInvalid("truncate_last_byte", B64(noLastByte), "DECK_CODEC_INVALID");
        RawBits fiveBitTrailer = new RawBits();
        fiveBitTrailer.Field(3U);            // 7 bits
        fiveBitTrailer.Put(1U, 5); fiveBitTrailer.Put(0U, 1); // modded 000010
        fiveBitTrailer.Field(32U);           // 11 bits
        fiveBitTrailer.Field(1U);            // 6 bits
        fiveBitTrailer.Put(1U, 5);           // xpBits=1
        fiveBitTrailer.Put(13U, 5);          // unitBits=13
        fiveBitTrailer.Put(0U, 1);           // vet=0
        fiveBitTrailer.Put(1U, 13);          // unitCode=1
        fiveBitTrailer.Put(0U, 13);          // transportCode=0
        fiveBitTrailer.Put(1U, 5);           // ONLY 5-bit 00001 -> exactly 72 bits = 9 bytes
        Positive(fiveBitTrailer.Bits.Count == 72, "five_bit_trailer_vector_is_72_bits",
            "bits=" + fiveBitTrailer.Bits.Count);
        ExpectInvalid("trailer_five_bit_00001_only_9_bytes", fiveBitTrailer.ToBase64(), "DECK_CODEC_INVALID");
        RawBits sixBitTrailer = fiveBitTrailer.Copy();
        sixBitTrailer.Put(0U, 1);            // complete 6-bit 000010 -> 73 bits = 10 bytes
        string sixCode = sixBitTrailer.ToBase64();
        try
        {
            BitDeck sixDeck = StrictBitCodec.DecodeBitstream(sixCode);
            Positive(sixDeck.DivisionCode == 32 && sixDeck.UnitBits == 13 && sixDeck.XpBits == 1 &&
                sixDeck.Cards.Count == 1 && sixDeck.Cards[0].UnitCode == 1,
                "five_bit_trailer_plus_sixth_zero_passes",
                "unexpected decoded header/card");
        }
        catch (CodecFailure cf)
        {
            Positive(false, "five_bit_trailer_plus_sixth_zero_passes", cf.Code + "/" + cf.Reason);
        }

        // 10. v1.1.0: dirty 6-bit trailer, non-zero 8-bit padding, extra zero/non-zero bytes.
        Begin("10_tailPadding");
        int[] badTrails = { 0, 1, 3, 4, 31, 63 };
        for (int i = 0; i < badTrails.Length; i++)
            ExpectInvalid("trailer_" + badTrails[i], RawDeck(300, one, -1, -1, badTrails[i]), "DECK_CODEC_INVALID");
        RawBits paddingOne = validBits.Copy();
        paddingOne.Put(1U, 1);
        ExpectInvalid("padding_first_bit_one", paddingOne.ToBase64(), "DECK_CODEC_INVALID");
        RawBits paddingLast = validBits.Copy();
        while (paddingLast.Bits.Count < fullBytes.Length * 8 - 1) paddingLast.Put(0U, 1);
        paddingLast.Put(1U, 1);
        ExpectInvalid("padding_last_bit_one", paddingLast.ToBase64(), "DECK_CODEC_INVALID");
        byte[] extraZero1 = fullBytes; AppendByte(ref extraZero1, new byte[] { 0 });
        ExpectInvalid("extra_zero_byte_1", B64(extraZero1), "DECK_CODEC_INVALID");
        byte[] extraZeroWord = fullBytes; AppendByte(ref extraZeroWord, new byte[] { 0, 0 });
        ExpectInvalid("extra_zero_word", B64(extraZeroWord), "DECK_CODEC_INVALID");
        byte[] extraZero4 = fullBytes; AppendByte(ref extraZero4, new byte[] { 0, 0, 0, 0 });
        ExpectInvalid("extra_zero_words", B64(extraZero4), "DECK_CODEC_INVALID");
        byte[] extraOneByte = fullBytes; AppendByte(ref extraOneByte, new byte[] { 1 });
        ExpectInvalid("extra_nonzero_byte_01", B64(extraOneByte), "DECK_CODEC_INVALID");
        byte[] extraHighByte = fullBytes; AppendByte(ref extraHighByte, new byte[] { 0x80 });
        ExpectInvalid("extra_nonzero_byte_80", B64(extraHighByte), "DECK_CODEC_INVALID");
        byte[] extraFFByte = fullBytes; AppendByte(ref extraFFByte, new byte[] { 0xFF });
        ExpectInvalid("extra_nonzero_byte_ff", B64(extraFFByte), "DECK_CODEC_INVALID");

        // 11. Reserved zero unit and unknown mapping codes.
        Begin("11_reservedUnknown");
        ExpectInvalid("unitCode_zero", RawDeck(300, CardList(0, 0, 0)), "DECK_CODEC_INVALID");
        int maxUnitCode = 0;
        foreach (int c in service.Policy.UnitByCode.Keys) if (c > maxUnitCode) maxUnitCode = c;
        int unknownUnitCode = maxUnitCode + 1;
        ExpectPolicyReason("unknown_unit_code", RawDeck(300, CardList(0, unknownUnitCode, 0)), "UNIT_UNKNOWN");
        int maxDivCode = 0;
        foreach (int c in service.Policy.DivisionByCode.Keys) if (c > maxDivCode) maxDivCode = c;
        int unknownDivisionCode = maxDivCode + 1;
        int knownUnit = 0;
        foreach (int c in service.Policy.UnitByCode.Keys) { knownUnit = c; break; }
        ExpectPolicyReason("unknown_division_code", RawDeck(unknownDivisionCode, CardList(0, knownUnit, 0)), "DIVISION_UNKNOWN");
        int unknownTransportCode = maxUnitCode + 2;
        ExpectPolicyReason("unknown_positive_transport_code", RawDeck(300, CardList(0, knownUnit, unknownTransportCode)), "TRANSPORT_UNKNOWN");
        // The named duplicate explicitly proves a rejected positive transport cannot become transportId:null.
        ExpectPolicyReason("unknown_transport_no_silent_null", RawDeck(300, CardList(0, knownUnit, unknownTransportCode)), "TRANSPORT_UNKNOWN");

        RunPublicIncompatible(one, outputDir);
        RunPositiveCases();
        RunSyntheticBoundaries();
    }

    private int[] LegalCardFor(PoolRule rule)
    {
        int vet = -1;
        for (int v = 0; v < rule.QuantityByVet.Length; v++) if (rule.QuantityByVet[v] > 0) { vet = v; break; }
        if (vet < 0) return null;
        int tc = 0;
        if (rule.AllowedTransports.Count > 0)
        {
            int transportCode;
            if (!service.Policy.UnitCodeById.TryGetValue(rule.AllowedTransports[0].TransportId, out transportCode)) return null;
            tc = transportCode;
        }
        int uc = service.Policy.UnitCodeById[rule.UnitId];
        return new int[] { vet, uc, tc };
    }

    private void RunPublicIncompatible(int[][] one, string outputDir)
    {
        Begin("12_publicIncompatible");
        // Unit not in this division's pool.
        bool made = false;
        foreach (DivisionRule div in service.Policy.Divisions.Values)
        {
            int dc = service.Policy.DivisionCodeById[div.DivisionId];
            foreach (KeyValuePair<string, int> u in service.Policy.UnitCodeById)
            {
                if (!div.PoolByUnit.ContainsKey(u.Key))
                {
                    ExpectPolicyReason("unit_not_in_division_pool", RawDeck(dc, CardList(0, u.Value, 0)), "UNIT_NOT_IN_POOL");
                    made = true; break;
                }
            }
            if (made) break;
        }
        if (!made) AddPass(false, "unit_not_in_division_pool", "no fixture found");

        // A positive transport which is public but not on this card's allowed list.
        made = false;
        foreach (DivisionRule div in service.Policy.Divisions.Values)
        {
            if (made) break;
            int dc = service.Policy.DivisionCodeById[div.DivisionId];
            foreach (PoolRule rule in div.PoolByUnit.Values)
            {
                int[] baseCard = LegalCardFor(rule);
                if (baseCard == null || rule.AllowedTransports.Count == 0) continue;
                HashSet<int> allowedCodes = new HashSet<int>();
                for (int t = 0; t < rule.AllowedTransports.Count; t++)
                    allowedCodes.Add(service.Policy.UnitCodeById[rule.AllowedTransports[t].TransportId]);
                foreach (KeyValuePair<string, int> tr in service.Policy.UnitCodeById)
                {
                    if (allowedCodes.Contains(tr.Value)) continue;
                    int[] bad = new int[] { baseCard[0], baseCard[1], tr.Value };
                    ExpectPolicyReason("transport_not_allowed", RawDeck(dc, new int[][] { bad }), "TRANSPORT_NOT_ALLOWED");
                    made = true; break;
                }
                if (made) break;
            }
        }
        if (!made) AddPass(false, "transport_not_allowed", "no fixture found");

        // Missing transport where one is required.
        made = false;
        foreach (DivisionRule div in service.Policy.Divisions.Values)
        {
            if (made) break;
            int dc = service.Policy.DivisionCodeById[div.DivisionId];
            foreach (PoolRule rule in div.PoolByUnit.Values)
            {
                if (rule.WithoutTransport || rule.AllowedTransports.Count == 0) continue;
                int[] c = LegalCardFor(rule);
                if (c == null) continue;
                ExpectPolicyReason("transport_required_but_missing", RawDeck(dc, new int[][] { new int[] { c[0], c[1], 0 } }), "TRANSPORT_REQUIRED");
                made = true; break;
            }
        }
        if (!made) AddPass(false, "transport_required_but_missing", "no fixture found");

        // Vet tier present in schema but quantityByVet==0.
        made = false;
        foreach (DivisionRule div in service.Policy.Divisions.Values)
        {
            if (made) break;
            int dc = service.Policy.DivisionCodeById[div.DivisionId];
            foreach (PoolRule rule in div.PoolByUnit.Values)
            {
                int badVet = -1;
                for (int v = 0; v < rule.QuantityByVet.Length; v++) if (rule.QuantityByVet[v] <= 0) { badVet = v; break; }
                if (badVet < 0) continue;
                int[] c = LegalCardFor(rule);
                if (c == null) continue;
                int[] bad = new int[] { badVet, c[1], 0 };
                ExpectPolicyReason("vet_quantity_zero", RawDeck(dc, new int[][] { bad }), "VET_UNAVAILABLE");
                made = true; break;
            }
        }
        if (!made) AddPass(false, "vet_quantity_zero", "no fixture found");

        // Same unit more than maxCards.
        made = false;
        foreach (DivisionRule div in service.Policy.Divisions.Values)
        {
            if (made) break;
            int dc = service.Policy.DivisionCodeById[div.DivisionId];
            foreach (PoolRule rule in div.PoolByUnit.Values)
            {
                if (!rule.MaxCards.HasValue || rule.MaxCards.Value < 1 || rule.MaxCards.Value > 3) continue;
                if (rule.MaxCards.Value + 1 > 200) continue;
                int[] c = LegalCardFor(rule);
                if (c == null) continue;
                int[][] cards = new int[rule.MaxCards.Value + 1][];
                for (int k = 0; k < cards.Length; k++) cards[k] = new int[] { c[0], c[1], c[2] };
                ExpectPolicyReason("max_cards_exceeded", RawDeck(dc, cards), "MAX_CARDS_EXCEEDED");
                made = true; break;
            }
        }
        if (!made) AddPass(false, "max_cards_exceeded", "no fixture found");

        // Fill one slot beyond its costs.Length while staying inside the AP budget before the overflow.
        made = false;
        foreach (DivisionRule div in service.Policy.Divisions.Values)
        {
            if (made) break;
            int dc = service.Policy.DivisionCodeById[div.DivisionId];
            foreach (SlotRule slot in div.Slots)
            {
                int limit = slot.Costs.Length;
                int prefixAP = 0;
                for (int i = 0; i < limit; i++) prefixAP += slot.Costs[i];
                if (prefixAP > div.MaxAP) continue;
                List<int[]> available = ExpandAvailable(slot, limit + 1);
                if (available.Count <= limit) continue;
                int[][] cards = new int[limit + 1][];
                for (int i = 0; i <= limit; i++) cards[i] = available[i];
                ExpectPolicyReason("slot_capacity_exceeded", RawDeck(dc, cards), "SLOT_CAPACITY_EXCEEDED");
                made = true; break;
            }
        }
        if (!made) AddPass(false, "slot_capacity_exceeded", "no fixture found");

        // Fill legal slots until AP exceeds maxAP, without exceeding any slot capacity or maxCards.
        made = false;
        foreach (DivisionRule div in service.Policy.Divisions.Values)
        {
            if (made) break;
            List<int[]> all = new List<int[]>();
            int totalAP = 0;
            bool room = true;
            foreach (SlotRule slot in div.Slots)
            {
                List<int[]> avail = ExpandAvailable(slot, slot.Costs.Length);
                int take = Math.Min(slot.Costs.Length, avail.Count);
                for (int i = 0; i < take; i++) { all.Add(avail[i]); totalAP += slot.Costs[i]; }
                if (all.Count > 200) { room = false; break; }
            }
            if (!room || totalAP <= div.MaxAP || all.Count > 200) continue;
            int dc = service.Policy.DivisionCodeById[div.DivisionId];
            ExpectPolicyReason("ap_limit_exceeded", RawDeck(dc, all.ToArray()), "AP_LIMIT_EXCEEDED");
            made = true;
        }
        if (!made) AddPass(false, "ap_limit_exceeded", "no fixture found");
        RunMaxApFailClosed(outputDir);
    }

    private void RunMaxApFailClosed(string outputDir)
    {
        if (String.IsNullOrEmpty(outputDir))
        {
            AddPass(false, "div_maxAP_selftest_output_dir", "output directory is missing");
            return;
        }
        string root = Path.Combine(outputDir, "policy-maxap-selftest");
        try
        {
            Directory.CreateDirectory(root);
            string validDir = Path.Combine(root, "valid");
            BuildMinimalPolicyBundle(validDir, "\"maxAP\":1");
            DeckCodecService valid = DeckCodecService.Load(validDir);
            bool validOk = valid.Policy.Divisions.Count == 79 && valid.Policy.MaxGlobalUnitCode == 1 &&
                valid.Policy.DefaultUnitBits == 12;
            AddPass(validOk, "div_maxAP_valid_control",
                "divisions=" + valid.Policy.Divisions.Count + " maxGlobal=" + valid.Policy.MaxGlobalUnitCode);

            string[] names = { "missing", "null", "zero", "negative", "float", "string" };
            string[] fields =
            {
                "", "\"maxAP\":null", "\"maxAP\":0", "\"maxAP\":-10", "\"maxAP\":50.5", "\"maxAP\":\"50\""
            };
            for (int i = 0; i < names.Length; i++)
            {
                string dir = Path.Combine(root, names[i]);
                BuildMinimalPolicyBundle(dir, fields[i]);
                string got = "ACCEPTED";
                bool rejected = false;
                try
                {
                    DeckCodecService.Load(dir);
                }
                catch (CodecFailure failure)
                {
                    rejected = failure.Code == DeckCodecConstants.Policy && failure.Reason == "POLICY_DATA_INVALID";
                    got = failure.Code + "/" + failure.Reason;
                }
                catch (Exception ex)
                {
                    got = "EXCEPTION/" + ex.GetType().Name;
                }
                AddPass(rejected, "div_maxAP_" + names[i] + "_policy_fail_closed", "got " + got);
            }
        }
        catch (Exception ex)
        {
            AddPass(false, "div_maxAP_policy_selftest_setup", "unexpected " + ex.GetType().Name);
        }
    }

    private static void BuildMinimalPolicyBundle(string dir, string maxApField)
    {
        Directory.CreateDirectory(dir);
        string ha = new string('a', 64);
        string hb = new string('b', 64);
        string hc = new string('c', 64);
        string dataset = "public-dataset-maxap-selftest";
        List<string> dlcs = new List<string>();
        for (int i = 0; i < 16; i++)
            dlcs.Add(JsonOut.Obj("dlcId", JsonOut.Str("Dlc_Modal_" + i.ToString("00", CultureInfo.InvariantCulture))));
        string unit = JsonOut.Obj(
            "unitId", JsonOut.Str("Unit_Modal_Alpha"),
            "isBuilding", "false",
            "isTransportOnly", "false",
            "country", JsonOut.Str("US"),
            "coalition", JsonOut.Str("NATO"),
            "slot", JsonOut.Str("Logistic"),
            "specialties", "[]",
            "weapons", "[]");
        string pool = JsonOut.Obj(
            "unitId", JsonOut.Str("Unit_Modal_Alpha"),
            "maxCards", "null",
            "xpMultipliers", "[1]",
            "quantityByVet", "[1]",
            "withoutTransport", "true",
            "allowedTransports", "[]");
        string slot = JsonOut.Obj(
            "slot", JsonOut.Str("Logistic"),
            "costs", "[1]",
            "pool", "[" + pool + "]");
        List<string> divisions = new List<string>();
        List<string> mapDivisions = new List<string>();
        for (int i = 0; i < 79; i++)
        {
            string id = "Div_Modal_" + i.ToString("00", CultureInfo.InvariantCulture);
            string dlc = "Dlc_Modal_" + (i % 16).ToString("00", CultureInfo.InvariantCulture);
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"divisionId\":").Append(JsonOut.Str(id));
            sb.Append(",\"dlcId\":").Append(JsonOut.Str(dlc));
            sb.Append(",\"country\":").Append(JsonOut.Str("US"));
            sb.Append(",\"coalition\":").Append(JsonOut.Str("NATO"));
            if (!String.IsNullOrEmpty(maxApField)) sb.Append(',').Append(maxApField);
            sb.Append(",\"slots\":[").Append(slot).Append("]}");
            divisions.Add(sb.ToString());
            mapDivisions.Add(JsonOut.Obj("code", JsonOut.Num(i), "divisionId", JsonOut.Str(id)));
        }
        string unitsDoc = JsonOut.Obj(
            "schemaVersion", JsonOut.Str("1.1.0"),
            "audience", JsonOut.Str("public"),
            "policyVersion", JsonOut.Str("public-visibility-policy-v1"),
            "publicPolicyJsonSha256", JsonOut.Str(ha),
            "publicPolicyZhSha256", JsonOut.Str(hb),
            "publicPolicyEnSha256", JsonOut.Str(hc),
            "datasetVersion", JsonOut.Str(dataset),
            "dlcs", JsonOut.Array(dlcs),
            "units", "[" + unit + "]",
            "divisions", JsonOut.Array(divisions),
            "ammunition", "[]",
            "missiles", "[]");
        string codecDoc = JsonOut.Obj(
            "schemaVersion", JsonOut.Str("1.1.0"),
            "audience", JsonOut.Str("public"),
            "policyVersion", JsonOut.Str("public-visibility-policy-v1"),
            "publicPolicyJsonSha256", JsonOut.Str(ha),
            "publicPolicyZhSha256", JsonOut.Str(hb),
            "publicPolicyEnSha256", JsonOut.Str(hc),
            "datasetVersion", JsonOut.Str(dataset),
            "specialCodes", JsonOut.Obj(
                "divisionCodeOffset", JsonOut.Num(0),
                "unitCodeOffset", JsonOut.Num(1),
                "noTransportCode", JsonOut.Num(0)),
            "divisions", JsonOut.Array(mapDivisions),
            "units", "[{\"code\":1,\"unitId\":\"Unit_Modal_Alpha\"}]");
        UTF8Encoding utf8 = new UTF8Encoding(false);
        byte[] unitsBytes = utf8.GetBytes(unitsDoc);
        byte[] codecBytes = utf8.GetBytes(codecDoc);
        string counts = JsonOut.Obj(
            "releasedDivisionCount", JsonOut.Num(79),
            "divisionCount", JsonOut.Num(79),
            "releasedDlcCount", JsonOut.Num(16),
            "dlcCount", JsonOut.Num(16),
            "unitCount", JsonOut.Num(1),
            "weaponMountCount", JsonOut.Num(0),
            "ammunitionCount", JsonOut.Num(0),
            "missileCount", JsonOut.Num(0));
        string files = JsonOut.Array(new List<string>
        {
            JsonOut.Obj("path", JsonOut.Str("codec-map.json"), "sizeBytes", JsonOut.Num(codecBytes.Length),
                "sha256", JsonOut.Str(TextAndHash.Sha256Hex(codecBytes))),
            JsonOut.Obj("path", JsonOut.Str("units.json"), "sizeBytes", JsonOut.Num(unitsBytes.Length),
                "sha256", JsonOut.Str(TextAndHash.Sha256Hex(unitsBytes)))
        });
        string manifest = JsonOut.Obj(
            "schemaVersion", JsonOut.Str("1.1.0"),
            "audience", JsonOut.Str("public"),
            "policyVersion", JsonOut.Str("public-visibility-policy-v1"),
            "publicPolicyJsonSha256", JsonOut.Str(ha),
            "publicPolicyZhSha256", JsonOut.Str(hb),
            "publicPolicyEnSha256", JsonOut.Str(hc),
            "datasetVersion", JsonOut.Str(dataset),
            "counts", counts,
            "files", files);
        File.WriteAllText(Path.Combine(dir, "units.json"), unitsDoc, utf8);
        File.WriteAllText(Path.Combine(dir, "codec-map.json"), codecDoc, utf8);
        File.WriteAllText(Path.Combine(dir, "manifest.json"), manifest, utf8);
    }

    private void RunPositiveCases()
    {
        // Legal 8-bit frames of both parities must decode and canonically re-encode.
        bool sawOdd = false, sawEven = false, parityOk = true;
        string parityDetail = "";
        for (int dc = 0; dc < 512 && !(sawOdd && sawEven); dc++)
        {
            string code = RawDeck(dc, CardList(1, 1, 0));
            try
            {
                BitDeck deck = StrictBitCodec.DecodeBitstream(code);
                string reencoded = StrictBitCodec.EncodeBitstream(deck, deck.UnitBits);
                if (reencoded != code) { parityOk = false; parityDetail = "reencode mismatch at dc=" + dc; break; }
                int len = Convert.FromBase64String(code).Length;
                if ((len & 1) == 1) sawOdd = true; else sawEven = true;
            }
            catch (Exception ex)
            {
                parityOk = false; parityDetail = ex.GetType().Name + " at dc=" + dc; break;
            }
        }
        Positive(parityOk && sawOdd && sawEven, "legal_odd_and_even_byte_roundtrip",
            "odd=" + sawOdd + " even=" + sawEven + " " + parityDetail);

        DivisionRule chosenDiv = null;
        int[] chosenCard = null;
        foreach (DivisionRule div in service.Policy.Divisions.Values)
        {
            foreach (PoolRule rule in div.PoolByUnit.Values)
            {
                int[] candidate = LegalCardFor(rule);
                if (candidate == null) continue;
                if (candidate[1] <= 4095 && candidate[2] <= 4095)
                {
                    chosenDiv = div;
                    chosenCard = candidate;
                    break;
                }
            }
            if (chosenDiv != null) break;
        }
        Positive(chosenDiv != null, "legal_low_id_public_card_found", "no legal low-ID pool rule");
        if (chosenDiv != null)
        {
            int dc = service.Policy.DivisionCodeById[chosenDiv.DivisionId];
            int[] widths = { 12, 13, 14, 16, 24 };
            for (int i = 0; i < widths.Length; i++)
            {
                int width = widths[i];
                BitDeck deck = new BitDeck();
                deck.DivisionCode = dc;
                deck.NumberCards = 1;
                deck.XpBits = Math.Max(1, StrictBitCodec.BitLen((uint)chosenCard[0]));
                deck.UnitBits = width;
                BitCard card = new BitCard();
                card.Vet = chosenCard[0]; card.UnitCode = chosenCard[1]; card.TransportCode = chosenCard[2];
                deck.Cards.Add(card);
                try
                {
                    string code = StrictBitCodec.EncodeBitstream(deck, width);
                    DeckDto dto = service.Decode(code);
                    string reencoded = StrictBitCodec.EncodeBitstream(StrictBitCodec.ToBitDeck(dto), width);
                    bool ok = dto.UnitBits == width && dto.Cards.Count == 1 &&
                        dto.Cards[0].Vet == card.Vet && dto.Cards[0].UnitCode == card.UnitCode &&
                        dto.Cards[0].TransportCode == card.TransportCode && reencoded == code;
                    Positive(ok, "public_decode_accepts_legal_wide_unitBits_" + width,
                        "unitBits=" + dto.UnitBits + " reencode=" + (reencoded == code));
                    if (width == 12 && ok)
                    {
                        object dtoNode = JsonCodec.Parse(dto.ToJson());
                        string upgraded = service.Encode(dtoNode);
                        DeckDto upgradedDto = service.Decode(upgraded);
                        bool upgradeOk = upgradedDto.UnitBits == service.Policy.DefaultUnitBits &&
                            service.Policy.DefaultUnitBits == 13 && upgradedDto.Cards.Count == 1 &&
                            upgradedDto.Cards[0].UnitCode == card.UnitCode &&
                            upgradedDto.Cards[0].TransportCode == card.TransportCode &&
                            String.Equals(upgraded, StrictBitCodec.EncodeBitstream(deck, 13), StringComparison.Ordinal);
                        Positive(upgradeOk, "historical_12bit_decode_dto_reencodes_to_global_13bit",
                            "upgradedUnitBits=" + upgradedDto.UnitBits + " default=" + service.Policy.DefaultUnitBits);
                    }
                }
                catch (Exception ex)
                {
                    Positive(false, "public_decode_accepts_legal_wide_unitBits_" + width,
                        ex.GetType().Name + (ex is CodecFailure ? "/" + ((CodecFailure)ex).Reason : ""));
                }
            }
        }

        int highUnitCode = 0;
        foreach (int code in service.Policy.UnitByCode.Keys) if (code > 4095) { highUnitCode = code; break; }
        Positive(highUnitCode > 4095, "public_high_id_unit_above_4095_present", "no mapped unit > 4095");
        if (highUnitCode > 4095)
        {
            BitDeck high = new BitDeck();
            high.DivisionCode = 0;
            high.NumberCards = 1;
            high.XpBits = 1;
            high.UnitBits = 12;
            BitCard c = new BitCard();
            c.Vet = 0; c.UnitCode = highUnitCode; c.TransportCode = 0;
            high.Cards.Add(c);
            string got = "ACCEPTED";
            bool rejected = false;
            try { StrictBitCodec.EncodeBitstream(high, 12); }
            catch (CodecFailure failure)
            {
                rejected = failure.Code == DeckCodecConstants.Invalid && failure.Reason == "BIT_WIDTH_INVALID";
                got = failure.Code + "/" + failure.Reason;
            }
            Positive(rejected, "pure_encode_rejects_unitBits_narrower_than_BitLen_maxUnit", got);
        }
    }

    private List<int[]> ExpandAvailable(SlotRule slot, int maxNeeded)
    {
        List<int[]> result = new List<int[]>();
        foreach (PoolRule rule in slot.Pool)
        {
            int[] baseCard = LegalCardFor(rule);
            if (baseCard == null) continue;
            int maxCopies = rule.MaxCards.HasValue ? rule.MaxCards.Value : maxNeeded;
            int copies = Math.Min(Math.Min(maxCopies, maxNeeded), 200);
            for (int i = 0; i < copies; i++) result.Add(new int[] { baseCard[0], baseCard[1], baseCard[2] });
        }
        return result;
    }

    private void RunSyntheticBoundaries()
    {
        int[][] one = CardList(0, 1, 0);
        for (int bits = 1; bits <= 8; bits++)
        {
            int vet = bits == 1 ? 1 : (1 << (bits - 1));
            int[][] cards = CardList(vet, 1, 0);
            string code = RawDeck(0, cards);
            int expectedBits = bits;
            ExpectBitBoundary("xpBits_" + bits + "_structural", code, delegate(BitDeck d)
            {
                if (d.XpBits != expectedBits || d.Cards[0].Vet != vet) return "unexpected xp width/value";
                return null;
            });
        }
        string nOne = RawDeck(0, one);
        ExpectBitBoundary("numberCards_1_min", nOne, delegate(BitDeck d)
        {
            return d.NumberCards == 1 && d.Cards.Count == 1 ? null : "min count mismatch";
        });
        int[][] many = new int[200][];
        for (int i = 0; i < 200; i++) many[i] = new int[] { 0, 1, 0 };
        string n200 = RawDeck(0, many);
        ExpectBitBoundary("numberCards_200_max", n200, delegate(BitDeck d)
        {
            return d.NumberCards == 200 && d.Cards.Count == 200 ? null : "max count mismatch";
        });
        int[][] maxUnit = CardList(0, 0xFFFFFF, 0);
        string maxUnitCode = RawDeck(0, maxUnit);
        ExpectBitBoundary("unitBits_24_max_unitcode", maxUnitCode, delegate(BitDeck d)
        {
            return d.UnitBits == 24 && d.Cards[0].UnitCode == 0xFFFFFF ? null : "max unit width mismatch";
        });
        int[][] splitMin = CardList(0, 0xFFF, 0);
        ExpectBitBoundary("unitBits_12_lower_boundary", RawDeck(0, splitMin), delegate(BitDeck d)
        {
            return d.UnitBits == 12 && d.Cards[0].UnitCode == 0xFFF ? null : "min unit width mismatch";
        });
        int[][] combined = new int[200][];
        for (int i = 0; i < 200; i++) combined[i] = new int[] { 255, 0xFFFFFF, 0x800000 };
        string extreme = RawDeck(0, combined);
        ExpectBitBoundary("combined_xp8_unit24_n200_transport24", extreme, delegate(BitDeck d)
        {
            if (d.XpBits != 8 || d.UnitBits != 24 || d.NumberCards != 200) return "extreme header mismatch";
            if (d.Cards[0].Vet != 255 || d.Cards[0].UnitCode != 0xFFFFFF || d.Cards[0].TransportCode != 0x800000)
                return "extreme card mismatch";
            if (codeLength(extreme) > 1880) return "extreme exceeds contract maximum";
            return null;
        });
    }

    private static int codeLength(string code) { return code.Length; }

    public string BuildReport(string realSourcePath, out bool allPass)
    {
        string realStatus = "NOT_RUN";
        string realBit = "FAIL";
        string realRound = "FAIL";
        string realSemantic = "FAIL";
        string realReason = "";
        string sample = "";
        int realCards = 0;
        int realXpBits = 0;
        int realUnitBits = 0;
        string realDivisionId = null;
        bool realOk = false;
        try
        {
            string source = File.ReadAllText(realSourcePath, new UTF8Encoding(false, true));
            MatchCollection matches = Regex.Matches(source, "string fixture = \"(Fh[A-Za-z0-9+/=]+)\"");
            if (matches.Count >= 1)
            {
                sample = matches[0].Groups[1].Value;
                try
                {
                    BitDeck d = StrictBitCodec.DecodeBitstream(sample);
                    realBit = "PASS";
                    realCards = d.NumberCards;
                    realXpBits = d.XpBits;
                    realUnitBits = d.UnitBits;
                    realRound = StrictBitCodec.EncodeBitstream(d, d.UnitBits) == sample ? "PASS" : "FAIL";
                    try
                    {
                        DeckDto dto = service.Decode(sample);
                        realSemantic = "PASS";
                        realDivisionId = dto.DivisionId;
                        realStatus = "SAME_VERSION_PUBLIC_VALID";
                    }
                    catch (CodecFailure cf)
                    {
                        realSemantic = "DIFFERENCE";
                        realReason = cf.Code + "/" + cf.Reason;
                        realStatus = "CROSS_VERSION_DIFFERENCE_RECORDED";
                    }
                    realOk = realRound == "PASS" && realSemantic == "PASS" && d.NumberCards == 35;
                }
                catch (CodecFailure cf)
                {
                    realReason = cf.Code + "/" + cf.Reason;
                }
            }
            else realReason = "SAMPLE_NOT_FOUND";
        }
        catch (Exception) { realReason = "SOURCE_READ_FAILED"; }

        bool negAll = true;
        int negCases = 0;
        int negPass = 0;
        foreach (KeyValuePair<string, int> kv in totals)
        {
            negCases += kv.Value;
            negPass += passed[kv.Key];
            if (passed[kv.Key] != kv.Value) negAll = false;
        }
        // Class 12 and class 1-11 count excludes syntheticBoundary (stored separately below).
        int boundaryTotal = syntheticTotal;
        int boundaryPass = syntheticPassed;
        if (boundaryPass != boundaryTotal) negAll = false;
        bool syntheticAll = boundaryPass == boundaryTotal && boundaryTotal > 0;
        bool positiveAll = positiveTotal > 0 && positivePassed == positiveTotal;
        allPass = negAll && syntheticAll && positiveAll && realOk;

        List<string> classJson = new List<string>();
        for (int num = 1; num <= 12; num++)
        {
            string id = num.ToString(CultureInfo.InvariantCulture) + "_";
            string key = null;
            foreach (string k in totals.Keys) if (k.StartsWith(id, StringComparison.Ordinal)) { key = k; break; }
            if (key != null)
            {
                classJson.Add(JsonOut.Obj(
                    "class", JsonOut.Num(num), "id", JsonOut.Str(key),
                    "cases", JsonOut.Num(totals[key]), "passed", JsonOut.Num(passed[key]),
                    "pass", passed[key] == totals[key] ? "true" : "false"));
            }
        }
        List<string> failJson = new List<string>();
        for (int i = 0; i < failures.Count; i++) failJson.Add(JsonOut.Str(failures[i]));
        string real = JsonOut.Obj(
            "source", JsonOut.Str("dev/src/Program.cs"),
            "status", JsonOut.Str(realStatus),
            "sampleLength", JsonOut.Num(sample.Length),
            "bitstream", JsonOut.Str(realBit),
            "roundTrip", JsonOut.Str(realRound),
            "publicSemantic", JsonOut.Str(realSemantic),
            "semanticDifference", JsonOut.Str(realReason),
            "cards", JsonOut.Num(realCards),
            "xpBits", JsonOut.Num(realXpBits),
            "unitBits", JsonOut.Num(realUnitBits),
            "divisionId", realDivisionId == null ? "null" : JsonOut.Str(realDivisionId));
        return JsonOut.Obj(
            "suite", JsonOut.Str("w106b-engine-selftest"),
            "datasetVersion", JsonOut.Str(service.Policy.DatasetVersion),
            "publicPolicyJsonSha256", JsonOut.Str(service.Policy.JsonSha),
            "publicPolicyZhSha256", JsonOut.Str(service.Policy.ZhSha),
            "publicPolicyEnSha256", JsonOut.Str(service.Policy.EnSha),
            "maxGlobalUnitCode", JsonOut.Num(service.Policy.MaxGlobalUnitCode),
            "defaultUnitBits", JsonOut.Num(service.Policy.DefaultUnitBits),
            "negativeClassCount", JsonOut.Num(12),
            "negativeCases", JsonOut.Num(negCases),
            "negativePassed", JsonOut.Num(negPass),
            "negativeAllPass", negAll ? "true" : "false",
            "classes", JsonOut.Array(classJson),
            "syntheticBoundaryCases", JsonOut.Num(boundaryTotal),
            "syntheticBoundaryPassed", JsonOut.Num(boundaryPass),
            "syntheticAllPass", syntheticAll ? "true" : "false",
            "positiveChecks", JsonOut.Num(positiveTotal),
            "positivePassed", JsonOut.Num(positivePassed),
            "positiveAllPass", positiveAll ? "true" : "false",
            "real35", real,
            "failures", JsonOut.Array(failJson),
            "allPass", allPass ? "true" : "false");
    }

    public string BuildParityPositiveFixture(string realSourcePath)
    {
        string source = File.ReadAllText(realSourcePath, new UTF8Encoding(false, true));
        Match m = Regex.Match(source, "string fixture = \"(Fh[A-Za-z0-9+/=]+)\"");
        string sample = m.Groups[1].Value;
        DeckDto dto = service.Decode(sample);
        string c = JsonOut.Obj(
            "caseId", JsonOut.Str("selftest-real35-from-program-cs"),
            "tags", JsonOut.Array(new List<string> { JsonOut.Str("selftest:not-golden-real-set"), JsonOut.Str("source:dev-src-program-cs") }),
            "divisionId", JsonOut.Str(dto.DivisionId),
            "code", JsonOut.Str(sample),
            "expected", dto.ToJson());
        return JsonOut.Obj(
            "fixtureKind", JsonOut.Str("w106a-parity-selftest-not-golden-real-set"),
            "schemaVersion", JsonOut.Str(service.Policy.SchemaVersion),
            "audience", JsonOut.Str("public"),
            "policyVersion", JsonOut.Str("public-visibility-policy-v1"),
            "publicPolicyJsonSha256", JsonOut.Str(service.Policy.JsonSha),
            "publicPolicyZhSha256", JsonOut.Str(service.Policy.ZhSha),
            "publicPolicyEnSha256", JsonOut.Str(service.Policy.EnSha),
            "datasetVersion", JsonOut.Str(service.Policy.DatasetVersion),
            "cases", "[" + c + "]",
            "negativeCases", NegativeFixtureJson(),
            "syntheticBoundaryCases", SyntheticFixtureJson());
    }

    public string NegativeFixtureJson()
    {
        List<string> list = new List<string>();
        for (int i = 0; i < negativeFixture.Count; i++)
        {
            NamedCase c = negativeFixture[i];
            string value;
            if (c.Value is string) value = JsonOut.Str((string)c.Value);
            else if (c.Value == null) value = "null";
            else if (c.Value is bool) value = ((bool)c.Value) ? "true" : "false";
            else if (c.Value is int) value = JsonOut.Num((int)c.Value);
            else value = "[]";
            list.Add(JsonOut.Obj(
                "caseId", JsonOut.Str(c.ClassId + "-" + c.Name),
                "classId", JsonOut.Str(c.ClassId),
                "name", JsonOut.Str(c.Name),
                "value", value,
                "expectedCode", JsonOut.Str(c.ExpectedCode)));
        }
        return JsonOut.Array(list);
    }

    public string SyntheticFixtureJson()
    {
        List<string> list = new List<string>();
        for (int i = 0; i < syntheticFixture.Count; i++)
        {
            SyntheticCase sc = syntheticFixture[i];
            BitDeck d = sc.Deck;
            List<string> cards = new List<string>();
            for (int j = 0; j < d.Cards.Count; j++)
            {
                BitCard c = d.Cards[j];
                cards.Add(JsonOut.Obj(
                    "vet", JsonOut.Num(c.Vet),
                    "unitCode", JsonOut.Num(c.UnitCode),
                    "transportCode", JsonOut.Num(c.TransportCode)));
            }
            string expected = JsonOut.Obj(
                "codeVersion", JsonOut.Num(DeckCodecConstants.CodeVersion),
                "modded", "false",
                "divisionCode", JsonOut.Num(d.DivisionCode),
                "numberCards", JsonOut.Num(d.NumberCards),
                "xpBits", JsonOut.Num(d.XpBits),
                "unitBits", JsonOut.Num(d.UnitBits),
                "cards", JsonOut.Array(cards));
            list.Add(JsonOut.Obj(
                "caseId", JsonOut.Str("synthetic-" + sc.Name),
                "kind", JsonOut.Str("synthetic-boundary-not-real-public-deck"),
                "name", JsonOut.Str(sc.Name),
                "code", JsonOut.Str(sc.Code),
                "expectedBitDeck", expected));
        }
        return JsonOut.Array(list);
    }
}

internal static class DeckCodecTestsMain
{
    public static int Main(string[] args)
    {
        string bundle = null, reportPath = null, realSource = null, parityPath = null;
        try
        {
            for (int i = 0; i < args.Length; i += 2)
            {
                if (i + 1 >= args.Length) return 2;
                if (args[i] == "--bundle") bundle = args[i + 1];
                else if (args[i] == "--report") reportPath = args[i + 1];
                else if (args[i] == "--real-source") realSource = args[i + 1];
                else if (args[i] == "--parity-fixture") parityPath = args[i + 1];
                else return 2;
            }
            if (bundle == null || reportPath == null || realSource == null) return 2;
            DeckCodecService service = DeckCodecService.Load(bundle);
            EngineSelfTest suite = new EngineSelfTest(service);
            suite.RunAll(realSource, Path.GetDirectoryName(Path.GetFullPath(reportPath)));
            bool allPass;
            string report = suite.BuildReport(realSource, out allPass);
            string finalReport = JsonOut.Obj("ok", allPass ? "true" : "false", "data", report);
            Write(reportPath, finalReport);
            if (parityPath != null) Write(parityPath, suite.BuildParityPositiveFixture(realSource));
            Console.Out.WriteLine(JsonOut.Obj(
                "allPass", allPass ? "true" : "false",
                "reportWritten", "true",
                "negativeCases", Extract(report, "\"negativeCases\":", ','),
                "negativePassed", Extract(report, "\"negativePassed\":", ','),
                "syntheticBoundaryCases", Extract(report, "\"syntheticBoundaryCases\":", ','),
                "syntheticBoundaryPassed", Extract(report, "\"syntheticBoundaryPassed\":", ',')));
            return allPass ? 0 : 1;
        }
        catch (CodecFailure failure)
        {
            Console.Error.WriteLine(JsonOut.Error(failure));
            return 1;
        }
        catch (Exception)
        {
            CodecFailure safe = CodecFailure.Policy("INTERNAL_FAIL_CLOSED");
            Console.Error.WriteLine(JsonOut.Error(safe));
            return 1;
        }
    }

    private static string Extract(string text, string prefix, char terminator)
    {
        int i = text.IndexOf(prefix, StringComparison.Ordinal);
        if (i < 0) return "0";
        i += prefix.Length;
        int j = text.IndexOf(terminator, i);
        return j < 0 ? "0" : text.Substring(i, j - i);
    }

    private static void Write(string path, string text)
    {
        string full = Path.GetFullPath(path);
        string parent = Path.GetDirectoryName(full);
        if (!String.IsNullOrEmpty(parent) && !Directory.Exists(parent)) Directory.CreateDirectory(parent);
        File.WriteAllText(full, text + "\n", new UTF8Encoding(false));
    }
}
