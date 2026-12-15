using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

public class CacheResult
{
    public PatchNotesCore.VersionData Data;
    public Dictionary<string, string> Tokens = new Dictionary<string, string>();
    public List<string> AvailableCountries = new List<string>();
}

/// <summary>P1 快照读取：与 Inspector 缓存 JSON 兼容。</summary>
public static class SnapshotIO
{
    public static CacheResult Load(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            string json = File.ReadAllText(path, Encoding.UTF8).TrimStart('\uFEFF');
            var result = new CacheResult();
            var vd = new PatchNotesCore.VersionData();
            int i = 0;
            i = json.IndexOf("\"units\":[", StringComparison.Ordinal);
            if (i < 0) return null;
            i += 9;
            while (i < json.Length && json[i] != ']')
            {
                if (json[i] != '{') { i++; continue; }
                var u = new PatchNotesCore.UnitInfo();
                i++;
                while (i < json.Length && json[i] != '}')
                {
                    if (json[i] == '"')
                    {
                        var key = ReadKey(json, ref i);
                        if (i < json.Length && json[i] == ':') i++;
                        switch (key)
                        {
                            case "i": u.Id = ReadStr(json, ref i); break;
                            case "n": u.NameToken = ReadStr(json, ref i); break;
                            case "co": u.Coalition = ReadStr(json, ref i); break;
                            case "c": u.Country = ReadStr(json, ref i); break;
                            case "p": u.Price = ReadNum(json, ref i); break;
                            case "hp": u.Hp = ReadNum(json, ref i); break;
                            case "s": u.Speed = ReadNum(json, ref i); break;
                            case "f": u.Factory = ReadStr(json, ref i); break;
                            case "rs": u.RoadSpeed = ReadNum(json, ref i); break;
                            case "aF": u.ArmorFront = ReadStr(json, ref i); break;
                            case "aS": u.ArmorSides = ReadStr(json, ref i); break;
                            case "aR": u.ArmorRear = ReadStr(json, ref i); break;
                            case "aT": u.ArmorTop = ReadStr(json, ref i); break;
                            case "era": u.Era = ReadStr(json, ref i); break;
                            case "ecm": u.Ecm = ReadNum(json, ref i); break;
                            case "dan": u.Dangerousness = ReadNum(json, ref i); break;
                            case "aa": u.AaRadar = ReadStr(json, ref i); break;
                            case "bm": u.BombMode = ReadStr(json, ref i); break;
                            case "bd": u.BombDist = ReadStr(json, ref i); break;
                            case "bt": u.BombTime = ReadStr(json, ref i); break;
                            case "fuel": u.FuelCapacity = ReadNum(json, ref i); break;
                            case "fdur": u.FuelMoveDuration = ReadNum(json, ref i); break;
                            case "con": u.Concealment = ReadNum(json, ref i); break;
                            case "dt": u.DeployTime = ReadNum(json, ref i); break;
                            case "pt": u.PackTime = ReadNum(json, ref i); break;
                            case "vS": u.VisionStandard = ReadNum(json, ref i); break;
                            case "vL": u.VisionLow = ReadNum(json, ref i); break;
                            case "vH": u.VisionHigh = ReadNum(json, ref i); break;
                            case "oS": u.OpticStandard = ReadNum(json, ref i); break;
                            case "oL": u.OpticLow = ReadNum(json, ref i); break;
                            case "oH": u.OpticHigh = ReadNum(json, ref i); break;
                            case "oAR": u.OpticAntiRadar = ReadNum(json, ref i); break;
                            case "alt": u.AltGRU = ReadNum(json, ref i); break;
                            case "ps": u.PlaneSpeed = ReadNum(json, ref i); break;
                            case "agi": u.AgilityGRU = ReadNum(json, ref i); break;
                            case "fa": u.FlyAltGRU = ReadNum(json, ref i); break;
                            case "na": u.NearGroundAltGRU = ReadNum(json, ref i); break;
                            case "sup": u.SupplyCapacity = ReadNum(json, ref i); break;
                            case "sp": u.Specialties = ReadStrArr(json, ref i); break;
                            case "xp": u.XpPack = ReadStr(json, ref i); break;
                            case "sk": u.SkillList = ReadStrArr(json, ref i); break;
                            default: SkipValue(json, ref i); break;
                        }
                    }
                    else i++;
                }
                i++;
                vd.Units[u.Id] = u;
            }
            i = json.IndexOf("\"weapons\":{", StringComparison.Ordinal);
            if (i >= 0)
            {
                i += 11;
                while (i < json.Length && json[i] != '}')
                {
                    if (json[i] == '"')
                    {
                        var uid = ReadStr(json, ref i);
                        if (i < json.Length && json[i] == ':') i++;
                        var wsList = new List<PatchNotesCore.WeaponSig>();
                        if (i < json.Length && json[i] == '[')
                        {
                            i++;
                            while (i < json.Length && json[i] != ']')
                            {
                                if (json[i] != '{') { i++; continue; }
                                var w = new PatchNotesCore.WeaponSig();
                                i++;
                                while (i < json.Length && json[i] != '}')
                                {
                                    if (json[i] == '"')
                                    {
                                        var key = ReadKey(json, ref i);
                                        if (i < json.Length && json[i] == ':') i++;
                                        switch (key)
                                        {
                                            case "a": w.Ammo = ReadStr(json, ref i); break;
                                            case "sv": w.Salvo = ReadDbl(json, ref i); break;
                                            case "nb": w.Nb = ReadInt(json, ref i); break;
                                            case "ta": w.TotalAmmo = ReadDbl(json, ref i); break;
                                            case "pn": w.Penetration = ReadDbl(json, ref i); break;
                                            case "sps": w.SplashSupp = ReadDbl(json, ref i); break;
                                            case "dmn": w.DispMin = ReadDbl(json, ref i); break;
                                            case "dmx": w.DispMax = ReadDbl(json, ref i); break;
                                            case "cl": w.Caliber = ReadStr(json, ref i); break;
                                            case "tp": w.Type = ReadStr(json, ref i); break;
                                            case "tr": w.Traits = ReadStr(json, ref i); break;
                                            case "pr":
                                                if (i < json.Length && json[i] == '{')
                                                {
                                                    i++;
                                                    while (i < json.Length && json[i] != '}')
                                                    {
                                                        if (json[i] == '"')
                                                        {
                                                            var k2 = ReadStr(json, ref i);
                                                            if (i < json.Length && json[i] == ':') i++;
                                                            var v2 = ReadDbl(json, ref i);
                                                            if (v2 != null) w.Params[k2] = v2.Value;
                                                        }
                                                        else i++;
                                                    }
                                                    i++;
                                                }
                                                break;
                                            default: SkipValue(json, ref i); break;
                                        }
                                    }
                                    else i++;
                                }
                                i++;
                                wsList.Add(w);
                            }
                            i++;
                        }
                        vd.Weapons[uid] = wsList;
                    }
                    else i++;
                }
            }
            i = json.IndexOf("\"tokens\":{", StringComparison.Ordinal);
            if (i >= 0)
            {
                i += 10;
                while (i < json.Length && json[i] != '}')
                {
                    if (json[i] == '"')
                    {
                        var k2 = ReadStr(json, ref i);
                        if (i < json.Length && json[i] == ':') i++;
                        var v2 = ReadStr(json, ref i);
                        if (k2 != null && v2 != null) result.Tokens[k2] = v2;
                    }
                    else i++;
                }
            }
            i = json.IndexOf("\"ac\":[", StringComparison.Ordinal);
            if (i >= 0)
            {
                i += 5;
                while (i < json.Length && json[i] != ']')
                {
                    if (json[i] == '"') { var v = ReadStr(json, ref i); if (v != null) result.AvailableCountries.Add(v); }
                    else i++;
                }
            }
            result.Data = vd;
            return result;
        }
        catch { return null; }
    }

    static string ReadKey(string s, ref int i)
    {
        if (s[i] == '"') i++;
        var sb = new StringBuilder();
        while (i < s.Length && s[i] != '"') { if (s[i] == '\\' && i + 1 < s.Length) { i++; sb.Append(s[i]); } else sb.Append(s[i]); i++; }
        if (i < s.Length) i++;
        return sb.ToString();
    }
    static string ReadStr(string s, ref int i)
    {
        while (i < s.Length && s[i] != '"') i++;
        if (i >= s.Length) return null;
        i++;
        var sb = new StringBuilder();
        while (i < s.Length && s[i] != '"') { if (s[i] == '\\' && i + 1 < s.Length) { char c = s[i + 1]; if (c == 'n') sb.Append('\n'); else if (c == 'r') sb.Append('\r'); else if (c == 't') sb.Append('\t'); else sb.Append(c); i += 2; } else { sb.Append(s[i]); i++; } }
        if (i < s.Length) i++;
        return sb.ToString();
    }
    static string ReadNum(string s, ref int i)
    {
        while (i < s.Length && (s[i] == ' ' || s[i] == '"' || s[i] == ':')) i++;
        if (i + 3 < s.Length && s[i] == 'n' && s[i + 1] == 'u' && s[i + 2] == 'l' && s[i + 3] == 'l') { i += 4; return null; }
        int start = i;
        while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '-' || s[i] == '.')) i++;
        if (i < s.Length && s[i] == '"') i++;
        string v = s.Substring(start, i - start);
        return v == "null" ? null : v;
    }
    static double? ReadDbl(string s, ref int i)
    {
        string v = ReadNum(s, ref i);
        double d; return double.TryParse(v, NumberStyles.Any, CultureInfo.InvariantCulture, out d) ? (double?)d : null;
    }
    static int ReadInt(string s, ref int i)
    {
        string v = ReadNum(s, ref i);
        int n; return int.TryParse(v, out n) ? n : 1;
    }
    static List<string> ReadStrArr(string s, ref int i)
    {
        var res = new List<string>();
        while (i < s.Length && s[i] != '[') i++;
        if (i < s.Length) i++;
        while (i < s.Length && s[i] != ']')
        {
            if (s[i] == '"') res.Add(ReadStr(s, ref i));
            else i++;
        }
        i++;
        return res;
    }
    static void SkipValue(string s, ref int i)
    {
        while (i < s.Length && s[i] != ',' && s[i] != '}') i++;
    }
}
