using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;

internal sealed class DescriptorSource
{
    public string CfgName;
    public string DescriptorSuffix;
    public string DivisionNameToken;
    public int MaxAP;
    public string Country;
    public string CoalitionRaw;
    public string RuleName;
    public string CostMatrix;
}

internal sealed class RuleUnitSource
{
    public string UnitId;
    public int? MaxCards;
    public long BaseQuantity;
    public bool WithoutTransport;
    public List<double> XpMultipliers = new List<double>();
    public List<string> TransportIds = new List<string>();
}

internal sealed class DivRuleSource
{
    public string Name;
    public List<RuleUnitSource> Units = new List<RuleUnitSource>();
}

internal sealed class DeckData
{
    public Dictionary<string, DescriptorSource> DescriptorsByCfg = new Dictionary<string, DescriptorSource>(StringComparer.Ordinal);
    public Dictionary<string, DivRuleSource> Rules = new Dictionary<string, DivRuleSource>(StringComparer.Ordinal);
    public Dictionary<string, Dictionary<string, List<long>>> Costs = new Dictionary<string, Dictionary<string, List<long>>>(StringComparer.Ordinal);
    public Dictionary<string, int> DivisionNameToCode = new Dictionary<string, int>(StringComparer.Ordinal);
    public Dictionary<string, int> UnitNameToCode = new Dictionary<string, int>(StringComparer.Ordinal);
    public Dictionary<string, SourceUnit> Buildings = new Dictionary<string, SourceUnit>(StringComparer.Ordinal);
}

internal static class PublicDeckLoader
{
    const int MaxNdfBytes = 32 * 1024 * 1024;
    static readonly Regex NumberToken = new Regex(
        @"[-+]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][-+]?\d+)?",
        RegexOptions.CultureInvariant);

    static readonly string[] RequiredEntries = {
        "Decks/Divisions.ndf",
        "Decks/DivisionRules.ndf",
        "Decks/DivisionCostMatrix.ndf",
        "Decks/DeckSerializer.ndf",
        "Gfx/BuildingDescriptors.ndf"
    };

    public static DeckData Load(string zipPath, Dictionary<string, string> tokens)
    {
        if (String.IsNullOrEmpty(zipPath) || !File.Exists(zipPath)) throw ExportErrors.Schema("deckdata-missing");
        try
        {
            var texts = new Dictionary<string, string>(StringComparer.Ordinal);
            using (ZipArchive zip = ZipFile.OpenRead(zipPath))
            {
                foreach (string name in RequiredEntries)
                {
                    ZipArchiveEntry entry = zip.GetEntry(name);
                    if (entry == null) throw ExportErrors.Schema("deckdata-entry-missing");
                    byte[] bytes = ReadEntryBounded(entry, MaxNdfBytes);
                    string text = TextAndHash.DecodeStrict(bytes, false, false);
                    if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);
                    texts[name] = text;
                }
            }
            var d = new DeckData();
            ParseDivisions(texts["Decks/Divisions.ndf"], d);
            ParseRules(texts["Decks/DivisionRules.ndf"], d);
            ParseCosts(texts["Decks/DivisionCostMatrix.ndf"], d);
            ParseSerializer(texts["Decks/DeckSerializer.ndf"], d);
            ParseBuildings(texts["Gfx/BuildingDescriptors.ndf"], d, tokens);
            return d;
        }
        catch (ExportException) { throw; }
        catch (Exception)
        {
            throw ExportErrors.Schema("deckdata-schema");
        }
    }

    static byte[] ReadEntryBounded(ZipArchiveEntry entry, int maxBytes)
    {
        using (Stream input = entry.Open())
        using (var ms = new MemoryStream())
        {
            byte[] buffer = new byte[16384];
            int n;
            while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (ms.Length + n > maxBytes) throw ExportErrors.Policy("deckdata-entry-too-large");
                ms.Write(buffer, 0, n);
            }
            return ms.ToArray();
        }
    }

    static void ParseDivisions(string text, DeckData d)
    {
        var re = new Regex(@"export\s+Descriptor_Deck_Division_([A-Za-z0-9_]+)\s+is\s+TDeckDivisionDescriptor\s*\(", RegexOptions.CultureInvariant);
        foreach (Match m in re.Matches(text))
        {
            string body = Balanced(text, m.Index + m.Length - 1, '(', ')');
            string cfg = Match1(body, @"\bCfgName\s*=\s*'([^']+)'");
            string suffix = m.Groups[1].Value;
            if (String.IsNullOrEmpty(cfg)) cfg = suffix;
            if (d.DescriptorsByCfg.ContainsKey(cfg)) throw ExportErrors.Policy("division-descriptor-duplicate");
            var info = new DescriptorSource();
            info.CfgName = cfg;
            info.DescriptorSuffix = suffix;
            info.DivisionNameToken = NullIfEmpty(Match1(body, @"\bDivisionName\s*=\s*'([^']+)'"));
            string ap = Match1(body, @"\bMaxActivationPoints\s*=\s*(\d+)");
            int apValue = 0;
            if (!String.IsNullOrEmpty(ap)
                && (!Int32.TryParse(ap, NumberStyles.Integer, CultureInfo.InvariantCulture, out apValue) || apValue < 0))
                apValue = 0;
            info.MaxAP = apValue;
            info.Country = NullIfEmpty(Match1(body, @"\bCountryId\s*=\s*""([^""]+)"""));
            info.CoalitionRaw = NullIfEmpty(Match1(body, @"\bDivisionCoalition\s*=\s*TWargameCoalition/([A-Za-z0-9_]+)"));
            string rule = NullIfEmpty(Match1(body, @"\bDivisionRule\s*=\s*([A-Za-z0-9_]+)"));
            info.RuleName = rule == "nil" ? null : rule;
            string matrix = NullIfEmpty(Match1(body, @"\bCostMatrix\s*=\s*([A-Za-z0-9_]+)"));
            if (matrix == "nil") matrix = null;
            if (matrix != null && matrix.StartsWith("MatrixCostName_", StringComparison.Ordinal))
                matrix = matrix.Substring("MatrixCostName_".Length);
            info.CostMatrix = matrix;
            d.DescriptorsByCfg[cfg] = info;
        }
        if (d.DescriptorsByCfg.Count == 0) throw ExportErrors.Policy("division-descriptors-empty");
    }

    static void ParseRules(string text, DeckData d)
    {
        var header = new Regex(@"Descriptor_Deck_Division_([A-Za-z0-9_]+)_Rule\s+is\s+TDeckDivisionRule\s*\(", RegexOptions.CultureInvariant);
        foreach (Match m in header.Matches(text))
        {
            string ruleName = m.Groups[1].Value;
            if (d.Rules.ContainsKey(ruleName)) throw ExportErrors.Policy("division-rule-duplicate");
            string body = Balanced(text, m.Index + m.Length - 1, '(', ')');
            var rule = new DivRuleSource { Name = ruleName };
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var unitHeader = new Regex(@"TDeckUniteRule\s*\(", RegexOptions.CultureInvariant);
            foreach (Match um in unitHeader.Matches(body))
            {
                string ub = Balanced(body, um.Index + um.Length - 1, '(', ')');
                string path = Match1(ub, @"\bUnitDescriptor\s*=\s*([^\r\n]+)");
                if (String.IsNullOrEmpty(path)) throw ExportErrors.Policy("unite-rule-unit");
                path = path.Trim();
                int slash = path.LastIndexOf('/');
                string leaf = slash >= 0 ? path.Substring(slash + 1) : path;
                if (!leaf.StartsWith("Descriptor_Unit_", StringComparison.Ordinal))
                    throw ExportErrors.Policy("unite-rule-unit-prefix");
                string suffix = leaf.Substring("Descriptor_Unit_".Length);
                if (!Regex.IsMatch(suffix, "^[A-Za-z0-9_.-]+$", RegexOptions.CultureInvariant))
                    throw ExportErrors.Policy("unite-rule-unit-suffix");
                string unitId = "Unit_" + suffix;
                if (!seen.Add(unitId)) throw ExportErrors.Policy("unite-rule-unit-duplicate");

                var ru = new RuleUnitSource();
                ru.UnitId = unitId;
                string max = Match1(ub, @"\bMaxPackNumber\s*=\s*(\d+)");
                if (!String.IsNullOrEmpty(max))
                {
                    int maxCards;
                    if (!Int32.TryParse(max, NumberStyles.Integer, CultureInfo.InvariantCulture, out maxCards) || maxCards < 0)
                        throw ExportErrors.Policy("unite-rule-max");
                    ru.MaxCards = maxCards;
                }
                string baseQty = Match1(ub, @"\bNumberOfUnitInPack\s*=\s*(\d+)");
                long baseLong;
                if (String.IsNullOrEmpty(baseQty) || !Int64.TryParse(baseQty, NumberStyles.Integer, CultureInfo.InvariantCulture, out baseLong) || baseLong < 0)
                    throw ExportErrors.Policy("unite-rule-base-quantity");
                ru.BaseQuantity = baseLong;
                string wt = Match1(ub, @"\bAvailableWithoutTransport\s*=\s*([A-Za-z]+)");
                ru.WithoutTransport = String.Equals(wt, "true", StringComparison.OrdinalIgnoreCase);

                string xpList = Match1(ub, @"\bNumberOfUnitInPackXPMultiplier\s*=\s*\[([^\]]*)\]");
                if (xpList == null) throw ExportErrors.Policy("unite-rule-xp");
                foreach (Match nm in NumberToken.Matches(xpList))
                {
                    double v;
                    if (!Double.TryParse(nm.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v)
                        || Double.IsNaN(v) || Double.IsInfinity(v) || v < 0)
                        throw ExportErrors.Policy("unite-rule-xp-number");
                    ru.XpMultipliers.Add(v);
                }
                if (ru.XpMultipliers.Count < 1 || ru.XpMultipliers.Count > 8)
                    throw ExportErrors.Policy("unite-rule-xp-length");

                var transports = new HashSet<string>(StringComparer.Ordinal);
                string list = Match1(ub, @"\bAvailableTransportList\s*=\s*\[([\s\S]*?)\]");
                if (list != null)
                {
                    foreach (Match tm in Regex.Matches(list, @"Descriptor_Unit_([A-Za-z0-9_.-]+)", RegexOptions.CultureInvariant))
                        transports.Add("Unit_" + tm.Groups[1].Value);
                }
                ru.TransportIds.AddRange(transports);
                ru.TransportIds.Sort(StringComparer.Ordinal);
                rule.Units.Add(ru);
            }
            d.Rules[ruleName] = rule;
        }
        if (d.Rules.Count == 0) throw ExportErrors.Policy("division-rules-empty");
    }

    static void ParseCosts(string text, DeckData d)
    {
        var re = new Regex(@"\bMatrixCostName_([A-Za-z0-9_]+)\s+is\s+MAP\s*\[", RegexOptions.CultureInvariant);
        foreach (Match m in re.Matches(text))
        {
            string name = m.Groups[1].Value;
            if (d.Costs.ContainsKey(name)) throw ExportErrors.Policy("cost-matrix-duplicate");
            string body = Balanced(text, m.Index + m.Length - 1, '[', ']');
            var map = new Dictionary<string, List<long>>(StringComparer.Ordinal);
            foreach (Match row in Regex.Matches(body, @"\(Factory/([A-Za-z0-9_]+),\s*\[([^\]]*)\]\)", RegexOptions.CultureInvariant))
            {
                string slot = row.Groups[1].Value;
                var arr = new List<long>();
                foreach (Match nm in Regex.Matches(row.Groups[2].Value, @"-?\d+", RegexOptions.CultureInvariant))
                {
                    long c;
                    if (!Int64.TryParse(nm.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out c) || c < 0)
                        throw ExportErrors.Policy("cost-matrix-value");
                    arr.Add(c);
                }
                if (map.ContainsKey(slot)) throw ExportErrors.Policy("cost-matrix-slot-duplicate");
                map[slot] = arr;
            }
            d.Costs[name] = map;
        }
        if (d.Costs.Count == 0) throw ExportErrors.Policy("cost-matrices-empty");
    }

    static void ParseSerializer(string text, DeckData d)
    {
        string divBody = MatchMapBody(text, "DivisionIds");
        string unitBody = MatchMapBody(text, "UnitIds");
        ParseSerializerMap(divBody, "Descriptor_Deck_Division_", "division", d.DivisionNameToCode, true);
        ParseSerializerMap(unitBody, "Descriptor_Unit_", "unit", d.UnitNameToCode, false);
        if (d.DivisionNameToCode.Count == 0 || d.UnitNameToCode.Count == 0)
            throw ExportErrors.Policy("serializer-empty");
    }

    static string MatchMapBody(string text, string mapName)
    {
        var re = new Regex(@"\b" + Regex.Escape(mapName) + @"\s*=\s*MAP\s*\[", RegexOptions.CultureInvariant);
        Match m = re.Match(text);
        if (!m.Success) throw ExportErrors.Policy("serializer-map-missing");
        return Balanced(text, m.Index + m.Length - 1, '[', ']');
    }

    static void ParseSerializerMap(string body, string prefix, string kind, Dictionary<string, int> nameToCode, bool division)
    {
        var byId = new Dictionary<int, string>();
        foreach (Match m in Regex.Matches(body, @"\(\s*([^,()]+?)\s*,\s*(-?\d+)\s*\)", RegexOptions.CultureInvariant))
        {
            string path = m.Groups[1].Value.Trim().TrimEnd('/');
            int slash = path.LastIndexOf('/');
            string leaf = slash >= 0 ? path.Substring(slash + 1) : path;
            if (!leaf.StartsWith(prefix, StringComparison.Ordinal)) continue;
            string suffix = leaf.Substring(prefix.Length);
            if (String.IsNullOrEmpty(suffix)) throw ExportErrors.Policy("serializer-name-empty");
            int raw;
            if (!Int32.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out raw))
                throw ExportErrors.Policy("serializer-code-format");
            long maxRaw = division ? PublicExportConstants.MaxUnitCode : PublicExportConstants.MaxUnitCode - 1;
            if (raw < 0 || raw > maxRaw) throw ExportErrors.Policy("serializer-code-range");
            int old;
            if (nameToCode.TryGetValue(suffix, out old) && old != raw)
                throw ExportErrors.Policy("serializer-" + kind + "-name-conflict");
            string oldName;
            if (byId.TryGetValue(raw, out oldName) && oldName != suffix)
                throw ExportErrors.Policy("serializer-" + kind + "-code-conflict");
            nameToCode[suffix] = raw;
            byId[raw] = suffix;
        }
        if (nameToCode.Count == 0) throw ExportErrors.Policy("serializer-map-empty");
    }

    static void ParseBuildings(string text, DeckData d, Dictionary<string, string> tokens)
    {
        var re = new Regex(@"export\s+Descriptor_Unit_([A-Za-z0-9_.-]+)\s+is\s+TEntityDescriptor\s*\(", RegexOptions.CultureInvariant);
        foreach (Match m in re.Matches(text))
        {
            string suffix = m.Groups[1].Value;
            string body = Balanced(text, m.Index + m.Length - 1, '(', ')');
            var u = new SourceUnit();
            u.Id = "Unit_" + suffix;
            u.IsBuilding = true;
            if (d.Buildings.ContainsKey(u.Id)) throw ExportErrors.Policy("building-duplicate");
            u.NameToken = NullIfEmpty(Match1(body, @"\bNameToken\s*=\s*'([^']+)'"));
            u.CountryRaw = NullIfEmpty(Match1(body, @"\bMotherCountry\s*=\s*'([^']+)'"));
            u.CoalitionRaw = NullIfEmpty(Match1(body, @"\bCoalition\s*=\s*TWargameCoalition/([A-Za-z0-9_]+)"));
            u.Factory = NullIfEmpty(Match1(body, @"\bFactoryType\s*=\s*Factory/([A-Za-z0-9_]+)"));
            u.XpPack = NullIfEmpty(Match1(body, @"\bExperienceLevelsPackDescriptor\s*=\s*~/([A-Za-z0-9_]+)"));
            AttributeSet a = u.Attributes;
            a.ArmorFront = ParseArmorNdf(body, "ResistanceFront");
            a.ArmorSides = ParseArmorNdf(body, "ResistanceSides");
            a.ArmorRear = ParseArmorNdf(body, "ResistanceRear");
            a.ArmorTop = ParseArmorNdf(body, "ResistanceTop");
            string era = Match1(body, @"\bExplosiveReactiveArmor\s*=\s*([A-Za-z]+)");
            if (!String.IsNullOrEmpty(era))
            {
                if (String.Equals(era, "true", StringComparison.OrdinalIgnoreCase)) a.Era = true;
                else if (String.Equals(era, "false", StringComparison.OrdinalIgnoreCase)) a.Era = false;
            }
            a.AaRadar = body.IndexOf("\"AA_radar\"", StringComparison.Ordinal) >= 0;
            a.BombMode = BombModeOf(body);
            string price = Match1(body, @"\bResource_CommandPoints\s*[,=]\s*([-+]?\d+(?:\.\d+)?)");
            double priceValue;
            if (!String.IsNullOrEmpty(price) && Double.TryParse(price, NumberStyles.Float, CultureInfo.InvariantCulture, out priceValue))
                a.Price = (long)Math.Round(priceValue, MidpointRounding.AwayFromZero);
            a.Hp = GrabNumber(body, @"\bMaxPhysicalDamages\s*=\s*([-+]?\d+(?:\.\d+)?)");
            a.Speed = GrabNumber(body, @"\bMaxSpeedInKmph\s*=\s*([-+]?\d+(?:\.\d+)?)");
            a.RoadSpeed = GrabNumber(body, @"\bDisplayRoadSpeedInKmph\s*=\s*([-+]?\d+(?:\.\d+)?)");
            a.FuelCapacity = GrabNumber(body, @"\bFuelCapacity\s*=\s*([-+]?\d+(?:\.\d+)?)");
            a.FuelMoveDuration = GrabNumber(body, @"\bFuelMoveDuration\s*=\s*([-+]?\d+(?:\.\d+)?)");
            a.Concealment = GrabNumber(body, @"\bUnitConcealmentBonus\s*=\s*([-+]?\d+(?:\.\d+)?)");
            a.DeployTime = GrabNumber(body, @"\bTimeForWeaponDeployment\s*=\s*([-+]?\d+(?:\.\d+)?)");
            a.PackTime = GrabNumber(body, @"\bTimeForWeaponPacking\s*=\s*([-+]?\d+(?:\.\d+)?)");
            a.SupplyCapacity = GrabNumber(body, @"\bSupplyCapacity\s*=\s*([-+]?\d+(?:\.\d+)?)");
            a.Dangerousness = GrabNumber(body, @"\bDangerousness\s*=\s*([-+]?\d+(?:\.\d+)?)");
            a.Ecm = GrabNumber(body, @"\bHitRollECM\s*=\s*([-+]?\d+(?:\.\d+)?)");
            a.VisionStandard = GrabMapNumber(body, "EVisionRange/Standard");
            a.VisionLow = GrabMapNumber(body, "EVisionRange/LowAltitude");
            a.VisionHigh = GrabMapNumber(body, "EVisionRange/HighAltitude");
            a.OpticStandard = GrabMapNumber(body, "EOpticalStrength/Standard");
            a.OpticLow = GrabMapNumber(body, "EOpticalStrength/LowAltitude");
            a.OpticHigh = GrabMapNumber(body, "EOpticalStrength/HighAltitude");
            a.OpticAntiRadar = GrabMapNumber(body, "EOpticalStrength/AntiRadar");
            a.AltGRU = GrabNumber(body, @"\bAltitudeGRU\s*=\s*([-+]?\d+(?:\.\d+)?)");
            a.PlaneSpeed = GrabNumber(body, @"\bSpeedInKmph\s*=\s*([-+]?\d+(?:\.\d+)?)");
            a.AgilityGRU = GrabNumber(body, @"\bAgilityRadiusGRU\s*=\s*([-+]?\d+(?:\.\d+)?)");
            a.FlyAltGRU = GrabNumber(body, @"\bFlyingAltitudeGRU\s*=\s*([-+]?\d+(?:\.\d+)?)");
            a.NearGroundAltGRU = GrabNumber(body, @"\bNearGroundFlyingAltitudeGRU\s*=\s*([-+]?\d+(?:\.\d+)?)");
            string sp = Match1(body, @"\bSpecialtiesList\s*=\s*\[([\s\S]*?)\]");
            if (sp != null)
                foreach (Match x in Regex.Matches(sp, @"'([^']+)'", RegexOptions.CultureInvariant)) u.Specialties.Add(x.Groups[1].Value);
            string sk = Match1(body, @"\bDefaultSkillList\s*=\s*\[([\s\S]*?)\]");
            if (sk != null)
                foreach (Match x in Regex.Matches(sk, @"/([A-Za-z0-9_]+)", RegexOptions.CultureInvariant)) u.Skills.Add(x.Groups[1].Value);
            d.Buildings[u.Id] = u;
        }
        if (d.Buildings.Count == 0) throw ExportErrors.Policy("building-descriptors-empty");
    }

    static ArmorValue ParseArmorNdf(string body, string side)
    {
        Match m = Regex.Match(body, side + @"\s*=\s*TResistanceTypeRTTI\(\s*Family=([A-Za-z0-9_]+)\s+Index=(\d+)\s*\)", RegexOptions.CultureInvariant);
        if (!m.Success) return null;
        int index;
        if (!Int32.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out index)) return null;
        return new ArmorValue { Family = m.Groups[1].Value, Index = index };
    }

    static string BombModeOf(string body)
    {
        string list = Match1(body, @"\bAttackStrategiesDescriptorsSortedByPriority\s*=\s*\[([\s\S]*?)\]");
        if (list == null) return null;
        if (Regex.IsMatch(list, @"\bDiveBombAttackStrategyDescriptor\b", RegexOptions.CultureInvariant)) return "dive";
        if (Regex.IsMatch(list, @"\bBombAttackStrategyDescriptor\b", RegexOptions.CultureInvariant)) return "level";
        return null;
    }

    static double? GrabNumber(string text, string pattern)
    {
        string s = Match1(text, pattern);
        if (String.IsNullOrEmpty(s)) return null;
        double v;
        if (!Double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) || Double.IsNaN(v) || Double.IsInfinity(v))
            return null;
        return v;
    }

    static double? GrabMapNumber(string text, string key)
    {
        Match m = Regex.Match(text, @"\(\s*" + Regex.Escape(key) + @"\s*,\s*([-+]?\d+(?:\.\d+)?)", RegexOptions.CultureInvariant);
        if (!m.Success) return null;
        double v;
        if (!Double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v) || Double.IsNaN(v) || Double.IsInfinity(v))
            return null;
        return v;
    }

    static string Match1(string text, string pattern)
    {
        Match m = Regex.Match(text, pattern, RegexOptions.CultureInvariant);
        return m.Success ? m.Groups[1].Value : null;
    }

    static string NullIfEmpty(string s)
    {
        return String.IsNullOrEmpty(s) ? null : s;
    }

    static string Balanced(string text, int openPos, char oc, char cc)
    {
        if (openPos < 0 || openPos >= text.Length || text[openPos] != oc) throw new FormatException("balanced-open");
        int depth = 0;
        char quote = '\0';
        for (int i = openPos; i < text.Length; i++)
        {
            char c = text[i];
            if (quote != '\0')
            {
                if (c == quote && (i == 0 || text[i - 1] != '\\')) quote = '\0';
                continue;
            }
            if (c == '\'' || c == '"') { quote = c; continue; }
            if (c == oc) depth++;
            else if (c == cc)
            {
                depth--;
                if (depth == 0) return text.Substring(openPos + 1, i - openPos - 1);
            }
        }
        throw new FormatException("balanced-eof");
    }
}
