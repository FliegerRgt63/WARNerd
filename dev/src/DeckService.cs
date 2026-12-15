using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

public class DeckUnitData
{
    public string Id;
    public string Name;
    public string Factory;
    public int Price;
    public string Token;
}

public class DeckRuleData
{
    public int MaxPack;
    public bool MaxPackKnown;
    public int NumInPack;
    public bool[] Vet;
    public double[] Xp = new double[0];
    public bool WithoutTransport;
    public List<string> Transports = new List<string>();
}

/// <summary>组卡数据服务：快照 units/tokens（无快照时回退 TacticalUnits）+ BuildingDescriptors（FOB）+ DivisionRules + DivisionCostMatrix。</summary>
public static class DeckService
{
    static string loadedDir;
    static string loadedKey;
    static Dictionary<string, DeckUnitData> units;
    static Dictionary<string, string> tokens;
    static Dictionary<string, Dictionary<string, DeckRuleData>> rules;
    static Dictionary<string, Dictionary<string, int[]>> costs;

    public static string LastError;
    public static int DebugUnits, DebugRules;

    static readonly string[] SlotOrder = { "Logistic", "Infantry", "Tanks", "Recons", "Art", "DCA", "Helis", "Planes", "Defense" };

    public static List<Slot> LoadSlots(DivisionItem div, out string error)
    {
        error = null;
        if (div == null) { error = "师团为空"; return null; }
        EnsureLoaded();
        if (LastError != null) { error = LastError; return null; }

        Dictionary<string, DeckRuleData> r;
        if (div.RuleName == null || !rules.TryGetValue(div.Id, out r))
        {
            // 兼容 RuleName 与 CfgName 不一致的情况
            string key = div.RuleName == null ? null : div.RuleName.Replace("Descriptor_Deck_Division_", "").Replace("_Rule", "");
            if (key == null || !rules.TryGetValue(key, out r))
            {
                error = "找不到 DivisionRule：" + div.Id;
                return null;
            }
        }

        Dictionary<string, int[]> cm;
        if (!costs.TryGetValue(div.CostMatrix, out cm))
        {
            error = "找不到成本矩阵：" + div.CostMatrix;
            return null;
        }

        Dictionary<string, Slot> byName = new Dictionary<string, Slot>();
        List<Slot> list = new List<Slot>();
        foreach (string name in SlotOrder)
        {
            int[] arr;
            if (!cm.TryGetValue(name, out arr)) continue;
            Slot s = new Slot();
            s.Name = name;
            s.Costs = arr;
            s.Pool = new PoolUnit[0];
            byName[name] = s;
            list.Add(s);
        }

        foreach (KeyValuePair<string, DeckRuleData> kv in r)
        {
            DeckUnitData u;
            if (!units.TryGetValue(kv.Key, out u)) continue;
            if (u.Factory == null || !byName.ContainsKey(u.Factory)) continue;

            DeckRuleData rr = kv.Value;
            PoolUnit p = new PoolUnit();
            p.UnitId = u.Id;
            p.Name = u.Name;
            p.UnitPrice = u.Price;
            p.MaxPack = rr.MaxPack;
            p.MaxPackKnown = rr.MaxPackKnown;
            p.NumInPack = rr.NumInPack;
            p.WithoutTransport = rr.WithoutTransport;
            p.Vet = rr.Vet;
            p.Quantities = new int[p.Vet.Length];
            for (int i = 0; i < p.Quantities.Length; i++)
            {
                if (!p.Vet[i] || i >= rr.Xp.Length || rr.Xp[i] <= 0) continue;
                p.Quantities[i] = (int)Math.Round(rr.NumInPack * rr.Xp[i], MidpointRounding.AwayFromZero);
            }
            for (int i = 0; i < rr.Transports.Count; i++)
            {
                string tid = rr.Transports[i];
                DeckUnitData tu;
                if (!units.TryGetValue(tid, out tu)) continue;
                p.Transports.Add(tu.Name);
                p.TransportPrices.Add(tu.Price);
                p.TransportIds.Add(tu.Id);
            }
            if (p.Transports.Count > 0)
            {
                p.Transport = p.Transports[0];
                p.TransportPrice = p.TransportPrices[0];
                p.SelectedTransport = 0;
            }
            else p.SelectedTransport = -1;
            p.SelectedVet = 0;
            for (int i = 0; i < p.Vet.Length; i++)
                if (p.Vet[i]) { p.SelectedVet = i; break; }

            Slot slot = byName[u.Factory];
            List<PoolUnit> pool = new List<PoolUnit>(slot.Pool);
            pool.Add(p);
            slot.Pool = pool.ToArray();
        }

        foreach (Slot s in list)
        {
            Array.Sort(s.Pool, delegate(PoolUnit a, PoolUnit b)
            {
                return string.Compare(a.Name, b.Name, StringComparison.CurrentCulture);
            });
        }

        List<Slot> usable = new List<Slot>();
        foreach (Slot s in list) if (s.Pool.Length > 0) usable.Add(s);

        if (usable.Count == 0) { error = "该师团没有可组卡栏位"; return null; }
        return usable;
    }

    static void EnsureLoaded()
    {
        string key = (AppState.CurrentVersion ?? "") + "|" + (DivisionCatalog.VersionDir ?? "");
        if (loadedKey == key) return;
        loadedKey = key;
        loadedDir = DivisionCatalog.VersionDir;
        LastError = null;
        units = new Dictionary<string, DeckUnitData>();
        tokens = new Dictionary<string, string>();
        rules = new Dictionary<string, Dictionary<string, DeckRuleData>>();
        costs = new Dictionary<string, Dictionary<string, int[]>>();

        if (loadedDir == null) { LastError = "未找到版本目录"; return; }
        try
        {
            string dir = loadedDir;
            SnapshotBundle snap = null;
            try { snap = SnapshotService.LoadCache(AppState.CurrentVersion); } catch { }
            if (snap == null || snap.Data == null) snap = SnapshotService.LoadDir(dir);

            if (snap != null && snap.Data != null)
            {
                tokens = snap.Tokens ?? new Dictionary<string, string>();
                foreach (PatchNotesCore.UnitInfo ui in snap.Data.Units.Values) AddUnit(ui);
                if (!string.IsNullOrEmpty(snap.SourceDir)) dir = snap.SourceDir;
            }
            else
            {
                // 无快照时退回旧路径（较慢，但不改行为）
                string mods = Path.GetFullPath(Path.Combine(dir, ".."));
                LoadTokens(Path.Combine(mods, @"ExampleAssets\Localisation\UNITS.csv"));
                LoadUnits(Path.Combine(dir, @"GameData\Generated\Gameplay\TacticalUnits.ndf"));
            }

            // 快照不含 FOB（建筑描述符），单独并入；支持真实目录与内置 deckdata.zip
            string bldTxt = SnapshotStore.ReadDeckText(dir, "Gfx/BuildingDescriptors.ndf");
            if (!string.IsNullOrEmpty(bldTxt)) LoadUnitsText(bldTxt);
            string rulesTxt = SnapshotStore.ReadDeckText(dir, "Decks/DivisionRules.ndf");
            if (!string.IsNullOrEmpty(rulesTxt)) LoadRulesText(rulesTxt);
            string costsTxt = SnapshotStore.ReadDeckText(dir, "Decks/DivisionCostMatrix.ndf");
            if (!string.IsNullOrEmpty(costsTxt)) LoadCostsText(costsTxt);
            loadedDir = dir;
            DebugUnits = units.Count;
            DebugRules = rules.Count;
        }
        catch (Exception ex)
        {
            LastError = ex.GetType().Name + ": " + ex.Message;
        }
    }

    static void AddUnit(PatchNotesCore.UnitInfo u)
    {
        if (u == null || string.IsNullOrEmpty(u.Id)) return;
        DeckUnitData d = new DeckUnitData();
        d.Id = u.Id.StartsWith("Unit_", StringComparison.Ordinal) ? u.Id.Substring(5) : u.Id;
        d.Factory = u.Factory;
        d.Token = u.NameToken;
        d.Name = u.Display(tokens);
        int price;
        if (!string.IsNullOrEmpty(u.Price) && int.TryParse(u.Price, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out price))
            d.Price = price;
        units[d.Id] = d;
    }

    static void LoadTokens(string path)
    {
        if (!File.Exists(path)) return;
        foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
        {
            Match m = Regex.Match(raw.TrimEnd('\r', '\n'), "^\"([^\"]+)\";\"(.*)\"$");
            if (m.Success) tokens[m.Groups[1].Value] = m.Groups[2].Value;
        }
    }

    static void LoadUnits(string path)
    {
        if (!File.Exists(path)) return;
        LoadUnitsText(File.ReadAllText(path, Encoding.UTF8));
    }

    static void LoadUnitsText(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        MatchCollection starts = Regex.Matches(text, @"export Descriptor_Unit_([\w\-]+) is TEntityDescriptor");
        for (int i = 0; i < starts.Count; i++)
        {
            Match m = starts[i];
            int end = i + 1 < starts.Count ? starts[i + 1].Index : text.Length;
            string body = text.Substring(m.Index, end - m.Index);

            DeckUnitData u = new DeckUnitData();
            u.Id = m.Groups[1].Value;
            Match fac = Regex.Match(body, @"FactoryType\s*=\s*Factory/(\w+)");
            u.Factory = fac.Success ? fac.Groups[1].Value : null;
            Match tok = Regex.Match(body, @"NameToken\s*=\s*'([^']+)'");
            u.Token = tok.Success ? tok.Groups[1].Value : null;

            Match price = Regex.Match(body, @"Resource_CommandPoints\s*=\s*([-+]?\d+(?:\.\d+)?)");
            if (!price.Success) price = Regex.Match(body, @"Resource_CommandPoints,\s*([-+]?\d+(?:\.\d+)?)");
            if (price.Success)
            {
                double d;
                if (double.TryParse(price.Groups[1].Value, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out d))
                    u.Price = (int)Math.Round(d);
            }

            string display;
            if (u.Token != null && tokens.TryGetValue(u.Token, out display) && !string.IsNullOrEmpty(display)) { }
            else
            {
                Match cls = Regex.Match(body, @"ClassNameForDebug\s*=\s*'([^']+)'");
                if (cls.Success && cls.Groups[1].Value.StartsWith("Building_FOB_"))
                    display = "FOB (" + cls.Groups[1].Value.Substring("Building_FOB_".Length) + ")";
                else display = u.Id;
            }
            u.Name = display;

            units[u.Id] = u;
        }
    }

    static void LoadRulesText(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        foreach (Match m in Regex.Matches(text, @"Descriptor_Deck_Division_(\w+)_Rule\s+is\s+TDeckDivisionRule\s*\("))
        {
            string div = m.Groups[1].Value;
            string body = Balanced(text, m.Index + m.Length - 1);
            Dictionary<string, DeckRuleData> map = new Dictionary<string, DeckRuleData>();

            foreach (Match um in Regex.Matches(body, @"TDeckUniteRule\s*\("))
            {
                string ub = Balanced(body, um.Index + um.Length - 1);
                Match mu = Regex.Match(ub, @"UnitDescriptor\s*=\s*[^\s]*/([\w\-]+)");
                if (!mu.Success) continue;
                string uid = mu.Groups[1].Value.Replace("Descriptor_Unit_", "");

                DeckRuleData r = new DeckRuleData();
                Match mp = Regex.Match(ub, @"MaxPackNumber\s*=\s*(\d+)");
                if (mp.Success) { r.MaxPack = int.Parse(mp.Groups[1].Value); r.MaxPackKnown = true; }
                Match ni = Regex.Match(ub, @"NumberOfUnitInPack\s*=\s*(\d+)");
                if (ni.Success) r.NumInPack = int.Parse(ni.Groups[1].Value);
                Match wot = Regex.Match(ub, @"AvailableWithoutTransport\s*=\s*(\w+)");
                r.WithoutTransport = wot.Success && wot.Groups[1].Value.ToLowerInvariant() == "true";
                Match xp = Regex.Match(ub, @"NumberOfUnitInPackXPMultiplier\s*=\s*\[([^\]]*)\]");
                List<double> mult = new List<double>();
                if (xp.Success)
                {
                    foreach (Match x in Regex.Matches(xp.Groups[1].Value, @"[-+]?\d*\.?\d+"))
                    {
                        double d;
                        if (double.TryParse(x.Value, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out d))
                            mult.Add(d);
                    }
                }
                r.Vet = new bool[Math.Max(4, mult.Count)];
                for (int i = 0; i < mult.Count && i < r.Vet.Length; i++) r.Vet[i] = mult[i] > 0;
                r.Xp = mult.ToArray();

                Match tl = Regex.Match(ub, @"AvailableTransportList\s*=\s*\[([\s\S]*?)\]");
                if (tl.Success)
                    foreach (Match t in Regex.Matches(tl.Groups[1].Value, @"Descriptor_Unit_([\w\-]+)"))
                        r.Transports.Add(t.Groups[1].Value);

                map[uid] = r;
            }
            rules[div] = map;
        }
    }

    static void LoadCostsText(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        foreach (Match m in Regex.Matches(text, @"MatrixCostName_(\w+)\s+is\s+MAP\s*\["))
        {
            string name = m.Groups[1].Value;
            string body = Balanced(text, m.Index + m.Length - 1, '[', ']');
            Dictionary<string, int[]> map = new Dictionary<string, int[]>();
            foreach (Match s in Regex.Matches(body, @"\(Factory/(\w+),\s*\[([^\]]*)\]\)"))
            {
                List<int> arr = new List<int>();
                foreach (Match n in Regex.Matches(s.Groups[2].Value, @"\d+")) arr.Add(int.Parse(n.Value));
                map[s.Groups[1].Value] = arr.ToArray();
            }
            costs[name] = map;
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
}
