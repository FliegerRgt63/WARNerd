using System;
using System.IO;
using System.Collections.Generic;

class ThumbnailCheck {
    static int Main() {
        AppState.CacheDir = Path.Combine(Environment.CurrentDirectory, "cache");
        SnapshotBundle bundle = SnapshotService.LoadCache("20261023_1");
        if (bundle == null) { Console.WriteLine("Snapshot error: " + SnapshotService.LastError); return 1; }
        string[,] cases = {
            {"Unit_M1A1_Abrams_US", "tank"}, {"Unit_M113A1B_BEL", "apc"},
            {"Unit_BM21_Grad_CUB", "rocket_artillery"}, {"Unit_M109A2_BEL", "self_propelled_artillery"},
            {"Unit_FH70_155mm_RFA", "towed_artillery"}, {"Unit_Mirage_F1_CT_FR", "plane"},
            {"Unit_AH1F_ATAS_US", "helicopter"}, {"Unit_AeroRifles_AB_US", "infantry"},
            {"Unit_Ural_4320_DDR", "truck"},
            {"Unit_2K12_KUB_DDR", "air_defense_mobile"}, {"Unit_Crotale_FR", "air_defense_mobile"},
            {"Unit_BRDM_Strela_1_DDR", "air_defense_mobile"}, {"Unit_MTLB_Strela10_DDR", "air_defense_mobile"},
            {"Unit_DCA_KS19_100mm_DDR", "air_defense_towed"}, {"Unit_Bofors_40mm_RFA", "air_defense_towed"},
            {"Unit_MANPAD_Stinger_C_Aero_US", "infantry"}, {"Unit_MANPAD_Igla_DDR", "infantry"},
            {"Unit_Gazelle_Mistral_FR", "helicopter"}
        };
        int failures = 0;
        for (int i = 0; i < cases.GetLength(0); i++) {
            string id = cases[i,0], expected = cases[i,1];
            PatchNotesCore.UnitInfo u;
            if (!bundle.Data.Units.TryGetValue(id, out u)) { Console.WriteLine(id + " missing from snapshot"); failures++; continue; }
            string actual = UnitThumbnail.Kind(u, bundle.Name);
            Console.WriteLine(id + " = " + (actual ?? "<none>") + " expected " + expected);
            if (actual != expected) failures++;
        }
        // Without a matching source, don't invent a vehicle category for ambiguous DCA units.
        var unknown = new PatchNotesCore.UnitInfo { Id = "Unit_Unknown_DCA", Factory = "DCA" };
        var manpad = new PatchNotesCore.UnitInfo { Id = "Unit_MANPAD_Test", Factory = "DCA" };
        if (UnitThumbnail.Kind(unknown, "no_such_snapshot") != null ||
            UnitThumbnail.Kind(manpad, "no_such_snapshot") != "infantry") failures++;
        Console.WriteLine("failures=" + failures);
        return failures == 0 ? 0 : 1;
    }
}
