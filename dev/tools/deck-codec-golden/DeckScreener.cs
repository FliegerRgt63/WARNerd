using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

internal sealed class ScreenRecord
{
    public string Code;
    public string SourceRef;
    public string SourceRecordSha256;
}

internal sealed class AcceptedDeck
{
    public string Code;
    public DeckDto Dto;
    public ScreenRecord Record;
}

internal sealed class ScreenResult
{
    public string ReportJson;
    public string CandidatesJson;
    public int Accepted;
    public int Rejected;
    public int GoldenCases;
    public bool AllGatesPass;
}

internal static class DeckScreener
{
    private const int MaxInputBytes = 16 * 1024 * 1024;
    private static readonly string[] CodeKeys = { "code", "deckCode", "deck_code" };

    public static ScreenResult Screen(DeckCodecService service, string inputPath, string sourceRefOverride)
    {
        if (String.IsNullOrEmpty(inputPath)) throw CodecFailure.Invalid("MANIFEST_INVALID");
        byte[] rawBytes;
        try
        {
            if (inputPath == "-")
            {
                using (Stream stdin = Console.OpenStandardInput())
                using (MemoryStream ms = new MemoryStream())
                {
                    byte[] buffer = new byte[8192];
                    int read;
                    while ((read = stdin.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        if (ms.Length + read > MaxInputBytes) throw CodecFailure.Invalid("MANIFEST_TOO_LARGE");
                        ms.Write(buffer, 0, read);
                    }
                    rawBytes = ms.ToArray();
                }
            }
            else
            {
                FileInfo info = new FileInfo(inputPath);
                if (!info.Exists || info.Length > MaxInputBytes) throw CodecFailure.Invalid("MANIFEST_INVALID");
                rawBytes = File.ReadAllBytes(inputPath);
            }
        }
        catch (CodecFailure) { throw; }
        catch (Exception) { throw CodecFailure.Invalid("MANIFEST_INVALID"); }
        string text;
        try
        {
            if (rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF)
            {
                text = new UTF8Encoding(false, true).GetString(rawBytes, 3, rawBytes.Length - 3);
            }
            else text = new UTF8Encoding(false, true).GetString(rawBytes);
        }
        catch (Exception) { throw CodecFailure.Invalid("MANIFEST_INVALID"); }
        if (String.IsNullOrEmpty(sourceRefOverride)) sourceRefOverride = null;
        if (sourceRefOverride != null && !IsSafeSourceRef(sourceRefOverride))
            throw CodecFailure.Invalid("MANIFEST_INVALID");

        List<ScreenRecord> records = ExtractRecords(text, sourceRefOverride);
        Dictionary<string, int> byCode = new Dictionary<string, int>(StringComparer.Ordinal);
        Dictionary<string, int> byReason = new Dictionary<string, int>(StringComparer.Ordinal);
        List<AcceptedDeck> accepted = new List<AcceptedDeck>();
        HashSet<string> seenCodes = new HashSet<string>(StringComparer.Ordinal);
        HashSet<string> seenStructures = new HashSet<string>(StringComparer.Ordinal);
        int duplicateCode = 0;
        int duplicateStructure = 0;
        int rejected = 0;
        int missingProvenance = 0;
        int invalidProvenance = 0;
        for (int i = 0; i < records.Count; i++)
        {
            ScreenRecord record = records[i];
            DeckDto dto;
            try
            {
                dto = service.Decode(record.Code);
            }
            catch (CodecFailure failure)
            {
                rejected++;
                Increment(byCode, failure.Code);
                Increment(byReason, failure.Reason);
                continue;
            }
            string cleaned = StripAsciiWhitespace(record.Code);
            string structure = StructureKey(dto);
            if (seenCodes.Contains(cleaned))
            {
                duplicateCode++;
                if (seenStructures.Contains(structure)) duplicateStructure++;
                continue;
            }
            if (seenStructures.Contains(structure))
            {
                duplicateStructure++;
                seenCodes.Add(cleaned);
                continue;
            }
            seenCodes.Add(cleaned);
            seenStructures.Add(structure);
            string normalizedRef = record.SourceRef;
            if (normalizedRef != null && !IsSafeSourceRef(normalizedRef)) normalizedRef = null;
            record.SourceRef = normalizedRef;
            if (normalizedRef == null)
            {
                missingProvenance++;
                record.SourceRecordSha256 = null;
            }
            else if (record.SourceRecordSha256 == null)
            {
                record.SourceRecordSha256 = TextAndHash.Sha256Hex(new UTF8Encoding(false).GetBytes(record.Code));
            }
            else if (!TextAndHash.IsSha256(record.SourceRecordSha256))
            {
                invalidProvenance++;
                record.SourceRecordSha256 = null;
            }
            accepted.Add(new AcceptedDeck { Code = cleaned, Dto = dto, Record = record });
        }

        // Compute every diversity input from the final deduplicated public-decodable set.
        HashSet<string> divisions = new HashSet<string>(StringComparer.Ordinal);
        HashSet<string> countries = new HashSet<string>(StringComparer.Ordinal);
        HashSet<string> coalitions = new HashSet<string>(StringComparer.Ordinal);
        HashSet<int> vets = new HashSet<int>();
        int allNoTransport = 0, anyTransport = 0, allTransport = 0, mixedTransport = 0;
        int airborneTransport = 0, fobDecks = 0, multiVet = 0, wideUnitBits = 0, nearFull = 0;
        int maxUnitBits = 0;
        int bestUsedAP = 0, bestMaxAP = 1;
        List<string> caseJson = new List<string>();
        for (int i = 0; i < accepted.Count; i++)
        {
            AcceptedDeck a = accepted[i];
            DeckDto d = a.Dto;
            DivisionRule div = service.Policy.Divisions[d.DivisionId];
            divisions.Add(d.DivisionId);
            if (!String.IsNullOrEmpty(div.Country)) countries.Add(div.Country);
            coalitions.Add(div.Coalition);
            int no = 0, yes = 0;
            bool air = false, fob = false;
            HashSet<int> deckVets = new HashSet<int>();
            for (int c = 0; c < d.Cards.Count; c++)
            {
                DeckCardDto card = d.Cards[c];
                vets.Add(card.Vet);
                deckVets.Add(card.Vet);
                if (card.TransportCode == 0) no++;
                else
                {
                    yes++;
                    UnitRule tr = service.Policy.Units[card.TransportId];
                    if (tr.Slot == "Helis" || tr.Specialties.Contains("_airlift")) air = true;
                }
                UnitRule ur = service.Policy.Units[card.UnitId];
                if (ur.IsBuilding) fob = true;
            }
            if (yes == 0) allNoTransport++;
            if (yes > 0) anyTransport++;
            if (no == 0) allTransport++;
            if (yes > 0 && no > 0) mixedTransport++;
            if (air) airborneTransport++;
            if (fob) fobDecks++;
            if (deckVets.Count >= 2) multiVet++;
            if (d.UnitBits >= 13) wideUnitBits++;
            if (d.UnitBits > maxUnitBits) maxUnitBits = d.UnitBits;
            int usedAP;
            service.Policy.ValidateSemantics(d, out usedAP);
            if ((long)usedAP * bestMaxAP > (long)bestUsedAP * div.MaxAP)
            {
                bestUsedAP = usedAP;
                bestMaxAP = div.MaxAP;
            }
            if ((long)usedAP * 10 >= (long)div.MaxAP * 9) nearFull++;
            if (a.Record.SourceRef != null && a.Record.SourceRecordSha256 != null)
            {
                List<string> tags = BuildTags(d, service.Policy, air, fob, deckVets.Count >= 2, usedAP);
                string provenance = JsonOut.Obj(
                    "kind", JsonOut.Str("published-public-deck"),
                    "sourceRef", JsonOut.Str(a.Record.SourceRef),
                    "sourceRecordSha256", JsonOut.Str(a.Record.SourceRecordSha256));
                string caseId = "public-" + TextAndHash.Sha256Hex(new UTF8Encoding(false).GetBytes(
                    a.Record.SourceRecordSha256 + "\n" + a.Code));
                caseJson.Add(JsonOut.Obj(
                    "caseId", JsonOut.Str(caseId),
                    "provenance", provenance,
                    "tags", JsonOut.Array(tags),
                    "divisionId", JsonOut.Str(d.DivisionId),
                    "code", JsonOut.Str(a.Code),
                    "expected", d.ToJson()));
            }
        }
        int dedup = accepted.Count;
        bool gateDecks = dedup >= 50;
        bool gateDivisions = divisions.Count >= 10;
        bool gateCountries = countries.Count >= 5;
        bool gateCoalitions = coalitions.Contains("NATO") && coalitions.Contains("PACT");
        bool gateTransport = allNoTransport >= 1 && anyTransport >= 1 && mixedTransport >= 1 && airborneTransport >= 1;
        bool gateVets = multiVet >= 1 && vets.Count >= 3;
        bool gateBounds = wideUnitBits >= 1 && nearFull >= 1;
        bool allGreen = gateDecks && gateDivisions && gateCountries && gateCoalitions &&
            gateTransport && gateVets && gateBounds;
        List<string> gaps = new List<string>();
        if (!gateDecks) gaps.Add("deduplicatedDecks " + dedup + " < 50");
        if (!gateDivisions) gaps.Add("distinctDivisions " + divisions.Count + " < 10");
        if (!gateCountries) gaps.Add("distinctCountries " + countries.Count + " < 5");
        if (!gateCoalitions) gaps.Add("coalitions must cover NATO and PACT");
        if (allNoTransport < 1) gaps.Add("missing all-no-transport deck");
        if (anyTransport < 1) gaps.Add("missing transport deck");
        if (mixedTransport < 1) gaps.Add("missing mixed-transport deck");
        if (airborneTransport < 1) gaps.Add("missing airborne-transport deck");
        if (multiVet < 1) gaps.Add("missing deck with >=2 vet tiers");
        if (vets.Count < 3) gaps.Add("distinctVets " + vets.Count + " < 3");
        if (wideUnitBits < 1) gaps.Add("missing real unitBits>=13 deck");
        if (nearFull < 1) gaps.Add("missing nearFull>=0.9 AP deck");
        if (fobDecks < 1) gaps.Add("advisory: no FOB deck");

        List<string> gateJson = new List<string>();
        gateJson.Add(Gate("deduplicatedDecks", gateDecks, dedup, ">=50"));
        gateJson.Add(Gate("distinctDivisions", gateDivisions, divisions.Count, ">=10"));
        gateJson.Add(Gate("distinctCountries", gateCountries, countries.Count, ">=5"));
        gateJson.Add(Gate("coalitionCoverage", gateCoalitions,
            (coalitions.Contains("NATO") ? 1 : 0) + (coalitions.Contains("PACT") ? 1 : 0), "NATO and PACT"));
        gateJson.Add(Gate("transportDiversity", gateTransport,
            allNoTransport + anyTransport + mixedTransport + airborneTransport, "allNo/any/mixed/airborne >=1"));
        gateJson.Add(Gate("veteranDiversity", gateVets, multiVet + vets.Count, "multiVet>=1 and distinctVets>=3"));
        gateJson.Add(Gate("widthAndAP", gateBounds, wideUnitBits + nearFull, "unitBits>=13>=1 and nearFull>=1"));

        List<int> vetList = new List<int>(vets);
        vetList.Sort();
        List<string> vetRaw = new List<string>();
        for (int i = 0; i < vetList.Count; i++) vetRaw.Add(JsonOut.Num(vetList[i]));

        List<string> codeCounts = SortedCountObject(byCode);
        List<string> reasonCounts = SortedCountObject(byReason);
        List<string> gapRaw = new List<string>();
        for (int i = 0; i < gaps.Count; i++) gapRaw.Add(JsonOut.Str(gaps[i]));

        string rejection = JsonOut.Obj(
            "total", JsonOut.Num(rejected),
            "byCode", JsonOut.RawObject(codeCounts),
            "byReason", JsonOut.RawObject(reasonCounts));
        string metrics = JsonOut.Obj(
            "deduplicatedDecks", JsonOut.Num(dedup),
            "distinctDivisions", JsonOut.Num(divisions.Count),
            "distinctCountries", JsonOut.Num(countries.Count),
            "coalitions", JsonOut.Obj(
                "NATO", coalitions.Contains("NATO") ? "true" : "false",
                "PACT", coalitions.Contains("PACT") ? "true" : "false",
                "UNKNOWN", coalitions.Contains("UNKNOWN") ? "true" : "false",
                "count", JsonOut.Num(coalitions.Count)),
            "transport", JsonOut.Obj(
                "allNoTransport", JsonOut.Num(allNoTransport),
                "anyTransport", JsonOut.Num(anyTransport),
                "allTransport", JsonOut.Num(allTransport),
                "mixedTransport", JsonOut.Num(mixedTransport),
                "airborneTransport", JsonOut.Num(airborneTransport),
                "fobDecks", JsonOut.Num(fobDecks)),
            "veteran", JsonOut.Obj(
                "multiVetDecks", JsonOut.Num(multiVet),
                "distinctVetCount", JsonOut.Num(vets.Count),
                "vetTiers", JsonOut.Array(vetRaw)),
            "width", JsonOut.Obj(
                "unitBitsAtLeast13", JsonOut.Num(wideUnitBits),
                "maxUnitBits", JsonOut.Num(maxUnitBits)),
            "ap", JsonOut.Obj(
                "nearFullDecks", JsonOut.Num(nearFull),
                "bestUsedAP", JsonOut.Num(bestUsedAP),
                "bestMaxAP", JsonOut.Num(bestMaxAP)));
        string report = JsonOut.Obj(
            "schemaVersion", JsonOut.Str(service.Policy.SchemaVersion),
            "audience", JsonOut.Str("public"),
            "policyVersion", JsonOut.Str("public-visibility-policy-v1"),
            "publicPolicyJsonSha256", JsonOut.Str(service.Policy.JsonSha),
            "publicPolicyZhSha256", JsonOut.Str(service.Policy.ZhSha),
            "publicPolicyEnSha256", JsonOut.Str(service.Policy.EnSha),
            "datasetVersion", JsonOut.Str(service.Policy.DatasetVersion),
            "sourceRecords", JsonOut.Num(records.Count),
            "accepted", JsonOut.Num(accepted.Count),
            "rejected", JsonOut.Num(rejected),
            "dedupe", JsonOut.Obj(
                "duplicateCode", JsonOut.Num(duplicateCode),
                "duplicateStructure", JsonOut.Num(duplicateStructure)),
            "provenance", JsonOut.Obj(
                "goldenCases", JsonOut.Num(caseJson.Count),
                "missing", JsonOut.Num(missingProvenance),
                "invalidHash", JsonOut.Num(invalidProvenance)),
            "gates", JsonOut.Array(gateJson),
            "metrics", metrics,
            "gaps", JsonOut.Array(gapRaw),
            "rejections", rejection,
            "allGatesPass", allGreen ? "true" : "false");
        string candidates = JsonOut.Obj(
            "schemaVersion", JsonOut.Str(service.Policy.SchemaVersion),
            "audience", JsonOut.Str("public"),
            "policyVersion", JsonOut.Str("public-visibility-policy-v1"),
            "publicPolicyJsonSha256", JsonOut.Str(service.Policy.JsonSha),
            "publicPolicyZhSha256", JsonOut.Str(service.Policy.ZhSha),
            "publicPolicyEnSha256", JsonOut.Str(service.Policy.EnSha),
            "datasetVersion", JsonOut.Str(service.Policy.DatasetVersion),
            "cases", JsonOut.Array(caseJson));
        ScreenResult result = new ScreenResult();
        result.ReportJson = report;
        result.CandidatesJson = candidates;
        result.Accepted = accepted.Count;
        result.Rejected = rejected;
        result.GoldenCases = caseJson.Count;
        result.AllGatesPass = allGreen;
        return result;
    }

    private static string Gate(string id, bool pass, int actual, string required)
    {
        return JsonOut.Obj("id", JsonOut.Str(id), "pass", pass ? "true" : "false",
            "actual", JsonOut.Num(actual), "required", JsonOut.Str(required));
    }

    private static List<string> SortedCountObject(Dictionary<string, int> counts)
    {
        List<string> keys = new List<string>(counts.Keys);
        keys.Sort(StringComparer.Ordinal);
        List<string> result = new List<string>();
        for (int i = 0; i < keys.Count; i++) result.Add(JsonOut.Str(keys[i]) + ":" + JsonOut.Num(counts[keys[i]]));
        return result;
    }

    private static List<string> BuildTags(DeckDto d, PublicCodecPolicy policy, bool air, bool fob, bool multi, int usedAP)
    {
        DivisionRule div = policy.Divisions[d.DivisionId];
        List<string> tags = new List<string>();
        tags.Add("division:" + d.DivisionId);
        tags.Add("coalition:" + div.Coalition);
        HashSet<int> deckVets = new HashSet<int>();
        int no = 0, yes = 0;
        for (int i = 0; i < d.Cards.Count; i++)
        {
            deckVets.Add(d.Cards[i].Vet);
            if (d.Cards[i].TransportCode == 0) no++; else yes++;
        }
        if (yes == 0) tags.Add("transport:none");
        if (yes > 0) tags.Add("transport:any");
        if (no == 0) tags.Add("transport:all");
        if (no > 0 && yes > 0) tags.Add("transport:mixed");
        if (air) tags.Add("transport:airborne");
        if (fob) tags.Add("unit:fob");
        if (multi) tags.Add("vet:multi");
        List<int> vlist = new List<int>(deckVets);
        vlist.Sort();
        for (int i = 0; i < vlist.Count; i++) tags.Add("vet:" + vlist[i].ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (d.UnitBits >= 13) tags.Add("width:unitBits>=13");
        if ((long)usedAP * 10 >= (long)div.MaxAP * 9) tags.Add("ap:nearFull");
        tags.Sort(StringComparer.Ordinal);
        List<string> raw = new List<string>();
        for (int i = 0; i < tags.Count; i++) raw.Add(JsonOut.Str(tags[i]));
        return raw;
    }

    private static void Increment(Dictionary<string, int> map, string key)
    {
        int current;
        map.TryGetValue(key, out current);
        map[key] = current + 1;
    }

    private static string StripAsciiWhitespace(string code)
    {
        StringBuilder sb = new StringBuilder(code.Length);
        for (int i = 0; i < code.Length; i++)
        {
            char c = code[i];
            if (c == ' ' || c == '\t' || c == '\n' || c == '\r') continue;
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static string StructureKey(DeckDto d)
    {
        StringBuilder sb = new StringBuilder();
        sb.Append(d.DivisionId).Append('|').Append(d.NumberCards).Append('|');
        for (int i = 0; i < d.Cards.Count; i++)
        {
            DeckCardDto c = d.Cards[i];
            sb.Append(c.Vet).Append(':').Append(c.UnitId).Append(':')
                .Append(c.TransportId == null ? "~" : c.TransportId).Append(';');
        }
        return sb.ToString();
    }

    private static bool IsSafeSourceRef(string value)
    {
        if (value == null || value.Length < 4 || value.Length > 512) return false;
        if (!Regex.IsMatch(value, "^[A-Za-z][A-Za-z0-9+.-]{1,15}:[^\\s\\\\]+$")) return false;
        if (Regex.IsMatch(value, "^[A-Za-z]:[\\\\/]")) return false; // no local drive paths
        string lower = value.ToLowerInvariant();
        if (lower.StartsWith("file:") || lower.StartsWith("local:")) return false;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c < 0x20 || c == 0x7F) return false;
        }
        return true;
    }

    private static List<ScreenRecord> ExtractRecords(string text, string sourceRefOverride)
    {
        List<ScreenRecord> records = new List<ScreenRecord>();
        object parsed = null;
        bool isJson = false;
        try
        {
            parsed = JsonCodec.Parse(text);
            isJson = true;
        }
        catch (Exception) { isJson = false; }
        if (isJson)
        {
            // A committed golden fixture carries cases[] plus metadata/negative/boundary
            // sections. Re-screening the fixture must audit exactly its real public cases
            // and never treat metadata strings or negative vectors as source records.
            Dictionary<string, object> root = parsed as Dictionary<string, object>;
            if (root != null && root.ContainsKey("cases") &&
                (root.ContainsKey("fixtureKind") || root.ContainsKey("negativeCases")))
            {
                List<object> cases = root["cases"] as List<object>;
                if (cases != null)
                {
                    WalkJson(cases, records, null, null, sourceRefOverride);
                    return records;
                }
            }
            WalkJson(parsed, records, null, null, sourceRefOverride);
            return records;
        }
        string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        Regex token = new Regex("[A-Za-z0-9+/_-]{12,}={0,2}", RegexOptions.CultureInvariant);
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (line.Length == 0) continue;
            bool onlyCodeAlphabet = true;
            int nonWs = 0;
            for (int j = 0; j < line.Length; j++)
            {
                char c = line[j];
                if (c == ' ' || c == '\t' || c == '\n' || c == '\r') continue;
                nonWs++;
                if (!((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') ||
                    (c >= '0' && c <= '9') || c == '+' || c == '/' || c == '=' || c == '-' || c == '_'))
                {
                    onlyCodeAlphabet = false;
                    break;
                }
            }
            if (nonWs == 0) continue;
            if (onlyCodeAlphabet)
            {
                records.Add(new ScreenRecord { Code = line, SourceRef = sourceRefOverride });
            }
            else
            {
                Match match = token.Match(line);
                while (match.Success)
                {
                    records.Add(new ScreenRecord { Code = match.Value, SourceRef = sourceRefOverride });
                    match = match.NextMatch();
                }
            }
        }
        return records;
    }

    private static void WalkJson(object node, List<ScreenRecord> records, string inheritedRef,
        string inheritedSha, string sourceRefOverride)
    {
        Dictionary<string, object> d = node as Dictionary<string, object>;
        if (d != null)
        {
            string codeKey = null;
            for (int k = 0; k < CodeKeys.Length; k++)
            {
                if (d.ContainsKey(CodeKeys[k]))
                {
                    codeKey = CodeKeys[k];
                    break;
                }
            }
            if (codeKey != null)
            {
                string code = d[codeKey] as string;
                if (code != null)
                {
                    ScreenRecord rec = new ScreenRecord();
                    rec.Code = code;
                    rec.SourceRef = sourceRefOverride;
                    if (d.ContainsKey("sourceRef") && d["sourceRef"] is string) rec.SourceRef = (string)d["sourceRef"];
                    if (d.ContainsKey("sourceRecordSha256") && d["sourceRecordSha256"] is string)
                        rec.SourceRecordSha256 = (string)d["sourceRecordSha256"];
                    Dictionary<string, object> prov = d.ContainsKey("provenance") ? d["provenance"] as Dictionary<string, object> : null;
                    if (prov != null && prov.ContainsKey("kind") && prov["kind"] as string == "published-public-deck")
                    {
                        if (prov.ContainsKey("sourceRef") && prov["sourceRef"] is string)
                        {
                            rec.SourceRef = (string)prov["sourceRef"];
                            if (prov.ContainsKey("sourceRecordSha256") && prov["sourceRecordSha256"] is string)
                                rec.SourceRecordSha256 = (string)prov["sourceRecordSha256"];
                        }
                    }
                    records.Add(rec);
                    return;
                }
            }
            foreach (KeyValuePair<string, object> pair in d)
            {
                if (codeKey != null && pair.Key == codeKey) continue;
                if (pair.Key == "provenance" || pair.Key == "sourceRef" || pair.Key == "sourceRecordSha256") continue;
                WalkJson(pair.Value, records, inheritedRef, inheritedSha, sourceRefOverride);
            }
            return;
        }
        List<object> list = node as List<object>;
        if (list != null)
        {
            for (int i = 0; i < list.Count; i++) WalkJson(list[i], records, inheritedRef, inheritedSha, sourceRefOverride);
            return;
        }
        string s = node as string;
        if (s != null)
        {
            records.Add(new ScreenRecord { Code = s, SourceRef = sourceRefOverride });
        }
    }
}
