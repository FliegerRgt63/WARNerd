using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

internal sealed class SourceWeapon
{
    public string Ammo;
    public string Caliber;
    public string Type;
    public string TraitsRaw;
    public string WeaponIdOverride;
    public string DamageFamilyOverride;
    public int? DamageFamilyIndexOverride;
    public string DecayTableOverride;
    public int Nb = 1;
    public double? Salvo;
    public double? TotalAmmo;
    public double? Penetration;
    public double? SplashSupp;
    public double? DispMin;
    public double? DispMax;
    public Dictionary<string, double> Params = new Dictionary<string, double>(StringComparer.Ordinal);
}

internal sealed class SourceUnit
{
    public string Id;
    public string NameToken;
    public string CountryRaw;
    public string CoalitionRaw;
    public string Factory;
    public string XpPack;
    public bool IsBuilding;
    public AttributeSet Attributes = new AttributeSet();
    public List<string> Specialties = new List<string>();
    public List<string> Skills = new List<string>();
    public List<SourceWeapon> Weapons = new List<SourceWeapon>();
}

internal sealed class SnapshotData
{
    public Dictionary<string, SourceUnit> Units = new Dictionary<string, SourceUnit>(StringComparer.Ordinal);
    public Dictionary<string, List<SourceWeapon>> Weapons = new Dictionary<string, List<SourceWeapon>>(StringComparer.Ordinal);
    public Dictionary<string, string> Tokens = new Dictionary<string, string>(StringComparer.Ordinal);
}

internal static class PublicSnapshotLoader
{
    const int MaxSnapshotBytes = 128 * 1024 * 1024;

    public static SnapshotData Load(string path)
    {
        if (String.IsNullOrEmpty(path) || !File.Exists(path)) throw ExportErrors.Schema("snapshot-missing");
        byte[] bytes = SafeIO.ReadBounded(path, MaxSnapshotBytes, "snapshot-read", false);
        string text;
        try { text = TextAndHash.DecodeStrict(bytes, true, false); }
        catch (Exception) { throw ExportErrors.Schema("snapshot-text"); }
        try
        {
            var root = JsonCodec.AsObject(JsonCodec.Parse(text));
            var units = JsonCodec.AsArray(root["units"]);
            object weaponsObj, tokensObj;
            if (!root.TryGetValue("weapons", out weaponsObj) || !(weaponsObj is Dictionary<string, object>)
                || !root.TryGetValue("tokens", out tokensObj) || !(tokensObj is Dictionary<string, object>))
                throw new JsonParseException("snapshot-top");
            var snap = new SnapshotData();
            foreach (object item in units)
            {
                var d = JsonCodec.AsObject(item);
                string id = JsonCodec.AsString(d["i"]);
                if (String.IsNullOrEmpty(id) || !id.StartsWith("Unit_", StringComparison.Ordinal) || id.Length <= 5)
                    continue;
                if (snap.Units.ContainsKey(id)) throw new JsonParseException("unit-duplicate");
                SourceUnit u = ParseSnapshotUnit(id, d);
                snap.Units[id] = u;
            }

            var weaponsRoot = (Dictionary<string, object>)weaponsObj;
            foreach (KeyValuePair<string, object> kv in weaponsRoot)
            {
                if (!snap.Units.ContainsKey(kv.Key)) continue;
                List<object> list = JsonCodec.AsArray(kv.Value);
                var ws = new List<SourceWeapon>();
                foreach (object wi in list) ws.Add(ParseSnapshotWeapon(JsonCodec.AsObject(wi)));
                snap.Weapons[kv.Key] = ws;
            }
            foreach (KeyValuePair<string, object> kv in (Dictionary<string, object>)tokensObj)
            {
                string val = kv.Value as string;
                if (val == null) throw new JsonParseException("token-type");
                snap.Tokens[kv.Key] = val;
            }
            return snap;
        }
        catch (ExportException) { throw; }
        catch (Exception)
        {
            throw ExportErrors.Schema("snapshot-schema");
        }
    }

    static SourceUnit ParseSnapshotUnit(string id, Dictionary<string, object> d)
    {
        var u = new SourceUnit();
        u.Id = id;
        u.NameToken = EmptyToNull(JsonCodec.OptString(d, "n"));
        u.CoalitionRaw = EmptyToNull(JsonCodec.OptString(d, "co"));
        u.CountryRaw = EmptyToNull(JsonCodec.OptString(d, "c"));
        u.Factory = EmptyToNull(JsonCodec.OptString(d, "f"));
        u.XpPack = EmptyToNull(JsonCodec.OptString(d, "xp"));
        AttributeSet a = u.Attributes;
        a.ArmorFront = ParseArmorText(EmptyToNull(JsonCodec.OptString(d, "aF")));
        a.ArmorSides = ParseArmorText(EmptyToNull(JsonCodec.OptString(d, "aS")));
        a.ArmorRear = ParseArmorText(EmptyToNull(JsonCodec.OptString(d, "aR")));
        a.ArmorTop = ParseArmorText(EmptyToNull(JsonCodec.OptString(d, "aT")));
        a.Era = ParseNullableBoolField(d, "era");
        a.AaRadar = ParseAaRadarField(d, "aa");
        a.BombMode = EmptyToNull(JsonCodec.OptString(d, "bm"));
        a.Price = OptInteger(d, "p");
        a.Hp = JsonCodec.OptNumber(d, "hp");
        a.Speed = JsonCodec.OptNumber(d, "s");
        a.RoadSpeed = JsonCodec.OptNumber(d, "rs");
        a.FuelCapacity = JsonCodec.OptNumber(d, "fuel");
        a.FuelMoveDuration = JsonCodec.OptNumber(d, "fdur");
        a.Concealment = JsonCodec.OptNumber(d, "con");
        a.DeployTime = JsonCodec.OptNumber(d, "dt");
        a.PackTime = JsonCodec.OptNumber(d, "pt");
        a.SupplyCapacity = JsonCodec.OptNumber(d, "sup");
        a.Dangerousness = JsonCodec.OptNumber(d, "dan");
        a.Ecm = JsonCodec.OptNumber(d, "ecm");
        a.VisionStandard = JsonCodec.OptNumber(d, "vS");
        a.VisionLow = JsonCodec.OptNumber(d, "vL");
        a.VisionHigh = JsonCodec.OptNumber(d, "vH");
        a.OpticStandard = JsonCodec.OptNumber(d, "oS");
        a.OpticLow = JsonCodec.OptNumber(d, "oL");
        a.OpticHigh = JsonCodec.OptNumber(d, "oH");
        a.OpticAntiRadar = JsonCodec.OptNumber(d, "oAR");
        a.AltGRU = JsonCodec.OptNumber(d, "alt");
        a.PlaneSpeed = JsonCodec.OptNumber(d, "ps");
        a.AgilityGRU = JsonCodec.OptNumber(d, "agi");
        a.FlyAltGRU = JsonCodec.OptNumber(d, "fa");
        a.NearGroundAltGRU = JsonCodec.OptNumber(d, "na");
        a.BombDist = JsonCodec.OptStringNumber(d, "bd");
        a.BombTime = JsonCodec.OptStringNumber(d, "bt");
        u.Specialties = OptStringArray(d, "sp");
        u.Skills = OptStringArray(d, "sk");
        return u;
    }

    static SourceWeapon ParseSnapshotWeapon(Dictionary<string, object> d)
    {
        var w = new SourceWeapon();
        w.Ammo = JsonCodec.AsString(d["a"]);
        if (String.IsNullOrWhiteSpace(w.Ammo)) throw new JsonParseException("weapon-ammo");
        double? nb = JsonCodec.OptNumber(d, "nb");
        if (nb.HasValue) w.Nb = JsonCodec.AsInt(nb.Value, "weapon-count");
        if (w.Nb < 1) throw new JsonParseException("weapon-count-range");
        w.Salvo = JsonCodec.OptNumber(d, "sv");
        w.TotalAmmo = JsonCodec.OptNumber(d, "ta");
        w.Penetration = JsonCodec.OptNumber(d, "pn");
        w.SplashSupp = JsonCodec.OptNumber(d, "sps");
        w.DispMin = JsonCodec.OptNumber(d, "dmn");
        w.DispMax = JsonCodec.OptNumber(d, "dmx");
        w.Caliber = EmptyToNull(JsonCodec.OptString(d, "cl"));
        w.Type = EmptyToNull(JsonCodec.OptString(d, "tp"));
        w.TraitsRaw = EmptyToNull(JsonCodec.OptString(d, "tr"));
        w.WeaponIdOverride = EmptyToNull(JsonCodec.OptString(d, "weaponId"));
        w.DamageFamilyOverride = FirstNonEmpty(
            JsonCodec.OptString(d, "ArmeFam"), JsonCodec.OptString(d, "damageFamily"));
        string idx1 = TryNumberString(d, "ArmeIndex");
        string idx2 = TryNumberString(d, "damageFamilyIndex");
        string idx = !String.IsNullOrEmpty(idx1) ? idx1 : idx2;
        if (!String.IsNullOrEmpty(idx))
        {
            int n;
            if (!Int32.TryParse(idx, NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                throw new JsonParseException("damage-family-index");
            w.DamageFamilyIndexOverride = n;
        }
        w.DecayTableOverride = FirstNonEmpty(
            JsonCodec.OptString(d, "DecayRef"), JsonCodec.OptString(d, "decayTableId"));
        object prObj;
        if (d.TryGetValue("pr", out prObj) && prObj != null)
        {
            var pr = JsonCodec.AsObject(prObj);
            foreach (KeyValuePair<string, object> kv in pr)
            {
                if (kv.Value == null) continue;
                if (!(kv.Value is double)) throw new JsonParseException("weapon-param-type");
                double v = (double)kv.Value;
                if (Double.IsNaN(v) || Double.IsInfinity(v)) throw new JsonParseException("weapon-param-range");
                w.Params[kv.Key] = v;
            }
        }
        return w;
    }

    static List<string> OptStringArray(Dictionary<string, object> d, string key)
    {
        object v;
        var result = new List<string>();
        if (!d.TryGetValue(key, out v) || v == null) return result;
        List<object> arr = JsonCodec.AsArray(v);
        foreach (object item in arr)
        {
            string s = item as string;
            if (s == null) throw new JsonParseException("string-array-item");
            result.Add(s);
        }
        return result;
    }

    static long? OptInteger(Dictionary<string, object> d, string key)
    {
        double? n = JsonCodec.OptNumber(d, key);
        if (!n.HasValue) return null;
        double v = n.Value;
        if (Double.IsNaN(v) || Double.IsInfinity(v) || v != Math.Truncate(v)
            || v < Int64.MinValue || v > Int64.MaxValue) throw new JsonParseException("integer-field");
        return (long)v;
    }

    static string TryNumberString(Dictionary<string, object> d, string key)
    {
        object v;
        if (!d.TryGetValue(key, out v) || v == null) return null;
        if (v is double) return ((double)v).ToString("R", CultureInfo.InvariantCulture);
        return v as string;
    }

    static bool? ParseNullableBoolField(Dictionary<string, object> d, string key)
    {
        object v;
        if (!d.TryGetValue(key, out v) || v == null) return null;
        if (v is bool) return (bool)v;
        string s = v as string;
        if (s == null) throw new JsonParseException("bool-field");
        if (s.Length == 0) return null;
        if (String.Equals(s, "true", StringComparison.OrdinalIgnoreCase)) return true;
        if (String.Equals(s, "false", StringComparison.OrdinalIgnoreCase)) return false;
        return null;
    }

    static bool ParseAaRadarField(Dictionary<string, object> d, string key)
    {
        object v;
        if (!d.TryGetValue(key, out v) || v == null) return false;
        if (v is bool) return (bool)v;
        string s = v as string;
        if (s == null) throw new JsonParseException("aa-field");
        if (s == "1" || String.Equals(s, "true", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    internal static ArmorValue ParseArmorText(string raw)
    {
        if (String.IsNullOrEmpty(raw)) return null;
        int sep = raw.LastIndexOf(':');
        if (sep <= 0 || sep >= raw.Length - 1) return null;
        string family = raw.Substring(0, sep);
        int index;
        if (!Int32.TryParse(raw.Substring(sep + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out index))
            return null;
        return new ArmorValue { Family = family, Index = index };
    }

    internal static string EmptyToNull(string value)
    {
        return String.IsNullOrEmpty(value) ? null : value;
    }

    internal static string FirstNonEmpty(string a, string b)
    {
        if (!String.IsNullOrEmpty(a)) return a;
        return String.IsNullOrEmpty(b) ? null : b;
    }
}
