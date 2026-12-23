using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

internal sealed class WeaponMetaEntry
{
    public string DamageFamily;
    public int? DamageFamilyIndex;
    public string DecayTableId;
}

internal sealed class WeaponMetaData
{
    public Dictionary<string, List<WeaponMetaEntry>> Units =
        new Dictionary<string, List<WeaponMetaEntry>>(StringComparer.Ordinal);
}

internal static class PublicWeaponMetadata
{
    const int MaxMetaBytes = 16 * 1024 * 1024;

    public static WeaponMetaData Load(string path)
    {
        byte[] bytes = SafeIO.ReadBounded(path, MaxMetaBytes, "weapon-metadata-read", false);
        try
        {
            string text = TextAndHash.DecodeStrict(bytes, true, false);
            var root = JsonCodec.AsObject(JsonCodec.Parse(text));
            object unitsObj;
            if (!root.TryGetValue("units", out unitsObj) || !(unitsObj is Dictionary<string, object>))
                throw new JsonParseException("meta-units");
            var meta = new WeaponMetaData();
            foreach (KeyValuePair<string, object> kv in (Dictionary<string, object>)unitsObj)
            {
                List<object> list = JsonCodec.AsArray(kv.Value);
                var entries = new List<WeaponMetaEntry>();
                foreach (object item in list)
                {
                    var d = JsonCodec.AsObject(item);
                    var e = new WeaponMetaEntry();
                    e.DamageFamily = JsonCodec.OptString(d, "damageFamily");
                    e.DecayTableId = JsonCodec.OptString(d, "decayTableId");
                    double? idx = JsonCodec.OptNumber(d, "damageFamilyIndex");
                    if (idx.HasValue)
                    {
                        if (idx.Value != Math.Truncate(idx.Value) || idx.Value < Int32.MinValue || idx.Value > Int32.MaxValue)
                            throw new JsonParseException("meta-index");
                        e.DamageFamilyIndex = (int)idx.Value;
                    }
                    entries.Add(e);
                }
                meta.Units[kv.Key] = entries;
            }
            return meta;
        }
        catch (ExportException) { throw; }
        catch (Exception)
        {
            throw ExportErrors.Schema("weapon-metadata-schema");
        }
    }

    public static void Apply(PublicModel model, WeaponMetaData meta)
    {
        if (meta == null || model == null) return;
        foreach (UnitData u in model.Units)
        {
            List<WeaponMetaEntry> entries;
            if (!meta.Units.TryGetValue(u.UnitId, out entries)) continue;
            if (entries.Count != u.Weapons.Count) throw ExportErrors.Policy("weapon-metadata-count");
            for (int i = 0; i < entries.Count; i++)
            {
                WeaponMetaEntry e = entries[i];
                WeaponData wd = u.Weapons[i];
                if (wd.DamageFamily == null && !String.IsNullOrEmpty(e.DamageFamily)) wd.DamageFamily = e.DamageFamily;
                if (!wd.DamageFamilyIndex.HasValue && e.DamageFamilyIndex.HasValue) wd.DamageFamilyIndex = e.DamageFamilyIndex;
                if (wd.DecayTableId == null && !String.IsNullOrEmpty(e.DecayTableId)) wd.DecayTableId = e.DecayTableId;
            }
        }
    }
}
