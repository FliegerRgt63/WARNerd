using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

/// <summary>
/// Persistent cache for the structured PatchNotes diff. It caches only the NoteResult DTO,
/// never the generated HTML. Cache keys include schema, engine, devMode and both source fingerprints.
/// </summary>
public static class PatchDiffCache
{
    public const string CacheSchema = "patch-cache-v6";
    [ThreadStatic] public static string LastError;
    public static bool Enabled { get { return Environment.GetEnvironmentVariable("WARNERD_NO_PATCH_CACHE") != "1"; } }

    sealed class Envelope { public string checksum { get; set; } public string payload { get; set; } }
    public class CacheDoc
    {

        public string schema;
        public string engine;
        public string oldVersion;
        public string newVersion;
        public string oldFingerprint;
        public string newFingerprint;
        public bool devMode;
        public string policyVersion;
        public string publicPolicyJsonSha256;
        public string publicPolicyZhSha256;
        public string publicPolicyEnSha256;
        public List<PatchNotesCore.UnitChange> unitChanges = new List<PatchNotesCore.UnitChange>();
        public Dictionary<string, List<PatchNotesCore.UnitChange>> divChanges = new Dictionary<string, List<PatchNotesCore.UnitChange>>();
        public Dictionary<string, Dictionary<string, List<PatchNotesCore.Chg>>> divCostChanges = new Dictionary<string, Dictionary<string, List<PatchNotesCore.Chg>>>();
        public Dictionary<string, Dictionary<string, int[]>> divCostOld = new Dictionary<string, Dictionary<string, int[]>>();
        public Dictionary<string, Dictionary<string, int[]>> divCostNew = new Dictionary<string, Dictionary<string, int[]>>();
        public List<string> divAdded = new List<string>();
        public List<string> divRemoved = new List<string>();
        public List<string> hiddenDivs = new List<string>();
        public List<string> divEnMissing = new List<string>();
        public List<string> oldDivisions = new List<string>();
        public List<string> newDivisions = new List<string>();
        public Dictionary<string, string> divEn = new Dictionary<string, string>();
        public Dictionary<string, string> unitDlc = new Dictionary<string, string>();
        public Dictionary<string, string> unitDlcOld = new Dictionary<string, string>();
        public Dictionary<string, List<string>> newDivUnits = new Dictionary<string, List<string>>();
        public int statDivs, statUnits, statChanges;
    }

    public static string CacheDirectory = Path.Combine(Path.GetTempPath(), "warnerd-patch-cache");

    static string cachedEngine;
    public static string EngineFingerprint()
    {
        if (!string.IsNullOrEmpty(cachedEngine)) return cachedEngine;
        try
        {
            string path = typeof(PatchNotesCore).Assembly.Location;
            if (!string.IsNullOrEmpty(path) && File.Exists(path)) return cachedEngine = Sha256File(path);
        }
        catch { }
        return cachedEngine = (typeof(PatchNotesCore).Assembly.FullName ?? "unknown-engine");
    }

    static readonly string[] Manifest =
    {
        "GameData/Gameplay/Constantes/BombTrajectoryConfigs.ndf",
        "GameData/Gameplay/Constantes/GDConstants.ndf",
        "GameData/Gameplay/Constantes/WargameArmoryConstantes.ndf",
        "GameData/Generated/Gameplay/Gfx/DamageStairTypeEvolutionOverRangeDescriptor.ndf",
        "GameData/Generated/Gameplay/Gfx/MissileDescriptors.ndf",
        "GameData/Generated/Gameplay/Gfx/CapaciteList.ndf",
        "GameData/Generated/Gameplay/Gfx/ExperienceLevels.ndf",
        "GameData/Generated/UserInterface/UnitSpecialties.ndf",
        "GameData/Generated/Gameplay/Effects/EffetsSurUnite.ndf",
        "GameData/Generated/Gameplay/TacticalUnits.ndf",
        "GameData/Generated/Gameplay/Gfx/UniteDescriptor.ndf",
        "GameData/Generated/Gameplay/Gfx/WeaponDescriptor.ndf",
        "GameData/Generated/Gameplay/Gfx/Ammunition.ndf",
        "GameData/Generated/Gameplay/Gfx/AmmunitionMissiles.ndf",
        "GameData/Generated/Gameplay/Decks/DivisionRules.ndf",
        "GameData/Generated/Gameplay/Decks/DivisionCostMatrix.ndf",
        "GameData/Generated/Gameplay/Decks/Divisions.ndf"
    };

    public static string FingerprintDir(string dir, string version = null)
    {
        StringBuilder sb = new StringBuilder();
        string full = "";
        try { full = Path.GetFullPath(dir ?? ""); } catch { full = dir ?? ""; }
        sb.Append("core=").Append(PatchNotesCore.CoreVersion).Append(";dir=").Append(full).Append(';');
        foreach (string rel in Manifest)
        {
            string p = Path.Combine(full, rel.Replace('/', Path.DirectorySeparatorChar));
            AppendFile(sb, rel, p);
        }
        try
        {
            string shared = Path.GetFullPath(Path.Combine(full, "..", "ExampleAssets", "Localisation", "UNITS.csv"));
            AppendFile(sb, "shared:ExampleAssets/Localisation/UNITS.csv", shared);
        }
        catch { sb.Append("shared:missing;"); }
        string app = AppDomain.CurrentDomain.BaseDirectory;
        foreach (string rel in new[] { "../ExampleAssets/Localisation/UNITS.csv", "../../ExampleAssets/Localisation/UNITS.csv" })
            AppendFile(sb, rel, Path.Combine(app, rel));
        AppendFile(sb, "snapshot", Path.Combine(app, "cache", (version ?? Path.GetFileName(full)) + ".json"));
        return HashString(sb.ToString());
    }

    static void AppendFile(StringBuilder sb, string rel, string path)
    {
        try
        {
            if (!File.Exists(path)) { sb.Append(rel).Append("=missing;"); return; }
            FileInfo fi = new FileInfo(path);
            sb.Append(rel).Append('=').Append(fi.Length).Append(':').Append(fi.LastWriteTimeUtc.Ticks).Append(':').Append(Sha256File(path)).Append(';');
        }
        catch (IOException ex) { throw new IOException("Fingerprint failed: " + path, ex); }
    }

    public static string Key(string oldVersion, string newVersion, string oldDir, string newDir, bool devMode)
    {
        string canonical = CacheSchema + "|" + EngineFingerprint() + "|" + PatchNotesCore.PolicyFingerprint(devMode) + "|" + (devMode ? "1" : "0") + "|" +
                           (oldVersion ?? "") + "|" + FingerprintDir(oldDir, oldVersion) + "|" +
                           (newVersion ?? "") + "|" + FingerprintDir(newDir, newVersion);
        return Sha256String(canonical).Substring(0, 16);
    }

    static string KeyWithFp(string oldVersion, string newVersion, string oldFp, string newFp, bool devMode)
    {
        string canonical = CacheSchema + "|" + EngineFingerprint() + "|" + PatchNotesCore.PolicyFingerprint(devMode) + "|" + (devMode ? "1" : "0") + "|" +
                           (oldVersion ?? "") + "|" + oldFp + "|" + (newVersion ?? "") + "|" + newFp;
        return Sha256String(canonical).Substring(0, 16);
    }

    static string FileForFp(string cacheDir, string oldVersion, string newVersion, string oldFp, string newFp, bool devMode)
    {
        string mode = devMode ? "dev" : "rel";
        string name = Safe(oldVersion) + "__" + Safe(newVersion) + "__" + mode + "__" + KeyWithFp(oldVersion, newVersion, oldFp, newFp, devMode) + ".json";
        return Path.Combine(cacheDir, name);
    }

    public static string FileFor(string cacheDir, string oldVersion, string newVersion, string oldDir, string newDir, bool devMode)
    {
        string mode = devMode ? "dev" : "rel";
        string name = Safe(oldVersion) + "__" + Safe(newVersion) + "__" + mode + "__" + Key(oldVersion, newVersion, oldDir, newDir, devMode) + ".json";
        return Path.Combine(cacheDir, name);
    }

    public static bool TryLoad(string cacheDir, string oldVersion, string newVersion, string oldDir, string newDir,
        bool devMode, out PatchNotesCore.NoteResult result, out string error)
    {
        result = null;
        error = null;
        LastError = null;
        PatchNotesCore.EnsureVisibilityPolicyReady(devMode);
        if (!Enabled) { error = "cache disabled"; return false; }
        string policyVersion = PatchNotesCore.PolicyContractVersion;
        string policyJson = PublicVisibilityPolicy.JsonSha256;
        string policyZh = PublicVisibilityPolicy.ZhSha256;
        string policyEn = PublicVisibilityPolicy.EnSha256;
        string path = null;
        try
        {
            if (string.IsNullOrEmpty(cacheDir)) { error = "缓存目录为空"; return false; }
            string ofp = FingerprintDir(oldDir, oldVersion);
            string nfp = FingerprintDir(newDir, newVersion);
            path = FileForFp(cacheDir, oldVersion, newVersion, ofp, nfp, devMode);
            using (var gate = CacheLock(path)) {
            try {
            if (!File.Exists(path)) { error = "cache miss"; return false; }
            string json = File.ReadAllText(path, Encoding.UTF8);
            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = 128 * 1024 * 1024;
            var envelope = ser.Deserialize<Envelope>(json);
            if (envelope == null || envelope.payload == null || HashString(envelope.payload) != envelope.checksum)
                throw new InvalidDataException("cache checksum mismatch");
            var fields = ser.DeserializeObject(envelope.payload) as Dictionary<string,object>;
            foreach (var field in typeof(CacheDoc).GetFields())
                if (fields == null || !fields.ContainsKey(field.Name) || fields[field.Name] == null)
                    throw new InvalidDataException("missing cache field " + field.Name);
            CacheDoc doc = ser.ConvertToType<CacheDoc>(fields);
            if (doc == null || doc.schema != CacheSchema || doc.devMode != devMode ||
                !string.Equals(doc.policyVersion, policyVersion, StringComparison.Ordinal) ||
                !string.Equals(doc.publicPolicyJsonSha256, policyJson, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(doc.publicPolicyZhSha256, policyZh, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(doc.publicPolicyEnSha256, policyEn, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(doc.oldVersion, oldVersion, StringComparison.Ordinal) ||
                !string.Equals(doc.newVersion, newVersion, StringComparison.Ordinal) ||
                !string.Equals(doc.engine, EngineFingerprint(), StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(doc.oldFingerprint, ofp, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(doc.newFingerprint, nfp, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(path); } catch { }
                error = "缓存指纹/版本不匹配，已丢弃";
                return false;
            }
            if (doc.statChanges < 0 || doc.statDivs < 0 || doc.divChanges == null || doc.divCostChanges == null || doc.divAdded == null || doc.divRemoved == null)
                throw new InvalidDataException("incomplete cache DTO");
            if (!devMode)
            {
                if (doc.hiddenDivs != null && doc.hiddenDivs.Count > 0) throw new InvalidDataException("hiddenDivs list not allowed in release cache");
                foreach (string d in doc.divChanges.Keys) if (!PatchNotesCore.IsReleasedDivision(d)) throw new InvalidDataException("non-whitelisted division in release cache: " + d);
                foreach (string d in doc.divCostChanges.Keys) if (!PatchNotesCore.IsReleasedDivision(d)) throw new InvalidDataException("non-whitelisted division cost in release cache: " + d);
                foreach (string d in doc.divAdded) if (!PatchNotesCore.IsReleasedDivision(d)) throw new InvalidDataException("non-whitelisted added division in release cache: " + d);
                foreach (string d in doc.divRemoved) if (!PatchNotesCore.IsReleasedDivision(d)) throw new InvalidDataException("non-whitelisted removed division in release cache: " + d);
                foreach (string d in doc.oldDivisions) if (!PatchNotesCore.IsReleasedDivision(d)) throw new InvalidDataException("non-whitelisted old division in release cache: " + d);
                foreach (string d in doc.newDivisions) if (!PatchNotesCore.IsReleasedDivision(d)) throw new InvalidDataException("non-whitelisted new division in release cache: " + d);
            }
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var unit in doc.unitChanges)
                if (unit == null || string.IsNullOrEmpty(unit.Id) || !ids.Add(unit.Id)) throw new InvalidDataException("invalid cached unit");
            result = ToResult(doc);
            if (result == null) { error = "缓存反序列化失败"; return false; }
            return true;
            } catch (Exception ex) {
                LastError = ex.Message; error = "Invalid cache: " + LastError;
                File.Delete(path); return false;
            } finally { gate.ReleaseMutex(); }
            }
        }
        catch (Exception ex)
        {
            LastError = ex.GetType().Name + ": " + ex.Message;
            error = "缓存损坏：" + LastError;

            return false;
        }
    }

    static System.Threading.Mutex CacheLock(string path) {
        var gate = new System.Threading.Mutex(false, "WARNerdCache_" + HashString(Path.GetFullPath(path).ToUpperInvariant()));
        try { gate.WaitOne(); } catch (System.Threading.AbandonedMutexException) { }
        return gate;
    }

    public static bool Save(string cacheDir, string oldVersion, string newVersion, string oldDir, string newDir,
        bool devMode, PatchNotesCore.NoteResult result, string expectedOld = null, string expectedNew = null)
    {
        LastError = null;
        PatchNotesCore.EnsureVisibilityPolicyReady(devMode);
        if (!Enabled) { LastError = "cache disabled"; return false; }
        if (result == null) { LastError = "结果为空"; return false; }
        try
        {
            Directory.CreateDirectory(cacheDir);
            string ofp = FingerprintDir(oldDir, oldVersion);
            string nfp = FingerprintDir(newDir, newVersion);
            if ((expectedOld != null && expectedOld != ofp) || (expectedNew != null && expectedNew != nfp)) { LastError = "sources changed"; return false; }
            string path = FileForFp(cacheDir, oldVersion, newVersion, ofp, nfp, devMode);
            CacheDoc doc = FromResult(result, devMode);
            doc.schema = CacheSchema;
            doc.engine = EngineFingerprint();
            doc.oldVersion = oldVersion ?? "";
            doc.newVersion = newVersion ?? "";
            doc.oldFingerprint = ofp;
            doc.newFingerprint = nfp;
            doc.devMode = devMode;
            doc.policyVersion = PatchNotesCore.PolicyContractVersion;
            doc.publicPolicyJsonSha256 = PublicVisibilityPolicy.JsonSha256;
            doc.publicPolicyZhSha256 = PublicVisibilityPolicy.ZhSha256;
            doc.publicPolicyEnSha256 = PublicVisibilityPolicy.EnSha256;
            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = 128 * 1024 * 1024;
            string payload = ser.Serialize(doc);
            string json = ser.Serialize(new Envelope { payload = payload, checksum = HashString(payload) });
            string tmp = path + ".tmp-" + Guid.NewGuid().ToString("N");
            try {
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                using (var gate = CacheLock(path)) {
                    try { if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path); }
                    finally { gate.ReleaseMutex(); }
                }
                return true;
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
        catch (Exception ex)
        {
            LastError = ex.GetType().Name + ": " + ex.Message;
            return false;
        }
    }

    static CacheDoc FromResult(PatchNotesCore.NoteResult r, bool devMode)
    {
        CacheDoc d = new CacheDoc();
        foreach (var kv in r.UnitChanges) d.unitChanges.Add(kv.Value);
        foreach (var kv in r.DivChanges) d.divChanges[kv.Key] = kv.Value;
        foreach (var kv in r.DivCostChanges) d.divCostChanges[kv.Key] = kv.Value;
        foreach (var kv in r.DivCostOld) d.divCostOld[kv.Key] = kv.Value;
        foreach (var kv in r.DivCostNew) d.divCostNew[kv.Key] = kv.Value;
        d.divAdded.AddRange(r.DivAdded);
        d.divRemoved.AddRange(r.DivRemoved);
        // 正式模式缓存只保存已过滤的公开结果，不落盘任何未发布师团 ID 清单
        if (devMode) d.hiddenDivs.AddRange(r.HiddenDivs);
        foreach (var k in r.DivEnMissing) if (devMode || PatchNotesCore.IsReleasedDivision(k)) d.divEnMissing.Add(k);
        foreach (var k in r.OldDivisions) if (devMode || PatchNotesCore.IsReleasedDivision(k)) d.oldDivisions.Add(k);
        foreach (var k in r.NewDivisions) if (devMode || PatchNotesCore.IsReleasedDivision(k)) d.newDivisions.Add(k);
        foreach (var kv in r.DivEn) if (devMode || PatchNotesCore.IsReleasedDivision(kv.Key)) d.divEn[kv.Key] = kv.Value;
        foreach (var kv in r.UnitDlc) d.unitDlc[kv.Key] = kv.Value;
        foreach (var kv in r.UnitDlcOld) d.unitDlcOld[kv.Key] = kv.Value;
        foreach (var kv in r.NewDivUnits) if (devMode || PatchNotesCore.IsReleasedDivision(kv.Key)) d.newDivUnits[kv.Key] = kv.Value;
        d.statDivs = r.StatDivs; d.statUnits = r.StatUnits; d.statChanges = r.StatChanges;
        return d;
    }

    static PatchNotesCore.NoteResult ToResult(CacheDoc d)
    {
        PatchNotesCore.NoteResult r = new PatchNotesCore.NoteResult();
        foreach (var u in d.unitChanges) if (u != null && u.Id != null) r.UnitChanges[u.Id] = u;
        if (d.divChanges != null) foreach (var kv in d.divChanges) r.DivChanges[kv.Key] = kv.Value ?? new List<PatchNotesCore.UnitChange>();
        if (d.divCostChanges != null) foreach (var kv in d.divCostChanges) r.DivCostChanges[kv.Key] = kv.Value;
        if (d.divCostOld != null) foreach (var kv in d.divCostOld) r.DivCostOld[kv.Key] = kv.Value;
        if (d.divCostNew != null) foreach (var kv in d.divCostNew) r.DivCostNew[kv.Key] = kv.Value;
        if (d.divAdded != null) foreach (var x in d.divAdded) r.DivAdded.Add(x);
        if (d.divRemoved != null) foreach (var x in d.divRemoved) r.DivRemoved.Add(x);
        if (d.hiddenDivs != null) foreach (var x in d.hiddenDivs) r.HiddenDivs.Add(x);
        if (d.divEnMissing != null) foreach (var x in d.divEnMissing) r.DivEnMissing.Add(x);
        if (d.oldDivisions != null) r.OldDivisions.AddRange(d.oldDivisions);
        if (d.newDivisions != null) r.NewDivisions.AddRange(d.newDivisions);
        if (d.divEn != null) foreach (var kv in d.divEn) r.DivEn[kv.Key] = kv.Value;
        if (d.unitDlc != null) foreach (var kv in d.unitDlc) r.UnitDlc[kv.Key] = kv.Value;
        if (d.unitDlcOld != null) foreach (var kv in d.unitDlcOld) r.UnitDlcOld[kv.Key] = kv.Value;
        if (d.newDivUnits != null) foreach (var kv in d.newDivUnits) r.NewDivUnits[kv.Key] = kv.Value;
        r.StatDivs = d.statDivs; r.StatUnits = d.statUnits; r.StatChanges = d.statChanges;
        return r;
    }



    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct BasicInfo { public long Created, Accessed, Written, Changed; public uint Attributes; }
    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError=true)]
    static extern bool GetFileInformationByHandleEx(Microsoft.Win32.SafeHandles.SafeFileHandle handle, int kind, out BasicInfo info, uint size);
    static readonly Dictionary<string, KeyValuePair<string,string>> hashes = new Dictionary<string, KeyValuePair<string,string>>(StringComparer.OrdinalIgnoreCase);
    public static string Sha256File(string path)
    {
        path = Path.GetFullPath(path);
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) {
            BasicInfo info;
            string stamp = null;
            if (GetFileInformationByHandleEx(fs.SafeFileHandle,0,out info,(uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(BasicInfo))) && info.Changed != 0)
                stamp = info.Created + "/" + info.Changed + "/" + info.Written + "/" + fs.Length;
            KeyValuePair<string,string> cached;
            lock (hashes) if (stamp != null && hashes.TryGetValue(path,out cached) && cached.Key == stamp) return cached.Value;
            using (var sha = SHA256.Create()) {
                string hash = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-","").ToLowerInvariant();
                if (stamp != null) lock(hashes) hashes[path] = new KeyValuePair<string,string>(stamp,hash);
                return hash;
            }
        }
    }

    static string HashString(string s)
    {
        using (SHA256 sha = SHA256.Create())
        {
            byte[] h = sha.ComputeHash(new UTF8Encoding(false).GetBytes(s ?? ""));
            StringBuilder sb = new StringBuilder(h.Length * 2);
            foreach (byte b in h) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }
    }

    static string Sha256String(string s) { return HashString(s); }

    static string Safe(string s)
    {
        string x = (s ?? "").Trim();
        if (x.Length == 0) x = "version";
        foreach (char c in Path.GetInvalidFileNameChars()) x = x.Replace(c, '_');
        return x.Replace(' ', '_');
    }
}
