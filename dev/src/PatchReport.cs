using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

// Turn the generated report into a self-contained document, without writing to the legacy tool.
internal static class PatchReport
{
    static string FindLegacy()
    {
        DirectoryInfo d = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
        for (int i = 0; d != null && i < 5; i++, d = d.Parent) {
            string p = Path.Combine(d.FullName, "VersionDiffTool");
            if (Directory.Exists(p)) return p;
        }
        return null;
    }

    internal static string Prepare(string html, string oldVersion, string newVersion, out int missing)
    {
        string own = AppDomain.CurrentDomain.BaseDirectory;
        string legacy = FindLegacy();
        Dictionary<string, string> cached = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int absent = 0;
        Func<string, string> data = delegate(string rel) {
            string value;
            if (cached.TryGetValue(rel, out value)) return value;
            string safe = rel.Replace('/', Path.DirectorySeparatorChar);
            string p = Path.Combine(own, safe);
            if (!File.Exists(p) && legacy != null) p = Path.Combine(legacy, safe);
            if (!File.Exists(p)) { absent++; cached[rel] = null; return null; }
            string ext = Path.GetExtension(p).ToLowerInvariant();
            string mime = ext == ".jpg" || ext == ".jpeg" ? "image/jpeg" : ext == ".webp" ? "image/webp" : "image/png";
            try { value = "data:" + mime + ";base64," + Convert.ToBase64String(File.ReadAllBytes(p)); }
            catch (IOException) { absent++; cached[rel] = null; return null; }
            catch (UnauthorizedAccessException) { absent++; cached[rel] = null; return null; }
            cached[rel] = value; return value;
        };
        // The standalone report's large illustration conflicts with the integrated app.
        // Remove it before resolving resources so an unused background is neither embedded nor reported missing.
        html = Regex.Replace(html, @"body::before\s*\{[^}]*\}", "", RegexOptions.IgnoreCase);
        html = Regex.Replace(html, @"url\('__RES__/(Country_Flags|Division_Emblems|assets)/([^']+)'\)", delegate(Match m) {
            string uri = data(m.Groups[1].Value + "/" + m.Groups[2].Value);
            return uri == null ? m.Value : "url('" + uri + "')";
        });
        // The core only generates flag CSS when flags sit beside the executable.
        // Add the same rules for flags available from the legacy asset directory.
        StringBuilder rules = new StringBuilder("<style>html,body{background:#101110!important;}.lang-switch .back{display:none!important;}");
        HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string root in new string[] { own, legacy }) {
            if (string.IsNullOrEmpty(root)) continue;
            string flags = Path.Combine(root, "Country_Flags");
            if (!Directory.Exists(flags)) continue;
            string[] files;
            try { files = Directory.GetFiles(flags); }
            catch (IOException) { absent++; continue; }
            catch (UnauthorizedAccessException) { absent++; continue; }
            foreach (string file in files) {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                string name = Path.GetFileNameWithoutExtension(file);
                if ((ext != ".png" && ext != ".jpg" && ext != ".jpeg") || !Regex.IsMatch(name, @"^[A-Za-z0-9_-]+$") || names.Contains(name)) continue;
                string uri = data("Country_Flags/" + Path.GetFileName(file));
                if (uri != null) { names.Add(name); rules.Append(".flag-").Append(name).Append("{background-image:url('").Append(uri).Append("');}"); }
            }
        }
        HashSet<string> missingFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Regex.Matches(html, @"\bflag-(country_[A-Za-z0-9_-]+)\b"))
            if (!names.Contains(m.Groups[1].Value)) missingFlags.Add(m.Groups[1].Value);
        absent += missingFlags.Count;
        rules.Append("</style>");
        html = html.Replace("</head>", rules.ToString() + "</head>");
        string versionLine = "<div class=\"sub\"><span class=\"t-zh\">版本：</span><span class=\"t-en\">Versions: </span>" +
            System.Security.SecurityElement.Escape(oldVersion ?? "—") + " → " + System.Security.SecurityElement.Escape(newVersion ?? "—") + "</div>";
        int h1End = html.IndexOf("</h1>", StringComparison.OrdinalIgnoreCase);
        if (h1End >= 0) html = html.Insert(h1End + 5, versionLine);
        missing = absent;
        return html;
    }
}
