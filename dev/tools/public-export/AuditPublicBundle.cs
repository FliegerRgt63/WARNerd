using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

/// <summary>
/// Independent public-bundle auditor. Uses JavaScriptSerializer rather than the
/// exporter's strict parser, recomputes sizes/SHA-256 independently, and checks
/// the frozen public-unit-db-export-v1 closure, counts, rounding and codec maps.
/// </summary>
public static class AuditPublicBundle
{
    sealed class AuditException : Exception
    {
        public AuditException(string code) : base(code) { }
    }

    static readonly string[] Slots = { "Logistic", "Infantry", "Tanks", "Recons", "Art", "DCA", "Helis", "Planes", "Defense" };
    static readonly string[] AmmoKeys = {
        "PhysicalDamages", "SuppressDamages", "Idling", "Moving",
        "MinimumRangeGRU", "MaximumRangeGRU", "MinimumRangeHelicopterGRU", "MaximumRangeHelicopterGRU",
        "MinimumRangeAirplaneGRU", "MaximumRangeAirplaneGRU", "MinimumRangeProjectileGRU", "MaximumRangeProjectileGRU",
        "TimeBetweenTwoShots", "TimeBetweenTwoSalvos", "AimingTime", "MaxSuccessiveHitCount", "ShotsCountPerSalvo",
        "RadiusSplashPhysicalDamagesGRU", "ProjectileSpeedGRU", "SupplyCost",
        "RadiusSplashSuppressDamagesGRU", "DispersionAtMinRangeGRU", "DispersionAtMaxRangeGRU"
    };
    static readonly Regex Sha = new Regex("^[0-9a-f]{64}$", RegexOptions.CultureInvariant);
    static readonly Regex Dataset = new Regex("^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$", RegexOptions.CultureInvariant);
    static readonly Regex Semver = new Regex(@"^1\.\d+\.\d+$", RegexOptions.CultureInvariant);

    public static int Main(string[] args)
    {
        try
        {
            if (args.Length != 1 && args.Length != 2) throw new AuditException("usage");
            Run(args[0], args.Length == 2 ? args[1] : null);
            return 0;
        }
        catch (AuditException ex)
        {
            Console.WriteLine("AUDIT_FAIL=" + ex.Message);
            return 1;
        }
        catch (Exception)
        {
            Console.WriteLine("AUDIT_FAIL=unexpected_runtime");
            return 1;
        }
    }

    static void Run(string dir, string inputSnapshotPath)
    {
        if (!Directory.Exists(dir)) throw new AuditException("bundle_dir_missing");
        string manifestPath = Path.Combine(dir, "manifest.json");
        string unitsPath = Path.Combine(dir, "units.json");
        string codecPath = Path.Combine(dir, "codec-map.json");
        byte[] mb = Read(manifestPath, 1024 * 1024, "manifest");
        byte[] ub = Read(unitsPath, 32 * 1024 * 1024, "units");
        byte[] cb = Read(codecPath, 4 * 1024 * 1024, "codec_map");
        Dictionary<string, double?[]> expectedExtensions = inputSnapshotPath == null
            ? null : ReadExpectedExtensions(inputSnapshotPath);
        CheckWireBytes(mb, "manifest");
        CheckWireBytes(ub, "units");
        CheckWireBytes(cb, "codec_map");

        var manifest = AsDict(Parse(mb), "manifest");
        ValidateEnvelope(manifest);
        string generatedAt = Str(manifest, "generatedAtUtc");
        if (!Regex.IsMatch(generatedAt ?? "", @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$", RegexOptions.CultureInvariant))
            throw new AuditException("manifest_generated_at");
        CheckManifestFiles(manifest, cb, ub);
        var units = AsDict(Parse(ub), "units_doc");
        var codec = AsDict(Parse(cb), "codec_doc");
        ValidateEnvelope(units);
        ValidateEnvelope(codec);
        SameEnvelope(units, manifest, "units");
        SameEnvelope(codec, manifest, "codec");

        IList dlcs = Arr(units, "dlcs");
        IList divisions = Arr(units, "divisions");
        IList unitList = Arr(units, "units");
        IList ammoList = Arr(units, "ammunition");
        IList missileList = Arr(units, "missiles");
        if (dlcs.Count != 16 || divisions.Count != 79) throw new AuditException("entity_count_16_79");
        CheckSortedIds(dlcs, "dlcId", "dlc_sort");
        CheckSortedIds(divisions, "divisionId", "division_sort");
        CheckSortedIds(unitList, "unitId", "unit_sort");
        CheckSortedIds(ammoList, "ammunitionId", "ammunition_sort");
        CheckSortedIds(missileList, "missileId", "missile_sort");

        var dlcIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (object o in dlcs)
        {
            var d = AsDict(o, "dlc");
            string id = Str(d, "dlcId");
            if (!dlcIds.Add(id)) throw new AuditException("dlc_duplicate");
            var names = AsDict(Need(d, "names"), "dlc_names");
            NonEmpty(Str(names, "zh"), "dlc_zh"); NonEmpty(Str(names, "en"), "dlc_en");
        }
        var unitIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (object o in unitList)
        {
            var u = AsDict(o, "unit");
            string id = Str(u, "unitId");
            if (String.IsNullOrEmpty(id) || !id.StartsWith("Unit_", StringComparison.Ordinal) || !unitIds.Add(id))
                throw new AuditException("unit_id");
        }
        var ammoIds = new HashSet<string>(StringComparer.Ordinal);
        var outputExtensions = new Dictionary<string, double?[]>(StringComparer.Ordinal);
        int splashSuppressNonEmpty = 0, dispersionMinNonEmpty = 0, dispersionMaxNonEmpty = 0;
        foreach (object o in ammoList)
        {
            var a = AsDict(o, "ammunition");
            string id = Str(a, "ammunitionId");
            if (String.IsNullOrEmpty(id) || !ammoIds.Add(id)) throw new AuditException("ammunition_id");
            var p = AsDict(Need(a, "parameters"), "ammunition_parameters");
            if (p.Count != AmmoKeys.Length) throw new AuditException("ammunition_parameter_count");
            foreach (string key in AmmoKeys)
            {
                object v;
                if (!p.TryGetValue(key, out v)) throw new AuditException("ammunition_parameter_key");
                if (v != null) Finite(ToDouble(v, "ammunition_parameter_value"), "ammunition_parameter_value");
            }
            double? splash = OptionalNumber(p, "RadiusSplashSuppressDamagesGRU");
            double? dispMin = OptionalNumber(p, "DispersionAtMinRangeGRU");
            double? dispMax = OptionalNumber(p, "DispersionAtMaxRangeGRU");
            if (splash.HasValue) splashSuppressNonEmpty++;
            if (dispMin.HasValue) dispersionMinNonEmpty++;
            if (dispMax.HasValue) dispersionMaxNonEmpty++;
            outputExtensions[id] = new double?[] { splash, dispMin, dispMax };
        }
        if (ammoList.Count > 0 && (splashSuppressNonEmpty == 0 || dispersionMinNonEmpty == 0 || dispersionMaxNonEmpty == 0))
            throw new AuditException("ammunition_extensions_all_null");
        int expectedSplashNonEmpty = 0, expectedDispMinNonEmpty = 0, expectedDispMaxNonEmpty = 0;
        bool inputExtensionsChecked = expectedExtensions != null;
        if (expectedExtensions != null)
        {
            foreach (KeyValuePair<string, double?[]> kv in outputExtensions)
            {
                double?[] expected;
                if (!expectedExtensions.TryGetValue(kv.Key, out expected)) throw new AuditException("input_ammunition_missing");
                if (!NullableDoubleEquals(kv.Value[0], expected[0])
                    || !NullableDoubleEquals(kv.Value[1], expected[1])
                    || !NullableDoubleEquals(kv.Value[2], expected[2]))
                    throw new AuditException("ammunition_extensions_mismatch");
                if (expected[0].HasValue) expectedSplashNonEmpty++;
                if (expected[1].HasValue) expectedDispMinNonEmpty++;
                if (expected[2].HasValue) expectedDispMaxNonEmpty++;
            }
            if (expectedSplashNonEmpty != splashSuppressNonEmpty
                || expectedDispMinNonEmpty != dispersionMinNonEmpty
                || expectedDispMaxNonEmpty != dispersionMaxNonEmpty)
                throw new AuditException("ammunition_extensions_count_mismatch");
        }
        var missileIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (object o in missileList)
        {
            var m = AsDict(o, "missile");
            string id = Str(m, "missileId");
            if (String.IsNullOrEmpty(id) || !missileIds.Add(id)) throw new AuditException("missile_id");
            string[] nums = {
                "defaultSpeed", "defaultAcceleration", "ascentSpeed", "ascentAcceleration",
                "terminalSpeed", "terminalAcceleration", "cruiseAltitude", "terminalStartDistance"
            };
            foreach (string key in nums)
            {
                object v = Need(m, key);
                if (v != null) Finite(ToDouble(v, "missile_number"), "missile_number");
            }
            object stress = Need(m, "stressCapacity");
            if (stress != null && !(stress is string && ((string)stress == "low" || (string)stress == "mid" || (string)stress == "high")))
                throw new AuditException("missile_stress");
        }

        var direct = new HashSet<string>(StringComparer.Ordinal);
        var transport = new HashSet<string>(StringComparer.Ordinal);
        var unitDlcExpect = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        long weaponMounts = 0;
        foreach (object o in divisions)
        {
            var d = AsDict(o, "division");
            string divId = Str(d, "divisionId");
            string dlcId = Str(d, "dlcId");
            if (!dlcIds.Contains(dlcId)) throw new AuditException("division_dlc_ref");
            var names = AsDict(Need(d, "names"), "division_names");
            NonEmpty(Str(names, "zh"), "division_zh");
            string coalition = Str(d, "coalition");
            if (coalition != "NATO" && coalition != "PACT" && coalition != "UNKNOWN") throw new AuditException("division_coalition");
            int maxAp = ToInt(Need(d, "maxAP"), "division_ap");
            if (maxAp <= 0) throw new AuditException("division_ap_range");
            IList slots = AsList(Need(d, "slots"), "division_slots");
            if (slots.Count == 0) throw new AuditException("division_slots_empty");
            var seenSlots = new HashSet<string>(StringComparer.Ordinal);
            foreach (object so in slots)
            {
                var s = AsDict(so, "slot");
                string slotName = Str(s, "slot");
                if (!IsSlot(slotName) || !seenSlots.Add(slotName)) throw new AuditException("slot_name");
                IList costs = AsList(Need(s, "costs"), "slot_costs");
                if (costs.Count == 0) throw new AuditException("slot_costs_empty");
                foreach (object c in costs) if (ToInt(c, "slot_cost") < 0) throw new AuditException("slot_cost_negative");
                IList pool = AsList(Need(s, "pool"), "slot_pool");
                if (pool.Count == 0) throw new AuditException("slot_pool_empty");
                string prev = null;
                foreach (object po in pool)
                {
                    var p = AsDict(po, "pool_entry");
                    string uid = Str(p, "unitId");
                    if (String.IsNullOrEmpty(uid) || !unitIds.Contains(uid)) throw new AuditException("pool_unit_ref");
                    if (prev != null && StringComparer.Ordinal.Compare(prev, uid) >= 0) throw new AuditException("pool_sort");
                    prev = uid;
                    direct.Add(uid); AddDlc(unitDlcExpect, uid, dlcId);
                    if (ToLong(Need(p, "unitPrice"), "unit_price") < 0) throw new AuditException("unit_price_negative");
                    object mc = Need(p, "maxCards");
                    if (mc != null && ToLong(mc, "max_cards") < 0) throw new AuditException("max_cards_negative");
                    long baseQty = ToLong(Need(p, "baseQuantity"), "base_quantity");
                    if (baseQty < 0) throw new AuditException("base_quantity_negative");
                    IList xp = AsList(Need(p, "xpMultipliers"), "xp_multipliers");
                    IList qty = AsList(Need(p, "quantityByVet"), "quantity_by_vet");
                    if (xp.Count < 1 || xp.Count > 8 || xp.Count != qty.Count) throw new AuditException("xp_quantity_length");
                    for (int i = 0; i < xp.Count; i++)
                    {
                        double x = ToDouble(xp[i], "xp_value");
                        if (Double.IsNaN(x) || Double.IsInfinity(x) || x < 0) throw new AuditException("xp_value_range");
                        long expected = x <= 0 ? 0 : (long)Math.Round((double)baseQty * x, MidpointRounding.AwayFromZero);
                        if (ToLong(qty[i], "quantity_value") != expected) throw new AuditException("quantity_rounding");
                    }
                    bool wot = ToBool(Need(p, "withoutTransport"), "without_transport");
                    if (!wot) { /* legal: may still have transports; contract only constrains transport code */ }
                    IList transports = AsList(Need(p, "allowedTransports"), "allowed_transports");
                    string prevT = null;
                    foreach (object to in transports)
                    {
                        var t = AsDict(to, "transport_entry");
                        string tid = Str(t, "transportId");
                        if (String.IsNullOrEmpty(tid) || !unitIds.Contains(tid)) throw new AuditException("transport_ref");
                        if (prevT != null && StringComparer.Ordinal.Compare(prevT, tid) >= 0) throw new AuditException("transport_sort");
                        prevT = tid;
                        if (ToLong(Need(t, "transportPrice"), "transport_price") < 0) throw new AuditException("transport_price_negative");
                        transport.Add(tid); AddDlc(unitDlcExpect, tid, dlcId);
                    }
                }
            }
        }
        var closure = new HashSet<string>(direct, StringComparer.Ordinal);
        closure.UnionWith(transport);
        if (!closure.SetEquals(unitIds)) throw new AuditException("unit_closure_mismatch");

        var referencedAmmo = new HashSet<string>(StringComparer.Ordinal);
        var referencedMissiles = new HashSet<string>(StringComparer.Ordinal);
        foreach (object o in unitList)
        {
            var u = AsDict(o, "unit");
            string uid = Str(u, "unitId");
            var names = AsDict(Need(u, "names"), "unit_names");
            object zh = Need(names, "zh"); object en = Need(names, "en");
            if (zh != null) NonEmpty(Str(names, "zh"), "unit_zh");
            if (en != null) NonEmpty(Str(names, "en"), "unit_en");
            if (zh == null && en == null) throw new AuditException("unit_names_missing");
            string coalition = Str(u, "coalition");
            if (coalition != "NATO" && coalition != "PACT" && coalition != "UNKNOWN") throw new AuditException("unit_coalition");
            object slotValue = Need(u, "slot");
            if (slotValue != null && !IsSlot(Str(u, "slot"))) throw new AuditException("unit_slot");
            IList dlcList = AsList(Need(u, "dlcIds"), "unit_dlcs");
            var seenDlc = new HashSet<string>(StringComparer.Ordinal);
            string prevDlc = null;
            foreach (object di in dlcList)
            {
                string id = di as string;
                if (String.IsNullOrEmpty(id) || !dlcIds.Contains(id) || !seenDlc.Add(id)) throw new AuditException("unit_dlc_ref");
                if (prevDlc != null && StringComparer.Ordinal.Compare(prevDlc, id) >= 0) throw new AuditException("unit_dlc_sort");
                prevDlc = id;
            }
            HashSet<string> expectDlc;
            if (!unitDlcExpect.TryGetValue(uid, out expectDlc) || !seenDlc.SetEquals(expectDlc))
                throw new AuditException("unit_dlc_membership");
            if (ToBool(Need(u, "isTransportOnly"), "is_transport_only") != !direct.Contains(uid))
                throw new AuditException("unit_transport_only");
            if (!(Need(u, "isBuilding") is bool)) throw new AuditException("unit_is_building");
            var attrs = AsDict(Need(u, "attributes"), "unit_attributes");
            CheckArmor(attrs, "armorFront"); CheckArmor(attrs, "armorSides"); CheckArmor(attrs, "armorRear"); CheckArmor(attrs, "armorTop");
            object era = Need(attrs, "era"); if (era != null && !(era is bool)) throw new AuditException("unit_era");
            if (!(Need(attrs, "aaRadar") is bool)) throw new AuditException("unit_aa_radar");
            object bomb = Need(attrs, "bombMode"); if (bomb != null) NonEmpty(Str(attrs, "bombMode"), "unit_bomb_mode");
            object price = Need(attrs, "price"); if (price != null && ToLong(price, "unit_price") < 0) throw new AuditException("unit_price_attrs");
            string[] optionalNums = {
                "hp", "speed", "roadSpeed", "fuelCapacity", "fuelMoveDuration", "concealment", "deployTime",
                "packTime", "supplyCapacity", "dangerousness", "ecm", "visionStandard", "visionLow", "visionHigh",
                "opticStandard", "opticLow", "opticHigh", "opticAntiRadar", "altGRU", "planeSpeed", "agilityGRU",
                "flyAltGRU", "nearGroundAltGRU", "bombDist", "bombTime"
            };
            foreach (string key in optionalNums)
            {
                object v = Need(attrs, key);
                if (v != null) Finite(ToDouble(v, "unit_attr_number"), "unit_attr_number");
            }
            AsList(Need(u, "specialties"), "unit_specialties");
            AsList(Need(u, "skills"), "unit_skills");
            object xpId = Need(u, "experienceProfileId");
            if (xpId != null) NonEmpty(xpId as string, "unit_xp_profile");
            IList weapons = AsList(Need(u, "weapons"), "unit_weapons");
            weaponMounts += weapons.Count;
            for (int i = 0; i < weapons.Count; i++)
            {
                var w = AsDict(weapons[i], "weapon");
                if (ToInt(Need(w, "mountIndex"), "mount_index") != i) throw new AuditException("mount_index");
                NonEmpty(Str(w, "weaponId"), "weapon_id");
                string ammoId = Str(w, "ammunitionId");
                if (String.IsNullOrEmpty(ammoId) || !ammoIds.Contains(ammoId)) throw new AuditException("weapon_ammunition_ref");
                referencedAmmo.Add(ammoId);
                object missile = Need(w, "missileId");
                if (missile != null)
                {
                    string mid = missile as string;
                    if (String.IsNullOrEmpty(mid) || !missileIds.Contains(mid)) throw new AuditException("weapon_missile_ref");
                    referencedMissiles.Add(mid);
                }
                if (ToInt(Need(w, "weaponCount"), "weapon_count") < 1) throw new AuditException("weapon_count");
                object salvo = Need(w, "salvoCount"); object rounds = Need(w, "roundsPerSalvo"); object total = Need(w, "totalRounds");
                if (salvo != null) Finite(ToDouble(salvo, "salvo"), "salvo");
                if (rounds != null) { double rv = ToDouble(rounds, "rounds"); Finite(rv, "rounds"); if (rv < 0) throw new AuditException("rounds_negative"); }
                if (salvo != null && rounds != null)
                {
                    double expected = ToDouble(salvo, "salvo") * ToDouble(rounds, "rounds");
                    if (total == null || Math.Abs(ToDouble(total, "total_rounds") - expected) > 1e-9 * Math.Max(1.0, Math.Abs(expected)))
                        throw new AuditException("total_rounds");
                }
                else if (total != null) throw new AuditException("total_rounds_not_null");
                object dfi = Need(w, "damageFamilyIndex");
                if (dfi != null) ToLong(dfi, "damage_family_index");
                object traits = Need(w, "traits");
                if (traits != null) foreach (object tr in AsList(traits, "weapon_traits")) if (!(tr is string)) throw new AuditException("weapon_traits_item");
            }
        }
        if (!referencedAmmo.SetEquals(ammoIds)) throw new AuditException("ammunition_dangling_or_unused");
        if (!referencedMissiles.SetEquals(missileIds)) throw new AuditException("missile_dangling_or_unused");

        var counts = AsDict(Need(manifest, "counts"), "manifest_counts");
        CheckCount(counts, "releasedDlcCount", 16);
        CheckCount(counts, "releasedDivisionCount", 79);
        CheckCount(counts, "dlcCount", dlcs.Count);
        CheckCount(counts, "divisionCount", divisions.Count);
        CheckCount(counts, "unitCount", unitList.Count);
        CheckCount(counts, "weaponMountCount", weaponMounts);
        CheckCount(counts, "ammunitionCount", ammoList.Count);
        CheckCount(counts, "missileCount", missileList.Count);

        var special = AsDict(Need(codec, "specialCodes"), "codec_special_codes");
        CheckCount(special, "divisionCodeOffset", 0);
        CheckCount(special, "unitCodeOffset", 1);
        CheckCount(special, "noTransportCode", 0);
        IList codecDivs = AsList(Need(codec, "divisions"), "codec_divisions");
        IList codecUnits = AsList(Need(codec, "units"), "codec_units");
        if (codecDivs.Count != divisions.Count || codecUnits.Count != unitList.Count) throw new AuditException("codec_counts");
        CheckCodec(codecDivs, "divisionId", divisions, "divisionId", false, "codec_division");
        CheckCodec(codecUnits, "unitId", unitList, "unitId", true, "codec_unit");

        var sb = new StringBuilder();
        sb.Append("AUDIT_PASS divisions=").Append(divisions.Count.ToString(CultureInfo.InvariantCulture))
          .Append(" dlcs=").Append(dlcs.Count.ToString(CultureInfo.InvariantCulture))
          .Append(" units=").Append(unitList.Count.ToString(CultureInfo.InvariantCulture))
          .Append(" weapons=").Append(weaponMounts.ToString(CultureInfo.InvariantCulture))
          .Append(" ammunition=").Append(ammoList.Count.ToString(CultureInfo.InvariantCulture))
          .Append(" missiles=").Append(missileList.Count.ToString(CultureInfo.InvariantCulture))
          .Append(" manifestBytes=").Append(mb.Length.ToString(CultureInfo.InvariantCulture))
          .Append(" manifestSha256=").Append(Sha256(mb))
          .Append(" unitsBytes=").Append(ub.Length.ToString(CultureInfo.InvariantCulture))
          .Append(" unitsSha256=").Append(Sha256(ub))
          .Append(" codecMapBytes=").Append(cb.Length.ToString(CultureInfo.InvariantCulture))
          .Append(" codecMapSha256=").Append(Sha256(cb))
          .Append(" splashSuppressNonEmpty=").Append(splashSuppressNonEmpty.ToString(CultureInfo.InvariantCulture))
          .Append(" dispersionMinNonEmpty=").Append(dispersionMinNonEmpty.ToString(CultureInfo.InvariantCulture))
          .Append(" dispersionMaxNonEmpty=").Append(dispersionMaxNonEmpty.ToString(CultureInfo.InvariantCulture))
          .Append(" expectedSplashSuppressNonEmpty=").Append(expectedSplashNonEmpty.ToString(CultureInfo.InvariantCulture))
          .Append(" expectedDispersionMinNonEmpty=").Append(expectedDispMinNonEmpty.ToString(CultureInfo.InvariantCulture))
          .Append(" expectedDispersionMaxNonEmpty=").Append(expectedDispMaxNonEmpty.ToString(CultureInfo.InvariantCulture))
          .Append(" inputAmmoExtensionsChecked=").Append(inputExtensionsChecked ? "1" : "0");
        Console.WriteLine(sb.ToString());
    }

    static Dictionary<string, double?[]> ReadExpectedExtensions(string path)
    {
        byte[] bytes = Read(path, 128 * 1024 * 1024, "input_snapshot");
        var root = AsDict(Parse(bytes), "input_snapshot");
        var weapons = AsDict(Need(root, "weapons"), "input_weapons");
        var map = new Dictionary<string, double?[]>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, object> kv in weapons)
        {
            IList list = AsList(kv.Value, "input_unit_weapons");
            foreach (object item in list)
            {
                var w = AsDict(item, "input_weapon");
                string ammo = Str(w, "a");
                if (String.IsNullOrEmpty(ammo)) throw new AuditException("input_weapon_ammo");
                double? splash = ReadSnapshotExtension(w, "sps", "RadiusSplashSuppressDamagesGRU");
                double? dispMin = ReadSnapshotExtension(w, "dmn", "DispersionAtMinRangeGRU");
                double? dispMax = ReadSnapshotExtension(w, "dmx", "DispersionAtMaxRangeGRU");
                double?[] candidate = new double?[] { splash, dispMin, dispMax };
                double?[] prior;
                if (map.TryGetValue(ammo, out prior))
                {
                    if (!NullableDoubleEquals(prior[0], candidate[0])
                        || !NullableDoubleEquals(prior[1], candidate[1])
                        || !NullableDoubleEquals(prior[2], candidate[2]))
                        throw new AuditException("input_ammunition_extension_conflict");
                }
                else map[ammo] = candidate;
            }
        }
        return map;
    }

    static double? ReadSnapshotExtension(Dictionary<string, object> weapon, string topKey, string paramKey)
    {
        double? top = OptionalNumber(weapon, topKey);
        double? fromParams = null;
        object prObj;
        if (weapon.TryGetValue("pr", out prObj) && prObj != null)
            fromParams = OptionalNumber(AsDict(prObj, "input_weapon_params"), paramKey);
        if (top.HasValue && fromParams.HasValue && !NullableDoubleEquals(top, fromParams))
            throw new AuditException("input_ammunition_extension_conflict");
        return top ?? fromParams;
    }

    static double? OptionalNumber(Dictionary<string, object> d, string key)
    {
        object v;
        if (!d.TryGetValue(key, out v) || v == null) return null;
        return ToDouble(v, key);
    }

    static bool NullableDoubleEquals(double? a, double? b)
    {
        if (!a.HasValue && !b.HasValue) return true;
        if (!a.HasValue || !b.HasValue) return false;
        return a.Value == b.Value;
    }

    static void CheckCodec(IList codecList, string idKey, IList sourceList, string sourceIdKey, bool isUnit, string diag)
    {
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var seenCodes = new HashSet<long>();
        string prev = null;
        foreach (object o in codecList)
        {
            var e = AsDict(o, diag);
            string id = Str(e, idKey);
            if (String.IsNullOrEmpty(id) || !seenIds.Add(id) || !IsSourceId(sourceList, sourceIdKey, id))
                throw new AuditException(diag + "_id");
            if (prev != null && StringComparer.Ordinal.Compare(prev, id) >= 0) throw new AuditException(diag + "_sort");
            prev = id;
            long code = ToLong(Need(e, "code"), diag + "_code");
            if (seenCodes.Contains(code)) throw new AuditException(diag + "_code_duplicate");
            if (isUnit) { if (code < 1 || code > 16777215L) throw new AuditException(diag + "_range"); }
            else { if (code < 0 || code > 16777215L) throw new AuditException(diag + "_range"); }
            seenCodes.Add(code);
        }
    }

    static bool IsSourceId(IList list, string key, string id)
    {
        foreach (object o in list)
        {
            var d = o as Dictionary<string, object>;
            if (d != null && String.Equals(d[key] as string, id, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    static void CheckManifestFiles(Dictionary<string, object> manifest, byte[] codecBytes, byte[] unitsBytes)
    {
        IList files = Arr(manifest, "files");
        if (files.Count != 2) throw new AuditException("manifest_files_count");
        byte[][] bytes = { codecBytes, unitsBytes };
        string[] names = { "codec-map.json", "units.json" };
        for (int i = 0; i < 2; i++)
        {
            var f = AsDict(files[i], "manifest_file");
            if (Str(f, "path") != names[i]) throw new AuditException("manifest_file_order");
            long size = ToLong(Need(f, "sizeBytes"), "manifest_size");
            if (size != bytes[i].LongLength) throw new AuditException("manifest_size_mismatch");
            string sha = Str(f, "sha256");
            if (!Sha.IsMatch(sha ?? "")) throw new AuditException("manifest_sha_format");
            if (sha != Sha256(bytes[i])) throw new AuditException("manifest_hash_mismatch");
        }
    }

    static void ValidateEnvelope(Dictionary<string, object> doc)
    {
        string schema = Str(doc, "schemaVersion");
        if (!Semver.IsMatch(schema ?? "")) throw new AuditException("envelope_schema");
        if (Str(doc, "audience") != "public") throw new AuditException("envelope_audience");
        if (Str(doc, "policyVersion") != "public-visibility-policy-v1") throw new AuditException("envelope_policy_version");
        string[] hashes = { "publicPolicyJsonSha256", "publicPolicyZhSha256", "publicPolicyEnSha256" };
        foreach (string h in hashes) if (!Sha.IsMatch(Str(doc, h) ?? "")) throw new AuditException("envelope_policy_hash");
        if (!Dataset.IsMatch(Str(doc, "datasetVersion") ?? "")) throw new AuditException("envelope_dataset_version");
    }

    static void SameEnvelope(Dictionary<string, object> doc, Dictionary<string, object> manifest, string diag)
    {
        string[] fields = {
            "schemaVersion", "audience", "policyVersion", "publicPolicyJsonSha256",
            "publicPolicyZhSha256", "publicPolicyEnSha256", "datasetVersion"
        };
        foreach (string f in fields) if (Str(doc, f) != Str(manifest, f)) throw new AuditException(diag + "_envelope_mismatch");
    }

    static void CheckSortedIds(IList list, string key, string diag)
    {
        string prev = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (object o in list)
        {
            var d = AsDict(o, diag);
            string id = Str(d, key);
            if (String.IsNullOrEmpty(id) || !seen.Add(id)) throw new AuditException(diag + "_id");
            if (prev != null && StringComparer.Ordinal.Compare(prev, id) >= 0) throw new AuditException(diag + "_order");
            prev = id;
        }
    }

    static void CheckArmor(Dictionary<string, object> attrs, string key)
    {
        object v = Need(attrs, key);
        if (v == null) return;
        var a = AsDict(v, key);
        NonEmpty(Str(a, "family"), key + "_family");
        ToLong(Need(a, "index"), key + "_index");
    }

    static void CheckCount(Dictionary<string, object> d, string key, long expected)
    {
        if (ToLong(Need(d, key), "count_" + key) != expected) throw new AuditException("count_" + key);
    }

    static void AddDlc(Dictionary<string, HashSet<string>> map, string unitId, string dlcId)
    {
        HashSet<string> set;
        if (!map.TryGetValue(unitId, out set)) { set = new HashSet<string>(StringComparer.Ordinal); map[unitId] = set; }
        set.Add(dlcId);
    }

    static bool IsSlot(string s) { return Array.IndexOf(Slots, s) >= 0; }

    static void CheckWireBytes(byte[] b, string diag)
    {
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) throw new AuditException(diag + "_bom");
        for (int i = 0; i < b.Length; i++) if (b[i] == 13) throw new AuditException(diag + "_cr");
        if (b.Length == 0 || b[b.Length - 1] != 10) throw new AuditException(diag + "_lf");
        try { new UTF8Encoding(false, true).GetString(b); }
        catch (Exception) { throw new AuditException(diag + "_utf8"); }
    }

    static byte[] Read(string path, int limit, string diag)
    {
        if (!File.Exists(path)) throw new AuditException(diag + "_missing");
        var fi = new FileInfo(path);
        if (fi.Length > limit || fi.Length > Int32.MaxValue) throw new AuditException(diag + "_too_large");
        return File.ReadAllBytes(path);
    }

    static string Sha256(byte[] bytes)
    {
        using (var sha = SHA256.Create())
        {
            byte[] h = sha.ComputeHash(bytes);
            var sb = new StringBuilder(64);
            foreach (byte b in h) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }
    }

    static object Parse(byte[] bytes)
    {
        try
        {
            string text = new UTF8Encoding(false, true).GetString(bytes);
            var ser = new JavaScriptSerializer();
            ser.MaxJsonLength = Int32.MaxValue;
            ser.RecursionLimit = 256;
            return ser.DeserializeObject(text);
        }
        catch (Exception) { throw new AuditException("json_parse"); }
    }

    static object Need(Dictionary<string, object> d, string key)
    {
        object v;
        if (d == null || !d.TryGetValue(key, out v)) throw new AuditException("missing_" + key);
        return v;
    }

    static Dictionary<string, object> AsDict(object v, string diag)
    {
        var d = v as Dictionary<string, object>;
        if (d == null) throw new AuditException(diag + "_type");
        return d;
    }

    static IList AsList(object v, string diag)
    {
        var l = v as IList;
        if (l == null) throw new AuditException(diag + "_type");
        return l;
    }

    static IList Arr(Dictionary<string, object> d, string key)
    {
        return AsList(Need(d, key), key);
    }

    static string Str(Dictionary<string, object> d, string key)
    {
        object v = Need(d, key);
        if (v == null) return null;
        string s = v as string;
        if (s == null) throw new AuditException("string_" + key);
        return s;
    }

    static void NonEmpty(string s, string diag)
    {
        if (String.IsNullOrEmpty(s) || String.IsNullOrWhiteSpace(s)) throw new AuditException(diag);
    }

    static bool ToBool(object v, string diag)
    {
        if (!(v is bool)) throw new AuditException(diag + "_type");
        return (bool)v;
    }

    static long ToLong(object v, string diag)
    {
        double d = ToDouble(v, diag);
        if (d != Math.Truncate(d) || d < Int64.MinValue || d > Int64.MaxValue) throw new AuditException(diag + "_integer");
        return (long)d;
    }

    static int ToInt(object v, string diag)
    {
        long l = ToLong(v, diag);
        if (l < Int32.MinValue || l > Int32.MaxValue) throw new AuditException(diag + "_int_range");
        return (int)l;
    }

    static double ToDouble(object v, string diag)
    {
        if (v == null || v is bool || v is string) throw new AuditException(diag + "_number_type");
        try
        {
            double d = Convert.ToDouble(v, CultureInfo.InvariantCulture);
            Finite(d, diag);
            return d;
        }
        catch (AuditException) { throw; }
        catch (Exception) { throw new AuditException(diag + "_number_format"); }
    }

    static void Finite(double d, string diag)
    {
        if (Double.IsNaN(d) || Double.IsInfinity(d)) throw new AuditException(diag + "_finite");
    }
}
