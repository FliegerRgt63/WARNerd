using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;

/// <summary>
/// Materializes a pure-public snapshot and the fixed five-entry deckdata archive
/// from an explicitly selected public WARNO Stable directory. This helper never
/// modifies the game source, the desktop source, or the shared public cache.
/// </summary>
public static class BuildPublicInput
{
    static readonly string[] DeckEntries = {
        "Decks/Divisions.ndf",
        "Decks/DivisionRules.ndf",
        "Decks/DivisionCostMatrix.ndf",
        "Decks/DeckSerializer.ndf",
        "Gfx/BuildingDescriptors.ndf"
    };

    public static int Main(string[] args)
    {
        try
        {
            if (args.Length != 3 && args.Length != 4)
            {
                Console.Error.WriteLine("usage_error");
                return 2;
            }
            string stableRoot = Path.GetFullPath(args[0].Trim());
            string snapshotOut = Path.GetFullPath(args[1].Trim());
            string deckdataOut = Path.GetFullPath(args[2].Trim());
            string weaponMetaOut = args.Length == 4 ? Path.GetFullPath(args[3].Trim()) : null;
            if (!Directory.Exists(stableRoot))
            {
                Console.Error.WriteLine("public_stable_missing");
                return 2;
            }
            string baseDir = Path.Combine(stableRoot, "base");
            if (!Directory.Exists(baseDir))
            {
                Console.Error.WriteLine("public_stable_layout_invalid");
                return 2;
            }
            DirectoryInfo parent = Directory.GetParent(stableRoot);
            if (parent == null)
            {
                Console.Error.WriteLine("public_stable_layout_invalid");
                return 2;
            }

            var source = new PatchNotesCore.DirSrc(baseDir, parent.FullName);
            Dictionary<string, string> tokens, caliber, type, traits;
            PatchNotesCore.VersionData version = PatchNotesCore.LoadVersion(
                source, out tokens, out caliber, out type, out traits, null);
            if (version == null || version.Units == null || version.Units.Count == 0)
            {
                Console.Error.WriteLine("public_stable_parse_empty");
                return 2;
            }

            var units = new List<PatchNotesCore.UnitInfo>();
            foreach (KeyValuePair<string, PatchNotesCore.UnitInfo> kv in version.Units) units.Add(kv.Value);
            units.Sort(delegate(PatchNotesCore.UnitInfo a, PatchNotesCore.UnitInfo b) {
                return StringComparer.Ordinal.Compare(a.Id ?? "", b.Id ?? "");
            });

            string snapshotParent = Path.GetDirectoryName(snapshotOut);
            if (!String.IsNullOrEmpty(snapshotParent)) Directory.CreateDirectory(snapshotParent);
            string deckParent = Path.GetDirectoryName(deckdataOut);
            if (!String.IsNullOrEmpty(deckParent)) Directory.CreateDirectory(deckParent);
            if (File.Exists(snapshotOut) || File.Exists(deckdataOut)
                || (!String.IsNullOrEmpty(weaponMetaOut) && File.Exists(weaponMetaOut)))
            {
                Console.Error.WriteLine("output_exists");
                return 2;
            }

            string versionName = Path.GetFileName(stableRoot.TrimEnd('\\', '/'));
            CacheIO.Save(snapshotOut, versionName, units, version.Weapons, tokens, version.AvailableCountries);
            CreateDeckArchive(Path.Combine(baseDir, "GameData", "Generated", "Gameplay"), deckdataOut);
            if (!String.IsNullOrEmpty(weaponMetaOut))
            {
                string metaParent = Path.GetDirectoryName(weaponMetaOut);
                if (!String.IsNullOrEmpty(metaParent)) Directory.CreateDirectory(metaParent);
                WriteWeaponMetadata(weaponMetaOut, version.Weapons);
            }
            Console.WriteLine("PUBLIC_INPUT_BUILT units=" + units.Count.ToString(CultureInfo.InvariantCulture)
                + " weaponUnits=" + version.Weapons.Count.ToString(CultureInfo.InvariantCulture)
                + " tokens=" + tokens.Count.ToString(CultureInfo.InvariantCulture)
                + " deckEntries=5"
                + (String.IsNullOrEmpty(weaponMetaOut) ? "" : " weaponMeta=1"));
            return 0;
        }
        catch (Exception ex)
        {
            // Intentionally sanitized: never echo paths, raw exception text or stacks.
            Console.Error.WriteLine("PUBLIC_INPUT_BUILD_FAILED type=" + ex.GetType().Name);
            return 2;
        }
    }

    static void CreateDeckArchive(string gameplayRoot, string outputPath)
    {
        if (!Directory.Exists(gameplayRoot)) throw new DirectoryNotFoundException("gameplay_root");
        using (var fs = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            foreach (string entryName in DeckEntries)
            {
                string sourcePath = Path.Combine(gameplayRoot, entryName.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(sourcePath)) throw new FileNotFoundException("deck_source");
                ZipArchiveEntry entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
                using (Stream output = entry.Open())
                using (FileStream input = File.OpenRead(sourcePath))
                {
                    input.CopyTo(output);
                }
            }
        }
    }

    static void WriteWeaponMetadata(string outputPath, Dictionary<string, List<PatchNotesCore.WeaponSig>> weapons)
    {
        var ids = new List<string>(weapons.Keys);
        ids.Sort(StringComparer.Ordinal);
        var w = new JsonWriter();
        w.BeginObject();
        w.Name("units"); w.BeginObject();
        foreach (string id in ids)
        {
            List<PatchNotesCore.WeaponSig> list = weapons[id];
            w.Name(id); w.BeginArray();
            foreach (PatchNotesCore.WeaponSig ws in list)
            {
                w.BeginObject();
                w.Name("damageFamily");
                w.Value(String.IsNullOrEmpty(ws.ArmeFam) ? null : ws.ArmeFam);
                w.Name("damageFamilyIndex");
                w.ValueInt(String.IsNullOrEmpty(ws.ArmeFam) ? (long?)null : (long?)ws.ArmeIndex);
                w.Name("decayTableId");
                w.Value(String.IsNullOrEmpty(ws.DecayRef) ? null : ws.DecayRef);
                w.EndObject();
            }
            w.EndArray();
        }
        w.EndObject();
        w.EndObject();
        SafeIO.WriteNewDurable(outputPath, w.ToBytesWithLf());
    }
}
