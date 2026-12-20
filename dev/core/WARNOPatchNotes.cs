// WARNO 补丁说明核心（C# 移植自 patch-notes.js）
// 对比两个版本文件夹的单位/武器数据，生成双视角（师级/单项）HTML
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;                 // [UIB]
using System.IO;
using System.IO.Compression;       // [UIB] base.zip 数据源
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>Validated released-only visibility policy shared by the desktop EXE and public audit.</summary>
public static class PublicVisibilityPolicy
{
    public const string SchemaVersion = "public-visibility-policy-v1";
    const string JsonResource = "public.released.divisions.json";
    const string ZhResource = "public.division.names.csv";
    const string EnResource = "public.division.en.names.csv";
    const string JsonFile = "released-divisions.json";
    const string ZhFile = "division-names.csv";
    const string EnFile = "division-en-names.csv";
    static readonly object Gate = new object();
    static State _state;
    static string _lastError;
    sealed class State {
        public string Mode, JsonSha256, ZhSha256, EnSha256;
        public string[] DlcDefs;
        public Dictionary<string,string> DivDlc;
        public Dictionary<string,string> ZhNames, EnNames;
        public string Fingerprint {
            get { return SchemaVersion + "|json=" + JsonSha256 + "|zh=" + ZhSha256 + "|en=" + EnSha256; }
        }
    }
    public static string LastError { get { return _lastError; } }
    public static void ResetForTest() { lock (Gate) { _state = null; _lastError = null; } }
    static State GetState() {
        lock (Gate) {
            if (_state != null) return _state;
            _lastError = null;
            try { _state = Load(); return _state; }
            catch (Exception ex) { _lastError = ex.Message; throw new InvalidOperationException(_lastError, ex); }
        }
    }
    public static string ActiveMode { get { return GetState().Mode; } }
    public static string Fingerprint { get { return GetState().Fingerprint; } }
    public static string PolicyVersion { get { return SchemaVersion; } }
    public static string JsonSha256 { get { return GetState().JsonSha256; } }
    public static string ZhSha256 { get { return GetState().ZhSha256; } }
    public static string EnSha256 { get { return GetState().EnSha256; } }
    public static string[] DlcDefs() { return (string[])GetState().DlcDefs.Clone(); }
    public static Dictionary<string,string> DivDlc() { return new Dictionary<string,string>(GetState().DivDlc, StringComparer.Ordinal); }
    public static Dictionary<string,string> ZhNames() { return new Dictionary<string,string>(GetState().ZhNames, StringComparer.Ordinal); }
    public static Dictionary<string,string> EnNames() { return new Dictionary<string,string>(GetState().EnNames, StringComparer.Ordinal); }
    static Exception Fail(string message) { throw new InvalidOperationException("公开可见性策略校验失败：" + message); }
    static byte[] ReadBounded(Stream stream, int limit, string label) {
        if (stream == null) Fail("缺少 " + label);
        using (var ms = new MemoryStream()) {
            byte[] buf = new byte[8192]; int n;
            while ((n = stream.Read(buf, 0, buf.Length)) > 0) {
                if (ms.Length + n > limit) Fail("文件超限 " + label);
                ms.Write(buf, 0, n);
            }
            return ms.ToArray();
        }
    }
    static string Hex(byte[] bytes) {
        using (var sha = SHA256.Create()) {
            byte[] h = sha.ComputeHash(bytes);
            var sb = new StringBuilder(h.Length * 2);
            foreach (byte b in h) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }
    }
    static string StrictUtf8(byte[] bytes, string label) {
        if (bytes == null || bytes.Length == 0) Fail("空文件 " + label);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) Fail("禁止 BOM " + label);
        try { return new UTF8Encoding(false, true).GetString(bytes); }
        catch (Exception ex) { Fail("UTF-8 解码失败 " + label + ": " + ex.GetType().Name); return null; }
    }
    static string RequireString(Dictionary<string,object> d, string key, string context) {
        object v;
        if (d == null || !d.TryGetValue(key, out v) || !(v is string) || string.IsNullOrWhiteSpace((string)v)) throw Fail(context + " 缺有效字段 " + key);
        return ((string)v).Trim();
    }
    static int RequireCount(Dictionary<string,object> d, string key) {
        object v;
        if (d == null || !d.TryGetValue(key, out v) || v == null) throw Fail("缺计数字段 " + key);
        try { return Convert.ToInt32(v, CultureInfo.InvariantCulture); } catch { Fail("计数非整数 " + key); return 0; }
    }
    static object[] RequireArray(Dictionary<string,object> d, string key) {
        object v;
        if (d == null || !d.TryGetValue(key, out v)) throw Fail("缺数组字段 " + key);
        object[] arr = v as object[];
        if (arr == null) Fail("字段非数组 " + key);
        return arr;
    }
    static Dictionary<string,string> ParseNames(string text, HashSet<string> whitelist, bool requireAll, string label) {
        string[] lines = text.Split(new char[] { '\n' }, StringSplitOptions.None);
        int end = lines.Length; if (end > 0 && lines[end - 1].Length == 0) end--;
        string header = requireAll ? "internal,zh" : "internal,english";
        if (end < 1 || lines[0] != header) Fail(label + " 表头必须为 " + header);
        var map = new Dictionary<string,string>(StringComparer.Ordinal);
        for (int i = 1; i < end; i++) {
            string line = lines[i]; string[] p = line.Split(',');
            if (p.Length != 2 || p[0].Length == 0 || p[1].Length == 0) Fail(label + " 第 " + (i + 1) + " 行格式错误");
            string key = p[0], val = p[1];
            if (!Regex.IsMatch(key, "^[A-Za-z0-9_]+$")) Fail(label + " 第 " + (i + 1) + " 行 ID 非法");
            if (!whitelist.Contains(key)) Fail(label + " 第 " + (i + 1) + " 行键不在 79 已发布白名单");
            if (map.ContainsKey(key)) Fail(label + " 重复键");
            if (val.IndexOf('\r') >= 0 || val.IndexOf('\t') >= 0) Fail(label + " 名称含控制字符");
            map[key] = val;
        }
        if (requireAll && map.Count != whitelist.Count) Fail(label + " 必须完整覆盖 79 个已发布师团");
        return map;
    }
    static State Load() {
        Assembly asm = typeof(PublicVisibilityPolicy).Assembly;
        byte[] jb = ReadBounded(asm.GetManifestResourceStream(JsonResource), 16 * 1024 * 1024, JsonResource);
        byte[] zb = ReadBounded(asm.GetManifestResourceStream(ZhResource), 4 * 1024 * 1024, ZhResource);
        byte[] eb = ReadBounded(asm.GetManifestResourceStream(EnResource), 4 * 1024 * 1024, EnResource);
        string jt = StrictUtf8(jb, JsonFile), zt = StrictUtf8(zb, ZhFile), et = StrictUtf8(eb, EnFile);
        if (jt.IndexOf('\r') >= 0 || zt.IndexOf('\r') >= 0 || et.IndexOf('\r') >= 0) Fail("公开策略必须使用 LF 换行");
        Dictionary<string,object> root;
        try {
            var ser = new System.Web.Script.Serialization.JavaScriptSerializer(); ser.MaxJsonLength = 16 * 1024 * 1024;
            root = ser.DeserializeObject(jt) as Dictionary<string,object>;
        } catch (Exception ex) { Fail("JSON 解析失败 " + ex.GetType().Name); root = null; }
        if (root == null || root.Count != 6) Fail("JSON 顶层字段集必须恰为 6 项");
        foreach (string k in new string[] { "schemaVersion", "policyVersion", "releasedDlcCount", "releasedDivisionCount", "releasedDlcs", "releasedDivisions" }) { if (!root.ContainsKey(k)) Fail("JSON 缺字段 " + k); }
        if (RequireString(root, "schemaVersion", "JSON") != SchemaVersion || RequireString(root, "policyVersion", "JSON") != SchemaVersion) Fail("schemaVersion/policyVersion 不匹配");
        int dc = RequireCount(root, "releasedDlcCount"), vc = RequireCount(root, "releasedDivisionCount");
        if (dc != 16 || vc != 79) Fail("已发布 DLC/师团数量必须为 16/79");
        object[] dlcs = RequireArray(root, "releasedDlcs"), divs = RequireArray(root, "releasedDivisions");
        if (dlcs.Length != dc || divs.Length != vc) Fail("计数与数组长度不一致");
        var dlcIds = new HashSet<string>(StringComparer.Ordinal);
        var defs = new List<string>();
        foreach (object o in dlcs) {
            var d = o as Dictionary<string,object>; if (d == null || d.Count != 3) Fail("DLC 条目 schema 错误");
            string id = RequireString(d, "id", "DLC"), zh = RequireString(d, "zh", "DLC"), en = RequireString(d, "en", "DLC");
            if (!Regex.IsMatch(id, "^[a-z0-9][a-z0-9-]*$") || !dlcIds.Add(id)) Fail("DLC ID 重复或非法");
            defs.Add(id + "|" + zh + "|" + en + "|1");
        }
        var map = new Dictionary<string,string>(StringComparer.Ordinal);
        foreach (object o in divs) {
            var d = o as Dictionary<string,object>; if (d == null || d.Count != 2) Fail("师团条目 schema 错误");
            string id = RequireString(d, "id", "师团"), dlc = RequireString(d, "dlc", "师团");
            if (!Regex.IsMatch(id, "^[A-Za-z0-9_]+$") || map.ContainsKey(id) || !dlcIds.Contains(dlc)) Fail("师团 ID 重复/非法或引用未知 DLC");
            map[id] = dlc;
        }
        var whitelist = new HashSet<string>(map.Keys, StringComparer.Ordinal);
        var zhMap = ParseNames(zt, whitelist, true, ZhFile);
        var enMap = ParseNames(et, whitelist, false, EnFile);
        var st = new State { JsonSha256 = Hex(jb), ZhSha256 = Hex(zb), EnSha256 = Hex(eb), DlcDefs = defs.ToArray(), DivDlc = map, ZhNames = zhMap, EnNames = enMap };
        string exeDir = "";
        try { exeDir = Path.GetDirectoryName(asm.Location); } catch { }
        if (string.IsNullOrEmpty(exeDir)) exeDir = AppDomain.CurrentDomain.BaseDirectory;
        string extDir = Path.Combine(exeDir, "data", "public");
        bool strict = Environment.GetEnvironmentVariable("WARNERD_REQUIRE_EXTERNAL_PUBLIC_POLICY") == "1";
        if (strict || Directory.Exists(extDir)) {
            if (!Directory.Exists(extDir)) Fail("严格模式缺少外置目录 data/public");
            VerifyExternal(Path.Combine(extDir, JsonFile), st.JsonSha256, JsonFile);
            VerifyExternal(Path.Combine(extDir, ZhFile), st.ZhSha256, ZhFile);
            VerifyExternal(Path.Combine(extDir, EnFile), st.EnSha256, EnFile);
            st.Mode = strict ? "external-strict" : "external-colocated";
        } else st.Mode = "embedded-offline";
        return st;
    }
    static void VerifyExternal(string path, string expected, string label) {
        if (!File.Exists(path)) Fail("外置策略缺失 " + label);
        try {
            byte[] b;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) b = ReadBounded(fs, 16 * 1024 * 1024, label);
            if (!string.Equals(Hex(b), expected, StringComparison.OrdinalIgnoreCase)) Fail("外置策略 SHA-256 与嵌入资源不一致 " + label);
        } catch (InvalidOperationException) { throw; }
        catch (Exception ex) { Fail("外置策略读取失败 " + label + ": " + ex.GetType().Name); }
    }
}

public static partial class PatchNotesCore {

    public class UnitInfo {
        public string Id; public string NameToken; public string Coalition; public string Country;
        public string Price; public string Hp; public string Speed; public string Factory;
        public List<string> WeaponRefs = new List<string>();
        // 新增属性
        public string ArmorFront, ArmorSides, ArmorRear, ArmorTop, Era, Ecm, Dangerousness, AaRadar;
        public string FuelCapacity, FuelMoveDuration, Concealment, DeployTime, PackTime;
        public string VisionStandard, VisionLow, VisionHigh, OpticStandard, OpticLow, OpticHigh, OpticAntiRadar;
        public string AltGRU, PlaneSpeed, AgilityGRU, FlyAltGRU, NearGroundAltGRU;
        public string SupplyCapacity;
        public string RoadSpeed;                 // 公路速度
        public string BombMode;                  // 投弹方式：dive / level（仅飞机）
        public string BombDist, BombTime;        // [UIB] 平飞投弹距离/落弹时间
        public List<string> Specialties = new List<string>();   // 专长
        public string XpPack;                                   // 老练度包
        public List<string> SkillList = new List<string>();     // [UIB] DefaultSkillList
        // 显示名：本地化 token 命中则用译文；未命中回退单位 id（与 patch-notes.js 的 `tokens.get(token) || id` 一致）
        public string Display(Dictionary<string, string> tokens) {
            string v;
            return NameToken != null && tokens.TryGetValue(NameToken, out v) && !string.IsNullOrEmpty(v) ? v : Id;
        }
    }
    public class WeaponSig { public string Ammo; public double? Salvo; public Dictionary<string, double> Params = new Dictionary<string, double>(); public string Caliber; public string Type; public string Traits;
        public int Nb = 1;                     // 武器数量（NbWeapons）
        public double? Affichage;              // 单发弹药显示数
        public double? TotalAmmo;              // 总备弹 = Salves × Affichage
        public string ArmeFam; public int ArmeIndex; public string DecayRef; public double? Penetration;   // 伤害族 / 基础穿深 / 衰减表 / 穿深
        public double? SplashSupp;             // 压制伤害溅射（RadiusSplashSuppressDamagesGRU）
        public double? DispMax, DispMin;        // 最大/最小开火距离散布
    }
    public class DivRule { public int? MaxPack; public int? NumInPack; public double[] Xp = new double[0];
        public bool WithoutTransport;   // [UIB] P2 组卡用，不参与 HTML 对比
        // 运输载具清单（AvailableTransportList，只有 DivisionRules.ndf 里有）；报告原先不展示，
        // 导致"换运输车"类改动完全不可见，这里采集下来供 DiffDivRule 比对。
        public List<string> Transports = new List<string>(); }

    // ===== [UIB] 特性 / 老练度：效果修饰、能力、专长、XP 档位 =====
    public class FxMod {
        public string T; public string Op; public double? V;
        public string Dmg; public string Tag; public string Src; public string Trait; public string Lbl;
        public double? Range; public string Ot; public List<string> Cond = new List<string>();
    }
    public class CapInfo { public string Lbl; public string Trait; public string Pack; public bool Aura; public bool Enemy; public string RawPack; public double? Range; public List<string> Cond = new List<string>(); }
    public class TraitSpec { public string Cn; public string En; public string Tex; public bool Filt; }
    public class XpLevel { public double? Mult; public double? Add; public List<string> Packs = new List<string>(); }
    public class TraitTables {
        public Dictionary<string, TraitSpec> Spec = new Dictionary<string, TraitSpec>();
        public Dictionary<string, CapInfo> Caps = new Dictionary<string, CapInfo>();
        public Dictionary<string, List<FxMod>> Packs = new Dictionary<string, List<FxMod>>();
        public Dictionary<string, List<XpLevel>> Xp = new Dictionary<string, List<XpLevel>>();
    }
    public class FxField { public string F; public string Label; public string Unit; public string Scope; }
    public class Chg { public string Zh; public string En; public string Cls; }
    public class UnitChange {
        public string Id; public string Display; public string Country; public string Coalition;
        public bool Added, Removed, AddedToDiv, RemovedFromDiv;
        // 该单位是以「运输载具」身份列入某师的（本师编制单位可搭载它），非本师编制单位
        public bool IsTransport;
        public string Factory;
        public List<Chg> Changes = new List<Chg>();
        public List<Chg> RuleChanges = new List<Chg>();
        public List<Chg> Summary = new List<Chg>();
    }

    // 数量曲线：基础数量 × 各经验乘数，四舍五入
    static string PackCurve(DivRule r) {
        if (r == null || r.NumInPack == null || r.Xp.Length == 0) return null;
        var sb = new StringBuilder();
        for (int i = 0; i < r.Xp.Length; i++) {
            if (i > 0) sb.Append('/');
            sb.Append(Math.Round(r.NumInPack.Value * r.Xp[i]));
        }
        return sb.ToString();
    }
    static List<Chg> DiffDivRule(DivRule od, DivRule nd, Func<string, string> nameOf = null) {
        var ch = new List<Chg>();
        if (od == null || nd == null) return ch;
        if (od.MaxPack != nd.MaxPack) ch.Add(new Chg { Zh = "卡数（MaxPackNumber）：" + (od.MaxPack == null ? "—" : od.MaxPack.ToString()) + " → " + (nd.MaxPack == null ? "—" : nd.MaxPack.ToString()), En = "Cards (MaxPackNumber): " + (od.MaxPack == null ? "—" : od.MaxPack.ToString()) + " → " + (nd.MaxPack == null ? "—" : nd.MaxPack.ToString()), Cls = (nd.MaxPack != null && od.MaxPack != null && nd.MaxPack > od.MaxPack) ? "good" : ((nd.MaxPack != null && od.MaxPack != null && nd.MaxPack < od.MaxPack) ? "bad" : "") });
        if (od.NumInPack != nd.NumInPack) ch.Add(new Chg { Zh = "基础数量：" + (od.NumInPack == null ? "—" : od.NumInPack.ToString()) + " → " + (nd.NumInPack == null ? "—" : nd.NumInPack.ToString()), En = "Base availability: " + (od.NumInPack == null ? "—" : od.NumInPack.ToString()) + " → " + (nd.NumInPack == null ? "—" : nd.NumInPack.ToString()), Cls = (nd.NumInPack != null && od.NumInPack != null && nd.NumInPack > od.NumInPack) ? "good" : ((nd.NumInPack != null && od.NumInPack != null && nd.NumInPack < od.NumInPack) ? "bad" : "") });
        var oc = PackCurve(od); var nc = PackCurve(nd);
        if (oc != nc) ch.Add(new Chg { Zh = "数量曲线：" + (oc ?? "—") + " → " + (nc ?? "—"), En = "Vet curve: " + (oc ?? "—") + " → " + (nc ?? "—"), Cls = CurveCls(oc, nc) });
        // 运输载具（AvailableTransportList）：按"新增/移除"列出差异（列表可长可短，用箭头不好读）
        var ot = od.Transports ?? new List<string>();
        var nt = nd.Transports ?? new List<string>();
        var tAdd = new List<string>(); var tDel = new List<string>();
        foreach (var t in nt) if (!ot.Contains(t)) tAdd.Add(t);
        foreach (var t in ot) if (!nt.Contains(t)) tDel.Add(t);
        if (tAdd.Count > 0 || tDel.Count > 0) {
            Func<string, string> nm = nameOf ?? (t => t);
            var zParts = new List<string>(); var eParts = new List<string>();
            if (tAdd.Count > 0) { zParts.Add("新增 " + string.Join("、", tAdd.ConvertAll(t => nm(t)).ToArray())); eParts.Add("added " + string.Join(", ", tAdd.ConvertAll(t => nm(t)).ToArray())); }
            if (tDel.Count > 0) { zParts.Add("移除 " + string.Join("、", tDel.ConvertAll(t => nm(t)).ToArray())); eParts.Add("removed " + string.Join(", ", tDel.ConvertAll(t => nm(t)).ToArray())); }
            ch.Add(new Chg { Zh = "运输载具：" + string.Join("；", zParts.ToArray()), En = "Transports: " + string.Join("; ", eParts.ToArray()),
                Cls = (tAdd.Count > 0 && tDel.Count == 0) ? "good" : ((tAdd.Count == 0 && tDel.Count > 0) ? "bad" : "") });
        }
        return ch;
    }
    // 数量曲线：按经验档位加权求和（高经验权重大），新加权 > 旧 → 加强
    static double CurveWeight(string s) {
        double sum = 0;
        if (s != null) {
            var ps = s.Split('/');
            for (int i = 0; i < ps.Length; i++) { double v; if (double.TryParse(ps[i], out v)) sum += v * (i + 1); }
        }
        return sum;
    }
    static string CurveCls(string oc, string nc) {
        double a = CurveWeight(oc), b = CurveWeight(nc);
        return b > a ? "good" : (b < a ? "bad" : "");
    }

    public static readonly string[] PLABEL = { "PhysicalDamages", "SuppressDamages", "Idling", "Moving", "MinimumRangeGRU", "MaximumRangeGRU", "MinimumRangeHelicopterGRU", "MaximumRangeHelicopterGRU", "MinimumRangeAirplaneGRU", "MaximumRangeAirplaneGRU", "MinimumRangeProjectileGRU", "MaximumRangeProjectileGRU", "TimeBetweenTwoShots", "TimeBetweenTwoSalvos", "AimingTime", "MaxSuccessiveHitCount", "ShotsCountPerSalvo", "RadiusSplashPhysicalDamagesGRU", "ProjectileSpeedGRU", "SupplyCost",
        "msdDefSpeed", "msdDefAccel", "msdAscSpeed", "msdAscAccel", "msdTermSpeed", "msdTermAccel", "msdCruiseAlt", "msdTermDist", "msdStress" };
    static readonly string[] PLABEL_CN = { "物理伤害", "压制伤害", "静止精度", "移动精度", "最小对地射程 米", "最大对地射程 米", "最小对直升机射程 米", "最大对直升机射程 米", "最小对固定翼射程 米", "最大对固定翼射程 米", "最小对弹药拦截射程 米", "最大对弹药拦截射程 米", "射击间隔 秒", "齐射间隔 秒", "瞄准时间 秒", "连发上限", "单次齐射发数", "溅射半径 米", "弹速", "补给消耗",
        "默认段最大速度", "默认段最大加速度", "爬升段最大速度", "爬升段最大加速度", "末段最大速度", "末段最大加速度", "巡航高度", "转入末段距离", "抗过载能力(StressOnMiss)" };
    static readonly string[] PLABEL_EN = { "Physical dmg", "Suppression dmg", "Standing accuracy", "Moving accuracy", "Min range (ground) m", "Max range (ground) m", "Min range (heli) m", "Max range (heli) m", "Min range (plane) m", "Max range (plane) m", "Min range (proj) m", "Max range (proj) m", "Fire interval s", "Salvo interval s", "Aim time s", "Max burst", "Shots/salvo", "Splash radius m", "Projectile speed", "Supply cost",
        "Max speed (default phase)", "Max accel (default phase)", "Max speed (ascent phase)", "Max accel (ascent phase)", "Max speed (terminal phase)", "Max accel (terminal phase)", "Cruise altitude", "Terminal phase start distance", "Stress capacity (StressOnMiss)" };
    static readonly string[] PARAM_GOOD_UP = { "PhysicalDamages", "SuppressDamages", "Idling", "Moving", "MaximumRangeGRU", "MaximumRangeHelicopterGRU", "MaximumRangeAirplaneGRU", "MaximumRangeProjectileGRU", "MaxSuccessiveHitCount", "ShotsCountPerSalvo", "ProjectileSpeedGRU", "RadiusSplashPhysicalDamagesGRU" };
    static readonly string[] PARAM_GOOD_DOWN = { "MinimumRangeGRU", "MinimumRangeHelicopterGRU", "MinimumRangeAirplaneGRU", "MinimumRangeProjectileGRU", "SupplyCost", "TimeBetweenTwoShots", "TimeBetweenTwoSalvos", "AimingTime" };
    static string ParamCls(string k, double ov, double nv) {
        if (Array.IndexOf(PARAM_GOOD_UP, k) >= 0) return nv > ov ? "good" : "bad";
        if (Array.IndexOf(PARAM_GOOD_DOWN, k) >= 0) return nv < ov ? "good" : "bad";
        return "";
    }

    // ---------- 正则缓存（性能关键，勿删）----------
    // .NET 的静态 Regex.Match / Matches / IsMatch 走全局缓存，默认容量只有 15 条。
    // 本文件热循环里的 distinct 模式远超此数：仅 ParseUnits 就有 36 条；ParseAmmo 还会为
    // PLABEL 的 29 个键逐个拼接 "<key>\s*=\s*([\d.]+)"，MapVal / ArmorVal / cfg 同样按参数拼模式。
    // 这些拼接结果是**有限集合**（29 / 7 / 4 / 3 条），但默认缓存装不下，于是几乎每次调用
    // 都要重新解析正则 —— 单次对比约 15 万次重复解析，实测把 EXE 拖到 4 分钟量级。
    // 这里两层修复，均不改变任何匹配语义，只消除重复编译：
    //   1) 全局缓存放大到 1024，覆盖所有仍用静态 Regex.* 的调用点；
    //   2) 热路径改用自己的 Re() 记忆化表，无 LRU 淘汰；并发读取/写入加锁。
    static PatchNotesCore() { Regex.CacheSize = 1024; }

    static readonly Dictionary<string, Regex> ReCache = new Dictionary<string, Regex>(StringComparer.Ordinal);
    static Regex Re(string pattern) { return Re(pattern, RegexOptions.None); }
    static Regex Re(string pattern, RegexOptions ro) {
        // 键里带上 options，避免同一模式串在不同选项（Multiline / Singleline）下互相污染
        var key = ro == RegexOptions.None ? pattern : pattern + "\0" + (int)ro;
        lock (ReCache) {
            Regex r;
            if (!ReCache.TryGetValue(key, out r)) { r = new Regex(pattern, ro); ReCache[key] = r; }
            return r;
        }
    }

    // ---------- 基础解析 ----------
    static List<KeyValuePair<string, string>> Blocks(string text, string pattern) { return Blocks(text, pattern, RegexOptions.None); }
    static List<KeyValuePair<string, string>> Blocks(string text, string pattern, RegexOptions ro) {
        var list = new List<KeyValuePair<string, string>>();
        var re = Re(pattern, ro | RegexOptions.Compiled);
        Match m = re.Match(text);
        int guard = 0;
        while (m.Success && guard++ < 200000) {
            int start = m.Index + m.Length;
            Match n = re.Match(text, start);
            int end = n.Success ? n.Index : text.Length;
            list.Add(new KeyValuePair<string, string>(m.Groups[1].Value, text.Substring(start, end - start)));
            m = n;
        }
        return list;
    }
    static string Grab(string s, string pattern) { var m = Re(pattern).Match(s); return m.Success ? m.Groups[1].Value : null; }
    static double? Num(string s) { double d; return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? (double?)d : null; }

    // ---------- 版本数据 ----------
    // ================= [UIB] 数据源抽象：版本目录 / ModData\base.zip =================
    public interface IDataSrc {
        string DisplayName { get; }
        string CacheName { get; }
        bool Exists(string rel);
        string ReadText(string rel);
        bool ExistsShared(string rel);
        string ReadTextShared(string rel);
    }
    public class DirSrc : IDataSrc {
        public readonly string Root;
        readonly string sharedRoot;
        public DirSrc(string root, string sharedRoot = null) {
            Root = root;
            this.sharedRoot = sharedRoot != null ? sharedRoot : Path.GetFullPath(Path.Combine(root, ".."));
        }
        static string P(string root, string rel) { return Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)); }
        public string DisplayName { get { return Path.GetFileName(Root.TrimEnd('/', '\\')); } }
        public string CacheName { get { return DisplayName; } }
        public bool Exists(string rel) { try { return File.Exists(P(Root, rel)); } catch { return false; } }
        public string ReadText(string rel) { return File.ReadAllText(P(Root, rel), Encoding.UTF8); }
        public bool ExistsShared(string rel) { try { return File.Exists(P(sharedRoot, rel)); } catch { return false; } }
        public string ReadTextShared(string rel) { return File.ReadAllText(P(sharedRoot, rel), Encoding.UTF8); }
    }
    public class ZipSrc : IDataSrc {
        public readonly string ZipPath;
        readonly string sharedRoot;
        readonly Dictionary<string, ZipArchiveEntry> map = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        readonly string display, cache;
        static string Norm(string s) { return (s ?? "").Replace('\\', '/').TrimStart('/'); }
        public ZipSrc(string zipPath, string sharedRoot, string displayName, string cacheName) {
            ZipPath = zipPath; this.sharedRoot = sharedRoot; display = displayName; cache = cacheName;
            var zip = ZipFile.OpenRead(zipPath);
            foreach (var e in zip.Entries) map[Norm(e.FullName)] = e;
        }
        public string DisplayName { get { return display; } }
        public string CacheName { get { return cache; } }
        public bool Exists(string rel) { return map.ContainsKey(Norm(rel)); }
        public string ReadText(string rel) {
            ZipArchiveEntry e;
            if (!map.TryGetValue(Norm(rel), out e)) throw new FileNotFoundException("zip 内未找到条目：" + rel + "（" + ZipPath + "）");
            using (var s = e.Open()) using (var r = new StreamReader(s, new UTF8Encoding(false))) return r.ReadToEnd();
        }
        public bool ExistsShared(string rel) {
            try { return sharedRoot != null && File.Exists(Path.Combine(sharedRoot, rel.Replace('/', Path.DirectorySeparatorChar))); } catch { return false; }
        }
        public string ReadTextShared(string rel) { return File.ReadAllText(Path.Combine(sharedRoot, rel.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8); }
    }
    static string[] SplitLines(string t) { return (t ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'); }

    public static string FindUnitFile(IDataSrc src) {
        foreach (var c in new[] { "GameData/Generated/Gameplay/TacticalUnits.ndf", "GameData/Generated/Gameplay/Gfx/UniteDescriptor.ndf" })
            if (src.Exists(c)) return c;
        return null;
    }
    public static string FindUnitFile(string root) { return FindUnitFile(new DirSrc(root)); }
    static string GFX(string rel) { return "GameData/Generated/Gameplay/" + rel; }

    public class VersionData {
        public Dictionary<string, UnitInfo> Units = new Dictionary<string, UnitInfo>();
        public Dictionary<string, List<WeaponSig>> Weapons = new Dictionary<string, List<WeaponSig>>();
        public List<string> Divisions = new List<string>();
        public Dictionary<string, List<string>> DivUnits = new Dictionary<string, List<string>>();
        public Dictionary<string, Dictionary<string, DivRule>> DivRules = new Dictionary<string, Dictionary<string, DivRule>>();
        public Dictionary<string, string> DivEn = new Dictionary<string, string>();
        public Dictionary<string, Dictionary<string, int[]>> DivCosts = new Dictionary<string, Dictionary<string, int[]>>();
        public HashSet<string> DivEnMissing = new HashSet<string>();
        // [UIB] UI 扩展
        public List<string> AvailableCountries = new List<string>();
        public List<double> TierOpticsV = new List<double>();     public List<string> TierOpticsL = new List<string>();
        public List<double> TierOpticsAirV = new List<double>();  public List<string> TierOpticsAirL = new List<string>();
        public List<double> TierStealthV = new List<double>();    public List<string> TierStealthL = new List<string>();
        public List<double> TierAgilityV = new List<double>();    public List<string> TierAgilityL = new List<string>();
        public TraitTables Traits = new TraitTables();
    }

    static Dictionary<string, string> ParseUnits(string text, Dictionary<string, UnitInfo> units) {
        var nameTokens = new Dictionary<string, string>();
        foreach (var kv in Blocks(text, @"export (Descriptor_Unit_\w+) is TEntityDescriptor\s*\(")) {
            var id = kv.Key.Substring("Descriptor_".Length);
            var block = kv.Value;
            var armorBlock = SubBlock(block, @"BlindageProperties\s*=\s*TBlindageProperties\s*\(", @"KillWhenDamagesReachMax");
            var planeBlock = SubBlock(block, @"AirplaneMovementDescriptor\s*\(", @"\)\s*,");
            var heliBlock = SubBlock(block, @"THelicopterMovementModuleDescriptor\s*\(", @"\)\s*,");
            var deployBlock = SubBlock(block, @"TWeaponDeploymentModuleDescriptor\s*\(", @"\)");
            var u = new UnitInfo {
                Id = id,
                NameToken = Grab(kv.Value, @"NameToken\s*=\s*'([^']+)'"),
                Coalition = Grab(kv.Value, @"Coalition\s*=\s*TWargameCoalition/(\w+)"),
                Country = Grab(kv.Value, @"MotherCountry\s*=\s*'([^']+)'"),
                Price = Grab(kv.Value, @"Resource_CommandPoints,\s*(\d+)"),
                Hp = Grab(kv.Value, @"MaxPhysicalDamages\s*=\s*([\d.]+)"),
                Speed = Grab(kv.Value, @"MaxSpeedInKmph\s*=\s*([\d.]+)"),
                Factory = Grab(kv.Value, @"FactoryType\s*=\s*Factory/(\w+)"),
                // ===== 新增属性 =====
                ArmorFront = ArmorVal(armorBlock, "ResistanceFront"),
                ArmorSides = ArmorVal(armorBlock, "ResistanceSides"),
                ArmorRear = ArmorVal(armorBlock, "ResistanceRear"),
                ArmorTop = ArmorVal(armorBlock, "ResistanceTop"),
                Era = Grab(armorBlock, @"ExplosiveReactiveArmor\s*=\s*(\w+)"),
                Ecm = Grab(kv.Value, @"HitRollECM\s*=\s*(-?[\d.]+)"),
                Dangerousness = Grab(kv.Value, @"TDangerousnessModuleDescriptor\(Dangerousness\s*=\s*([\d.]+)"),
                AaRadar = (Re(@"TagSet\s*=\s*\[[^\]]*""AA_radar""").IsMatch(kv.Value) || Re(@"^\s*""AA_radar"",\s*$", RegexOptions.Multiline).IsMatch(kv.Value)) ? "1" : null,
                FuelCapacity = Grab(kv.Value, @"FuelCapacity\s*=\s*([\d.]+)"),
                FuelMoveDuration = Grab(kv.Value, @"FuelMoveDuration\s*=\s*([\d.]+)"),
                Concealment = Grab(kv.Value, @"UnitConcealmentBonus\s*=\s*([\d.]+)"),
                DeployTime = Grab(deployBlock, @"TimeForWeaponDeployment\s*=\s*([\d.]+)"),
                PackTime = Grab(deployBlock, @"TimeForWeaponPacking\s*=\s*([\d.]+)"),
                VisionStandard = MapVal(block, "EVisionRange/Standard"),
                VisionLow = MapVal(block, "EVisionRange/LowAltitude"),
                VisionHigh = MapVal(block, "EVisionRange/HighAltitude"),
                OpticStandard = MapVal(block, "EOpticalStrength/Standard"),
                OpticLow = MapVal(block, "EOpticalStrength/LowAltitude"),
                OpticHigh = MapVal(block, "EOpticalStrength/HighAltitude"),
                OpticAntiRadar = MapVal(block, "EOpticalStrength/AntiRadar"),
                AltGRU = Grab(planeBlock, @"AltitudeGRU\s*=\s*([\d.]+)"),
                PlaneSpeed = Grab(planeBlock, @"SpeedInKmph\s*=\s*([\d.]+)"),
                AgilityGRU = Grab(planeBlock, @"AgilityRadiusGRU\s*=\s*([\d.]+)"),
                FlyAltGRU = Grab(heliBlock, @"FlyingAltitudeGRU\s*=\s*([\d.]+)"),
                NearGroundAltGRU = Grab(heliBlock, @"NearGroundFlyingAltitudeGRU\s*=\s*([\d.]+)"),
                SupplyCapacity = Grab(SubBlock(kv.Value, @"TSupplyModuleDescriptor\s*\(", @"\)"), @"SupplyCapacity\s*=\s*([\d.]+)"),
                RoadSpeed = Grab(kv.Value, @"DisplayRoadSpeedInKmph\s*=\s*([\d.]+)"),          // 公路速度
                BombMode = BombModeOf(kv.Value),                                              // 投弹方式（dive / level）
            };
            // 专长 / 老练度包（Cap 能力不参与对比：特性 token 已足够表达单位特质）
            var spM = Regex.Match(kv.Value, @"SpecialtiesList\s*=\s*\[([\s\S]*?)\]");
            if (spM.Success) foreach (Match sm in Regex.Matches(spM.Groups[1].Value, "'([^']+)'")) u.Specialties.Add(sm.Groups[1].Value);
            u.XpPack = Grab(kv.Value, @"ExperienceLevelsPackDescriptor\s*=\s*~\/(\w+)");
            var skM = Regex.Match(kv.Value, @"DefaultSkillList\s*=\s*\[([\s\S]*?)\]");
            if (skM.Success) foreach (Match sm in Regex.Matches(skM.Groups[1].Value, @"\/(\w+),")) u.SkillList.Add(sm.Groups[1].Value);
            foreach (Match wm in Regex.Matches(kv.Value, @"\$\/GFX\/Weapon\/WeaponDescriptor_(\w+)")) {
                if (!u.WeaponRefs.Contains(wm.Groups[1].Value)) u.WeaponRefs.Add(wm.Groups[1].Value);
            }
            units[id] = u;
            if (u.NameToken != null) nameTokens[id] = u.NameToken;
        }
        return nameTokens;
    }

    // 截取某模块块内容：从 startRe 匹配处到 endRe 首次出现
    static string SubBlock(string s, string startRe, string endRe) {
        var m = Re(startRe).Match(s);
        if (!m.Success) return "";
        int start = m.Index + m.Length;
        // 原实现用 s.Substring(start) 再匹配：对 36 MB 的单位文件，每个单位块都要多切一次大字符串。
        // 改为直接在原串上从 start 处匹配，结果等价（endRe 均为锚定到块尾的短模式），省掉整段拷贝。
        var e = Re(endRe).Match(s, start);
        if (!e.Success) return "";
        return s.Substring(start, e.Index - start);
    }
    // 装甲值：Family:Index
    static string ArmorVal(string s, string side) {
        var m = Re(side + @"\s*=\s*TResistanceTypeRTTI\(Family=(\w+)\s*Index=(\d+)").Match(s);
        return m.Success ? m.Groups[1].Value + ":" + m.Groups[2].Value : null;
    }
    // MAP 中取指定 key 的值
    static string MapVal(string s, string key) {
        var m = Re(@"\(\s*" + Regex.Escape(key) + @"\s*,\s*([\d.]+)").Match(s);
        return m.Success ? m.Groups[1].Value : null;
    }
    // 投弹方式：AttackStrategiesDescriptorsSortedByPriority 列表里查策略名
    // 注意 DiveBombAttackStrategyDescriptor 自身包含 "BombAttackStrategyDescriptor" 子串，必须先判 DiveBomb
    static string BombModeOf(string block) {
        var m = Re(@"AttackStrategiesDescriptorsSortedByPriority\s*=\s*\[([\s\S]*?)\]").Match(block);
        if (!m.Success) return null;
        var lst = m.Groups[1].Value;
        if (Re(@"\bDiveBombAttackStrategyDescriptor\b").IsMatch(lst)) return "dive";
        if (Re(@"\bBombAttackStrategyDescriptor\b").IsMatch(lst)) return "level";
        return null;
    }

    // [UIB] 炸弹弹道配置（TRTTIBombTrajectoryConfig）
    public class BombTraj { public double AltRef, SpdRef, DistRef, TimeRef; }
    static BombTraj ParseTrajBlock(string body) {
        var t = new BombTraj {
            AltRef = Num(Grab(body, @"ReferenceAltitudeGRU\s*=\s*([\d.]+)")) ?? 0,
            SpdRef = Num(Grab(body, @"ReferenceSpeedKmph\s*=\s*([\d.]+)")) ?? 0,
            DistRef = Num(Grab(body, @"ShootingDistanceGRUFromReferenceAltitudeAndSpeed\s*=\s*([\d.]+)")) ?? 0,
            TimeRef = Num(Grab(body, @"FlyingTimeFromReferenceAltitudeAndSpeed\s*=\s*([\d.]+)")) ?? 0,
        };
        return (t.AltRef > 0 && t.SpdRef > 0 && t.DistRef > 0 && t.TimeRef > 0) ? t : null;
    }
    static BombTraj ParseDefaultBombTraj(IDataSrc src) {
        const string rel = "GameData/Gameplay/Constantes/BombTrajectoryConfigs.ndf";
        try { if (!src.Exists(rel)) return null; return ParseTrajBlock(src.ReadText(rel)); } catch { return null; }
    }
    static void AttachBombBallistics(VersionData vd, IDataSrc src, Dictionary<string, Wd> wd) {
        var def = ParseDefaultBombTraj(src);
        if (def == null) return;
        foreach (var u in vd.Units.Values) {
            if (u.BombMode != "level") continue;
            var alt = Num(u.AltGRU); var spd = Num(u.PlaneSpeed);
            if (alt == null || spd == null) continue;
            var t = def;
            if (u.WeaponRefs != null) foreach (var r in u.WeaponRefs) {
                Wd d; if (wd.TryGetValue("WeaponDescriptor_" + r, out d) && d != null && d.Traj != null) { t = d.Traj; break; }
            }
            double k = Math.Sqrt(alt.Value / t.AltRef);
            u.BombTime = (t.TimeRef * k).ToString("0.###", CultureInfo.InvariantCulture);
            u.BombDist = (t.DistRef * (spd.Value / t.SpdRef) * k).ToString("0.###", CultureInfo.InvariantCulture);
        }
    }

    class Wd { public List<double> Salves = new List<double>(); public List<int[]> Mounts = new List<int[]>(); public List<string> MountAmmo = new List<string>(); public List<int> NbWeapons = new List<int>(); public BombTraj Traj;
        // 20261003 起，弹药块里的 TypeCategoryName / Caliber / TraitsToken（以及工具未使用的
        // Name / WeaponDescriptionToken / InterfaceWeaponTexture）搬到了每个 TMountedWeaponDescriptor 上，
        // 取值由单引号改双引号（token 值本身不变）。这里按挂架顺序存下来供武器签名优先取用，
        // ≤20260925 的版本取不到 → 上层回退到弹药块。
        public List<string> MCal = new List<string>(), MTyp = new List<string>(), MTr = new List<string>(); }

    /// <summary>[UIB] 弹药显示串：**自建**，由弹药定义名去掉 "Ammo_" 前缀
    /// （Ammo_Howz_Canon_2A18_Howitzer_122mm → Howz_Canon_2A18_Howitzer_122mm）。
    /// 特意不用游戏里的 Name 字段：那是火炮/系统名（2A31、2A18、M61A1 Vulcan…），同一门炮的
    /// HE / HEAT / SMOKE 弹会撞成同一个名字、无法区分（实测 3344 个单位里有 779 个撞名）。
    /// 该串同时用作武器行的匹配键与显示名。</summary>
    static string AmmoLabel(string ammoId) {
        if (ammoId == null) return "";
        return ammoId.StartsWith("Ammo_", StringComparison.Ordinal) ? ammoId.Substring(5) : ammoId;
    }

    static Dictionary<string, Wd> ParseWeaponDescriptors(string text) {
        var map = new Dictionary<string, Wd>();
        foreach (var kv in Blocks(text, @"export (WeaponDescriptor_\w+) is TWeaponManagerModuleDescriptor\s*\(")) {
            var w = new Wd();
            var sm = Regex.Match(kv.Value, @"Salves\s*=\s*\[([^\]]*)\]");
            if (sm.Success) foreach (Match x in Regex.Matches(sm.Groups[1].Value, @"([\d.]+)")) w.Salves.Add(double.Parse(x.Groups[1].Value, CultureInfo.InvariantCulture));
            var tm = Regex.Match(kv.Value, @"BombTrajectoryConfig\s*=\s*TRTTIBombTrajectoryConfig\s*\(([\s\S]*?)\)");
            if (tm.Success) w.Traj = ParseTrajBlock(tm.Groups[1].Value);
            foreach (Match mw in Regex.Matches(kv.Value, @"TMountedWeaponDescriptor\s*\(([\s\S]*?)\)\s*,")) {
                var inner = mw.Groups[1].Value;
                var box = Grab(inner, @"AmmoBoxIndex\s*=\s*(\d+)");
                var ammo = Grab(inner, @"Ammunition\s*=\s*\$\/GFX\/Weapon\/(Ammo_\w+)");
                if (ammo != null) {
                    w.Mounts.Add(new[] { box == null ? 0 : int.Parse(box) });
                    w.MountAmmo.Add(ammo);
                    // 武器数量（NbWeapons）与 MountAmmo 一一对应
                    var nbw = Grab(inner, @"NbWeapons\s*=\s*(\d+)");
                    w.NbWeapons.Add(nbw == null ? 1 : int.Parse(nbw));
                    // 20261003 起这三个字段在挂架上（兼容单/双引号写法；旧版本这里取不到 → 上层回退到弹药块）
                    // 注：挂架上的 Name（火炮/系统名）不取——同门炮的不同弹会撞名，显示名一律用 AmmoLabel()
                    w.MCal.Add(Grab(inner, @"(?:^|\n)[ \t]*Caliber\s*=\s*[""']([^""']+)[""']"));
                    w.MTyp.Add(Grab(inner, @"(?:^|\n)[ \t]*TypeCategoryName\s*=\s*[""']([^""']+)[""']"));
                    var ttm = Regex.Match(inner, @"(?:^|\n)[ \t]*TraitsToken\s*=\s*\[([\s\S]*?)\]");
                    if (ttm.Success) {
                        var tl = new List<string>();
                        foreach (Match x in Regex.Matches(ttm.Groups[1].Value, @"[""']([^""']+)[""']")) if (!tl.Contains(x.Groups[1].Value)) tl.Add(x.Groups[1].Value);
                        tl.Sort();   // Inspector 语义：区域感知排序（缓存逐字节对齐）
                                                           // 大小写混排时结果随系统区域变化（且与 Node 侧 sort() 不一致）
                        w.MTr.Add(string.Join(" / ", tl.ToArray()));
                    } else w.MTr.Add(null);
                }
            }
            map[kv.Key] = w;
        }
        return map;
    }

    static Dictionary<string, Dictionary<string, double?>> ParseAmmo(string text, out Dictionary<string, string> cal, out Dictionary<string, string> typ, out Dictionary<string, string> traits, Dictionary<string, string> missileRefs = null,
        Dictionary<string, string> armeFam = null, Dictionary<string, int> armeIdx = null, Dictionary<string, string> decayRef = null) {
        var map = new Dictionary<string, Dictionary<string, double?>>();
        cal = new Dictionary<string, string>(); typ = new Dictionary<string, string>(); traits = new Dictionary<string, string>();
        foreach (var kv in Blocks(text, @"^\s*([A-Za-z_]\w*) is TAmmunitionDescriptor\s*\(", RegexOptions.Multiline)) {            var p = new Dictionary<string, double?>();
            foreach (var k in PLABEL) {
                var v = Grab(kv.Value, k + @"\s*=\s*([\d.]+)");
                p[k] = Num(v);
            }
            if (missileRefs != null) {
                var rm = Regex.Match(kv.Value, @"MissileDescriptor\s*=\s*~\/(Descriptor_Missile_\w+)");
                if (rm.Success) missileRefs[kv.Key] = rm.Groups[1].Value;
            }
            if (armeFam != null) {
                var am = Regex.Match(kv.Value, @"Arme\s*=\s*TDamageTypeRTTI\(Family=(\w+)\s+Index=(\d+)\)");
                if (am.Success) { armeFam[kv.Key] = am.Groups[1].Value; if (armeIdx != null) armeIdx[kv.Key] = int.Parse(am.Groups[2].Value, CultureInfo.InvariantCulture); }
                var dref = Grab(kv.Value, @"DamageTypeEvolutionOverRangeDescriptor\s*=\s*~\/(\w+)");
                if (dref != null && decayRef != null) decayRef[kv.Key] = dref;
            }
            // 精度：EBaseHitValueModifier 表内 (…/Idling, v) 静止 / (…/Moving, v) 移动
            p["Idling"] = Num(Grab(kv.Value, @"EBaseHitValueModifier\/Idling,\s*([\d.-]+)"));
            p["Moving"] = Num(Grab(kv.Value, @"EBaseHitValueModifier\/Moving,\s*([\d.-]+)"));
            // 单发弹药显示数（用于算总备弹 = Salves × AffichageMunitionParSalve）
            p["AffichageMunitionParSalve"] = Num(Grab(kv.Value, @"AffichageMunitionParSalve\s*=\s*([\d.]+)"));
            // 压制溅射 / 最大最小开火散布（独立字段，不进 PLABEL 参数表）
            p["RadiusSplashSuppressDamagesGRU"] = Num(Grab(kv.Value, @"RadiusSplashSuppressDamagesGRU\s*=\s*([\d.]+)"));
            p["DispersionAtMaxRangeGRU"] = Num(Grab(kv.Value, @"DispersionAtMaxRangeGRU\s*=\s*([\d.]+)"));
            p["DispersionAtMinRangeGRU"] = Num(Grab(kv.Value, @"DispersionAtMinRangeGRU\s*=\s*([\d.]+)"));
            map[kv.Key] = p;
            // 以下三项在 ≤20260925 的版本里属于弹药块，20261003 起搬到了挂载点上（见 ParseWeaponDescriptors），
            // 这里保留为旧版回退；兼容单/双引号写法，用行首锚定避免 "TypeCategoryName = …" 命中 "Name = …"。
            var c = Grab(kv.Value, @"(?:^|\n)[ \t]*Caliber\s*=\s*[""']([^""']+)[""']"); if (c != null) cal[kv.Key] = c;
            var t = Grab(kv.Value, @"(?:^|\n)[ \t]*TypeCategoryName\s*=\s*[""']([^""']+)[""']"); if (t != null) typ[kv.Key] = t;
            var tr = Grab(kv.Value, @"(?:^|\n)[ \t]*TraitsToken\s*=\s*\[([\s\S]*?)\]");
            if (tr != null) {
                var list = new List<string>();
                foreach (Match x in Regex.Matches(tr, @"[""']([^""']+)[""']")) if (!list.Contains(x.Groups[1].Value)) list.Add(x.Groups[1].Value);
                list.Sort();   // Inspector 语义：区域感知排序
                traits[kv.Key] = string.Join(" / ", list.ToArray());
            }
        }
        return map;
    }

    // 穿深衰减表：DamageStairTypeEvolutionOverRangeDescriptor.ndf（每条含 DistanceGRU 与 AP 递减量）
    static Dictionary<string, double[]> ParseDecay(string root) { return ParseDecay(new DirSrc(root)); }
    static Dictionary<string, double[]> ParseDecay(IDataSrc src) {
        var map = new Dictionary<string, double[]>();
        var f = GFX("Gfx/DamageStairTypeEvolutionOverRangeDescriptor.ndf");
        if (!src.Exists(f)) return map;
        var txt = src.ReadText(f);
        foreach (var kv in Blocks(txt, @"export (\w+) is TStairsDamageTypeEvolutionOverRangeDescriptor")) {
            var d = Num(Grab(kv.Value, @"DistanceGRU\s*=\s*([\d.]+)"));
            var a = Num(Grab(kv.Value, @"\bAP\s*=\s*([\d.]+)"));
            if (d != null && a != null) map[kv.Key] = new[] { d.Value, a.Value };
        }
        return map;
    }
    // 穿深：HEAT / AP 子母弹直取 Index；AP 按最大对地射程沿衰减表递减（段号 = ceil(射程/步长)，极限距离补偿 +1）
    static double? PenetrationOf(WeaponSig ws, Dictionary<string, double[]> decay) {
        if (ws == null || string.IsNullOrEmpty(ws.ArmeFam)) return null;
        if (ws.ArmeFam == "DamageFamily_ap_missile" || ws.ArmeFam == "DamageFamily_clu_sol_ap") return ws.ArmeIndex;
        if (ws.ArmeFam != "DamageFamily_ap") return 0;
        double baseIdx = ws.ArmeIndex;
        double rng;
        double[] d;
        if (!ws.Params.TryGetValue("MaximumRangeGRU", out rng)) return baseIdx;
        if (ws.DecayRef == null || decay == null || !decay.TryGetValue(ws.DecayRef, out d) || d[0] <= 0) return baseIdx;
        double band = Math.Ceiling(rng / d[0] - 1e-9);
        double v = baseIdx - band * d[1] + 1;
        return v < 0 ? 0 : v;
    }
    // 导弹飞行参数：把 MissileDescriptors.ndf 里按 MissileDescriptor 引用的相位配置挂到对应弹药上
    // （缺 Ascendant/Terminal 相位或缺 CruiseAltitudeGRU / HorizontalDistance… 的导弹不采集对应项；
    //   Capacite_StressOnMiss_low|mid|high 以 1/2/3 编码存储，展示时再转回 low/mid/high）
    static void AttachMissileParams(Dictionary<string, Dictionary<string, double?>> ammo, Dictionary<string, string> refs, string root) {
        AttachMissileParams(ammo, refs, new DirSrc(root));
    }
    static void AttachMissileParams(Dictionary<string, Dictionary<string, double?>> ammo, Dictionary<string, string> refs, IDataSrc src) {
        var p = GFX("Gfx/MissileDescriptors.ndf");
        if (!src.Exists(p)) return;
        var txt = src.ReadText(p);
        // cfg / cfgA 原先各自 Regex.Match(blk, name + …)：同一模式串在 6 次相位取值中反复重新解析，
        // 且两者只差最后取的字段。合并为一次匹配 + 双字段提取，模式串经 Re() 记忆化。
        Func<string, string, string, double?> cfg = (blk, name, field) => {
            var m = Re(name + @"\s*=\s*TGuidedMissileMovementConfigDescriptor\s*\(([^)]*)\)").Match(blk);
            return m.Success ? Num(Grab(m.Groups[1].Value, field + @"\s*=\s*([\d.]+)")) : null;
        };
        var md = new Dictionary<string, Dictionary<string, double?>>();
        foreach (var kv in Blocks(txt, @"export (Descriptor_Missile_\w+) is TEntityDescriptor\s*\(")) {
            var d = new Dictionary<string, double?>();
            double? s = cfg(kv.Value, "DefaultConfig", "MaxSpeedGRU"); if (s != null) d["msdDefSpeed"] = s;
            double? a = cfg(kv.Value, "DefaultConfig", "MaxAccelerationGRU"); if (a != null) d["msdDefAccel"] = a;
            s = cfg(kv.Value, "AscendantPhaseConfig", "MaxSpeedGRU"); if (s != null) d["msdAscSpeed"] = s;
            a = cfg(kv.Value, "AscendantPhaseConfig", "MaxAccelerationGRU"); if (a != null) d["msdAscAccel"] = a;
            s = cfg(kv.Value, "TerminalPhaseConfig", "MaxSpeedGRU"); if (s != null) d["msdTermSpeed"] = s;
            a = cfg(kv.Value, "TerminalPhaseConfig", "MaxAccelerationGRU"); if (a != null) d["msdTermAccel"] = a;
            double? cv = Num(Grab(kv.Value, @"CruiseAltitudeGRU\s*=\s*([\d.]+)")); if (cv != null) d["msdCruiseAlt"] = cv;
            double? td = Num(Grab(kv.Value, @"HorizontalDistanceToTargetToStartTerminalPhaseGRU\s*=\s*([\d.]+)")); if (td != null) d["msdTermDist"] = td;
            var sm = Re(@"Capacite_StressOnMiss_(low|mid|high)").Match(kv.Value);
            if (sm.Success) d["msdStress"] = sm.Groups[1].Value == "low" ? 1.0 : (sm.Groups[1].Value == "mid" ? 2.0 : 3.0);
            md[kv.Key] = d;
        }
        foreach (var kv in refs) {
            Dictionary<string, double?> am, dm;
            if (ammo.TryGetValue(kv.Key, out am) && md.TryGetValue(kv.Value, out dm)) {
                foreach (var x in dm) am[x.Key] = x.Value;
            }
        }
    }

    static string StressSuffix(double code) {
        if (code == 1) return "low";
        if (code == 2) return "mid";
        if (code == 3) return "high";
        return code.ToString(CultureInfo.InvariantCulture);
    }

    static void ParseDivisions(string matrix, string rules, List<string> divisions, Dictionary<string, List<string>> divUnits, Dictionary<string, Dictionary<string, DivRule>> divRules) {
        foreach (Match m in Regex.Matches(matrix, @"MatrixCostName_(\w+) is MAP")) {
            var n = m.Groups[1].Value;
            if (n == "Challenge") continue;   // 挑战模式容器（全 0 成本），不是师团
            divisions.Add(n);
        }
        // 先收集规则块，建立 矩阵名→规则名 映射（游戏数据中矩阵/规则命名可能不一致，如 TerrKo vs TerrKdo）
        // 切块必须用**宽松**正则：任何 Descriptor_Deck_Division_*_Rule 都是块边界。
        // 否则 RDA_Rugen_Gruppierung / *_HB / *_challenge_* 这类不带 _multi 的块会被并入
        // 前一个师团（实测污染 KdA / SOV_56 / SOV_79 / SOV_94 / US_11ACR 共 5 个）。
        var ruleKVs = new List<KeyValuePair<string, string>>();
        foreach (var kv in Blocks(rules, @"Descriptor_Deck_Division_(\w+?)_Rule is TDeckDivisionRule\s*\(")) {
            // 候选只取「矩阵里的师团」与「常规 _multi 块」，避免把 _HB / challenge 变体当师团
            if (divisions.Contains(kv.Key) || kv.Key.EndsWith("_multi")) ruleKVs.Add(kv);
        }
        var ruleNameMap = new Dictionary<string, string>();
        foreach (var div in divisions) {
            string exact = null;
            foreach (var kv in ruleKVs) if (kv.Key == div) { exact = kv.Key; break; }
            if (exact != null) { ruleNameMap[div] = exact; continue; }
            // 模糊匹配：归一化（小写+去下划线）后编辑距离 ≤ 2
            string dn = NormDiv(div);
            string best = null; int bestD = 999;
            foreach (var kv in ruleKVs) {
                int d = EditDist(NormDiv(kv.Key), dn);
                if (d < bestD) { bestD = d; best = kv.Key; }
            }
            if (best != null && bestD <= 2) ruleNameMap[div] = best;
        }
        foreach (var kv in ruleKVs) {
            var list = new List<string>();
            var rmap = new Dictionary<string, DivRule>();
            // 括号配对扫描每个 TDeckUniteRule 块
            // 原先这里在 foreach 内 new Regex(..., Compiled)：每个师团都重新生成一次 IL，
            // 76 个师团 = 76 次编译。改为走 Re() 记忆化，全程只编译一次。
            var ure = Re(@"TDeckUniteRule\s*\(", RegexOptions.Compiled);
            Match um = ure.Match(kv.Value);
            int guard = 0;
            while (um.Success && guard++ < 50000) {
                int depth = 1, i = um.Index + um.Length;
                while (i < kv.Value.Length && depth > 0) {
                    char c = kv.Value[i];
                    if (c == '(') depth++;
                    else if (c == ')') depth--;
                    i++;
                }
                string inner = kv.Value.Substring(um.Index + um.Length, i - 1 - um.Index - um.Length);
                var mU = Regex.Match(inner, @"UnitDescriptor\s*=\s*\$\/GFX\/Unit\/Descriptor_Unit_(\w+)");
                if (mU.Success) {
                    string uid = "Unit_" + mU.Groups[1].Value; // 与单位数据表的键一致
                    if (!list.Contains(uid)) list.Add(uid);
                    var r = new DivRule();
                    var mp = Regex.Match(inner, @"MaxPackNumber\s*=\s*(\d+)");
                    if (mp.Success) r.MaxPack = int.Parse(mp.Groups[1].Value);
                    var ni = Regex.Match(inner, @"NumberOfUnitInPack\s*=\s*(\d+)");
                    if (ni.Success) r.NumInPack = int.Parse(ni.Groups[1].Value);
                    var xm = Regex.Match(inner, @"NumberOfUnitInPackXPMultiplier\s*=\s*\[([^\]]*)\]");
                    if (xm.Success) {
                        var xs = new List<double>();
                        foreach (Match x in Regex.Matches(xm.Groups[1].Value, @"([\d.]+)")) xs.Add(double.Parse(x.Groups[1].Value, CultureInfo.InvariantCulture));
                        r.Xp = xs.ToArray();
                    }
                    // 运输载具清单（AvailableTransportList）
                    var tm = Regex.Match(inner, @"AvailableTransportList\s*=\s*\[([\s\S]*?)\]");
                    if (tm.Success) foreach (Match x in Regex.Matches(tm.Groups[1].Value, @"Descriptor_Unit_(\w+)")) r.Transports.Add("Unit_" + x.Groups[1].Value);
                    var wot = Regex.Match(inner, @"AvailableWithoutTransport\s*=\s*(\w+)");
                    r.WithoutTransport = wot.Success && wot.Groups[1].Value.ToLowerInvariant() == "true";
                    rmap[uid] = r;
                }
                um = ure.Match(kv.Value, i);
            }
            divUnits[kv.Key] = list;
            divRules[kv.Key] = rmap;
        }
        // 把矩阵名映射到对应规则数据（命名不一致时）
        foreach (var kv in ruleNameMap) {
            if (kv.Key == kv.Value) continue;
            List<string> lu; Dictionary<string, DivRule> lr;
            if (divUnits.TryGetValue(kv.Value, out lu)) divUnits[kv.Key] = lu;
            if (divRules.TryGetValue(kv.Value, out lr)) divRules[kv.Key] = lr;
        }
    }
    static string NormDiv(string s) { return (s ?? "").ToLowerInvariant().Replace("_", ""); }
    static int EditDist(string a, string b) {
        if (a == b) return 0;
        int m = a.Length, n = b.Length;
        if (m == 0) return n;
        if (n == 0) return m;
        var dp = new int[m + 1, n + 1];
        for (int i = 0; i <= m; i++) dp[i, 0] = i;
        for (int j = 0; j <= n; j++) dp[0, j] = j;
        for (int i = 1; i <= m; i++) {
            for (int j = 1; j <= n; j++) {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                dp[i, j] = Math.Min(Math.Min(dp[i - 1, j] + 1, dp[i, j - 1] + 1), dp[i - 1, j - 1] + cost);
            }
        }
        return dp[m, n];
    }

    public static VersionData LoadVersion(string root, out Dictionary<string, string> tokenMap, out Dictionary<string, string> calText, out Dictionary<string, string> typText, out Dictionary<string, string> traitsText, Dictionary<string, string> fallbackTokens = null) {
        return LoadVersion(new DirSrc(root), out tokenMap, out calText, out typText, out traitsText, fallbackTokens);
    }
    public static VersionData LoadVersion(IDataSrc src, out Dictionary<string, string> tokenMap, out Dictionary<string, string> calText, out Dictionary<string, string> typText, out Dictionary<string, string> traitsText, Dictionary<string, string> fallbackTokens = null) {
        tokenMap = LoadTokens(src);
        if (fallbackTokens != null) {
            foreach (var kv in fallbackTokens) if (!tokenMap.ContainsKey(kv.Key) && !string.IsNullOrEmpty(kv.Value)) tokenMap[kv.Key] = kv.Value;
        }
        calText = null; typText = null; traitsText = null;
        var vd = new VersionData();
        var uf = FindUnitFile(src);
        if (uf == null) throw new Exception("未找到单位文件（TacticalUnits.ndf / UniteDescriptor.ndf）");
        var units = new Dictionary<string, UnitInfo>();
        ParseUnits(src.ReadText(uf), units);
        vd.Units = units;
        var wd = ParseWeaponDescriptors(src.ReadText(GFX("Gfx/WeaponDescriptor.ndf")));
        AttachBombBallistics(vd, src, wd);   // [UIB]
        var ammo = new Dictionary<string, Dictionary<string, double?>>();
        var c1 = new Dictionary<string, string>(); var t1 = new Dictionary<string, string>(); var tr1 = new Dictionary<string, string>();
        var missileRefs = new Dictionary<string, string>();
        var armeFam = new Dictionary<string, string>(); var armeIdx = new Dictionary<string, int>(); var decayRef = new Dictionary<string, string>();
        var decayTab = ParseDecay(src);
        foreach (var rel in new[] { "Gfx/Ammunition.ndf", "Gfx/AmmunitionMissiles.ndf" }) {
            var p = GFX(rel);
            if (!src.Exists(p)) continue;
            Dictionary<string, string> cc, tt, rr;
            var a = ParseAmmo(src.ReadText(p), out cc, out tt, out rr, rel.IndexOf("Missiles", StringComparison.Ordinal) >= 0 ? missileRefs : null, armeFam, armeIdx, decayRef);
            foreach (var kv in a) if (!ammo.ContainsKey(kv.Key)) ammo[kv.Key] = kv.Value;
            foreach (var kv in cc) if (!c1.ContainsKey(kv.Key)) c1[kv.Key] = kv.Value;
            foreach (var kv in tt) if (!t1.ContainsKey(kv.Key)) t1[kv.Key] = kv.Value;
            foreach (var kv in rr) if (!tr1.ContainsKey(kv.Key)) tr1[kv.Key] = kv.Value;
        }
        AttachMissileParams(ammo, missileRefs, src);
        calText = c1; typText = t1; traitsText = tr1;
        var dp = GFX("Decks/DivisionRules.ndf");
        var dm = GFX("Decks/DivisionCostMatrix.ndf");
        if (src.Exists(dp) && src.Exists(dm)) {
            var matTxt = src.ReadText(dm);
            ParseDivisions(matTxt, src.ReadText(dp), vd.Divisions, vd.DivUnits, vd.DivRules);
            vd.DivCosts = ParseCostMatrix(matTxt);
        }
        // 单位武器签名：一挂架一条（Inspector 修复；上游旧的 ammo|salvo 去重会丢第二个同型挂架）
        foreach (var u in units.Values) {
            var list = new List<WeaponSig>();
            foreach (var refName in u.WeaponRefs) {
                Wd d;
                if (!wd.TryGetValue("WeaponDescriptor_" + refName, out d)) continue;
                for (int i = 0; i < d.MountAmmo.Count; i++) {
                    var ammoName = AmmoLabel(d.MountAmmo[i]);
                    var salvo = d.Salves.Count > d.Mounts[i][0] ? (double?)d.Salves[d.Mounts[i][0]] : null;
                    var ws = new WeaponSig { Ammo = ammoName, Salvo = salvo };
                    if (i < d.NbWeapons.Count) ws.Nb = d.NbWeapons[i];
                    Dictionary<string, double?> ap;
                    if (ammo.TryGetValue(d.MountAmmo[i], out ap)) {
                        foreach (var k in PLABEL) { double? v; if (ap.TryGetValue(k, out v) && v != null) ws.Params[k] = v.Value; }
                        double? aff;
                        if (ap.TryGetValue("AffichageMunitionParSalve", out aff)) ws.Affichage = aff;
                        if (ws.Salvo != null && ws.Affichage != null) ws.TotalAmmo = ws.Salvo.Value * ws.Affichage.Value;
                        double? tmp;
                        if (ap.TryGetValue("RadiusSplashSuppressDamagesGRU", out tmp)) ws.SplashSupp = tmp;
                        if (ap.TryGetValue("DispersionAtMaxRangeGRU", out tmp)) ws.DispMax = tmp;
                        if (ap.TryGetValue("DispersionAtMinRangeGRU", out tmp)) ws.DispMin = tmp;
                    }
                    string ct;
                    string mc = i < d.MCal.Count ? d.MCal[i] : null;
                    string mt = i < d.MTyp.Count ? d.MTyp[i] : null;
                    string mtr = i < d.MTr.Count ? d.MTr[i] : null;
                    if (!string.IsNullOrEmpty(mc)) ws.Caliber = Resolve(tokenMap, mc);
                    else if (calText.TryGetValue(d.MountAmmo[i], out ct)) ws.Caliber = Resolve(tokenMap, ct);
                    if (!string.IsNullOrEmpty(mt)) ws.Type = Resolve(tokenMap, mt);
                    else if (typText.TryGetValue(d.MountAmmo[i], out ct)) ws.Type = Resolve(tokenMap, ct);
                    if (!string.IsNullOrEmpty(mtr)) ws.Traits = mtr;
                    else if (traitsText.TryGetValue(d.MountAmmo[i], out ct)) ws.Traits = ct;
                    string fam; if (armeFam.TryGetValue(d.MountAmmo[i], out fam)) ws.ArmeFam = fam;
                    int aix; if (armeIdx.TryGetValue(d.MountAmmo[i], out aix)) ws.ArmeIndex = aix;
                    string dref2; if (decayRef.TryGetValue(d.MountAmmo[i], out dref2)) ws.DecayRef = dref2;
                    ws.Penetration = PenetrationOf(ws, decayTab);
                    list.Add(ws);
                }
            }
            vd.Weapons[u.Id] = list;
        }
        var divNdf = GFX("Decks/Divisions.ndf");
        if (src.Exists(divNdf)) {
            var dtxt = src.ReadText(divNdf);
            foreach (var kv in Blocks(dtxt, @"export Descriptor_Deck_Division_(\w+) is TDeckDivisionDescriptor\s*\(")) {
                if (!vd.Divisions.Contains(kv.Key) && !kv.Key.EndsWith("_multi")) continue;
                var tok = Grab(kv.Value, @"DivisionName\s*=\s*'([^']+)'");
                string en;
                if (tok != null && tokenMap.TryGetValue(tok, out en)) vd.DivEn[kv.Key] = en;
                else vd.DivEnMissing.Add(kv.Key);
            }
            foreach (var ov in LoadDivEnOverrides()) vd.DivEn[ov.Key] = ov.Value;
        }
        try { ParseTiers(src, vd); } catch { }
        try { ParseTraits(src, vd); } catch { }
        vd.AvailableCountries = units.Values.Select(x => x.Country).Where(c => !string.IsNullOrEmpty(c)).Distinct().ToList();
        return vd;
    }

    // [UIB] 解析评价档位：PaliersXXXGrp = MAP [ (阈值, 'Value_N'), ... ]（按文件顺序即升序）
    static void ReadTierMap(string txt, string name, List<double> vals, List<string> labels) {
        var m = Regex.Match(txt, name + @"\s*=\s*MAP\s*\[([\s\S]*?)\]");
        if (!m.Success) return;
        foreach (Match x in Regex.Matches(m.Groups[1].Value, @"\(([\d.]+)\s*,\s*'(\w+)'\)")) {
            vals.Add(double.Parse(x.Groups[1].Value, CultureInfo.InvariantCulture));
            labels.Add(x.Groups[2].Value);
        }
        // [UIB] 修正上游录入错误：档位表应严格升序。若某值把升序破坏、且其 1/10 恰好落回区间内，
        //       视为漏写了小数点（实例：PaliersDAgiliteGRU 的 31802 应为 3180.2，否则 Value_2 档永远取不到）
        for (int i = 0; i < vals.Count - 1; i++) {
            if (vals[i] > vals[i + 1]) {
                double f = vals[i] / 10.0;
                bool okLow = (i == 0) || (f > vals[i - 1]);
                if (okLow && f <= vals[i + 1]) vals[i] = f;
            }
        }
    }
    // [UIB] 隐蔽档位边界修正：PaliersDeDissimulation 第 4 档在文件里写成 4.0，但游戏里 x2.5 就已经是非凡。
    // 依据：GDConstants 自身有 DissimulationEnumToValue = {VEHICLE 1.0, VEHICLE_RECO 1.5, INFANTRY 2.0, INFANTRY_RECO 2.5}
    // （车辆/侦察车辆/步兵/侦察步兵四档），且全库 UnitConcealmentBonus 实测也只出现 1 / 1.5 / 2 / 2.5（另有 1 处 3）。
    // 故用枚举表的真实取值覆盖边界，档位 token 仍取 PaliersDeDissimulation（V1/V2/V4/V6）。
    static void FixStealthBands(string txt, VersionData vd) {
        if (vd.TierStealthV.Count == 0) return;
        var m = Regex.Match(txt, @"DissimulationEnumToValue\s*=\s*MAP\s*\[([\s\S]*?)\]");
        if (!m.Success) return;
        var vals = new List<double>();
        foreach (Match x in Regex.Matches(m.Groups[1].Value, @"\(\s*~*\/?[\w/]+,\s*([\d.]+)\s*\)"))
            vals.Add(double.Parse(x.Groups[1].Value, CultureInfo.InvariantCulture));
        if (vals.Count != vd.TierStealthV.Count) return;   // 数量对不上就不动，宁可保留原样
        vals.Sort();
        vd.TierStealthV.Clear();
        vd.TierStealthV.AddRange(vals);
    }
    // ============ [UIB] 特性 / 老练度 解析 ============
    // 专长中文名（游戏内官方译名）
    public static readonly Dictionary<string, string> TRAIT_CN = new Dictionary<string, string> {
        {"_amphibie","两栖"},{"_singint","信号情报"},{"_falseflag","假旗行动"},{"_eo_dazzler","光电干扰"},
        {"_mp","军警"},{"_cbr","反炮兵雷达"},{"_gsr","地面监视雷达"},{"_resolute","坚定"},
        {"_security","安保部队"},{"_mountaineer","山地部队"},{"_jammer","干扰器"},{"_ifv","战车步兵"},
        {"_instructor","教官"},{"_militia","民兵"},{"_transport2","火炮牵引车"},{"_gunship_plane","炮艇飞机"},
        {"_smoke_launcher","烟雾发射器"},{"_era","爆炸反应装甲 (ERA)"},{"_sf","特种部队"},{"_sniper","狙击手"},
        {"_electronic_warfare","电子战"},{"_canBeAirlifted","空运"},{"_para","空降"},{"_choc","突击"},
        {"_transport1","运输"},{"_airlift","运输机"},{"_reservist","预备役"},
        // 不在游戏特性筛选表里（本会话截图未覆盖）；_leader 官方名就是「分队长」
        {"_leader","分队长"},{"_fireDirection","火力指挥"},{"_reco","侦察"},
    };
    // 能力名与特性名对不上的手工补齐（键用去掉 Capacite_ 前缀的短名）
    static readonly Dictionary<string, string> CAP_TRAIT = new Dictionary<string, string> {
        {"MilitaryPolice","_mp"},{"MilitaryPolice_feedback","_mp"},
        {"Counter_Battery_Radar","_cbr"},
        {"sigint_close","_singint"},{"sigint_far","_singint"},{"sigint_feedback","_singint"},
        {"Choc","_choc"},{"Choc_feedback","_choc"},
        {"IFV","_ifv"},{"IFV_feedback","_ifv"},
        {"GSR","_gsr"},
        {"sniper","_sniper"},{"sniper_feedback","_sniper"},{"sniper_no_snipe","_sniper"},
        {"jammer","_jammer"},{"jammer_arty","_jammer"},{"jammer_gsr","_jammer"},
        {"electronic_warfare","_electronic_warfare"},{"electronic_warfare_arty","_electronic_warfare"},
        {"eo_dazzler","_eo_dazzler"},{"gunship_plane","_gunship_plane"},
        {"resolute","_resolute"},{"reserviste","_reservist"},{"poorly_trained","_reservist"},
        {"militia","_militia"},{"security","_security"},
        {"Instructor_INF","_instructor"},{"Instructor_TNK","_instructor"},
        {"fireDirection","_fireDirection"},{"SF_feedback","_sf"},
    };
    public static string TraitCnKey(string key) { string v; return key != null && TRAIT_CN.TryGetValue(key, out v) ? v : null; }
    public static string GuessTrait(string capName) {
        if (capName == null) return null;
        var shortName = Regex.Replace(capName, @"^Capacite_", "");
        string v;
        if (CAP_TRAIT.TryGetValue(capName, out v)) return v;
        if (CAP_TRAIT.TryGetValue(shortName, out v)) return v;      // 调用方传全名，表键是短名
        var n = Regex.Replace(shortName, @"_(INF|TNK|close|far|feedback)$", "").ToLowerInvariant();
        foreach (var kv in TRAIT_CN) if (kv.Key.TrimStart('_').ToLowerInvariant() == n) return kv.Key;
        return null;
    }
    // 效果 → 界面字段（与 unit-traits.js 的 EFFECT_MAP / SPECIAL 保持一致）
    public static FxField MapEffect(string type, string dmg, string ot) {
        switch (type) {
            case "TUnitEffectIncreaseWeaponPrecisionArretDescriptor": return new FxField { F = "Idling", Label = "静止精度", Scope = "w" };
            case "TUnitEffectIncreaseWeaponPrecisionMouvementDescriptor": return new FxField { F = "Moving", Label = "移动精度", Scope = "w" };
            case "TUnitEffectIncreaseWeaponDispersionMaxRangeDescriptor": return new FxField { F = "DispersionAtMaxRangeGRU", Label = "最大开火距离散布", Unit = " m", Scope = "w" };
            case "TUnitEffectIncreaseWeaponMaxRangeDescriptor": return new FxField { F = "MaximumRangeGRU", Label = "对地最大射程", Unit = " m", Scope = "w" };
            case "TUnitEffectIncreaseWeaponMaxRangeHelicopterDescriptor": return new FxField { F = "MaximumRangeHelicopterGRU", Label = "对直升机最大射程", Unit = " m", Scope = "w" };
            case "TUnitEffectIncreaseWeaponMaxRangeAirplaneDescriptor": return new FxField { F = "MaximumRangeAirplaneGRU", Label = "对固定翼最大射程", Unit = " m", Scope = "w" };
            case "TUnitEffectIncreaseWeaponMaxRangeProjectileDescriptor": return new FxField { F = "MaximumRangeProjectileGRU", Label = "对弹药最大射程", Unit = " m", Scope = "w" };
            case "TBonusWeaponAimtimeEffectDescriptor": return new FxField { F = "AimingTime", Label = "瞄准时间", Unit = " s", Scope = "w" };
            case "TUnitEffectAlterWeaponTempsEntreDeuxSalvesDescriptor": return new FxField { F = "TimeBetweenTwoSalvos", Label = "齐射间隔", Unit = " s", Scope = "w" };
            case "TUnitEffectAlterWeaponTempsEntreDeuxTirsDescriptor": return new FxField { F = "TimeBetweenTwoShots", Label = "射击间隔", Unit = " s", Scope = "w" };
            case "TUnitEffectIncreaseWeaponPhysicalDamagesDescriptor": return new FxField { F = "PhysicalDamages", Label = "物理伤害", Scope = "w" };
            case "TUnitEffectIncreaseSpeedDescriptor": return new FxField { F = "@speed", Label = "野地速度", Unit = " %", Scope = "u" };
            case "TUnitEffectIncreaseVisionDescriptor": return new FxField { F = "@visionGRU", Label = "侦测距离", Unit = " m", Scope = "u" };
            case "TUnitEffectIncreaseConcealmentBonusDescriptor": return new FxField { F = "@concealment", Label = "隐蔽加成", Scope = "u" };
            case "TUnitEffectIncreaseDangerousnessDescriptor": return new FxField { F = "@dangerousness", Label = "威胁度", Scope = "u" };
            case "TStrategicSupplyMalusEffectDescriptor": return new FxField { F = "@supply", Label = "补给", Scope = "u" };
            // 观瞄按 OpticalType 落到三个不同字段（值是 GRU 增量，界面按新值重算档位）
            case "TUnitEffectIncreaseOpticalStrengthDescriptor":
                if (ot == "LowAltitude") return new FxField { F = "@oL", Label = "观瞄（低空）", Scope = "u" };
                if (ot == "HighAltitude") return new FxField { F = "@oH", Label = "观瞄（高空）", Scope = "u" };
                return new FxField { F = "@oS", Label = "观瞄（对地）", Scope = "u" };
            // 需要看 DamageType
            case "TUnitEffectIncreaseDamageTakenDescriptor":
                return (dmg != null && dmg.IndexOf("Suppress", StringComparison.OrdinalIgnoreCase) >= 0)
                    ? new FxField { F = "@suppressTaken", Label = "受压伤害", Unit = " %", Scope = "u" } : null;
            case "TUnitEffectHealOverTimeDescriptor":
                return (dmg != null && dmg.IndexOf("Suppress", StringComparison.OrdinalIgnoreCase) >= 0)
                    ? new FxField { F = "@suppressHeal", Label = "压制自愈", Unit = " /s", Scope = "u" } : null;
        }
        return null;
    }
    // 取最外层括号内部（跳过 export 行的类型名，避免把 TEffectsPackDescriptor 自己匹配进来）
    static string Body(string block) {
        var i = block.IndexOf('(');
        if (i < 0) return "";
        int depth = 0;
        for (int k = i; k < block.Length; k++) {
            if (block[k] == '(') depth++;
            else if (block[k] == ')') { depth--; if (depth == 0) return block.Substring(i + 1, k - i - 1); }
        }
        return "";
    }
    // 取出正文里所有 T*Descriptor 块
    static List<KeyValuePair<string, string>> DescBlocks(string body) {
        var res = new List<KeyValuePair<string, string>>();
        if (body == null) return res;
        var re = new Regex(@"(T\w+Descriptor)\s*\(");
        int pos = 0;
        while (true) {
            var m = re.Match(body, pos);
            if (!m.Success) break;
            int open = m.Index + m.Length - 1, depth = 0, end = -1;
            for (int k = open; k < body.Length; k++) {
                if (body[k] == '(') depth++;
                else if (body[k] == ')') { depth--; if (depth == 0) { end = k; break; } }
            }
            if (end < 0) break;
            res.Add(new KeyValuePair<string, string>(m.Groups[1].Value, body.Substring(open + 1, end - open - 1)));
            pos = end + 1;
        }
        return res;
    }
    static FxMod MakeMod(string type, string body) {
        var mt = Grab(body, @"ModifierType\s*=\s*~*\/?([\w/]+)") ?? "";
        string op = mt.Contains("Multiplicatif") ? "mul" : mt.Contains("Additionnel") ? "add" : mt.Contains("Pourcentage") ? "pct" : null;
        // 单位级效果用的字段名与武器级不同（实测）：BonusVisionBase / BonusOpticalStrength /
        // BonusConcealmentBonus / BonusDangerousness / BonusSpeedBaseInPercent
        double? v = Num(Grab(body, @"ModifierValue\s*=\s*(-?[\d.]+)"));
        if (v == null) v = Num(Grab(body, @"BonusDamage\s*=\s*(-?[\d.]+)"));
        if (v == null) v = Num(Grab(body, @"HealUnitsPerSecond\s*=\s*(-?[\d.]+)"));
        if (v == null) v = Num(Grab(body, @"BonusVisionBase\s*=\s*(-?[\d.]+)"));
        if (v == null) v = Num(Grab(body, @"BonusOpticalStrength\s*=\s*(-?[\d.]+)"));
        if (v == null) v = Num(Grab(body, @"BonusConcealmentBonus\s*=\s*(-?[\d.]+)"));
        if (v == null) v = Num(Grab(body, @"BonusDangerousness\s*=\s*(-?[\d.]+)"));
        if (v == null) {
            var bsp = Num(Grab(body, @"BonusSpeedBaseInPercent\s*=\s*(-?[\d.]+)"));
            if (bsp != null) v = bsp;
        }
        // [UIB] 量纲已按逆向 WARNO.exe 的结论确定（见《任务-逆向修饰符合成顺序-结论.md》）：
        //   Multiplicatif → 原样当乘数用（0.30 = ×0.30「爬到 30% 速度」、0.5 = ×0.5「半速」、0 = 停住）
        //   Pourcentage   → 百分点原值，多个相加后 ×(1+Σ/100)（15 = +15%）
        // 旧代码把 *InPercent 字段的 Multiplicatif 值 ×100 改判成 Pourcentage —— 那是错的，
        // 依据是 UnitEffect_Infanterie_Cowering_Rampe(0.30) / UnitEffect_Critic_Vitesse_50(0.5) /
        // UnitEffect_Infanterie_Cowering_Stop(0) 三个包的名字与数值：它们是乘数，不是 +30%/+50%/无变化。
        string tag = null;
        var tm = Regex.Match(body, @"TagListToRaise\s*=\s*\[([\s\S]*?)\]");
        if (tm.Success) { var q = Regex.Matches(tm.Groups[1].Value, "\"([^\"]+)\""); if (q.Count > 0) tag = q[0].Groups[1].Value; }
        var otRaw = Grab(body, @"OpticalType\s*=\s*([\w/]+)");
        string ot = null;
        if (otRaw != null) { var ps = otRaw.Split('/'); ot = ps[ps.Length - 1]; }
        return new FxMod { T = type, Op = op, V = v, Dmg = Grab(body, @"DamageType\s*=\s*(EDamageType\/\w+)"), Tag = tag, Ot = ot };
    }
    /// <summary>[UIB] 解析特性/老练度四张表（专长定义、Cap 能力、效果包、XP 档位）</summary>
    public static void ParseTraits(string root, VersionData vd) { ParseTraits(new DirSrc(root), vd); }
    public static void ParseTraits(IDataSrc src, VersionData vd) {
        var T = vd.Traits;
        // 英文文案：本地化 CSV（跨版本共享在 <Mods>\ExampleAssets\Localisation\UNITS.csv；zip 源也能读到）
        var loc = new Dictionary<string, string>();
        if (src.ExistsShared("ExampleAssets/Localisation/UNITS.csv")) {
            try {
                foreach (var line in SplitLines(src.ReadTextShared("ExampleAssets/Localisation/UNITS.csv"))) {
                    var m = Regex.Match(line, "^\"([^\"]+)\";\"(.*)\"$");
                    if (m.Success) loc[m.Groups[1].Value] = m.Groups[2].Value.Trim();   // [UIB] 同 LoadTokens：CSV 值统一去首尾空白
                }
            } catch { }
        }
        // 专长定义
        var usp = "GameData/Generated/UserInterface/UnitSpecialties.ndf";
        if (src.Exists(usp)) {
            var txt = src.ReadText(usp);
            foreach (Match m in Regex.Matches(txt, "\\(\\s*\"([^\"]+)\",\\s*TUnitSpecialtyDescriptor\\s*\\(([\\s\\S]*?)\\n\\s*\\)\\s*\\)")) {
                var key = m.Groups[1].Value; var b = m.Groups[2].Value;
                var tok = Grab(b, @"SpecialtyHintTitleToken\s*=\s*""([^""]*)""");
                string en; loc.TryGetValue(tok ?? "", out en);
                T.Spec[key] = new TraitSpec {
                    Cn = TraitCnKey(key), En = en ?? Grab(b, @"SpecialtyTitleToken\s*=\s*'([^']*)'") ?? tok,
                    Tex = Grab(b, @"SpecialtyTextureName\s*=\s*""([^""]*)"""),
                    Filt = b.Contains("ShowAsFilterInShowroom = True"),
                };
            }
        }
        // Cap 能力表
        var clp = GFX("Gfx/CapaciteList.ndf");
        if (src.Exists(clp)) {
            foreach (var kv in Blocks(src.ReadText(clp), @"export (\w+) is TCapaciteDescriptor")) {
                var tgt = Grab(kv.Value, @"TargetEffect\s*=\s*~\/(\w+)");
                var slf = Grab(kv.Value, @"SelfEffect\s*=\s*~\/(\w+)");
                var trait = GuessTrait(kv.Key);
                // 能否作用于自身：判据**只用** TargetMySelf（能否指定自己）。
                // 不能用 TargetInSelf —— 那是"能否作用于自身载员"（运输车里的步兵），与自作用无关。
                // 不能用 TargetTeamFilter —— Capacite_resolute 等同样是 joueur 但 MySelf=True。
                // 纯光环（MySelf=False 且无 SelfEffect）：MilitaryPolice / Instructor_INF / Instructor_TNK /
                // fireDirection / **IFV**（车把压制护盾投射给附近步兵，车本身不获得增益）。
                bool canSelf = slf != null
                    || Regex.IsMatch(kv.Value, @"TargetMySelf\s*=\s*True");
                // 作用于敌人（filter=ennemi 且效果挂在 TargetEffect 上）：jammer 系列（干扰敌方雷达）、
                // electronic_warfare（扰乱敌方防空瞄具）、Counter_Battery_Radar、StressOnMiss_*。
                // 注意 Capacite_Choc 同为 ennemi，但它有 SelfEffect，属自身增益，必须保留。
                bool isEnemy = Regex.IsMatch(Grab(kv.Value, @"TargetTeamFilter\s*=\s*~*\/?([\w/]+)") ?? "", "ennemi", RegexOptions.IgnoreCase)
                    && slf == null && tgt != null;
                var ci = new CapInfo {
                    Lbl = TraitCnKey(trait) ?? Grab(kv.Value, @"Name\s*=\s*""([^""]*)"""),
                    Trait = trait, Pack = (canSelf && !isEnemy) ? (slf ?? tgt) : null,
                    Aura = !canSelf, Enemy = isEnemy, RawPack = slf ?? tgt,
                    Range = Num(Grab(kv.Value, @"RangeGRU\s*=\s*(-?[\d.]+)")),
                };
                foreach (Match c in Regex.Matches(kv.Value, @"~\/Condition(\w+?)[,\s]")) ci.Cond.Add(c.Groups[1].Value);
                T.Caps[kv.Key] = ci;
            }
        }
        // 效果包
        var efp = GFX("Effects/EffetsSurUnite.ndf");
        if (src.Exists(efp)) {
            foreach (var kv in Blocks(src.ReadText(efp), @"export (\w+) is TEffectsPackDescriptor")) {
                var list = new List<FxMod>();
                foreach (var d in DescBlocks(Body(kv.Value))) list.Add(MakeMod(d.Key, d.Value));
                T.Packs[kv.Key] = list;
            }
        }
        // XP 档位包
        var elp = GFX("Gfx/ExperienceLevels.ndf");
        if (src.Exists(elp)) {
            foreach (var kv in Blocks(src.ReadText(elp), @"export (\w+) is TExperienceLevelsPackDescriptor")) {
                var lv = new List<XpLevel>();
                foreach (Match m in Regex.Matches(kv.Value, @"TExperienceLevelDescriptor\s*\(([\s\S]*?)\n\s{8,12}\)")) {
                    var b = m.Groups[1].Value;
                    var l = new XpLevel {
                        Add = Num(Grab(b, @"ThresholdAdditionalValue\s*=\s*(-?[\d.]+)")),
                        Mult = Num(Grab(b, @"ThresholdPriceMultiplier\s*=\s*(-?[\d.]+)")),
                    };
                    var pl = Regex.Match(b, @"LevelEffectsPacks\s*=\s*\[([\s\S]*?)\]");
                    if (pl.Success) foreach (Match q in Regex.Matches(pl.Groups[1].Value, @"\/(\w+),")) l.Packs.Add(q.Groups[1].Value);
                    lv.Add(l);
                }
                T.Xp[kv.Key] = lv;
            }
        }
    }
    public static void ParseTiers(string root, VersionData vd) { ParseTiers(new DirSrc(root), vd); }   // [UIB] 供 UI 在读取缓存后单独补档位表
    public static void ParseTiers(IDataSrc src, VersionData vd) {
        string txt = null;
        foreach (var p in new[] { "GameData/Gameplay/Constantes/GDConstants.ndf", "GameData/Gameplay/Constantes/WargameArmoryConstantes.ndf" }) {
            if (!src.Exists(p)) continue;
            try { txt = src.ReadText(p); } catch { }
            if (!string.IsNullOrEmpty(txt)) break;
        }
        if (string.IsNullOrEmpty(txt)) return;
        ReadTierMap(txt, "PaliersDOptiqueGRU", vd.TierOpticsV, vd.TierOpticsL);
        ReadTierMap(txt, "PaliersDOptiqueDAltitudeGRU", vd.TierOpticsAirV, vd.TierOpticsAirL);
        ReadTierMap(txt, "PaliersDeDissimulation", vd.TierStealthV, vd.TierStealthL);
        FixStealthBands(txt, vd);
        ReadTierMap(txt, "PaliersDAgiliteGRU", vd.TierAgilityV, vd.TierAgilityL);
    }

    static string Resolve(Dictionary<string, string> tokens, string key) {
        if (key == null) return null;
        string v;
        return tokens.TryGetValue(key, out v) ? v : key;
    }

    public static Dictionary<string, string> LoadTokens(string root) { return LoadTokens(new DirSrc(root)); }
    public static Dictionary<string, string> LoadTokens(IDataSrc src) {
        var map = new Dictionary<string, string>();
        string text = null;
        try { if (src.ExistsShared("ExampleAssets/Localisation/UNITS.csv")) text = src.ReadTextShared("ExampleAssets/Localisation/UNITS.csv"); } catch { }
        if (text == null) {
            var exeDir = Path.GetDirectoryName(typeof(PatchNotesCore).Assembly.Location);
            if (!string.IsNullOrEmpty(exeDir)) {
                var cur = new DirectoryInfo(exeDir);
                for (int i = 0; cur != null && i < 6; i++, cur = cur.Parent) {
                    var p = Path.Combine(cur.FullName, "ExampleAssets", "Localisation", "UNITS.csv");
                    if (File.Exists(p)) { text = File.ReadAllText(p, Encoding.UTF8); break; }
                }
            }
        }
        if (text != null) {
            foreach (var raw in SplitLines(text)) {
                var line = raw.Trim();
                if (line.Length < 4) continue;
                int i = line.IndexOf("\";\"", StringComparison.Ordinal);
                if (i < 3) continue;
                var token = line.Substring(1, i - 1);
                var value = line.Substring(i + 3);
                if (value.EndsWith("\"")) value = value.Substring(0, value.Length - 1);
                map[token] = value.Trim();
            }
        }
        return map;
    }

    // ---------- 变更检测 ----------
    // 单位特性（SpecialtiesList）key → 玩家可读名称：官方中文来自游戏内特性列表，官方英文来自
    // UnitSpecialties.ndf 的 SpecialtyHintTitleToken → UNITS.csv（对照 UnitInspekteurDerWARNOboo\特性映射表.md）。
    // 未收录的 key（新版本新增特性）原样显示，便于发现与补表。
    static readonly Dictionary<string, string> SPECIALTY_CN = new Dictionary<string, string> {
        {"_smoke_launcher","烟雾发射器"},{"_amphibie","两栖"},{"_leader","分队长"},{"_resolute","坚定"},{"_choc","突击"},
        {"_transport1","运输"},{"_para","空降"},{"_reservist","预备役"},{"_transport2","火炮牵引车"},{"_ifv","战车步兵"},
        {"_canBeAirlifted","空运"},{"_sf","特种部队"},{"_security","安保部队"},{"_mp","军警"},{"_era","爆炸反应装甲 (ERA)"},
        {"_sniper","狙击手"},{"_gsr","地面监视雷达"},{"_mountaineer","山地部队"},{"_militia","民兵"},{"_singint","信号情报"},
        {"_instructor","教官"},{"_airlift","运输机"},{"_electronic_warfare","电子战"},{"_cbr","反炮兵雷达"},{"_jammer","干扰器"},
        {"_falseflag","假旗行动"},{"_eo_dazzler","光电干扰"},{"_gunship_plane","炮艇飞机"},{"_fireDirection","火力指挥"},{"_reco","侦察"},{"_dive_bomber","俯冲轰炸"},{"_level_bomber","水平轰炸"},
    };
    static readonly Dictionary<string, string> SPECIALTY_EN = new Dictionary<string, string> {
        {"_smoke_launcher","Smoke Launchers"},{"_amphibie","Amphibious"},{"_leader","Leader"},{"_resolute","Resolute"},
        {"_choc","Shock"},{"_transport1","Transport"},{"_para","Airborne"},{"_reservist","Reservist"},
        {"_transport2","Artillery Tractors"},{"_ifv","IFV Infantry"},{"_canBeAirlifted","Airlift"},{"_sf","Special Forces"},
        {"_security","Security"},{"_mp","Military Police"},{"_era","Explosive Reactive Armor"},{"_sniper","Sniper"},
        {"_gsr","GSR"},{"_mountaineer","Mountaineer"},{"_militia","Militia"},{"_singint","Sigint"},{"_instructor","Instructor"},
        {"_airlift","Airlifter"},{"_electronic_warfare","Electronic Warfare"},{"_cbr","Counter-Battery Radar"},
        {"_jammer","Jammer"},{"_falseflag","False Flag"},{"_eo_dazzler","Electro-optical Dazzler"},
        {"_gunship_plane","Gunship Plane"},{"_fireDirection","Fire Direction"},{"_reco","Recon"},{"_dive_bomber","Dive Bomber"},{"_level_bomber","Level Bomber"},
    };
    static string SpecCn(string k) { string v; return k != null && SPECIALTY_CN.TryGetValue(k, out v) ? v : k; }
    static string SpecEn(string k) { string v; return k != null && SPECIALTY_EN.TryGetValue(k, out v) ? v : k; }

    // 伤害族（Arme = TDamageTypeRTTI(Family=…)）与弹药特性（TraitsToken）中英名：取值全部收录，未收录原样显示。
    static readonly Dictionary<string, string> DAMAGE_CN = new Dictionary<string, string> {
        {"DamageFamily_he","高爆"},{"DamageFamily_ap","穿甲"},{"DamageFamily_ap_missile","破甲导弹"},
        {"DamageFamily_fmballe","机枪弹"},{"DamageFamily_howz","榴弹"},{"DamageFamily_howz_bombe","航空炸弹"},
        {"DamageFamily_missile_he","高爆导弹"},{"DamageFamily_he_dca","防空高爆"},{"DamageFamily_he_autocanon","机炮高爆"},
        {"DamageFamily_roquette_ap","火箭穿甲"},{"DamageFamily_clu_sol_ap","子母穿甲弹"},{"DamageFamily_cac","近战"},
        {"DamageFamily_superhe","重型高爆"},{"DamageFamily_thermobarique","温压"},{"DamageFamily_flamme","火焰"},
        {"DamageFamily_cluster","集束"},{"DamageFamily_he_cluster","高爆集束"},{"DamageFamily_grenades_flashbang","闪光弹"},
    };
    static readonly Dictionary<string, string> DAMAGE_EN = new Dictionary<string, string> {
        {"DamageFamily_he","HE"},{"DamageFamily_ap","AP"},{"DamageFamily_ap_missile","AP missile"},
        {"DamageFamily_fmballe","MG bullet"},{"DamageFamily_howz","Howitzer HE"},{"DamageFamily_howz_bombe","Aerial bomb"},
        {"DamageFamily_missile_he","HE missile"},{"DamageFamily_he_dca","AA HE"},{"DamageFamily_he_autocanon","Autocannon HE"},
        {"DamageFamily_roquette_ap","Rocket AP"},{"DamageFamily_clu_sol_ap","AP cluster"},{"DamageFamily_cac","Close combat"},
        {"DamageFamily_superhe","Super HE"},{"DamageFamily_thermobarique","Thermobaric"},{"DamageFamily_flamme","Flame"},
        {"DamageFamily_cluster","Cluster"},{"DamageFamily_he_cluster","HE cluster"},{"DamageFamily_grenades_flashbang","Flashbang"},
    };
    static readonly Dictionary<string, string> AMMOTRAIT_CN = new Dictionary<string, string> {
        {"MOTION","行进射击"},{"HE","高爆"},{"STAT","静止射击"},{"IND","间接射击"},{"HEAT","破甲"},{"KINETIC","动能弹"},
        {"manual","手动制导"},{"CAC","近战"},{"F&F","发射后不管"},{"semiAuto","半自动"},{"cluster","集束"},{"tripod","三脚架"},
        {"RADAR","雷达制导"},{"napalm","凝固汽油"},{"autoloader","自动装填"},{"TANDEM","串联战斗部"},{"demolition","爆破"},
        {"sead","反辐射"},{"CLGP","炮射制导炮弹"},{"smoke","烟雾"},{"thermobaric","温压"},{"coax","同轴机枪"},
        {"activeprotection","主动防护"},{"F&F_boresight","发射后不管(直瞄)"},{"incendiary","燃烧"},{"flashbang","闪光弹"},{"OTA","攻顶"},
    };
    static readonly Dictionary<string, string> AMMOTRAIT_EN = new Dictionary<string, string> {
        {"MOTION","Fire on the move"},{"HE","HE"},{"STAT","Stationary fire"},{"IND","Indirect fire"},{"HEAT","HEAT"},
        {"KINETIC","Kinetic"},{"manual","Manual guidance"},{"CAC","Close combat"},{"F&F","Fire-and-forget"},
        {"semiAuto","Semi-automatic"},{"cluster","Cluster"},{"tripod","Tripod"},{"RADAR","Radar guidance"},{"napalm","Napalm"},
        {"autoloader","Autoloader"},{"TANDEM","Tandem warhead"},{"demolition","Demolition"},{"sead","SEAD"},
        {"CLGP","Cannon-launched guided projectile"},{"smoke","Smoke"},{"thermobaric","Thermobaric"},{"coax","Coaxial"},
        {"activeprotection","Active protection"},{"F&F_boresight","Fire-and-forget (boresight)"},{"incendiary","Incendiary"},
        {"flashbang","Flashbang"},{"OTA","Over-Top Attack"},
    };
    static string FamCn(string k) { string v; return k != null && DAMAGE_CN.TryGetValue(k, out v) ? v : k; }
    static string FamEn(string k) { string v; return k != null && DAMAGE_EN.TryGetValue(k, out v) ? v : k; }
    static string TraitCn(string s) {
        if (string.IsNullOrEmpty(s)) return s;
        var parts = s.Split(new[] { " / " }, StringSplitOptions.None);
        for (int i = 0; i < parts.Length; i++) { string v; if (AMMOTRAIT_CN.TryGetValue(parts[i], out v)) parts[i] = v; }
        return string.Join(" / ", parts);
    }
    static string TraitEn(string s) {
        if (string.IsNullOrEmpty(s)) return s;
        var parts = s.Split(new[] { " / " }, StringSplitOptions.None);
        for (int i = 0; i < parts.Length; i++) { string v; if (AMMOTRAIT_EN.TryGetValue(parts[i], out v)) parts[i] = v; }
        return string.Join(" / ", parts);
    }

    static List<Chg> DiffUnits(UnitInfo ou, UnitInfo nu, List<WeaponSig> oldW, List<WeaponSig> newW, Dictionary<string, string> oldTokens = null, Dictionary<string, string> newTokens = null) {
        var ch = new List<Chg>();
        Action<string, string, string> add = (zh, en, cls) => ch.Add(new Chg { Zh = zh, En = en, Cls = cls });
        Func<double, string> fmtN = (v) => v == Math.Floor(v) ? ((long)v).ToString(CultureInfo.InvariantCulture) : Math.Round(v, 2).ToString(CultureInfo.InvariantCulture);
        // 名称 / 阵营 / 国家 / 栏位（标识性变化）
        if (!string.IsNullOrEmpty(ou.NameToken) && !string.IsNullOrEmpty(nu.NameToken) && ou.NameToken != nu.NameToken) {
            string on = ou.NameToken, nn = nu.NameToken;
            if (oldTokens != null) { string t; on = oldTokens.TryGetValue(ou.NameToken, out t) ? t : ou.NameToken; }
            if (newTokens != null) { string t; nn = newTokens.TryGetValue(nu.NameToken, out t) ? t : nu.NameToken; }
            add("更名：" + on + " → " + nn, "Renamed: " + on + " → " + nn, "");
        }
        if (!string.IsNullOrEmpty(ou.Coalition) && !string.IsNullOrEmpty(nu.Coalition) && ou.Coalition != nu.Coalition)
            add("阵营：" + ou.Coalition + " → " + nu.Coalition, "Coalition: " + ou.Coalition + " → " + nu.Coalition, "");
        if (!string.IsNullOrEmpty(ou.Country) && !string.IsNullOrEmpty(nu.Country) && ou.Country != nu.Country)
            add("国家：" + CountryCN(ou.Country) + " → " + CountryCN(nu.Country), "Country: " + CountryEN(ou.Country) + " → " + CountryEN(nu.Country), "");
        if (!string.IsNullOrEmpty(ou.Factory) && !string.IsNullOrEmpty(nu.Factory) && ou.Factory != nu.Factory)
            add("栏位：" + FactoryCN(ou.Factory) + " → " + FactoryCN(nu.Factory), "Category: " + FactoryEN(ou.Factory) + " → " + FactoryEN(nu.Factory), "");
        if (ou.Price != null && nu.Price != null && ou.Price != nu.Price) {
            double op, np; string cls = (double.TryParse(nu.Price, out np) && double.TryParse(ou.Price, out op)) ? (np > op ? "bad" : "good") : "";
            add("价格：" + ou.Price + " → " + nu.Price, "Price: " + ou.Price + " → " + nu.Price, cls);
        }
        if (ou.Hp != null && nu.Hp != null && ou.Hp != nu.Hp) {
            double op, np; string cls = (double.TryParse(nu.Hp, out np) && double.TryParse(ou.Hp, out op)) ? (np < op ? "bad" : "good") : "";
            add("生命值：" + ou.Hp + " → " + nu.Hp, "HP: " + ou.Hp + " → " + nu.Hp, cls);
        }
        if (ou.Speed != null && nu.Speed != null && ou.Speed != nu.Speed) {
            double op, np; string cls = (double.TryParse(nu.Speed, out np) && double.TryParse(ou.Speed, out op)) ? (np > op ? "good" : "bad") : "";
            add("速度：" + ou.Speed + " → " + nu.Speed, "Speed: " + ou.Speed + " → " + nu.Speed, cls);
        }
        if (ou.RoadSpeed != null && nu.RoadSpeed != null && ou.RoadSpeed != nu.RoadSpeed) {
            double op, np; string cls = (double.TryParse(nu.RoadSpeed, out np) && double.TryParse(ou.RoadSpeed, out op)) ? (np > op ? "good" : "bad") : "";
            add("公路速度：" + ou.RoadSpeed + " → " + nu.RoadSpeed, "Road speed: " + ou.RoadSpeed + " → " + nu.RoadSpeed, cls);
        }
        if (ou.SupplyCapacity != null && nu.SupplyCapacity != null && ou.SupplyCapacity != nu.SupplyCapacity) {
            double op, np; string cls = (double.TryParse(nu.SupplyCapacity, out np) && double.TryParse(ou.SupplyCapacity, out op)) ? (np > op ? "good" : "bad") : "";
            add("补给容量：" + ou.SupplyCapacity + " → " + nu.SupplyCapacity, "Supply capacity: " + ou.SupplyCapacity + " → " + nu.SupplyCapacity, cls);
        }
        // ===== 新增属性对比 =====
        // 装甲（Family:Index，Index 增大=更抗打=good）
        AddArmorDiff(ch, add, ou.ArmorFront, nu.ArmorFront, "正面装甲", "Front armor");
        AddArmorDiff(ch, add, ou.ArmorSides, nu.ArmorSides, "侧面装甲", "Side armor");
        AddArmorDiff(ch, add, ou.ArmorRear, nu.ArmorRear, "尾部装甲", "Rear armor");
        AddArmorDiff(ch, add, ou.ArmorTop, nu.ArmorTop, "顶部装甲", "Top armor");
        // 爆反装甲
        if (ou.Era != null && nu.Era != null && ou.Era != nu.Era) add("爆反装甲：" + ou.Era + " → " + nu.Era, "ERA: " + ou.Era + " → " + nu.Era, nu.Era == "True" ? "good" : "bad");
        // ECM（负值干扰对方命中率：越负=对方命中越低=加强）
        if (ou.Ecm != null && nu.Ecm != null && ou.Ecm != nu.Ecm) { double op, np; string cls = (double.TryParse(nu.Ecm, out np) && double.TryParse(ou.Ecm, out op)) ? (np < op ? "good" : "bad") : ""; add("ECM：" + ou.Ecm + " → " + nu.Ecm, "ECM: " + ou.Ecm + " → " + nu.Ecm, cls); }
        // 威胁度
        if (ou.Dangerousness != null && nu.Dangerousness != null && ou.Dangerousness != nu.Dangerousness) { double op, np; string cls = (double.TryParse(nu.Dangerousness, out np) && double.TryParse(ou.Dangerousness, out op)) ? (np > op ? "bad" : "good") : ""; add("威胁度：" + ou.Dangerousness + " → " + nu.Dangerousness, "Dangerousness: " + ou.Dangerousness + " → " + nu.Dangerousness, cls); }
        // 雷达防空标签
        if (ou.AaRadar != nu.AaRadar) add(nu.AaRadar != null ? "新增雷达防空（AA_radar）标签" : "移除雷达防空（AA_radar）标签", nu.AaRadar != null ? "Added AA_radar (radar AA)" : "Removed AA_radar (radar AA)", nu.AaRadar != null ? "bad" : "good");
        // 燃料
        if (ou.FuelCapacity != null && nu.FuelCapacity != null && ou.FuelCapacity != nu.FuelCapacity) { double op, np; string cls = (double.TryParse(nu.FuelCapacity, out np) && double.TryParse(ou.FuelCapacity, out op)) ? (np > op ? "good" : "bad") : ""; add("燃料容量：" + ou.FuelCapacity + " → " + nu.FuelCapacity, "Fuel capacity: " + ou.FuelCapacity + " → " + nu.FuelCapacity, cls); }
        if (ou.FuelMoveDuration != null && nu.FuelMoveDuration != null && ou.FuelMoveDuration != nu.FuelMoveDuration) { double op, np; string cls = (double.TryParse(nu.FuelMoveDuration, out np) && double.TryParse(ou.FuelMoveDuration, out op)) ? (np > op ? "good" : "bad") : ""; add("续航时间：" + ou.FuelMoveDuration + " → " + nu.FuelMoveDuration, "Fuel duration: " + ou.FuelMoveDuration + " → " + nu.FuelMoveDuration, cls); }
        // 侦测距离（GRU→米）
        AddVisionDiff(ch, add, ou.VisionStandard, nu.VisionStandard, "侦测距离(地面)", "Vision (ground)");
        AddVisionDiff(ch, add, ou.VisionLow, nu.VisionLow, "侦测距离(直升机)", "Vision (heli)");
        AddVisionDiff(ch, add, ou.VisionHigh, nu.VisionHigh, "侦测距离(空中)", "Vision (air)");
        // 观测能力
        AddVisionDiff(ch, add, ou.OpticStandard, nu.OpticStandard, "观测(地面)", "Optical (ground)");
        AddVisionDiff(ch, add, ou.OpticLow, nu.OpticLow, "观测(直升机)", "Optical (heli)");
        AddVisionDiff(ch, add, ou.OpticHigh, nu.OpticHigh, "观测(空中)", "Optical (air)");
        AddVisionDiff(ch, add, ou.OpticAntiRadar, nu.OpticAntiRadar, "观测(反辐射)", "Optical (anti-radar)");
        // 隐蔽加成
        if (ou.Concealment != null && nu.Concealment != null && ou.Concealment != nu.Concealment) { double op, np; string cls = (double.TryParse(nu.Concealment, out np) && double.TryParse(ou.Concealment, out op)) ? (np > op ? "good" : "bad") : ""; add("隐蔽加成：" + ou.Concealment + " → " + nu.Concealment, "Concealment: " + ou.Concealment + " → " + nu.Concealment, cls); }
        // 火炮架设/收起（时间增长=bad）
        if (ou.DeployTime != null && nu.DeployTime != null && ou.DeployTime != nu.DeployTime) { double op, np; string cls = (double.TryParse(nu.DeployTime, out np) && double.TryParse(ou.DeployTime, out op)) ? (np > op ? "bad" : "good") : ""; add("架设时间：" + ou.DeployTime + " → " + nu.DeployTime, "Deploy time: " + ou.DeployTime + " → " + nu.DeployTime, cls); }
        if (ou.PackTime != null && nu.PackTime != null && ou.PackTime != nu.PackTime) { double op, np; string cls = (double.TryParse(nu.PackTime, out np) && double.TryParse(ou.PackTime, out op)) ? (np > op ? "bad" : "good") : ""; add("收起时间：" + ou.PackTime + " → " + nu.PackTime, "Pack time: " + ou.PackTime + " → " + nu.PackTime, cls); }
        // 固定翼：高度/速度/回转半径
        if (ou.AltGRU != null && nu.AltGRU != null && ou.AltGRU != nu.AltGRU) { double op, np; string cls = (double.TryParse(nu.AltGRU, out np) && double.TryParse(ou.AltGRU, out op)) ? (np > op ? "bad" : "good") : ""; add("飞行高度：" + ou.AltGRU + " → " + nu.AltGRU, "Altitude: " + ou.AltGRU + " → " + nu.AltGRU, cls); }
        if (ou.PlaneSpeed != null && nu.PlaneSpeed != null && ou.PlaneSpeed != nu.PlaneSpeed) { double op, np; string cls = (double.TryParse(nu.PlaneSpeed, out np) && double.TryParse(ou.PlaneSpeed, out op)) ? (np > op ? "good" : "bad") : ""; add("飞行速度：" + ou.PlaneSpeed + " → " + nu.PlaneSpeed, "Speed: " + ou.PlaneSpeed + " → " + nu.PlaneSpeed, cls); }
        if (ou.AgilityGRU != null && nu.AgilityGRU != null && ou.AgilityGRU != nu.AgilityGRU) { double op, np; string cls = (double.TryParse(nu.AgilityGRU, out np) && double.TryParse(ou.AgilityGRU, out op)) ? (np < op ? "good" : "bad") : ""; add("回转半径：" + ou.AgilityGRU + " → " + nu.AgilityGRU, "Agility radius: " + ou.AgilityGRU + " → " + nu.AgilityGRU, cls); }
        // 直升机：飞行高度/低飞高度
        if (ou.FlyAltGRU != null && nu.FlyAltGRU != null && ou.FlyAltGRU != nu.FlyAltGRU) { double op, np; string cls = (double.TryParse(nu.FlyAltGRU, out np) && double.TryParse(ou.FlyAltGRU, out op)) ? (np > op ? "bad" : "good") : ""; add("直升机飞行高度：" + ou.FlyAltGRU + " → " + nu.FlyAltGRU, "Flying altitude: " + ou.FlyAltGRU + " → " + nu.FlyAltGRU, cls); }
        if (ou.NearGroundAltGRU != null && nu.NearGroundAltGRU != null && ou.NearGroundAltGRU != nu.NearGroundAltGRU) { double op, np; string cls = (double.TryParse(nu.NearGroundAltGRU, out np) && double.TryParse(ou.NearGroundAltGRU, out op)) ? (np > op ? "bad" : "good") : ""; add("低飞高度：" + ou.NearGroundAltGRU + " → " + nu.NearGroundAltGRU, "Low-altitude: " + ou.NearGroundAltGRU + " → " + nu.NearGroundAltGRU, cls); }
        // 投弹方式（仅飞机）
        if (!string.IsNullOrEmpty(ou.BombMode) && !string.IsNullOrEmpty(nu.BombMode) && ou.BombMode != nu.BombMode) {
            Func<string, string> bz = (v) => v == "dive" ? "俯冲投弹" : (v == "level" ? "平飞投弹" : "—");
            Func<string, string> be = (v) => v == "dive" ? "Dive bombing" : (v == "level" ? "Level bombing" : "—");
            add("投弹方式：" + bz(ou.BombMode) + " → " + bz(nu.BombMode), "Bombing: " + be(ou.BombMode) + " → " + be(nu.BombMode), "");
        }
        // 专长 / 老练度包 / Cap 能力
        {
            var oldSet = new HashSet<string>(ou.Specialties); var newSet = new HashSet<string>(nu.Specialties);
            var added = new List<string>(); var removed = new List<string>();
            foreach (var x in nu.Specialties) if (!oldSet.Contains(x) && !added.Contains(x)) added.Add(x);
            foreach (var x in ou.Specialties) if (!newSet.Contains(x) && !removed.Contains(x)) removed.Add(x);
            if (added.Count > 0) add("新增专长：" + string.Join("、", added.ConvertAll(SpecCn).ToArray()), "Specialties added: " + string.Join(", ", added.ConvertAll(SpecEn).ToArray()), "good");
            if (removed.Count > 0) add("移除专长：" + string.Join("、", removed.ConvertAll(SpecCn).ToArray()), "Specialties removed: " + string.Join(", ", removed.ConvertAll(SpecEn).ToArray()), "bad");
        }
        if (ou.XpPack != null && nu.XpPack != null && ou.XpPack != nu.XpPack)
            add("老练度包：" + ou.XpPack + " → " + nu.XpPack, "XP pack: " + ou.XpPack + " → " + nu.XpPack, "");
        var oldMap = new Dictionary<string, WeaponSig>();
        var newMap = new Dictionary<string, WeaponSig>();
        foreach (var w in oldW) oldMap[w.Ammo] = w;
        foreach (var w in newW) newMap[w.Ammo] = w;
        foreach (var kv in newMap) {
            WeaponSig ow;
            if (!oldMap.TryGetValue(kv.Key, out ow)) { add("新增武器：" + kv.Key, "New weapon: " + kv.Key, "good"); continue; }
            var nw = kv.Value;
            // 同一弹药的多项改动合并为一条，用"，"/", " 分隔
            var partsZh = new List<string>();
            var partsEn = new List<string>();
            var clsList = new List<string>();
            if (ow.Salvo != null && nw.Salvo != null && ow.Salvo != nw.Salvo) {
                partsZh.Add("Salves 弹药基数：" + ow.Salvo.Value + " → " + nw.Salvo.Value);
                partsEn.Add("Salves: " + ow.Salvo.Value + " → " + nw.Salvo.Value);
                clsList.Add(nw.Salvo > ow.Salvo ? "good" : "bad");
            }
            for (int i = 0; i < PLABEL.Length; i++) {
                double ov, nv;
                bool hasO = ow.Params.TryGetValue(PLABEL[i], out ov);
                bool hasN = nw.Params.TryGetValue(PLABEL[i], out nv);
                if (!hasO || !hasN || ov == nv) continue;
                if (PLABEL[i] == "msdStress") { // StressOnMiss 以 1/2/3 编码存储，展示转回 low/mid/high
                    partsZh.Add(PLABEL_CN[i] + "：" + StressSuffix(ov) + " → " + StressSuffix(nv));
                    partsEn.Add(PLABEL_EN[i] + ": " + StressSuffix(ov) + " → " + StressSuffix(nv));
                    clsList.Add("");
                    continue;
                }
                partsZh.Add(PLABEL_CN[i] + "：" + Fmt(PLABEL[i], ov) + " → " + Fmt(PLABEL[i], nv));
                partsEn.Add(PLABEL_EN[i] + ": " + Fmt(PLABEL[i], ov) + " → " + Fmt(PLABEL[i], nv));
                clsList.Add(ParamCls(PLABEL[i], ov, nv));
            }
            if (ow.Caliber != nw.Caliber) { partsZh.Add("口径：" + (ow.Caliber ?? "—") + " → " + (nw.Caliber ?? "—")); partsEn.Add("Caliber: " + (ow.Caliber ?? "—") + " → " + (nw.Caliber ?? "—")); }
            if (ow.Type != nw.Type) { partsZh.Add("类型：" + (ow.Type ?? "—") + " → " + (nw.Type ?? "—")); partsEn.Add("Type: " + (ow.Type ?? "—") + " → " + (nw.Type ?? "—")); }
            if (ow.Traits != nw.Traits) { partsZh.Add("特性：" + (TraitCn(ow.Traits) ?? "—") + " → " + (TraitCn(nw.Traits) ?? "—")); partsEn.Add("Traits: " + (TraitEn(ow.Traits) ?? "—") + " → " + (TraitEn(nw.Traits) ?? "—")); }
            // 武器数量 / 单发弹药显示数 / 总备弹
            if (ow.Nb != nw.Nb) {
                partsZh.Add("武器数量：" + ow.Nb + " → " + nw.Nb); partsEn.Add("Weapon count: " + ow.Nb + " → " + nw.Nb);
                clsList.Add(nw.Nb > ow.Nb ? "good" : "bad");
            }
            if (ow.Affichage != null && nw.Affichage != null && ow.Affichage != nw.Affichage) {
                partsZh.Add("单发弹药显示数：" + fmtN(ow.Affichage.Value) + " → " + fmtN(nw.Affichage.Value));
                partsEn.Add("Ammo shown per salvo: " + fmtN(ow.Affichage.Value) + " → " + fmtN(nw.Affichage.Value));
                clsList.Add(nw.Affichage > ow.Affichage ? "good" : "bad");
            }
            if (ow.TotalAmmo != null && nw.TotalAmmo != null && ow.TotalAmmo != nw.TotalAmmo) {
                partsZh.Add("总备弹：" + fmtN(ow.TotalAmmo.Value) + " → " + fmtN(nw.TotalAmmo.Value));
                partsEn.Add("Total ammo: " + fmtN(ow.TotalAmmo.Value) + " → " + fmtN(nw.TotalAmmo.Value));
                clsList.Add(nw.TotalAmmo > ow.TotalAmmo ? "good" : "bad");
            }
            // 伤害族 / 基础穿深 / 穿深衰减表 / 穿深
            if (ow.ArmeFam != null && nw.ArmeFam != null && ow.ArmeFam != nw.ArmeFam) { partsZh.Add("伤害族：" + FamCn(ow.ArmeFam) + " → " + FamCn(nw.ArmeFam)); partsEn.Add("Damage family: " + FamEn(ow.ArmeFam) + " → " + FamEn(nw.ArmeFam)); }
            if (ow.ArmeIndex != nw.ArmeIndex) {
                partsZh.Add("基础穿深：" + ow.ArmeIndex + " → " + nw.ArmeIndex); partsEn.Add("Base penetration: " + ow.ArmeIndex + " → " + nw.ArmeIndex);
                clsList.Add(nw.ArmeIndex > ow.ArmeIndex ? "good" : "bad");
            }
            if (ow.DecayRef != null && nw.DecayRef != null && ow.DecayRef != nw.DecayRef) { partsZh.Add("穿深衰减表：" + ow.DecayRef + " → " + nw.DecayRef); partsEn.Add("Penetration decay table: " + ow.DecayRef + " → " + nw.DecayRef); }
            if (ow.Penetration != null && nw.Penetration != null && ow.Penetration != nw.Penetration) {
                partsZh.Add("穿深：" + fmtN(ow.Penetration.Value) + " → " + fmtN(nw.Penetration.Value));
                partsEn.Add("Penetration: " + fmtN(ow.Penetration.Value) + " → " + fmtN(nw.Penetration.Value));
                clsList.Add(nw.Penetration > ow.Penetration ? "good" : "bad");
            }
            // 压制伤害溅射 / 最大最小开火距离散布
            if (ow.SplashSupp != null && nw.SplashSupp != null && ow.SplashSupp != nw.SplashSupp) {
                partsZh.Add("压制伤害溅射 米：" + fmtN(ow.SplashSupp.Value) + " → " + fmtN(nw.SplashSupp.Value));
                partsEn.Add("Suppression splash m: " + fmtN(ow.SplashSupp.Value) + " → " + fmtN(nw.SplashSupp.Value));
                clsList.Add(nw.SplashSupp > ow.SplashSupp ? "good" : "bad");
            }
            if (ow.DispMax != null && nw.DispMax != null && ow.DispMax != nw.DispMax) {
                partsZh.Add("最大开火距离散布 米：" + fmtN(ow.DispMax.Value) + " → " + fmtN(nw.DispMax.Value));
                partsEn.Add("Dispersion (max) m: " + fmtN(ow.DispMax.Value) + " → " + fmtN(nw.DispMax.Value));
                clsList.Add(nw.DispMax < ow.DispMax ? "good" : "bad");
            }
            if (ow.DispMin != null && nw.DispMin != null && ow.DispMin != nw.DispMin) {
                partsZh.Add("最小开火距离散布 米：" + fmtN(ow.DispMin.Value) + " → " + fmtN(nw.DispMin.Value));
                partsEn.Add("Dispersion (min) m: " + fmtN(ow.DispMin.Value) + " → " + fmtN(nw.DispMin.Value));
                clsList.Add(nw.DispMin < ow.DispMin ? "good" : "bad");
            }
            if (partsZh.Count > 0) {
                int goods = 0, bads = 0;
                foreach (var c in clsList) { if (c == "good") goods++; else if (c == "bad") bads++; }
                string cls = goods == bads ? "" : (goods > bads ? "good" : "bad");
                add("<b>" + kv.Key + "</b>：" + string.Join("，", partsZh.ToArray()), "<b>" + kv.Key + "</b>: " + string.Join(", ", partsEn.ToArray()), cls);
            }
        }
        foreach (var kv in oldMap) if (!newMap.ContainsKey(kv.Key)) add("移除武器：" + kv.Key, "Removed weapon: " + kv.Key, "bad");
        return ch;
    }
    // 装甲对比：Index 增大=good
    static void AddArmorDiff(List<Chg> ch, Action<string, string, string> add, string ov, string nv, string zh, string en) {
        if (ov == null || nv == null || ov == nv) return;
        int oi = 0, ni = 0;
        var os = ov.Split(':'); var ns = nv.Split(':');
        int.TryParse(os.Length > 1 ? os[1] : "0", out oi);
        int.TryParse(ns.Length > 1 ? ns[1] : "0", out ni);
        add(zh + "：" + ov + " → " + nv, en + ": " + ov + " → " + nv, ni > oi ? "good" : "bad");
    }
    // 侦测/观测对比：GRU→米显示，增大=good
    static void AddVisionDiff(List<Chg> ch, Action<string, string, string> add, string ov, string nv, string zh, string en) {
        if (ov == null || nv == null || ov == nv) return;
        double op, np; string cls = (double.TryParse(nv, out np) && double.TryParse(ov, out op)) ? (np > op ? "good" : "bad") : "";
        add(zh + "：" + FmtM(ov) + " → " + FmtM(nv), en + ": " + FmtM(ov) + " → " + FmtM(nv), cls);
    }
    static string FmtM(string v) {
        double d; return double.TryParse(v, out d) ? Math.Round(d).ToString() : v;
    }
    static string Fmt(string k, double v) {
        if (k.Contains("Range") || k.Contains("Splash")) return Math.Round(v).ToString();
        if (k == "TimeBetweenTwoShots" || k == "TimeBetweenTwoSalvos") return v.ToString("0.##", CultureInfo.InvariantCulture);
        return v.ToString(CultureInfo.InvariantCulture);
    }
    // 新单位/新加入师团单位的"基础档案"。rule 为该师团编制规则（有则补 卡数/基础数量/数量曲线/运输载具）；
    // nameOf 用于把运输载具的 Unit_xxx 解析成显示名（缺省则用 id）。
    static List<Chg> UnitSummary(UnitInfo u, List<WeaponSig> weapons, DivRule rule = null, Func<string, string> nameOf = null) {
        var s = new List<Chg>();
        if (!string.IsNullOrEmpty(u.Price)) s.Add(new Chg { Zh = "价格：" + u.Price, En = "Price: " + u.Price });
        if (!string.IsNullOrEmpty(u.Hp)) s.Add(new Chg { Zh = "生命值：" + u.Hp, En = "HP: " + u.Hp });
        if (!string.IsNullOrEmpty(u.Speed)) s.Add(new Chg { Zh = "速度：" + u.Speed + " km/h", En = "Speed: " + u.Speed + " km/h" });
        if (weapons != null) {
            var names = new List<string>();
            foreach (var w in weapons) if (!string.IsNullOrEmpty(w.Ammo)) names.Add(w.Ammo);
            if (names.Count > 0) s.Add(new Chg { Zh = "武器：" + string.Join("、", names), En = "Weapons: " + string.Join(", ", names) });
        }
        // 专长（单位级数据，任何新单位都能列）
        var specs = new List<string>();
        foreach (var sp in u.Specialties) if (!specs.Contains(sp)) specs.Add(sp);
        if (specs.Count > 0) s.Add(new Chg { Zh = "专长：" + string.Join("、", specs.ConvertAll(SpecCn).ToArray()), En = "Specialties: " + string.Join(", ", specs.ConvertAll(SpecEn).ToArray()) });
        // 编制数据（仅"新加入某师团"时才有 rule）
        if (rule != null) {
            if (rule.MaxPack != null) s.Add(new Chg { Zh = "卡数：" + rule.MaxPack, En = "Cards: " + rule.MaxPack });
            if (rule.NumInPack != null) s.Add(new Chg { Zh = "基础数量：" + rule.NumInPack, En = "Base availability: " + rule.NumInPack });
            var cv = PackCurve(rule);
            if (!string.IsNullOrEmpty(cv)) s.Add(new Chg { Zh = "数量曲线：" + cv, En = "Vet curve: " + cv });
            if (rule.Transports != null && rule.Transports.Count > 0) {
                Func<string, string> nm = nameOf ?? (t => t);
                s.Add(new Chg { Zh = "运输载具：" + string.Join("、", rule.Transports.ConvertAll(t => nm(t)).ToArray()), En = "Transports: " + string.Join(", ", rule.Transports.ConvertAll(t => nm(t)).ToArray()) });
            }
        }
        return s;
    }
    static string ChgHtml(Chg c, string extraCls) {
        var cls = (!string.IsNullOrEmpty(c.Cls) ? " chg-" + c.Cls : "") + (extraCls ?? "");
        var zh = c.Zh ?? "";
        var en = c.En ?? zh;
        return "<div class=\"chg" + cls + "\"><span class=\"t-zh\">" + zh + "</span><span class=\"t-en\">" + en + "</span></div>";
    }

    // 卡槽成本矩阵：每师每栏位的「卡槽 → 行动点数」数组
    //   (Factory/Art, [1, 1, 2, 3, 3, 3])  →  Art 的第 1~6 张卡分别要 1/1/2/3/3/3 点
    // 块边界用「下一个 MatrixCostName_」，简单且够用。
    static Dictionary<string, Dictionary<string, int[]>> ParseCostMatrix(string text) {
        var outMap = new Dictionary<string, Dictionary<string, int[]>>();
        var marks = new List<KeyValuePair<string, int>>();
        foreach (Match m in Regex.Matches(text, @"MatrixCostName_(\w+) is MAP")) marks.Add(new KeyValuePair<string, int>(m.Groups[1].Value, m.Index + m.Length));
        for (int i = 0; i < marks.Count; i++) {
            int from = marks[i].Value;
            int to = i + 1 < marks.Count ? text.IndexOf("MatrixCostName_", from) : text.Length;
            if (to < 0 || to < from) to = text.Length;
            var body = text.Substring(from, to - from);
            var fac = new Dictionary<string, int[]>();
            foreach (Match f in Regex.Matches(body, @"\(\s*Factory/(\w+)\s*,\s*\[([^\]]*)\]\s*\)")) {
                var nums = new List<int>();
                foreach (Match n in Regex.Matches(f.Groups[2].Value, @"-?\d+")) nums.Add(int.Parse(n.Value));
                fac[f.Groups[1].Value] = nums.ToArray();
            }
            outMap[marks[i].Key] = fac;
        }
        return outMap;
    }
    // 卡槽费用数组 → HTML（逐格着色，而不是整行变色）
    //   old=true ：只有「被移除的尾部格子」标红（卡槽没了 = 变差）
    //   old=false：降价/新增卡槽 → 绿；涨价 → 红
    static string CostSideHtml(int[] arr, int[] other, bool old) {
        if (arr == null) return "—";
        int m = other == null ? 0 : other.Length;
        var sb = new StringBuilder();
        for (int i = 0; i < arr.Length; i++) {
            if (i > 0) sb.Append('/');
            string cls = null;
            if (old) {
                if (i >= m) cls = "cost-up";
            } else {
                if (i >= m) cls = "cost-down";
                else if (arr[i] > other[i]) cls = "cost-up";
                else if (arr[i] < other[i]) cls = "cost-down";
            }
            if (cls != null) sb.Append("<span class=\"").Append(cls).Append("\">").Append(arr[i]).Append("</span>");
            else sb.Append(arr[i]);
        }
        return sb.ToString();
    }
    // 卡槽费用差异：逐栏位比较，返回 栏位 → Chg[]（无变化不返回）
    static Dictionary<string, List<Chg>> DiffDivCost(Dictionary<string, int[]> od, Dictionary<string, int[]> nd) {
        var outMap = new Dictionary<string, List<Chg>>();
        var facs = new List<string>();
        if (od != null) foreach (var k in od.Keys) if (!facs.Contains(k)) facs.Add(k);
        if (nd != null) foreach (var k in nd.Keys) if (!facs.Contains(k)) facs.Add(k);
        foreach (var f in facs) {
            int[] a = null, b = null;
            if (od != null) od.TryGetValue(f, out a);
            if (nd != null) nd.TryGetValue(f, out b);
            if (a == null && b == null) continue;
            string pa = a == null ? "—" : string.Join("/", Array.ConvertAll(a, x => x.ToString()));
            string pb = b == null ? "—" : string.Join("/", Array.ConvertAll(b, x => x.ToString()));
            if (pa == pb) continue;
            string oldHtml = CostSideHtml(a, b, true);
            string newHtml = CostSideHtml(b, a, false);
            outMap[f] = new List<Chg> { new Chg { Zh = "卡槽费用：" + oldHtml + " → " + newHtml, En = "AP Cost: " + oldHtml + " → " + newHtml, Cls = "" } };
        }
        return outMap;
    }

    // ---------- 主入口 ----------
    public class NoteResult {
        public Dictionary<string, UnitChange> UnitChanges = new Dictionary<string, UnitChange>();
        public Dictionary<string, List<UnitChange>> DivChanges = new Dictionary<string, List<UnitChange>>();
        // 师团 → 栏位 → 卡槽费用变动（只含有变化的）
        public Dictionary<string, Dictionary<string, List<Chg>>> DivCostChanges = new Dictionary<string, Dictionary<string, List<Chg>>>();
        // 原始卡槽费用矩阵（仅变化师团），供结构化 JSON/缓存使用；List<Chg> 仅保留旧 HTML 文本
        public Dictionary<string, Dictionary<string, int[]>> DivCostOld = new Dictionary<string, Dictionary<string, int[]>>();
        public Dictionary<string, Dictionary<string, int[]>> DivCostNew = new Dictionary<string, Dictionary<string, int[]>>();
        public HashSet<string> DivAdded = new HashSet<string>();
        public HashSet<string> DivRemoved = new HashSet<string>();
        // 正式模式下被隐藏的未发布师团（开发者模式为空）：供 TLDR 归因时跳过它们
        public HashSet<string> HiddenDivs = new HashSet<string>();
        public Dictionary<string, string> DivEn = new Dictionary<string, string>();
        // 有描述符但 UNITS.csv 取不到文本的师团：不参与英文名模糊匹配（见 Compare）
        public HashSet<string> DivEnMissing = new HashSet<string>();
        public int StatDivs, StatUnits, StatChanges;
        // TLDR 辅助：unitId -> 所属 DLC 的空格分隔集合（用于省流版 DLC 过滤）
        // 省流版归属只按【旧版已有师团】算（新师会拉入大量老单位/老弹药，使老改动“沾上”新 DLC）
        public Dictionary<string, string> UnitDlc = new Dictionary<string, string>();
        public Dictionary<string, string> UnitDlcOld = new Dictionary<string, string>();
        // TLDR 辅助：新版师团 -> 单位列表（用于甄别“只属于新师”的新增单位）
        public Dictionary<string, List<string>> NewDivUnits = new Dictionary<string, List<string>>();
        // TLDR 辅助：新旧版师团全集（新师 = NewDivisions − OldDivisions；师级 DivAdded 可能因
        // 新师已带整编 roster 而缺席，故需在此直接判定“新师”）
        public List<string> OldDivisions = new List<string>();
        public List<string> NewDivisions = new List<string>();
    }

    public static NoteResult Compare(string oldDir, string newDir, out string html, bool devMode = false,
        Dictionary<string, string> oldTokensOverride = null, Dictionary<string, string> newTokensOverride = null, bool renderHtml = true) {
        EnsureVisibilityPolicyReady(devMode);
        Dictionary<string, string> oldTokens, newTokens, calOld, typOld, traOld, calNew, typNew, traNew;
        var Vold = LoadVersion(oldDir, out oldTokens, out calOld, out typOld, out traOld, oldTokensOverride);
        var Vnew = LoadVersion(newDir, out newTokens, out calNew, out typNew, out traNew, newTokensOverride);
        if (oldTokensOverride != null) oldTokens = oldTokensOverride;
        if (newTokensOverride != null) newTokens = newTokensOverride;
        // 单位 id → 显示名：每侧用自己的 token 表（测试服/未发布 DLC 的单位名只存在于那一侧的 UNITS.csv）
        Func<string, string> NameOfUnit = delegate (string uid) {
            UnitInfo uu;
            if (uid == null) return "";
            if (Vnew.Units.TryGetValue(uid, out uu) && uu != null) return uu.Display(newTokens);
            if (Vold.Units.TryGetValue(uid, out uu) && uu != null) return uu.Display(oldTokens);
            return uid;
        };

        var result = new NoteResult();
        foreach (var kv in Vnew.DivEn) result.DivEn[kv.Key] = kv.Value;
        foreach (var kv in Vold.DivEn) if (!result.DivEn.ContainsKey(kv.Key)) result.DivEn[kv.Key] = kv.Value;
        // 有描述符但取不到文本的师团（未发布 DLC 常见）：不参与下面的模糊匹配，
        // 否则 US_26th 会以编辑距离 1 套用 US_24th 的英文名，报告里出现张冠李戴
        foreach (var k in Vnew.DivEnMissing) result.DivEnMissing.Add(k);
        foreach (var k in Vold.DivEnMissing) result.DivEnMissing.Add(k);
        // divEn key 来自 Divisions.ndf 块名（如 TerrKdo），而师团卡片 key 是矩阵名（如 TerrKo），做归一化映射
        {
            var rawDivEn = new Dictionary<string, string>(result.DivEn);
            var divKeys = new List<string>();
            foreach (var d in Vnew.Divisions) if (!divKeys.Contains(d)) divKeys.Add(d);
            foreach (var d in Vold.Divisions) if (!divKeys.Contains(d)) divKeys.Add(d);
            foreach (var dk in divKeys) {
                if (result.DivEn.ContainsKey(dk)) continue;
                if (result.DivEnMissing.Contains(dk)) continue;   // 只是缺文本，别拿别的师团名字来顶
                string dn = NormDiv(dk);
                string bestK = null; string bestV = null; int bestD = 999;
                foreach (var kv2 in rawDivEn) {
                    int d = EditDist(NormDiv(kv2.Key), dn);
                    if (d < bestD) { bestD = d; bestK = kv2.Key; bestV = kv2.Value; }
                }
                if (bestK != null && bestD <= 2) result.DivEn[dk] = bestV;
            }
        }
        // 正式模式（非开发者模式）下，采用「公开师团白名单 + 默认拒绝」策略：
        // 不依赖外部 unreleased-dlc.txt；凡不在内置已发布白名单内的师团一律归入 hiddenDivs，
        // 连同其专属单位、运输载具及隐藏专属国家孤立单位一并剔除，彻底杜绝未发布内容泄漏。
        var hiddenDivs = new HashSet<string>(StringComparer.Ordinal);
        if (!devMode) {
            foreach (var d in Vnew.Divisions) if (!IsReleasedDivision(d)) hiddenDivs.Add(d);
            foreach (var d in Vold.Divisions) if (!IsReleasedDivision(d)) hiddenDivs.Add(d);
            foreach (var kv in UNRELEASED_DIV) if (!IsReleasedDivision(kv.Key)) hiddenDivs.Add(kv.Key);
        }
        if (hiddenDivs.Count > 0) Console.WriteLine("正式模式：隐藏 " + hiddenDivs.Count + " 个未发布师团（开发者模式不受影响）");
        result.HiddenDivs = hiddenDivs;
        // 只出现在未发布师团里、且已发布师团中一个都没有的单位 → 正式模式整条不显示
        // 同时纳入隐藏师团的运输载具（AvailableTransportList）及动态推导的隐藏专属国家孤立单位，
        // 确保未发布 DLC 单位不会通过全局单位表、武器表或摘要泄漏。
        var hiddenOnlyUnits = new HashSet<string>();
        if (hiddenDivs.Count > 0) {
            var vis = new HashSet<string>(); var hid = new HashSet<string>();
            var visCountries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var hidCountries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<VersionData> collectSide = delegate (VersionData vd) {
                foreach (var div in vd.Divisions) {
                    string dc = DivCountry(div);
                    if (!string.IsNullOrEmpty(dc)) { if (hiddenDivs.Contains(div)) hidCountries.Add(dc); else visCountries.Add(dc); }
                }
                foreach (var kv in vd.DivUnits) {
                    bool isHid = hiddenDivs.Contains(kv.Key);
                    foreach (var u in kv.Value) {
                        if (isHid) hid.Add(u); else vis.Add(u);
                        UnitInfo ui;
                        if (vd.Units.TryGetValue(u, out ui) && ui != null && !string.IsNullOrEmpty(ui.Country)) {
                            if (isHid) hidCountries.Add(ui.Country); else visCountries.Add(ui.Country);
                        }
                    }
                }
                foreach (var kv in vd.DivRules) {
                    bool isHid = hiddenDivs.Contains(kv.Key);
                    if (kv.Value == null) continue;
                    foreach (var rule in kv.Value.Values) {
                        if (rule == null || rule.Transports == null) continue;
                        foreach (var t in rule.Transports) {
                            if (isHid) hid.Add(t); else vis.Add(t);
                            UnitInfo ui;
                            if (vd.Units.TryGetValue(t, out ui) && ui != null && !string.IsNullOrEmpty(ui.Country)) {
                                if (isHid) hidCountries.Add(ui.Country); else visCountries.Add(ui.Country);
                            }
                        }
                    }
                }
            };
            collectSide(Vnew);
            collectSide(Vold);
            var hiddenOnlyCountries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in hidCountries) if (!visCountries.Contains(c)) hiddenOnlyCountries.Add(c);
            foreach (var u in hid) if (!vis.Contains(u)) hiddenOnlyUnits.Add(u);
            if (hiddenOnlyCountries.Count > 0) {
                foreach (var kv in Vnew.Units) if (!vis.Contains(kv.Key) && kv.Value != null && !string.IsNullOrEmpty(kv.Value.Country) && hiddenOnlyCountries.Contains(kv.Value.Country)) hiddenOnlyUnits.Add(kv.Key);
                foreach (var kv in Vold.Units) if (!vis.Contains(kv.Key) && kv.Value != null && !string.IsNullOrEmpty(kv.Value.Country) && hiddenOnlyCountries.Contains(kv.Value.Country)) hiddenOnlyUnits.Add(kv.Key);
            }
            foreach (var hd in hiddenDivs) {
                result.DivEn.Remove(hd);
                result.DivEnMissing.Remove(hd);
            }
        }
        // 开发中占位单位（_DEPREC）不计入任何视角
        foreach (var kv in Vnew.Units) {
            string disp = kv.Value.Display(newTokens);
            if (disp != null && (disp.StartsWith("_DEPREC") || kv.Key.StartsWith("_DEPREC"))) continue;
            if (hiddenOnlyUnits.Contains(kv.Key)) continue;
            UnitInfo ou;
            if (!Vold.Units.TryGetValue(kv.Key, out ou)) {
                List<WeaponSig> wnw; Vnew.Weapons.TryGetValue(kv.Key, out wnw);
                result.UnitChanges[kv.Key] = new UnitChange { Id = kv.Key, Display = disp, Country = kv.Value.Country, Coalition = kv.Value.Coalition, Factory = kv.Value.Factory, Added = true, Summary = UnitSummary(kv.Value, wnw ?? new List<WeaponSig>()) };
                continue;
            }
            List<WeaponSig> ow, nw;
            Vold.Weapons.TryGetValue(kv.Key, out ow); Vnew.Weapons.TryGetValue(kv.Key, out nw);
            var ch = DiffUnits(ou, kv.Value, ow ?? new List<WeaponSig>(), nw ?? new List<WeaponSig>(), oldTokens, newTokens);
            if (ch.Count > 0) result.UnitChanges[kv.Key] = new UnitChange { Id = kv.Key, Display = disp, Country = kv.Value.Country, Coalition = kv.Value.Coalition, Factory = kv.Value.Factory, Changes = ch };
        }
        foreach (var kv in Vold.Units) {
            string disp = kv.Value.Display(oldTokens);
            if (disp != null && (disp.StartsWith("_DEPREC") || kv.Key.StartsWith("_DEPREC"))) continue;
            if (hiddenOnlyUnits.Contains(kv.Key)) continue;
            if (!Vnew.Units.ContainsKey(kv.Key)) result.UnitChanges[kv.Key] = new UnitChange { Id = kv.Key, Display = disp, Country = kv.Value.Country, Coalition = kv.Value.Coalition, Factory = kv.Value.Factory, Removed = true };
        }
        // 师级
        foreach (var div in Vnew.Divisions) {
            if (hiddenDivs.Contains(div)) continue;   // 正式模式：未发布师团整师不出现
            List<string> oldUnits; Vold.DivUnits.TryGetValue(div, out oldUnits); if (oldUnits == null) oldUnits = new List<string>();
            List<string> newUnits; Vnew.DivUnits.TryGetValue(div, out newUnits); if (newUnits == null) newUnits = new List<string>();
            Dictionary<string, DivRule> oldRules; Vold.DivRules.TryGetValue(div, out oldRules); if (oldRules == null) oldRules = new Dictionary<string, DivRule>();
            Dictionary<string, DivRule> newRules; Vnew.DivRules.TryGetValue(div, out newRules); if (newRules == null) newRules = new Dictionary<string, DivRule>();
            var affected = new List<UnitChange>();
            foreach (var uid in newUnits) {
                UnitChange uc; var has = result.UnitChanges.TryGetValue(uid, out uc);
                UnitInfo nu; Vnew.Units.TryGetValue(uid, out nu);
                var changes = new List<Chg>();
                if (has) changes.AddRange(uc.Changes);
                DivRule od, nd;
                var ruleChanges = DiffDivRule(oldRules.TryGetValue(uid, out od) ? od : null, newRules.TryGetValue(uid, out nd) ? nd : null, NameOfUnit);
                // 该单位在本师"算新增"（游戏级新单位，或旧单位新进本师）：基础档案按**本师**的编制规则重算，
                // 这样 卡数/基础数量/数量曲线/运输载具 是这一师的真实值（同一新单位在不同师可能不同）
                bool isNewHere = (has && uc.Added) || !oldUnits.Contains(uid);
                DivRule nr; newRules.TryGetValue(uid, out nr);
                List<WeaponSig> wnn; Vnew.Weapons.TryGetValue(uid, out wnn);
                List<Chg> sumHere = (isNewHere && nu != null) ? UnitSummary(nu, wnn ?? new List<WeaponSig>(), nr, NameOfUnit) : new List<Chg>();
                if (changes.Count > 0 || ruleChanges.Count > 0) {
                    affected.Add(new UnitChange { Id = uid, Display = has ? uc.Display : (nu == null ? uid : nu.Display(newTokens)), Country = has ? uc.Country : (nu == null ? null : nu.Country), Factory = nu == null ? null : nu.Factory, Added = has && uc.Added, Changes = changes, RuleChanges = ruleChanges, Summary = sumHere });
                } else if (isNewHere) {
                    // 老单位新进师团：附带基础档案（价格/生命/速度/武器/专长 + 该师的卡数/基础数量/数量曲线/运输载具）
                    affected.Add(new UnitChange { Id = uid, Display = nu == null ? uid : nu.Display(newTokens), Country = nu == null ? null : nu.Country, Factory = nu == null ? null : nu.Factory, AddedToDiv = true, Summary = sumHere });
                }
            }
            foreach (var uid in oldUnits) {
                if (!newUnits.Contains(uid)) {
                    UnitInfo ou; Vold.Units.TryGetValue(uid, out ou);
                    affected.Add(new UnitChange { Id = uid, Display = ou == null ? uid : ou.Display(oldTokens), Country = ou == null ? null : ou.Country, RemovedFromDiv = true });
                }
            }
            // ── 运输单位：本师每个编制单位「可搭载」的载具，也视为该师的一部分 ──
            // 来源：DivisionRules.ndf 每条 TDeckUniteRule 的 AvailableTransportList。
            // 只列「自身数据有改动」的，并打 IsTransport 标记以便在卡片上区分。
            {
                var inDiv = new HashSet<string>(newUnits);
                var seenT = new HashSet<string>();
                foreach (var uid in newUnits) {
                    DivRule r; newRules.TryGetValue(uid, out r);
                    if (r == null || r.Transports == null || r.Transports.Count == 0) continue;
                    foreach (var t in r.Transports) {
                        if (inDiv.Contains(t) || seenT.Contains(t)) continue;
                        seenT.Add(t);
                        UnitChange uct; if (!result.UnitChanges.TryGetValue(t, out uct) || uct == null) continue;
                        bool hasChg = (uct.Changes != null && uct.Changes.Count > 0) || uct.Added || uct.Removed;
                        if (!hasChg) continue;
                        UnitInfo tu; Vnew.Units.TryGetValue(t, out tu);
                        if (tu == null) Vold.Units.TryGetValue(t, out tu);
                        affected.Add(new UnitChange {
                            Id = t, Display = uct.Display ?? t, Country = tu == null ? null : tu.Country, Factory = tu == null ? null : tu.Factory,
                            Changes = uct.Changes ?? new List<Chg>(), Added = uct.Added, Removed = uct.Removed, IsTransport = true
                        });
                    }
                }
            }
            // ── 卡槽行动点数（DivisionCostMatrix.ndf）：每师每栏位的 AP 费用数组 ──
            Dictionary<string, int[]> oc, nc;
            Vold.DivCosts.TryGetValue(div, out oc);
            Vnew.DivCosts.TryGetValue(div, out nc);
            var costDiff = DiffDivCost(oc, nc);
            if (affected.Count > 0) result.DivChanges[div] = affected;
            if (costDiff.Count > 0) {
                result.DivCostChanges[div] = costDiff;
                if (oc != null) result.DivCostOld[div] = oc;
                if (nc != null) result.DivCostNew[div] = nc;
            }
        }
        foreach (var d in Vold.Divisions) if (!Vnew.Divisions.Contains(d) && !hiddenDivs.Contains(d)) result.DivRemoved.Add(d);
        // DivAdded 语义：所有新版新增师团（扣除正式模式隐藏的未发布师团）。
        // 新师即使带有完整 roster（同时进入 DivChanges）也必须计入，避免统计/省流/卡片口径割裂。
        foreach (var d in Vnew.Divisions) if (!Vold.Divisions.Contains(d) && !hiddenDivs.Contains(d)) result.DivAdded.Add(d);
        // TLDR 用：新版各师团单位清单（供“只属于新师的新增单位”甄别）；正式模式不写入隐藏师团
        foreach (var kv in Vnew.DivUnits) if (!hiddenDivs.Contains(kv.Key)) result.NewDivUnits[kv.Key] = kv.Value;
        foreach (var d in Vold.Divisions) if (!hiddenDivs.Contains(d)) result.OldDivisions.Add(d);
        foreach (var d in Vnew.Divisions) if (!hiddenDivs.Contains(d)) result.NewDivisions.Add(d);

        // 单位 → 所属 DLC（新旧两版师团成员并集），供省流版 DLC 过滤（UnitDlc 保留备用）
        {
            var unitDivs = new Dictionary<string, List<string>>(); // unitId -> div[]
            foreach (var m in new[] { Vold.DivUnits, Vnew.DivUnits }) {
                foreach (var kv in m) { // kv: div -> unitId[]
                    if (!DIV_DLC.ContainsKey(kv.Key)) continue; // 只关心有 DLC 归属的师团
                    foreach (var uid in kv.Value) {
                        List<string> ul;
                        if (!unitDivs.TryGetValue(uid, out ul)) { ul = new List<string>(); unitDivs[uid] = ul; }
                        if (!ul.Contains(kv.Key)) ul.Add(kv.Key);
                    }
                }
            }
            foreach (var kv in unitDivs) { // kv: unitId -> div[]
                var set = new HashSet<string>();
                string dlc;
                // 正式模式：隐藏师的 DLC 不写进 data-dlc（否则武器段合并行会把未发布 DLC 的 id 带出去）
                foreach (var d in kv.Value) if (!hiddenDivs.Contains(d) && DIV_DLC.TryGetValue(d, out dlc)) set.Add(dlc);
                if (set.Count > 0) result.UnitDlc[kv.Key] = string.Join(" ", set);
            }
        }
        // 单位 → 所属 DLC（仅旧版已有师团），省流版归属用此口径
        {
            var unitDivsOld = new Dictionary<string, List<string>>();
            foreach (var kv in Vold.DivUnits) {
                if (!DIV_DLC.ContainsKey(kv.Key) || hiddenDivs.Contains(kv.Key)) continue;
                foreach (var uid in kv.Value) {
                    List<string> ul;
                    if (!unitDivsOld.TryGetValue(uid, out ul)) { ul = new List<string>(); unitDivsOld[uid] = ul; }
                    if (!ul.Contains(kv.Key)) ul.Add(kv.Key);
                }
            }
            foreach (var kv in unitDivsOld) {
                var set = new HashSet<string>();
                string dlc;
                foreach (var d in kv.Value) if (!hiddenDivs.Contains(d) && DIV_DLC.TryGetValue(d, out dlc)) set.Add(dlc);
                if (set.Count > 0) result.UnitDlcOld[kv.Key] = string.Join(" ", set);
            }
        }

        int cnt = 0;
        foreach (var uc in result.UnitChanges.Values) if (uc.Changes.Count > 0 || uc.Added || uc.Removed) { result.StatUnits++; cnt += uc.Changes.Count; }
        result.StatChanges = cnt;
        {
            var allDivs = new HashSet<string>(result.DivChanges.Keys);
            allDivs.UnionWith(result.DivCostChanges.Keys);
            allDivs.UnionWith(result.DivAdded);
            allDivs.UnionWith(result.DivRemoved);
            result.StatDivs = allDivs.Count;
        }
        html = renderHtml ? BuildHtml(result, oldDir, newDir, devMode) : null;
        return result;
    }

    // ---------- HTML ----------
    static string Esc(string s) {
        if (s == null) return "";
        return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");
    }
    static readonly string[] CN = { "SOV:苏联", "US:美国", "RFA:西德", "DDR:东德", "RDA:东德", "UK:英国", "FR:法国", "POL:波兰", "TCH:捷克斯洛伐克", "CUB:古巴", "BEL:比利时", "ESP:西班牙", "NL:荷兰", "VEN:委内瑞拉", "DK:丹麦", "CAN:加拿大", "BRZ:巴西", "COL:哥伦比亚", "LUX:卢森堡", "SWI:瑞士", "OST:奥地利", "HON:匈牙利", "ITA:意大利", "ALB:阿尔巴尼亚", "CYP:塞浦路斯" };
    static string CountryCN(string c) { if (c == null) return ""; foreach (var x in CN) { var p = x.Split(':'); if (p[0] == c) return p[1]; } return c; }
    static readonly string[] COUNTRY_EN = { "SOV:USSR", "US:USA", "RFA:West Germany", "DDR:East Germany", "RDA:East Germany", "UK:UK", "FR:France", "POL:Poland", "TCH:Czechoslovakia", "CUB:Cuba", "BEL:Belgium", "ESP:Spain", "NL:Netherlands", "VEN:Venezuela", "DK:Denmark", "CAN:Canada", "BRZ:Brazil", "COL:Colombia", "LUX:Luxembourg", "SWI:Switzerland", "OST:Austria", "HON:Hungary", "ITA:Italy", "ALB:Albania", "CYP:Cyprus" };
    static string CountryEN(string c) { if (c == null) return ""; foreach (var x in COUNTRY_EN) { var p = x.Split(':'); if (p[0] == c) return p[1]; } return c; }
        static readonly string[] COUNTRY_ORDER = { "US","UK","FR","RFA","NL","BEL","LUX","ESP","CAN","DK","COL","BRZ","SWI","OST","ITA","SOV","DDR","POL","TCH","CUB","VEN","HON","ALB","CYP" };
    static int CountryRank(string name) {
        string c = name == null ? "" : name.Split('_')[0];
        if (c == "RDA" || c == "WP") c = "DDR";
        if (c == "NATO") c = "UK";
        int i = Array.IndexOf(COUNTRY_ORDER, c);
        return i < 0 ? 999 : i;
    }
    static readonly Dictionary<string, string> FLAG_MAP = new Dictionary<string, string> {
        { "BEL", "country_belgium.png" }, { "BRZ", "country_brazil.png" }, { "UK", "country_britain.png" },
        { "CAN", "country_canada_modern.png" }, { "COL", "country_coloumbia.png" }, { "CUB", "country_cuba.png" },
        { "TCH", "country_czech.png" }, { "DK", "country_denmark.png" }, { "FR", "country_france.png" },
        { "DDR", "country_ddr.png" }, { "RDA", "country_ddr.png" }, { "RFA", "country_germany_modern.png" },
        { "LUX", "country_luxenburg.png" }, { "NL", "country_netherlands.png" }, { "POL", "country_poland.png" },
        { "ESP", "country_spain.png" }, { "SWI", "country_switzerland.png" }, { "US", "country_usa_modern.png" },
        { "SOV", "country_ussr.png" }, { "VEN", "country_venezuela.png" },
        { "OST", "country_austria.png" }, { "HON", "country_hungary_modern.png" }, { "ITA", "country_italy.png" },
        { "ALB", "country_albania.png" }, { "CYP", "country_cyprus.png" },
    };
    static string FlagFor(string div) {
        if (div == null) return null;
        string c = div.Split('_')[0];
        if (c == "NATO") c = "UK";
        if (c == "RDA" || c == "WP") c = "DDR";
        return FLAG_MAP.ContainsKey(c) ? c : null;
    }
    static readonly Dictionary<string, string> SPECIAL_FLAGS = new Dictionary<string, string> {
        { "US_2nd_Marine_multi", "country_usa_usmc.jpg" },
        { "US_4th_Marine_multi", "country_usa_usmc.jpg" },

        { "SOV_76_VDV_multi", "country_ussr_airborne.jpg" },
        { "SOV_35_AirAslt_Brig_multi", "country_ussr_airborne.jpg" },
        { "SOV_56_AirAslt_Brig_multi", "country_ussr_airborne.jpg" },
        { "SOV_336_Naval_Brigade_multi", "country_ussr_naval.jpg" },
    };
    static string FlagGenericFor(string div) {
        string code = FlagFor(div);
        string fl;
        return code != null && FLAG_MAP.TryGetValue(code, out fl) ? fl : null;
    }
    // ===== DLC 归属表：师团 → DLC =====
    // Released=false = 未发布 DLC（正式版 HTML 不显示该选项，仅开发者模式 test-build- 显示）
    static readonly string[] DLC_DEFS = PublicVisibilityPolicy.DlcDefs();
    static readonly Dictionary<string, string> DIV_DLC = PublicVisibilityPolicy.DivDlc();
    // ---- 未发布 DLC：不写进代码，改读外部清单（见 unreleased-dlc.txt）----
    // 目的：公开分发的包里既不带清单也不含任何字样，避免未发布 DLC 的名称/师团归属被 strings 挖出；
    // 同时正式模式据此把这些师团整体隐藏（见 Compare 里的 hiddenDivs）。
    // 清单格式（| 分隔，缺文件即视为"没有未发布 DLC"）：
    //   dlc|<id>|<中文名>|<英文名>
    //   div|<师团键>|<dlc id>
    public static readonly List<string> UNRELEASED_DLC = new List<string>();          // "id|zh|en|0"
    public static readonly List<KeyValuePair<string, string>> UNRELEASED_DIV = new List<KeyValuePair<string, string>>();
    static readonly HashSet<string> RELEASED_DIV_WHITELIST = new HashSet<string>(PublicVisibilityPolicy.DivDlc().Keys, StringComparer.Ordinal);
    static bool _unreleasedLoaded;
    static string _policyError;
    static readonly Dictionary<string,string> replacedDlc = new Dictionary<string,string>();

    public static bool IsReleasedDivision(string divId) {
        return !string.IsNullOrEmpty(divId) && RELEASED_DIV_WHITELIST.Contains(divId);
    }

    public static int ReleasedDivisionCount { get { return RELEASED_DIV_WHITELIST.Count; } }
    public static string LastPolicyError { get { return _policyError; } }
    public static string ActivePrivatePolicyPath { get; private set; }
    public static string ActivePublicPolicyMode { get { return PublicVisibilityPolicy.ActiveMode; } }
    public static string ActivePublicPolicyFingerprint { get { return PublicVisibilityPolicy.Fingerprint; } }
    public const string PolicyContractVersion = PublicVisibilityPolicy.SchemaVersion;

    public static string PolicyFingerprint(bool devMode) {
        string pub = PublicVisibilityPolicy.Fingerprint;
        var list = new List<string>(RELEASED_DIV_WHITELIST);
        list.Sort(StringComparer.Ordinal);
        if (devMode) {
            if (!_unreleasedLoaded) LoadUnreleased();
            if (!string.IsNullOrEmpty(_policyError)) throw new InvalidOperationException(_policyError);
        }
        // Only a one-way digest of normalized effective overrides enters the cache key; raw entries never do.
        string overlay = "none";
        if (devMode && !string.IsNullOrEmpty(ActivePrivatePolicyPath)) {
            var normalized = new List<string>();
            foreach (string d in UNRELEASED_DLC) normalized.Add("dlc|" + d);
            foreach (var kv in UNRELEASED_DIV) normalized.Add("div|" + kv.Key + "|" + kv.Value);
            normalized.Sort(StringComparer.Ordinal);
            byte[] payload = Encoding.UTF8.GetBytes(string.Join("\n", normalized.ToArray()));
            using (var sha = SHA256.Create()) {
                byte[] digest = sha.ComputeHash(payload);
                StringBuilder hex = new StringBuilder(digest.Length * 2);
                foreach (byte b in digest) hex.Append(b.ToString("x2", CultureInfo.InvariantCulture));
                overlay = hex.ToString();
            }
        }
        return "policy-v6|" + pub + "|" + (devMode ? "dev" : "rel") + "|wl=" + list.Count + "|" + string.Join(",", list.ToArray()) + "|private=" + overlay;
    }

    public static void EnsureVisibilityPolicyReady(bool devMode) {
        if (Environment.GetEnvironmentVariable("WARNERD_FORCE_POLICY_ERROR") == "1") {
            _policyError = "隔离策略校验失败（已触发策略不可用保护，停止生成、缓存复用与导出）。";
            throw new InvalidOperationException(_policyError);
        }
        try { string ignored = PublicVisibilityPolicy.Fingerprint; }
        catch (Exception ex) {
            _policyError = ex.Message;
            throw new InvalidOperationException(_policyError, ex);
        }
        LoadUnreleased();
        if (!string.IsNullOrEmpty(_policyError)) throw new InvalidOperationException(_policyError);
        if (!devMode) {
            if (RELEASED_DIV_WHITELIST.Count != 79) {
                _policyError = "隔离策略完整性校验失败：已发布师团白名单数量漂移。";
                throw new InvalidOperationException(_policyError);
            }
            foreach (var d in RELEASED_DIV_WHITELIST) {
                string dlc;
                if (!DIV_DLC.TryGetValue(d, out dlc) || !IsReleasedDlc(dlc)) {
                    _policyError = "隔离策略完整性校验失败：白名单师团未绑定有效已发布 DLC（" + d + "），已停止输出。";
                    throw new InvalidOperationException(_policyError);
                }
            }
        }
    }

    public static void ReloadUnreleasedConfig() { PublicVisibilityPolicy.ResetForTest(); ResetUnreleasedForTest(); LoadUnreleased(); }
    public static void ReloadPublicPolicyForTest() { PublicVisibilityPolicy.ResetForTest(); ResetUnreleasedForTest(); }
    /// <summary>Test hook: clear explicit private overrides without restarting the process.</summary>
    public static void ResetUnreleasedForTest() {
        foreach (var kv in UNRELEASED_DIV) DIV_DLC.Remove(kv.Key);
        UNRELEASED_DLC.Clear();
        foreach (var pair in replacedDlc) DIV_DLC[pair.Key] = pair.Value;
        replacedDlc.Clear();
        UNRELEASED_DIV.Clear();
        _policyError = null;
        _unreleasedLoaded = false;
        ActivePrivatePolicyPath = null;
    }

    static bool IsReleasedDlc(string dlcId) {
        if (string.IsNullOrEmpty(dlcId)) return false;
        foreach (var s in DLC_DEFS) {
            var p = s.Split('|');
            if (p.Length >= 4 && string.Equals(p[0], dlcId, StringComparison.OrdinalIgnoreCase) && p[3] == "1") return true;
        }
        return false;
    }

    public static List<Dictionary<string, object>> BuildDlcCatalog(bool devMode) {
        LoadUnreleased();
        var all = new List<string>(DLC_DEFS);
        if (devMode) all.AddRange(UNRELEASED_DLC);
        var listed = new List<string>();
        foreach (var s in all) { var p = s.Split('|'); if (p.Length >= 4 && (devMode || p[3] == "1")) listed.Add(s); }
        var withIdx = new List<KeyValuePair<string, int>>();
        for (int i = 0; i < listed.Count; i++) withIdx.Add(new KeyValuePair<string, int>(listed[i], i));
        withIdx.Sort(delegate (KeyValuePair<string, int> x, KeyValuePair<string, int> y) {
            string ia = x.Key.Split('|')[0], ib = y.Key.Split('|')[0];
            bool na = ia.StartsWith("nemesis") || ia == "rp11";
            bool nb = ib.StartsWith("nemesis") || ib == "rp11";
            if (na != nb) return na ? 1 : -1;
            return x.Value.CompareTo(y.Value);
        });
        var outList = new List<Dictionary<string, object>>();
        foreach (var kv in withIdx) {
            var p = kv.Key.Split('|');
            outList.Add(new Dictionary<string, object> {
                { "id", p[0] }, { "zh", p[1] }, { "en", p[2] }, { "released", p[3] == "1" }
            });
        }
        return outList;
    }

    static void LoadUnreleased() {
        if (_unreleasedLoaded) return;
        _unreleasedLoaded = true;
        _policyError = null;
        ActivePrivatePolicyPath = null;
        try { string ignored = PublicVisibilityPolicy.Fingerprint; }
        catch (Exception ex) { _policyError = ex.Message; return; }
        string configured = Environment.GetEnvironmentVariable("WARNERD_UNRELEASED_DLC_FILE");
        if (string.IsNullOrEmpty(configured)) return; // Explicit opt-in only; no implicit search.
        string f = null;
        try {
            f = Path.GetFullPath(configured);
            if (!File.Exists(f)) {
                _policyError = "隔离策略文件不存在（显式 WARNERD_UNRELEASED_DLC_FILE 无效），已停止输出。";
                return;
            }
            ActivePrivatePolicyPath = f;
            byte[] bytes;
            using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                if (fs.Length > 16 * 1024 * 1024) { _policyError = "隔离策略文件超限，已停止输出。"; return; }
                using (var ms = new MemoryStream()) { fs.CopyTo(ms); bytes = ms.ToArray(); }
            }
            string text;
            try { text = new UTF8Encoding(false, true).GetString(bytes); }
            catch (Exception ex) { _policyError = "隔离策略文件解码失败（" + ex.GetType().Name + "），已停止输出。"; return; }
            if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var newDlcs = new List<string>();
            var newDivs = new List<KeyValuePair<string,string>>();
            var dlcIds = new HashSet<string>(StringComparer.Ordinal);
            var divIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < lines.Length; i++) {
                int lineNo = i + 1;
                string line = lines[i].Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                string[] p = line.Split('|');
                if (p[0] == "dlc") {
                    if (p.Length != 4 || string.IsNullOrEmpty(p[1]) || string.IsNullOrEmpty(p[2]) || string.IsNullOrEmpty(p[3])) {
                        _policyError = "隔离策略文件格式错误（第" + lineNo + "行），已停止输出。"; return;
                    }
                    if (IsReleasedDlc(p[1])) { _policyError = "隔离策略白名单冲突：私有 DLC 与已发布 DLC 重名（第" + lineNo + "行）。"; return; }
                    if (!dlcIds.Add(p[1])) { _policyError = "隔离策略文件重复 DLC（第" + lineNo + "行）。"; return; }
                    newDlcs.Add(p[1] + "|" + p[2] + "|" + p[3] + "|0");
                } else if (p[0] == "div") {
                    if (p.Length != 3 || string.IsNullOrEmpty(p[1]) || string.IsNullOrEmpty(p[2])) {
                        _policyError = "隔离策略文件格式错误（第" + lineNo + "行），已停止输出。"; return;
                    }
                    if (IsReleasedDivision(p[1])) { _policyError = "隔离策略白名单冲突：私有师团已在公开 79 白名单（第" + lineNo + "行）。"; return; }
                    if (IsReleasedDlc(p[2])) { _policyError = "隔离策略白名单冲突：私有师团绑定已发布 DLC（第" + lineNo + "行）。"; return; }
                    if (!divIds.Add(p[1])) { _policyError = "隔离策略文件重复师团（第" + lineNo + "行）。"; return; }
                    newDivs.Add(new KeyValuePair<string,string>(p[1], p[2]));
                } else {
                    _policyError = "隔离策略文件包含无法识别的条目（第" + lineNo + "行），已停止输出。"; return;
                }
            }
            foreach (var kv in newDivs) {
                if (!dlcIds.Contains(kv.Value)) { _policyError = "隔离策略文件引用未声明的私有 DLC，已停止输出。"; return; }
            }
            foreach (string d in newDlcs) UNRELEASED_DLC.Add(d);
            foreach (var kv in newDivs) {
                UNRELEASED_DIV.Add(kv);
                string original;
                if (!replacedDlc.ContainsKey(kv.Key) && DIV_DLC.TryGetValue(kv.Key, out original)) replacedDlc[kv.Key] = original;
                DIV_DLC[kv.Key] = kv.Value;
            }
        } catch (Exception ex) {
            _policyError = "隔离策略文件读取失败（" + ex.GetType().Name + "），已停止输出。";
        }
    }
    static string DlcOptionsHtml(bool devMode) {
        // 宿敌系列判定：Nemesis #N + rp11（RP#11 低地雄狮原定为宿敌#5，后被 Eugen 改为免费增援包发布，归宿敌系列）
        // 分组：大型 DLC 在上、宿敌系列在下；组内保持 DLC_DEFS 原始（时间）顺序 —— 用带索引的稳定排序
        LoadUnreleased();
        var all = new List<string>(DLC_DEFS);
        all.AddRange(UNRELEASED_DLC);   // 清单缺失时为空，正式模式也不会列出来
        var listed = new List<string>();
        foreach (var s in all) { var p = s.Split('|'); if (devMode || p[3] == "1") listed.Add(s); }
        var withIdx = new List<KeyValuePair<string, int>>();
        for (int i = 0; i < listed.Count; i++) withIdx.Add(new KeyValuePair<string, int>(listed[i], i));
        withIdx.Sort(delegate (KeyValuePair<string, int> x, KeyValuePair<string, int> y) {
            string ia = x.Key.Split('|')[0], ib = y.Key.Split('|')[0];
            bool na = ia.StartsWith("nemesis") || ia == "rp11";
            bool nb = ib.StartsWith("nemesis") || ib == "rp11";
            if (na != nb) return na ? 1 : -1;
            return x.Value.CompareTo(y.Value); // 组内按原始索引
        });
        var sb = new StringBuilder();
        foreach (var kv in withIdx) {
            var p = kv.Key.Split('|');
            sb.Append("<label><input type=\"checkbox\" data-dlc=\"").Append(p[0]).Append("\"><span class=\"t-zh\">").Append(Esc(p[1])).Append("</span><span class=\"t-en\">").Append(Esc(p[2])).Append("</span></label>");
        }
        return sb.ToString();
    }
    static Dictionary<string, string> LoadFlagData() {
        var map = new Dictionary<string, string>();
        try {
            var exeDir = Path.GetDirectoryName(typeof(PatchNotesCore).Assembly.Location);
            if (exeDir == null) return map;
            var dir = Path.Combine(exeDir, "Country_Flags");
            if (!Directory.Exists(dir)) return map;
            foreach (var f in Directory.GetFiles(dir, "*.png")) {
                string file = Path.GetFileName(f);
                map[file.Substring(0, file.Length - 4)] = file;
            }
            foreach (var f in Directory.GetFiles(dir, "*.jpg")) {
                string file = Path.GetFileName(f);
                map[file.Substring(0, file.Length - 4)] = file;
            }
        } catch { }
        return map;
    }
    static Dictionary<string, string> _flagData;
    static Dictionary<string, string> FlagData() {
        if (_flagData == null) _flagData = LoadFlagData();
        return _flagData;
    }

    static readonly string[] FACTORY_ORDER = { "Logistic", "Infantry", "Art", "Tanks", "Recons", "Defense", "DCA", "Helis", "Planes" };
    static string FactoryCN(string f) {
        var map = new Dictionary<string, string> { { "Logistic", "后勤" }, { "Infantry", "步兵" }, { "Art", "炮兵" }, { "Tanks", "坦克" }, { "Recons", "侦察" }, { "Defense", "防御工事" }, { "DCA", "防空" }, { "Helis", "直升机" }, { "Planes", "空军" } };
        string v; return map.TryGetValue(f ?? "", out v) ? v : (f ?? "");
    }
    static string FactoryEN(string f) {
        var map = new Dictionary<string, string> { { "Logistic", "LOG" }, { "Infantry", "INF" }, { "Art", "ART" }, { "Tanks", "TNK" }, { "Recons", "REC" }, { "Defense", "DEF" }, { "DCA", "AA" }, { "Helis", "HEL" }, { "Planes", "AIR" } };
        string v; return map.TryGetValue(f ?? "", out v) ? v : (f ?? "");
    }
    static int FactoryRank(string f) {
        int i = Array.IndexOf(FACTORY_ORDER, f ?? "");
        return i < 0 ? 99 : i;
    }
    static string GroupUnitsHtml(List<UnitChange> affected, Dictionary<string, List<Chg>> costDiff) {
        var order = new List<int>();
        var groups = new Dictionary<int, List<UnitChange>>();
        var names = new Dictionary<int, string>();
        foreach (var u in affected) {
            int rank = FactoryRank(u.Factory);
            if (!groups.ContainsKey(rank)) { groups[rank] = new List<UnitChange>(); order.Add(rank); names[rank] = u.Factory ?? ""; }
            groups[rank].Add(u);
        }
        // 只有卡槽费用变化、没有单位改动的栏位也要出现
        var costByName = new Dictionary<string, List<Chg>>();
        if (costDiff != null) {
            foreach (var kv in costDiff) {
                costByName[kv.Key] = kv.Value;
                int rank = FactoryRank(kv.Key);
                if (!groups.ContainsKey(rank)) { groups[rank] = new List<UnitChange>(); order.Add(rank); names[rank] = kv.Key; }
            }
        }
        order.Sort();
        var sb = new StringBuilder();
        foreach (var rank in order) {
            groups[rank].Sort(delegate (UnitChange a, UnitChange b) { return string.CompareOrdinal(a.Display ?? "", b.Display ?? ""); });
            string f = names[rank];
            sb.Append("<div class=\"cat\"><span class=\"t-zh\">").Append(Esc(FactoryCN(f))).Append("</span><span class=\"t-en\">").Append(Esc(FactoryEN(f))).Append("</span></div>");
            // 栏位标题之后、单位列表之前：该栏位的卡槽费用变动
            List<Chg> cost;
            if (f != null && costByName.TryGetValue(f, out cost)) foreach (var c in cost) sb.Append(ChgHtml(c, " cost"));
            foreach (var u in groups[rank]) sb.Append(UnitHtml(u));
        }
        return sb.ToString();
    }
    static readonly Dictionary<string, string> EMBLEM_MAP = new Dictionary<string, string> {
        { "BEL_16e_Mecanisee_multi", "BE_16_PzInf_divisie.png" },
        { "BEL_Division_Mobilisation_multi", "BE_DivMob_v3.png" },
        { "BRZ_3a_Divisao_multi", "BRA_3DE.png" },
        { "CAN_1st_Canadian_multi", "CAN_1ID_Forward.png" },
        { "CUB_1a_Division_Tankes_multi", "CUB_1Div.png" },
        { "DK_Jyske_multi", "DK_Jyske.png" },
        { "DK_Ostre_Landkommando_multi", "DK_Ostre_v2.png" },
        { "ESP_Division_Brunete_multi", "ES_DAC_1_BRUNETE.png" },
        { "ESP_Division_Guzman_multi", "ES_DIMZ_2_GUZMANELBUENO.png" },
        { "FR_11e_Para_multi", "FRA_11ePARAv2.png" },
        { "FR_152e_Infanterie_multi", "FRA_152DI_Albion_v2.png" },
        { "FR_5e_Blindee_multi", "FR_5eBLINDEE.png" },
        { "FR_6e_Blindee_Legere_multi", "FRA_6DLBv2.png" },
        { "FR_Division_du_Rhin_multi", "FR_Division_du_Rhin_v2.png" },
        { "FR_ZdD_Paris_multi", "FR_ZoneDeDefenseParis.png" },
        { "NATO_Garnison_Berlin_multi", "BERLIN_UK.png" },
        { "NL_4e_Divisie_multi", "NL_4ie.png" },
        { "NL_CLKA_multi", "NL_CLKA.png" },
        { "POL_15_Zmechanizowana_multi", "POL_15DZmech.png" },
        { "POL_20_Pancerna_multi", "POL_20DPanc.png" },
        { "POL_4_Zmechanizowana_multi", "POL_4DZmech.png" },
        { "POL_Korpus_Desantowy_multi", "PL_Korpus_Desantowy.png" },
        { "RDA_20_MSD_multi", "DDR_20MSD.png" },
        { "RDA_4_MSD_multi", "DDR_4MSD.png" },
        { "RDA_7_Panzer_multi", "DDR_7PzD.png" },
        { "RDA_9_Panzer_multi", "DDR_9PzD.png" },
        { "RDA_KdA_Bezirk_Erfurt_multi", "KDA_RDA.png" },
        { "RDA_Rugen_Gruppierung", "DDR_Rugen.png" },
        { "RFA_1_Luftlande_multi", "RFA_1LLDiv.png" },
        { "RFA_2_PzGrenadier_multi", "RFA_2PzGrenDiv.png" },
        { "RFA_5_Panzer_multi", "RFA_5PzDiv.png" },
        { "RFA_6_PzGrenadier_multi", "RFA_6PzGrenDiv.png" },
        { "RFA_TerrKo_Sud_multi", "RFA_TerrKdoSud.png" },
        { "RFA_VTK_42_multi", "RFA_42VTK.png" },
        { "SOV_1_Gds_Rifle_multi", "SOV_1_gvMSD.png" },
        { "SOV_119IndTkBrig_multi", "SOV_119OTP.png" },
        { "SOV_157_Rifle_multi", "SOV_157_MSD.png" },
        { "SOV_17_Gds_Tank_multi", "SOV_17_gvTD.png" },
        { "SOV_2_Gds_Rifle_multi", "SOV_2gvMSD.png" },
        { "SOV_25_Tank_multi", "SOV_25TD.png" },
        { "SOV_27_Gds_Rifle_multi", "SOV_27gvMSD.png" },
        { "SOV_31_Tank_multi", "SOV_31_TD.png" },
        { "SOV_336_Naval_Brigade_multi", "SOV_336_brmp.png" },
        { "SOV_35_AirAslt_Brig_multi", "SOV_35DShV.png" },
        { "SOV_39_Gds_Rifle_multi", "SOV_39gvMSD.png" },
        { "SOV_56_AirAslt_Brig_multi", "SOV_56DShV.png" },
        { "SOV_6IndMSBrig_multi", "SOV_6GVTB.png" },
        { "SOV_71_Tank_multi", "SOV_71_TD.png" },
        { "SOV_76_VDV_multi", "SOV_76VDV.png" },
        { "SOV_79_Gds_Tank_multi", "SOV_79gvTD.png" },
        { "SOV_94_Gds_Rifle_multi", "SOV_94_gvMSD.png" },
        { "SOV_DON_100_multi", "SOV_DON100.png" },
        { "TCH_1_Tank_multi", "TCH_1_TD.png" },
        { "TCH_19_MSD_multi", "TCH_19_MSD.png" },
        { "TCH_2_MSD_multi", "TCH_2_MSD.png" },
        { "TCH_303_Tank_multi", "TCH_303_TD.png" },
        { "UK_1st_Armoured_multi", "UK_1AD.png" },
        { "UK_2nd_Infantry_multi", "UK_2ID.png" },
        { "UK_4th_Armoured_multi", "UK_4AD.png" },
        { "UK_5th_Airborne_Brigade_multi", "UK_MNAD.png" },
        { "UK_London_HDR_multi", "UK_LondonDef.png" },
        { "US_101st_Airmobile_multi", "US_101AB.png" },
        { "US_11ACR_multi", "US_11ACR.png" },
        { "US_1st_Cavalry_multi", "US_1CAVD.png" },
        { "US_24th_Inf_multi", "US_24ID.png" },
        { "US_2nd_Marine_multi", "US_2MARDIV.png" },
        { "US_35th_Inf_multi", "US_35ID.png" },
        { "US_3rd_Arm_multi", "US_3AD.png" },
        { "US_4th_Marine_multi", "US_4MARDIV.png" },
        { "US_6th_Light_multi", "US_6ID.png" },
        { "US_7th_Light_multi", "US_7ID.png" },
        { "US_82nd_Airborne_multi", "US_82AB.png" },
        { "US_8th_Inf_multi", "US_8ID.png" },
        { "US_9th_Mot_multi", "US_9ID.png" },
        { "VEN_1a_Division_multi", "VEN_1ID.png" },
        { "VEN_4a_Division_multi", "VEN_4ID.png" },
        { "WP_Unternehmen_Zentrum_multi", "BERLIN_DDR.png" },
    };
    static string EmblemFor(string div) { string f; return EMBLEM_MAP.TryGetValue(div ?? "", out f) ? f : null; }
    public static string EmblemFileForDivision(string div) { return EmblemFor(div); }
    static string UnitHtml(UnitChange uc) {
        var sb = new StringBuilder();
        var tags = new StringBuilder();
        if (uc.Added) tags.Append("<span class=\"tag add\"><span class=\"t-zh\">新增单位</span><span class=\"t-en\">New unit</span></span>");
        if (uc.Removed) tags.Append("<span class=\"tag del\"><span class=\"t-zh\">已移除</span><span class=\"t-en\">Removed</span></span>");
        if (uc.AddedToDiv) tags.Append("<span class=\"tag add\"><span class=\"t-zh\">新加入该师团</span><span class=\"t-en\">New to division</span></span>");
        if (uc.RemovedFromDiv) tags.Append("<span class=\"tag del\"><span class=\"t-zh\">移出该师团</span><span class=\"t-en\">Removed from division</span></span>");
        // 运输单位：本师编制单位的可搭载载具，其自身数据改动也列在本师卡片里
        if (uc.IsTransport) tags.Append("<span class=\"tag tr\"><span class=\"t-zh\">运输</span><span class=\"t-en\">Transport</span></span>");
        sb.Append("<div class=\"unit\" data-name=\"").Append(Esc((uc.Display + " " + uc.Id).ToLowerInvariant())).Append("\" data-country=\"").Append(Esc(uc.Country)).Append("\">");
        sb.Append("<div class=\"uname\">").Append(Esc(uc.Display)).Append(" ").Append(tags.ToString());
        var ctry = CountryCN(uc.Country);
        var ctryEn = CountryEN(uc.Country);
        if (ctry.Length > 0) sb.Append(" <span class=\"dim\"><span class=\"t-zh\">").Append(Esc(ctry)).Append("</span><span class=\"t-en\">").Append(Esc(ctryEn)).Append("</span></span>");
        sb.Append("</div>");
        foreach (var c in uc.Changes) sb.Append(ChgHtml(c, ""));
        foreach (var c in uc.Summary) sb.Append(ChgHtml(c, ""));
        foreach (var c in uc.RuleChanges) sb.Append(ChgHtml(c, " rule"));
        sb.Append("</div>");
        return sb.ToString();
    }

    // 公开中文名称表由 PublicVisibilityPolicy 从 data/public/division-names.csv 嵌入资源加载。

    // 公开英文覆盖表由 PublicVisibilityPolicy 从 data/public/division-en-names.csv 嵌入资源加载。

    // 师团英文名外部覆盖表（division-en-names.csv：internal,english）。
    // 用途：UNITS.csv 里某些师团的 DivisionName 文本缺失（新/未发布 DLC 常见）或是占位/他国名。
    // 这里给出的英文名优先于 token → UNITS.csv 的查表结果。
    public static Dictionary<string, string> LoadDivEnOverrides() {
        return PublicVisibilityPolicy.EnNames();
    }
    static Dictionary<string, string> LoadDivNames() {
        return PublicVisibilityPolicy.ZhNames();
    }

    // ================= TLDR 省流版聚合（与 patch-notes.js 逻辑一致）=================
    static string StripTags(string s) {
        if (s == null) return "";
        return System.Text.RegularExpressions.Regex.Replace(s, "<[^>]+>", "");
    }
    static string TldrCoal(string country) {
        string c = country == null ? "" : country.Split('_')[0];
        if (c == "RDA" || c == "WP") c = "DDR";
        if (c == "NATO") c = "UK";
        int i = Array.IndexOf(COUNTRY_ORDER, c);
        if (i >= 0 && i < 15) return "NATO";
        if (i >= 15) return "PACT";
        return "";
    }
    class TldrRow {
        public string Zh = "", En = "", Cls = "", Dlc = "";
        public string UnitName = "";
        public List<string> DlcSet = new List<string>();
        public List<string> Names = new List<string>();
    }
    class TldrUnit {
        public string Display = "";
        public List<string> PartsZh = new List<string>();
        public List<string> PartsEn = new List<string>();
        public List<string> PartsCls = new List<string>();
        public List<string> Dlc = new List<string>();
        public Dictionary<string, TldrRule> Rules = new Dictionary<string, TldrRule>();
    }
    class TldrRule {
        public string Zh = "", En = "", Cls = "";
        public List<string> Divs = new List<string>();
        public List<string> DivsZh = new List<string>();
        public List<string> DivsEn = new List<string>();
    }
    class TldrRemoved {
        public string Coal = "", Zh = "", En = "", Dlc = "";
    }
    static string JoinNames(List<string> names, int max, string suffix) {
        if (names.Count == 0) return "";
        names.Sort(StringComparer.Ordinal);
        var take = names.GetRange(0, Math.Min(max, names.Count));
        string s = string.Join("、", take);
        if (names.Count > max) s += " 等" + names.Count + " 个" + suffix;
        else s += suffix;
        return s;
    }
    // 省流版武器行分段归属：这些段来自「单位自己的武器描述符」（Salves 基数 / NbWeapons / 总备弹），
    // 属单位数据 → 并入单位行；其余弹药级参数（伤害/精度/补给/穿深/散布…）进武器段。
    static bool IsUnitLocalSeg(string zhSeg, string enSeg) {
        if (Regex.IsMatch(zhSeg ?? "", @"^(Salves 弹药基数|武器数量|总备弹)")) return true;
        return Regex.IsMatch(enSeg ?? "", @"^(Salves\b|Weapon count:|Total ammo:)");
    }
    // 拆分武器行：<b>武器名</b>：段1，段2… → 单位段 / 武器段
    static void SplitWeaponSegments(string zh, string en, out string wname, out List<string> unitZh, out List<string> unitEn, out List<string> wpnZh, out List<string> wpnEn) {
        wname = ""; unitZh = new List<string>(); unitEn = new List<string>(); wpnZh = new List<string>(); wpnEn = new List<string>();
        var mz = Regex.Match(zh ?? "", "^<b>(.*?)</b>：?(.*)$", RegexOptions.Singleline);
        if (!mz.Success) return;
        var me = Regex.Match(en ?? "", "^<b>(.*?)</b>:?\\s*(.*)$", RegexOptions.Singleline);
        wname = mz.Groups[1].Value;
        var zs = mz.Groups[2].Value.Split('，');
        var es = me.Success ? me.Groups[2].Value.Split(new[] { ", " }, StringSplitOptions.None) : new string[0];
        for (int i = 0; i < zs.Length; i++) {
            string z = zs[i];
            string e = i < es.Length ? es[i] : "";
            if (IsUnitLocalSeg(z, e)) { unitZh.Add(z); unitEn.Add(e); } else { wpnZh.Add(z); wpnEn.Add(e); }
        }
    }
    // 武器改动行聚合（与 patch-notes.js renderWeaponRows 的 1)+2) 一致）：
    // 抽 <b>武器名</b> 得剩余文本 → 按 (剩余文本) 跨武器/跨单位合并 → 返回合并行列表。
    // 单位自带的武器配置段（Salves 基数 / 武器数量 / 总备弹）从武器段剔除（只剩这些段时整行跳过）。
    static List<TldrRow> MergeWeaponRows(NoteResult r) {
        var wpnItems = new List<TldrRow>();
        foreach (var uc in r.UnitChanges.Values) {
            if ((uc.Display != null && uc.Display.StartsWith("_DEPREC")) || (uc.Id != null && uc.Id.StartsWith("_DEPREC"))) continue;
            string coal = TldrCoal(uc.Country);
            if (coal.Length == 0) continue;
            if (uc.Removed || uc.Added) continue; // 移除/新增单位不参与（与 TldrHtml 主循环一致）
            string name = uc.Display ?? uc.Id;
            string unitDlc = ""; r.UnitDlcOld.TryGetValue(uc.Id ?? "", out unitDlc);
            foreach (var c in uc.Changes) {
                if (c.Zh == null || !c.Zh.StartsWith("<b>")) continue;
                wpnItems.Add(new TldrRow { Zh = c.Zh ?? "", En = c.En ?? "", Cls = c.Cls ?? "", Dlc = unitDlc ?? "", UnitName = name });
            }
        }
        var extracted = new List<TldrRow>();
        foreach (var w in wpnItems) {
            string wn; List<string> uz, ue, wz, we;
            SplitWeaponSegments(w.Zh, w.En, out wn, out uz, out ue, out wz, out we);
            if (wn.Length > 0) {
                if (wz.Count == 0) continue; // 只剩单位段 → 归单位行
                extracted.Add(new TldrRow { Zh = string.Join("，", wz.ToArray()), En = string.Join(", ", we.ToArray()), Cls = w.Cls, Dlc = w.Dlc, UnitName = wn });
                continue;
            }
            var mz = Regex.Match(w.Zh ?? "", "^<b>(.*?)</b>：?(.*)$", RegexOptions.Singleline);
            var me = Regex.Match(w.En ?? "", "^<b>(.*?)</b>:?\\s*(.*)$", RegexOptions.Singleline);
            extracted.Add(new TldrRow {
                Zh = mz.Success ? mz.Groups[2].Value : w.Zh,
                En = me.Success ? me.Groups[2].Value : w.En,
                Cls = w.Cls, Dlc = w.Dlc,
                UnitName = mz.Success ? mz.Groups[1].Value : w.UnitName
            });
        }
        var outRows = new List<TldrRow>();
        var idx = new Dictionary<string, int>();
        foreach (var row in extracted) {
            string key = StripTags(row.Zh) + "|" + StripTags(row.En);
            int at;
            if (!idx.TryGetValue(key, out at)) {
                idx[key] = outRows.Count;
                outRows.Add(new TldrRow { Zh = row.Zh, En = row.En, Cls = row.Cls });
                at = outRows.Count - 1;
            }
            var o = outRows[at];
            if (!string.IsNullOrEmpty(row.Dlc)) foreach (var d in row.Dlc.Split(' ')) if (d.Length > 0 && !o.DlcSet.Contains(d)) o.DlcSet.Add(d);
            if (!string.IsNullOrEmpty(row.UnitName) && !o.Names.Contains(row.UnitName)) o.Names.Add(row.UnitName);
        }
        return outRows;
    }

    // ---------- 自包含单文件（内嵌国旗 / 师徽 / 背景大图） ----------
    // 默认产物只以 __RES__/Country_Flags/… 这样的相对路径引用图片，单独把 HTML 发给别人会看不到任何旗帜；
    // 这里把 CSS/内联样式里引用的本地图片换成 base64 data URI，产出可独立转发的单文件（体积约 10–20 MB）。
    // 与 Node 侧 patch-notes.js 的 embedImages() 规则一致；必须在 PatchResPrefix() **之前**调用：
    // 此时占位符还是 __RES__/，替换完就无需再处理前缀。
    public static string EmbedImages(string html) {
        var exeDir = Path.GetDirectoryName(typeof(PatchNotesCore).Assembly.Location);
        if (string.IsNullOrEmpty(exeDir)) return html;
        return Regex.Replace(html,
            @"url\('(?:__RES__/|(?:\.\./)*)((?:Country_Flags|Division_Emblems|assets)/[^']+)'\)",
            delegate (Match m) {
                var rel = m.Groups[1].Value;
                var p = Path.Combine(exeDir, rel.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(p)) return m.Value;    // 缺文件就保持原样，不静默丢图
                return "url('data:" + MimeOf(p) + ";base64," + Convert.ToBase64String(File.ReadAllBytes(p)) + "')";
            });
    }
    static string MimeOf(string path) {
        var e = Path.GetExtension(path).ToLowerInvariant();
        if (e == ".jpg" || e == ".jpeg") return "image/jpeg";
        if (e == ".webp") return "image/webp";
        return "image/png";
    }

    // 导出省流版「武器改动」段为 txt（人工改写底稿），行格式 zh|en|cls；
    // 无武器改动时删除过期文件。返回行数。
    public static int ExportWeaponRowsTxt(NoteResult r, string txtPath) {
        var rows = MergeWeaponRows(r);
        if (rows.Count == 0) {
            if (File.Exists(txtPath)) { try { File.Delete(txtPath); } catch { } }
            return 0;
        }
        var sb = new StringBuilder();
        sb.Append("# 省流版「武器改动」段导出行（供发布前人工按官方口径改写/合并/删行）\r\n");
        sb.Append("# 每行对应生成 HTML 中武器改动段的一行。格式：中文|英文|cls（cls: good=加强 bad=削弱 空=中性）\r\n");
        sb.Append("# 注意：请勿改动行数结构外的内容；人工整理后的最终措辞需自行替换回 HTML 后再发布。\r\n\r\n");
        foreach (var m in rows) {
            string nameStr = JoinNames(m.Names, 4, "：");
            sb.Append(nameStr).Append(StripTags(m.Zh)).Append('|').Append(nameStr).Append(StripTags(m.En)).Append('|').Append(m.Cls).Append("\r\n");
        }
        File.WriteAllText(txtPath, sb.ToString(), new UTF8Encoding(false));
        return rows.Count;
    }
    static string TldrHtml(NoteResult r, Dictionary<string, string> divCN) {
        var removedRows = new List<TldrRemoved>();     // 移除单位/移出师团（新增不展示）
        var displayCoal = new Dictionary<string, string>();
        var unitEntries = new Dictionary<string, TldrUnit>();
        Func<string, string, TldrUnit> entryOf = (display, dlcAttr) => {
            TldrUnit e;
            if (!unitEntries.TryGetValue(display, out e)) { e = new TldrUnit { Display = display }; unitEntries[display] = e; }
            if (!string.IsNullOrEmpty(dlcAttr)) foreach (var d in dlcAttr.Split(' ')) if (d.Length > 0 && !e.Dlc.Contains(d)) e.Dlc.Add(d);
            return e;
        };
        // ---- 全局单位变更 ----
        foreach (var uc in r.UnitChanges.Values) {
            if ((uc.Display != null && uc.Display.StartsWith("_DEPREC")) || (uc.Id != null && uc.Id.StartsWith("_DEPREC"))) continue;
            string coal = TldrCoal(uc.Country);
            if (coal.Length == 0) continue;
            string name = uc.Display ?? uc.Id;
            if (!displayCoal.ContainsKey(name)) displayCoal[name] = coal;
            string unitDlc = ""; r.UnitDlcOld.TryGetValue(uc.Id ?? "", out unitDlc);
            if (uc.Removed) {
                removedRows.Add(new TldrRemoved {
                    Coal = coal,
                    Zh = "<span class=\"tag del\"><span class=\"t-zh\">移除单位</span><span class=\"t-en\">Removed</span></span> " + Esc(name),
                    En = "<span class=\"tag del\">Removed</span> " + Esc(name), Dlc = unitDlc ?? ""
                });
                continue;
            }
            if (uc.Added) continue; // 新增单位不展示
            foreach (var c in uc.Changes) {
                bool isWeapon = c.Zh != null && c.Zh.StartsWith("<b>");
                if (isWeapon) {
                    // 单位自带的武器配置段（Salves 弹药基数 / 武器数量 / 总备弹）拆回单位行；
                    // 其余弹药级参数由 MergeWeaponRows 进武器段
                    string wn2; List<string> uz, ue, wz, we;
                    SplitWeaponSegments(c.Zh, c.En ?? "", out wn2, out uz, out ue, out wz, out we);
                    if (uz.Count > 0) {
                        var e2 = entryOf(name, unitDlc);
                        e2.PartsZh.Add("<b>" + wn2 + "</b>：" + string.Join("，", uz.ToArray()));
                        e2.PartsEn.Add("<b>" + wn2 + "</b>: " + string.Join(", ", ue.ToArray()));
                        e2.PartsCls.Add(c.Cls ?? "");
                    }
                    continue;
                }
                var e = entryOf(name, unitDlc);
                e.PartsZh.Add(c.Zh ?? ""); e.PartsEn.Add(c.En ?? ""); e.PartsCls.Add(c.Cls ?? "");
            }
        }
        // ---- 师团配置并入单位条目 ----
        foreach (var kv in r.DivChanges) {
            string dlc = ""; DIV_DLC.TryGetValue(kv.Key, out dlc);
            string zhD = divCN.ContainsKey(kv.Key) ? divCN[kv.Key] : kv.Key;
            string enD = r.DivEn.ContainsKey(kv.Key) ? r.DivEn[kv.Key] : kv.Key;
            string divCoal = TldrCoal(kv.Key);
            foreach (var a in kv.Value) {
                if (a.RemovedFromDiv) {
                    var ug = r.UnitChanges.ContainsKey(a.Id ?? "") ? r.UnitChanges[a.Id ?? ""] : null;
                    if (ug == null || !ug.Removed) {
                        if (divCoal.Length > 0) {
                            string nm = a.Display ?? a.Id;
                            if (!displayCoal.ContainsKey(nm)) displayCoal[nm] = divCoal;
                            removedRows.Add(new TldrRemoved {
                                Coal = divCoal,
                                Zh = "<span class=\"tag del\"><span class=\"t-zh\">移出师团</span><span class=\"t-en\">Removed from division</span></span> " + Esc(nm) + "（" + zhD + "）",
                                En = "<span class=\"tag del\">Removed from division</span> " + Esc(nm) + " (" + enD + ")",
                                Dlc = dlc ?? ""
                            });
                        }
                    }
                    continue;
                }
                if (a.AddedToDiv) continue; // 加入师团不展示
                if (a.RuleChanges == null || a.RuleChanges.Count == 0) continue;
                string key = a.Display ?? a.Id;
                if (!displayCoal.ContainsKey(key)) displayCoal[key] = divCoal;
                foreach (var rc in a.RuleChanges) {
                    var e = entryOf(key, dlc);
                    string tkey = StripTags(rc.Zh) + "|" + StripTags(rc.En);
                    TldrRule rule;
                    if (!e.Rules.TryGetValue(tkey, out rule)) {
                        rule = new TldrRule { Zh = rc.Zh ?? "", En = rc.En ?? "", Cls = rc.Cls ?? "" };
                        e.Rules[tkey] = rule;
                    }
                    if (!rule.Divs.Contains(kv.Key)) { rule.Divs.Add(kv.Key); rule.DivsZh.Add(zhD); rule.DivsEn.Add(enD); }
                }
            }
        }
        // ---- 渲染 ----
        Func<string, string, string, string, string> RowHtml = (dlcAttr, cls, zhInner, enInner) => {
            return "<div class=\"chg" + (cls.Length > 0 ? " chg-" + cls : "") + "\" data-dlc=\"" + Esc(dlcAttr) + "\"><span class=\"t-zh\">" + zhInner + "</span><span class=\"t-en\">" + enInner + "</span></div>";
        };
        // ---- 新增师团 / 新增单位（省流版）----
        // “新师”（本版才出现的师团，如宿敌#8 的 RFA_VTK_42_multi / SOV_71_Tank_multi，今后
        // Tropic Storm 等新 DLC 师团同理）只概括一行“新增师团：xx”，不列其单位——新师在旧版
        // 没有可比数据，从零对比会把它整支队伍都判成“新增”，纯属刷屏。
        // “新增单位”只列出出现在至少一个“旧版已有师团”里的游戏级新单位；纯新师专属单位跳过。
        var newDivSet = new HashSet<string>();
        var newDivSorted = new List<string>();
        foreach (var d in r.DivAdded) {
            if (newDivSet.Add(d)) newDivSorted.Add(d);
        }
        newDivSorted.Sort(StringComparer.Ordinal);
        var newDivHtml = new Dictionary<string, string>(); // coal -> html（可多条，直接拼接）
        foreach (var d in newDivSorted) {
            string coal = TldrCoal(d);
            if (coal.Length == 0) continue;
            string cn = divCN.ContainsKey(d) ? divCN[d] : d;
            string enN = r.DivEn.ContainsKey(d) ? r.DivEn[d] : cn;
            string dlc = ""; DIV_DLC.TryGetValue(d, out dlc);
            string htmlRow = RowHtml(dlc ?? "", "good",
                "<span class=\"tag add\"><span class=\"t-zh\">新增师团</span><span class=\"t-en\">New division</span></span> <b>" + Esc(cn) + "</b>",
                "<span class=\"tag add\">New division</span> <b>" + Esc(enN) + "</b>");
            string cur; if (!newDivHtml.TryGetValue(coal, out cur)) cur = "";
            newDivHtml[coal] = cur + htmlRow;
        }
        var newUnitHtml = new Dictionary<string, string>(); // coal -> html（排序后拼接）
        var newUnitList = new List<KeyValuePair<string, UnitChange>>();
        var newUnitDlcById = new Dictionary<string, string>();
        foreach (var uc in r.UnitChanges.Values) {
            if (!uc.Added) continue;
            string coal = TldrCoal(uc.Country);
            if (coal.Length == 0) continue;
            // 该单位在新版所属师里，是否至少有一个旧版已有师（非新师）
            bool inExisting = false;
            foreach (var kv2 in r.NewDivUnits) {
                if (kv2.Value.Contains(uc.Id ?? "")) {
                    if (!newDivSet.Contains(kv2.Key) && !r.HiddenDivs.Contains(kv2.Key)) { inExisting = true; break; }
                }
            }
            if (!inExisting) continue; // 只属于新师（或未入师）→ 不列
            // DLC 归属 = 其所在【已有师团】（非新师）的 DLC（旧版归属查不到它，因为单位是新出的）
            var udlcSet = new HashSet<string>();
            foreach (var kv2 in r.NewDivUnits) {
                if (kv2.Value.Contains(uc.Id ?? "") && !newDivSet.Contains(kv2.Key) && !r.HiddenDivs.Contains(kv2.Key)) {
                    string dlc2;
                    if (DIV_DLC.TryGetValue(kv2.Key, out dlc2)) udlcSet.Add(dlc2);
                }
            }
            newUnitDlcById[uc.Id ?? ""] = string.Join(" ", udlcSet);
            newUnitList.Add(new KeyValuePair<string, UnitChange>((uc.Display ?? uc.Id ?? ""), uc));
        }
        newUnitList.Sort(delegate (KeyValuePair<string, UnitChange> a, KeyValuePair<string, UnitChange> b) { return string.CompareOrdinal(a.Key, b.Key); });
        foreach (var p in newUnitList) {
            var uc = p.Value;
            string coal = TldrCoal(uc.Country);
            string nm = uc.Display ?? uc.Id;
            string ctry = CountryCN(uc.Country);
            string ctryEn = CountryEN(uc.Country);
            string udlc = ""; newUnitDlcById.TryGetValue(uc.Id ?? "", out udlc);
            string htmlRow = RowHtml(udlc ?? "", "good",
                "<span class=\"tag add\"><span class=\"t-zh\">新增单位</span><span class=\"t-en\">New unit</span></span> <b>" + Esc(nm) + "</b>" + (ctry.Length > 0 ? "（" + Esc(ctry) + "）" : ""),
                "<span class=\"tag add\">New unit</span> <b>" + Esc(nm) + "</b>" + (ctryEn.Length > 0 ? " (" + Esc(ctryEn) + ")" : ""));
            string cur; if (!newUnitHtml.TryGetValue(coal, out cur)) cur = "";
            newUnitHtml[coal] = cur + htmlRow;
        }
        Func<string, string> renderCoal = (coal) => {
            var sb2 = new StringBuilder();
            string ndh; if (newDivHtml.TryGetValue(coal, out ndh)) sb2.Append(ndh);
            var entries = new List<TldrUnit>();
            foreach (var e in unitEntries.Values) {
                string c;
                if ((e.PartsZh.Count > 0 || e.Rules.Count > 0) && displayCoal.TryGetValue(e.Display, out c) && c == coal) entries.Add(e);
            }
            entries.Sort(delegate (TldrUnit a, TldrUnit b) { return string.CompareOrdinal(a.Display, b.Display); });
            foreach (var e in entries) {
                var zhSegs = new List<string>(); var enSegs = new List<string>(); var clsArr = new List<string>();
                for (int i = 0; i < e.PartsZh.Count; i++) { zhSegs.Add(e.PartsZh[i]); enSegs.Add(e.PartsEn[i]); clsArr.Add(e.PartsCls[i]); }
                foreach (var r2 in e.Rules.Values) {
                    if (r2.Divs.Count > 1) { zhSegs.Add(r2.Zh); enSegs.Add(r2.En); clsArr.Add(r2.Cls); }
                    else {
                        string zhN = r2.DivsZh.Count > 0 ? r2.DivsZh[0] : "";
                        string enN = r2.DivsEn.Count > 0 ? r2.DivsEn[0] : "";
                        zhSegs.Add(StripTags(r2.Zh) + "（" + zhN + "）");
                        enSegs.Add(StripTags(r2.En) + " (" + enN + ")");
                        clsArr.Add(r2.Cls);
                    }
                }
                if (zhSegs.Count == 0) continue;
                int goods = 0, bads = 0;
                foreach (var cl in clsArr) { if (cl == "good") goods++; else if (cl == "bad") bads++; }
                string cls = goods == bads ? "" : (goods > bads ? "good" : "bad");
                string dlcAttr = string.Join(" ", e.Dlc);
                sb2.Append(RowHtml(dlcAttr, cls, "<b>" + Esc(e.Display) + "</b>：" + string.Join("；", zhSegs), "<b>" + Esc(e.Display) + "</b>: " + string.Join("; ", enSegs)));
            }
            string nuh; if (newUnitHtml.TryGetValue(coal, out nuh)) sb2.Append(nuh);
            foreach (var rm in removedRows) if (rm.Coal == coal) sb2.Append(RowHtml(rm.Dlc, "bad", rm.Zh, rm.En));
            return sb2.ToString();
        };
        // 武器行（收集/提取/合并统一在 MergeWeaponRows，此处只渲染）
        var sbWpn = new StringBuilder();
        bool wpn = false;
        foreach (var m in MergeWeaponRows(r)) {
            string cls = m.Cls.Length > 0 ? " chg-" + m.Cls : "";
            string nameStr = JoinNames(m.Names, 4, "：");
            string dlcAttr = Esc(string.Join(" ", m.DlcSet));
            sbWpn.Append("<div class=\"chg").Append(cls).Append("\" data-dlc=\"").Append(dlcAttr)
                 .Append("\"><span class=\"t-zh\"><b>").Append(Esc(nameStr)).Append("</b>").Append(m.Zh)
                 .Append("</span><span class=\"t-en\"><b>").Append(Esc(nameStr)).Append("</b>").Append(m.En)
                 .Append("</span></div>");
            wpn = true;
        }
        var sb = new StringBuilder();
        string nato = renderCoal("NATO"), pact = renderCoal("PACT");
        if (nato.Length > 0) sb.Append("<div class=\"cat\"><span class=\"t-zh\">北约</span><span class=\"t-en\">NATO</span></div>").Append(nato);
        if (pact.Length > 0) sb.Append("<div class=\"cat\"><span class=\"t-zh\">华约</span><span class=\"t-en\">PACT</span></div>").Append(pact);
        if (wpn) sb.Append("<div class=\"cat\"><span class=\"t-zh\">武器改动</span><span class=\"t-en\">Weapons</span></div>").Append(sbWpn);
        return sb.ToString();
    }

    public static string RenderHtml(NoteResult r, string oldDir, string newDir, bool devMode) {
        return BuildHtml(r, oldDir, newDir, devMode);
    }

    static string BuildHtml(NoteResult r, string oldDir, string newDir, bool devMode) {
        var divCN = LoadDivNames();
        var flagData = FlagData();
        var flagCssSb = new StringBuilder();
        foreach (var kv in flagData) flagCssSb.Append(".flag-").Append(kv.Key).Append("{background-image:url('__RES__/Country_Flags/").Append(kv.Value).Append("');}");
        string flagCss = flagCssSb.ToString();
        // 4:3 原比例的旗帜按 contain 展示（不裁剪）。**按旗帜文件是否存在决定是否输出**：
        // 未随包分发的旗帜不会凭空出现一条规则，也就不会在报告里泄露"工具支持某国"。
        // 新增此类旗帜时在此登记；文件缺失则规则自动省略。
        var containCssSb = new StringBuilder();
        foreach (var kv in new[] { new[] { "country_albania", "country_albania.png" } }) {
            var p = Path.Combine(Path.GetDirectoryName(typeof(PatchNotesCore).Assembly.Location) ?? "", "Country_Flags", kv[1]);
            if (File.Exists(p)) containCssSb.Append(".flag-").Append(kv[0]).Append("{background-size:contain;background-repeat:no-repeat;}");
        }
        string flagContainCss = containCssSb.ToString();
        var cards = new StringBuilder();
        var divNameSet = new HashSet<string>();
        foreach (var k in r.DivChanges.Keys) divNameSet.Add(k);
        foreach (var k in r.DivCostChanges.Keys) divNameSet.Add(k);
        foreach (var k in r.DivAdded) divNameSet.Add(k);
        foreach (var k in r.DivRemoved) divNameSet.Add(k);
        var divNames = new List<string>(divNameSet);
        divNames.Sort(delegate (string a, string b) { int rank = CountryRank(a) - CountryRank(b); return rank != 0 ? rank : string.CompareOrdinal(a, b); });
        foreach (var div in divNames) {
            List<UnitChange> aff;
            var head = r.DivRemoved.Contains(div) ? "<span class=\"tag del\"><span class=\"t-zh\">师团移除</span><span class=\"t-en\">Division removed</span></span>" : (r.DivAdded.Contains(div) ? "<span class=\"tag add\"><span class=\"t-zh\">新增师团</span><span class=\"t-en\">New division</span></span>" : "");
            var body = new StringBuilder();
            Dictionary<string, List<Chg>> costDiff;
            r.DivCostChanges.TryGetValue(div, out costDiff);
            if (r.DivChanges.TryGetValue(div, out aff) || (costDiff != null && costDiff.Count > 0)) body.Append(GroupUnitsHtml(aff ?? new List<UnitChange>(), costDiff));
            else body.Append("<div class=\"none\"><span class=\"t-zh\">（无单位明细）</span><span class=\"t-en\">(No unit details)</span></div>");
            string cn;
            string cnen;
            var zhName = divCN.TryGetValue(div, out cn) ? cn : div;
            var enName = r.DivEn.TryGetValue(div, out cnen) ? cnen : zhName;
            var title = "<span class=\"t-zh\">" + Esc(zhName) + "</span><span class=\"t-en\">" + Esc(enName) + "</span>";
            string specFlag;
            SPECIAL_FLAGS.TryGetValue(div ?? "", out specFlag);
            string genFlag = FlagGenericFor(div);
            var flagHtml = specFlag != null
                ? "<span class=\"div-flag flag-special flag-" + specFlag.Substring(0, specFlag.Length - 4) + "\"></span><span class=\"div-flag flag-generic flag-" + genFlag.Substring(0, genFlag.Length - 4) + "\"></span>"
                : (genFlag != null ? "<span class=\"div-flag flag-" + genFlag.Substring(0, genFlag.Length - 4) + "\"></span>" : "");
            var flagBigHtml = specFlag != null
                ? "<span class=\"div-flag-big flag-special flag-" + specFlag.Substring(0, specFlag.Length - 4) + "\"></span><span class=\"div-flag-big flag-generic flag-" + genFlag.Substring(0, genFlag.Length - 4) + "\"></span>"
                : (genFlag != null ? "<span class=\"div-flag-big flag-" + genFlag.Substring(0, genFlag.Length - 4) + "\"></span>" : "");
            string em = EmblemFor(div);
            var emblemHtml = em != null ? "<span class=\"div-emblem\" style=\"background-image:url('__RES__/Division_Emblems/" + em + "')\"></span>" : "";
            cards.Append("<details class=\"div\" open data-dlc=\"").Append(DIV_DLC.ContainsKey(div ?? "") ? DIV_DLC[div] : "").Append("\">").Append(flagBigHtml).Append("<summary>").Append(flagHtml).Append("<span class=\"dname\">").Append(title).Append("</span>").Append(emblemHtml).Append(" ").Append(head);
            if (aff != null && aff.Count > 0) cards.Append(" <span class=\"dim\"><span class=\"t-zh\">").Append(aff.Count).Append(" 个单位受影响</span><span class=\"t-en\">").Append(aff.Count).Append(" units affected</span></span>");
            cards.Append("</summary><div class=\"body\">").Append(body.ToString()).Append("</div></details>");
        }
        var unitList = new List<UnitChange>();
        foreach (var uc in r.UnitChanges.Values) if (uc.Changes.Count > 0 || uc.Added || uc.Removed) unitList.Add(uc);
        unitList.Sort(delegate (UnitChange a, UnitChange b) {
            int c = CountryRank(a.Country) - CountryRank(b.Country); if (c != 0) return c;
            return string.CompareOrdinal(a.Display ?? "", b.Display ?? "");
        });
        var unitCards = new StringBuilder();
        foreach (var u in unitList) unitCards.Append(UnitHtml(u));

        var template = @"<!DOCTYPE html>
<html lang=""zh-CN"">
<head>
<meta charset=""UTF-8"">
<meta name=""viewport"" content=""width=device-width, initial-scale=1.0"">
<title>WARNO 补丁说明</title>
<style>
  :root { --bg:#10141a; --panel:rgba(25,31,40,0.85); --line:#2b3441; --txt:#dbe3ec; --dim:#8794a3; --acc:#e8c15a; --add:#7ec87e; --del:#e57373; --blue:#8ab8e8; }
  * { box-sizing:border-box; margin:0; padding:0; }
  html { background:var(--bg); }
  body { background:transparent; color:var(--txt); font-family:""Segoe UI"",""Microsoft YaHei"",sans-serif; padding:20px 26px 70px; }
  body::before { content:''; position:fixed; inset:0; z-index:-1; background:url('__RES__/assets/WARNOanime.jpg') center / cover no-repeat; -webkit-mask-image:linear-gradient(to bottom, rgba(0,0,0,0.4), rgba(0,0,0,0)); mask-image:linear-gradient(to bottom, rgba(0,0,0,0.4), rgba(0,0,0,0)); }
  h1 { font-size:24px; color:var(--acc); }
  .sub { color:var(--dim); font-size:13px; margin:6px 0 16px; }
  .stats { display:flex; gap:10px; flex-wrap:wrap; margin-bottom:16px; }
  .stat { background:var(--panel); border:1px solid var(--line); border-radius:8px; padding:9px 15px; min-width:96px; }
  .stat b { display:block; font-size:19px; }
  .stat span { font-size:12px; color:var(--dim); }
  .tabs { display:flex; gap:8px; margin-bottom:14px; }
  .tabs button { background:var(--panel); border:1px solid var(--line); color:var(--txt); border-radius:7px; padding:9px 20px; cursor:pointer; font-size:14px; }
  .tabs button.on { border-color:var(--acc); color:var(--acc); }
  .tab-desc { color:var(--dim); font-size:12.5px; margin:-6px 2px 12px; min-height:16px; }
  .toolbar { display:flex; gap:8px; margin-bottom:12px; flex-wrap:wrap; align-items:center; }
  .toolbar input { background:var(--panel); border:1px solid var(--line); color:var(--txt); border-radius:6px; padding:7px 10px; width:300px; }
  .toolbar button { background:var(--panel); border:1px solid var(--line); color:var(--txt); border-radius:6px; padding:6px 12px; cursor:pointer; }
  .toolbar button.on { border-color:var(--acc); color:var(--acc); }
  .toolbar button[data-f=""NATO""] { background:rgba(0,48,135,0.55); color:#e8f0ff; border-color:rgba(127,176,255,0.55); }
  .toolbar button[data-f=""NATO""]:hover { background:rgba(0,48,135,0.72); }
  .toolbar button[data-f=""NATO""].on { background:rgba(0,48,135,0.9); color:#fff; border-color:#7fb0ff; box-shadow:0 0 8px rgba(0,48,135,0.7); }
  .toolbar button[data-f=""PACT""] { background:rgba(213,43,30,0.55); color:#ffe9e6; border-color:rgba(255,140,130,0.55); }
  .toolbar button[data-f=""PACT""]:hover { background:rgba(213,43,30,0.72); }
  .toolbar button[data-f=""PACT""].on { background:rgba(213,43,30,0.9); color:#fff; border-color:#ff9a90; box-shadow:0 0 8px rgba(213,43,30,0.7); }
  .view { display:none; }
  .view.on { display:block; }
  details.div { background:var(--panel); border:1px solid var(--line); border-radius:8px; margin-bottom:8px; }
  .unit { background:rgba(25,31,40,0.5); border:1px solid var(--line); border-radius:8px; margin-bottom:8px; }
  details.div summary { cursor:pointer; padding:10px 14px; font-size:14.5px; user-select:none; }
  details.div summary:hover { background:#202936; }
  details.div { position:relative; overflow:hidden; }
  details.div summary, details.div .body { position:relative; z-index:1; }
  .div-flag { display:none; width:60px; height:30px; margin-right:6px; vertical-align:middle; opacity:0.85; border-radius:3px; background-size:cover; background-position:center; }
__FLAGCONTAINCSS__
  details.div:not([open]) .div-flag { display:inline-block; }
  .div-flag-big { display:none; position:absolute; left:0; top:0; width:512px; height:256px; opacity:0.45; z-index:0; pointer-events:none; background-size:contain; background-repeat:no-repeat; background-position:left top; }
  details.div[open] .div-flag-big { display:block; }
__FLAGCSS__
  .dname { font-weight:bold; }
  .body { padding:8px 14px 14px; border-top:1px solid var(--line); }
  .cat { font-size:11px; font-weight:bold; letter-spacing:1px; color:var(--acc); padding:8px 14px 2px 16px; }
  .div-emblem { display:inline-block; width:40px; height:40px; margin-left:8px; vertical-align:middle; background-size:cover; background-position:center; border-radius:4px; }
  .unit { margin:0 0 8px; }
  .uname { padding:7px 12px 3px; font-size:13.5px; }
  .uname code { color:var(--dim); font-size:12px; }
  .chg { padding:2px 12px 2px 26px; font-size:13px; line-height:1.7; color:#c9d4e0; }
  .chg b { color:var(--blue); font-weight:600; }
  .chg.rule { color:var(--acc); }
  .tag { font-size:11px; border-radius:4px; padding:1px 6px; margin-left:6px; }
  .tag.add { background:#17331c; color:var(--add); }
  .tag.del { background:#331a1a; color:var(--del); }
  .tag.tr { background:#1b2634; color:var(--blue); }
  /* 卡槽费用行：整行不变色，只给具体数字上色（降费/新增卡槽绿，涨费/移除卡槽红） */
  .chg.cost { font-weight:bold; }
  .chg.cost .cost-down { color:#7ec87e; }
  .chg.cost .cost-up { color:#e57373; }
  .dim { color:var(--dim); font-size:12px; }
  .none { color:var(--dim); font-size:12.5px; padding:8px; }
  #noMatch { color:var(--dim); padding:24px; text-align:center; display:none; }
  .lang-switch { position:fixed; top:14px; right:18px; z-index:40; display:flex; gap:6px; }
  .lang-switch button { background:var(--panel); border:1px solid var(--line); color:var(--txt); border-radius:6px; padding:5px 12px; cursor:pointer; font-size:13px; }
  .lang-switch button.on { border-color:var(--acc); color:var(--acc); }
  .lang-switch .back { display:flex; align-items:center; justify-content:center; background:var(--panel); border:1px solid var(--line); color:var(--txt); border-radius:6px; cursor:pointer; font-size:15px; text-decoration:none; user-select:none; padding:0 12px; }
  .lang-switch .back:hover { border-color:var(--acc); color:var(--acc); }
  .special-flag-toggle { position:fixed; top:56px; right:18px; z-index:20; display:flex; gap:6px; align-items:center; font-size:12px; color:var(--dim); cursor:pointer; user-select:none; background:rgba(25,31,40,0.7); padding:4px 10px; border-radius:6px; border:1px solid var(--line); }
  .special-flag-toggle input { width:14px; height:14px; accent-color:var(--acc); margin:0; }
  .flag-tip { position:absolute; top:calc(100% + 8px); right:0; z-index:30; background:rgba(25,31,40,0.97); border:1px solid var(--line); border-radius:6px; padding:6px 10px; font-size:12px; color:var(--txt); white-space:nowrap; opacity:0; pointer-events:none; transition:opacity 0.2s; }
  .special-flag-toggle:hover .flag-tip { opacity:1; transition-delay:1s; }
  /* DLC 选择下拉（师级视角专用，位于 CN/EN 语言按钮左侧） */
  .dlc-select { position:relative; z-index:20; }
  .dlc-btn { display:flex; align-items:center; gap:6px; background:var(--panel); border:1px solid var(--line); color:var(--txt); border-radius:6px; padding:5px 12px; cursor:pointer; font-size:13px; user-select:none; white-space:nowrap; }
  .dlc-btn:hover { border-color:var(--acc); color:var(--acc); }
  .dlc-btn .caret { font-size:10px; opacity:0.7; }
  .dlc-panel { position:fixed; top:52px; right:18px; z-index:30; display:none; background:rgba(25,31,40,0.97); border:1px solid var(--line); border-radius:8px; padding:8px 10px; min-width:230px; max-width:calc(100vw - 36px); max-height:60vh; overflow-y:auto; box-shadow:0 8px 24px rgba(0,0,0,0.45); }
  .dlc-select.open .dlc-panel { display:block; }
  .dlc-panel label { display:flex; align-items:center; gap:7px; padding:3px 2px; font-size:12.5px; color:var(--txt); cursor:pointer; white-space:nowrap; }
  .dlc-panel label:hover { background:#202936; }
  .dlc-panel input { width:14px; height:14px; accent-color:var(--acc); margin:0; flex:none; }
  .dlc-panel .dlc-none { margin-top:6px; padding-top:6px; border-top:1px solid var(--line); }
  .dlc-panel .dlc-none button { background:transparent; border:1px solid var(--line); color:var(--dim); border-radius:5px; padding:3px 10px; cursor:pointer; font-size:12px; width:100%; }
  .dlc-panel .dlc-none button:hover { color:var(--acc); border-color:var(--acc); }
  body:not(.special-flags) .flag-special { display: none !important; }
  body.special-flags .flag-generic { display: none !important; }
  .t-en { display:none; }
  .lang-en .t-zh { display:none; }
  .lang-en .t-en { display:inline; }
  .chg.chg-good { color:#7ec87e; }
  .chg.chg-bad { color:#e57373; }
  .chg.rule.chg-good { color:#7ec87e; }
  .chg.rule.chg-bad { color:#e57373; }
</style>
</head>
<body>
<div class=""lang-switch"">
  <div class=""dlc-select"" id=""dlcSelect"">
    <button class=""dlc-btn"" id=""dlcBtn"" type=""button""><span class=""t-zh"">选择：全部</span><span class=""t-en"">Select: All</span><span class=""caret"">▾</span></button>
    <div class=""dlc-panel"" id=""dlcPanel"">
      __DLCOPTIONS__
      <div class=""dlc-none""><button id=""dlcNone"" type=""button""><span class=""t-zh"">清除选择（显示全部）</span><span class=""t-en"">Clear (show all)</span></button></div>
    </div>
  </div>
  <button id=""langCN"" class=""on"">CN</button>
  <button id=""langEN"">EN</button>
  <a class=""back"" href=""index.html"" title=""返回主页"">←</a>
</div>
<label class=""special-flag-toggle""><input type=""checkbox"" id=""specialFlags""><span class=""t-zh"">启用特别旗帜</span><span class=""t-en"">Enable Special Flags</span><span class=""flag-tip""><span class=""t-zh"">为部分师团启用特殊旗帜背景</span><span class=""t-en"">Enables a special flag cover for certain divisions</span></span></label>
<h1><span class=""t-zh"">WARNO 补丁说明</span><span class=""t-en"">WARNO Patch Notes</span></h1>
<div class=""sub"">Created By FliegerRgt63 via Deepseek Harness/Deepseek V4</div>
<div class=""stats"">
  <div class=""stat""><b>__DIVS__</b><span><span class=""t-zh"">受影响师团</span><span class=""t-en"">Divisions affected</span></span></div>
  <div class=""stat""><b>__UNITS__</b><span><span class=""t-zh"">有变更单位</span><span class=""t-en"">Units changed</span></span></div>
  <div class=""stat""><b>__CHANGES__</b><span><span class=""t-zh"">条变更记录</span><span class=""t-en"">Change records</span></span></div>
</div>
<div class=""tabs"">
  <button id=""tabDiv"" class=""on""><span class=""t-zh"">师级视角</span><span class=""t-en"">Divisional</span></button>
  <button id=""tabUnit""><span class=""t-zh"">单项视角</span><span class=""t-en"">Individual Units</span></button>
  <button id=""tabTldr""><span class=""t-zh"">省流版</span><span class=""t-en"">TLDR</span></button>
</div>
<div class=""tab-desc"" id=""tabDesc"">
  <span class=""t-zh"">根据不同师团进行改动分类</span><span class=""t-en"">Balance changes sorted by divisions</span>
</div>
<div class=""toolbar"">
  <input id=""filter"" placeholder=""🔍 搜索单位 / 师团…"">
  <button data-f=""all"" class=""on""><span class=""t-zh"">全部</span><span class=""t-en"">All</span></button>
  <button data-f=""NATO""><span class=""t-zh"">北约</span><span class=""t-en"">NATO</span></button>
  <button data-f=""PACT""><span class=""t-zh"">华约</span><span class=""t-en"">PACT</span></button>
</div>
<div id=""noMatch""><span class=""t-zh"">没有匹配项。</span><span class=""t-en"">No matches.</span></div>
<div id=""viewDiv"" class=""view on""><div id=""divList"">__DIVCARDS__</div></div>
<div id=""viewUnit"" class=""view""><div id=""unitList"">__UNITCARDS__</div></div>
<div id=""viewTldr"" class=""view"">__TLDRCARDS__</div>
<script>
(function () {
  var mode = 'div';
  var filterEl = document.getElementById('filter');
  var coal = 'all';
  // ===== DLC 多选下拉 =====
  var dlcSel = document.getElementById('dlcSelect');
  var dlcBtn = document.getElementById('dlcBtn');
  var dlcPanel = document.getElementById('dlcPanel');
  var dlcChecks = Array.prototype.slice.call(dlcPanel.querySelectorAll('input[data-dlc]'));
  var dlcCount = dlcChecks.length;
  function selectedDlcs() {
    return dlcChecks.filter(function (c) { return c.checked; }).map(function (c) { return c.getAttribute('data-dlc'); });
  }
  function syncDlcBtn() {
    var n = selectedDlcs().length;
    var zh = n === 0 ? '选择：全部' : (n === dlcCount ? '选择：全部' : '选择：' + n + ' 项');
    var en = n === 0 ? 'Select: All' : (n === dlcCount ? 'Select: All' : 'Select: ' + n);
    dlcBtn.innerHTML = '<span class=""t-zh"">' + zh + '</span><span class=""t-en"">' + en + '</span><span class=""caret"">▾</span>';
  }
  dlcBtn.addEventListener('click', function () { dlcSel.classList.toggle('open'); });
  document.addEventListener('click', function (e) {
    if (!dlcSel.contains(e.target)) dlcSel.classList.remove('open');
  });
  dlcChecks.forEach(function (c) {
    c.addEventListener('change', function () { syncDlcBtn(); apply(); });
  });
  document.getElementById('dlcNone').addEventListener('click', function () {
    dlcChecks.forEach(function (c) { c.checked = false; });
    syncDlcBtn(); apply();
  });
  syncDlcBtn();
  // DLC 下拉仅师级视角显示
  function showDlc(show) { dlcSel.style.display = show ? '' : 'none'; }
  function setLang(l) {
    document.body.classList.toggle('lang-en', l === 'en');
    document.getElementById('langCN').classList.toggle('on', l !== 'en');
    document.getElementById('langEN').classList.toggle('on', l === 'en');
    filterEl.placeholder = l === 'en' ? 'Search units / divisions…' : '搜索单位 / 师团…';
    try { localStorage.setItem('warno-lang', l); } catch (e) {}
  }
  document.getElementById('langCN').addEventListener('click', function () { setLang('zh'); });
  document.getElementById('langEN').addEventListener('click', function () { setLang('en'); });
  var savedLang = (function () { try { return localStorage.getItem('warno-lang'); } catch (e) { return null; } })();
  setLang(savedLang === 'en' ? 'en' : 'zh');
  function syncSpecialFlags() {
    var el = document.getElementById('specialFlags');
    document.body.classList.toggle('special-flags', el.checked);
    try { localStorage.setItem('warno-special-flags', el.checked ? '1' : '0'); } catch (e) {}
  }
  document.getElementById('specialFlags').addEventListener('change', syncSpecialFlags);
  var savedSf = (function () { try { return localStorage.getItem('warno-special-flags'); } catch (e) { return null; } })();
  document.getElementById('specialFlags').checked = savedSf === '1';
  syncSpecialFlags();
  var NATO = ['US','UK','FR','RFA','NL','BEL','LUX','ESP','CAN','DK','COL','BRZ','SWI'];
  var PACT = ['SOV','DDR','POL','TCH','CUB','VEN'];
  function coalOk(c) {
    if (coal === 'all') return true;
    return (coal === 'NATO' ? NATO : PACT).indexOf(c) >= 0;
  }
  // 视角说明（显示于 tab 下方）
  var TAB_DESC = {
    div:  '<span class=""t-zh"">根据不同师团进行改动分类</span><span class=""t-en"">Balance changes sorted by divisions</span>',
    unit: '<span class=""t-zh"">按单位逐个列出改动</span><span class=""t-en"">Balance changes sorted by units</span>',
    tldr: '<span class=""t-zh"">按北约 / 华约 / 武器改动归纳要点</span><span class=""t-en"">Key changes grouped by NATO / PACT / Weapons</span>',
  };
  function setDesc(m) { document.getElementById('tabDesc').innerHTML = TAB_DESC[m] || ''; }
  function setMode(m) {
    mode = m;
    var views = { div: 'viewDiv', unit: 'viewUnit', tldr: 'viewTldr' };
    var tabs = { div: 'tabDiv', unit: 'tabUnit', tldr: 'tabTldr' };
    Object.keys(views).forEach(function (k) {
      document.getElementById(views[k]).classList.toggle('on', k === m);
      document.getElementById(tabs[k]).classList.toggle('on', k === m);
    });
    setDesc(m);
    var tldrMode = m === 'tldr';
    Array.prototype.slice.call(document.querySelectorAll('.toolbar button[data-f]')).forEach(function (b) {
      b.style.display = tldrMode ? 'none' : '';
      if (tldrMode && b.getAttribute('data-f') !== 'all') b.classList.remove('on');
    });
    if (tldrMode) { coal = 'all'; document.querySelector('.toolbar button[data-f=""all""]').classList.add('on'); }
    document.getElementById('filter').placeholder = tldrMode
      ? (document.body.classList.contains('lang-en') ? 'Search key changes…' : '搜索要点…')
      : (document.body.classList.contains('lang-en') ? 'Search units / divisions…' : '搜索单位 / 师团…');
    showDlc(true);
    apply();
  }
  function dlcHit(dlcAttr) {
    var sel = selectedDlcs();
    if (!sel.length) return true;
    var list = String(dlcAttr || '').split(/\s+/).filter(Boolean);
    if (!list.length) return false; // 空归属（未登记 DLC 的师团/非多人师单位）：选中具体 DLC 时不显示
    for (var i = 0; i < list.length; i++) if (sel.indexOf(list[i]) >= 0) return true;
    return false;
  }
  function apply() {
    var q = filterEl.value.trim().toLowerCase();
    var root = mode === 'div' ? document.getElementById('divList') : (mode === 'unit' ? document.getElementById('unitList') : document.getElementById('viewTldr'));
    var dlcs = selectedDlcs();
    var shown = 0;
    if (mode === 'div') {
      var divs = root.querySelectorAll('details.div');
      divs.forEach(function (d) {
        var dname = (d.textContent || '').toLowerCase();
        var dNameMatch = dname.indexOf(q) >= 0;
        var units = d.querySelectorAll('.unit');
        var visible = 0;
        units.forEach(function (u) {
          var uname = (u.textContent || '').toLowerCase();
          var uok = (dNameMatch || uname.indexOf(q) >= 0) && coalOk(u.getAttribute('data-country') || '');
          u.style.display = uok ? '' : 'none';
          if (uok) visible++;
        });
        var dlcOk = !dlcs.length || dlcs.indexOf(d.getAttribute('data-dlc') || '') >= 0;
        var dOk = (dNameMatch || visible > 0) && (coal === 'all' || visible > 0) && dlcOk;
        d.style.display = dOk ? '' : 'none';
        if (dOk) shown++;
      });
    } else if (mode === 'unit') {
      root.querySelectorAll('.unit').forEach(function (u) {
        var uname = (u.textContent || '').toLowerCase();
        var ok = (!q || uname.indexOf(q) >= 0) && coalOk(u.getAttribute('data-country') || '');
        u.style.display = ok ? '' : 'none';
        if (ok) shown++;
      });
    } else {
      var sections = Array.prototype.slice.call(root.querySelectorAll('.cat'));
      sections.forEach(function (cat) {
        var rows = [];
        var sib = cat.nextSibling;
        while (sib) {
          if (sib.nodeType === 1 && sib.classList && sib.classList.contains('cat')) break;
          if (sib.nodeType === 1 && sib.classList && sib.classList.contains('chg')) rows.push(sib);
          sib = sib.nextSibling;
        }
        var any = false;
        rows.forEach(function (r) {
          var ok = (!q || (r.textContent || '').toLowerCase().indexOf(q) >= 0) && dlcHit(r.getAttribute('data-dlc'));
          r.style.display = ok ? '' : 'none';
          if (ok) any = true;
        });
        cat.style.display = any ? '' : 'none';
        if (any) shown++;
      });
    }
    document.getElementById('noMatch').style.display = shown ? 'none' : 'block';
  }
  filterEl.addEventListener('input', apply);
  document.getElementById('tabDiv').addEventListener('click', function () { setMode('div'); });
  document.getElementById('tabUnit').addEventListener('click', function () { setMode('unit'); });
  document.getElementById('tabTldr').addEventListener('click', function () { setMode('tldr'); });
  Array.prototype.slice.call(document.querySelectorAll('.toolbar button[data-f]')).forEach(function (b) {
    b.addEventListener('click', function () {
      if (mode === 'tldr') return;
      coal = b.getAttribute('data-f');
      Array.prototype.slice.call(document.querySelectorAll('.toolbar button[data-f]')).forEach(function (x) { x.classList.remove('on'); });
      b.classList.add('on');
      apply();
    });
  });
})();
</script>
</body>
</html>";
        template = template.Replace("__OLDDIR__", Esc(oldDir)).Replace("__NEWDIR__", Esc(newDir))
            .Replace("__DIVS__", r.StatDivs.ToString()).Replace("__UNITS__", r.StatUnits.ToString()).Replace("__CHANGES__", r.StatChanges.ToString())
            .Replace("__DIVCARDS__", cards.ToString()).Replace("__UNITCARDS__", unitCards.ToString()).Replace("__FLAGCSS__", flagCss).Replace("__FLAGCONTAINCSS__", flagContainCss)
            .Replace("__DLCOPTIONS__", DlcOptionsHtml(devMode));
        string tldr = TldrHtml(r, divCN);
        template = template.Replace("__TLDRCARDS__", tldr.Length > 0 ? tldr : "<div class=\"none\"><span class=\"t-zh\">两个版本之间没有可总结的平衡改动。</span><span class=\"t-en\">No balance changes to summarize between versions.</span></div>");
        return template;
    }
}
