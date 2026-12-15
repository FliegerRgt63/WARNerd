using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

public static partial class PatchNotesCore
{
    public const string TldrSchemaVersion = "warnerd-tldr-v1";

    public static Dictionary<string, string> LoadDivisionNames() { return LoadDivNames(); }
    public static Dictionary<string, string> LoadDivisionEnOverrides() { return LoadDivEnOverrides(); }

    public class TldrData
    {
        public string SchemaVersion = TldrSchemaVersion;
        public List<TldrSection> Sections = new List<TldrSection>();
    }

    public class TldrSection
    {
        public string Coalition = "";
        public string Zh = "";
        public string En = "";
        public List<TldrEntry> Entries = new List<TldrEntry>();
    }

    public class TldrEntry
    {
        public string EntityType = "unit";       // division | unit | weapon
        public List<string> EntityIds = new List<string>();
        public string ChangeKind = "stat_change"; // entity_added | entity_removed | stat_change | rule_change | weapon_change | slot_cost_change
        public string Polarity = "neutral";       // good | bad | neutral
        public string EntityCountry = "";
        public List<string> RelatedCountries = new List<string>();
        public bool IsGlobal;
        public string Coalition = "";
        public List<string> RelatedDivisionIds = new List<string>();
        public List<string> RelatedUnitIds = new List<string>();
        public List<string> Dlcs = new List<string>();
        public string Field = "";
        public string WeaponId = "";
        public string Zh = "";
        public string En = "";
        public string LegacyCls = "";
        public string LegacyUnitName = "";
    }

    /// <summary>
    /// Structured TL;DR model, built directly from NoteResult (never by regex-ing the legacy HTML).
    /// The legacy TldrHtml() renderer is intentionally retained byte-compatible; JSON/cache consumers use this model.
    /// </summary>
    public static TldrData BuildTldrData(NoteResult r, Dictionary<string, string> divCN)
    {
        var data = new TldrData();
        if (r == null) return data;
        var byCoal = new Dictionary<string, TldrSection>(StringComparer.Ordinal);
        foreach (string coal in new string[] { "NATO", "PACT", "WEAPONS" })
        {
            var s = new TldrSection();
            s.Coalition = coal;
            s.Zh = coal == "NATO" ? "北约" : (coal == "PACT" ? "华约" : "武器改动");
            s.En = coal == "NATO" ? "NATO" : (coal == "PACT" ? "PACT" : "Weapons");
            byCoal[coal] = s;
        }
        Func<string, TldrSection> section = delegate(string coal)
        {
            string key = string.IsNullOrEmpty(coal) ? "WEAPONS" : coal;
            TldrSection s;
            if (!byCoal.TryGetValue(key, out s)) { s = new TldrSection { Coalition = key, Zh = key, En = key }; byCoal[key] = s; }
            return s;
        };
        Func<string, TldrEntry> make = delegate(string coal)
        {
            TldrEntry e = new TldrEntry();
            e.Coalition = string.IsNullOrEmpty(coal) ? "WEAPONS" : coal;
            return e;
        };

        // --- new divisions ---
        foreach (var d in r.DivAdded)
        {
            string country = DivCountry(d);
            TldrEntry e = make(TldrCoal(country));
            e.EntityType = "division";
            e.EntityIds.Add(d);
            e.ChangeKind = "entity_added";
            e.Polarity = "good";
            e.EntityCountry = country;
            e.RelatedCountries.Add(country);
            e.RelatedDivisionIds.Add(d);
            e.IsGlobal = false;
            e.Zh = "新增师团：" + DivZhName(d, divCN);
            e.En = "New division: " + DivEnName(d, r, divCN);
            e.LegacyCls = "good";
            AddDlc(e, r, new List<string> { d }, null);
            section(e.Coalition).Entries.Add(e);
        }

        foreach (string d in r.DivRemoved) {
            if (r.HiddenDivs != null && r.HiddenDivs.Contains(d)) continue;
            string country = DivCountry(d);
            var e = make(TldrCoal(country));
            e.EntityType = "division"; e.ChangeKind = "entity_removed"; e.Polarity = "bad";
            e.EntityIds.Add(d); e.EntityCountry = country; e.RelatedCountries.Add(country); e.RelatedDivisionIds.Add(d);
            e.Zh = "移除师团：" + DivZhName(d, divCN);
            e.En = "Removed division: " + DivEnName(d, r, divCN);
            e.LegacyCls = "bad";
            AddDlc(e, r, new List<string> { d }, null);
            section(e.Coalition).Entries.Add(e);
        }
        foreach (var div in r.DivCostChanges) foreach (var slot in div.Value) foreach (var change in slot.Value) {
            string country = DivCountry(div.Key);
            var e = make(TldrCoal(country));
            e.EntityType = "division"; e.ChangeKind = "slot_cost_change"; e.Field = slot.Key;
            e.EntityIds.Add(div.Key); e.EntityCountry = country; e.RelatedDivisionIds.Add(div.Key);
            e.Zh = change.Zh; e.En = change.En; e.Polarity = change.Cls;
            section(e.Coalition).Entries.Add(e);
        }
        // --- global unit changes / additions / removals ---
        foreach (var uc in r.UnitChanges.Values)
        {
            if (uc == null) continue;
            if ((uc.Display != null && uc.Display.StartsWith("_DEPREC")) || (uc.Id != null && uc.Id.StartsWith("_DEPREC"))) continue;
            List<string> divs = DivsOfUnit(r, uc.Id);
            string country = UnitCountry(r, uc, divs);
            string coal = TldrCoal(country);
            if (string.IsNullOrEmpty(coal)) coal = "OTHER";
            if (uc.Removed)
            {
                TldrEntry e = make(coal);
                e.EntityType = "unit"; e.EntityIds.Add(uc.Id ?? ""); e.ChangeKind = "entity_removed"; e.Polarity = "bad";
                e.EntityCountry = country; AddRelated(e, r, uc, divs); e.IsGlobal = true;
                e.Zh = "移除单位：" + (uc.Display ?? uc.Id ?? "");
                e.En = "Removed unit: " + (uc.Display ?? uc.Id ?? "");
                e.LegacyCls = "bad"; e.LegacyUnitName = uc.Display ?? uc.Id ?? "";
                AddDlc(e, r, divs, uc.Id);
                section(coal).Entries.Add(e);
                continue;
            }
            if (uc.Added)
            {
                TldrEntry e = make(coal);
                e.EntityType = "unit"; e.EntityIds.Add(uc.Id ?? ""); e.ChangeKind = "entity_added"; e.Polarity = "good";
                e.EntityCountry = country; AddRelated(e, r, uc, divs); e.IsGlobal = true;
                e.Zh = "新增单位：" + (uc.Display ?? uc.Id ?? "");
                e.En = "New unit: " + (uc.Display ?? uc.Id ?? "");
                e.LegacyCls = "good"; e.LegacyUnitName = uc.Display ?? uc.Id ?? "";
                AddDlc(e, r, divs, uc.Id);
                section(coal).Entries.Add(e);
                continue;
            }
            if (uc.Changes != null) foreach (Chg c in uc.Changes)
            {
                if (c == null) continue;
                bool weapon = c.Zh != null && c.Zh.StartsWith("<b>", StringComparison.Ordinal);
                TldrEntry e = make(weapon ? "WEAPONS" : coal);
                e.EntityType = weapon ? "weapon" : "unit";
                if (weapon)
                {
                    string wid = WeaponIdOf(c.Zh, c.En);
                    e.EntityIds.Add(wid);
                    e.WeaponId = wid;
                    e.RelatedUnitIds.Add(uc.Id ?? "");
                    e.ChangeKind = "weapon_change";
                }
                else
                {
                    e.EntityIds.Add(uc.Id ?? "");
                    e.ChangeKind = IsRuleField(FieldOf(c.Zh, c.En)) ? "rule_change" : "stat_change";
                    e.Field = FieldOf(c.Zh, c.En);
                }
                e.Polarity = string.IsNullOrEmpty(c.Cls) ? "neutral" : c.Cls;
                e.EntityCountry = country;
                AddRelated(e, r, uc, divs);
                e.IsGlobal = true;
                e.Zh = c.Zh ?? ""; e.En = c.En ?? ""; e.LegacyCls = c.Cls ?? ""; e.LegacyUnitName = uc.Display ?? uc.Id ?? "";
                AddDlc(e, r, divs, uc.Id);
                section(e.Coalition).Entries.Add(e);
            }
        }

        // --- division membership / rule changes ---
        foreach (var kv in r.DivChanges)
        {
            string d = kv.Key;
            string dCountry = DivCountry(d);
            string dCoal = TldrCoal(dCountry);
            foreach (var a in kv.Value)
            {
                if (a == null) continue;
                if (a.RemovedFromDiv)
                {
                    TldrEntry e = make(dCoal);
                    e.EntityType = "unit"; e.EntityIds.Add(a.Id ?? ""); e.ChangeKind = "division_unit_removed"; e.Polarity = "bad";
                    e.EntityCountry = UnitCountry(r, a, new List<string> { d });
                    e.RelatedDivisionIds.Add(d); e.RelatedCountries.Add(dCountry); e.RelatedUnitIds.Add(a.Id ?? "");
                    e.Zh = "移出师团：" + (a.Display ?? a.Id ?? "") + "（" + DivZhName(d, divCN) + "）";
                    e.En = "Removed from division: " + (a.Display ?? a.Id ?? "") + " (" + DivEnName(d, r, divCN) + ")";
                    e.LegacyCls = "bad"; e.LegacyUnitName = a.Display ?? a.Id ?? "";
                    AddDlc(e, r, new List<string> { d }, a.Id);
                    section(dCoal).Entries.Add(e);
                }
                else if (a.AddedToDiv)
                {
                    TldrEntry e = make(dCoal);
                    e.EntityType = "unit"; e.EntityIds.Add(a.Id ?? ""); e.ChangeKind = "division_unit_added"; e.Field = "addedToDiv"; e.Polarity = "neutral";
                    e.EntityCountry = UnitCountry(r, a, new List<string> { d });
                    e.RelatedDivisionIds.Add(d); e.RelatedCountries.Add(dCountry); e.RelatedUnitIds.Add(a.Id ?? "");
                    e.Zh = "加入师团：" + (a.Display ?? a.Id ?? "") + "（" + DivZhName(d, divCN) + "）";
                    e.En = "Added to division: " + (a.Display ?? a.Id ?? "") + " (" + DivEnName(d, r, divCN) + ")";
                    e.LegacyCls = ""; e.LegacyUnitName = a.Display ?? a.Id ?? "";
                    AddDlc(e, r, new List<string> { d }, a.Id);
                    section(dCoal).Entries.Add(e);
                }
                if (a.RuleChanges == null) continue;
                foreach (var rc in a.RuleChanges)
                {
                    if (rc == null) continue;
                    TldrEntry e = make(dCoal);
                    e.EntityType = "unit"; e.EntityIds.Add(a.Id ?? ""); e.ChangeKind = "rule_change";
                    e.Field = FieldOf(rc.Zh, rc.En);
                    e.Polarity = string.IsNullOrEmpty(rc.Cls) ? "neutral" : rc.Cls;
                    e.EntityCountry = UnitCountry(r, a, new List<string> { d });
                    e.RelatedDivisionIds.Add(d); e.RelatedCountries.Add(dCountry); e.RelatedUnitIds.Add(a.Id ?? "");
                    e.Zh = rc.Zh ?? ""; e.En = rc.En ?? ""; e.LegacyCls = rc.Cls ?? ""; e.LegacyUnitName = a.Display ?? a.Id ?? "";
                    AddDlc(e, r, new List<string> { d }, a.Id);
                    section(dCoal).Entries.Add(e);
                }
            }
        }

        foreach (var s in byCoal.Values) if (s.Entries.Count > 0) data.Sections.Add(s);
        return data;
    }

    static void AddUnique(List<string> list, string value)
    {
        if (!string.IsNullOrEmpty(value) && !list.Contains(value)) list.Add(value);
    }

    static void AddRelated(TldrEntry e, NoteResult r, UnitChange uc, List<string> divs)
    {
        string country = UnitCountry(r, uc, divs);
        e.EntityCountry = country;
        AddUnique(e.RelatedCountries, country);
        foreach (string d in divs)
        {
            AddUnique(e.RelatedDivisionIds, d);
            AddUnique(e.RelatedCountries, DivCountry(d));
        }
        AddUnique(e.RelatedUnitIds, uc.Id);
    }

    static string DivZhName(string d, Dictionary<string, string> divCN)
    {
        if (string.IsNullOrEmpty(d)) return "";
        string zh;
        return divCN != null && divCN.TryGetValue(d, out zh) && !string.IsNullOrEmpty(zh) ? zh : d;
    }

    static string DivEnName(string d, NoteResult r, Dictionary<string, string> divCN)
    {
        if (string.IsNullOrEmpty(d)) return "";
        string en;
        if (r != null && r.DivEn != null && r.DivEn.TryGetValue(d, out en) && !string.IsNullOrEmpty(en)) return en;
        return DivZhName(d, divCN);
    }

    static void AddDlc(TldrEntry e, NoteResult r, List<string> divs, string unitId)
    {
        if (divs != null) foreach (string d in divs)
        {
            if (r != null && r.HiddenDivs != null && r.HiddenDivs.Contains(d)) continue;
            string dlc;
            if (DIV_DLC.TryGetValue(d, out dlc)) AddUnique(e.Dlcs, dlc);
        }
        string ud;
        if (!string.IsNullOrEmpty(unitId))
        {
            if (r.UnitDlcOld.TryGetValue(unitId, out ud) && !string.IsNullOrEmpty(ud))
                foreach (string x in ud.Split(' ')) AddUnique(e.Dlcs, x);
            if (r.UnitDlc.TryGetValue(unitId, out ud) && !string.IsNullOrEmpty(ud))
                foreach (string x in ud.Split(' ')) AddUnique(e.Dlcs, x);
        }
    }

    static string UnitCountry(NoteResult r, UnitChange uc, List<string> divs)
    {
        if (uc != null && !string.IsNullOrEmpty(uc.Country)) return uc.Country;
        if (divs != null && divs.Count > 0) return DivCountry(divs[0]);
        return "";
    }

    static List<string> DivsOfUnit(NoteResult r, string uid)
    {
        var list = new List<string>();
        if (string.IsNullOrEmpty(uid)) return list;
        foreach (var kv in r.NewDivUnits) if (!r.HiddenDivs.Contains(kv.Key) && kv.Value != null && kv.Value.Contains(uid)) AddUnique(list, kv.Key);
        foreach (var kv in r.DivChanges) if (kv.Value != null) foreach (var a in kv.Value) if (a != null && a.Id == uid) { AddUnique(list, kv.Key); break; }
        return list;
    }

    static string DivCountry(string div)
    {
        Match m = Regex.Match(div ?? "", "^([A-Z]{2,4})_");
        if (!m.Success) return "";
        string c = m.Groups[1].Value;
        if (c == "RDA" || c == "WP") c = "DDR";
        if (c == "NATO") c = "UK";
        return c;
    }

    static string FieldOf(string zh, string en)
    {
        string s = StripTags(zh ?? "");
        int i = s.IndexOf('：'); if (i < 0) i = s.IndexOf(':');
        if (i > 0) return s.Substring(0, i).Trim();
        string e = StripTags(en ?? "");
        int j = e.IndexOf(':'); if (j > 0) return e.Substring(0, j).Trim();
        return s.Length > 40 ? s.Substring(0, 40) : s;
    }

    static bool IsRuleField(string field)
    {
        if (string.IsNullOrEmpty(field)) return false;
        return field.IndexOf("卡数", StringComparison.Ordinal) >= 0 ||
               field.IndexOf("基础数量", StringComparison.Ordinal) >= 0 ||
               field.IndexOf("数量曲线", StringComparison.Ordinal) >= 0 ||
               field.IndexOf("运输载具", StringComparison.Ordinal) >= 0 ||
               field.IndexOf("专长", StringComparison.Ordinal) >= 0 ||
               field.IndexOf("Cards", StringComparison.OrdinalIgnoreCase) >= 0 ||
               field.IndexOf("Base availability", StringComparison.OrdinalIgnoreCase) >= 0 ||
               field.IndexOf("Vet curve", StringComparison.OrdinalIgnoreCase) >= 0 ||
               field.IndexOf("Transports", StringComparison.OrdinalIgnoreCase) >= 0 ||
               field.IndexOf("Specialty", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    static string WeaponIdOf(string zh, string en)
    {
        Match m = Regex.Match(zh ?? "", "^<b>(.*?)</b>", RegexOptions.Singleline);
        if (m.Success) return StripTags(m.Groups[1].Value).Trim();
        Match e = Regex.Match(en ?? "", "^<b>(.*?)</b>", RegexOptions.Singleline);
        if (e.Success) return StripTags(e.Groups[1].Value).Trim();
        return "";
    }

    static string CombinePolarity(string a, string b)
    {
        string x = a ?? "neutral";
        string y = string.IsNullOrEmpty(b) ? "neutral" : b;
        if (x == "bad" || y == "bad") return "bad";
        if (x == "good" || y == "good") return "good";
        return "neutral";
    }
}
