using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

public class UnitRulePack
{
    public int? MaxPack;
    public int? PerPack;
    public double[] XpMul = new double[0];
    public List<string> Transports = new List<string>();
}

public class DivisionItem
{
    public string Id;        // CfgName
    public string Descriptor; // Descriptor_Deck_Division_xxx（不带前缀）
    public string RuleName;   // Descriptor_Deck_Division_xxx_Rule
    public string CostMatrix; // MatrixCostName_xxx（已去前缀）
    public string Zh;
    public string En;
    public string Country;
    public int MaxAP;

    public string Display
    {
        get { return (string.IsNullOrEmpty(Zh) ? Id : Zh) + "  /  " + (string.IsNullOrEmpty(En) ? Id : En); }
    }
}

/// <summary>从当前版本目录读“可组卡师团”（AP=50、有成本矩阵），中英文名分别来自 division-names.csv 与 UNITS.csv。</summary>
public static class DivisionCatalog
{
    public static string VersionDir;
    public static string LastError;
    public static string SourceLabel = "数据源：未绑定";

    public static List<DivisionItem> Load()
    {
        return LoadForSnapshot(AppState.CurrentVersion);
    }

    public static List<DivisionItem> LoadForSnapshot(string snapshotName)
    {
        LastError = null;
        try { PatchNotesCore.EnsureVisibilityPolicyReady(false); }
        catch (Exception ex) { LastError = ex.Message; VersionDir = null; SourceLabel = "数据源：公开策略不可用"; return new List<DivisionItem>(); }
        string ver = SnapshotStore.ResolveVersionDir(snapshotName);
        if (string.IsNullOrEmpty(ver))
        {
            if (SnapshotStore.HasDeckDataZip(snapshotName))
            {
                VersionDir = "deckzip:" + snapshotName;
                SourceLabel = "数据源：" + snapshotName + "（内置编制）";
                return LoadFromDir(VersionDir, snapshotName);
            }
            VersionDir = null;
            SourceLabel = "数据源：未绑定";
            LastError = SnapshotStore.LastError ?? "无法解析当前快照的版本目录";
            return new List<DivisionItem>();
        }
        VersionDir = ver;
        SourceLabel = "数据源：" + Path.GetFileName(ver);
        return LoadFromDir(ver, snapshotName);
    }

    static List<DivisionItem> LoadFromDir(string ver, string snapshotName)
    {
        try
        {
            string text = SnapshotStore.ReadDeckText(ver, "Decks/Divisions.ndf");
            if (string.IsNullOrEmpty(text)) { LastError = "版本数据源缺 Divisions.ndf：" + ver; return new List<DivisionItem>(); }

            Dictionary<string, string> tokens = new Dictionary<string, string>();
            if (!string.IsNullOrEmpty(snapshotName))
            {
                try
                {
                    SnapshotBundle snap = SnapshotService.LoadCache(snapshotName);
                    if (snap != null && snap.Tokens != null)
                        foreach (KeyValuePair<string, string> kv in snap.Tokens) tokens[kv.Key] = kv.Value;
                }
                catch { }
            }
            string mods = Path.GetFullPath(Path.Combine(Application.StartupPath, ".."));
            foreach (KeyValuePair<string, string> kv in LoadTokens(Path.Combine(mods, @"ExampleAssets\Localisation\UNITS.csv")))
                if (!tokens.ContainsKey(kv.Key)) tokens[kv.Key] = kv.Value;
            if (!ver.StartsWith("deckzip:", StringComparison.OrdinalIgnoreCase))
            {
                string verParent = Path.GetFullPath(Path.Combine(ver, ".."));
                foreach (KeyValuePair<string, string> kv in LoadTokens(Path.Combine(verParent, @"ExampleAssets\Localisation\UNITS.csv")))
                    if (!tokens.ContainsKey(kv.Key)) tokens[kv.Key] = kv.Value;
            }

            Dictionary<string, string> zhNames = PatchNotesCore.LoadDivisionNames();
            Dictionary<string, string> enOverrides = PatchNotesCore.LoadDivisionEnOverrides();

            MatchCollection blocks = Regex.Matches(text,
                @"export Descriptor_Deck_Division_(\w+)\s+is TDeckDivisionDescriptor\s*\((.*?)\r?\n\s*\)",
                RegexOptions.Singleline);

            List<DivisionItem> list = new List<DivisionItem>();
            foreach (Match m in blocks)
            {
                string body = m.Groups[2].Value;
                Match ap = Regex.Match(body, @"MaxActivationPoints\s*=\s*(\d+)");
                if (!ap.Success || ap.Groups[1].Value != "50") continue;

                Match cfg = Regex.Match(body, @"CfgName\s*=\s*'([^']+)'");
                string id = cfg.Success ? cfg.Groups[1].Value : m.Groups[1].Value;

                // Picker/catalog is a public projection: private divisions never leak into it.
                if (!PatchNotesCore.IsReleasedDivision(id)) continue;

                Match tok = Regex.Match(body, @"DivisionName\s*=\s*'([^']+)'");
                string token = tok.Success ? tok.Groups[1].Value : null;
                string en;
                if (enOverrides.TryGetValue(id, out en) && !string.IsNullOrEmpty(en)) { }
                else if (token != null && tokens.TryGetValue(token, out en) && !string.IsNullOrEmpty(en)) { }
                else en = id;

                string zh;
                if (!zhNames.TryGetValue(id, out zh) || string.IsNullOrEmpty(zh))
                {
                    string alias = Alias(id);
                    if (alias != id) zhNames.TryGetValue(alias, out zh);
                }
                if (string.IsNullOrEmpty(zh)) zh = en;

                Match ctry = Regex.Match(body, @"CountryId\s*=\s*""(\w+)""");
                Match cm = Regex.Match(body, @"CostMatrix\s*=\s*(\w+)");
                Match rule = Regex.Match(body, @"DivisionRule\s*=\s*(\w+)");
                DivisionItem d = new DivisionItem();
                d.Id = id;
                d.Descriptor = m.Groups[1].Value;
                d.RuleName = rule.Success && rule.Groups[1].Value != "nil" ? rule.Groups[1].Value : null;
                d.CostMatrix = cm.Success ? cm.Groups[1].Value.Replace("MatrixCostName_", "") : id;
                d.Zh = zh;
                d.En = en;
                d.Country = ctry.Success ? ctry.Groups[1].Value : "";
                d.MaxAP = 50;
                list.Add(d);
            }

            if (list.Count == 0) { LastError = "版本目录没有可组卡师团：" + ver; return new List<DivisionItem>(); }
            list.Sort(delegate(DivisionItem a, DivisionItem b)
            {
                int c = string.Compare(a.Zh, b.Zh, StringComparison.CurrentCulture);
                if (c != 0) return c;
                return string.Compare(a.En, b.En, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }
        catch (Exception ex)
        {
            LastError = "读取师团目录失败：" + ex.GetType().Name + ": " + ex.Message;
            return new List<DivisionItem>();
        }
    }

    static Dictionary<string, string> LoadTokens(string path)
    {
        Dictionary<string, string> map = new Dictionary<string, string>();
        try
        {
            if (!File.Exists(path)) return map;
            foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
            {
                string line = raw.TrimEnd('\r', '\n');
                Match m = Regex.Match(line, "^\"([^\"]+)\";\"(.*)\"$");
                if (!m.Success) continue;
                map[m.Groups[1].Value] = m.Groups[2].Value;
            }
        }
        catch { }
        return map;
    }

    static Dictionary<string, string> LoadZhNames(string path)
    {
        Dictionary<string, string> map = new Dictionary<string, string>();
        try
        {
            if (!File.Exists(path)) return map;
            bool header = true;
            foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
            {
                if (header) { header = false; continue; }
                string line = raw.Trim();
                if (line.Length == 0) continue;
                string[] parts = line.Split(',');
                if (parts.Length < 2) continue;
                string id = parts[0].Trim().TrimStart('\uFEFF');
                string zh = parts[1].Trim();
                if (id.Length > 0) map[id] = zh;
            }
        }
        catch { }
        return map;
    }

    static string Alias(string id)
    {
        // 游戏里是 TerrKdo，中文表里写作 TerrKo（与对比器同一处历史命名差异）
        if (id == "RFA_TerrKdo_Sud_multi") return "RFA_TerrKo_Sud_multi";
        return id;
    }

    static List<DivisionItem> Fallback()
    {
        List<DivisionItem> list = new List<DivisionItem>();
        list.Add(D("BEL_16e_Mecanisee_multi", "比利时第16装甲师", "16DE PANTSERDIVISION", "BEL"));
        list.Add(D("US_3rd_Arm_multi", "美国第3装甲师", "3RD ARMORED DIVISION", "US"));
        list.Add(D("SOV_79_Gds_Tank_multi", "苏联近卫第79坦克师", "79TH GUARDS TANK DIVISION", "SOV"));
        list.Add(D("RFA_5_Panzer_multi", "西德第5装甲师", "5. PANZERDIVISION", "RFA"));
        list.Add(D("UK_1st_Armoured_multi", "英国第1装甲师", "1ST ARMOURED DIVISION", "UK"));
        list.Add(D("FR_11e_Para_multi", "法国第11伞兵师", "11E DIVISION PARACHUTISTE", "FR"));
        list.Add(D("POL_1st_Armoured_multi", "波兰第1装甲师", "1ST ARMOURED DIVISION", "POL"));
        list.Add(D("RDA_Rugen_Gruppierung", "东德吕根集群", "RUGEN GRUPPIERUNG", "DDR"));
        return list;
    }

    static Dictionary<string, Dictionary<string, UnitRulePack>> ruleCache;
    static string ruleCacheDir;

    /// <summary>Read-only DivisionRules parse for DTO pack fields; DeckService itself stays untouched.</summary>
    public static Dictionary<string, UnitRulePack> LoadUnitRules(DivisionItem div)
    {
        if (div == null) return null;
        string dir = VersionDir;
        if (string.IsNullOrEmpty(dir)) return null;
        if (ruleCache == null || !string.Equals(ruleCacheDir, dir, StringComparison.OrdinalIgnoreCase))
        {
            ruleCacheDir = dir;
            ruleCache = new Dictionary<string, Dictionary<string, UnitRulePack>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string text = SnapshotStore.ReadDeckText(dir, "Decks/DivisionRules.ndf");
                if (!string.IsNullOrEmpty(text)) ParseUnitRules(text, ruleCache);
            }
            catch { }
        }
        string key = div.Id ?? "";
        if (!ruleCache.ContainsKey(key) && !string.IsNullOrEmpty(div.RuleName))
            key = div.RuleName.Replace("Descriptor_Deck_Division_", "").Replace("_Rule", "");
        Dictionary<string, UnitRulePack> hit;
        return ruleCache.TryGetValue(key, out hit) ? hit : null;
    }

    static void ParseUnitRules(string text, Dictionary<string, Dictionary<string, UnitRulePack>> map)
    {
        MatchCollection divs = Regex.Matches(text, @"Descriptor_Deck_Division_(\w+)_Rule\s+is\s+TDeckDivisionRule\s*\(");
        foreach (Match dm in divs)
        {
            string div = dm.Groups[1].Value;
            string body = Balanced(text, dm.Index + dm.Length - 1);
            Dictionary<string, UnitRulePack> rules = new Dictionary<string, UnitRulePack>(StringComparer.OrdinalIgnoreCase);
            MatchCollection units = Regex.Matches(body, @"TDeckUniteRule\s*\(");
            foreach (Match um in units)
            {
                string ub = Balanced(body, um.Index + um.Length - 1);
                Match mu = Regex.Match(ub, @"UnitDescriptor\s*=\s*[^\s]*/([\w\-]+)");
                if (!mu.Success) continue;
                string uid = mu.Groups[1].Value.Replace("Descriptor_Unit_", "");
                UnitRulePack r = new UnitRulePack();
                Match mp = Regex.Match(ub, @"MaxPackNumber\s*=\s*(\d+)");
                if (mp.Success) r.MaxPack = int.Parse(mp.Groups[1].Value);
                Match ni = Regex.Match(ub, @"NumberOfUnitInPack\s*=\s*(\d+)");
                if (ni.Success) r.PerPack = int.Parse(ni.Groups[1].Value);
                Match xp = Regex.Match(ub, @"NumberOfUnitInPackXPMultiplier\s*=\s*\[([^\]]*)\]");
                List<double> xs = new List<double>();
                if (xp.Success)
                    foreach (Match x in Regex.Matches(xp.Groups[1].Value, @"[-+]?\d*\.?\d+"))
                    {
                        double d;
                        if (double.TryParse(x.Value, System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out d)) xs.Add(d);
                    }
                r.XpMul = xs.ToArray();
                Match tl = Regex.Match(ub, @"AvailableTransportList\s*=\s*\[([\s\S]*?)\]");
                if (tl.Success)
                    foreach (Match t in Regex.Matches(tl.Groups[1].Value, @"Descriptor_Unit_([\w\-]+)"))
                        r.Transports.Add(t.Groups[1].Value);
                rules[uid] = r;
            }
            map[div] = rules;
        }
    }

    static string Balanced(string text, int openPos, char oc = '(', char cc = ')')
    {
        int depth = 0;
        for (int i = openPos; i < text.Length; i++)
        {
            if (text[i] == oc) depth++;
            else if (text[i] == cc)
            {
                depth--;
                if (depth == 0) return text.Substring(openPos + 1, i - openPos - 1);
            }
        }
        return text.Substring(openPos + 1);
    }

    static DivisionItem D(string id, string zh, string en, string country)
    {
        DivisionItem d = new DivisionItem();
        d.Id = id; d.Zh = zh; d.En = en; d.Country = country; d.MaxAP = 50;
        return d;
    }
}
