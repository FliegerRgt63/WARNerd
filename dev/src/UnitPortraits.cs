using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Web.Script.Serialization;
using System.Windows.Forms;

/// <summary>首批载具实景立绘：显式 Unit_ID → 文件映射，外部目录，缺图/坏图静默回退。</summary>
public static class UnitPortraits
{
    static readonly Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, Image> cache = new Dictionary<string, Image>(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, string> fileMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    static string root = "";
    static bool loaded;
    static bool fileMapBuilt;

    public static string Root { get { Load(); return root; } }
    public static int Count { get { Load(); return map.Count; } }

    static void Load()
    {
        if (loaded) return;
        loaded = true;
        try
        {
            string path = Path.Combine(Application.StartupPath, "data", "unit-portraits.json");
            if (!File.Exists(path)) return;
            JavaScriptSerializer ser = new JavaScriptSerializer();
            Dictionary<string, object> cfg = ser.DeserializeObject(File.ReadAllText(path, System.Text.Encoding.UTF8)) as Dictionary<string, object>;
            if (cfg == null) return;
            object r;
            if (cfg.TryGetValue("root", out r)) root = Convert.ToString(r);
            object m;
            if (!cfg.TryGetValue("map", out m)) return;
            Dictionary<string, object> mm = m as Dictionary<string, object>;
            if (mm == null) return;
            foreach (KeyValuePair<string, object> kv in mm)
                if (!string.IsNullOrEmpty(kv.Key) && kv.Value != null) map[kv.Key] = Convert.ToString(kv.Value);
        }
        catch { }
    }

    public static string ResolveFileName(string unitId)
    {
        Load();
        if (string.IsNullOrEmpty(unitId) || string.IsNullOrEmpty(root)) return null;
        string file;
        if (map.TryGetValue(unitId, out file) && !string.IsNullOrEmpty(file))
            return File.Exists(Path.Combine(root, file)) ? file : null;
        BuildFileMap();
        string n = Norm(unitId.StartsWith("Unit_", StringComparison.OrdinalIgnoreCase) ? unitId.Substring(5) : unitId);
        if (fileMap.TryGetValue(n, out file)) return file;
        // Common inspected-name abbreviation: LEOPARD 2A4 -> LEO2A4.
        if (n.StartsWith("leopard", StringComparison.OrdinalIgnoreCase))
        {
            string alt = "leo" + n.Substring(7);
            if (fileMap.TryGetValue(alt, out file)) return file;
        }
        return null;
    }

    static void BuildFileMap()
    {
        if (fileMapBuilt) return;
        fileMapBuilt = true;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return;
        string[] files;
        try { files = Directory.GetFiles(root, "portrait_*.png", SearchOption.TopDirectoryOnly); }
        catch { return; }
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        foreach (string path in files)
        {
            string name = Path.GetFileName(path);
            string stem = Path.GetFileNameWithoutExtension(name);
            if (name.IndexOfAny(new char[] { '/', '\\' }) >= 0 || !stem.StartsWith("portrait_", StringComparison.OrdinalIgnoreCase)) continue;
            string n = Norm(stem.Substring(9));
            if (n.Length > 0 && !fileMap.ContainsKey(n)) fileMap[n] = name;
        }
    }

    static string Norm(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (char c in s) if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    public static Image Get(string unitId)
    {
        Load();
        if (string.IsNullOrEmpty(unitId)) return null;
        Image cached;
        if (cache.TryGetValue(unitId, out cached)) return cached;
        string file = ResolveFileName(unitId);
        if (string.IsNullOrEmpty(file)) return null;
        try
        {
            string path = Path.Combine(root, file);
            if (!File.Exists(path)) return null;
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (Image src = Image.FromStream(fs))
            {
                Bitmap bmp = new Bitmap(src.Width, src.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (Graphics g = Graphics.FromImage(bmp)) g.DrawImage(src, 0, 0, src.Width, src.Height);
                if (cache.Count >= 6)
                {
                    string evict = null;
                    foreach (string key in cache.Keys) { evict = key; break; }
                    if (!string.IsNullOrEmpty(evict))
                    {
                        Image old;
                        if (cache.TryGetValue(evict, out old)) old.Dispose();
                        cache.Remove(evict);
                    }
                }
                cache[unitId] = bmp;
                return bmp;
            }
        }
        catch { return null; }
    }

    public static string DebugState()
    {
        Load();
        return "root=" + root + " mapped=" + map.Count + " cached=" + cache.Count;
    }
}
