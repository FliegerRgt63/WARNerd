using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

/// <summary>P1 快照输出：与 Inspector CacheIO.Save 相同的紧凑 JSON（用于缓存字节对拍）。</summary>
public static class CacheIO
{
    static string JsonStr(string s) { return "\"" + (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n") + "\""; }
    static string JsonNum(string s) { return string.IsNullOrEmpty(s) ? "null" : s; }
    static void AppendStrArr(StringBuilder sb, List<string> xs)
    {
        sb.Append('[');
        for (int k = 0; k < xs.Count; k++) { if (k > 0) sb.Append(','); sb.Append(JsonStr(xs[k])); }
        sb.Append(']');
    }

    public static void Save(string path, string versionName, List<PatchNotesCore.UnitInfo> units,
        Dictionary<string, List<PatchNotesCore.WeaponSig>> weapons, Dictionary<string, string> tokens,
        List<string> availableCountries)
    {
        var sb = new StringBuilder();
        sb.Append("{\"name\":").Append(JsonStr(versionName)).Append(",\"units\":[");
        bool first = true;
        foreach (var u in units)
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append("{\"i\":").Append(JsonStr(u.Id))
              .Append(",\"n\":").Append(JsonStr(u.NameToken))
              .Append(",\"co\":").Append(JsonStr(u.Coalition))
              .Append(",\"c\":").Append(JsonStr(u.Country))
              .Append(",\"p\":").Append(JsonNum(u.Price))
              .Append(",\"hp\":").Append(JsonNum(u.Hp))
              .Append(",\"s\":").Append(JsonNum(u.Speed))
              .Append(",\"f\":").Append(JsonStr(u.Factory))
              .Append(",\"rs\":").Append(JsonNum(u.RoadSpeed))
              .Append(",\"aF\":").Append(JsonStr(u.ArmorFront))
              .Append(",\"aS\":").Append(JsonStr(u.ArmorSides))
              .Append(",\"aR\":").Append(JsonStr(u.ArmorRear))
              .Append(",\"aT\":").Append(JsonStr(u.ArmorTop))
              .Append(",\"era\":").Append(JsonStr(u.Era))
              .Append(",\"ecm\":").Append(JsonNum(u.Ecm))
              .Append(",\"dan\":").Append(JsonNum(u.Dangerousness))
              .Append(",\"aa\":").Append(JsonStr(u.AaRadar))
              .Append(",\"bm\":").Append(JsonStr(u.BombMode))
              .Append(",\"bd\":").Append(JsonStr(u.BombDist))
              .Append(",\"bt\":").Append(JsonStr(u.BombTime))
              .Append(",\"fuel\":").Append(JsonNum(u.FuelCapacity))
              .Append(",\"fdur\":").Append(JsonNum(u.FuelMoveDuration))
              .Append(",\"con\":").Append(JsonNum(u.Concealment))
              .Append(",\"dt\":").Append(JsonNum(u.DeployTime))
              .Append(",\"pt\":").Append(JsonNum(u.PackTime))
              .Append(",\"vS\":").Append(JsonNum(u.VisionStandard))
              .Append(",\"vL\":").Append(JsonNum(u.VisionLow))
              .Append(",\"vH\":").Append(JsonNum(u.VisionHigh))
              .Append(",\"oS\":").Append(JsonNum(u.OpticStandard))
              .Append(",\"oL\":").Append(JsonNum(u.OpticLow))
              .Append(",\"oH\":").Append(JsonNum(u.OpticHigh))
              .Append(",\"oAR\":").Append(JsonNum(u.OpticAntiRadar))
              .Append(",\"alt\":").Append(JsonNum(u.AltGRU))
              .Append(",\"ps\":").Append(JsonNum(u.PlaneSpeed))
              .Append(",\"agi\":").Append(JsonNum(u.AgilityGRU))
              .Append(",\"fa\":").Append(JsonNum(u.FlyAltGRU))
              .Append(",\"na\":").Append(JsonNum(u.NearGroundAltGRU))
              .Append(",\"sup\":").Append(JsonNum(u.SupplyCapacity))
              .Append(",\"sp\":"); AppendStrArr(sb, u.Specialties);
            sb.Append(",\"xp\":").Append(JsonStr(u.XpPack)).Append(",\"sk\":"); AppendStrArr(sb, u.SkillList);
            sb.Append('}');
        }
        sb.Append("],\"weapons\":{");
        first = true;
        foreach (var kv in weapons)
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append(JsonStr(kv.Key)).Append(":[");
            bool wf = true;
            foreach (var w in kv.Value)
            {
                if (!wf) sb.Append(',');
                wf = false;
                sb.Append("{\"a\":").Append(JsonStr(w.Ammo))
                  .Append(",\"sv\":").Append(w.Salvo == null ? "null" : w.Salvo.Value.ToString(CultureInfo.InvariantCulture))
                  .Append(",\"nb\":").Append(w.Nb)
                  .Append(",\"ta\":").Append(w.TotalAmmo == null ? "null" : w.TotalAmmo.Value.ToString(CultureInfo.InvariantCulture))
                  .Append(",\"pn\":").Append(w.Penetration == null ? "null" : w.Penetration.Value.ToString(CultureInfo.InvariantCulture))
                  .Append(",\"sps\":").Append(w.SplashSupp == null ? "null" : w.SplashSupp.Value.ToString(CultureInfo.InvariantCulture))
                  .Append(",\"dmn\":").Append(w.DispMin == null ? "null" : w.DispMin.Value.ToString(CultureInfo.InvariantCulture))
                  .Append(",\"dmx\":").Append(w.DispMax == null ? "null" : w.DispMax.Value.ToString(CultureInfo.InvariantCulture))
                  .Append(",\"cl\":").Append(JsonStr(w.Caliber))
                  .Append(",\"tp\":").Append(JsonStr(w.Type))
                  .Append(",\"tr\":").Append(JsonStr(w.Traits))
                  .Append(",\"pr\":{");
                bool pf = true;
                foreach (var pk in w.Params)
                {
                    if (!pf) sb.Append(',');
                    pf = false;
                    sb.Append(JsonStr(pk.Key)).Append(':').Append(pk.Value.ToString(CultureInfo.InvariantCulture));
                }
                sb.Append("}}");
            }
            sb.Append(']');
        }
        sb.Append("},\"tokens\":{");
        first = true;
        foreach (var kv in tokens)
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append(JsonStr(kv.Key)).Append(':').Append(JsonStr(kv.Value));
        }
        sb.Append("},\"ac\":[");
        first = true;
        foreach (var c in availableCountries)
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append(JsonStr(c));
        }
        sb.Append("]}");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }
}
