using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Forms;

// Thumbnail categories use TacticalUnits tags and movement, with a conservative cache-only fallback.
static class UnitThumbnail
{
    static string loadedVersion;
    static Dictionary<string, string> categories = new Dictionary<string, string>(StringComparer.Ordinal);
    static readonly Dictionary<string, Image> images = new Dictionary<string, Image>(StringComparer.Ordinal);
    static bool Has(string tags, string tag) { return tags.IndexOf("\"" + tag + "\"", StringComparison.OrdinalIgnoreCase) >= 0; }
    static void LoadVersion(string version)
    {
        if (loadedVersion == version) return;
        loadedVersion = version; categories.Clear();
        string dir = SnapshotService.FindVersionDir(version);
        if (String.IsNullOrEmpty(dir)) return;
        string path = Path.Combine(dir, @"GameData\Generated\Gameplay\TacticalUnits.ndf");
        if (!File.Exists(path)) return;
        try {
            string text = File.ReadAllText(path);
            MatchCollection heads = Regex.Matches(text, @"(?m)^export Descriptor_(Unit_\w+) is TEntityDescriptor\s*\(");
            for (int i = 0; i < heads.Count; i++) {
                Match h = heads[i]; int end = i + 1 < heads.Count ? heads[i+1].Index : text.Length;
                string block = text.Substring(h.Index, end - h.Index);
                Match m = Regex.Match(block, @"TagSet\s*=\s*\[([^\]]*)\]");
                string tags = m.Success ? m.Groups[1].Value : "";
                Match mv = Regex.Match(block, @"UnitMovingType\s*=\s*EUnitMovingType/(\w+)");
                string move = mv.Success ? mv.Groups[1].Value : "";
                Match fac = Regex.Match(block, @"FactoryType\s*=\s*Factory/(\w+)");
                string factory = fac.Success ? fac.Groups[1].Value : "";
                string kind = null;
                if (Has(tags, "Avion")) kind = "plane";
                else if (Has(tags, "Helo")) kind = "helicopter";
                else if (factory == "DCA") {
                    // MANPADs and towed guns can both have Infantry movement.
                    if (Has(tags, "Infanterie")) kind = "infantry";
                    else if (Has(tags, "Unite_transportable") || move == "Infantry") kind = "air_defense_towed";
                    else if (move.StartsWith("Track", StringComparison.OrdinalIgnoreCase) ||
                             move.StartsWith("Wheel", StringComparison.OrdinalIgnoreCase)) kind = "air_defense_mobile";
                }
                else if (Has(tags, "Artillerie")) {
                    if (move == "Infantry" || Has(tags, "Unite_transportable")) kind = "towed_artillery";
                    else if (Has(tags, "Artillerie_MLRS")) kind = "rocket_artillery";
                    else kind = "self_propelled_artillery";
                }
                else if (Has(tags, "Infanterie")) kind = "infantry";
                else if (Has(tags, "Char")) kind = "tank";
                else if (Has(tags, "Vehicule")) {
                    bool armored = block.IndexOf("ResistanceFamily_blindage", StringComparison.OrdinalIgnoreCase) >= 0;
                    kind = armored ? "apc" : "truck";
                }
                if (kind != null) categories[h.Groups[1].Value] = kind;
            }
        } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
    public static string Kind(PatchNotesCore.UnitInfo u, string version)
    {
        if (u == null) return null;
        LoadVersion(version ?? "");
        string kind;
        if (u.Id != null && categories.TryGetValue(u.Id, out kind)) return kind;
        string factory = u.Factory ?? "";
        if (factory == "Planes") return "plane";
        if (factory == "Helis") return "helicopter";
        if ((u.Id ?? "").IndexOf("FOB", StringComparison.OrdinalIgnoreCase) >= 0) return "building";
        if (factory == "Infantry") return "infantry";
        // A snapshot alone does not contain enough information to distinguish DCA vehicles from towed guns.
        if (factory == "DCA") return (u.Id ?? "").IndexOf("Unit_MANPAD_", StringComparison.OrdinalIgnoreCase) == 0 ? "infantry" : null;
        if (factory == "Art") return "self_propelled_artillery";
        if ((u.ArmorFront ?? "").IndexOf("blindage", StringComparison.OrdinalIgnoreCase) >= 0) return factory == "Tanks" ? "tank" : "apc";
        return "truck";
    }
    public static Image Get(string kind)
    {
        if (String.IsNullOrEmpty(kind)) return null;
        Image img;
        if (images.TryGetValue(kind, out img)) return img;
        try {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("thumbnail." + kind + ".png")) {
                if (s != null) using (Image original = Image.FromStream(s)) img = new Bitmap(original);
            }
        } catch (ArgumentException) { }
        images[kind] = img; return img;
    }
}
