using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

internal static class PublicBundleVerifier
{
    sealed class FileEntry
    {
        public string Path;
        public long SizeBytes;
        public string Sha256;
        public long HardLimit;
        public byte[] Bytes;
    }

    public static ExportResult VerifyDirectory(string dir)
    {
        if (String.IsNullOrEmpty(dir) || !Directory.Exists(dir)) throw ExportErrors.Schema("verify-dir-missing");
        string manifestPath = Path.Combine(dir, "manifest.json");
        byte[] manifestBytes = SafeIO.ReadBounded(manifestPath, PublicExportConstants.HardManifestBytes + 1, "manifest-read", false);
        if (manifestBytes.Length > PublicExportConstants.HardManifestBytes) throw ExportErrors.TooLarge("manifest-limit");
        object manifestObj = ParseStrictArtifact(manifestBytes, "manifest");
        var manifest = (Dictionary<string, object>)manifestObj;
        ValidateEnvelope(manifest);
        string generatedAt = RequireString(manifest, "generatedAtUtc", "manifest-generated-at");
        if (!Regex.IsMatch(generatedAt, @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$", RegexOptions.CultureInvariant))
            throw ExportErrors.Schema("manifest-generated-at-format");
        var entries = ReadFileEntries(manifest);
        var byPath = new Dictionary<string, FileEntry>(StringComparer.Ordinal);
        foreach (FileEntry e in entries) byPath[e.Path] = e;

        foreach (FileEntry e in entries)
        {
            string fullPath = Path.Combine(dir, e.Path);
            if (!File.Exists(fullPath)) throw ExportErrors.Schema("verify-artifact-missing");
            FileInfo fi = new FileInfo(fullPath);
            if (fi.Length != e.SizeBytes) throw ExportErrors.SizeMismatch("verify-size-" + e.Path);
            if (e.SizeBytes > e.HardLimit) throw ExportErrors.TooLarge("verify-limit-" + e.Path);
            e.Bytes = SafeIO.ReadBounded(fullPath, (int)e.SizeBytes, "verify-read-" + e.Path, false);
            if (e.Bytes.LongLength != e.SizeBytes) throw ExportErrors.SizeMismatch("verify-size-" + e.Path);
        }

        object unitsObj = null, codecObj = null;
        try
        {
            unitsObj = ParseStrictArtifact(byPath["units.json"].Bytes, "units");
            codecObj = ParseStrictArtifact(byPath["codec-map.json"].Bytes, "codec-map");
            var units = (Dictionary<string, object>)unitsObj;
            var codec = (Dictionary<string, object>)codecObj;
            ValidateEnvelope(units);
            ValidateEnvelope(codec);
            CompareEnvelopeToManifest(units, manifest);
            CompareEnvelopeToManifest(codec, manifest);
            ValidateSemantics(units, codec, manifest);
        }
        catch (ExportException semantic)
        {
            if (!AllHashesMatch(entries, manifest)) throw ExportErrors.HashMismatch("verify-hash-after-semantic");
            throw semantic;
        }
        catch (Exception)
        {
            if (!AllHashesMatch(entries, manifest)) throw ExportErrors.HashMismatch("verify-hash-after-parse");
            throw ExportErrors.Schema("verify-artifact-schema");
        }
        if (!AllHashesMatch(entries, manifest)) throw ExportErrors.HashMismatch("verify-hash");

        var result = new ExportResult();
        result.Mode = "verify";
        result.DatasetVersion = JsonCodec.AsString(manifest["datasetVersion"]);
        result.GeneratedAtUtc = generatedAt;
        result.ManifestSizeBytes = manifestBytes.Length;
        result.ManifestSha256 = TextAndHash.Sha256Hex(manifestBytes);
        FillCounts(result, manifest, (Dictionary<string, object>)unitsObj);
        FileEntry ce = byPath["codec-map.json"];
        FileEntry ue = byPath["units.json"];
        result.CodecMapSizeBytes = (int)ce.SizeBytes;
        result.UnitsSizeBytes = (int)ue.SizeBytes;
        result.CodecMapSha256 = ce.Sha256;
        result.UnitsSha256 = ue.Sha256;
        return result;
    }

    static object ParseStrictArtifact(byte[] bytes, string label)
    {
        try
        {
            string text = TextAndHash.DecodeStrict(bytes, true, true);
            if (text.IndexOf('\r') >= 0) throw new FormatException("cr");
            return JsonCodec.Parse(text);
        }
        catch (ExportException) { throw; }
        catch (Exception) { throw ExportErrors.Schema(label + "-parse"); }
    }

    static void ValidateEnvelope(Dictionary<string, object> doc)
    {
        string schema = RequireString(doc, "schemaVersion", "envelope-schema");
        if (!Regex.IsMatch(schema, @"^1\.\d+\.\d+$", RegexOptions.CultureInvariant))
            throw ExportErrors.VersionUnsupported("envelope-schema-window");
        string audience = RequireString(doc, "audience", "envelope-audience");
        if (audience != PublicExportConstants.Audience) throw ExportErrors.AudienceDenied("envelope-audience-value");
        string policyVersion = RequireString(doc, "policyVersion", "envelope-policy-version");
        if (policyVersion != PublicExportConstants.PolicyVersion) throw ExportErrors.Policy("envelope-policy-version-value");
        string j = RequireString(doc, "publicPolicyJsonSha256", "envelope-json-sha");
        string z = RequireString(doc, "publicPolicyZhSha256", "envelope-zh-sha");
        string e = RequireString(doc, "publicPolicyEnSha256", "envelope-en-sha");
        if (!TextAndHash.IsSha256(j) || !TextAndHash.IsSha256(z) || !TextAndHash.IsSha256(e))
            throw ExportErrors.Policy("envelope-policy-sha-format");
        string dv = RequireString(doc, "datasetVersion", "envelope-dataset-version");
        if (!Regex.IsMatch(dv, @"^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$", RegexOptions.CultureInvariant))
            throw ExportErrors.Schema("envelope-dataset-version-value");
    }

    static void CompareEnvelopeToManifest(Dictionary<string, object> doc, Dictionary<string, object> manifest)
    {
        string[] fields = {
            "schemaVersion", "audience", "policyVersion", "publicPolicyJsonSha256",
            "publicPolicyZhSha256", "publicPolicyEnSha256", "datasetVersion"
        };
        foreach (string f in fields)
        {
            if (RequireString(doc, f, "cross-field") != RequireString(manifest, f, "cross-field"))
                throw ExportErrors.Policy("cross-artifact-envelope-mismatch");
        }
    }

    static List<FileEntry> ReadFileEntries(Dictionary<string, object> manifest)
    {
        List<object> files = RequireArray(manifest, "files", "manifest-files");
        if (files.Count != 2) throw ExportErrors.Schema("manifest-files-count");
        var list = new List<FileEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (object item in files)
        {
            Dictionary<string, object> f = RequireObject(item, "manifest-file-entry");
            string path = RequireString(f, "path", "manifest-file-path");
            if (path != "codec-map.json" && path != "units.json") throw ExportErrors.Schema("manifest-file-path-value");
            if (!Regex.IsMatch(path, @"^[A-Za-z0-9][A-Za-z0-9._/-]*\.json$", RegexOptions.CultureInvariant) || path.Length > 128)
                throw ExportErrors.Schema("manifest-file-path-format");
            if (!seen.Add(path)) throw ExportErrors.Schema("manifest-file-duplicate");
            double? sizeValue = OptNumber(f, "sizeBytes");
            if (!sizeValue.HasValue || sizeValue.Value < 0 || sizeValue.Value != Math.Truncate(sizeValue.Value) || sizeValue.Value > Int64.MaxValue)
                throw ExportErrors.Schema("manifest-file-size");
            string sha = RequireString(f, "sha256", "manifest-file-sha");
            if (!TextAndHash.IsSha256(sha)) throw ExportErrors.Schema("manifest-file-sha-format");
            long limit = path == "units.json" ? PublicExportConstants.HardUnitsBytes : PublicExportConstants.HardCodecMapBytes;
            long size = (long)sizeValue.Value;
            if (size > limit) throw ExportErrors.TooLarge("manifest-file-size-limit");
            list.Add(new FileEntry { Path = path, SizeBytes = size, Sha256 = sha, HardLimit = limit });
        }
        if (!seen.Contains("codec-map.json") || !seen.Contains("units.json")) throw ExportErrors.Schema("manifest-files-missing");
        if (list[0].Path != "codec-map.json" || list[1].Path != "units.json") throw ExportErrors.Policy("manifest-files-order");
        return list;
    }

    static bool AllHashesMatch(List<FileEntry> entries, Dictionary<string, object> manifest)
    {
        foreach (FileEntry e in entries)
        {
            if (e.Bytes == null) return false;
            if (TextAndHash.Sha256Hex(e.Bytes) != e.Sha256) return false;
        }
        return true;
    }

    static void ValidateSemantics(Dictionary<string, object> units, Dictionary<string, object> codec, Dictionary<string, object> manifest)
    {
        List<object> dlcs = RequireArray(units, "dlcs", "units-dlcs");
        List<object> divisions = RequireArray(units, "divisions", "units-divisions");
        List<object> unitList = RequireArray(units, "units", "units-units");
        List<object> ammoList = RequireArray(units, "ammunition", "units-ammunition");
        List<object> missileList = RequireArray(units, "missiles", "units-missiles");
        if (dlcs.Count != 16 || divisions.Count != 79) throw ExportErrors.Policy("verify-policy-counts");
        RequireSortedIds(dlcs, "dlcId", "verify-dlcs-sort");
        RequireSortedIds(divisions, "divisionId", "verify-divisions-sort");
        RequireSortedIds(unitList, "unitId", "verify-units-sort");
        RequireSortedIds(ammoList, "ammunitionId", "verify-ammunition-sort");
        RequireSortedIds(missileList, "missileId", "verify-missiles-sort");
        var dlcIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (object o in dlcs) dlcIds.Add(RequireString((Dictionary<string, object>)o, "dlcId", "verify-dlc-id"));
        var unitIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (object o in unitList) unitIds.Add(RequireString((Dictionary<string, object>)o, "unitId", "verify-unit-id"));
        var ammoIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (object o in ammoList) ammoIds.Add(RequireString((Dictionary<string, object>)o, "ammunitionId", "verify-ammo-id"));
        var missileIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (object o in missileList) missileIds.Add(RequireString((Dictionary<string, object>)o, "missileId", "verify-missile-id"));

        var referencedAmmo = new HashSet<string>(StringComparer.Ordinal);
        var referencedMissiles = new HashSet<string>(StringComparer.Ordinal);
        long weaponMounts = 0;
        foreach (object o in unitList)
        {
            Dictionary<string, object> u = RequireObject(o, "verify-unit");
            List<object> dlcIdsOfUnit = RequireArray(u, "dlcIds", "verify-unit-dlcs");
            foreach (object d in dlcIdsOfUnit)
                if (!dlcIds.Contains(RequireStringValue(d, "verify-unit-dlc"))) throw ExportErrors.Policy("verify-unit-dlc-ref");
            List<object> weapons = RequireArray(u, "weapons", "verify-unit-weapons");
            weaponMounts += weapons.Count;
            for (int i = 0; i < weapons.Count; i++)
            {
                Dictionary<string, object> w = RequireObject(weapons[i], "verify-weapon");
                double? mi = OptNumber(w, "mountIndex");
                if (!mi.HasValue || mi.Value != i) throw ExportErrors.Policy("verify-mount-index");
                string ammo = RequireString(w, "ammunitionId", "verify-weapon-ammo");
                if (!ammoIds.Contains(ammo)) throw ExportErrors.Policy("verify-weapon-ammo-ref");
                referencedAmmo.Add(ammo);
                string missile = OptString(w, "missileId");
                if (missile != null)
                {
                    if (!missileIds.Contains(missile)) throw ExportErrors.Policy("verify-weapon-missile-ref");
                    referencedMissiles.Add(missile);
                }
            }
        }
        if (!referencedAmmo.SetEquals(ammoIds) || !referencedMissiles.SetEquals(missileIds))
            throw ExportErrors.Policy("verify-ammo-missile-closure");
        foreach (object o in divisions)
        {
            Dictionary<string, object> d = RequireObject(o, "verify-division");
            string dlc = RequireString(d, "dlcId", "verify-division-dlc");
            if (!dlcIds.Contains(dlc)) throw ExportErrors.Policy("verify-division-dlc-ref");
            List<object> slots = RequireArray(d, "slots", "verify-division-slots");
            if (slots.Count == 0) throw ExportErrors.Policy("verify-slots-empty");
            foreach (object so in slots)
            {
                Dictionary<string, object> s = RequireObject(so, "verify-slot");
                List<object> pool = RequireArray(s, "pool", "verify-pool");
                foreach (object po in pool)
                {
                    Dictionary<string, object> p = RequireObject(po, "verify-pool-entry");
                    string uid = RequireString(p, "unitId", "verify-pool-unit");
                    if (!unitIds.Contains(uid)) throw ExportErrors.Policy("verify-pool-unit-ref");
                    List<object> transports = RequireArray(p, "allowedTransports", "verify-transports");
                    foreach (object to in transports)
                    {
                        Dictionary<string, object> t = RequireObject(to, "verify-transport");
                        if (!unitIds.Contains(RequireString(t, "transportId", "verify-transport-id")))
                            throw ExportErrors.Policy("verify-transport-ref");
                    }
                }
            }
        }

        Dictionary<string, object> counts = RequireObject(manifest["counts"], "manifest-counts");
        CheckCount(counts, "releasedDlcCount", 16);
        CheckCount(counts, "releasedDivisionCount", 79);
        CheckCount(counts, "dlcCount", dlcs.Count);
        CheckCount(counts, "divisionCount", divisions.Count);
        CheckCount(counts, "unitCount", unitList.Count);
        CheckCount(counts, "weaponMountCount", weaponMounts);
        CheckCount(counts, "ammunitionCount", ammoList.Count);
        CheckCount(counts, "missileCount", missileList.Count);

        Dictionary<string, object> special = RequireObject(codec["specialCodes"], "codec-special-codes");
        CheckCount(special, "divisionCodeOffset", 0);
        CheckCount(special, "unitCodeOffset", 1);
        CheckCount(special, "noTransportCode", 0);
        List<object> codecDivs = RequireArray(codec, "divisions", "codec-divisions");
        List<object> codecUnits = RequireArray(codec, "units", "codec-units");
        if (codecDivs.Count != divisions.Count || codecUnits.Count != unitList.Count)
            throw ExportErrors.Policy("verify-codec-count");
        var codecDivIds = new HashSet<string>(StringComparer.Ordinal);
        var divCodes = new HashSet<long>();
        foreach (object o in codecDivs)
        {
            Dictionary<string, object> e = RequireObject(o, "verify-codec-division");
            string id = RequireString(e, "divisionId", "verify-codec-division-id");
            long code = RequireCode(e, true);
            if (!codecDivIds.Add(id) || !divCodes.Add(code)) throw ExportErrors.Policy("verify-codec-division-duplicate");
        }
        var codecUnitIds = new HashSet<string>(StringComparer.Ordinal);
        var unitCodes = new HashSet<long>();
        foreach (object o in codecUnits)
        {
            Dictionary<string, object> e = RequireObject(o, "verify-codec-unit");
            string id = RequireString(e, "unitId", "verify-codec-unit-id");
            long code = RequireCode(e, false);
            if (!codecUnitIds.Add(id) || !unitCodes.Add(code)) throw ExportErrors.Policy("verify-codec-unit-duplicate");
        }
        var divisionIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (object o in divisions) divisionIds.Add(RequireString((Dictionary<string, object>)o, "divisionId", "verify-division-id"));
        if (!codecDivIds.SetEquals(divisionIds) || !codecUnitIds.SetEquals(unitIds))
            throw ExportErrors.Policy("verify-codec-entity-set");
    }

    static long RequireCode(Dictionary<string, object> e, bool division)
    {
        double? n = OptNumber(e, "code");
        if (!n.HasValue || n.Value != Math.Truncate(n.Value)) throw ExportErrors.Schema("verify-code-number");
        long code = (long)n.Value;
        if (division) { if (code < 0 || code > PublicExportConstants.MaxUnitCode) throw ExportErrors.Policy("verify-division-code-range"); }
        else { if (code < 1 || code > PublicExportConstants.MaxUnitCode) throw ExportErrors.Policy("verify-unit-code-range"); }
        return code;
    }

    static void RequireSortedIds(List<object> list, string key, string diag)
    {
        string prev = null;
        bool first = true;
        foreach (object o in list)
        {
            Dictionary<string, object> d = RequireObject(o, diag);
            string id = RequireString(d, key, diag);
            if (String.IsNullOrEmpty(id)) throw ExportErrors.Policy(diag);
            if (!first && StringComparer.Ordinal.Compare(prev, id) >= 0) throw ExportErrors.Policy(diag);
            prev = id;
            first = false;
        }
    }

    static void CheckCount(Dictionary<string, object> d, string key, long expected)
    {
        double? v = OptNumber(d, key);
        if (!v.HasValue || v.Value != Math.Truncate(v.Value) || (long)v.Value != expected)
            throw ExportErrors.Policy("verify-count-" + key);
    }

    static void FillCounts(ExportResult r, Dictionary<string, object> manifest, Dictionary<string, object> units)
    {
        Dictionary<string, object> counts = (Dictionary<string, object>)manifest["counts"];
        r.DlcCount = (int)((double)counts["dlcCount"]);
        r.DivisionCount = (int)((double)counts["divisionCount"]);
        r.UnitCount = (int)((double)counts["unitCount"]);
        r.WeaponMountCount = (int)((double)counts["weaponMountCount"]);
        r.AmmunitionCount = (int)((double)counts["ammunitionCount"]);
        r.MissileCount = (int)((double)counts["missileCount"]);
    }

    static Dictionary<string, object> RequireObject(object value, string diag)
    {
        var d = value as Dictionary<string, object>;
        if (d == null) throw ExportErrors.Schema(diag);
        return d;
    }

    static List<object> RequireArray(Dictionary<string, object> d, string key, string diag)
    {
        object v;
        if (!d.TryGetValue(key, out v)) throw ExportErrors.Schema(diag);
        var a = v as List<object>;
        if (a == null) throw ExportErrors.Schema(diag);
        return a;
    }

    static string RequireString(Dictionary<string, object> d, string key, string diag)
    {
        object v;
        if (!d.TryGetValue(key, out v)) throw ExportErrors.Schema(diag);
        var s = v as string;
        if (s == null) throw ExportErrors.Schema(diag);
        return s;
    }

    static string RequireStringValue(object v, string diag)
    {
        var s = v as string;
        if (s == null) throw ExportErrors.Schema(diag);
        return s;
    }

    static string OptString(Dictionary<string, object> d, string key)
    {
        object v;
        if (!d.TryGetValue(key, out v) || v == null) return null;
        var s = v as string;
        if (s == null) throw ExportErrors.Schema("verify-string-null");
        return s;
    }

    static double? OptNumber(Dictionary<string, object> d, string key)
    {
        object v;
        if (!d.TryGetValue(key, out v) || v == null) return null;
        if (!(v is double)) throw ExportErrors.Schema("verify-number");
        return (double)v;
    }
}
