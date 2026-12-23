using System;
using System.Collections.Generic;

internal static class PublicArtifactSerializer
{
    public static byte[] SerializeUnits(PublicModel m)
    {
        var w = new JsonWriter();
        w.BeginObject();
        WriteEnvelope(w, m);
        w.Name("dlcs"); w.BeginArray();
        foreach (DlcPolicy d in m.Dlcs)
        {
            w.BeginObject();
            w.Name("dlcId"); w.Value(d.Id);
            w.Name("names"); WriteNames(w, d.Zh, d.En);
            w.EndObject();
        }
        w.EndArray();
        w.Name("divisions"); w.BeginArray();
        foreach (DivisionData d in m.Divisions) WriteDivision(w, d);
        w.EndArray();
        w.Name("units"); w.BeginArray();
        foreach (UnitData u in m.Units) WriteUnit(w, u);
        w.EndArray();
        w.Name("ammunition"); w.BeginArray();
        foreach (AmmunitionData a in m.Ammunition) WriteAmmunition(w, a);
        w.EndArray();
        w.Name("missiles"); w.BeginArray();
        foreach (MissileData ms in m.Missiles) WriteMissile(w, ms);
        w.EndArray();
        w.EndObject();
        return w.ToBytesWithLf();
    }

    public static byte[] SerializeCodecMap(PublicModel m)
    {
        var w = new JsonWriter();
        w.BeginObject();
        WriteEnvelope(w, m);
        w.Name("specialCodes"); w.BeginObject();
        w.Name("divisionCodeOffset"); w.ValueInt(0);
        w.Name("unitCodeOffset"); w.ValueInt(1);
        w.Name("noTransportCode"); w.ValueInt(0);
        w.EndObject();
        w.Name("divisions"); w.BeginArray();
        foreach (DivisionData d in m.Divisions)
        {
            int code;
            if (!m.ExpectedDivisionCodes.TryGetValue(d.DivisionId, out code))
                throw ExportErrors.Policy("codec-division-code-missing");
            w.BeginObject();
            w.Name("code"); w.ValueInt(code);
            w.Name("divisionId"); w.Value(d.DivisionId);
            w.EndObject();
        }
        w.EndArray();
        w.Name("units"); w.BeginArray();
        foreach (UnitData u in m.Units)
        {
            int code;
            if (!m.ExpectedUnitCodes.TryGetValue(u.UnitId, out code))
                throw ExportErrors.Policy("codec-unit-code-missing");
            w.BeginObject();
            w.Name("code"); w.ValueInt(code);
            w.Name("unitId"); w.Value(u.UnitId);
            w.EndObject();
        }
        w.EndArray();
        w.EndObject();
        return w.ToBytesWithLf();
    }

    public static byte[] SerializeManifest(PublicModel m, byte[] codecBytes, byte[] unitsBytes)
    {
        var w = new JsonWriter();
        w.BeginObject();
        WriteEnvelope(w, m);
        w.Name("generatedAtUtc"); w.Value(m.GeneratedAtUtc);
        w.Name("files"); w.BeginArray();
        WriteFileEntry(w, "codec-map.json", codecBytes);
        WriteFileEntry(w, "units.json", unitsBytes);
        w.EndArray();
        int weaponMounts = 0;
        foreach (UnitData u in m.Units) weaponMounts += u.Weapons.Count;
        w.Name("counts"); w.BeginObject();
        w.Name("releasedDlcCount"); w.ValueInt(m.Policy.Dlcs.Count);
        w.Name("releasedDivisionCount"); w.ValueInt(m.Policy.Divisions.Count);
        w.Name("dlcCount"); w.ValueInt(m.Dlcs.Count);
        w.Name("divisionCount"); w.ValueInt(m.Divisions.Count);
        w.Name("unitCount"); w.ValueInt(m.Units.Count);
        w.Name("weaponMountCount"); w.ValueInt(weaponMounts);
        w.Name("ammunitionCount"); w.ValueInt(m.Ammunition.Count);
        w.Name("missileCount"); w.ValueInt(m.Missiles.Count);
        w.EndObject();
        w.EndObject();
        return w.ToBytesWithLf();
    }

    static void WriteEnvelope(JsonWriter w, PublicModel m)
    {
        w.Name("schemaVersion"); w.Value(PublicExportConstants.SchemaVersion);
        w.Name("audience"); w.Value(PublicExportConstants.Audience);
        w.Name("policyVersion"); w.Value(PublicExportConstants.PolicyVersion);
        w.Name("publicPolicyJsonSha256"); w.Value(m.Policy.JsonSha);
        w.Name("publicPolicyZhSha256"); w.Value(m.Policy.ZhSha);
        w.Name("publicPolicyEnSha256"); w.Value(m.Policy.EnSha);
        w.Name("datasetVersion"); w.Value(m.DatasetVersion);
    }

    static void WriteFileEntry(JsonWriter w, string path, byte[] bytes)
    {
        w.BeginObject();
        w.Name("path"); w.Value(path);
        w.Name("sizeBytes"); w.ValueInt(bytes.LongLength);
        w.Name("sha256"); w.Value(TextAndHash.Sha256Hex(bytes));
        w.EndObject();
    }

    static void WriteNames(JsonWriter w, string zh, string en)
    {
        w.BeginObject();
        w.Name("zh"); w.Value(zh);
        w.Name("en"); w.Value(en);
        w.EndObject();
    }

    static void WriteDivision(JsonWriter w, DivisionData d)
    {
        w.BeginObject();
        w.Name("divisionId"); w.Value(d.DivisionId);
        w.Name("dlcId"); w.Value(d.DlcId);
        w.Name("names"); WriteNames(w, d.NameZh, d.NameEn);
        w.Name("country"); w.Value(d.Country);
        w.Name("coalition"); w.Value(d.Coalition);
        w.Name("maxAP"); w.ValueInt(d.MaxAP);
        w.Name("slots"); w.BeginArray();
        foreach (SlotData s in d.Slots) WriteSlot(w, s);
        w.EndArray();
        w.EndObject();
    }

    static void WriteSlot(JsonWriter w, SlotData s)
    {
        w.BeginObject();
        w.Name("slot"); w.Value(s.Slot);
        w.Name("costs"); w.BeginArray();
        foreach (long c in s.Costs) w.ValueInt(c);
        w.EndArray();
        w.Name("pool"); w.BeginArray();
        foreach (PoolEntry p in s.Pool) WritePool(w, p);
        w.EndArray();
        w.EndObject();
    }

    static void WritePool(JsonWriter w, PoolEntry p)
    {
        w.BeginObject();
        w.Name("unitId"); w.Value(p.UnitId);
        w.Name("unitPrice"); w.ValueInt(p.UnitPrice);
        w.Name("maxCards"); w.ValueInt(p.MaxCards.HasValue ? (long?)p.MaxCards.Value : null);
        w.Name("baseQuantity"); w.ValueInt(p.BaseQuantity);
        w.Name("xpMultipliers"); w.BeginArray();
        foreach (double v in p.XpMultipliers) w.ValueNumber(v);
        w.EndArray();
        w.Name("quantityByVet"); w.BeginArray();
        foreach (long v in p.QuantityByVet) w.ValueInt(v);
        w.EndArray();
        w.Name("withoutTransport"); w.Value(p.WithoutTransport);
        w.Name("allowedTransports"); w.BeginArray();
        foreach (TransportEntry t in p.AllowedTransports)
        {
            w.BeginObject();
            w.Name("transportId"); w.Value(t.TransportId);
            w.Name("transportPrice"); w.ValueInt(t.TransportPrice);
            w.EndObject();
        }
        w.EndArray();
        w.EndObject();
    }

    static void WriteUnit(JsonWriter w, UnitData u)
    {
        w.BeginObject();
        w.Name("unitId"); w.Value(u.UnitId);
        w.Name("names"); WriteNames(w, u.NameZh, u.NameEn);
        w.Name("country"); w.Value(u.Country);
        w.Name("coalition"); w.Value(u.Coalition);
        w.Name("slot"); w.Value(u.Slot);
        w.Name("dlcIds"); w.BeginArray();
        foreach (string id in u.DlcIds) w.Value(id);
        w.EndArray();
        w.Name("isTransportOnly"); w.Value(u.IsTransportOnly);
        w.Name("isBuilding"); w.Value(u.IsBuilding);
        w.Name("attributes"); WriteAttributes(w, u.Attributes);
        w.Name("specialties"); w.BeginArray();
        foreach (string s in u.Specialties) w.Value(s);
        w.EndArray();
        w.Name("skills"); w.BeginArray();
        foreach (string s in u.Skills) w.Value(s);
        w.EndArray();
        w.Name("experienceProfileId"); w.Value(u.ExperienceProfileId);
        w.Name("weapons"); w.BeginArray();
        foreach (WeaponData wd in u.Weapons) WriteWeapon(w, wd);
        w.EndArray();
        w.EndObject();
    }

    static void WriteAttributes(JsonWriter w, AttributeSet a)
    {
        w.BeginObject();
        w.Name("armorFront"); WriteArmor(w, a.ArmorFront);
        w.Name("armorSides"); WriteArmor(w, a.ArmorSides);
        w.Name("armorRear"); WriteArmor(w, a.ArmorRear);
        w.Name("armorTop"); WriteArmor(w, a.ArmorTop);
        w.Name("era"); w.Value(a.Era);
        w.Name("aaRadar"); w.Value(a.AaRadar);
        w.Name("bombMode"); w.Value(a.BombMode);
        w.Name("price"); w.ValueInt(a.Price);
        w.Name("hp"); w.ValueNumber(a.Hp);
        w.Name("speed"); w.ValueNumber(a.Speed);
        w.Name("roadSpeed"); w.ValueNumber(a.RoadSpeed);
        w.Name("fuelCapacity"); w.ValueNumber(a.FuelCapacity);
        w.Name("fuelMoveDuration"); w.ValueNumber(a.FuelMoveDuration);
        w.Name("concealment"); w.ValueNumber(a.Concealment);
        w.Name("deployTime"); w.ValueNumber(a.DeployTime);
        w.Name("packTime"); w.ValueNumber(a.PackTime);
        w.Name("supplyCapacity"); w.ValueNumber(a.SupplyCapacity);
        w.Name("dangerousness"); w.ValueNumber(a.Dangerousness);
        w.Name("ecm"); w.ValueNumber(a.Ecm);
        w.Name("visionStandard"); w.ValueNumber(a.VisionStandard);
        w.Name("visionLow"); w.ValueNumber(a.VisionLow);
        w.Name("visionHigh"); w.ValueNumber(a.VisionHigh);
        w.Name("opticStandard"); w.ValueNumber(a.OpticStandard);
        w.Name("opticLow"); w.ValueNumber(a.OpticLow);
        w.Name("opticHigh"); w.ValueNumber(a.OpticHigh);
        w.Name("opticAntiRadar"); w.ValueNumber(a.OpticAntiRadar);
        w.Name("altGRU"); w.ValueNumber(a.AltGRU);
        w.Name("planeSpeed"); w.ValueNumber(a.PlaneSpeed);
        w.Name("agilityGRU"); w.ValueNumber(a.AgilityGRU);
        w.Name("flyAltGRU"); w.ValueNumber(a.FlyAltGRU);
        w.Name("nearGroundAltGRU"); w.ValueNumber(a.NearGroundAltGRU);
        w.Name("bombDist"); w.ValueNumber(a.BombDist);
        w.Name("bombTime"); w.ValueNumber(a.BombTime);
        w.EndObject();
    }

    static void WriteArmor(JsonWriter w, ArmorValue a)
    {
        if (a == null) { w.Null(); return; }
        w.BeginObject();
        w.Name("family"); w.Value(a.Family);
        w.Name("index"); w.ValueInt(a.Index);
        w.EndObject();
    }

    static void WriteWeapon(JsonWriter w, WeaponData d)
    {
        w.BeginObject();
        w.Name("mountIndex"); w.ValueInt(d.MountIndex);
        w.Name("weaponId"); w.Value(d.WeaponId);
        w.Name("ammunitionId"); w.Value(d.AmmunitionId);
        w.Name("missileId"); w.Value(d.MissileId);
        w.Name("weaponCount"); w.ValueInt(d.WeaponCount);
        w.Name("salvoCount"); w.ValueNumber(d.SalvoCount);
        w.Name("roundsPerSalvo"); w.ValueNumber(d.RoundsPerSalvo);
        w.Name("totalRounds"); w.ValueNumber(d.TotalRounds);
        w.Name("caliber"); w.Value(d.Caliber);
        w.Name("type"); w.Value(d.Type);
        w.Name("traits"); if (d.Traits == null) w.Null(); else
        {
            w.BeginArray();
            foreach (string t in d.Traits) w.Value(t);
            w.EndArray();
        }
        w.Name("damageFamily"); w.Value(d.DamageFamily);
        w.Name("damageFamilyIndex"); w.ValueInt(d.DamageFamilyIndex.HasValue ? (long?)d.DamageFamilyIndex.Value : null);
        w.Name("decayTableId"); w.Value(d.DecayTableId);
        w.Name("penetration"); w.ValueNumber(d.Penetration);
        w.EndObject();
    }

    static void WriteAmmunition(JsonWriter w, AmmunitionData a)
    {
        w.BeginObject();
        w.Name("ammunitionId"); w.Value(a.AmmunitionId);
        w.Name("parameters"); w.BeginObject();
        foreach (string key in PublicExportConstants.AmmoParameterKeys)
        {
            double? v;
            if (!a.Parameters.TryGetValue(key, out v)) v = null;
            w.Name(key); w.ValueNumber(v);
        }
        w.EndObject();
        w.EndObject();
    }

    static void WriteMissile(JsonWriter w, MissileData ms)
    {
        w.BeginObject();
        w.Name("missileId"); w.Value(ms.MissileId);
        w.Name("defaultSpeed"); w.ValueNumber(ms.DefaultSpeed);
        w.Name("defaultAcceleration"); w.ValueNumber(ms.DefaultAcceleration);
        w.Name("ascentSpeed"); w.ValueNumber(ms.AscentSpeed);
        w.Name("ascentAcceleration"); w.ValueNumber(ms.AscentAcceleration);
        w.Name("terminalSpeed"); w.ValueNumber(ms.TerminalSpeed);
        w.Name("terminalAcceleration"); w.ValueNumber(ms.TerminalAcceleration);
        w.Name("cruiseAltitude"); w.ValueNumber(ms.CruiseAltitude);
        w.Name("terminalStartDistance"); w.ValueNumber(ms.TerminalStartDistance);
        w.Name("stressCapacity"); w.Value(ms.StressCapacity);
        w.EndObject();
    }
}
