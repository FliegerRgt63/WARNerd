using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

public static partial class PatchNotesCore
{
    public const string DiffSchemaVersion = "warnerd-patch-diff-v2.2";
    public const string CoreVersion = "patchnotes-core-2026.12.10-r10d";

    /// <summary>
    /// Build the versioned, de-duplicated v2.2 diff document.
    /// Top-level units contain global changes only; divisions[].units[] contains division-level fields only;
    /// divisionUnitRefs holds metadata for pure division-level units so the JSON has zero dangling refs.
    /// </summary>
    public static Dictionary<string, object> BuildDiffDocument(NoteResult r, string oldVersion, string newVersion,
        string oldDir, string newDir, bool devMode, Dictionary<string, string> divCN)
    {
        EnsureVisibilityPolicyReady(devMode);
        Dictionary<string, object> root = new Dictionary<string, object>();
        root["schemaVersion"] = DiffSchemaVersion;
        root["engine"] = new Dictionary<string, object> {
            { "coreVersion", CoreVersion },
            { "engineFingerprint", PatchDiffCache.EngineFingerprint() },
            { "devMode", devMode }
        };
        root["old"] = new Dictionary<string, object> {
            { "version", oldVersion ?? "" }, { "sourceDir", oldDir ?? "" },
            { "sourceFingerprint", PatchDiffCache.FingerprintDir(oldDir) }
        };
        root["new"] = new Dictionary<string, object> {
            { "version", newVersion ?? "" }, { "sourceDir", newDir ?? "" },
            { "sourceFingerprint", PatchDiffCache.FingerprintDir(newDir) }
        };

        var globalUnitIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var kv in r.UnitChanges)
        {
            var u = kv.Value;
            if (u == null) continue;
            if ((u.Changes != null && u.Changes.Count > 0) || u.Added || u.Removed) globalUnitIds.Add(kv.Key);
        }

        int totalGood = 0, totalBad = 0, totalNeutral = 0;
        List<object> units = new List<object>();
        List<string> unitIds = new List<string>(globalUnitIds);
        unitIds.Sort(StringComparer.Ordinal);
        foreach (string uid in unitIds)
        {
            UnitChange u = r.UnitChanges[uid];
            List<object> changes = new List<object>();
            int g = 0, b = 0, n = 0;
            if (u.Changes != null) foreach (Chg c in u.Changes)
            {
                if (c == null) continue;
                Dictionary<string, object> pc = PackChange(c, "unit", uid, ChangeKindOf(c), "");
                changes.Add(pc);
                CountPolarity(pc, ref g, ref b, ref n);
            }
            if (u.Added) g++;
            if (u.Removed) b++;
            int good = g, bad = b, neutral = n;
            totalGood += good; totalBad += bad; totalNeutral += neutral;
            string udlc = "";
            r.UnitDlc.TryGetValue(uid, out udlc);
            if (!devMode && !string.IsNullOrEmpty(udlc)) udlc = FilterReleasedDlcList(udlc);
            units.Add(new Dictionary<string, object> {
                { "id", uid },
                { "name", u.Display ?? uid },
                { "country", u.Country ?? "" },
                { "coalition", CoalitionOf(u.Country ?? "") },
                { "factory", u.Factory ?? "" },
                { "dlc", udlc ?? "" },
                { "entityAdded", u.Added },
                { "entityRemoved", u.Removed },
                { "good", good }, { "bad", bad }, { "neutral", neutral },
                { "changes", changes }
            });
        }

        // division ids = DivChanges ∪ DivCostChanges ∪ DivAdded ∪ DivRemoved
        var divSet = new HashSet<string>(StringComparer.Ordinal);
        foreach (var k in r.DivChanges.Keys) divSet.Add(k);
        foreach (var k in r.DivCostChanges.Keys) divSet.Add(k);
        foreach (var k in r.DivAdded) divSet.Add(k);
        foreach (var k in r.DivRemoved) divSet.Add(k);
        List<object> divisions = new List<object>();
        var refUnitIds = new HashSet<string>(StringComparer.Ordinal);
        var refUnitMeta = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
        var divSorted = new List<string>(divSet);
        divSorted.Sort(StringComparer.Ordinal);
        foreach (string div in divSorted)
        {
            if (!devMode && (!IsReleasedDivision(div) || (r.HiddenDivs != null && r.HiddenDivs.Contains(div)))) continue;
            List<UnitChange> ucs;
            r.DivChanges.TryGetValue(div, out ucs);
            Dictionary<string, List<Chg>> costs;
            r.DivCostChanges.TryGetValue(div, out costs);
            string divZh = divCN != null && divCN.ContainsKey(div) ? divCN[div] : div;
            string divEn = r.DivEn != null && r.DivEn.ContainsKey(div) ? r.DivEn[div] : divZh;
            string country = DivCountry(div);
            string dlc = "";
            DIV_DLC.TryGetValue(div, out dlc);
            if (!devMode && !string.IsNullOrEmpty(dlc) && !IsReleasedDlc(dlc)) dlc = "";

            List<object> slotCosts = new List<object>();
            var slotNames = new List<string>();
            Dictionary<string, int[]> oldCosts, newCosts;
            r.DivCostOld.TryGetValue(div, out oldCosts);
            r.DivCostNew.TryGetValue(div, out newCosts);
            if (oldCosts != null) foreach (var k in oldCosts.Keys) if (!slotNames.Contains(k)) slotNames.Add(k);
            if (newCosts != null) foreach (var k in newCosts.Keys) if (!slotNames.Contains(k)) slotNames.Add(k);
            slotNames.Sort(StringComparer.Ordinal);
            foreach (string slot in slotNames)
            {
                int[] oa = null, na = null;
                if (oldCosts != null) oldCosts.TryGetValue(slot, out oa);
                if (newCosts != null) newCosts.TryGetValue(slot, out na);
                List<object> sc = new List<object>();
                int len = Math.Max(oa == null ? 0 : oa.Length, na == null ? 0 : na.Length);
                for (int i = 0; i < len; i++)
                {
                    int? ov = oa != null && i < oa.Length ? (int?)oa[i] : null;
                    int? nv = na != null && i < na.Length ? (int?)na[i] : null;
                    if (ov == nv) continue;
                    int? delta = ov.HasValue && nv.HasValue ? (int?)(nv.Value - ov.Value) : null;
                    sc.Add(new Dictionary<string, object> {
                        { "index", i }, { "old", ov }, { "new", nv }, { "delta", delta },
                        { "polarity", delta.HasValue ? (delta.Value < 0 ? "good" : (delta.Value > 0 ? "bad" : "neutral")) : "neutral" }
                    });
                }
                List<object> legacy = new List<object>();
                List<Chg> lc;
                if (costs != null && costs.TryGetValue(slot, out lc) && lc != null)
                    foreach (Chg c in lc) if (c != null) legacy.Add(new Dictionary<string, object> { { "zh", c.Zh ?? "" }, { "en", c.En ?? "" }, { "cls", string.IsNullOrEmpty(c.Cls) ? "neutral" : c.Cls } });
                if (sc.Count == 0 && legacy.Count == 0) continue;
                slotCosts.Add(new Dictionary<string, object> {
                    { "slot", slot },
                    { "old", oa ?? new int[0] },
                    { "new", na ?? new int[0] },
                    { "changes", sc },
                    { "items", legacy }
                });
            }

            List<object> divUnits = new List<object>();
            if (ucs != null) foreach (UnitChange a in ucs)
            {
                if (a == null || string.IsNullOrEmpty(a.Id)) continue;
                bool inGlobal = globalUnitIds.Contains(a.Id);
                List<object> ruleChanges = new List<object>();
                if (a.RuleChanges != null) foreach (Chg c in a.RuleChanges)
                    if (c != null) ruleChanges.Add(PackChange(c, "division", div, "rule_change", ""));
                divUnits.Add(new Dictionary<string, object> {
                    { "id", a.Id },
                    { "inGlobalUnits", inGlobal },
                    { "addedToDiv", a.AddedToDiv },
                    { "removedFromDiv", a.RemovedFromDiv },
                    { "isTransport", a.IsTransport },
                    { "ruleChanges", ruleChanges }
                });
                if (!inGlobal && !refUnitIds.Contains(a.Id))
                {
                    refUnitIds.Add(a.Id);
                    refUnitMeta[a.Id] = new Dictionary<string, object> {
                        { "id", a.Id }, { "name", a.Display ?? a.Id },
                        { "country", a.Country ?? country },
                        { "coalition", CoalitionOf(a.Country ?? country) },
                        { "factory", a.Factory ?? "" },
                        { "dlc", dlc ?? "" }
                    };
                }
            }
            divisions.Add(new Dictionary<string, object> {
                { "id", div }, { "zh", divZh }, { "en", divEn },
                { "country", country }, { "coalition", CoalitionOf(country) }, { "dlc", dlc ?? "" },
                { "added", r.DivAdded.Contains(div) }, { "removed", r.DivRemoved.Contains(div) },
                { "slotCosts", slotCosts }, { "units", divUnits }
            });
        }

        List<object> refs = new List<object>();
        List<string> refSorted = new List<string>(refUnitIds);
        refSorted.Sort(StringComparer.Ordinal);
        foreach (string id in refSorted) refs.Add(refUnitMeta[id]);

        List<object> weapons = BuildWeapons(r);

        Dictionary<string, object> stats = new Dictionary<string, object> {
            { "divisions", r.StatDivs }, { "divisionsAdded", r.DivAdded.Count }, { "divisionsRemoved", r.DivRemoved.Count },
            { "units", r.StatUnits }, { "changes", r.StatChanges },
            { "good", totalGood }, { "bad", totalBad }, { "neutral", totalNeutral }
        };

        root["stats"] = stats;
        root["dlcCatalog"] = BuildDlcCatalog(devMode);
        root["divisions"] = divisions;
        root["units"] = units;
        root["divisionUnitRefs"] = refs;
        root["weapons"] = weapons;
        root["tldr"] = BuildTldrJson(r, divCN, divSet, globalUnitIds, refUnitIds, devMode);
        ValidateDocumentForMode(root, devMode);
        return root;
    }

    public static void ValidateExportJson(string json, bool devMode)
    {
        EnsureVisibilityPolicyReady(devMode);
        if (string.IsNullOrEmpty(json)) throw new InvalidOperationException("报告内容为空，已停止导出。");
        var ser = new System.Web.Script.Serialization.JavaScriptSerializer();
        ser.MaxJsonLength = int.MaxValue;
        var root = ser.DeserializeObject(json) as Dictionary<string, object>;
        if (root == null) throw new InvalidOperationException("报告数据格式异常，已停止导出。");
        ValidateDocumentForMode(root, devMode);
    }

    static void ValidateDocumentForMode(Dictionary<string, object> root, bool devMode)
    {
        EnsureVisibilityPolicyReady(devMode);
        if (devMode) return;
        object engObj;
        if (root.TryGetValue("engine", out engObj)) {
            var eng = engObj as Dictionary<string, object>;
            if (eng != null && eng.ContainsKey("devMode") && eng["devMode"] is bool && (bool)eng["devMode"])
                throw new InvalidOperationException("正式模式拒绝输出开发者模式报告，已停止导出。");
        }
        object catObj;
        if (root.TryGetValue("dlcCatalog", out catObj)) {
            var arr = catObj as System.Collections.IEnumerable;
            if (arr != null) foreach (object item in arr) {
                var d = item as Dictionary<string, object>;
                string id = d != null && d.ContainsKey("id") ? Convert.ToString(d["id"]) : "";
                if (!string.IsNullOrEmpty(id) && !IsReleasedDlc(id))
                    throw new InvalidOperationException("正式模式检测到未发布 DLC 目录项（" + id + "），已停止输出。");
            }
        }
        object divsObj;
        if (root.TryGetValue("divisions", out divsObj)) {
            var arr = divsObj as System.Collections.IEnumerable;
            if (arr != null) foreach (object item in arr) {
                var d = item as Dictionary<string, object>;
                if (d == null) continue;
                string id = d.ContainsKey("id") ? Convert.ToString(d["id"]) : "";
                if (!IsReleasedDivision(id))
                    throw new InvalidOperationException("正式模式检测到非白名单师团（" + id + "），已停止输出。");
                string dlc = d.ContainsKey("dlc") ? Convert.ToString(d["dlc"]) : "";
                if (!string.IsNullOrEmpty(dlc) && !IsReleasedDlc(dlc))
                    throw new InvalidOperationException("正式模式检测到未发布 DLC 归属（" + dlc + "），已停止输出。");
            }
        }
        object unitsObj;
        if (root.TryGetValue("units", out unitsObj)) {
            var arr = unitsObj as System.Collections.IEnumerable;
            if (arr != null) foreach (object item in arr) {
                var u = item as Dictionary<string, object>;
                if (u == null || !u.ContainsKey("dlc")) continue;
                string dlcStr = Convert.ToString(u["dlc"]);
                if (!string.IsNullOrEmpty(dlcStr)) {
                    foreach (string tok in dlcStr.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                        if (!IsReleasedDlc(tok))
                            throw new InvalidOperationException("正式模式检测到单位携带未发布 DLC 标签（" + tok + "），已停止输出。");
                }
            }
        }
        object tldrObj;
        if (root.TryGetValue("tldr", out tldrObj)) {
            var tldr = tldrObj as Dictionary<string, object>;
            if (tldr != null && tldr.ContainsKey("sections")) {
                var secs = tldr["sections"] as System.Collections.IEnumerable;
                if (secs != null) foreach (object sObj in secs) {
                    var sec = sObj as Dictionary<string, object>;
                    if (sec == null || !sec.ContainsKey("entries")) continue;
                    var entries = sec["entries"] as System.Collections.IEnumerable;
                    if (entries != null) foreach (object eObj in entries) {
                        var e = eObj as Dictionary<string, object>;
                        if (e == null) continue;
                        if (e.ContainsKey("relatedDivisionIds")) {
                            var rds = e["relatedDivisionIds"] as System.Collections.IEnumerable;
                            if (rds != null) foreach (object rd in rds) {
                                string id = Convert.ToString(rd);
                                if (!string.IsNullOrEmpty(id) && !IsReleasedDivision(id))
                                    throw new InvalidOperationException("正式模式摘要检测到非白名单师团（" + id + "），已停止输出。");
                            }
                        }
                        if (e.ContainsKey("dlcs")) {
                            var ds = e["dlcs"] as System.Collections.IEnumerable;
                            if (ds != null) foreach (object dk in ds) {
                                string id = Convert.ToString(dk);
                                if (!string.IsNullOrEmpty(id) && !IsReleasedDlc(id))
                                    throw new InvalidOperationException("正式模式摘要检测到未发布 DLC（" + id + "），已停止输出。");
                            }
                        }
                    }
                }
            }
        }
    }

    static string FilterReleasedDlcList(string dlcStr)
    {
        if (string.IsNullOrEmpty(dlcStr)) return "";
        var kept = new List<string>();
        foreach (string tok in dlcStr.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            if (IsReleasedDlc(tok) && !kept.Contains(tok)) kept.Add(tok);
        return string.Join(" ", kept.ToArray());
    }

    static List<object> BuildWeapons(NoteResult r)
    {
        var map = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in r.UnitChanges)
        {
            UnitChange u = kv.Value;
            if (u == null || u.Changes == null) continue;
            foreach (Chg c in u.Changes)
            {
                if (c == null || c.Zh == null || !c.Zh.StartsWith("<b>", StringComparison.Ordinal)) continue;
                string wid = WeaponIdOf(c.Zh, c.En);
                if (string.IsNullOrEmpty(wid)) continue;
                Dictionary<string, object> w;
                if (!map.TryGetValue(wid, out w))
                {
                    w = new Dictionary<string, object> {
                        { "weaponId", wid }, { "unitIds", new List<object>() },
                        { "relatedCountries", new List<object>() }, { "changeCount", 0 },
                        { "fields", new List<object>() }, { "polarity", "neutral" }
                    };
                    map[wid] = w;
                }
                List<object> uids = w["unitIds"] as List<object>;
                if (!uids.Contains(u.Id)) uids.Add(u.Id);
                foreach (string ctry in CountriesOfUnit(r, u)) if (!((List<object>)w["relatedCountries"]).Contains(ctry)) ((List<object>)w["relatedCountries"]).Add(ctry);
                w["changeCount"] = Convert.ToInt32(w["changeCount"]) + 1;
                string f = FieldOf(c.Zh, c.En);
                List<object> fields = w["fields"] as List<object>;
                if (!string.IsNullOrEmpty(f) && !fields.Contains(f)) fields.Add(f);
                w["polarity"] = CombinePolarity(Convert.ToString(w["polarity"]), c.Cls);
            }
        }
        List<object> list = new List<object>(map.Values);
        list.Sort(delegate(object a, object b) { return string.Compare(Convert.ToString(((Dictionary<string, object>)a)["weaponId"]), Convert.ToString(((Dictionary<string, object>)b)["weaponId"]), StringComparison.Ordinal); });
        return list;
    }

    static Dictionary<string, object> PackChange(Chg c, string entityType, string entityId, string kind, string weaponId)
    {
        string field = FieldOf(c.Zh, c.En);
        string oldValue = null, newValue = null;
        SplitOldNew(c.Zh, c.En, out oldValue, out newValue);
        Dictionary<string, object> d = new Dictionary<string, object> {
            { "entityType", entityType }, { "entityId", entityId ?? "" },
            { "changeKind", kind }, { "field", field ?? "" },
            { "oldValue", oldValue }, { "newValue", newValue }, { "delta", null }, { "valueReliability", "display-text-only" },
            { "polarity", string.IsNullOrEmpty(c.Cls) ? "neutral" : c.Cls },
            { "zh", c.Zh ?? "" }, { "en", c.En ?? "" },
            { "cls", string.IsNullOrEmpty(c.Cls) ? "neutral" : c.Cls }
        };
        if (!string.IsNullOrEmpty(weaponId)) d["weaponId"] = weaponId;
        return d;
    }

    static void SplitOldNew(string zh, string en, out string oldValue, out string newValue)
    {
        oldValue = null; newValue = null;
        string s = StripTags(zh ?? "");
        int i = s.IndexOf('：'); if (i < 0) i = s.IndexOf(':');
        string tail = i >= 0 ? s.Substring(i + 1) : s;
        string[] parts = tail.Split(new string[] { "→", "->" }, StringSplitOptions.None);
        if (parts.Length >= 2)
        {
            oldValue = parts[0].Trim();
            newValue = parts[parts.Length - 1].Trim();
            return;
        }
        // "新增专长：x" / "运输载具：新增 x" has no arrow; keep the payload as newValue only.
        if (i >= 0 && tail.Trim().Length > 0) newValue = tail.Trim();
    }

    static string ChangeKindOf(Chg c)
    {
        if (c == null) return "stat_change";
        if (c.Zh != null && c.Zh.StartsWith("<b>", StringComparison.Ordinal)) return "weapon_change";
        string f = FieldOf(c.Zh, c.En);
        return IsRuleField(f) ? "rule_change" : "stat_change";
    }

    static void CountPolarity(Dictionary<string, object> pc, ref int good, ref int bad, ref int neutral)
    {
        string p = Convert.ToString(pc["polarity"]);
        if (p == "good") good++; else if (p == "bad") bad++; else neutral++;
    }

    static string CoalitionOf(string country)
    {
        return string.IsNullOrEmpty(country) ? "" : TldrCoal(country);
    }

    static List<string> CountriesOfUnit(NoteResult r, UnitChange u)
    {
        var list = new List<string>();
        if (u != null && !string.IsNullOrEmpty(u.Country)) list.Add(u.Country);
        if (u != null && !string.IsNullOrEmpty(u.Id))
        {
            foreach (var kv in r.NewDivUnits)
                if (!r.HiddenDivs.Contains(kv.Key) && kv.Value != null && kv.Value.Contains(u.Id))
                {
                    string c = DivCountry(kv.Key);
                    if (!string.IsNullOrEmpty(c) && !list.Contains(c)) list.Add(c);
                }
        }
        return list;
    }

    static Dictionary<string, object> BuildTldrJson(NoteResult r, Dictionary<string, string> divCN,
        HashSet<string> divSet, HashSet<string> globalUnitIds, HashSet<string> refUnitIds, bool devMode)
    {
        TldrData data = BuildTldrData(r, divCN);
        List<object> sections = new List<object>();
        foreach (TldrSection s in data.Sections)
        {
            var entries = new List<object>();
            foreach (TldrEntry e in s.Entries) {
                var units = e.RelatedUnitIds.FindAll(id => globalUnitIds.Contains(id) || refUnitIds.Contains(id));
                var divisions = e.RelatedDivisionIds.FindAll(id => divSet.Contains(id) && (devMode || r.HiddenDivs == null || !r.HiddenDivs.Contains(id)));
                var dlcs = devMode ? e.Dlcs : e.Dlcs.FindAll(id => IsReleasedDlc(id));
                bool compact = true;
                if (e.EntityType == "unit" && e.ChangeKind == "entity_added")
                    compact = e.RelatedDivisionIds.Exists(id => !r.DivAdded.Contains(id) && !r.HiddenDivs.Contains(id));
                entries.Add(new Dictionary<string,object> {
                    {"entityType", e.EntityType}, {"entityIds", e.EntityIds}, {"changeKind", e.ChangeKind},
                    {"polarity", e.Polarity}, {"entityCountry", e.EntityCountry}, {"relatedCountries", e.RelatedCountries},
                    {"isGlobal", e.IsGlobal}, {"coalition", e.Coalition}, {"relatedDivisionIds", divisions},
                    {"relatedUnitIds", units}, {"dlcs", dlcs}, {"field", e.Field}, {"weaponId", e.WeaponId},
                    {"zh", e.Zh}, {"en", e.En}, {"legacyCls", e.LegacyCls}, {"legacyUnitName", e.LegacyUnitName},
                    {"itemCount", 1}, {"fields", string.IsNullOrEmpty(e.Field) ? new string[0] : new[]{e.Field}},
                    {"compact", compact}
                });
            }
            sections.Add(new Dictionary<string, object> {
                { "coalition", s.Coalition }, { "zh", s.Zh }, { "en", s.En }, { "entries", entries }
            });
        }
        return new Dictionary<string, object> {
            { "schemaVersion", TldrSchemaVersion }, { "sections", sections }
        };
    }

    static void AddUniqueObj(List<object> list, List<string> values)
    {
        if (values == null) return;
        foreach (string x in values)
        {
            if (string.IsNullOrEmpty(x) || list.Contains(x)) continue;
            list.Add(x);
        }
    }
}
