using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

/// <summary>
/// CMD / RECO classification shared by native roster rows and every WebView unit JSON.
/// Public retail rev 217301 NDF evidence:
///   UICommonUnitNameResources.ndf: #CMD = THasInfluenceMapStrengthUnitMatcher();
///     #RECO1/2/3 = RecoUnitMatcherTemplate(Tags=["Reco"] + EOpticalStrength/Standard ranges),
///     plus the aerial tag ["Avion_Reco"] + EOpticalStrength/HighAltitude ranges.
///   In TacticalUnits.ndf, THasInfluenceMapStrength (InfluenceStrength=1.0, 359 units) is exactly
///     the set carrying SpecialtiesList '_leader' (all hq_* roles), so the persisted specialty is
///     the stable cache-compatible CMD marker.
///   Factory/Recons is exactly the union of tags "Reco" (461 ground units) and "Avion_Reco"
///     (21 aircraft) in the same revision. Fixed-wing movement fields distinguish the aerial branch,
///     so cached snapshots without raw TagSet arrays classify identically to freshly parsed NDF.
/// </summary>
public static class UnitRoleClassifier
{
    public const double GroundReco1Min = 3535.0;
    public const double GroundReco2Min = 5301.0;
    public const double GroundReco3Min = 7068.0;
    public const double AirReco1Min = 5300.0;
    public const double AirReco2Min = 10600.0;
    public const double AirReco3Min = 13250.0;

    public static bool IsCommand(PatchNotesCore.UnitInfo u)
    {
        if (u == null || u.Specialties == null) return false;
        for (int i = 0; i < u.Specialties.Count; i++)
            if (string.Equals(u.Specialties[i], "_leader", StringComparison.Ordinal)) return true;
        return false;
    }

    static double Parse(string value)
    {
        double v;
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : double.NaN;
    }

    static bool IsAircraft(PatchNotesCore.UnitInfo u)
    {
        return !string.IsNullOrEmpty(u.AltGRU) || !string.IsNullOrEmpty(u.PlaneSpeed) || !string.IsNullOrEmpty(u.AgilityGRU);
    }

    static int Tier(double value, double min1, double min2, double min3)
    {
        if (double.IsNaN(value)) return 0;
        if (value >= min3) return 3;
        if (value >= min2) return 2;
        if (value >= min1) return 1;
        return 0;
    }

    public static int RecoTier(PatchNotesCore.UnitInfo u)
    {
        if (u == null || !string.Equals(u.Factory, "Recons", StringComparison.OrdinalIgnoreCase)) return 0;
        if (IsAircraft(u))
            return Tier(Parse(u.OpticHigh), AirReco1Min, AirReco2Min, AirReco3Min);
        return Tier(Parse(u.OpticStandard), GroundReco1Min, GroundReco2Min, GroundReco3Min);
    }

    public static void Classify(PatchNotesCore.UnitInfo u, out bool isCmd, out int recoTier)
    {
        isCmd = IsCommand(u);
        recoTier = RecoTier(u);
    }

    /// <summary>Attach the two contract fields to any unit JSON object sent to the embedded pages.</summary>
    public static void Attach(Dictionary<string, object> dto, PatchNotesCore.UnitInfo u)
    {
        bool isCmd;
        int recoTier;
        Classify(u, out isCmd, out recoTier);
        if (dto != null)
        {
            dto["isCmd"] = isCmd;
            dto["recoTier"] = recoTier;
        }
    }
}

/// <summary>Draws the four unmodified Eugen retail role silhouettes, tinted like the official UseTextColor TFS symbols.</summary>
public static class UnitRoleBadge
{
    static readonly string[] Names = { "cmd.png", "reco1.png", "reco2.png", "reco3.png" };
    static readonly Dictionary<string, Bitmap> Cache = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
    static string resolvedDir;
    static bool searched;

    static string ResolveDirectory()
    {
        if (searched) return resolvedDir;
        searched = true;
        try
        {
            string cur = Application.StartupPath;
            for (int i = 0; i < 7 && !string.IsNullOrEmpty(cur); i++)
            {
                string candidate = Path.Combine(Path.Combine(cur, "assets"), "role-icons");
                if (File.Exists(Path.Combine(candidate, "cmd.png")))
                {
                    resolvedDir = candidate;
                    return resolvedDir;
                }
                DirectoryInfo parent = Directory.GetParent(cur);
                if (parent == null) break;
                cur = parent.FullName;
            }
        }
        catch { }
        return resolvedDir;
    }

    static Bitmap Load(string file)
    {
        string dir = ResolveDirectory();
        if (string.IsNullOrEmpty(dir)) return null;
        string path = Path.Combine(dir, file);
        if (!File.Exists(path)) return null;
        try
        {
            using (Image src = Image.FromFile(path))
                return new Bitmap(src);
        }
        catch { return null; }
    }

    public static string FileFor(PatchNotesCore.UnitInfo u)
    {
        if (UnitRoleClassifier.IsCommand(u)) return "cmd.png";
        int tier = UnitRoleClassifier.RecoTier(u);
        return tier >= 1 && tier <= 3 ? "reco" + tier + ".png" : null;
    }

    public static Bitmap ImageFor(string file)
    {
        if (string.IsNullOrEmpty(file)) return null;
        Bitmap img;
        if (Cache.TryGetValue(file, out img)) return img;
        img = Load(file);
        Cache[file] = img;
        return img;
    }

    /// <summary>Draw a unit's CMD or RECO badge inside rect, preserving the original 52:27 aspect and alpha.</summary>
    public static bool Draw(Graphics g, PatchNotesCore.UnitInfo u, Rectangle rect, Color tint)
    {
        string file = FileFor(u);
        Bitmap img = ImageFor(file);
        if (g == null || img == null || rect.Width <= 0 || rect.Height <= 0) return false;
        float scale = Math.Min(rect.Width / (float)img.Width, rect.Height / (float)img.Height);
        int w = Math.Max(1, (int)Math.Round(img.Width * scale));
        int h = Math.Max(1, (int)Math.Round(img.Height * scale));
        int x = rect.X + (rect.Width - w) / 2;
        int y = rect.Y + (rect.Height - h) / 2;
        GraphicsState state = g.Save();
        try
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using (ImageAttributes ia = new ImageAttributes())
            {
                float r = tint.R / 255f, gr = tint.G / 255f, b = tint.B / 255f;
                ColorMatrix cm = new ColorMatrix(new float[][] {
                    new float[] { r, 0f, 0f, 0f, 0f },
                    new float[] { 0f, gr, 0f, 0f, 0f },
                    new float[] { 0f, 0f, b, 0f, 0f },
                    new float[] { 0f, 0f, 0f, 1f, 0f },
                    new float[] { 0f, 0f, 0f, 0f, 1f }
                });
                ia.SetColorMatrix(cm);
                g.DrawImage(img, new Rectangle(x, y, w, h), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, ia);
            }
            return true;
        }
        catch { return false; }
        finally { g.Restore(state); }
    }

    public static int LoadedCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < Names.Length; i++) if (ImageFor(Names[i]) != null) n++;
            return n;
        }
    }
}
