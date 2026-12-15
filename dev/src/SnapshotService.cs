using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

/// <summary>版本快照 + 每侧 token 表。Display 必须用各自快照的 Tokens，不能共用当前 CSV。</summary>
public class SnapshotBundle
{
    public string Name;
    public string SourceDir;
    public PatchNotesCore.VersionData Data;
    public Dictionary<string, string> Tokens = new Dictionary<string, string>();
    public List<string> AvailableCountries = new List<string>();
}

/// <summary>P2 快照服务：Inspector 兼容缓存 / 版本目录 → SnapshotBundle；跨版本对比带每侧 token。</summary>
public static class SnapshotService
{
    public static string LastError;

    public static SnapshotBundle LoadCache(string name)
    {
        LastError = null;
        if (string.IsNullOrEmpty(name)) { LastError = "版本名为空"; return null; }
        string path = Path.Combine(AppState.CacheDir, name + ".json");
        if (!File.Exists(path))
        {
            // 兼容带 .json 的调用
            if (File.Exists(name)) path = name;
            else { LastError = "找不到快照：" + path; return null; }
        }
        CacheResult r = SnapshotIO.Load(path);
        if (r == null || r.Data == null) { LastError = "快照解析失败：" + path; return null; }
        SnapshotBundle b = new SnapshotBundle();
        b.Name = Path.GetFileNameWithoutExtension(path);
        b.SourceDir = FindVersionDir(b.Name);
        b.Data = r.Data;
        b.Tokens = r.Tokens;
        b.AvailableCountries = r.AvailableCountries;
        return b;
    }

    public static SnapshotBundle LoadDir(string dir)
    {
        LastError = null;
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) { LastError = "目录不存在：" + dir; return null; }
        try
        {
            Dictionary<string, string> tok, cal, typ, tr;
            PatchNotesCore.VersionData vd = PatchNotesCore.LoadVersion(dir, out tok, out cal, out typ, out tr);
            SnapshotBundle b = new SnapshotBundle();
            b.Name = new DirectoryInfo(dir).Name;
            b.SourceDir = Path.GetFullPath(dir);
            b.Data = vd;
            b.Tokens = tok;
            b.AvailableCountries = vd.AvailableCountries;
            return b;
        }
        catch (Exception ex)
        {
            LastError = ex.GetType().Name + ": " + ex.Message;
            return null;
        }
    }

    public static string FindVersionDir(string cacheName)
    {
        return SnapshotStore.ResolveVersionDir(cacheName);
    }

    public static string StudioDocument(string oldName, string newName, bool developer)
    {
        PatchNotesCore.ReloadUnreleasedConfig();
        PatchNotesCore.EnsureVisibilityPolicyReady(developer);
        string a = FindVersionDir(oldName), b = FindVersionDir(newName);
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) throw new IOException("缺少快照源目录");
        string cache = Path.Combine(AppState.CacheDir, "patch-cache");
        string x = PatchDiffCache.FingerprintDir(a, oldName), y = PatchDiffCache.FingerprintDir(b, newName);
        string error;
        PatchNotesCore.NoteResult result;
        LastCacheHit = PatchDiffCache.TryLoad(cache, oldName, newName, a, b, developer, out result, out error);
        if (!LastCacheHit) {
            SnapshotBundle oldSnap = LoadCache(oldName), newSnap = LoadCache(newName);
            if (oldSnap == null || newSnap == null) throw new IOException("无法加载快照");
            string unused;
            result = PatchNotesCore.Compare(a, b, out unused, developer, oldSnap.Tokens, newSnap.Tokens, false);
        }
        var doc = PatchNotesCore.BuildDiffDocument(result, oldName, newName, a, b, developer, PatchNotesCore.LoadDivisionNames());
        if (PatchDiffCache.FingerprintDir(a, oldName) != x || PatchDiffCache.FingerprintDir(b, newName) != y)
            throw new IOException("生成期间源文件发生变化，请重新生成。");
        if (!LastCacheHit && PatchDiffCache.Enabled && !PatchDiffCache.Save(cache, oldName, newName, a, b, developer, result, x, y))
            System.Diagnostics.Trace.WriteLine(PatchDiffCache.LastError);
        var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
        serializer.MaxJsonLength = int.MaxValue;
        return serializer.Serialize(doc);
    }

    public static bool LastCacheHit;
    public static long LastCompareMs;

    public static PatchNotesCore.NoteResult CompareSnapshots(SnapshotBundle oldSnap, SnapshotBundle newSnap, out string html)
    {
        return CompareSnapshots(oldSnap, newSnap, out html, false, true);
    }

    public static PatchNotesCore.NoteResult CompareSnapshots(SnapshotBundle oldSnap, SnapshotBundle newSnap, out string html, bool devMode)
    {
        return CompareSnapshots(oldSnap, newSnap, out html, devMode, true);
    }

    /// <summary>
    /// devMode defaults to true on the legacy overload to preserve existing host behavior.
    /// Cache stores structured NoteResult only; HTML is re-rendered from it on a hit.
    /// </summary>
    public static PatchNotesCore.NoteResult CompareSnapshots(SnapshotBundle oldSnap, SnapshotBundle newSnap, out string html, bool devMode, bool useCache)
    {
        html = null;
        LastError = null;
        LastCacheHit = false;
        LastCompareMs = 0;
        try { PatchNotesCore.EnsureVisibilityPolicyReady(devMode); }
        catch (Exception ex) { LastError = ex.Message; html = null; return null; }
        if (oldSnap == null || newSnap == null) { LastError = "快照不完整"; return null; }
        if (string.IsNullOrEmpty(oldSnap.SourceDir) || string.IsNullOrEmpty(newSnap.SourceDir))
        {
            LastError = "对比需要两侧版本目录（快照只带 units/tokens/weapons）";
            return null;
        }
        Stopwatch sw = Stopwatch.StartNew();
        string cacheDir = Path.Combine(AppState.CacheDir, "patch-cache");
        PatchDiffCache.CacheDirectory = cacheDir;
        useCache = useCache && PatchDiffCache.Enabled;
        string oldFp = useCache ? PatchDiffCache.FingerprintDir(oldSnap.SourceDir,oldSnap.Name) : null;
        string newFp = useCache ? PatchDiffCache.FingerprintDir(newSnap.SourceDir,newSnap.Name) : null;
        if (useCache)
        {
            PatchNotesCore.NoteResult cached;
            string cacheError;
            if (PatchDiffCache.TryLoad(cacheDir, oldSnap.Name, newSnap.Name, oldSnap.SourceDir, newSnap.SourceDir, devMode, out cached, out cacheError))
            {
                html = PatchNotesCore.RenderHtml(cached, oldSnap.SourceDir, newSnap.SourceDir, devMode);
                LastCacheHit = true;
                LastCompareMs = sw.ElapsedMilliseconds;
                return cached;
            }
        }
        PatchNotesCore.NoteResult r = PatchNotesCore.Compare(oldSnap.SourceDir, newSnap.SourceDir, out html, devMode,
            oldSnap.Tokens, newSnap.Tokens);
        LastCompareMs = sw.ElapsedMilliseconds;
        if (useCache && r != null && html != null) PatchDiffCache.Save(cacheDir, oldSnap.Name, newSnap.Name, oldSnap.SourceDir, newSnap.SourceDir, devMode, r, oldFp, newFp);
        return r;
    }
}
