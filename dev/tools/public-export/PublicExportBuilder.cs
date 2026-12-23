using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

internal static class PublicModelBuilder
{
    // Exact whitelist-only alias: policy divisionId -> game descriptor/serializer suffix.
    static readonly Dictionary<string, string> DivisionSourceAlias =
        new Dictionary<string, string>(StringComparer.Ordinal) {
            { "RFA_TerrKo_Sud_multi", "RFA_TerrKdo_Sud_multi" }
        };

    public static PublicModel Build(PolicyData policy, SnapshotData snapshot, DeckData deck, string datasetVersion)
    {
        if (policy == null || snapshot == null || deck == null) throw ExportErrors.Policy("build-input-null");
        var allSource = new Dictionary<string, SourceUnit>(snapshot.Units, StringComparer.Ordinal);
        foreach (KeyValuePair<string, SourceUnit> kv in deck.Buildings)
            if (!allSource.ContainsKey(kv.Key)) allSource[kv.Key] = kv.Value;

        var model = new PublicModel();
        model.Policy = policy;
        model.DatasetVersion = datasetVersion;
        model.Dlcs.AddRange(policy.Dlcs);
        model.Dlcs.Sort(delegate(DlcPolicy a, DlcPolicy b) { return StringComparer.Ordinal.Compare(a.Id, b.Id); });

        var directSet = new HashSet<string>(StringComparer.Ordinal);
        var transportSet = new HashSet<string>(StringComparer.Ordinal);
        var unitDlcSets = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var divisionCodeIds = new Dictionary<int, string>();

        foreach (DivisionPolicy dp in policy.Divisions)
        {
            string sourceKey;
            DescriptorSource desc;
            if (DivisionSourceAlias.TryGetValue(dp.Id, out sourceKey))
            {
                if (!deck.DescriptorsByCfg.TryGetValue(sourceKey, out desc))
                    throw ExportErrors.Policy("division-alias-descriptor-missing");
            }
            else
            {
                sourceKey = dp.Id;
                if (!deck.DescriptorsByCfg.TryGetValue(dp.Id, out desc))
                    throw ExportErrors.Policy("division-descriptor-missing");
            }

            string ruleKey = StripRuleName(desc.RuleName);
            if (String.IsNullOrEmpty(ruleKey))
                ruleKey = desc.DescriptorSuffix;
            DivRuleSource rule;
            if (String.IsNullOrEmpty(ruleKey) || !deck.Rules.TryGetValue(ruleKey, out rule))
            {
                if (!deck.Rules.TryGetValue(desc.CfgName ?? "", out rule))
                    throw ExportErrors.Policy("division-rule-missing");
            }

            string matrixKey = desc.CostMatrix;
            if (desc.MaxAP <= 0) throw ExportErrors.Policy("division-max-ap-missing");
            if (String.IsNullOrEmpty(matrixKey)) matrixKey = dp.Id;
            Dictionary<string, List<long>> costs;
            if (!deck.Costs.TryGetValue(matrixKey, out costs))
            {
                if (!deck.Costs.TryGetValue(sourceKey, out costs))
                    throw ExportErrors.Policy("division-cost-matrix-missing");
            }

            string zh;
            if (!policy.ZhNames.TryGetValue(dp.Id, out zh) || String.IsNullOrEmpty(zh))
                throw ExportErrors.Policy("division-zh-name-missing");
            string en = null;
            if (!policy.EnOverrides.TryGetValue(dp.Id, out en) || String.IsNullOrEmpty(en))
            {
                en = null;
                if (!String.IsNullOrEmpty(desc.DivisionNameToken))
                {
                    string tokenName;
                    if (snapshot.Tokens.TryGetValue(desc.DivisionNameToken, out tokenName) && !String.IsNullOrEmpty(tokenName))
                        en = tokenName;
                }
            }

            var div = new DivisionData();
            div.DivisionId = dp.Id;
            div.DlcId = dp.DlcId;
            div.NameZh = zh;
            div.NameEn = en;
            div.Country = String.IsNullOrEmpty(desc.Country) ? null : desc.Country;
            div.Coalition = PublicExportConstants.SafeCoalition(desc.CoalitionRaw);
            div.MaxAP = desc.MaxAP;

            var slotOrder = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < PublicExportConstants.SlotOrder.Length; i++) slotOrder[PublicExportConstants.SlotOrder[i]] = i;
            var slots = new Dictionary<string, SlotData>(StringComparer.Ordinal);
            foreach (string slotName in PublicExportConstants.SlotOrder)
            {
                List<long> arr;
                if (!costs.TryGetValue(slotName, out arr) || arr == null || arr.Count == 0) continue;
                var sd = new SlotData { Slot = slotName };
                sd.Costs.AddRange(arr);
                slots[slotName] = sd;
            }

            var seenPool = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (RuleUnitSource ru in rule.Units)
            {
                SourceUnit su;
                if (!allSource.TryGetValue(ru.UnitId, out su))
                    throw ExportErrors.Policy("pool-unit-unresolved");
                string unitSlot = su.Factory;
                SlotData slotData;
                if (String.IsNullOrEmpty(unitSlot) || !slots.TryGetValue(unitSlot, out slotData)) continue;
                HashSet<string> seen;
                if (!seenPool.TryGetValue(unitSlot, out seen))
                {
                    seen = new HashSet<string>(StringComparer.Ordinal);
                    seenPool[unitSlot] = seen;
                }
                if (!seen.Add(ru.UnitId)) throw ExportErrors.Policy("pool-unit-duplicate");

                if (!su.Attributes.Price.HasValue) throw ExportErrors.Policy("pool-unit-price-missing");
                if (su.Attributes.Price.Value < 0) throw ExportErrors.Policy("pool-unit-price-negative");
                var pe = new PoolEntry();
                pe.UnitId = ru.UnitId;
                pe.UnitPrice = su.Attributes.Price.Value;
                pe.MaxCards = ru.MaxCards;
                pe.BaseQuantity = ru.BaseQuantity;
                pe.XpMultipliers.AddRange(ru.XpMultipliers);
                for (int i = 0; i < ru.XpMultipliers.Count; i++)
                {
                    double xp = ru.XpMultipliers[i];
                    long qty = 0;
                    if (xp > 0)
                    {
                        double q = Math.Round((double)ru.BaseQuantity * xp, MidpointRounding.AwayFromZero);
                        if (Double.IsNaN(q) || Double.IsInfinity(q) || q < 0 || q > Int64.MaxValue)
                            throw ExportErrors.Policy("quantity-rounding-overflow");
                        qty = (long)q;
                    }
                    pe.QuantityByVet.Add(qty);
                }
                pe.WithoutTransport = ru.WithoutTransport;
                foreach (string tid in ru.TransportIds)
                {
                    SourceUnit tu;
                    if (!allSource.TryGetValue(tid, out tu)) continue;
                    if (!tu.Attributes.Price.HasValue) throw ExportErrors.Policy("transport-price-missing");
                    if (tu.Attributes.Price.Value < 0) throw ExportErrors.Policy("transport-price-negative");
                    pe.AllowedTransports.Add(new TransportEntry { TransportId = tid, TransportPrice = tu.Attributes.Price.Value });
                    transportSet.Add(tid);
                    AddDlc(unitDlcSets, tid, dp.DlcId);
                }
                pe.AllowedTransports.Sort(delegate(TransportEntry a, TransportEntry b) {
                    return StringComparer.Ordinal.Compare(a.TransportId, b.TransportId);
                });
                slotData.Pool.Add(pe);
                directSet.Add(ru.UnitId);
                AddDlc(unitDlcSets, ru.UnitId, dp.DlcId);
            }

            foreach (string slotName in PublicExportConstants.SlotOrder)
            {
                SlotData sd;
                if (!slots.TryGetValue(slotName, out sd) || sd.Pool.Count == 0) continue;
                sd.Pool.Sort(delegate(PoolEntry a, PoolEntry b) { return StringComparer.Ordinal.Compare(a.UnitId, b.UnitId); });
                div.Slots.Add(sd);
            }
            if (div.Slots.Count == 0) throw ExportErrors.Policy("division-no-slots");

            int divCode;
            if (!deck.DivisionNameToCode.TryGetValue(sourceKey, out divCode))
            {
                if (!deck.DivisionNameToCode.TryGetValue(dp.Id, out divCode))
                    throw ExportErrors.Policy("division-codec-map-missing");
            }
            string existingId;
            if (divisionCodeIds.TryGetValue(divCode, out existingId) && existingId != dp.Id)
                throw ExportErrors.Policy("division-codec-map-conflict");
            divisionCodeIds[divCode] = dp.Id;
            model.ExpectedDivisionCodes[dp.Id] = divCode;
            model.Divisions.Add(div);
        }

        model.Divisions.Sort(delegate(DivisionData a, DivisionData b) {
            return StringComparer.Ordinal.Compare(a.DivisionId, b.DivisionId);
        });

        var closure = new HashSet<string>(directSet, StringComparer.Ordinal);
        closure.UnionWith(transportSet);
        var closureSorted = new List<string>(closure);
        closureSorted.Sort(StringComparer.Ordinal);

        var ammoMap = new Dictionary<string, AmmunitionData>(StringComparer.Ordinal);
        var missileMap = new Dictionary<string, MissileData>(StringComparer.Ordinal);

        foreach (string uid in closureSorted)
        {
            SourceUnit su;
            if (!allSource.TryGetValue(uid, out su)) throw ExportErrors.Policy("closure-unit-unresolved");
            var unit = new UnitData();
            unit.UnitId = uid;
            unit.NameZh = null;
            string enName = null;
            if (!String.IsNullOrEmpty(su.NameToken)
                && snapshot.Tokens.TryGetValue(su.NameToken, out enName)
                && String.IsNullOrEmpty(enName)) enName = null;
            unit.NameEn = enName;
            if (String.IsNullOrEmpty(unit.NameEn) && String.IsNullOrEmpty(unit.NameZh))
                throw ExportErrors.Policy("unit-name-missing");
            unit.Country = String.IsNullOrEmpty(su.CountryRaw) ? null : su.CountryRaw;
            unit.Coalition = PublicExportConstants.SafeCoalition(su.CoalitionRaw);
            unit.Slot = PublicExportConstants.IsSlot(su.Factory) ? su.Factory : null;
            HashSet<string> dlcs;
            if (unitDlcSets.TryGetValue(uid, out dlcs)) unit.DlcIds.AddRange(dlcs);
            unit.DlcIds.Sort(StringComparer.Ordinal);
            unit.IsTransportOnly = !directSet.Contains(uid);
            unit.IsBuilding = su.IsBuilding;
            unit.Attributes = su.Attributes;
            unit.Specialties.AddRange(su.Specialties);
            unit.Skills.AddRange(su.Skills);
            unit.ExperienceProfileId = su.XpPack;

            List<SourceWeapon> sws;
            if (!snapshot.Weapons.TryGetValue(uid, out sws)) sws = new List<SourceWeapon>();
            for (int i = 0; i < sws.Count; i++)
            {
                SourceWeapon sw = sws[i];
                WeaponData wd = new WeaponData();
                wd.MountIndex = i;
                wd.AmmunitionId = sw.Ammo;
                wd.WeaponId = !String.IsNullOrEmpty(sw.WeaponIdOverride) ? sw.WeaponIdOverride : "WPN_" + sw.Ammo;
                wd.WeaponCount = sw.Nb;
                wd.SalvoCount = sw.Salvo;
                double? rounds = null;
                if (sw.Salvo.HasValue && sw.TotalAmmo.HasValue && sw.Salvo.Value != 0)
                {
                    rounds = sw.TotalAmmo.Value / sw.Salvo.Value;
                    if (Double.IsNaN(rounds.Value) || Double.IsInfinity(rounds.Value) || rounds.Value < 0)
                        throw ExportErrors.Policy("weapon-rounds-invalid");
                }
                wd.RoundsPerSalvo = rounds;
                if (sw.Salvo.HasValue && sw.Salvo.Value < 0) throw ExportErrors.Policy("weapon-salvo-negative");
                if (sw.Salvo.HasValue && rounds.HasValue)
                {
                    double total = sw.Salvo.Value * rounds.Value;
                    if (Double.IsNaN(total) || Double.IsInfinity(total) || total < 0)
                        throw ExportErrors.Policy("weapon-total-rounds-invalid");
                    wd.TotalRounds = total;
                }
                wd.Caliber = sw.Caliber;
                wd.Type = sw.Type;
                wd.Traits = ParseTraits(sw.TraitsRaw);
                wd.DamageFamily = sw.DamageFamilyOverride;
                wd.DamageFamilyIndex = sw.DamageFamilyIndexOverride;
                wd.DecayTableId = sw.DecayTableOverride;
                wd.Penetration = sw.Penetration;
                bool isMissile = HasMissileType(sw) || HasMsdParams(sw.Params);
                if (isMissile)
                {
                    wd.MissileId = "MSL_" + sw.Ammo;
                    AddMissile(missileMap, wd.MissileId, sw.Params);
                }
                AddAmmunition(ammoMap, sw.Ammo, sw.Params, sw.SplashSupp, sw.DispMin, sw.DispMax);
                unit.Weapons.Add(wd);
            }
            model.Units.Add(unit);
        }

        foreach (KeyValuePair<string, AmmunitionData> kv in ammoMap) model.Ammunition.Add(kv.Value);
        model.Ammunition.Sort(delegate(AmmunitionData a, AmmunitionData b) {
            return StringComparer.Ordinal.Compare(a.AmmunitionId, b.AmmunitionId);
        });
        foreach (KeyValuePair<string, MissileData> kv in missileMap) model.Missiles.Add(kv.Value);
        model.Missiles.Sort(delegate(MissileData a, MissileData b) {
            return StringComparer.Ordinal.Compare(a.MissileId, b.MissileId);
        });

        var unitCodeIds = new Dictionary<int, string>();
        foreach (UnitData unit in model.Units)
        {
            string suffix = unit.UnitId.Substring("Unit_".Length);
            int raw;
            if (!deck.UnitNameToCode.TryGetValue(suffix, out raw))
                throw ExportErrors.Policy("unit-codec-map-missing");
            long code = (long)raw + 1L;
            if (code < 1 || code > PublicExportConstants.MaxUnitCode)
                throw ExportErrors.Policy("unit-codec-map-range");
            string existing;
            if (unitCodeIds.TryGetValue((int)code, out existing) && existing != unit.UnitId)
                throw ExportErrors.Policy("unit-codec-map-conflict");
            unitCodeIds[(int)code] = unit.UnitId;
            model.ExpectedUnitCodes[unit.UnitId] = (int)code;
        }
        if (model.Divisions.Count != 79) throw ExportErrors.Policy("division-count-not-79");
        if (model.Dlcs.Count != 16) throw ExportErrors.Policy("dlc-count-not-16");
        return model;
    }

    static void AddDlc(Dictionary<string, HashSet<string>> map, string unitId, string dlcId)
    {
        HashSet<string> set;
        if (!map.TryGetValue(unitId, out set)) { set = new HashSet<string>(StringComparer.Ordinal); map[unitId] = set; }
        set.Add(dlcId);
    }

    static string StripRuleName(string ruleName)
    {
        if (String.IsNullOrEmpty(ruleName)) return null;
        const string prefix = "Descriptor_Deck_Division_";
        const string suffix = "_Rule";
        if (ruleName.StartsWith(prefix, StringComparison.Ordinal) && ruleName.EndsWith(suffix, StringComparison.Ordinal)
            && ruleName.Length > prefix.Length + suffix.Length)
            return ruleName.Substring(prefix.Length, ruleName.Length - prefix.Length - suffix.Length);
        return ruleName;
    }

    static List<string> ParseTraits(string raw)
    {
        if (String.IsNullOrEmpty(raw)) return null;
        string[] parts = raw.Split(new string[] { " / " }, StringSplitOptions.None);
        var list = new List<string>();
        foreach (string p in parts) if (!String.IsNullOrEmpty(p)) list.Add(p);
        return list;
    }

    static bool HasMissileType(SourceWeapon sw)
    {
        return sw.Type != null && sw.Type.IndexOf("MISSILE", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    static bool HasMsdParams(Dictionary<string, double> parameters)
    {
        foreach (string k in parameters.Keys)
            if (k.StartsWith("msd", StringComparison.Ordinal)) return true;
        return false;
    }

    static void AddAmmunition(Dictionary<string, AmmunitionData> map, string ammoId,
        Dictionary<string, double> sourceParams, double? splashSuppress, double? dispersionMin, double? dispersionMax)
    {
        AmmunitionData existing;
        if (map.TryGetValue(ammoId, out existing))
        {
            foreach (string key in PublicExportConstants.AmmoParameterKeys)
            {
                double? oldVal = existing.Parameters[key];
                double? newVal = GetAmmunitionValue(key, sourceParams, splashSuppress, dispersionMin, dispersionMax);
                if (!NullableDoubleEquals(oldVal, newVal)) throw ExportErrors.Policy("ammunition-parameter-conflict");
            }
            return;
        }
        var a = new AmmunitionData { AmmunitionId = ammoId };
        foreach (string key in PublicExportConstants.AmmoParameterKeys)
            a.Parameters[key] = GetAmmunitionValue(key, sourceParams, splashSuppress, dispersionMin, dispersionMax);
        map[ammoId] = a;
    }

    static double? GetAmmunitionValue(string key, Dictionary<string, double> sourceParams,
        double? splashSuppress, double? dispersionMin, double? dispersionMax)
    {
        double? explicitValue = null;
        if (key == "RadiusSplashSuppressDamagesGRU") explicitValue = splashSuppress;
        else if (key == "DispersionAtMinRangeGRU") explicitValue = dispersionMin;
        else if (key == "DispersionAtMaxRangeGRU") explicitValue = dispersionMax;

        double? paramValue = GetParam(sourceParams, key);
        if (explicitValue.HasValue && paramValue.HasValue && !NullableDoubleEquals(explicitValue, paramValue))
            throw ExportErrors.Policy("ammunition-parameter-conflict");
        return explicitValue ?? paramValue;
    }

    static void AddMissile(Dictionary<string, MissileData> map, string missileId, Dictionary<string, double> sourceParams)
    {
        var candidate = new MissileData();
        candidate.MissileId = missileId;
        candidate.DefaultSpeed = GetParam(sourceParams, "msdDefSpeed");
        candidate.DefaultAcceleration = GetParam(sourceParams, "msdDefAccel");
        candidate.AscentSpeed = GetParam(sourceParams, "msdAscSpeed");
        candidate.AscentAcceleration = GetParam(sourceParams, "msdAscAccel");
        candidate.TerminalSpeed = GetParam(sourceParams, "msdTermSpeed");
        candidate.TerminalAcceleration = GetParam(sourceParams, "msdTermAccel");
        candidate.CruiseAltitude = GetParam(sourceParams, "msdCruiseAlt");
        candidate.TerminalStartDistance = GetParam(sourceParams, "msdTermDist");
        double? stress = GetParam(sourceParams, "msdStress");
        if (stress.HasValue && stress.Value == 1.0) candidate.StressCapacity = "low";
        else if (stress.HasValue && stress.Value == 2.0) candidate.StressCapacity = "mid";
        else if (stress.HasValue && stress.Value == 3.0) candidate.StressCapacity = "high";
        else candidate.StressCapacity = null;

        MissileData existing;
        if (map.TryGetValue(missileId, out existing))
        {
            if (!NullableDoubleEquals(existing.DefaultSpeed, candidate.DefaultSpeed)
                || !NullableDoubleEquals(existing.DefaultAcceleration, candidate.DefaultAcceleration)
                || !NullableDoubleEquals(existing.AscentSpeed, candidate.AscentSpeed)
                || !NullableDoubleEquals(existing.AscentAcceleration, candidate.AscentAcceleration)
                || !NullableDoubleEquals(existing.TerminalSpeed, candidate.TerminalSpeed)
                || !NullableDoubleEquals(existing.TerminalAcceleration, candidate.TerminalAcceleration)
                || !NullableDoubleEquals(existing.CruiseAltitude, candidate.CruiseAltitude)
                || !NullableDoubleEquals(existing.TerminalStartDistance, candidate.TerminalStartDistance)
                || existing.StressCapacity != candidate.StressCapacity)
                throw ExportErrors.Policy("missile-parameter-conflict");
            return;
        }
        map[missileId] = candidate;
    }

    static double? GetParam(Dictionary<string, double> p, string key)
    {
        double v;
        if (p.TryGetValue(key, out v) && !Double.IsNaN(v) && !Double.IsInfinity(v)) return v;
        return null;
    }

    static bool NullableDoubleEquals(double? a, double? b)
    {
        if (!a.HasValue && !b.HasValue) return true;
        if (!a.HasValue || !b.HasValue) return false;
        return a.Value == b.Value;
    }
}
