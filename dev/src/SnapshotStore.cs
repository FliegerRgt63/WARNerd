using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;

public class SnapshotImportResult
{
    public string Name;
    public string Path;
    public int Units;
    public string Error;
}

/// <summary>P2 快照库：导入版本目录 / base.zip，写 Inspector 兼容缓存；不修改旧项目。</summary>
public static class SnapshotStore
{
    public static string LastError;

    public static string CacheDir { get { return AppState.CacheDir; } }

    public static void Ensure()
    {
        try { if (!Directory.Exists(CacheDir)) Directory.CreateDirectory(CacheDir); } catch { }
    }

    /// <summary>首次运行把旧 Inspector 的只读缓存复制到新缓存目录；只复制，不改旧目录。</summary>
    public static void MigrateLegacy()
    {
        try
        {
            Ensure();
            if (Directory.GetFiles(CacheDir, "*.json").Length > 0) return;
            string mods = Path.GetFullPath(Path.Combine(Application.StartupPath, ".."));
            string oldDir = Path.Combine(mods, @"UnitInspekteurDerWARNOboo\cache");
            if (!Directory.Exists(oldDir)) return;
            foreach (string f in Directory.GetFiles(oldDir, "*.json"))
                File.Copy(f, Path.Combine(CacheDir, Path.GetFileName(f)), true);
        }
        catch { }
    }

    public static string SafeName(string name)
    {
        string s = name ?? "snapshot";
        foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s.Replace('\\', '_').Replace('/', '_').Replace(':', '_');
    }

    static bool HasUnitData(string dir)
    {
        try { return !string.IsNullOrEmpty(dir) && Directory.Exists(dir) && PatchNotesCore.FindUnitFile(dir) != null; }
        catch { return false; }
    }

    public static string ResolveDataDir(string dir)
    {
        if (string.IsNullOrEmpty(dir)) return null;
        try
        {
            if (HasUnitData(dir)) return Path.GetFullPath(dir);
            string subBase = Path.Combine(dir, "base");
            if (HasUnitData(subBase)) return Path.GetFullPath(subBase);
        }
        catch { }
        return null;
    }

    public static string ResolveModsRoot(string startDir)
    {
        try
        {
            string cur = string.IsNullOrEmpty(startDir) ? Application.StartupPath : Path.GetFullPath(startDir);
            for (int i = 0; i < 6 && !string.IsNullOrEmpty(cur); i++)
            {
                if (File.Exists(Path.Combine(cur, @"ExampleAssets\Localisation\UNITS.csv")) ||
                    Directory.Exists(Path.Combine(cur, "ModData")))
                    return cur;
                DirectoryInfo parent = Directory.GetParent(cur);
                if (parent == null) break;
                cur = parent.FullName;
            }
        }
        catch { }
        return Path.GetFullPath(Path.Combine(Application.StartupPath, ".."));
    }

    public static SnapshotImportResult ImportDir(string dir)
    {
        LastError = null;
        SnapshotImportResult r = new SnapshotImportResult();
        try
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) { r.Error = "目录不存在：" + dir; return r; }
            string trimmed = dir.TrimEnd('\\', '/');
            string name = new DirectoryInfo(trimmed).Name;
            string dataDir = ResolveDataDir(trimmed);
            if (dataDir != null)
            {
                string sharedRoot = ResolveModsRoot(dataDir);
                return ImportCore(name, delegate { return new PatchNotesCore.DirSrc(dataDir, sharedRoot); }, dataDir, null);
            }
            string baseZip = Path.Combine(trimmed, "base.zip");
            if (File.Exists(baseZip))
            {
                string sharedRoot = ResolveModsRoot(trimmed);
                return ImportCore(name, delegate { return new PatchNotesCore.ZipSrc(baseZip, sharedRoot, name, name); }, null, baseZip);
            }
            r.Error = "不是有效的 WARNO 版本目录（未在目录或 base\\ 子目录找到单位数据，也未找到 base.zip）：" + dir;
            return r;
        }
        catch (Exception ex) { r.Error = ex.GetType().Name + ": " + ex.Message; return r; }
    }

    public static SnapshotImportResult ImportZip(string zipPath, string name)
    {
        LastError = null;
        SnapshotImportResult r = new SnapshotImportResult();
        try
        {
            if (string.IsNullOrEmpty(zipPath) || !File.Exists(zipPath)) { r.Error = "zip 不存在：" + zipPath; return r; }
            string mods = ResolveModsRoot(Path.GetDirectoryName(zipPath));
            string display = string.IsNullOrEmpty(name) ? ("base-" + DateTime.Now.ToString("yyyyMMdd-HHmm")) : name;
            return ImportCore(display, delegate { return new PatchNotesCore.ZipSrc(zipPath, mods, display, display); }, null, zipPath);
        }
        catch (Exception ex) { r.Error = ex.GetType().Name + ": " + ex.Message; return r; }
    }

    static SnapshotImportResult ImportCore(string name, Func<PatchNotesCore.IDataSrc> makeSrc, string dir, string zip)
    {
        SnapshotImportResult r = new SnapshotImportResult();
        r.Name = SafeName(name);
        Ensure();
        try
        {
            r.Path = Path.Combine(CacheDir, r.Name + ".json");
            if (File.Exists(r.Path)) { r.Error = "快照已存在：" + r.Name + "，请先删除再导入"; return r; }
            Dictionary<string, string> tokens, cal, typ, tr;
            PatchNotesCore.VersionData vd = PatchNotesCore.LoadVersion(makeSrc(), out tokens, out cal, out typ, out tr);
            List<PatchNotesCore.UnitInfo> units = new List<PatchNotesCore.UnitInfo>(vd.Units.Values);
            CacheIO.Save(r.Path, r.Name, units, vd.Weapons, tokens, vd.AvailableCountries);
            r.Units = units.Count;
            SaveSource(r.Name, dir != null ? "dir" : "zip", zip, dir);
            return r;
        }
        catch (Exception ex)
        {
            r.Error = ex.GetType().Name + ": " + ex.Message;
            LastError = r.Error;
            return r;
        }
    }

    /// <summary>把快照名解析到唯一版本目录；歧义/缺失返回 null 并写 LastError，不做静默兜底。</summary>
    public static string ResolveVersionDir(string name)
    {
        LastError = null;
        if (string.IsNullOrEmpty(name)) { LastError = "未选择快照"; return null; }
        Dictionary<string, SourceRec> map = LoadSources();
        SourceRec rec;
        map.TryGetValue(name, out rec);
        if (rec != null && !string.IsNullOrEmpty(rec.Dir))
        {
            string resolvedRec = ResolveDataDir(rec.Dir);
            if (resolvedRec != null) return resolvedRec;
        }

        string mods = ResolveModsRoot(CacheDir);
        if (!Directory.Exists(Path.Combine(mods, "ExampleAssets")) && !Directory.Exists(Path.Combine(mods, "ModData")))
            mods = ResolveModsRoot(Application.StartupPath);
        string exact = ResolveDataDir(Path.Combine(mods, name));
        if (exact != null) { RememberDir(name, rec, exact); return exact; }

        string prefix = name.Split('_')[0];
        string[] dirs;
        try { dirs = Directory.GetDirectories(mods, prefix + "*"); }
        catch (Exception ex) { LastError = "枚举版本目录失败：" + ex.Message; return null; }
        List<string> hits = new List<string>();
        foreach (string d in dirs)
        {
            string resolved = ResolveDataDir(d);
            if (resolved != null && !hits.Contains(resolved)) hits.Add(resolved);
        }
        hits.Sort(StringComparer.OrdinalIgnoreCase);
        if (hits.Count == 1) { RememberDir(name, rec, hits[0]); return hits[0]; }
        if (hits.Count == 0) { LastError = "找不到快照对应的版本目录：" + name; return null; }
        LastError = "快照对应的版本目录不唯一：" + name + " → " + string.Join(", ", hits.ToArray());
        return null;
    }

    static void RememberDir(string name, SourceRec rec, string dir)
    {
        if (rec == null || !string.IsNullOrEmpty(rec.Dir)) return;
        try { SaveSource(name, rec.Src, rec.Zip, dir); } catch { }
    }

    public static bool Delete(string name)
    {
        LastError = null;
        string sourceBackup = null;
        try
        {
            string p = Path.Combine(CacheDir, SafeName(name) + ".json");
            if (!File.Exists(p)) { LastError = "快照文件不存在：" + p; return false; }
            string tmp = p + ".deleting-" + Guid.NewGuid().ToString("N");
            File.Move(p, tmp);
            if (!RemoveSource(name, out sourceBackup))
            {
                try { File.Move(tmp, p); } catch { LastError = "删除回滚失败：" + LastError; }
                return false;
            }
            try { if (File.Exists(tmp)) File.Delete(tmp); }
            catch (Exception ex)
            {
                LastError = "删除临时文件失败：" + ex.Message;
                if (sourceBackup != null)
                {
                    try { File.Replace(sourceBackup, SourcePath, null); sourceBackup = null; }
                    catch (Exception restore) { LastError += "；来源记录回滚失败，备份位于 " + sourceBackup + "：" + restore.Message; }
                }
                try { if (File.Exists(tmp)) File.Move(tmp, p); }
                catch (Exception restore) { LastError += "；快照回滚失败，备份位于 " + tmp + "：" + restore.Message; }
                return false;
            }
            if (File.Exists(p)) { LastError = "快照文件仍存在：" + p; return false; }
            if (sourceBackup != null) { try { File.Delete(sourceBackup); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.GetType().Name + ": " + ex.Message;
            return false;
        }
    }

    // ===== _sources.json（与 Inspector 兼容，只记录提示信息） =====
    public class SourceRec { public string Src, Fp, Zip, Date, Dir; }
    static string SourcePath { get { return Path.Combine(CacheDir, "_sources.json"); } }
    static string J(string s) { return "\"" + (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""; }

    public static Dictionary<string, SourceRec> LoadSources()
    {
        Dictionary<string, SourceRec> map = new Dictionary<string, SourceRec>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(SourcePath)) return map;
            string txt = File.ReadAllText(SourcePath, Encoding.UTF8);
            foreach (Match m in Regex.Matches(txt, "\"([^\"]+)\"\\s*:\\s*\\{([^}]*)\\}"))
            {
                SourceRec rec = new SourceRec();
                foreach (Match kv in Regex.Matches(m.Groups[2].Value, "\"(\\w+)\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\""))
                {
                    string v = kv.Groups[2].Value.Replace("\\\\", "\\").Replace("\\\"", "\"");
                    switch (kv.Groups[1].Value)
                    {
                        case "src": rec.Src = v; break;
                        case "fp": rec.Fp = v; break;
                        case "zip": rec.Zip = v; break;
                        case "date": rec.Date = v; break;
                        case "dir": rec.Dir = v; break;
                    }
                }
                map[m.Groups[1].Value] = rec;
            }
        }
        catch { }
        return map;
    }

    public static void SaveSource(string name, string src, string zip, string dir)
    {
        try
        {
            Dictionary<string, SourceRec> map = LoadSources();
            SourceRec old;
            map.TryGetValue(name, out old);
            SourceRec rec = new SourceRec();
            rec.Src = src;
            rec.Fp = old == null ? "" : (old.Fp ?? "");
            rec.Zip = zip ?? "";
            rec.Date = old == null || string.IsNullOrEmpty(old.Date) ? DateTime.Now.ToString("yyyy-MM-dd") : old.Date;
            rec.Dir = dir ?? "";
            map[name] = rec;
            Ensure();
            StringBuilder sb = new StringBuilder();
            sb.Append('{');
            bool first = true;
            foreach (KeyValuePair<string, SourceRec> kv in map)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append(J(kv.Key)).Append(":{")
                  .Append("\"src\":").Append(J(kv.Value.Src)).Append(',')
                  .Append("\"fp\":").Append(J(kv.Value.Fp)).Append(',')
                  .Append("\"zip\":").Append(J(kv.Value.Zip)).Append(',')
                  .Append("\"date\":").Append(J(kv.Value.Date)).Append(',')
                  .Append("\"dir\":").Append(J(kv.Value.Dir)).Append('}');
            }
            sb.Append('}');
            File.WriteAllText(SourcePath, sb.ToString(), new UTF8Encoding(false));
        }
        catch { }
    }

    static bool RemoveSource(string name, out string backup)
    {
        backup = null;
        string staged = null;
        try
        {
            JavaScriptSerializer json = new JavaScriptSerializer();
            json.MaxJsonLength = int.MaxValue;
            string contents;
            try { contents = File.ReadAllText(SourcePath, Encoding.UTF8); }
            catch (FileNotFoundException) { return true; }
            catch (DirectoryNotFoundException) { return true; }
            Dictionary<string, object> map = json.DeserializeObject(contents) as Dictionary<string, object>;
            if (map == null) throw new InvalidDataException("来源记录不是 JSON 对象");
            List<string> keys = new List<string>();
            foreach (KeyValuePair<string, object> entry in map)
            {
                if (!(entry.Value is Dictionary<string, object>)) throw new InvalidDataException("来源记录格式无效：" + entry.Key);
                if (string.Equals(entry.Key, name, StringComparison.OrdinalIgnoreCase)) keys.Add(entry.Key);
            }
            if (keys.Count == 0) return true;
            foreach (string key in keys) map.Remove(key);
            staged = SourcePath + ".tmp-" + Guid.NewGuid().ToString("N");
            string original = SourcePath + ".backup-" + Guid.NewGuid().ToString("N");
            File.WriteAllText(staged, json.Serialize(map), new UTF8Encoding(false));
            File.Replace(staged, SourcePath, original);
            backup = original;
            return true;
        }
        catch (Exception ex) { LastError = ex.GetType().Name + ": " + ex.Message; return false; }
        finally { if (staged != null) { try { if (File.Exists(staged)) File.Delete(staged); } catch (IOException) { } catch (UnauthorizedAccessException) { } } }
    }

    public static string DeckDataZipPath(string snapshotName)
    {
        if (string.IsNullOrEmpty(snapshotName) || string.IsNullOrEmpty(AppState.CacheDir)) return null;
        return Path.Combine(AppState.CacheDir, snapshotName + ".deckdata.zip");
    }

    public static bool HasDeckDataZip(string snapshotName)
    {
        string p = DeckDataZipPath(snapshotName);
        return !string.IsNullOrEmpty(p) && File.Exists(p);
    }

    /// <summary>Read a gameplay NDF file from either a bound source directory or a bundled cache/&lt;snapshot&gt;.deckdata.zip.</summary>
    public static string ReadDeckText(string versionDirOrToken, string relGameplayPath)
    {
        if (string.IsNullOrEmpty(versionDirOrToken) || string.IsNullOrEmpty(relGameplayPath)) return null;
        string normRel = relGameplayPath.Replace('\\', '/').TrimStart('/');
        if (versionDirOrToken.StartsWith("deckzip:", StringComparison.OrdinalIgnoreCase))
        {
            string snap = versionDirOrToken.Substring("deckzip:".Length);
            string zipPath = DeckDataZipPath(snap);
            if (string.IsNullOrEmpty(zipPath) || !File.Exists(zipPath)) return null;
            using (System.IO.Compression.ZipArchive zip = System.IO.Compression.ZipFile.OpenRead(zipPath))
            {
                System.IO.Compression.ZipArchiveEntry entry = zip.GetEntry(normRel);
                if (entry == null)
                {
                    foreach (System.IO.Compression.ZipArchiveEntry e in zip.Entries)
                    {
                        string en = e.FullName.Replace('\\', '/').TrimStart('/');
                        if (string.Equals(en, normRel, StringComparison.OrdinalIgnoreCase) ||
                            en.EndsWith("/" + normRel, StringComparison.OrdinalIgnoreCase))
                        {
                            entry = e;
                            break;
                        }
                    }
                }
                if (entry == null) return null;
                using (StreamReader sr = new StreamReader(entry.Open(), Encoding.UTF8)) return sr.ReadToEnd();
            }
        }
        string full = Path.Combine(versionDirOrToken, @"GameData\Generated\Gameplay", normRel.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(full)) return null;
        return File.ReadAllText(full, Encoding.UTF8);
    }
}
