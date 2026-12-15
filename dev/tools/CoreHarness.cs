using System;
using System.IO;
using System.Text;

public static class CoreHarness
{
    public static int Main(string[] args)
    {
        if (args.Length >= 7 && args[0] == "--compare-cache")
        {
            try
            {
                CacheResult oldC = SnapshotIO.Load(args[1]);
                CacheResult newC = SnapshotIO.Load(args[2]);
                if (oldC == null || newC == null) { Console.WriteLine("CACHE LOAD FAIL"); return 1; }
                string html;
                PatchNotesCore.NoteResult r = PatchNotesCore.Compare(args[3], args[4], out html, true, oldC.Tokens, newC.Tokens);
                html = PatchNotesCore.EmbedImages(html);
                File.WriteAllText(args[5], html, new UTF8Encoding(false));
                PatchNotesCore.ExportWeaponRowsTxt(r, args[6]);
                Console.WriteLine("OK html=" + new FileInfo(args[5]).Length + " weapons=" + new FileInfo(args[6]).Length +
                    " oldTokens=" + oldC.Tokens.Count + " newTokens=" + newC.Tokens.Count);
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("EX " + ex.GetType().Name + ": " + ex.Message);
                Console.WriteLine(ex.StackTrace);
                return 1;
            }
        }
        if (args.Length >= 2 && args[0] == "--readcache")
        {
            CacheResult r = SnapshotIO.Load(args[1]);
            if (r == null) { Console.WriteLine("LOAD FAIL"); return 1; }
            int wsum = 0;
            foreach (var kv in r.Data.Weapons) wsum += kv.Value.Count;
            Console.WriteLine("units=" + r.Data.Units.Count + " weaponsUnits=" + r.Data.Weapons.Count + " weaponRows=" + wsum + " tokens=" + r.Tokens.Count + " ac=" + r.AvailableCountries.Count);
            if (args.Length >= 3)
            {
                var units = new System.Collections.Generic.List<PatchNotesCore.UnitInfo>(r.Data.Units.Values);
                CacheIO.Save(args[2], System.IO.Path.GetFileNameWithoutExtension(args[1]), units, r.Data.Weapons, r.Tokens, r.AvailableCountries);
                Console.WriteLine("rewritten=" + new FileInfo(args[2]).Length);
            }
            return 0;
        }
        if (args.Length >= 4 && args[0] == "--cache")
        {
            try
            {
                System.Collections.Generic.Dictionary<string, string> tok, cal, typ, tr;
                PatchNotesCore.VersionData vd = PatchNotesCore.LoadVersion(args[1], out tok, out cal, out typ, out tr);
                System.Collections.Generic.List<PatchNotesCore.UnitInfo> units = new System.Collections.Generic.List<PatchNotesCore.UnitInfo>(vd.Units.Values);
                CacheIO.Save(args[3], args[2], units, vd.Weapons, tok, vd.AvailableCountries);
                Console.WriteLine("cache units=" + units.Count + " tokens=" + tok.Count + " ac=" + vd.AvailableCountries.Count + " bytes=" + new FileInfo(args[3]).Length);
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("EX " + ex.GetType().Name + ": " + ex.Message);
                Console.WriteLine(ex.StackTrace);
                return 1;
            }
        }
        if (args.Length >= 3 && args[0] == "--zip")
        {
            try
            {
                PatchNotesCore.IDataSrc src = new PatchNotesCore.ZipSrc(args[1], args[2], "base.zip", "base");
                System.Collections.Generic.Dictionary<string, string> tok, cal, typ, tr;
                PatchNotesCore.VersionData vd = PatchNotesCore.LoadVersion(src, out tok, out cal, out typ, out tr);
                int wsum = 0;
                foreach (var kv in vd.Weapons) wsum += kv.Value.Count;
                Console.WriteLine("units=" + vd.Units.Count + " weaponsUnits=" + vd.Weapons.Count + " weaponRows=" + wsum);
                Console.WriteLine("divisions=" + vd.Divisions.Count + " tokens=" + tok.Count + " ac=" + vd.AvailableCountries.Count);
                Console.WriteLine("tiers=" + vd.TierOpticsV.Count + "/" + vd.TierOpticsAirV.Count + "/" + vd.TierStealthV.Count + "/" + vd.TierAgilityV.Count);
                Console.WriteLine("traits spec=" + vd.Traits.Spec.Count + " caps=" + vd.Traits.Caps.Count + " packs=" + vd.Traits.Packs.Count + " xp=" + vd.Traits.Xp.Count);
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("EX " + ex.GetType().Name + ": " + ex.Message);
                Console.WriteLine(ex.StackTrace);
                return 1;
            }
        }
        if (args.Length >= 2 && args[0] == "--load")
        {
            try
            {
                System.Collections.Generic.Dictionary<string, string> tok, cal, typ, tr;
                PatchNotesCore.VersionData vd = PatchNotesCore.LoadVersion(args[1], out tok, out cal, out typ, out tr);
                int wsum = 0;
                foreach (var kv in vd.Weapons) wsum += kv.Value.Count;
                Console.WriteLine("units=" + vd.Units.Count + " weaponsUnits=" + vd.Weapons.Count + " weaponRows=" + wsum);
                Console.WriteLine("divisions=" + vd.Divisions.Count + " tokens=" + tok.Count + " ac=" + vd.AvailableCountries.Count);
                Console.WriteLine("tiers=" + vd.TierOpticsV.Count + "/" + vd.TierOpticsAirV.Count + "/" + vd.TierStealthV.Count + "/" + vd.TierAgilityV.Count);
                Console.WriteLine("traits spec=" + vd.Traits.Spec.Count + " caps=" + vd.Traits.Caps.Count + " packs=" + vd.Traits.Packs.Count + " xp=" + vd.Traits.Xp.Count);
                foreach (var u in vd.Units.Values)
                {
                    if (u.Id == "Unit_M1A1_Abrams")
                    {
                        Console.WriteLine("sample=" + u.Id + " price=" + u.Price + " bomb=" + u.BombMode + " dist=" + u.BombDist + " time=" + u.BombTime + " skills=" + u.SkillList.Count);
                        break;
                    }
                }
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("EX " + ex.GetType().Name + ": " + ex.Message);
                Console.WriteLine(ex.StackTrace);
                return 1;
            }
        }
        if (args.Length < 4)
        {
            Console.WriteLine("usage: CoreHarness <oldDir> <newDir> <out.html> <out-weapons.txt>");
            return 2;
        }
        try
        {
            string html;
            PatchNotesCore.NoteResult r = PatchNotesCore.Compare(args[0], args[1], out html, true);
            html = PatchNotesCore.EmbedImages(html);
            File.WriteAllText(args[2], html, new UTF8Encoding(false));
            PatchNotesCore.ExportWeaponRowsTxt(r, args[3]);
            Console.WriteLine("OK html=" + new FileInfo(args[2]).Length + " weapons=" + new FileInfo(args[3]).Length);
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("EX " + ex.GetType().Name + ": " + ex.Message);
            Console.WriteLine(ex.StackTrace);
            return 1;
        }
    }
}
