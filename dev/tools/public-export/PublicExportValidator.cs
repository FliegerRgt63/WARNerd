using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

internal static class PublicModelValidator
{
    static readonly Regex LocalPathPattern = new Regex(
        @"[A-Za-z]:[\\/]|%TEMP%|%TMP%|%USERPROFILE%|%LOCALAPPDATA%",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public static void Validate(PublicModel m)
    {
        if (m == null || m.Policy == null) throw ExportErrors.Policy("model-null");
        if (m.Policy.Dlcs.Count != 16 || m.Policy.Divisions.Count != 79)
            throw ExportErrors.Policy("policy-count-invalid");
        if (m.Policy.ZhNames.Count != 79) throw ExportErrors.Policy("policy-zh-coverage-invalid");
        if (m.Dlcs.Count != 16 || m.Divisions.Count != 79) throw ExportErrors.Policy("top-count-invalid");
        if (!String.IsNullOrEmpty(m.GeneratedAtUtc) && !Regex.IsMatch(m.GeneratedAtUtc ?? "", @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$", RegexOptions.CultureInvariant))
            throw ExportErrors.Policy("generated-at-invalid");
        if (!Regex.IsMatch(m.DatasetVersion ?? "", @"^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$", RegexOptions.CultureInvariant))
            throw ExportErrors.Policy("dataset-version-invalid");

        var dlcSet = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < m.Dlcs.Count; i++)
        {
            DlcPolicy d = m.Dlcs[i];
            if (i > 0) RequireOrdinalAfter("dlc-sort", m.Dlcs[i - 1].Id, d.Id);
            if (String.IsNullOrWhiteSpace(d.Id) || !dlcSet.Add(d.Id)) throw ExportErrors.Policy("dlc-id-invalid");
            RequireNonEmpty(d.Zh, "dlc-zh"); RequireNonEmpty(d.En, "dlc-en");
        }

        var divisionIds = new HashSet<string>(StringComparer.Ordinal);
        var unitIdsInPool = new HashSet<string>(StringComparer.Ordinal);
        var unitIdsInTransport = new HashSet<string>(StringComparer.Ordinal);
        var unitDlcExpect = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        for (int i = 0; i < m.Divisions.Count; i++)
        {
            DivisionData d = m.Divisions[i];
            if (i > 0) RequireOrdinalAfter("division-sort", m.Divisions[i - 1].DivisionId, d.DivisionId);
            if (String.IsNullOrWhiteSpace(d.DivisionId) || !m.Policy.DivisionIds.Contains(d.DivisionId)
                || !divisionIds.Add(d.DivisionId)) throw ExportErrors.Policy("division-id-invalid");
            if (!dlcSet.Contains(d.DlcId) || m.Policy.DivisionDlc[d.DivisionId] != d.DlcId) throw ExportErrors.Policy("division-dlc-invalid");
            RequireNonEmpty(d.NameZh, "division-zh");
            if (d.NameZh != m.Policy.ZhNames[d.DivisionId]) throw ExportErrors.Policy("division-zh-source");
            if (d.NameEn != null) RequireNonEmpty(d.NameEn, "division-en");
            if (d.Country != null) RequireNonEmpty(d.Country, "division-country");
            RequireCoalition(d.Coalition, "division-coalition");
            if (d.MaxAP <= 0) throw ExportErrors.Policy("division-max-ap-invalid");
            if (d.Slots == null || d.Slots.Count == 0) throw ExportErrors.Policy("division-slots-empty");
            var seenSlots = new HashSet<string>(StringComparer.Ordinal);
            foreach (SlotData s in d.Slots)
            {
                if (!PublicExportConstants.IsSlot(s.Slot) || !seenSlots.Add(s.Slot)) throw ExportErrors.Policy("slot-invalid");
                if (s.Costs == null || s.Costs.Count == 0) throw ExportErrors.Policy("slot-costs-empty");
                foreach (long c in s.Costs) if (c < 0) throw ExportErrors.Policy("slot-cost-negative");
                if (s.Pool == null || s.Pool.Count == 0) throw ExportErrors.Policy("slot-pool-empty");
                for (int pidx = 0; pidx < s.Pool.Count; pidx++)
                {
                    PoolEntry p = s.Pool[pidx];
                    if (pidx > 0) RequireOrdinalAfter("pool-sort", s.Pool[pidx - 1].UnitId, p.UnitId);
                    RequireUnitIdShape(p.UnitId, "pool-unit-id");
                    unitIdsInPool.Add(p.UnitId);
                    AddUnitDlc(unitDlcExpect, p.UnitId, d.DlcId);
                    if (p.UnitPrice < 0) throw ExportErrors.Policy("pool-unit-price");
                    if (p.MaxCards.HasValue && p.MaxCards.Value < 0) throw ExportErrors.Policy("pool-max-cards");
                    if (p.BaseQuantity < 0) throw ExportErrors.Policy("pool-base-quantity");
                    if (p.XpMultipliers == null || p.XpMultipliers.Count < 1 || p.XpMultipliers.Count > 8)
                        throw ExportErrors.Policy("pool-xp-length");
                    if (p.QuantityByVet == null || p.QuantityByVet.Count != p.XpMultipliers.Count)
                        throw ExportErrors.Policy("pool-quantity-length");
                    for (int xi = 0; xi < p.XpMultipliers.Count; xi++)
                    {
                        double xp = p.XpMultipliers[xi];
                        if (Double.IsNaN(xp) || Double.IsInfinity(xp) || xp < 0) throw ExportErrors.Policy("pool-xp-value");
                        long expectedQty = 0;
                        if (xp > 0)
                        {
                            double q = Math.Round((double)p.BaseQuantity * xp, MidpointRounding.AwayFromZero);
                            if (Double.IsNaN(q) || Double.IsInfinity(q) || q < 0 || q > Int64.MaxValue) throw ExportErrors.Policy("pool-quantity-overflow");
                            expectedQty = (long)q;
                        }
                        if (p.QuantityByVet[xi] != expectedQty) throw ExportErrors.Policy("pool-quantity-rounding");
                    }
                    if (p.AllowedTransports == null) throw ExportErrors.Policy("pool-transports-null");
                    for (int ti = 0; ti < p.AllowedTransports.Count; ti++)
                    {
                        TransportEntry t = p.AllowedTransports[ti];
                        if (ti > 0) RequireOrdinalAfter("transport-sort", p.AllowedTransports[ti - 1].TransportId, t.TransportId);
                        RequireUnitIdShape(t.TransportId, "transport-id");
                        if (t.TransportPrice < 0) throw ExportErrors.Policy("transport-price");
                        unitIdsInTransport.Add(t.TransportId);
                        AddUnitDlc(unitDlcExpect, t.TransportId, d.DlcId);
                    }
                }
            }
        }
        if (divisionIds.Count != 79 || !divisionIds.SetEquals(m.Policy.DivisionIds)) throw ExportErrors.Policy("division-set-mismatch");

        var closure = new HashSet<string>(unitIdsInPool, StringComparer.Ordinal);
        closure.UnionWith(unitIdsInTransport);
        var unitSet = new HashSet<string>(StringComparer.Ordinal);
        var unitById = new Dictionary<string, UnitData>(StringComparer.Ordinal);
        for (int i = 0; i < m.Units.Count; i++)
        {
            UnitData u = m.Units[i];
            if (i > 0) RequireOrdinalAfter("unit-sort", m.Units[i - 1].UnitId, u.UnitId);
            RequireUnitIdShape(u.UnitId, "unit-id");
            if (!unitSet.Add(u.UnitId) || !closure.Contains(u.UnitId)) throw ExportErrors.Policy("unit-closure-mismatch");
            unitById[u.UnitId] = u;
            if (u.NameZh == null && u.NameEn == null) throw ExportErrors.Policy("unit-name-null");
            if (u.NameZh != null) RequireNonEmpty(u.NameZh, "unit-name-zh");
            if (u.NameEn != null) RequireNonEmpty(u.NameEn, "unit-name-en");
            if (u.Country != null) RequireNonEmpty(u.Country, "unit-country");
            RequireCoalition(u.Coalition, "unit-coalition");
            if (u.Slot != null && !PublicExportConstants.IsSlot(u.Slot)) throw ExportErrors.Policy("unit-slot");
            if (u.DlcIds == null) throw ExportErrors.Policy("unit-dlcs-null");
            var seenDlc = new HashSet<string>(StringComparer.Ordinal);
            for (int di = 0; di < u.DlcIds.Count; di++)
            {
                if (di > 0) RequireOrdinalAfter("unit-dlc-sort", u.DlcIds[di - 1], u.DlcIds[di]);
                if (!dlcSet.Contains(u.DlcIds[di]) || !seenDlc.Add(u.DlcIds[di])) throw ExportErrors.Policy("unit-dlc-invalid");
            }
            HashSet<string> expectedDlc;
            if (!unitDlcExpect.TryGetValue(u.UnitId, out expectedDlc) || !seenDlc.SetEquals(expectedDlc))
                throw ExportErrors.Policy("unit-dlc-membership");
            if (u.IsTransportOnly != !unitIdsInPool.Contains(u.UnitId)) throw ExportErrors.Policy("unit-transport-only");
            if (u.Attributes == null) throw ExportErrors.Policy("unit-attributes-null");
            ValidateAttributes(u.Attributes, "unit-attributes");
            if (u.Specialties == null || u.Skills == null) throw ExportErrors.Policy("unit-list-null");
            for (int wi = 0; wi < u.Weapons.Count; wi++)
            {
                WeaponData wd = u.Weapons[wi];
                if (wd.MountIndex != wi) throw ExportErrors.Policy("weapon-mount-index");
                RequireNonEmpty(wd.WeaponId, "weapon-id");
                RequireNonEmpty(wd.AmmunitionId, "weapon-ammunition-id");
                if (wd.WeaponCount < 1) throw ExportErrors.Policy("weapon-count");
                if (wd.SalvoCount.HasValue) RequireFiniteNonNegative(wd.SalvoCount.Value, "weapon-salvo");
                if (wd.RoundsPerSalvo.HasValue) RequireFiniteNonNegative(wd.RoundsPerSalvo.Value, "weapon-rounds");
                if (wd.Penetration.HasValue) RequireFinite(wd.Penetration.Value, "weapon-penetration");
                if (wd.SalvoCount.HasValue && wd.RoundsPerSalvo.HasValue)
                {
                    double expectedTotal = wd.SalvoCount.Value * wd.RoundsPerSalvo.Value;
                    if (!wd.TotalRounds.HasValue || !DoubleEquals(wd.TotalRounds.Value, expectedTotal))
                        throw ExportErrors.Policy("weapon-total-rounds");
                }
                else if (wd.TotalRounds.HasValue) throw ExportErrors.Policy("weapon-total-rounds-null");
                if (wd.DamageFamily != null) RequireNonEmpty(wd.DamageFamily, "weapon-damage-family");
                if (wd.DecayTableId != null) RequireNonEmpty(wd.DecayTableId, "weapon-decay-table");
                if (wd.Caliber != null) RequireNonEmpty(wd.Caliber, "weapon-caliber");
                if (wd.Type != null) RequireNonEmpty(wd.Type, "weapon-type");
            }
        }
        if (unitSet.Count != m.Units.Count || !unitSet.SetEquals(closure)) throw ExportErrors.Policy("unit-closure-mismatch");

        var ammoSet = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < m.Ammunition.Count; i++)
        {
            AmmunitionData a = m.Ammunition[i];
            if (i > 0) RequireOrdinalAfter("ammunition-sort", m.Ammunition[i - 1].AmmunitionId, a.AmmunitionId);
            RequireNonEmpty(a.AmmunitionId, "ammunition-id");
            if (!ammoSet.Add(a.AmmunitionId)) throw ExportErrors.Policy("ammunition-duplicate");
            if (a.Parameters == null || a.Parameters.Count != PublicExportConstants.AmmoParameterKeys.Length) throw ExportErrors.Policy("ammunition-params-count");
            foreach (string key in PublicExportConstants.AmmoParameterKeys)
            {
                double? v;
                if (!a.Parameters.TryGetValue(key, out v)) throw ExportErrors.Policy("ammunition-params-key");
                if (v.HasValue) RequireFinite(v.Value, "ammunition-param");
            }
            foreach (string key in a.Parameters.Keys)
                if (Array.IndexOf(PublicExportConstants.AmmoParameterKeys, key) < 0) throw ExportErrors.Policy("ammunition-params-extra");
        }
        var referencedAmmo = new HashSet<string>(StringComparer.Ordinal);
        var referencedMissiles = new HashSet<string>(StringComparer.Ordinal);
        foreach (UnitData u in m.Units)
        {
            foreach (WeaponData wd in u.Weapons)
            {
                if (!ammoSet.Contains(wd.AmmunitionId)) throw ExportErrors.Policy("weapon-ammunition-dangling");
                referencedAmmo.Add(wd.AmmunitionId);
                if (wd.MissileId != null)
                {
                    RequireNonEmpty(wd.MissileId, "weapon-missile-id");
                    referencedMissiles.Add(wd.MissileId);
                }
            }
        }
        if (!referencedAmmo.SetEquals(ammoSet)) throw ExportErrors.Policy("ammunition-unreferenced");

        var missileSet = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < m.Missiles.Count; i++)
        {
            MissileData ms = m.Missiles[i];
            if (i > 0) RequireOrdinalAfter("missile-sort", m.Missiles[i - 1].MissileId, ms.MissileId);
            RequireNonEmpty(ms.MissileId, "missile-id");
            if (!missileSet.Add(ms.MissileId)) throw ExportErrors.Policy("missile-duplicate");
            RequireOptionalNumber(ms.DefaultSpeed, "missile-default-speed");
            RequireOptionalNumber(ms.DefaultAcceleration, "missile-default-acceleration");
            RequireOptionalNumber(ms.AscentSpeed, "missile-ascent-speed");
            RequireOptionalNumber(ms.AscentAcceleration, "missile-ascent-acceleration");
            RequireOptionalNumber(ms.TerminalSpeed, "missile-terminal-speed");
            RequireOptionalNumber(ms.TerminalAcceleration, "missile-terminal-acceleration");
            RequireOptionalNumber(ms.CruiseAltitude, "missile-cruise-altitude");
            RequireOptionalNumber(ms.TerminalStartDistance, "missile-terminal-start");
            if (ms.StressCapacity != null && ms.StressCapacity != "low" && ms.StressCapacity != "mid" && ms.StressCapacity != "high")
                throw ExportErrors.Policy("missile-stress");
        }
        if (!referencedMissiles.SetEquals(missileSet)) throw ExportErrors.Policy("missile-closure-mismatch");
        foreach (string uid in closure) if (!unitById.ContainsKey(uid)) throw ExportErrors.Policy("unit-missing");

        ValidateCodecExpectations(m);
    }

    static void ValidateCodecExpectations(PublicModel m)
    {
        if (m.ExpectedDivisionCodes.Count != 79) throw ExportErrors.Policy("codec-division-count");
        var codes = new HashSet<int>();
        foreach (DivisionData d in m.Divisions)
        {
            int code;
            if (!m.ExpectedDivisionCodes.TryGetValue(d.DivisionId, out code)) throw ExportErrors.Policy("codec-division-missing");
            if (code < 0 || (long)code > PublicExportConstants.MaxUnitCode) throw ExportErrors.Policy("codec-division-range");
            if (!codes.Add(code)) throw ExportErrors.Policy("codec-division-duplicate");
        }
        if (m.ExpectedUnitCodes.Count != m.Units.Count) throw ExportErrors.Policy("codec-unit-count");
        codes.Clear();
        foreach (UnitData u in m.Units)
        {
            int code;
            if (!m.ExpectedUnitCodes.TryGetValue(u.UnitId, out code)) throw ExportErrors.Policy("codec-unit-missing");
            if (code < 1 || (long)code > PublicExportConstants.MaxUnitCode) throw ExportErrors.Policy("codec-unit-range");
            if (!codes.Add(code)) throw ExportErrors.Policy("codec-unit-duplicate");
        }
    }

    public static void ValidateSerializedArtifacts(PublicModel m)
    {
        if (m.UnitsBytes == null || m.CodecMapBytes == null || m.ManifestBytes == null) throw ExportErrors.Policy("artifact-bytes-missing");
        if (m.UnitsBytes.Length > PublicExportConstants.HardUnitsBytes) throw ExportErrors.TooLarge("units-limit");
        if (m.CodecMapBytes.Length > PublicExportConstants.HardCodecMapBytes) throw ExportErrors.TooLarge("codec-map-limit");
        if (m.ManifestBytes.Length > PublicExportConstants.HardManifestBytes) throw ExportErrors.TooLarge("manifest-limit");
        ValidateArtifactBytes(m.UnitsBytes, "units");
        ValidateArtifactBytes(m.CodecMapBytes, "codec-map");
        ValidateArtifactBytes(m.ManifestBytes, "manifest");
    }

    static void ValidateArtifactBytes(byte[] bytes, string label)
    {
        if (bytes == null || bytes.Length == 0) throw ExportErrors.Policy(label + "-empty");
        if (bytes[0] == 0xEF && bytes.Length >= 3 && bytes[1] == 0xBB && bytes[2] == 0xBF) throw ExportErrors.Policy(label + "-bom");
        string text;
        try { text = TextAndHash.DecodeStrict(bytes, true, true); }
        catch (Exception) { throw ExportErrors.Policy(label + "-encoding"); }
        if (text.IndexOf('\r') >= 0) throw ExportErrors.Policy(label + "-cr");
        if (!text.EndsWith("\n", StringComparison.Ordinal)) throw ExportErrors.Policy(label + "-lf");
        object root;
        try { root = JsonCodec.Parse(text); }
        catch (Exception) { throw ExportErrors.Policy(label + "-json"); }
        ScanLeaks(root, 0);
    }

    static readonly string[] InternalKeys = {
        "sourceDir", "sourcePath", "localPath", "absolutePath", "stackTrace", "rawException", "exception", "debug"
    };

    static void ScanLeaks(object node, int depth)
    {
        if (depth > 128) throw ExportErrors.Policy("leak-depth");
        var dict = node as Dictionary<string, object>;
        if (dict != null)
        {
            foreach (KeyValuePair<string, object> kv in dict)
            {
                if (kv.Key == "__proto__" || kv.Key == "constructor" || kv.Key == "prototype")
                    throw ExportErrors.Policy("leak-prototype-key");
                if (Array.IndexOf(InternalKeys, kv.Key) >= 0) throw ExportErrors.Policy("leak-internal-key");
                ScanLeaks(kv.Value, depth + 1);
            }
            return;
        }
        var list = node as List<object>;
        if (list != null)
        {
            foreach (object item in list) ScanLeaks(item, depth + 1);
            return;
        }
        string s = node as string;
        if (s != null)
        {
            if (LocalPathPattern.IsMatch(s) || s.StartsWith("\\\\", StringComparison.Ordinal))
                throw ExportErrors.Policy("leak-local-path");
        }
    }

    static void ValidateAttributes(AttributeSet a, string diag)
    {
        ValidateArmor(a.ArmorFront, diag); ValidateArmor(a.ArmorSides, diag);
        ValidateArmor(a.ArmorRear, diag); ValidateArmor(a.ArmorTop, diag);
        if (a.BombMode != null) RequireNonEmpty(a.BombMode, diag + "-bomb-mode");
        if (a.Price.HasValue && a.Price.Value < 0) throw ExportErrors.Policy(diag + "-price");
        RequireOptionalNumber(a.Hp, diag + "-hp"); RequireOptionalNumber(a.Speed, diag + "-speed");
        RequireOptionalNumber(a.RoadSpeed, diag + "-road-speed"); RequireOptionalNumber(a.FuelCapacity, diag + "-fuel");
        RequireOptionalNumber(a.FuelMoveDuration, diag + "-fuel-duration"); RequireOptionalNumber(a.Concealment, diag + "-concealment");
        RequireOptionalNumber(a.DeployTime, diag + "-deploy"); RequireOptionalNumber(a.PackTime, diag + "-pack");
        RequireOptionalNumber(a.SupplyCapacity, diag + "-supply"); RequireOptionalNumber(a.Dangerousness, diag + "-dangerousness");
        RequireOptionalNumber(a.Ecm, diag + "-ecm"); RequireOptionalNumber(a.VisionStandard, diag + "-vision");
        RequireOptionalNumber(a.VisionLow, diag + "-vision-low"); RequireOptionalNumber(a.VisionHigh, diag + "-vision-high");
        RequireOptionalNumber(a.OpticStandard, diag + "-optic"); RequireOptionalNumber(a.OpticLow, diag + "-optic-low");
        RequireOptionalNumber(a.OpticHigh, diag + "-optic-high"); RequireOptionalNumber(a.OpticAntiRadar, diag + "-optic-ar");
        RequireOptionalNumber(a.AltGRU, diag + "-alt"); RequireOptionalNumber(a.PlaneSpeed, diag + "-plane-speed");
        RequireOptionalNumber(a.AgilityGRU, diag + "-agility"); RequireOptionalNumber(a.FlyAltGRU, diag + "-fly-alt");
        RequireOptionalNumber(a.NearGroundAltGRU, diag + "-near-ground-alt"); RequireOptionalNumber(a.BombDist, diag + "-bomb-dist");
        RequireOptionalNumber(a.BombTime, diag + "-bomb-time");
    }

    static void ValidateArmor(ArmorValue a, string diag)
    {
        if (a == null) return;
        RequireNonEmpty(a.Family, diag + "-armor-family");
        if (a.Index < 0) throw ExportErrors.Policy(diag + "-armor-index");
    }

    static void RequireOptionalNumber(double? v, string diag)
    {
        if (v.HasValue) RequireFinite(v.Value, diag);
    }

    static void RequireCoalition(string v, string diag)
    {
        if (v != "NATO" && v != "PACT" && v != "UNKNOWN") throw ExportErrors.Policy(diag);
    }

    static void RequireUnitIdShape(string id, string diag)
    {
        if (String.IsNullOrEmpty(id) || !id.StartsWith("Unit_", StringComparison.Ordinal) || id.Length <= 5)
            throw ExportErrors.Policy(diag);
    }

    static void RequireNonEmpty(string s, string diag)
    {
        if (String.IsNullOrEmpty(s) || String.IsNullOrWhiteSpace(s)) throw ExportErrors.Policy(diag);
    }

    static void RequireFinite(double v, string diag)
    {
        if (Double.IsNaN(v) || Double.IsInfinity(v)) throw ExportErrors.Policy(diag);
    }

    static void RequireFiniteNonNegative(double v, string diag)
    {
        RequireFinite(v, diag);
        if (v < 0) throw ExportErrors.Policy(diag);
    }

    static bool DoubleEquals(double a, double b)
    {
        if (a == b) return true;
        double scale = Math.Max(1.0, Math.Max(Math.Abs(a), Math.Abs(b)));
        return Math.Abs(a - b) <= 1e-12 * scale;
    }

    static void RequireOrdinalAfter(string diag, string previous, string current)
    {
        if (StringComparer.Ordinal.Compare(previous, current) >= 0) throw ExportErrors.Policy(diag);
    }

    static void AddUnitDlc(Dictionary<string, HashSet<string>> map, string unitId, string dlcId)
    {
        HashSet<string> set;
        if (!map.TryGetValue(unitId, out set)) { set = new HashSet<string>(StringComparer.Ordinal); map[unitId] = set; }
        set.Add(dlcId);
    }
}
