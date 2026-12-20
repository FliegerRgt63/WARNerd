using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

/// <summary>Public-only, release-mode PatchCore audit. Synthetic private fixtures stay under the isolated output root.</summary>
public static class PatchCorePublicAudit
{
    static readonly List<string> Lines = new List<string>();
    static int Failures;
    static string Root, OutDir, ExeDir, StableRoot;
    static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
    static JavaScriptSerializer Json = new JavaScriptSerializer();
    static void Log(string s) { string line=DateTime.Now.ToString("HH:mm:ss.fff")+" "+s; Lines.Add(line); Console.WriteLine(line); }
    static void Check(string label, bool ok) { Log((ok ? "PASS " : "FAIL ") + label); if(!ok) Failures++; }
    static string Sha(string path) { using(var sha=SHA256.Create()) using(var fs=File.OpenRead(path)){return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-","").ToLowerInvariant();} }
    static string ShaText(string s) { return ShaBytes(Utf8.GetBytes(s)); }
    static string ShaBytes(byte[] b) { using(var sha=SHA256.Create()){return BitConverter.ToString(sha.ComputeHash(b)).Replace("-","").ToLowerInvariant();} }
    static object Field(Dictionary<string,object> d,string k){object v; return d!=null && d.TryGetValue(k,out v)?v:null;}
    static Dictionary<string,object> Obj(Dictionary<string,object> d,string k){return Field(d,k) as Dictionary<string,object>;}
    static IList Arr(Dictionary<string,object> d,string k){return Field(d,k) as IList;}
    static bool IsTrue(Dictionary<string,object> d,string k){object v=Field(d,k);return v is bool && (bool)v;}
    static int Int(Dictionary<string,object> d,string k){object v=Field(d,k);return v==null?0:Convert.ToInt32(v,CultureInfo.InvariantCulture);}
    static void ResetPrivate(string file){ if(file==null)Environment.SetEnvironmentVariable("WARNERD_UNRELEASED_DLC_FILE",null);else Environment.SetEnvironmentVariable("WARNERD_UNRELEASED_DLC_FILE",file); PatchNotesCore.ReloadUnreleasedConfig(); }
    static bool ThrowsPolicy(Action a, string expected){
        try{a();return false;}catch(InvalidOperationException ex){return expected==null || ex.Message.IndexOf(expected,StringComparison.Ordinal)>=0;}catch(TargetInvocationLike ex){return ex.Message.IndexOf(expected??"",StringComparison.Ordinal)>=0;}
    }
    // Small wrapper so the helper remains C# 5 compatible without catching unrelated exceptions.
    class TargetInvocationLike : Exception { public TargetInvocationLike(string m):base(m){} }
    static string SourceDir(string name){string p=Path.Combine(StableRoot,name);if(!Directory.Exists(p))throw new Exception("missing stable fixture "+name);return p;}
    static void CheckManifest(string label,string path){
        Check(label+" manifest exists",File.Exists(path)); if(!File.Exists(path))return;
        Dictionary<string,object> m=Json.DeserializeObject(File.ReadAllText(path,Encoding.UTF8)) as Dictionary<string,object>;
        Check(label+" schema/mode",m!=null && Convert.ToString(Field(m,"schema"))=="warnerd-build-manifest-v1" && Convert.ToString(Field(m,"mode"))==(label=="PT11-standard"?"standard":"dpi"));
        Check(label+" compiler zero/clean",m!=null && Int(m,"compiler_exit_code")==0 && Int(m,"warning_count")==0 && Int(m,"error_count")==0 && IsTrue(m,"worktree_clean"));
        string exe=Convert.ToString(Field(m,"exe_path")); string recorded=Convert.ToString(Field(m,"exe_sha256"));
        Check(label+" actual exe hash", !string.IsNullOrEmpty(exe) && File.Exists(exe) && string.Equals(Sha(exe),recorded,StringComparison.OrdinalIgnoreCase));
        Check(label+" policy fields",m!=null && Convert.ToString(Field(m,"public_policy_version"))=="public-visibility-policy-v1" && Convert.ToString(Field(m,"inputs_manifest_sha256")).Length==64 && Convert.ToString(Field(m,"compiler_args_sha256")).Length==64 && Convert.ToString(Field(m,"compiler_version")).Length>0);
    }
    static void T04(Dictionary<string,object> doc){
        string[] valid={"entity_added","entity_removed","stat_change","rule_change","weapon_change","slot_cost_change","division_unit_added","division_unit_removed"};
        int badKind=0,badEntity=0,entries=0; Dictionary<string,object> tldr=Obj(doc,"tldr"); IList sections=tldr==null?null:Arr(tldr,"sections");
        if(sections==null){Check("PT04 tldr sections",false);return;}
        foreach(object so in sections){Dictionary<string,object> s=so as Dictionary<string,object>;IList es=s==null?null:Arr(s,"entries");if(es==null)continue;
            foreach(object eo in es){Dictionary<string,object> e=eo as Dictionary<string,object>;if(e==null)continue;entries++;string kind=Convert.ToString(Field(e,"changeKind"));bool okKind=false;foreach(string v in valid)if(v==kind)okKind=true;if(!okKind)badKind++;
                string type=Convert.ToString(Field(e,"entityType"));string zh=Convert.ToString(Field(e,"zh"))+" "+Convert.ToString(Field(e,"en"));
                if(kind=="entity_added"&&(zh.IndexOf("专长",StringComparison.Ordinal)>=0||zh.IndexOf("运输载具",StringComparison.Ordinal)>=0||zh.IndexOf("卡数",StringComparison.Ordinal)>=0||zh.IndexOf("基础数量",StringComparison.Ordinal)>=0||zh.IndexOf("数量曲线",StringComparison.Ordinal)>=0||zh.IndexOf("Specialty",StringComparison.OrdinalIgnoreCase)>=0||zh.IndexOf("Transports",StringComparison.OrdinalIgnoreCase)>=0))badEntity++;
                if(type=="weapon"&&kind!="weapon_change")badEntity++;
            }
        }
        Log("PT04 entries="+entries+" badKind="+badKind+" badEntity="+badEntity);Check("PT04 change-kind",entries>0&&badKind==0);Check("PT04 entity-vs-attribute",badEntity==0);
    }
    static void T13(Dictionary<string,object> doc){
        int multiCountry=0,multiUnit=0,entries=0,badCountry=0;Dictionary<string,object> tldr=Obj(doc,"tldr");IList sections=tldr==null?null:Arr(tldr,"sections");
        if(sections==null){Check("PT13 tldr sections",false);return;}
        foreach(object so in sections){Dictionary<string,object> s=so as Dictionary<string,object>;IList es=s==null?null:Arr(s,"entries");if(es==null)continue;
            foreach(object eo in es){Dictionary<string,object> e=eo as Dictionary<string,object>;if(e==null)continue;entries++;IList rc=Arr(e,"relatedCountries"),ru=Arr(e,"relatedUnitIds");if(rc!=null&&rc.Count>1)multiCountry++;if(ru!=null&&ru.Count>1)multiUnit++;string type=Convert.ToString(Field(e,"entityType"));if((type=="division"||type=="unit")&&string.IsNullOrEmpty(Convert.ToString(Field(e,"entityCountry"))))badCountry++;}
        }
        Log("PT13 entries="+entries+" multiCountry="+multiCountry+" multiUnit="+multiUnit+" missingCountry="+badCountry);
        Check("PT13 country metadata",badCountry==0);Check("PT13 cross/shared metadata",entries>0&&(multiCountry>0||multiUnit>0));
    }
    static void T14(Dictionary<string,object> doc,string tag){
        HashSet<string> unitIds=new HashSet<string>(StringComparer.Ordinal),divIds=new HashSet<string>(StringComparer.Ordinal);IList units=Arr(doc,"units"),refs=Arr(doc,"divisionUnitRefs"),divs=Arr(doc,"divisions");
        if(units!=null)foreach(object o in units){Dictionary<string,object> u=o as Dictionary<string,object>;if(u!=null)unitIds.Add(Convert.ToString(Field(u,"id")));}
        if(refs!=null)foreach(object o in refs){Dictionary<string,object> u=o as Dictionary<string,object>;if(u!=null)unitIds.Add(Convert.ToString(Field(u,"id")));}
        int dangling=0;
        if(divs!=null)foreach(object o in divs){Dictionary<string,object> d=o as Dictionary<string,object>;if(d==null)continue;divIds.Add(Convert.ToString(Field(d,"id")));IList du=Arr(d,"units");if(du!=null)foreach(object uo in du){Dictionary<string,object> u=uo as Dictionary<string,object>;if(u!=null&&!unitIds.Contains(Convert.ToString(Field(u,"id"))))dangling++;}}
        Dictionary<string,object> tldr=Obj(doc,"tldr");IList sections=tldr==null?null:Arr(tldr,"sections");
        if(sections!=null)foreach(object so in sections){Dictionary<string,object> s=so as Dictionary<string,object>;IList es=s==null?null:Arr(s,"entries");if(es==null)continue;foreach(object eo in es){Dictionary<string,object> e=eo as Dictionary<string,object>;if(e==null)continue;IList rd=Arr(e,"relatedDivisionIds"),ru=Arr(e,"relatedUnitIds");if(rd!=null)foreach(object x in rd)if(!divIds.Contains(Convert.ToString(x)))dangling++;if(ru!=null)foreach(object x in ru)if(!unitIds.Contains(Convert.ToString(x)))dangling++;}}
        Check("PT14 zero-dangling "+tag,dangling==0);
        Dictionary<string,object> back=Json.DeserializeObject(Json.Serialize(doc)) as Dictionary<string,object>;
        Check("PT14 roundtrip "+tag,back!=null&&Convert.ToString(Field(back,"schemaVersion"))=="warnerd-patch-diff-v2.2");
    }
    public static int Main(string[] args)
    {
        ExeDir=AppDomain.CurrentDomain.BaseDirectory; OutDir=ExeDir;
        var cleanup=new List<string>(); string syntheticDir=null;
        string logPath=Path.Combine(OutDir,"patchcore-public-audit.log");
        try{
            if(args.Length<5)throw new Exception("usage: root outDir standardManifest dpiManifest hostCheckEvidence");
            Root=Path.GetFullPath(args[0]);OutDir=Path.GetFullPath(args[1]);if(!OutDir.StartsWith(Root.TrimEnd('\\')+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new Exception("output outside worktree");
            Directory.CreateDirectory(OutDir);logPath=Path.Combine(OutDir,"patchcore-public-audit.log");
            StableRoot=Environment.GetEnvironmentVariable("WARNERD_STABLE_PUBLIC_ROOT");
            if(string.IsNullOrWhiteSpace(StableRoot)||!Directory.Exists(StableRoot))throw new Exception("WARNERD_STABLE_PUBLIC_ROOT is required for frozen public fixtures");
            Json.MaxJsonLength=128*1024*1024;
            Environment.SetEnvironmentVariable("WARNERD_UNRELEASED_DLC_FILE",null);Environment.SetEnvironmentVariable("WARNERD_REQUIRE_EXTERNAL_PUBLIC_POLICY",null);Environment.SetEnvironmentVariable("WARNERD_NO_PATCH_CACHE",null);
            PatchNotesCore.ReloadPublicPolicyForTest();
            string dsOld=SourceDir("20260825v1_stable"),dsNew=SourceDir("20260827v1_stable"),ds3=SourceDir("20261209v1_Stable");
            Log("public stable fixtures: "+Path.GetFileName(dsOld)+" -> "+Path.GetFileName(dsNew)+" -> "+Path.GetFileName(ds3));
            // PT01 public compare (no devMode, no private overrides).
            Stopwatch sw=Stopwatch.StartNew();string html1;PatchNotesCore.NoteResult r1=PatchNotesCore.Compare(dsOld,dsNew,out html1,false);long cold1=sw.ElapsedMilliseconds;
            Log("PT01 compare-ms="+cold1+" html="+(html1==null?0:html1.Length)+" stats="+(r1==null?"null":("divs="+r1.StatDivs+" units="+r1.StatUnits)));
            Check("PT01 result",r1!=null&&html1!=null&&html1.Length>10000);Check("PT01 public stats",r1!=null&&r1.StatDivs>0&&r1.StatUnits>0);Check("PT01 no hidden list in release",r1!=null&&(r1.HiddenDivs==null||r1.HiddenDivs.Count==0));
            // PT02 second public release compare (no stale private 3437 assertion).
            sw=Stopwatch.StartNew();string html2;PatchNotesCore.NoteResult r2=PatchNotesCore.Compare(dsNew,ds3,out html2,false);long cold2=sw.ElapsedMilliseconds;
            Log("PT02 compare-ms="+cold2+" html="+(html2==null?0:html2.Length)+" stats="+(r2==null?"null":("divs="+r2.StatDivs+" units="+r2.StatUnits)));
            Check("PT02 result",r2!=null&&html2!=null&&html2.Length>10000);Check("PT02 positive public stats",r2!=null&&r2.StatDivs>0&&r2.StatUnits>0);
            Dictionary<string,string> divCN=PatchNotesCore.LoadDivisionNames();
            Dictionary<string,object> doc1=PatchNotesCore.BuildDiffDocument(r1,"20260825v1_stable","20260827v1_stable",dsOld,dsNew,false,divCN);
            Dictionary<string,object> doc2=PatchNotesCore.BuildDiffDocument(r2,"20260827v1_stable","20261209v1_Stable",dsNew,ds3,false,divCN);
            string j1=Json.Serialize(doc1),j2=Json.Serialize(doc2);string f1=Path.Combine(OutDir,"public-diff-20260825-to-20260827.json"),f2=Path.Combine(OutDir,"public-diff-20260827-to-20261209.json");
            File.WriteAllText(f1,j1,Utf8);File.WriteAllText(f2,j2,Utf8);Log("json "+Path.GetFileName(f1)+" bytes="+new FileInfo(f1).Length);Log("json "+Path.GetFileName(f2)+" bytes="+new FileInfo(f2).Length);
            Check("PT03 deterministic-json",j1==Json.Serialize(PatchNotesCore.BuildDiffDocument(r1,"20260825v1_stable","20260827v1_stable",dsOld,dsNew,false,divCN)));
            T04(doc1);T13(doc1);T14(Json.DeserializeObject(File.ReadAllText(f1,Encoding.UTF8)) as Dictionary<string,object>,"public-DS1");T14(Json.DeserializeObject(File.ReadAllText(f2,Encoding.UTF8)) as Dictionary<string,object>,"public-DS2");
            Check("PT06 legacy-html",html1!=null&&html1.IndexOf("data-dlc",StringComparison.Ordinal)>=0&&html1.TrimEnd().EndsWith("</html>",StringComparison.OrdinalIgnoreCase));
            // PT07-PT10 isolated cache lifecycle.
            string cacheDir=Path.Combine(OutDir,"cache-test");if(Directory.Exists(cacheDir))Directory.Delete(cacheDir,true);Directory.CreateDirectory(cacheDir);cleanup.Add(cacheDir);
            sw=Stopwatch.StartNew();bool saved=PatchDiffCache.Save(cacheDir,"20260825v1_stable","20260827v1_stable",dsOld,dsNew,false,r1);long saveMs=sw.ElapsedMilliseconds;sw.Restart();PatchNotesCore.NoteResult hit;string err;bool ok=PatchDiffCache.TryLoad(cacheDir,"20260825v1_stable","20260827v1_stable",dsOld,dsNew,false,out hit,out err);long hitMs=sw.ElapsedMilliseconds;
            Check("PT07 cache-save",saved);Check("PT08 cache-hit",ok&&hit!=null);Check("PT08 cache-hit-fast",hitMs<1000);Log("cache saveMs="+saveMs+" hitMs="+hitMs+" err="+(err??"-"));
            if(ok&&hit!=null){Check("PT08 cache-deep-equal",Json.Serialize(PatchNotesCore.BuildDiffDocument(r1,"20260825v1_stable","20260827v1_stable",dsOld,dsNew,false,divCN))==Json.Serialize(PatchNotesCore.BuildDiffDocument(hit,"20260825v1_stable","20260827v1_stable",dsOld,dsNew,false,divCN)));Check("PT08 cache-html-equal",PatchNotesCore.RenderHtml(hit,dsOld,dsNew,false)==html1);}
            string cacheFile=PatchDiffCache.FileFor(cacheDir,"20260825v1_stable","20260827v1_stable",dsOld,dsNew,false);Check("PT08 cache-v6-file",Path.GetFileName(cacheFile).Contains("__rel__"));File.WriteAllText(cacheFile,"{broken",Encoding.UTF8);Check("PT09 corrupt-fallback",!PatchDiffCache.TryLoad(cacheDir,"20260825v1_stable","20260827v1_stable",dsOld,dsNew,false,out hit,out err));Check("PT09 corrupt-removed",!File.Exists(cacheFile));Check("PT09 recover",PatchDiffCache.Save(cacheDir,"20260825v1_stable","20260827v1_stable",dsOld,dsNew,false,r1)&&PatchDiffCache.TryLoad(cacheDir,"20260825v1_stable","20260827v1_stable",dsOld,dsNew,false,out hit,out err));
            Environment.SetEnvironmentVariable("WARNERD_NO_PATCH_CACHE","1");try{Check("PT10 disabled read",!PatchDiffCache.TryLoad(cacheDir,"20260825v1_stable","20260827v1_stable",dsOld,dsNew,false,out hit,out err));Check("PT10 disabled write",!PatchDiffCache.Save(cacheDir,"20260825v1_stable","20260827v1_stable",dsOld,dsNew,false,r1));}finally{Environment.SetEnvironmentVariable("WARNERD_NO_PATCH_CACHE",null);}
            string noCacheHtml;Check("PT10 no-cache",PatchNotesCore.Compare(dsOld,dsNew,out noCacheHtml,false)!=null);
            // PT05 synthetic explicit private injection is visible only to dev-mode catalog, never release/whitelist.
            syntheticDir=Path.Combine(OutDir,"fixtures");Directory.CreateDirectory(syntheticDir);cleanup.Add(syntheticDir);
            string good=Path.Combine(syntheticDir,"synth-private-policy.txt");File.WriteAllText(good,"# synthetic fixture only\ndlc|fixture-private-dlc|合成私有包|Fixture Private Pack\ndiv|SYNTH_Private_Division|fixture-private-dlc\r\n",Utf8);
            Environment.SetEnvironmentVariable("WARNERD_UNRELEASED_DLC_FILE",good);PatchNotesCore.ReloadUnreleasedConfig();PatchNotesCore.EnsureVisibilityPolicyReady(false);
            bool relContains=false;foreach(Dictionary<string,object> d in PatchNotesCore.BuildDlcCatalog(false))if(Convert.ToString(Field(d,"id"))=="fixture-private-dlc")relContains=true;
            bool devContains=false;foreach(Dictionary<string,object> d in PatchNotesCore.BuildDlcCatalog(true))if(Convert.ToString(Field(d,"id"))=="fixture-private-dlc")devContains=true;
            Check("PT05 explicit synthetic override loaded",Path.GetFullPath(good)==PatchNotesCore.ActivePrivatePolicyPath);Check("PT05 hidden from release catalog",!relContains);Check("PT05 visible in dev catalog",devContains);Check("PT05 synthetic not in released whitelist",!PatchNotesCore.IsReleasedDivision("SYNTH_Private_Division"));
            Environment.SetEnvironmentVariable("WARNERD_UNRELEASED_DLC_FILE",null);PatchNotesCore.ReloadUnreleasedConfig();
            // P01 embedded released-only policy.
            Check("P01 embedded offline mode",PublicVisibilityPolicy.ActiveMode=="embedded-offline");Check("P01 released counts 16/79",PublicVisibilityPolicy.DlcDefs().Length==16&&PatchNotesCore.ReleasedDivisionCount==79&&divCN.Count==79&&PublicVisibilityPolicy.EnNames().Count==2);Check("P01 policy fingerprint has version and 3 hashes",PublicVisibilityPolicy.Fingerprint.Contains("public-visibility-policy-v1")&&PublicVisibilityPolicy.Fingerprint.Contains(PublicVisibilityPolicy.JsonSha256)&&PublicVisibilityPolicy.Fingerprint.Contains(PublicVisibilityPolicy.ZhSha256)&&PublicVisibilityPolicy.Fingerprint.Contains(PublicVisibilityPolicy.EnSha256));
            // P02 default has no private policy path.
            Check("P02 default no private override",PatchNotesCore.ActivePrivatePolicyPath==null&&PatchNotesCore.LastPolicyError==null);Check("P02 default formal ready",ThrowsPolicy(delegate{PatchNotesCore.EnsureVisibilityPolicyReady(false);},null)==false);
            // P03 explicit missing path fail closed.
            string missing=Path.Combine(syntheticDir,"does-not-exist.txt");Environment.SetEnvironmentVariable("WARNERD_UNRELEASED_DLC_FILE",missing);PatchNotesCore.ReloadUnreleasedConfig();Check("P03 missing explicit path blocked",ThrowsPolicy(delegate{PatchNotesCore.EnsureVisibilityPolicyReady(false);},"不存在"));Environment.SetEnvironmentVariable("WARNERD_UNRELEASED_DLC_FILE",null);PatchNotesCore.ReloadUnreleasedConfig();
            // P04 malformed explicit file fail closed.
            string bad=Path.Combine(syntheticDir,"synth-malformed-policy.txt");File.WriteAllText(bad,"dlc|broken|only-three-fields\r\n",Utf8);Environment.SetEnvironmentVariable("WARNERD_UNRELEASED_DLC_FILE",bad);PatchNotesCore.ReloadUnreleasedConfig();Check("P04 malformed explicit path blocked",ThrowsPolicy(delegate{PatchNotesCore.EnsureVisibilityPolicyReady(false);},"格式错误"));Environment.SetEnvironmentVariable("WARNERD_UNRELEASED_DLC_FILE",null);PatchNotesCore.ReloadUnreleasedConfig();
            // P05 released whitelist conflict fail closed, both division and DLC conflict.
            string conflict=Path.Combine(syntheticDir,"synth-conflict-policy.txt");File.WriteAllText(conflict,"dlc|fixture-private-dlc|合成私有包|Fixture Private Pack\ndlc|vanilla|X|X\r\n",Utf8);Environment.SetEnvironmentVariable("WARNERD_UNRELEASED_DLC_FILE",conflict);PatchNotesCore.ReloadUnreleasedConfig();Check("P05 released DLC conflict blocked",ThrowsPolicy(delegate{PatchNotesCore.EnsureVisibilityPolicyReady(false);},"白名单冲突"));
            File.WriteAllText(conflict,"dlc|fixture-private-dlc|合成私有包|Fixture Private Pack\ndiv|US_26th_Inf_multi|fixture-private-dlc\r\n",Utf8);PatchNotesCore.ReloadUnreleasedConfig();Check("P05 released division conflict blocked",ThrowsPolicy(delegate{PatchNotesCore.EnsureVisibilityPolicyReady(false);},"白名单冲突"));Environment.SetEnvironmentVariable("WARNERD_UNRELEASED_DLC_FILE",null);PatchNotesCore.ReloadUnreleasedConfig();
            // P06 no implicit parent/co-located lookup (decoy uses a non-forbidden synthetic filename).
            string decoy=Path.Combine(ExeDir,"decoy-private.txt");File.WriteAllText(decoy,"dlc|fixture-private-dlc|合成私有包|Fixture Private Pack\ndiv|SYNTH_Decoy_Division|fixture-private-dlc\r\n",Utf8);cleanup.Add(decoy);PatchNotesCore.ReloadUnreleasedConfig();Check("P06 no implicit search path",PatchNotesCore.ActivePrivatePolicyPath==null&&!ContainsDlc(false,"fixture-private-dlc")&&Ready());
            // P07 cache schema/fingerprint. Valid cache already round-tripped above; verify v6 contract and changed policy state.
            Check("P07 cache schema v6",PatchDiffCache.CacheSchema=="patch-cache-v6");string fpRel=PatchNotesCore.PolicyFingerprint(false),fpDev=PatchNotesCore.PolicyFingerprint(true);Check("P07 fingerprint includes policy version and all 3 hashes",fpRel.Contains("public-visibility-policy-v1")&&fpRel.Contains(PublicVisibilityPolicy.JsonSha256)&&fpRel.Contains(PublicVisibilityPolicy.ZhSha256)&&fpRel.Contains(PublicVisibilityPolicy.EnSha256)&&fpRel!=fpDev);Dictionary<string,object> cd=Json.DeserializeObject(Json.Serialize(hit)) as Dictionary<string,object>;Check("P07 cache roundtrip v6",PatchDiffCache.TryLoad(cacheDir,"20260825v1_stable","20260827v1_stable",dsOld,dsNew,false,out hit,out err));
            // D-03: normalized developer overlay digest changes cache identity; both files are synthetic and inside the isolated output.
            Check("P07 dev no-overlay fingerprint has none sentinel",Regex.IsMatch(fpDev,@"\|private=none$"));
            string goodAlt=Path.Combine(syntheticDir,"synth-private-policy-alt.txt");
            File.WriteAllText(goodAlt,"# synthetic fixture B\ndlc|fixture-private-dlc-alt|Fixture Pack Alt|Fixture Private Pack Alt\ndiv|SYNTH_Private_Division_Alt|fixture-private-dlc-alt\n",Utf8);
            string devCache=Path.Combine(OutDir,"cache-dev-overlay-test");cleanup.Add(devCache);
            Environment.SetEnvironmentVariable("WARNERD_UNRELEASED_DLC_FILE",good);PatchNotesCore.ReloadUnreleasedConfig();
            string fpOverlayA=PatchNotesCore.PolicyFingerprint(true);
            Check("P07 dev overlay fingerprint uses policy-v6 redacted SHA-256",fpOverlayA.StartsWith("policy-v6|",StringComparison.Ordinal)&&Regex.IsMatch(fpOverlayA,@"\|private=[0-9a-f]{64}$")&&fpOverlayA.IndexOf("SYNTH_Private_Division",StringComparison.OrdinalIgnoreCase)<0&&fpOverlayA.IndexOf("fixture-private-dlc",StringComparison.OrdinalIgnoreCase)<0);
            bool devSaved=PatchDiffCache.Save(devCache,"20260825v1_stable","20260827v1_stable",dsOld,dsNew,true,r1);
            string fileA=PatchDiffCache.FileFor(devCache,"20260825v1_stable","20260827v1_stable",dsOld,dsNew,true);
            PatchNotesCore.NoteResult devHit;string devErr="";
            bool devLoaded=PatchDiffCache.TryLoad(devCache,"20260825v1_stable","20260827v1_stable",dsOld,dsNew,true,out devHit,out devErr);
            Check("P07 dev overlay A cache save and hit",devSaved&&devLoaded&&devHit!=null);
            Environment.SetEnvironmentVariable("WARNERD_UNRELEASED_DLC_FILE",goodAlt);PatchNotesCore.ReloadUnreleasedConfig();
            string fpOverlayB=PatchNotesCore.PolicyFingerprint(true);
            bool staleLoaded=PatchDiffCache.TryLoad(devCache,"20260825v1_stable","20260827v1_stable",dsOld,dsNew,true,out devHit,out devErr);
            Check("P07 dev overlay switch changes fingerprint and stale cache misses",fpOverlayA!=fpOverlayB&&fpOverlayB!=fpRel&&fpOverlayB!=fpDev&&Regex.IsMatch(fpOverlayB,@"\|private=[0-9a-f]{64}$")&&!staleLoaded&&devHit==null&&File.Exists(fileA));
            Environment.SetEnvironmentVariable("WARNERD_UNRELEASED_DLC_FILE",good);PatchNotesCore.ReloadUnreleasedConfig();
            devHit=null;bool restoredLoaded=PatchDiffCache.TryLoad(devCache,"20260825v1_stable","20260827v1_stable",dsOld,dsNew,true,out devHit,out devErr);
            Check("P07 dev overlay restore A hits its original cache",PatchNotesCore.PolicyFingerprint(true)==fpOverlayA&&restoredLoaded&&devHit!=null);
            Environment.SetEnvironmentVariable("WARNERD_UNRELEASED_DLC_FILE",null);PatchNotesCore.ReloadUnreleasedConfig();
            // P08 external colocated/strict trust boundary: strict missing/verified/mismatch, then no-strict colocated verified/mismatch/missing.
            string extDir=Path.Combine(ExeDir,"data","public");if(Directory.Exists(extDir))Directory.Delete(extDir,true);cleanup.Add(Path.Combine(ExeDir,"data"));
            Environment.SetEnvironmentVariable("WARNERD_REQUIRE_EXTERNAL_PUBLIC_POLICY","1");Check("P08 strict missing external blocked",ThrowsPolicy(delegate{PatchNotesCore.ReloadPublicPolicyForTest();PatchNotesCore.EnsureVisibilityPolicyReady(false);},"\u7f3a\u5c11\u5916\u7f6e\u76ee\u5f55"));
            Directory.CreateDirectory(extDir);foreach(string n in new[]{"released-divisions.json","division-names.csv","division-en-names.csv"})File.Copy(Path.Combine(Root,"data","public",n),Path.Combine(extDir,n),true);
            PatchNotesCore.ReloadPublicPolicyForTest();Check("P08 strict verified external ready",PublicVisibilityPolicy.ActiveMode=="external-strict"&&Ready());
            File.AppendAllText(Path.Combine(extDir,"division-en-names.csv"),"x",Utf8);Check("P08 strict external hash mismatch blocked",ThrowsPolicy(delegate{PatchNotesCore.ReloadPublicPolicyForTest();PatchNotesCore.EnsureVisibilityPolicyReady(false);},"SHA-256"));
            File.Copy(Path.Combine(Root,"data","public","division-en-names.csv"),Path.Combine(extDir,"division-en-names.csv"),true);
            Environment.SetEnvironmentVariable("WARNERD_REQUIRE_EXTERNAL_PUBLIC_POLICY",null);PatchNotesCore.ReloadPublicPolicyForTest();
            Check("P08 external-colocated verified external ready",PublicVisibilityPolicy.ActiveMode=="external-colocated"&&Ready());
            File.AppendAllText(Path.Combine(extDir,"division-en-names.csv"),"x",Utf8);Check("P08 external-colocated hash mismatch blocked",ThrowsPolicy(delegate{PatchNotesCore.ReloadPublicPolicyForTest();PatchNotesCore.EnsureVisibilityPolicyReady(false);},"SHA-256"));
            File.Copy(Path.Combine(Root,"data","public","division-en-names.csv"),Path.Combine(extDir,"division-en-names.csv"),true);File.Delete(Path.Combine(extDir,"division-names.csv"));Check("P08 external-colocated partial set blocked",ThrowsPolicy(delegate{PatchNotesCore.ReloadPublicPolicyForTest();PatchNotesCore.EnsureVisibilityPolicyReady(false);},"\u7f3a\u5931"));
            Directory.Delete(extDir,true);PatchNotesCore.ReloadPublicPolicyForTest();Check("P08 restore embedded offline",PublicVisibilityPolicy.ActiveMode=="embedded-offline");

            // PT11/PT12 host gates are verified from the build manifests and actual compiled EXE hashes.
            CheckManifest("PT11-standard",args[2]);CheckManifest("PT11-dpi",args[3]);
            Dictionary<string,object> hv=File.Exists(args[4])?Json.DeserializeObject(File.ReadAllText(args[4],Encoding.UTF8)) as Dictionary<string,object>:null;
            Dictionary<string,object> standardAuditManifest=File.Exists(args[2])?Json.DeserializeObject(File.ReadAllText(args[2],Encoding.UTF8)) as Dictionary<string,object>:null;
            string hostExeSha=Convert.ToString(Field(hv,"actual_tested_exe_sha256"));string builtStandardSha=Convert.ToString(Field(standardAuditManifest,"exe_sha256"));
            Check("PT12 host check evidence",hv!=null&&IsTrue(hv,"passed")&&Int(hv,"exit_code")==0&&IsTrue(hv,"check_ok_marker")&&IsTrue(hv,"ten_steps")&&hostExeSha.Length==64);
            Check("PT12 host evidence actual exe matches build-standard manifest",hostExeSha.Length==64&&string.Equals(hostExeSha,builtStandardSha,StringComparison.OrdinalIgnoreCase));

        }catch(Exception ex){Failures++;Log("EX "+ex.GetType().Name+": "+ex.Message);}
        finally{
            Environment.SetEnvironmentVariable("WARNERD_UNRELEASED_DLC_FILE",null);Environment.SetEnvironmentVariable("WARNERD_REQUIRE_EXTERNAL_PUBLIC_POLICY",null);Environment.SetEnvironmentVariable("WARNERD_NO_PATCH_CACHE",null);
            try{PatchNotesCore.ResetUnreleasedForTest();PatchNotesCore.ReloadPublicPolicyForTest();}catch{}
            foreach(string p in cleanup){try{if(File.Exists(p))File.Delete(p);else if(Directory.Exists(p))Directory.Delete(p,true);}catch{}}
            int residual=0;foreach(string p in cleanup){if(File.Exists(p)||Directory.Exists(p))residual++;}
            Check("ISOLATION zero residual",residual==0);
            Log("RESULT "+(Failures==0?"PASS":"FAIL")+" failed="+Failures);
            try{File.WriteAllText(logPath,string.Join("\r\n",Lines.ToArray())+"\r\n",Utf8);}catch{}
        }
        return Failures==0?0:1;
    }
    static bool Ready(){try{PatchNotesCore.EnsureVisibilityPolicyReady(false);return true;}catch{return false;}}
    static bool ContainsDlc(bool dev,string id){foreach(Dictionary<string,object> d in PatchNotesCore.BuildDlcCatalog(dev))if(Convert.ToString(Field(d,"id"))==id)return true;return false;}
}
