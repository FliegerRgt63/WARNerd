using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

public class SnapshotImportResult
{
    public string Name;
    public string Path;
    public int Units;
    public string Error;
    public bool DeckDataOk;
    public int DeckDataEntries;
    public string DeckDataStatus;
}

/// <summary>P2 快照库：导入版本目录 / base.zip，写 Inspector 兼容缓存；不修改旧项目。</summary>
public static class SnapshotStore
{
    public static string LastError;
    public static string LastDeckDataStatus;

    // 组卡 NDF 的固定条目（相对 GameData/Generated/Gameplay/，与内置 deckdata.zip 完全一致）。
    static readonly string[] DeckGameplayFiles = {
        "Decks/Divisions.ndf",
        "Decks/DivisionRules.ndf",
        "Decks/DivisionCostMatrix.ndf",
        "Decks/DeckSerializer.ndf",
        "Gfx/BuildingDescriptors.ndf"
    };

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

    /// <summary>记住的上次有效 WARNO\Mods 路径（%LocalAppData%\WARNerd\mods-root.txt）。</summary>
    public static string ModsRootMemoryPath
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WARNerd", "mods-root.txt"); }
    }

    static bool IsValidModsRoot(string dir)
    {
        try
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
            return Directory.Exists(Path.Combine(dir, "ModData")) ||
                   File.Exists(Path.Combine(dir, @"ExampleAssets\Localisation\UNITS.csv"));
        }
        catch { return false; }
    }

    static string FindModsRootUpward(string startDir, int maxLevels)
    {
        try
        {
            string cur = Path.GetFullPath(startDir);
            for (int i = 0; i < maxLevels && !string.IsNullOrEmpty(cur); i++)
            {
                if (IsValidModsRoot(cur)) return cur;
                if (string.Equals(Path.GetFileName(cur.TrimEnd('\\', '/')), "ModData", StringComparison.OrdinalIgnoreCase))
                {
                    string parent = Path.GetDirectoryName(cur);
                    if (IsValidModsRoot(parent)) return Path.GetFullPath(parent);
                }
                DirectoryInfo up = Directory.GetParent(cur);
                if (up == null) break;
                cur = up.FullName;
            }
        }
        catch { }
        return null;
    }

    /// <summary>把目录规范化为有效 Mods 根（定位到 ModData 或其父级/子目录时记住 Mods 根）；无效返回 null。</summary>
    public static string NormalizeModsRoot(string dir)
    {
        try
        {
            if (string.IsNullOrEmpty(dir)) return null;
            string full = Path.GetFullPath(dir.Trim().Trim('"').TrimEnd('\\', '/'));
            return FindModsRootUpward(full, 6);
        }
        catch { return null; }
    }

    /// <summary>读取已记忆的 Mods 根；只有目录仍然有效（含 ModData 或 ExampleAssets\Localisation\UNITS.csv）才返回。</summary>
    public static string ReadRememberedModsRoot()
    {
        try
        {
            string p = ModsRootMemoryPath;
            if (!File.Exists(p)) return null;
            string raw = File.ReadAllText(p, Encoding.UTF8).Trim().Trim('"');
            if (string.IsNullOrEmpty(raw) || !Path.IsPathRooted(raw)) return null;
            string full = Path.GetFullPath(raw.TrimEnd('\\', '/'));
            return IsValidModsRoot(full) ? full : null;
        }
        catch { return null; }
    }

    /// <summary>记住有效 Mods 根（先写同目录临时文件再原子替换）。无效目录直接忽略。</summary>
    public static void RememberModsRoot(string dir)
    {
        string tmp = null;
        try
        {
            string root = NormalizeModsRoot(dir);
            if (root == null) return;
            string p = ModsRootMemoryPath;
            string parent = Path.GetDirectoryName(p);
            if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent)) Directory.CreateDirectory(parent);
            tmp = p + ".tmp-" + Guid.NewGuid().ToString("N");
            File.WriteAllText(tmp, root, new UTF8Encoding(false));
            if (File.Exists(p)) File.Replace(tmp, p, null);
            else File.Move(tmp, p);
            tmp = null;
        }
        catch { }
        finally { if (tmp != null) { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } } }
    }

    static void AddCandidatePath(List<string> list, object value)
    {
        try
        {
            string s = value as string;
            if (string.IsNullOrEmpty(s)) return;
            s = Environment.ExpandEnvironmentVariables(s.Trim().Trim('"'));
            if (string.IsNullOrEmpty(s) || !Path.IsPathRooted(s)) return;
            s = Path.GetFullPath(s).TrimEnd('\\', '/');
            foreach (string e in list) if (string.Equals(e, s, StringComparison.OrdinalIgnoreCase)) return;
            list.Add(s);
        }
        catch { }
    }

    /// <summary>只读查询 Steam 安装路径：HKCU SteamPath，兜底 HKLM（WOW6432Node 与原生视图）InstallPath。</summary>
    public static List<string> FindSteamInstallPaths()
    {
        List<string> list = new List<string>();
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                if (k != null) AddCandidatePath(list, k.GetValue("SteamPath"));
        }
        catch { }
        try
        {
            using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            {
                foreach (string sub in new[] { @"SOFTWARE\WOW6432Node\Valve\Steam", @"SOFTWARE\Valve\Steam" })
                {
                    try
                    {
                        using (RegistryKey k = baseKey.OpenSubKey(sub))
                        {
                            if (k == null) continue;
                            AddCandidatePath(list, k.GetValue("InstallPath"));
                            AddCandidatePath(list, k.GetValue(""));
                        }
                    }
                    catch { }
                }
            }
        }
        catch { }
        return list;
    }

    static void AddVdfPath(List<string> list, string raw)
    {
        try
        {
            if (string.IsNullOrEmpty(raw)) return;
            string s = raw.Replace("\\\\", "\\");
            if (string.IsNullOrEmpty(s) || !Path.IsPathRooted(s)) return;
            s = Path.GetFullPath(s).TrimEnd('\\', '/');
            foreach (string e in list) if (string.Equals(e, s, StringComparison.OrdinalIgnoreCase)) return;
            list.Add(s);
        }
        catch { }
    }

    /// <summary>解析 Steam libraryfolders.vdf：兼容现代 "path" "D:\\..." 与旧版 "1" "D:\\..." 两种格式。</summary>
    public static List<string> ParseSteamLibraryFoldersVdf(string text)
    {
        List<string> list = new List<string>();
        if (string.IsNullOrEmpty(text)) return list;
        // 按行首键匹配，避免把数字值（如 "ContentStatsID" "123"）误当旧格式库键。
        foreach (Match m in Regex.Matches(text, @"^\s*""path""\s+""((?:[^""\\]|\\.)*)""", RegexOptions.IgnoreCase | RegexOptions.Multiline))
            AddVdfPath(list, m.Groups[1].Value);
        foreach (Match m in Regex.Matches(text, @"^\s*""\d+""\s+""((?:[^""\\]|\\.)*)""", RegexOptions.Multiline))
            AddVdfPath(list, m.Groups[1].Value);
        return list;
    }

    /// <summary>通过注册表 Steam 路径与 libraryfolders.vdf 枚举全部库，返回首个含有效 WARNO\Mods 的路径。</summary>
    public static string FindSteamModsRoot()
    {
        foreach (string steam in FindSteamInstallPaths())
        {
            try
            {
                string direct = Path.Combine(steam, @"steamapps\common\WARNO\Mods");
                if (IsValidModsRoot(direct)) return Path.GetFullPath(direct);
                string vdf = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
                if (!File.Exists(vdf)) continue;
                foreach (string lib in ParseSteamLibraryFoldersVdf(File.ReadAllText(vdf, Encoding.UTF8)))
                {
                    string mods = Path.Combine(lib, @"steamapps\common\WARNO\Mods");
                    if (IsValidModsRoot(mods)) return Path.GetFullPath(mods);
                }
            }
            catch { }
        }
        return null;
    }

    /// <summary>纯只读探测：① startDir 向上回溯 → ② 已记忆的有效 Mods 根 → ③ 注册表 Steam 库 → ④ 原路径兜底。</summary>
    public static string ResolveModsRoot(string startDir)
    {
        string fallback;
        try { fallback = Path.GetFullPath(Path.Combine(Application.StartupPath, "..")); }
        catch { fallback = Application.StartupPath; }
        try
        {
            string start = string.IsNullOrEmpty(startDir) ? Application.StartupPath : startDir;
            string found = FindModsRootUpward(start, 6);
            if (found != null) return found;
        }
        catch { }
        try { string remembered = ReadRememberedModsRoot(); if (remembered != null) return remembered; }
        catch { }
        try { string steam = FindSteamModsRoot(); if (steam != null) return steam; }
        catch { }
        return fallback;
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
        LastDeckDataStatus = null;
        Ensure();
        string jsonTmp = null, deckTmp = null, deckPath = null, deckBackup = null;
        bool jsonPublished = false, deckPublished = false, hadDeck = false;
        try
        {
            r.Path = Path.Combine(CacheDir, r.Name + ".json");
            deckPath = DeckDataZipPath(r.Name);
            if (File.Exists(r.Path)) { r.Error = "快照已存在：" + r.Name + "，请先删除再导入"; return r; }
            if (File.Exists(deckPath))
            {
                // 不应存在与快照同名的孤立 deckdata；先备份，失败回滚时原样还原。
                deckBackup = deckPath + ".bak-" + Guid.NewGuid().ToString("N");
                File.Move(deckPath, deckBackup);
                hadDeck = true;
            }
            PatchNotesCore.IDataSrc src = makeSrc();
            Dictionary<string, string> tokens, cal, typ, tr;
            PatchNotesCore.VersionData vd = PatchNotesCore.LoadVersion(src, out tokens, out cal, out typ, out tr);
            List<PatchNotesCore.UnitInfo> units = new List<PatchNotesCore.UnitInfo>(vd.Units.Values);
            jsonTmp = r.Path + ".tmp-" + Guid.NewGuid().ToString("N");
            CacheIO.Save(jsonTmp, r.Name, units, vd.Weapons, tokens, vd.AvailableCountries);
            PublishFile(jsonTmp, r.Path);
            jsonTmp = null;
            jsonPublished = true;

            DeckDataBuild deck = BuildDeckData(src, dir, zip);
            r.DeckDataEntries = deck.Entries.Count;
            r.DeckDataOk = deck.Missing.Count == 0 && deck.Entries.Count == DeckGameplayFiles.Length;
            if (deck.Missing.Count == 0)
            {
                deckTmp = deckPath + ".tmp-" + Guid.NewGuid().ToString("N");
                WriteDeckDataZip(deckTmp, deck.Entries);
                PublishFile(deckTmp, deckPath);
                deckTmp = null;
                deckPublished = true;
                r.DeckDataStatus = "ok:5/5";
            }
            else
            {
                // 残缺源不阻断主快照导入；不发布半成品 .deckdata.zip，并明确记录缺失条目。
                r.DeckDataStatus = "incomplete:" + deck.Entries.Count + "/5 missing=" + string.Join(",", deck.Missing.ToArray());
            }
            LastDeckDataStatus = r.DeckDataStatus;
            r.Units = units.Count;
            SaveSource(r.Name, dir != null ? "dir" : "zip", zip, dir, r.DeckDataStatus);
            if (hadDeck && deckBackup != null)
            {
                try { if (File.Exists(deckBackup)) File.Delete(deckBackup); } catch { }
                hadDeck = false;
            }
            RememberImportedRoot(dir, zip);
            return r;
        }
        catch (Exception ex)
        {
            // 导入失败/异常回滚：清理临时文件、半成品快照与 deckdata，并还原原有孤立 deckdata。
            try { if (jsonTmp != null && File.Exists(jsonTmp)) File.Delete(jsonTmp); } catch { }
            try { if (deckTmp != null && File.Exists(deckTmp)) File.Delete(deckTmp); } catch { }
            try { if (deckPublished && deckPath != null && File.Exists(deckPath)) File.Delete(deckPath); } catch { }
            try { if (jsonPublished && r.Path != null && File.Exists(r.Path)) File.Delete(r.Path); } catch { }
            try
            {
                if (hadDeck && deckBackup != null && File.Exists(deckBackup))
                {
                    if (File.Exists(deckPath)) File.Delete(deckPath);
                    File.Move(deckBackup, deckPath);
                }
            }
            catch { }
            r.Error = ex.GetType().Name + ": " + ex.Message;
            LastError = r.Error;
            LastDeckDataStatus = "error: " + r.Error;
            r.DeckDataStatus = LastDeckDataStatus;
            r.DeckDataOk = false;
            return r;
        }
    }

    static void PublishFile(string tmp, string dest)
    {
        if (File.Exists(dest)) File.Replace(tmp, dest, null);
        else File.Move(tmp, dest);
    }

    static void RememberImportedRoot(string dir, string zip)
    {
        try
        {
            string probe = !string.IsNullOrEmpty(dir) ? dir : Path.GetDirectoryName(zip);
            string mods = ResolveModsRoot(probe);
            RememberModsRoot(mods);
        }
        catch { }
    }

    sealed class DeckDataItem
    {
        public string Name;
        public byte[] Bytes;
    }

    sealed class DeckDataBuild
    {
        public readonly List<DeckDataItem> Entries = new List<DeckDataItem>();
        public readonly List<string> Missing = new List<string>();
    }

    /// <summary>从导入所用的 IDataSrc（版本目录或 base.zip）读取 5 个组卡 NDF；兼容路径大小写与 base/ 前缀。</summary>
    static DeckDataBuild BuildDeckData(PatchNotesCore.IDataSrc src, string dir, string zip)
    {
        DeckDataBuild build = new DeckDataBuild();
        if (src is PatchNotesCore.DirSrc)
        {
            string root = ((PatchNotesCore.DirSrc)src).Root;
            foreach (string rel in DeckGameplayFiles)
            {
                byte[] bytes = null;
                string nativeRel = rel.Replace('/', Path.DirectorySeparatorChar);
                string direct = Path.Combine(root, "GameData", "Generated", "Gameplay", nativeRel);
                string prefixed = Path.Combine(root, "base", "GameData", "Generated", "Gameplay", nativeRel);
                try
                {
                    if (File.Exists(direct)) bytes = File.ReadAllBytes(direct);
                    else if (File.Exists(prefixed)) bytes = File.ReadAllBytes(prefixed);
                }
                catch { bytes = null; }
                if (bytes == null) build.Missing.Add(rel);
                else build.Entries.Add(new DeckDataItem { Name = rel, Bytes = bytes });
            }
            return build;
        }
        if (src is PatchNotesCore.ZipSrc)
        {
            string zpath = ((PatchNotesCore.ZipSrc)src).ZipPath;
            using (ZipArchive archive = ZipFile.OpenRead(zpath))
            {
                List<KeyValuePair<string, ZipArchiveEntry>> entries = new List<KeyValuePair<string, ZipArchiveEntry>>();
                foreach (ZipArchiveEntry e in archive.Entries)
                {
                    string name = (e.FullName ?? "").Replace('\\', '/').TrimStart('/');
                    while (name.StartsWith("./", StringComparison.Ordinal)) name = name.Substring(2);
                    entries.Add(new KeyValuePair<string, ZipArchiveEntry>(name, e));
                }
                foreach (string rel in DeckGameplayFiles)
                {
                    string direct = "GameData/Generated/Gameplay/" + rel;
                    string prefixed = "base/" + direct;
                    string suffix = "/" + direct;
                    ZipArchiveEntry hit = null;
                    for (int pass = 0; pass < 3 && hit == null; pass++)
                    {
                        foreach (KeyValuePair<string, ZipArchiveEntry> pair in entries)
                        {
                            bool match = pass == 0 ? string.Equals(pair.Key, direct, StringComparison.OrdinalIgnoreCase)
                                       : pass == 1 ? string.Equals(pair.Key, prefixed, StringComparison.OrdinalIgnoreCase)
                                       : pair.Key.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
                            if (match) { hit = pair.Value; break; }
                        }
                    }
                    if (hit == null) { build.Missing.Add(rel); continue; }
                    using (Stream s = hit.Open())
                    using (MemoryStream ms = new MemoryStream())
                    {
                        s.CopyTo(ms);
                        build.Entries.Add(new DeckDataItem { Name = rel, Bytes = ms.ToArray() });
                    }
                }
            }
            return build;
        }
        // 通用 IDataSrc 回退（已知实现均走上面的原始字节路径）。
        foreach (string rel in DeckGameplayFiles)
        {
            string gameplay = "GameData/Generated/Gameplay/" + rel;
            string use = null;
            try { if (src.Exists(gameplay)) use = gameplay; else if (src.Exists("base/" + gameplay)) use = "base/" + gameplay; }
            catch { use = null; }
            if (use == null) { build.Missing.Add(rel); continue; }
            string text = src.ReadText(use);
            build.Entries.Add(new DeckDataItem { Name = rel, Bytes = new UTF8Encoding(false).GetBytes(text ?? "") });
        }
        return build;
    }

    static void WriteDeckDataZip(string tmpPath, List<DeckDataItem> entries)
    {
        using (FileStream fs = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
        using (ZipArchive archive = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            foreach (DeckDataItem item in entries)
            {
                ZipArchiveEntry entry = archive.CreateEntry(item.Name, CompressionLevel.Optimal);
                using (Stream s = entry.Open()) s.Write(item.Bytes, 0, item.Bytes.Length);
            }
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
        string deckPath = null, deckBak = null, tmp = null, p = null;
        byte[] deckBytes = null;
        bool hadDeck = false, deckBakExists = false, jsonMoved = false;
        try
        {
            string safe = SafeName(name);
            p = Path.Combine(CacheDir, safe + ".json");
            if (!File.Exists(p)) { LastError = "快照文件不存在：" + p; return false; }
            // 先暂存 deckdata 备份（不提前销毁原数据）：任一步失败均可原样还原。
            deckPath = DeckDataZipPath(safe);
            if (File.Exists(deckPath))
            {
                deckBytes = File.ReadAllBytes(deckPath);
                deckBak = deckPath + ".deleting-" + Guid.NewGuid().ToString("N");
                File.Move(deckPath, deckBak);
                hadDeck = true;
                deckBakExists = true;
            }
            tmp = p + ".deleting-" + Guid.NewGuid().ToString("N");
            try { File.Move(p, tmp); jsonMoved = true; }
            catch (Exception ex)
            {
                LastError = ex.GetType().Name + ": " + ex.Message;
                if (hadDeck && deckBakExists) { TryRestoreFile(deckBak, deckPath); deckBakExists = false; }
                return false;
            }
            if (!RemoveSource(name, out sourceBackup))
            {
                TryRestoreFile(tmp, p); jsonMoved = false;
                if (hadDeck && deckBakExists) { TryRestoreFile(deckBak, deckPath); deckBakExists = false; }
                return false;
            }
            // 来源记录已从 _sources.json 原子移除；接着删除已暂存的 deckdata 备份。
            if (hadDeck && deckBakExists)
            {
                try { File.Delete(deckBak); deckBakExists = false; }
                catch (Exception ex)
                {
                    LastError = "删除组卡数据失败：" + ex.Message;
                    if (sourceBackup != null) RestoreSourceBackup(ref sourceBackup);
                    TryRestoreFile(tmp, p); jsonMoved = false;
                    if (deckBakExists) { TryRestoreFile(deckBak, deckPath); deckBakExists = false; }
                    else TryRestoreBytes(deckPath, deckBytes);
                    return false;
                }
            }
            try { if (File.Exists(tmp)) File.Delete(tmp); jsonMoved = false; }
            catch (Exception ex)
            {
                LastError = "删除临时文件失败：" + ex.Message;
                if (sourceBackup != null) RestoreSourceBackup(ref sourceBackup);
                if (jsonMoved) { TryRestoreFile(tmp, p); jsonMoved = false; }
                if (hadDeck)
                {
                    if (deckBakExists) { TryRestoreFile(deckBak, deckPath); deckBakExists = false; }
                    else TryRestoreBytes(deckPath, deckBytes);
                }
                return false;
            }
            if (File.Exists(p)) { LastError = "快照文件仍存在：" + p; return false; }
            if (hadDeck && File.Exists(deckPath)) { LastError = "组卡数据仍存在：" + deckPath; return false; }
            if (sourceBackup != null) { try { File.Delete(sourceBackup); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.GetType().Name + ": " + ex.Message;
            if (sourceBackup != null) RestoreSourceBackup(ref sourceBackup);
            if (jsonMoved && tmp != null && p != null) { TryRestoreFile(tmp, p); jsonMoved = false; }
            if (hadDeck)
            {
                if (deckBakExists && deckBak != null && File.Exists(deckBak)) { TryRestoreFile(deckBak, deckPath); deckBakExists = false; }
                else if (deckBytes != null && deckPath != null && !File.Exists(deckPath)) TryRestoreBytes(deckPath, deckBytes);
            }
            return false;
        }
    }

    static void RestoreSourceBackup(ref string backup)
    {
        try { File.Replace(backup, SourcePath, null); backup = null; }
        catch (Exception ex) { LastError = (LastError ?? "") + "；来源记录回滚失败，备份位于 " + backup + "：" + ex.Message; }
    }

    static void TryRestoreFile(string from, string to)
    {
        try
        {
            if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to) || !File.Exists(from)) return;
            if (File.Exists(to)) File.Delete(to);
            File.Move(from, to);
        }
        catch (Exception ex) { LastError = (LastError ?? "") + "；回滚失败：" + ex.Message; }
    }

    static void TryRestoreBytes(string path, byte[] bytes)
    {
        string tmp = null;
        try
        {
            if (string.IsNullOrEmpty(path) || bytes == null) return;
            tmp = path + ".restore-" + Guid.NewGuid().ToString("N");
            File.WriteAllBytes(tmp, bytes);
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
            tmp = null;
        }
        catch (Exception ex) { LastError = (LastError ?? "") + "；组卡数据回滚失败：" + ex.Message; }
        finally { if (tmp != null) { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } } }
    }

    // ===== _sources.json（与 Inspector 兼容，只记录提示信息） =====
    public class SourceRec { public string Src, Fp, Zip, Date, Dir, DeckData; }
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
                        case "deckdata": rec.DeckData = v; break;
                    }
                }
                map[m.Groups[1].Value] = rec;
            }
        }
        catch { }
        return map;
    }

    public static void SaveSource(string name, string src, string zip, string dir, string deckData = null)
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
            rec.DeckData = deckData ?? (old == null ? "" : (old.DeckData ?? ""));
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
                  .Append("\"dir\":").Append(J(kv.Value.Dir)).Append(',')
                  .Append("\"deckdata\":").Append(J(kv.Value.DeckData)).Append('}');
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
