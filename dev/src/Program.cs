using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

static class AppState
{
    public static string CurrentVersion = "";
    public static string CacheDir = "";
    public static int CacheCount = 0;
    public static bool DetailEnglish = false;
}

static partial class Program
{
    [DllImport("user32.dll")]
    static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

    [STAThread]
    static void Main()
    {
        EmbeddedWebView.Register();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        AppState.CacheDir = Path.GetFullPath(Path.Combine(Application.StartupPath, "cache"));
        SnapshotStore.MigrateLegacy();

        string[] args = Environment.GetCommandLineArgs();
        AppForm.SuppressCloseGuard = args.Length > 1;
#if DPI_CANDIDATE
        if (args.Length == 2 && args[1] == "/edgesaudit") { Environment.ExitCode=Breakpoints.Audit(); return; }
        if (args.Length == 2 && args[1] == "/versionsdpi") { Environment.ExitCode=Breakpoints.Versions(); return; }
        if (args.Length == 2 && args[1] == "/dialogsdpi") { Environment.ExitCode=Breakpoints.Dialogs(); return; }
        if (args.Length == 2 && args[1] == "/homeauditdpi")
        {
            Environment.ExitCode = HomeAudit();
            return;
        }
        if (args.Length == 2 && args[1] == "/viewportaudit")
        {
            Environment.ExitCode = ViewportAudit();
            return;
        }
        if (args.Length == 3 && args[1] == "/displayrestart")
        {
            using (AppForm f = new AppForm()) Environment.ExitCode = f.AuditRestart(args[2]);
            return;
        }
        if (args.Length > 1 && args[1] == "/settingsaudit")
        {
            using (AppForm f = new AppForm()) Environment.ExitCode = f.AuditSettings();
            return;
        }
        if (args.Length > 1 && args[1] == "/dpiaudit")
        {
            using (AppForm f = new AppForm())
            {
                f.ShowInTaskbar = false;
                f.Opacity = 0;
                f.Show();
                Pump(450);
                f.ShowVersions();
                Pump(400);
                string audit = Path.Combine(Application.StartupPath, "dpi-window.log");
                bool valid = f.CheckDpiWindow(audit, "startup");
                Shot(f, Path.Combine(Application.StartupPath, "shots", "dpi-versions.png"));
                f.Size = f.MinimumSize;
                f.SetLanguageForTest(true);
                Pump(300);
                valid &= f.CheckDpiWindow(audit, "minimum-en");
                Shot(f, Path.Combine(Application.StartupPath, "shots", "dpi-minimum.png"));
                f.Close();
                Environment.ExitCode = valid ? 0 : 1;
            }
            return;
        }
#endif
        if (args.Length > 1 && args[1] == "/snapshotdeleteaudit")
        {
            string logPath = Path.Combine(Application.StartupPath, "snapshotdeleteaudit-log.txt");
            int fail = 0;
            string oldCache = AppState.CacheDir;
            string temp = Path.Combine(Application.StartupPath, "_audit-snapshot-delete");
            try
            {
                if (Directory.Exists(temp)) Directory.Delete(temp, true);
                if (Directory.Exists(temp)) Directory.Delete(temp, true);
                Directory.CreateDirectory(temp);
                AppState.CacheDir = temp;
                File.WriteAllText(Path.Combine(temp, "foo.json"), "{}", new UTF8Encoding(false));
                SnapshotStore.SaveSource("foo", "dir", null, temp);
                bool ok = SnapshotStore.Delete("foo");
                bool gone = !File.Exists(Path.Combine(temp, "foo.json"));
                bool sourceGone = !SnapshotStore.LoadSources().ContainsKey("foo");
                bool missingRefused = !SnapshotStore.Delete("missing");
                Log(logPath, "delete=" + ok + " fileGone=" + gone + " sourceGone=" + sourceGone +
                    " missingRefused=" + missingRefused + " error=" + (SnapshotStore.LastError ?? "-"));
                if (!ok || !gone || !sourceGone || !missingRefused) fail++;

                // PREVIEW3-01：快照同级的 .deckdata.zip 随删除同步清理；中途失败回滚时原 deckdata 必须保留。
                string deckText = "PK-PREVIEW3-DECKDATA-TEST";
                File.WriteAllText(Path.Combine(temp, "bar.json"), "{\"name\":\"bar\"}", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(temp, "bar.deckdata.zip"), deckText, new UTF8Encoding(false));
                SnapshotStore.SaveSource("bar", "dir", null, Path.Combine(temp, "bar-src"));
                bool barOk = SnapshotStore.Delete("bar");
                bool barGone = !File.Exists(Path.Combine(temp, "bar.json")) && !File.Exists(Path.Combine(temp, "bar.deckdata.zip")) &&
                    !SnapshotStore.LoadSources().ContainsKey("bar");
                Log(logPath, "deckdelete=" + barOk + " jsonAndDeckGone=" + barGone + " sourceGone=" + !SnapshotStore.LoadSources().ContainsKey("bar") +
                    " error=" + (SnapshotStore.LastError ?? "-"));
                if (!barOk || !barGone) fail++;

                File.WriteAllText(Path.Combine(temp, "baz.json"), "{\"name\":\"baz\"}", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(temp, "baz.deckdata.zip"), deckText, new UTF8Encoding(false));
                SnapshotStore.SaveSource("baz", "dir", null, Path.Combine(temp, "baz-src"));
                File.WriteAllText(Path.Combine(temp, "_sources.json"), "{broken", new UTF8Encoding(false));
                bool bazRefused = !SnapshotStore.Delete("baz");
                bool bazKept = File.Exists(Path.Combine(temp, "baz.json")) && File.Exists(Path.Combine(temp, "baz.deckdata.zip")) &&
                    File.ReadAllText(Path.Combine(temp, "baz.deckdata.zip")) == deckText &&
                    File.ReadAllText(Path.Combine(temp, "baz.json")) == "{\"name\":\"baz\"}";
                Log(logPath, "rollbackRefused=" + bazRefused + " jsonAndDeckKept=" + bazKept + " error=" + (SnapshotStore.LastError ?? "-"));
                if (!bazRefused || !bazKept) fail++;
                File.WriteAllText(Path.Combine(temp, "_sources.json"), "{}", new UTF8Encoding(false));
                bool bazOk = SnapshotStore.Delete("baz");
                bool bazGone = !File.Exists(Path.Combine(temp, "baz.json")) && !File.Exists(Path.Combine(temp, "baz.deckdata.zip"));
                Log(logPath, "rollbackThenDelete=" + bazOk + " jsonAndDeckGone=" + bazGone + " error=" + (SnapshotStore.LastError ?? "-"));
                if (!bazOk || !bazGone) fail++;
            }
            catch (Exception ex) { Log(logPath, "EX " + ex.GetType().Name + ": " + ex.Message); fail++; }
            finally
            {
                AppState.CacheDir = oldCache;
                try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { }
            }
            Log(logPath, "failed=" + fail);
            Environment.ExitCode = fail == 0 ? 0 : 1;
            return;
        }
        if (args.Length > 2 && args[1] == "/prefset")
        {
            string logPath = Path.Combine(Application.StartupPath, "prefset-log.txt");
            try
            {
                ThemePreference.Load();
                bool round = string.Equals(args[2], "round", StringComparison.OrdinalIgnoreCase);
                using (AppForm f = new AppForm())
                {
                    ShowHeadless(f);
                    Pump(350);
                    f.Preview3ApplyLegacyRound(round);
                    Pump(200);
                    Log(logPath, "requested=" + (round ? "round" : "square") + " wuling=" + Endfield.Wuling + " state=" + f.Preview3ChromeStateForTest());
                }
            }
            catch (Exception ex) { Log(logPath, "EX " + ex); Environment.ExitCode = 1; return; }
            return;
        }
        if (args.Length > 1 && args[1] == "/prefcheck")
        {
            string logPath = Path.Combine(Application.StartupPath, "prefcheck-log.txt");
            try
            {
                ThemePreference.Load();
                using (AppForm f = new AppForm())
                {
                    ShowHeadless(f);
                    Pump(350);
                    Log(logPath, "startup wuling=" + Endfield.Wuling + " state=" + f.Preview3ChromeStateForTest());
                    f.ShowSection(1);
                    for (int i = 0; i < 240 && !f.DeckPageForTest.WebReadyForShot && !f.DeckPageForTest.WebDeckFallbackForTest; i++) Pump(100);
                    Log(logPath, "deckReady=" + f.DeckPageForTest.WebReadyForShot + " fallback=" + f.DeckPageForTest.WebDeckFallbackForTest + " web=" + f.DeckPageForTest.WebStateForShot());
                    if (f.DeckPageForTest.WebReadyForShot)
                    {
                        Task<string> probe = f.DeckPageForTest.WebEvaluateForShot("JSON.stringify({wuling:document.body.classList.contains('theme-wuling'),round:document.body.classList.contains('theme-round'),state:window.__warnerdDeck.getState()})");
                        for (int i = 0; i < 80 && !probe.IsCompleted; i++) Pump(100);
                        Log(logPath, "webprobe=" + (probe.IsCompleted && !probe.IsFaulted ? probe.Result : "timeout"));
                    }
                }
            }
            catch (Exception ex) { Log(logPath, "EX " + ex); Environment.ExitCode = 1; return; }
            return;
        }
        if (args.Length > 2 && args[1] == "/preview3shot")
        {
            string logPath = Path.Combine(Application.StartupPath, "preview3shot-log.txt");
            try
            {
                string theme = args.Length > 2 ? args[2] : "yellow";
                string round = args.Length > 3 ? args[3] : "round";
                string layout = args.Length > 4 ? args[4] : "briefing";
                string lang = args.Length > 5 ? args[5] : "zh";
                string bg = args.Length > 6 ? args[6] : "";
                int overlay = 0; int.TryParse(args.Length > 7 ? args[7] : "0", out overlay);
                string outPath = args.Length > 8 ? args[8] : Path.Combine(Application.StartupPath, "preview3-shot.png");
                using (AppForm f = new AppForm())
                {
                    ShowHeadless(f);
                    Pump(400);
                    if (!string.IsNullOrEmpty(bg)) HomeBackgroundStore.SetTransient(bg, overlay);
                    f.Preview3ApplyThemeForTest(theme == "cyan", round != "square", layout == "hardcore");
                    f.ClientSize = new Size(1280, 800);
                    f.SetLanguageForTest(lang == "en");
                    f.ShowHome();
                    Pump(500);
                    Shot(f, outPath);
                    Log(logPath, "theme=" + theme + " round=" + round + " layout=" + layout + " lang=" + lang + " bg=" + bg + " overlay=" + overlay + " out=" + outPath + " state=" + f.Preview3ChromeStateForTest());
                    f.Close();
                }
            }
            catch (Exception ex) { Log(logPath, "EX " + ex); Environment.ExitCode = 1; }
            return;
        }
        if (args.Length > 1 && args[1] == "/homebgsettings")
        {
            string outPath = args.Length > 2 ? args[2] : Path.Combine(Application.StartupPath, "homebgsettings.png");
            try
            {
                HomeBackgroundStore.Initialize();
                using (HomeBackgroundForm f = new HomeBackgroundForm())
                {
                    ShowHeadless(f);
                    Pump(500);
                    f.DebugSelectFile("GB_Armor_1.png");
                    Pump(200);
                    Shot(f, outPath);
                    f.Close();
                }
            }
            catch (Exception ex) { File.WriteAllText(Path.Combine(Application.StartupPath, "homebgsettings-error.txt"), ex.ToString()); }
            return;
        }
        if (args.Length > 1 && args[1] == "/versionstress")
        {
            string logPath = Path.Combine(Application.StartupPath, "versionstress-log.txt");
            string oldCache = AppState.CacheDir;
            string temp = Path.Combine(Application.StartupPath, "_versionstress-" + Guid.NewGuid().ToString("N"));
            int fail = 0;
            try
            {
                Directory.CreateDirectory(temp);
                // The archive list reads file metadata. Use a fixed fixture regardless of the installed cache.
                for (int i = 0; i < 13; i++)
                    File.WriteAllText(Path.Combine(temp, "snapshot-" + i + ".json"), "{}");
                AppState.CacheDir = temp;
                using (AppForm f = new AppForm())
                {
                    ShowHeadless(f);
                    f.ShowVersions();
                    Pump(200);
                    VersionPage v = f.VersionPageForTest;
                    foreach (Size size in new[] { new Size(1120, 720), new Size(1280, 800) })
                    {
                        f.ClientSize = size;
                        fail += CheckVersionListScroll(v, size.Width, 13, logPath);
                        for (int i = 0; i < 12; i++)
                            File.WriteAllText(Path.Combine(temp, "extra-" + i + ".json"), "{}");
                        v.Reload();
                        fail += CheckVersionListScroll(v, size.Width, 25, logPath);
                        for (int i = 0; i < 12; i++)
                            File.Delete(Path.Combine(temp, "extra-" + i + ".json"));
                        v.Reload();
                        fail += CheckVersionListScroll(v, size.Width, 13, logPath);
                    }
                }
            }
            catch (Exception ex) { Log(logPath, "EX " + ex); fail++; }
            finally
            {
                try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { }
                AppState.CacheDir = oldCache;
            }
            Log(logPath, "failed=" + fail);
            Environment.ExitCode = fail == 0 ? 0 : 1;
            return;
        }
        if (args.Length > 1 && args[1] == "/versionmetrics")
        {
            string logPath = Path.Combine(Application.StartupPath, "versionmetrics-log.txt");
            try
            {
                AppForm f = new AppForm();
                ShowHeadless(f);
                Pump(300);
                f.ClientSize = new Size(1120, 720);
                f.ShowVersions();
                Pump(250);
                Log(logPath, "1120 " + f.VersionPageForTest.DebugMetrics());
                f.ClientSize = new Size(1280, 800);
                Pump(250);
                Log(logPath, "1280 " + f.VersionPageForTest.DebugMetrics());
                f.SetPaletteForShot(true);
                Log(logPath, "1280cyan " + f.VersionPageForTest.DebugMetrics());
                f.ClientSize = new Size(1536, 864);
                f.SetPaletteForShot(false);
                Pump(250);
                Log(logPath, "1536 " + f.VersionPageForTest.DebugMetrics());
                f.Close();
            }
            catch (Exception ex) { Log(logPath, "EX " + ex); Environment.ExitCode = 1; return; }
            Environment.ExitCode = 0;
            return;
        }
        if (args.Length > 1 && args[1] == "/versionaudit")
        {
            string logPath = Path.Combine(Application.StartupPath, "versionaudit-log.txt");
            int fail = 0;
            try
            {
                AppForm f = new AppForm();
                ShowHeadless(f);
                Pump(300);
                f.ShowVersions();
                Pump(250);
                VersionPage v = f.VersionPageForTest;
                string current = AppState.CurrentVersion;
                string active = v.DebugState();
                Log(logPath, "active " + active);
                if (!active.Contains("buttons=False/False/False")) fail++;
                string alt = current == "20261016_1" ? "20261023_1" : "20261016_1";
                string selected = v.DebugSelect(alt);
                Log(logPath, "selected " + selected);
                if (!selected.Contains("buttons=True/True/True")) fail++;
                bool compared = v.DebugCompareSelected();
                PatchPage pp = f.PatchPageForTest;
                string pOld = pp == null ? "" : pp.SelectedOldForTest;
                string pNew = pp == null ? "" : pp.SelectedNewForTest;
                bool pairMatch = (pOld == alt && pNew == current) || (pOld == current && pNew == alt);
                Log(logPath, "compare-jump ok=" + compared + " old=" + pOld + " new=" + pNew + " pairMatch=" + pairMatch);
                if (!compared || !pairMatch) fail++;
                f.ShowVersions();
                Pump(200);
                string changed = v.DebugSetCurrent(alt);
                Log(logPath, "set-current " + changed);
                if (!changed.Contains("hint=active") || !changed.Contains("buttons=False/False/False")) fail++;
                string deleted = v.DebugTryDeleteActive();
                Log(logPath, "delete-active-guard " + deleted);
                if (!deleted.Contains("before=" + alt) || !deleted.Contains("after=" + alt)) fail++;
                f.SetVersion(current);
                v.DebugSelect(current);
                f.Close();
            }
            catch (Exception ex) { Log(logPath, "EX " + ex); fail++; }
            Log(logPath, "failed=" + fail);
            Environment.ExitCode = fail == 0 ? 0 : 1;
            return;
        }
        if (args.Length > 1 && args[1] == "/homefocusaudit")
        {
            string logPath = Path.Combine(Application.StartupPath, "homefocusaudit-log.txt");
            int fail = 0;
            try
            {
                AppForm f = new AppForm();
                ShowHeadless(f);
                Pump(300);
                HomePage hp = f.HomePageForTest;
                hp.FocusEntry(2);
                f.ShowSection(1);
                Pump(120);
                f.ShowHome();
                Pump(240);
                string brief = "brief-active=" + hp.ActiveEntry;
                Log(logPath, brief);
                if (hp.ActiveEntry != 2) fail++;
                HomeUiMode.Layout = HomeLayout.Hardcore;
                hp.SetLayout();
                hp.FocusEntry(1);
                f.ShowSection(2);
                Pump(120);
                f.ShowHome();
                Pump(240);
                string hard = "hard-active=" + hp.ActiveEntry;
                Log(logPath, hard);
                if (hp.ActiveEntry != 1) fail++;
                f.OpenSettings();
                f.ToggleSettings();
                Pump(160);
                string settings = "settings-close-active=" + hp.ActiveEntry;
                Log(logPath, settings);
                if (hp.ActiveEntry != 1) fail++;
                f.Close();
            }
            catch (Exception ex) { Log(logPath, "EX " + ex); fail++; }
            Log(logPath, "failed=" + fail);
            Environment.ExitCode = fail == 0 ? 0 : 1;
            return;
        }
        if (args.Length > 1 && args[1] == "/homebgdialog")
        {
            string outPath = args.Length > 2 ? args[2] : Path.Combine(Application.StartupPath, "homebgdialog.png");
            string image = args.Length > 3 ? args[3] : "GB_Armor_1.png";
            int ov = args.Length > 4 ? int.Parse(args[4]) : 75;
            try
            {
                AppForm f = new AppForm();
                ShowHeadless(f);
                Pump(400);
                using (HomeBackgroundForm d = new HomeBackgroundForm(f.HomePageForTest))
                {
                    ShowHeadless(d);
                    Pump(350);
                    d.DebugSelectFile(image);
                    d.DebugSetOverlay(ov);
                    Pump(250);
                    Shot(d, outPath);
                    d.Close();
                }
                f.Close();
            }
            catch (Exception ex) { File.WriteAllText(Path.Combine(Application.StartupPath, "homebgdialog-error.txt"), ex.ToString()); }
            return;
        }
        if (args.Length > 1 && args[1] == "/homebgapply")
        {
            try
            {
                HomeBackgroundStore.Initialize();
                int ov = args.Length > 3 ? int.Parse(args[3]) : 75;
                string err;
                bool ok = HomeBackgroundStore.Apply(args.Length > 2 ? args[2] : "", ov, out err);
                File.WriteAllText(Path.Combine(Application.StartupPath, "homebgapply-log.txt"),
                    "ok=" + ok + " error=" + (err ?? "-") + " file=" + HomeBackgroundStore.FileName +
                    " overlay=" + HomeBackgroundStore.Overlay + " image=" + (HomeBackgroundStore.Image != null));
            }
            catch (Exception ex) { File.WriteAllText(Path.Combine(Application.StartupPath, "homebgapply-log.txt"), ex.ToString()); }
            return;
        }
        if (args.Length > 1 && args[1] == "/homebgaudit")
        {
            string logPath = Path.Combine(Application.StartupPath, "homebgaudit-log.txt");
            int fail = 0;
            byte[] original = null;
            bool hadConfig = false;
            try
            {
                if (File.Exists(HomeBackgroundStore.ConfigPath))
                {
                    hadConfig = true;
                    original = File.ReadAllBytes(HomeBackgroundStore.ConfigPath);
                }
                HomeBackgroundStore.Initialize();
                List<string> files = HomeBackgroundStore.ListFiles();
                int thumbs = 0;
                foreach (string f in files)
                    if (HomeBackgroundStore.LoadThumb(Path.Combine(HomeBackgroundStore.BackgroundDir, f), 72, 44) != null) thumbs++;
                Log(logPath, "files=" + files.Count + " thumbs=" + thumbs);
                if (files.Count != 7 || thumbs != 7) fail++;
                string err;
                bool a = HomeBackgroundStore.Apply("FRG_Inf_1.png", 40, out err);
                HomeBackgroundStore.ReloadForTest();
                Log(logPath, "apply-dark=" + a + " file=" + HomeBackgroundStore.FileName + " overlay=" + HomeBackgroundStore.Overlay + " image=" + (HomeBackgroundStore.Image != null));
                if (!a || HomeBackgroundStore.FileName != "FRG_Inf_1.png" || HomeBackgroundStore.Overlay != 40 || HomeBackgroundStore.Image == null) fail++;
                bool n = HomeBackgroundStore.Apply("", 55, out err);
                HomeBackgroundStore.ReloadForTest();
                Log(logPath, "apply-none=" + n + " file=" + HomeBackgroundStore.FileName + " overlay=" + HomeBackgroundStore.Overlay + " image=" + (HomeBackgroundStore.Image != null));
                if (!n || HomeBackgroundStore.FileName != "" || HomeBackgroundStore.Overlay != 55 || HomeBackgroundStore.Image != null) fail++;
                string missingErr;
                bool m = HomeBackgroundStore.Apply("__missing__.png", 75, out missingErr);
                Log(logPath, "apply-missing=" + m + " err=" + (missingErr ?? "-"));
                if (m) fail++;
                string badPath = Path.Combine(HomeBackgroundStore.BackgroundDir, "__corrupt.png");
                try
                {
                    File.WriteAllBytes(badPath, new byte[] { 1, 2, 3, 4, 5 });
                    string badErr;
                    bool c = HomeBackgroundStore.Apply("__corrupt.png", 75, out badErr);
                    Log(logPath, "apply-corrupt=" + c + " err=" + (badErr ?? "-"));
                    if (c) fail++;
                }
                finally { try { if (File.Exists(badPath)) File.Delete(badPath); } catch { } }

                string[] invalidConfigs = new string[] {
                    "{\"file\":\"FRG_Inf_1.png\",\"overlay\":13",
                    "{\"file\":1,\"overlay\":50}",
                    "{\"file\":\"FRG_Inf_1.png\",\"overlay\":101}",
                    "{\"file\":\"../FRG_Inf_1.png\",\"overlay\":50}"
                };
                for (int ci = 0; ci < invalidConfigs.Length; ci++)
                {
                    File.WriteAllText(HomeBackgroundStore.ConfigPath, invalidConfigs[ci]);
                    string preserved = File.ReadAllText(HomeBackgroundStore.ConfigPath);
                    HomeBackgroundStore.ReloadForTest();
                    Log(logPath, "invalid-json-" + ci + " file=" + HomeBackgroundStore.FileName + " overlay=" + HomeBackgroundStore.Overlay + " image=" + (HomeBackgroundStore.Image != null));
                    if (HomeBackgroundStore.FileName != "" || HomeBackgroundStore.Overlay != 75 || HomeBackgroundStore.Image != null) fail++;
                    if (File.ReadAllText(HomeBackgroundStore.ConfigPath) != preserved) fail++;
                }
                File.WriteAllText(HomeBackgroundStore.ConfigPath, "{\"file\":\"\",\"overlay\":0}");
                HomeBackgroundStore.ReloadForTest();
                Log(logPath, "boundary-0 file=" + HomeBackgroundStore.FileName + " overlay=" + HomeBackgroundStore.Overlay);
                if (HomeBackgroundStore.FileName != "" || HomeBackgroundStore.Overlay != 0 || HomeBackgroundStore.Image != null) fail++;
                File.WriteAllText(HomeBackgroundStore.ConfigPath, "{\"file\":\"FRG_Inf_1.png\",\"overlay\":100}");
                HomeBackgroundStore.ReloadForTest();
                Log(logPath, "boundary-100 file=" + HomeBackgroundStore.FileName + " overlay=" + HomeBackgroundStore.Overlay + " image=" + (HomeBackgroundStore.Image != null));
                if (HomeBackgroundStore.FileName != "FRG_Inf_1.png" || HomeBackgroundStore.Overlay != 100 || HomeBackgroundStore.Image == null) fail++;
            }
            catch (Exception ex) { Log(logPath, "EX " + ex.GetType().Name + ": " + ex.Message); fail++; }
            finally
            {
                try
                {
                    if (hadConfig) File.WriteAllBytes(HomeBackgroundStore.ConfigPath, original);
                    else if (File.Exists(HomeBackgroundStore.ConfigPath)) File.Delete(HomeBackgroundStore.ConfigPath);
                }
                catch { }
            }
            Log(logPath, "failed=" + fail);
            Environment.ExitCode = fail == 0 ? 0 : 1;
            return;
        }
        if (args.Length > 1 && args[1] == "/patch")
        {
            string outPath = args.Length > 2 ? args[2] : Path.Combine(Application.StartupPath, "patch.png");
            string logPath = Path.Combine(Application.StartupPath, "patch-log.txt");
            try
            {
                Log(logPath, "start");
                using (AppForm f = new AppForm())
                {
                    Log(logPath, "form");
                    ShowHeadless(f);
                    f.ShowSection(2);
                    Pump(400);
                    Log(logPath, "navigated");
                    f.GeneratePatchForShot();
                    int waited = 0;
                    for (int i = 0; i < 240 && !f.PatchReadyForShot() && f.PatchRunningForShot(); i++) { Pump(500); waited += 500; }
                    Log(logPath, "generated=" + f.PatchReadyForShot() + " waited=" + waited + " status=" + f.PatchStatusForShot());
                    Environment.ExitCode = f.PatchReadyForShot() ? 0 : 1;
                    Pump(500);
                    byte[] browserShot = null;
                    if (f.PatchReadyForShot()) {
                        try {
                            Task<byte[]> capture = f.CapturePatchForShot();
                            for (int i = 0; i < 60 && !capture.IsCompleted; i++) Pump(250);
                            if (capture.IsCompleted && !capture.IsFaulted && !capture.IsCanceled) browserShot = capture.Result;
                            else Log(logPath, "browser capture failed or timed out");
                        } catch (Exception ex) { Log(logPath, "browser capture error=" + ex.Message); }
                    }
                    Shot(f, outPath, browserShot, f.PatchBrowserBoundsForShot());
                    Log(logPath, "shot=" + File.Exists(outPath));
                    f.Close();
                }
            }
            catch (Exception ex) { Log(logPath, "EX " + ex.GetType().Name + ": " + ex.Message); }
            return;
        }
        if (args.Length > 1 && args[1] == "/shotweb")
        {
            string id = args.Length > 2 ? args[2] : "Unit_Leopard_2A4_NL";
            string outPath = args.Length > 3 ? args[3] : Path.Combine(Application.StartupPath, "shots", "unit-web.png");
            int w = args.Length > 4 ? int.Parse(args[4]) : 1280;
            int h = args.Length > 5 ? int.Parse(args[5]) : 800;
            bool cyan = args.Length > 6 && args[6] == "cyan";
            bool en = args.Length > 7 && args[7] == "en";
            string ver = args.Length > 8 && args[8] != "-" ? args[8] : null;
            string action = args.Length > 9 ? args[9] : "";
            string logPath = Path.Combine(Application.StartupPath, "shotweb-log.txt");
            try
            {
                using (AppForm f = new AppForm())
                {
                    ShowHeadless(f);
                    Pump(350);
                    f.ClientSize = new Size(w, h);
                    if (!string.IsNullOrEmpty(ver)) f.SetVersion(ver, false);
                    f.SetPaletteForShot(cyan);
                    f.SetLanguageForTest(en);
                    f.ShowSection(0);
                    Pump(600);
                    UnitPage p = f.UnitPageForTest;
                    p.DebugSelectUnit(id);
                    for (int i = 0; i < 120 && !p.WebReadyForShot && !p.WebFallbackForShot; i++) Pump(150);
                    Log(logPath, "unit=" + id + " ready=" + p.WebReadyForShot + " fallback=" + p.WebFallbackForShot + " web=" + (p.WebDetailForTest == null ? "-" : p.WebDetailForTest.DebugState()));
                    if (p.WebReadyForShot) Pump(1200); // let async portraits/lineart decode before capture
                    if (p.WebReadyForShot && !string.IsNullOrEmpty(action))
                    {
                        if (action == "lastweapon" && p.WebDetailForTest != null)
                        {
                            p.WebDetailForTest.SelectWeapon(5);
                            Pump(500);
                            Log(logPath, "action=lastweapon");
                        }
                        else if (action == "div")
                        {
                            Task<string> act = p.WebEvaluateForShot("document.getElementById('btnDivToggle').click(); 'ready'");
                            for (int i = 0; i < 40 && !act.IsCompleted; i++) Pump(100);
                            Log(logPath, "action=div result=" + (act.IsCompleted && !act.IsFaulted ? (act.Result ?? "null") : "pending/error"));
                            Pump(500);
                        }
                        else if (action == "collapse")
                        {
                            p.ToggleSidebar();
                            Pump(500);
                            Log(logPath, "collapse=" + p.SidebarCollapsed + " toggleVisible=" + f.SidebarToggleVisibleForTest + " toggleText=" + f.SidebarToggleTextForTest);
                        }
                        else if (action == "expand")
                        {
                            if (p.SidebarCollapsed) p.ToggleSidebar();
                            Pump(500);
                            Log(logPath, "expand=" + p.SidebarCollapsed + " toggleVisible=" + f.SidebarToggleVisibleForTest + " toggleText=" + f.SidebarToggleTextForTest);
                        }
                        else if (action == "compare-return")
                        {
                            if (!p.SidebarCollapsed) p.ToggleSidebar();
                            Pump(300);
                            Task<string> click = p.WebEvaluateForShot("document.getElementById('btnOpenCompare').click(); 'ready'");
                            for (int i = 0; i < 30 && !click.IsCompleted; i++) Pump(100);
                            Pump(500);
                            Log(logPath, "compare-return inCompare=" + (f.CurrentPageForTest == null ? "null" : f.CurrentPageForTest.GetType().Name) + " toggleVisible=" + f.SidebarToggleVisibleForTest);
                            f.ShowSection(0);
                            Pump(500);
                            Log(logPath, "compare-return backCollapsed=" + p.SidebarCollapsed + " toggleVisible=" + f.SidebarToggleVisibleForTest + " toggleText=" + f.SidebarToggleTextForTest + " searchVisible=" + p.SearchVisibleForTest);
                        }
                        else if (action == "fallback")
                        {
                            p.ForceGdiFallbackForTest();
                            Pump(700);
                            Log(logPath, "fallback webFallback=" + p.WebFallbackForShot + " nativeCompare=" + p.NativeCompareVisibleForTest + " toggleVisible=" + f.SidebarToggleVisibleForTest + " detail=" + (p.DetailForTest == null ? "null" : "ok"));
                        }
                        else if (action == "hidden")
                        {
                            Log(logPath, "hidden-unit=" + f.SidebarToggleVisibleForTest + " nativeCompare=" + p.NativeCompareVisibleForTest);
                            f.ShowHome();
                            Pump(300);
                            Log(logPath, "hidden-home=" + f.SidebarToggleVisibleForTest);
                            f.ShowSection(1);
                            Pump(300);
                            Log(logPath, "hidden-deck=" + f.SidebarToggleVisibleForTest);
                            f.ShowSection(0);
                            Pump(300);
                            Log(logPath, "hidden-unit-back=" + f.SidebarToggleVisibleForTest);
                        }
                        else if (action == "collapse-state")
                        {
                            if (!p.SidebarCollapsed) p.ToggleSidebar();
                            Pump(300);
                            f.SetLanguageForTest(true);
                            f.SetPaletteForShot(true);
                            f.SetVersion("20261023_1", false);
                            Pump(700);
                            Log(logPath, "collapse-state collapsed=" + p.SidebarCollapsed + " searchVisible=" + p.SearchVisibleForTest + " toggleVisible=" + f.SidebarToggleVisibleForTest + " toggleText=" + f.SidebarToggleTextForTest);
                        }
                        else if (action == "compare")
                        {
                            Task<string> click = p.WebEvaluateForShot("document.getElementById('btnOpenCompare').click(); 'ready'");
                            for (int i = 0; i < 30 && !click.IsCompleted; i++) Pump(100);
                            Pump(500);
                            Log(logPath, "compare page=" + (f.ComparePageForTest == null ? "null" : "ok") + " current=" + (f.CurrentPageForTest == null ? "null" : f.CurrentPageForTest.GetType().Name));
                        }
                        else if (action == "scroll-keep")
                        {
                            p.SetScrollForTest(5000);
                            Pump(250);
                            string before = p.DebugState();
                            p.ToggleSidebar();
                            Pump(400);
                            p.ToggleSidebar();
                            Pump(500);
                            Log(logPath, "scroll-keep before=" + before + " after=" + p.DebugState());
                        }
                        else if (action == "focus")
                        {
                            p.WebFocusSearchForShot();
                            Pump(1200);
                            Log(logPath, "focus " + p.WebStateForShot());
                        }
                        else if (action == "fallback")
                        {
                            p.ForceGdiFallbackForTest();
                            Pump(900);
                        }
                        else if (action == "reload")
                        {
                            if (p.WebDetailForTest != null)
                            {
                                Task<string> vet = p.WebEvaluateForShot("document.querySelector('[data-vet=\"2\"]')?.click(); 'ready'");
                                for (int i = 0; i < 20 && !vet.IsCompleted; i++) Pump(100);
                                p.WebDetailForTest.SelectWeapon(5);
                                Pump(500);
                                Log(logPath, "reload-before " + p.WebStateForShot());
                                p.WebReloadForShot();
                                for (int i = 0; i < 80 && !p.WebReadyForShot; i++) Pump(100);
                                Pump(1200);
                                Task<string> txt = p.WebTextForShot();
                                for (int i = 0; i < 50 && !txt.IsCompleted; i++) Pump(100);
                                string body = txt.IsCompleted && !txt.IsFaulted ? (txt.Result ?? "") : "timeout";
                                Log(logPath, "reload-after " + p.WebStateForShot() + " hasVet2=" + (body.Contains("2★") ? "1" : "0") + " hasW6=" + (body.Contains("#6") ? "1" : "0"));
                            }
                        }
                        else if (action == "transient")
                        {
                            Task<string> open = p.WebEvaluateForShot("document.getElementById('btnDivToggle').click(); 'ready'");
                            for (int i = 0; i < 25 && !open.IsCompleted; i++) Pump(100);
                            Pump(300);
                            Task<string> cls1 = p.WebEvaluateForShot("document.getElementById('divPopover').className");
                            for (int i = 0; i < 20 && !cls1.IsCompleted; i++) Pump(100);
                            string before = cls1.IsCompleted && !cls1.IsFaulted ? (cls1.Result ?? "") : "?";
                            p.WebFocusSearchForShot();
                            Pump(500);
                            Task<string> cls2 = p.WebEvaluateForShot("document.getElementById('divPopover').className");
                            for (int i = 0; i < 20 && !cls2.IsCompleted; i++) Pump(100);
                            string after = cls2.IsCompleted && !cls2.IsFaulted ? (cls2.Result ?? "") : "?";
                            Log(logPath, "transient before=" + before + " after=" + after);
                        }
                        else if (action == "arrow")
                        {
                            if (p.WebDetailForTest != null)
                            {
                                int before = p.WebDetailForTest.LastWeaponIndex;
                                Task<string> key = p.WebEvaluateForShot("document.dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowDown',bubbles:true})); 'ready'");
                                for (int i = 0; i < 20 && !key.IsCompleted; i++) Pump(100);
                                Pump(500);
                                Log(logPath, "arrow before=" + before + " after=" + p.WebDetailForTest.LastWeaponIndex);
                            }
                        }
                        else if (action == "copy")
                        {
                            Task<string> act = p.WebEvaluateForShot("document.getElementById('btnCopyId').click(); 'ready'");
                            for (int i = 0; i < 40 && !act.IsCompleted; i++) Pump(100);
                            Pump(250);
                            string clip = "";
                            try { clip = Clipboard.GetText(); } catch { }
                            Task<string> toast = p.WebEvaluateForShot("(document.getElementById('toast').textContent || '') + '|' + (document.getElementById('toast').className || '')");
                            for (int i = 0; i < 24 && !toast.IsCompleted; i++) Pump(100);
                            string toastText = toast.IsCompleted && !toast.IsFaulted && !toast.IsCanceled ? (toast.Result ?? "null") : "pending/error";
                            Log(logPath, "action=copy id=" + clip + " result=" + (act.IsCompleted && !act.IsFaulted ? (act.Result ?? "null") : "pending/error") + " toast=" + toastText);
                            Pump(300);
                        }
                    }
                    if (p.WebReadyForShot)
                    {
                        Task<string> txt = p.WebTextForShot();
                        for (int i = 0; i < 40 && !txt.IsCompleted; i++) Pump(100);
                        if (txt.IsCompleted && !txt.IsFaulted && !txt.IsCanceled)
                            Log(logPath, "text=" + (txt.Result == null ? "null" : (txt.Result.Length > 500 ? txt.Result.Substring(0, 500) : txt.Result)));
                        string dto = p.WebDtoForShot;
                        Log(logPath, "dto=" + (dto == null ? "null" : (dto.Length > 1200 ? dto.Substring(0, 1200) : dto)));
                    }
                    byte[] browserShot = null;
                    if (p.WebReadyForShot)
                    {
                        for (int attempt = 0; attempt < 2 && browserShot == null; attempt++)
                        {
                            Task<byte[]> cap = p.CaptureWebForShot();
                            for (int i = 0; i < 28 && !cap.IsCompleted; i++) Pump(100);
                            if (cap.IsCompleted && !cap.IsFaulted && !cap.IsCanceled) browserShot = cap.Result;
                            if (browserShot == null) browserShot = p.CaptureWebWindowForShot();
                            if (browserShot == null) Pump(700);
                        }
                    }
                    Log(logPath, "capture=" + (browserShot == null ? "none" : browserShot.Length.ToString()) + " bounds=" + p.WebBoundsForShot());
                    Shot(f, outPath, browserShot, p.WebBoundsForShot());
                    Log(logPath, "saved=" + File.Exists(outPath));
                    f.Close();
                }
            }
            catch (Exception ex) { Log(logPath, "EX " + ex.GetType().Name + ": " + ex.Message); Environment.ExitCode = 1; }
            return;
        }
        if (args.Length > 1 && args[1] == "/fontaudit")
        {
            string logPath = Path.Combine(Application.StartupPath, "fontaudit-log.txt");
            bool allOk = true;
            try
            {
                using (AppForm f = new AppForm())
                {
                    ShowHeadless(f);
                    Pump(350);
                    f.ClientSize = new Size(1280, 800);
                    f.SetVersion("20261023_1", false);
                    f.ShowSection(0);
                    Pump(500);
                    UnitPage p = f.UnitPageForTest;
                    p.DebugSelectUnit("Unit_Leopard_2A4_NL");
                    for (int i = 0; i < 120 && !p.WebReadyForShot; i++) Pump(100);
                    if (!p.WebReadyForShot || p.WebDetailForTest == null)
                    {
                        Log(logPath, "detail=NOT-READY");
                        allOk = false;
                    }
                    else if (!FontAuditPage("detail", p.WebDetailForTest.EvaluateAsync, logPath)) allOk = false;
                    p.ShutdownWebForTest();
                    Pump(500);

                    f.ShowCompare("Unit_BM21_Grad_DDR");
                    Pump(700);
                    UnitComparePage c = f.ComparePageForTest;
                    for (int i = 0; i < 120 && c != null && !c.WebReadyForShot; i++) Pump(100);
                    if (c == null || !c.WebReadyForShot || c.WebCompareForTest == null)
                    {
                        Log(logPath, "compare=NOT-READY");
                        allOk = false;
                    }
                    else if (!FontAuditPage("compare", c.WebCompareForTest.EvaluateAsync, logPath))
                    {
                        Log(logPath, "compare retry after reload");
                        c.WebCompareForTest.ReloadForTest();
                        for (int i = 0; i < 180 && !c.WebReadyForShot; i++) Pump(100);
                        Pump(1500);
                        if (!FontAuditPage("compare-retry", c.WebCompareForTest.EvaluateAsync, logPath)) allOk = false;
                    }
                    c.ShutdownWebForTest();
                    Pump(700);

                    f.ShowSection(1);
                    Pump(800);
                    DeckPage d = f.DeckPageForTest;
                    for (int i = 0; i < 300 && d != null && !d.WebReadyForShot && !d.WebDeckFallbackForTest; i++) Pump(100);
                    if (d != null && !d.WebReadyForShot && !d.WebDeckFallbackForTest && d.WebDeckForTest != null)
                    {
                        d.WebDeckForTest.EnsureStarted();
                        for (int i = 0; i < 180 && !d.WebReadyForShot && !d.WebDeckFallbackForTest; i++) Pump(100);
                    }
                    if (d == null || !d.WebReadyForShot || d.WebDeckForTest == null)
                    {
                        Log(logPath, "deck=NOT-READY fallback=" + (d != null && d.WebDeckFallbackForTest));
                        allOk = false;
                    }
                    else if (!FontAuditPage("deck", d.WebDeckForTest.EvaluateAsync, logPath)) allOk = false;
                    f.Close();
                }
            }
            catch (Exception ex) { Log(logPath, "EX " + ex.GetType().Name + ": " + ex.Message); allOk = false; }
            Log(logPath, "RESULT " + (allOk ? "PASS" : "FAIL") + " exit=" + (allOk ? 0 : 1));
            Environment.ExitCode = allOk ? 0 : 1;
            return;
        }
        if (args.Length > 1 && args[1] == "/fontcheck")
        {
            string logPath = Path.Combine(Application.StartupPath, "fontcheck-log.txt");
            bool ok = true;
            try
            {
                EndfieldFonts.Ensure();
                Log(logPath, "summary=" + EndfieldFonts.Summary);
                Log(logPath, "errors=" + EndfieldFonts.Errors);
                if (!EndfieldFonts.Available) { Log(logPath, "fonts dir missing -> fallback expected"); ok = false; }
                using (Bitmap probe = new Bitmap(8, 8))
                using (Graphics g = Graphics.FromImage(probe))
                {
                    ok &= FontCheckOne(logPath, "FBase", Endfield.FBase, "IBM Plex Sans SC", g);
                    ok &= FontCheckOne(logPath, "FBold", Endfield.FBold, "IBM Plex Sans SC", g);
                    ok &= FontCheckOne(logPath, "FTitleBig", Endfield.FTitleBig, "IBM Plex Sans SC", g);
                    ok &= FontCheckOne(logPath, "FMono", Endfield.FMono, "IBM Plex Mono", g);
                    ok &= FontCheckOne(logPath, "FMonoS", Endfield.FMonoS, "IBM Plex Mono", g);
                    ok &= FontCheckOne(logPath, "FBrand", Endfield.FBrand, "Space Grotesk", g);
                    ok &= FontCheckOne(logPath, "HomeUiFonts.BriefBrand", HomeUiFonts.BriefBrand, "Space Grotesk", g);
                    ok &= FontCheckOne(logPath, "HomeUiFonts.BriefLabel", HomeUiFonts.BriefLabel, "Share Tech Mono", g);
                    ok &= FontCheckOne(logPath, "HomeUiFonts.BriefDesc", HomeUiFonts.BriefDesc, "IBM Plex Sans SC", g);
                }
                Log(logPath, "RESULT " + (ok ? "PASS" : "FAIL") + " exit=" + (ok ? 0 : 1));
            }
            catch (Exception ex) { Log(logPath, "EX " + ex.GetType().Name + ": " + ex.Message); ok = false; }
            Environment.ExitCode = ok ? 0 : 1;
            return;
        }
        if (args.Length > 1 && args[1] == "/scrollclip")
        {
            string logPath = Path.Combine(Application.StartupPath, "scrollclip-log.txt");
            try
            {
                using (AppForm f = new AppForm())
                {
                    ShowHeadless(f);
                    Pump(350);
                    f.ClientSize = new Size(1280, 792);
                    f.SetVersion("20261023_1", false);
                    f.ShowSection(0);
                    Pump(500);
                    UnitPage p = f.UnitPageForTest;
                    p.DebugFilter("Marder", null, null);
                    Pump(400);
                    p.DebugSetScrollPixel(2);
                    Pump(300);
                    Log(logPath, "scrolled " + p.DebugClipProbe() + " " + p.DebugState());
                    Shot(f, Path.Combine(Application.StartupPath, "shots", "unit-list-partial-top.png"));
                    p.DebugSetScrollPixel(0);
                    Pump(250);
                    Log(logPath, "top " + p.DebugClipProbe());
                    p.DebugSetScrollPixel(100000);
                    Pump(250);
                    Log(logPath, "bottom " + p.DebugClipProbe());
                    f.Close();
                }
                Environment.ExitCode = 0;
            }
            catch (Exception ex) { Log(logPath, "EX " + ex.GetType().Name + ": " + ex.Message); Environment.ExitCode = 1; }
            return;
        }
        if (args.Length > 1 && args[1] == "/shotcompare")
        {
            string id = args.Length > 2 ? args[2] : "Unit_BM21_Grad_DDR";
            string outPath = args.Length > 3 ? args[3] : Path.Combine(Application.StartupPath, "shots", "compare-web.png");
            int w = args.Length > 4 ? int.Parse(args[4]) : 1280;
            int h = args.Length > 5 ? int.Parse(args[5]) : 800;
            bool cyan = args.Length > 6 && args[6] == "cyan";
            bool en = args.Length > 7 && args[7] == "en";
            string ver = args.Length > 8 && args[8] != "-" ? args[8] : null;
            string action = args.Length > 9 ? args[9] : "";
            bool onscreen = args.Length > 10 && args[10] == "on";
            string logPath = Path.Combine(Application.StartupPath, "shotcompare-log.txt");
            try
            {
                using (AppForm f = new AppForm())
                {
                    if (w < 1120 || h < 720) f.MinimumSize = Size.Empty;
                    if (onscreen) { f.StartPosition = FormStartPosition.Manual; f.Location = new Point(40, 40); f.TopMost = true; f.Show(); f.Activate(); }
                    else ShowHeadless(f);
                    Pump(350);
                    f.ClientSize = new Size(w, h);
                    if (!string.IsNullOrEmpty(ver)) f.SetVersion(ver, false);
                    f.SetPaletteForShot(cyan);
                    f.SetLanguageForTest(en);
                    f.ShowCompare(id);
                    Pump(500);
                    UnitComparePage p = f.ComparePageForTest;
                    for (int i = 0; i < 120 && p != null && !p.WebReadyForShot && !p.WebFallbackForShot; i++) Pump(150);
                    if (p != null && p.WebReadyForShot && !string.IsNullOrEmpty(action))
                    {
                        if (action == "same")
                        {
                            p.WebRequestForTest("same", "20261023_1", "20261023_1", "Unit_T80BV_SOV", "Unit_Leopard_2A4_NL");
                            Pump(700);
                        }
                        else if (action == "reload")
                        {
                            p.WebCompareForTest.ReloadForTest();
                            for (int i = 0; i < 100 && !p.WebReadyForShot; i++) Pump(100);
                            Pump(700);
                        }
                        else if (action == "first")
                        {
                            p.SetContext("20260825v1_stable", "Unit_BM21_Grad_DDR");
                            Pump(800);
                            Log(logPath, "first " + p.DebugState() + " web=" + p.WebStateForShot());
                        }
                        else if (action == "missing")
                        {
                            p.WebRequestForTest("cross", "20261016_1", "20261023_1", "Unit_2K12_KUB_HON", null);
                            Pump(600);
                            p.WebRequestForTest("cross", "20261023_1", "20261023_1", null, null);
                            Pump(600);
                            p.WebRequestForTest("cross", "20261016_1", "20261016_1", null, null);
                            Pump(800);
                            Log(logPath, "missing " + p.DebugState() + " web=" + p.WebStateForShot());
                            p.WebRequestForTest("same", "20261016_1", "20261016_1", "Unit_2K12_KUB_HON", "Unit_M1A1_Abrams_US");
                            Pump(600);
                            p.WebRequestForTest("same", "20261023_1", "20261023_1", null, null);
                            Pump(600);
                            p.WebRequestForTest("same", "20261016_1", "20261016_1", null, null);
                            Pump(800);
                            Log(logPath, "missing-same " + p.DebugState() + " web=" + p.WebStateForShot());
                        }
                        else if (action == "roundtrip")
                        {
                            p.WebRequestForTest("same", "20261023_1", "20261023_1", "Unit_T80BV_SOV", "Unit_Leopard_2A4_NL");
                            Pump(600);
                            p.WebRequestForTest("same", "20261023_1", "20261023_1", "Unit_T80BV_SOV", "Unit_Leopard_2A4_NL");
                            Pump(600);
                            p.WebRequestForTest("cross", "20261023_1", "20261023_1", null, null);
                            Pump(800);
                            Log(logPath, "roundtrip " + p.DebugState() + " web=" + p.WebStateForShot());
                        }
                        else if (action == "swap")
                        {
                            p.WebRequestForTest("same", "20261023_1", "20261023_1", "Unit_T80BV_SOV", "Unit_Leopard_2A4_NL");
                            Pump(700);
                            Task<string> set = p.WebEvaluateForShot("document.querySelector('[data-vet-side=\"a\"][data-vet=\"0\"]').click(); document.querySelector('[data-vet-side=\"b\"][data-vet=\"2\"]').click(); document.querySelector('[data-wpn-side=\"a\"][data-wpn-idx=\"1\"]').click(); document.querySelector('[data-wpn-side=\"b\"][data-wpn-idx=\"2\"]').click(); 'ready'");
                            for (int i = 0; i < 30 && !set.IsCompleted; i++) Pump(100);
                            Pump(700);
                            Log(logPath, "swap-before " + p.WebStateForShot());
                            Task<string> sw = p.WebEvaluateForShot("document.getElementById('btnSwap').click(); 'ready'");
                            for (int i = 0; i < 30 && !sw.IsCompleted; i++) Pump(100);
                            Pump(900);
                            Log(logPath, "swap-after " + p.WebStateForShot());
                        }
                        else if (action == "calloutaudit")
                        {
                            p.WebRequestForTest("same", "20261023_1", "20261023_1", "Unit_T80BV_SOV", "Unit_Leopard_2A4_NL");
                            Pump(2200);
                            const string geo = @"(function(){
  var svg=document.getElementById('duelApSvg');
  if(!svg) return JSON.stringify({svg:false});
  var gs=[].slice.call(svg.querySelectorAll('g.ap-callout'));
  var sr=svg.getBoundingClientRect();
  var boxes=gs.map(function(g){var r=g.getBoundingClientRect();return {x:r.left-sr.left,y:r.top-sr.top,w:r.width,h:r.height,t:g.textContent.trim()};});
  var ov=0,i,j,a,b;
  for(i=0;i<boxes.length;i++)for(j=i+1;j<boxes.length;j++){a=boxes[i];b=boxes[j];if(a.x<b.x+b.w-0.5&&b.x<a.x+a.w-0.5&&a.y<b.y+b.h-0.5&&b.y<a.y+a.h-0.5)ov++;}
  var of=0;
  for(i=0;i<boxes.length;i++){a=boxes[i];if(a.x<-0.5||a.y<-0.5||a.x+a.w>sr.width+0.5||a.y+a.h>sr.height+0.5)of++;}
  return JSON.stringify({svg:true,n:boxes.length,overlap:ov,overflow:of,txt:boxes.map(function(b){return b.t;})});
})()";
                            Task<string> ca = p.WebEvaluateForShot(geo);
                            for (int i = 0; i < 200 && !ca.IsCompleted; i++) Pump(100);
                            string r = ca.IsCompleted && !ca.IsFaulted ? (ca.Result ?? "null") : "pending/error";
                            string rj = JsonText(r);
                            Log(logPath, "callout " + rj);
                            if (rj.IndexOf("\"overlap\":0", StringComparison.Ordinal) < 0 ||
                                rj.IndexOf("\"overflow\":0", StringComparison.Ordinal) < 0) Environment.ExitCode = 1;
                        }
                        else if (action == "samescroll" || action == "scrollap")
                        {
                            if (action == "samescroll")
                            {
                                p.WebRequestForTest("same", "20261023_1", "20261023_1", "Unit_T80BV_SOV", "Unit_Leopard_2A4_NL");
                                Pump(2200);
                            }
                            Task<string> sc = p.WebEvaluateForShot("var ps=document.getElementById('pageScroll');var e=document.getElementById('duelApSvg');if(e)e.scrollIntoView({block:'center'});if(ps)ps.scrollTop=ps.scrollTop+260;JSON.stringify({top:ps?ps.scrollTop:-1,h:ps?ps.scrollHeight:-1,svg:!!e})");
                            for (int i = 0; i < 150 && !sc.IsCompleted; i++) Pump(100);
                            Log(logPath, "scroll " + (sc.IsCompleted && !sc.IsFaulted ? sc.Result : "pending/error"));
                            Pump(900);
                        }
                        else if (action == "swaponly")
                        {
                            Task<string> sw = p.WebEvaluateForShot("document.getElementById('btnSwap').click(); 'ready'");
                            for (int i = 0; i < 30 && !sw.IsCompleted; i++) Pump(100);
                            Pump(900);
                            Log(logPath, "swaponly " + p.WebStateForShot());
                        }
                        else if (action == "lang")
                        {
                            p.WebRequestForTest("cross", "20261016_1", "20261023_1", "Unit_2K12_KUB_HON", null);
                            Pump(700);
                            f.SetLanguageForTest(true);
                            Pump(900);
                            Task<string> st = p.WebStatusForShot();
                            for (int i = 0; i < 20 && !st.IsCompleted; i++) Pump(100);
                            Log(logPath, "lang " + p.WebStateForShot() + " status=" + (st.IsCompleted && !st.IsFaulted ? st.Result : "?"));
                        }
                        else if (action == "fallback")
                        {
                            p.ForceGdiFallbackForTest();
                            Pump(700);
                        }
                        else if (action == "back")
                        {
                            Task<string> click = p.WebEvaluateForShot("document.getElementById('btnBackDetail').click(); 'ready'");
                            for (int i = 0; i < 25 && !click.IsCompleted; i++) Pump(100);
                            Pump(500);
                            Log(logPath, "back current=" + (f.CurrentPageForTest == null ? "null" : f.CurrentPageForTest.GetType().Name));
                        }
                    }
                    Log(logPath, "id=" + id + " action=" + action + " ready=" + (p != null && p.WebReadyForShot) + " fallback=" + (p != null && p.WebFallbackForShot) + " state=" + (p == null ? "null" : p.WebStateForShot()));
                    if (p != null && p.WebReadyForShot) Pump(1200);
                    byte[] browserShot = null;
                    if (p != null && p.WebReadyForShot)
                    {
                        for (int attempt = 0; attempt < 4; attempt++)
                        {
                            if (attempt > 0) Pump(1200);
                            Task<byte[]> cap = p.CaptureWebForShot();
                            for (int i = 0; i < 80 && !cap.IsCompleted; i++) Pump(100);
                            if (cap.IsCompleted && !cap.IsFaulted && !cap.IsCanceled) browserShot = cap.Result;
                            if (browserShot == null) browserShot = p.WebCompareForTest == null ? null : p.WebCompareForTest.CaptureWindowPng();
                            if (browserShot != null && browserShot.Length >= 20000) break;
                        }
                    }
                    Log(logPath, "capture=" + (browserShot == null ? "none" : browserShot.Length.ToString()) + " bounds=" + (p == null ? Rectangle.Empty : p.WebBoundsForShot()));
                    Shot(f, outPath, browserShot, p == null ? Rectangle.Empty : p.WebBoundsForShot());
                    Log(logPath, "saved=" + File.Exists(outPath));
                    f.Close();
                }
            }
            catch (Exception ex) { Log(logPath, "EX " + ex.GetType().Name + ": " + ex.Message); Environment.ExitCode = 1; }
            return;
        }
        if (args.Length > 1 && args[1] == "/shotdeck")
        {
            string outPath = args.Length > 2 ? args[2] : Path.Combine(Application.StartupPath, "shots", "deck-web.png");
            int w = args.Length > 3 ? int.Parse(args[3]) : 1280;
            int h = args.Length > 4 ? int.Parse(args[4]) : 800;
            bool cyan = args.Length > 5 && args[5] == "cyan";
            bool en = args.Length > 6 && args[6] == "en";
            string action = args.Length > 7 ? args[7] : "";
            bool onscreen = args.Length > 8 && args[8] == "on";
            string logPath = Path.Combine(Application.StartupPath, "shotdeck-log.txt");
            try
            {
                using (AppForm f = new AppForm())
                {
                    if (w < 1120 || h < 720) f.MinimumSize = Size.Empty;
                    if (onscreen) { f.StartPosition = FormStartPosition.Manual; f.Location = new Point(40, 40); f.TopMost = true; f.Show(); f.Activate(); }
                    else ShowHeadless(f);
                    Pump(350);
                    f.ClientSize = new Size(w < 1120 ? 1120 : w, h);
                    f.SetPaletteForShot(cyan);
                    f.SetLanguageForTest(en);
                    f.ShowSection(1);
                    Pump(700);
                    DeckPage p = f.DeckPageForTest;
                    for (int i = 0; i < 220 && p != null && !p.WebReadyForShot && !p.WebDeckFallbackForTest; i++) Pump(150);
                    Log(logPath, "deck ready=" + (p != null && p.WebReadyForShot) + " fallback=" + (p != null && p.WebDeckFallbackForTest) + " state=" + (p == null ? "null" : p.WebStateForShot()));
                    if (p != null && p.WebReadyForShot && !string.IsNullOrEmpty(action))
                    {
                        if (action == "studio" || action == "studioscroll")
                        {
                            EvalFontProbe(p.WebEvaluateForShot, "window.__shotErrs=[];window.addEventListener('error',function(e){window.__shotErrs.push(String(e.message)+' @'+e.lineno+':'+e.colno)});'ok'", 5000);
                            Task<string> click = p.WebEvaluateForShot("(function(){var b=document.getElementById('hpEdit')||document.getElementById('hNewDeck');if(b){b.click();return 'clicked';}return 'missing';})()");
                            for (int i = 0; i < 40 && !click.IsCompleted; i++) Pump(100);
                            Pump(2600);
                            if (action == "studioscroll")
                            {
                                EvalFontProbe(p.WebEvaluateForShot, "(function(){var e=document.querySelector('.studio-split');if(e)e.scrollTop=620;return 'ok';})()", 6000);
                                Pump(900);
                            }
                            Log(logPath, "studio-errors=" + JsonText(EvalFontProbe(p.WebEvaluateForShot, "JSON.stringify(window.__shotErrs||[])", 5000)));
                        }
                        else if (action == "export")
                        {
                            EvalFontProbe(p.WebEvaluateForShot, "(function(){var b=document.getElementById('hpEdit');if(b)b.click();return 'ok';})()", 8000);
                            Pump(4000);
                            EvalFontProbe(p.WebEvaluateForShot, "(function(){window.__warnerdDeck.openExport();return 'ok';})()", 8000);
                            Pump(3000);
                        }
                        else if (action == "analytics" || action == "wall")
                        {
                            Task<string> click = p.WebEvaluateForShot("(function(){var b=document.getElementById('hpEdit');if(b){b.click();return 'clicked';}return 'missing';})()");
                            for (int i = 0; i < 60 && !click.IsCompleted; i++) Pump(100);
                            Pump(3500);
                            for (int i = 0; i < 20; i++)
                            {
                                string r = EvalFontProbe(p.WebEvaluateForShot,
                                    "(function(){if(window.__warnerdDeck){window.__warnerdDeck.switchTab('" + action + "');return 'clicked';}return 'missing';})()", 5000);
                                if (r != null && r.IndexOf("clicked", StringComparison.Ordinal) >= 0) break;
                                Pump(500);
                            }
                            Pump(1800);
                        }
                        else if (action == "reload")
                        {
                            p.WebDeckForTest.ReloadForTest();
                            for (int i = 0; i < 120 && !p.WebReadyForShot; i++) Pump(100);
                            Pump(1200);
                        }
                    }
                    string deckText = "-";
                    if (p != null)
                    {
                        Task<string> dt = p.WebTextForShot();
                        for (int i = 0; i < 30 && !dt.IsCompleted; i++) Pump(100);
                        if (dt.IsCompleted && !dt.IsFaulted && !dt.IsCanceled) deckText = dt.Result ?? "";
                        if (deckText.Length > 160) deckText = deckText.Substring(0, 160);
                    }
                    UnitDeckWebPanel wd = p == null ? null : p.WebDeckForTest;
                    Log(logPath, "action=" + action + " state2=" + (p == null ? "null" : p.WebStateForShot()) +
                        " win=" + f.WindowState + " client=" + f.ClientSize +
                        " web=" + (wd == null ? "null" : ("bounds=" + wd.Bounds + " vis=" + wd.Visible + " parent=" + wd.Parent.ClientSize + " page=" + p.ClientSize)) + " text=" + deckText);
                    if (f.WindowState != FormWindowState.Normal)
                    {
                        f.WindowState = FormWindowState.Normal;
                        f.ClientSize = new Size(w, h);
                        Pump(500);
                    }
                    if (w < 1120)
                    {
                        f.ClientSize = new Size(w, h);
                        Pump(1200);
                    }
                    if (p != null && !p.WebReadyForShot) { for (int i = 0; i < 120 && !p.WebReadyForShot; i++) Pump(500); Pump(800); }
                    Log(logPath, "precap state=" + (p == null ? "null" : p.WebStateForShot()) + " fallback=" + (p != null && p.WebDeckFallbackForTest) +
                        " web=" + (p == null || p.WebDeckForTest == null ? "null" : (p.WebDeckForTest.Bounds + " parent=" + p.WebDeckForTest.Parent.ClientSize)));
                    if (onscreen) Pump(1000);
                    if (onscreen && action != "")
                    {
                        f.WindowState = FormWindowState.Minimized;
                        Pump(400);
                        f.WindowState = FormWindowState.Normal;
                        f.ClientSize = new Size(w, h);
                        f.Activate();
                        Pump(1200);
                    }
                    if (p != null)
                        EvalFontProbe(p.WebEvaluateForShot,
                            "document.body.style.opacity='0.999';setTimeout(function(){document.body.style.opacity='';},80);'ok'", 5000);
                    f.ClientSize = new Size(w, h + 1);
                    Pump(300);
                    f.ClientSize = new Size(w, h);
                    Pump(1500);
                    byte[] browserShot = null;
                    if (p != null && p.WebReadyForShot)
                    {
                        for (int attempt = 0; attempt < 4; attempt++)
                        {
                            if (attempt > 0) { Pump(1200); f.ClientSize = new Size(w, h + 1); Pump(250); f.ClientSize = new Size(w, h); Pump(700); }
                            Task<byte[]> cap = p.CaptureWebForShot();
                            for (int i = 0; i < 100 && !cap.IsCompleted; i++) Pump(100);
                            if (cap.IsCompleted && !cap.IsFaulted && !cap.IsCanceled) browserShot = cap.Result;
                            if (browserShot != null && browserShot.Length >= 20000) break;
                        }
                    }
                    byte[] winShot = p == null || p.WebDeckForTest == null ? null : p.WebDeckForTest.CaptureWindowPng();
                    Log(logPath, "win-capture=" + (winShot == null ? "none" : winShot.Length.ToString()));
                    if (winShot != null && (browserShot == null || winShot.Length > browserShot.Length * 1.3))
                    {
                        browserShot = winShot;
                        Log(logPath, "used-win-capture=1");
                    }
                    Rectangle bounds = p == null ? Rectangle.Empty : p.WebBoundsForShot();
                    Log(logPath, "capture=" + (browserShot == null ? "none" : browserShot.Length.ToString()) + " bounds=" + bounds);
                    if (browserShot != null) Shot(f, outPath, browserShot, bounds);
                    else Shot(f, outPath);
                    f.Close();
                }
            }
            catch (Exception ex) { Log(logPath, "EX " + ex.GetType().Name + ": " + ex.Message + "\r\n" + ex.StackTrace); Environment.ExitCode = 1; }
            return;
        }
        if (args.Length > 1 && args[1] == "/deckwebaudit")
        {
            string logPath = Path.Combine(Application.StartupPath, "deckwebaudit-log.txt");
            int fail = 0;
            System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer();
            js.MaxJsonLength = int.MaxValue;
            try
            {
                byte[] emb = UnitDeckWebPanel.EmbeddedHtmlBytes();
                string file = Path.Combine(Application.StartupPath, @"dev\deck-handoff\deck-builder-view.html");
                if (!File.Exists(file)) file = Path.Combine(Application.StartupPath, @"deck-handoff\deck-builder-view.html");
                byte[] disk = File.Exists(file) ? File.ReadAllBytes(file) : null;
                string eh = emb == null ? "-" : Sha256Hex(emb);
                string dh = disk == null ? "-" : Sha256Hex(disk);
                bool sameTemplate = emb != null && disk != null && eh == dh;
                Log(logPath, "template embedded=" + (emb == null ? 0 : emb.Length) + " sha=" + eh +
                    " disk=" + (disk == null ? 0 : disk.Length) + " sha=" + dh + " match=" + sameTemplate);
                if (!sameTemplate) fail++;

                using (AppForm f = new AppForm())
                {
                    ShowHeadless(f);
                    Pump(350);
                    f.ClientSize = new Size(1280, 800);
                    f.ShowSection(1);
                    Pump(700);
                    DeckPage p = f.DeckPageForTest;
                    for (int i = 0; i < 240 && p != null && !p.WebReadyForShot && !p.WebDeckFallbackForTest; i++) Pump(100);
                    Log(logPath, "ready=" + (p != null && p.WebReadyForShot) + " fallback=" + (p != null && p.WebDeckFallbackForTest) + " state=" + (p == null ? "null" : p.WebStateForShot()));
                    if (p == null || !p.WebReadyForShot) fail++;
                    else
                    {
                        Func<string, System.Threading.Tasks.Task<string>> ev = p.WebEvaluateForShot;
                        string st = EvalFontProbe(ev, "JSON.stringify(window.__warnerdDeck.getState())", 8000);
                        Log(logPath, "init-state=" + st);
                        Dictionary<string, object> state = null;
                        try { state = js.DeserializeObject(JsonText(st)) as Dictionary<string, object>; } catch { }
                        int saved = state != null && state.ContainsKey("savedCount") ? Convert.ToInt32(state["savedCount"]) : -1;
                        if (saved < 1) fail++;

                        string text = EvalFontProbe(ev, "document.body.innerText.slice(0,3000)", 8000);
                        bool hangarText = text != null && text.IndexOf("本地卡组库", StringComparison.Ordinal) >= 0;
                        Log(logPath, "hangar-text=" + hangarText + " len=" + (text == null ? 0 : text.Length));
                        if (!hangarText) fail++;

                        string divId = "RFA_1_Luftlande_multi";
                        p.WebDivisionForTest(divId);
                        Pump(1500);

                        EvalFontProbe(ev, "(function(){var b=document.getElementById('hpEdit');if(b){b.click();return 'clicked';}return 'missing';})()", 8000);
                        bool studio = false;
                        for (int i = 0; i < 120 && !studio; i++)
                        {
                            string s2 = EvalFontProbe(ev, "JSON.stringify(window.__warnerdDeck.getState())", 4000);
                            if (s2 != null && JsonText(s2).IndexOf("\"view\":\"studio\"", StringComparison.Ordinal) >= 0) studio = true;
                            else Pump(300);
                        }
                        string studioState = EvalFontProbe(ev, "JSON.stringify(window.__warnerdDeck.getState())", 6000);
                        Log(logPath, "studio=" + studio + " state=" + studioState);
                        if (!studio) fail++;
                        string studioText = EvalFontProbe(ev, "document.body.innerText.slice(0,3000)", 6000);
                        bool studioTextOk = studioText != null && studioText.IndexOf("当前卡组编成", StringComparison.Ordinal) >= 0 && studioText.IndexOf("师团可用兵池", StringComparison.Ordinal) >= 0;
                        Log(logPath, "studio-text=" + studioTextOk);
                        if (!studioTextOk) fail++;

                        string decksJson = p.WebDeckForTest.SavedDecksJsonForTest();
                        System.Collections.IList decks = js.DeserializeObject(decksJson) as System.Collections.IList;
                        Dictionary<string, object> deck = decks != null && decks.Count > 0 ? decks[0] as Dictionary<string, object> : null;
                        int srcCards = 0;
                        if (deck != null && deck.ContainsKey("cards")) srcCards = ((System.Collections.IList)deck["cards"]).Count;
                        Log(logPath, "saved-decks=" + (decks == null ? 0 : decks.Count) + " first-cards=" + srcCards);
                        Dictionary<string, object> posterDraft = deck == null ? null : BuildDraft(deck, divId, Convert.ToString(deck["name"]), srcCards, js);
                        if (posterDraft != null)
                        {
                            p.WebDeckForTest.RestoreDraftForTest(posterDraft);
                            Pump(2000);
                        }

                        string openRes = null;
                        for (int i = 0; i < 30; i++)
                        {
                            openRes = EvalFontProbe(ev, "(function(){var m=document.getElementById('modalBox');if(m&&m.innerText&&m.innerText.indexOf('战报图')>=0)return 'open';window.__warnerdDeck.openExport();return 'clicked';})()", 8000);
                            if (openRes != null && openRes.IndexOf("open", StringComparison.Ordinal) >= 0) break;
                            Pump(600);
                        }
                        Log(logPath, "export-modal " + openRes);
                        Pump(1500);
                        string posterSrc = "";
                        for (int i = 0; i < 40; i++)
                        {
                            posterSrc = JsonText(EvalFontProbe(ev, "(function(){var i=document.getElementById('mPosterImg');return i?i.src:'';})()", 8000));
                            if (posterSrc != null && posterSrc.Length > 20000) break;
                            Pump(500);
                        }
                        string posterB64 = "";
                        int b64i = posterSrc == null ? -1 : posterSrc.IndexOf("base64,", StringComparison.Ordinal);
                        bool posterOk = b64i >= 0 && posterSrc.IndexOf("data:image/jpeg", StringComparison.Ordinal) >= 0;
                        if (posterOk) posterB64 = posterSrc.Substring(b64i + 7);
                        bool posterSaved = false;
                        if (posterOk && posterB64.Length > 20000)
                        {
                            string posterPath = Path.Combine(Application.StartupPath, "shots", "r9-audit-poster.jpg");
                            posterSaved = p.WebDeckForTest.WriteJpegForTest(posterPath, posterB64);
                            Log(logPath, "poster bytes=" + posterB64.Length + " saved=" + posterSaved + " path=" + posterPath);
                        }
                        Log(logPath, "poster data=" + posterOk + " saved=" + posterSaved);
                        if (!posterOk || !posterSaved) fail++;

                        string pngB64 = JsonText(EvalFontProbe(ev, "(function(){var i=document.getElementById('mPosterImg');if(!i)return '';var c=document.createElement('canvas');c.width=i.naturalWidth||1280;c.height=i.naturalHeight||720;c.getContext('2d').drawImage(i,0,0);return c.toDataURL('image/png').split(',')[1]||'';})()", 12000));
                        bool copyOk = false;
                        if (!string.IsNullOrEmpty(pngB64) && pngB64.Length > 20000)
                        {
                            Dictionary<string, object> cp = p.WebDeckForTest.CopyImageForTest(pngB64);
                            copyOk = cp != null && cp.ContainsKey("ok") && Convert.ToBoolean(cp["ok"]);
                            bool clipImg = false;
                            try { clipImg = Clipboard.ContainsImage(); } catch { }
                            Log(logPath, "copy-image ok=" + copyOk + " clip=" + clipImg + " err=" + (cp != null && cp.ContainsKey("error") ? cp["error"] : "-"));
                            if (!copyOk) fail++;
                        }
                        else { Log(logPath, "copy-image no-png len=" + (pngB64 == null ? 0 : pngB64.Length)); fail++; }
                        EvalFontProbe(ev, "(function(){var b=document.getElementById('mClose');if(b)b.click();return 'ok';})()", 5000);
                        Pump(600);

                        if (deck == null || srcCards == 0) fail++;
                        else
                        {
                            Dictionary<string, object> payload = new Dictionary<string, object>();
                            payload["division"] = deck["divId"];
                            payload["divisionName"] = deck.ContainsKey("divZh") ? deck["divZh"] : "";
                            payload["name"] = deck["name"];
                            payload["cards"] = DeckPayloadCards(deck);

                            Dictionary<string, object> enc = p.WebDeckForTest.EncodeForTest(payload);
                            bool encOk = enc != null && enc.ContainsKey("ok") && Convert.ToBoolean(enc["ok"]);
                            string code = encOk && enc.ContainsKey("code") ? Convert.ToString(enc["code"]) : null;
                            Log(logPath, "encode ok=" + encOk + " len=" + (code == null ? 0 : code.Length) + " err=" + (enc != null && enc.ContainsKey("error") ? enc["error"] : "-"));
                            if (!encOk || string.IsNullOrEmpty(code)) fail++;
                            else
                            {
                                Dictionary<string, object> dec = p.WebDeckForTest.DecodeForTest(code);
                                bool decOk = dec != null && dec.ContainsKey("ok") && Convert.ToBoolean(dec["ok"]);
                                int decCards = dec != null && dec.ContainsKey("cards") ? ((System.Collections.IList)dec["cards"]).Count : -1;
                                Log(logPath, "decode ok=" + decOk + " cards=" + decCards + " div=" + (dec != null && dec.ContainsKey("divId") ? dec["divId"] : "-") + " err=" + (dec != null && dec.ContainsKey("error") ? dec["error"] : "-"));
                                if (!decOk || decCards != srcCards) fail++;
                                else
                                {
                                    Dictionary<string, object> payload2 = new Dictionary<string, object>();
                                    payload2["division"] = dec["divId"];
                                    payload2["divisionName"] = dec.ContainsKey("divZh") ? dec["divZh"] : "";
                                    payload2["name"] = "roundtrip";
                                    payload2["cards"] = DecPayloadCards(dec);
                                    Dictionary<string, object> enc2 = p.WebDeckForTest.EncodeForTest(payload2);
                                    string code2 = enc2 != null && enc2.ContainsKey("code") ? Convert.ToString(enc2["code"]) : null;
                                    bool sameCode = string.Equals(code, code2, StringComparison.Ordinal);
                                    Log(logPath, "roundtrip same-code=" + sameCode + " len2=" + (code2 == null ? 0 : code2.Length));
                                    if (!sameCode) fail++;
                                }
                            }

                            // P1-4 second real division roundtrip.
                            string div2 = "BRZ_3a_Divisao_multi";
                            Dictionary<string, object> dd2 = p.WebDeckForTest.BuildDivisionData(div2);
                            bool div2Ok = dd2 != null && dd2.ContainsKey("slots");
                            if (!div2Ok) { Log(logPath, "codec2 division missing"); fail++; }
                            else
                            {
                                Dictionary<string, object> slots2 = dd2["slots"] as Dictionary<string, object>;
                                Dictionary<string, object> units2 = dd2["units"] as Dictionary<string, object>;
                                List<object> cards2 = new List<object>();
                                foreach (string cat in new string[] { "Logistic", "Infantry", "Tanks" })
                                {
                                    if (!slots2.ContainsKey(cat)) continue;
                                    Dictionary<string, object> so = slots2[cat] as Dictionary<string, object>;
                                    List<object> pool = so["pool"] as List<object>;
                                    if (pool == null || pool.Count == 0) continue;
                                    Dictionary<string, object> rule = pool[0] as Dictionary<string, object>;
                                    string uid = Convert.ToString(rule["id"]);
                                    string tr = null;
                                    System.Collections.IList trs = rule["tr"] as System.Collections.IList;
                                    if (trs != null && trs.Count > 0) tr = Convert.ToString(trs[0]);
                                    string uname = uid;
                                    if (units2 != null && units2.ContainsKey(uid)) uname = Convert.ToString(((Dictionary<string, object>)units2[uid])["name"]);
                                    int vet2 = 0;
                                    System.Collections.IList qs = rule["q"] as System.Collections.IList;
                                    if (qs != null)
                                    {
                                        for (int qi = 0; qi < qs.Count; qi++)
                                            if (Convert.ToInt32(qs[qi]) > 0) { vet2 = qi; break; }
                                    }
                                    Dictionary<string, object> c2 = new Dictionary<string, object>();
                                    c2["slot"] = cat; c2["unitId"] = uid; c2["unit"] = uname; c2["vet"] = vet2;
                                    c2["transportId"] = tr; c2["transport"] = tr; c2["unitPrice"] = 0; c2["transportPrice"] = 0;
                                    cards2.Add(c2);
                                }
                                Dictionary<string, object> p2 = new Dictionary<string, object>();
                                p2["division"] = div2; p2["divisionName"] = ""; p2["name"] = "codec2"; p2["cards"] = cards2;
                                Dictionary<string, object> e2 = p.WebDeckForTest.EncodeForTest(p2);
                                bool e2ok = e2 != null && e2.ContainsKey("ok") && Convert.ToBoolean(e2["ok"]);
                                string c2s = e2ok && e2.ContainsKey("code") ? Convert.ToString(e2["code"]) : null;
                                Dictionary<string, object> d2 = e2ok ? p.WebDeckForTest.DecodeForTest(c2s) : null;
                                bool d2ok = d2 != null && d2.ContainsKey("ok") && Convert.ToBoolean(d2["ok"]);
                                int d2n = d2 != null && d2.ContainsKey("cards") ? ((System.Collections.IList)d2["cards"]).Count : -1;
                                Log(logPath, "codec2 div=" + div2 + " cards=" + cards2.Count + " enc=" + e2ok + " dec=" + d2ok + " decCards=" + d2n + " err=" + (d2 != null && d2.ContainsKey("error") ? d2["error"] : "-"));
                                if (!e2ok || !d2ok || d2n != cards2.Count) fail++;
                            }

                            // P0-1 strict import: slot overflow + illegal transport must be reported, not silently accepted.
                            string jsonText = BuildBadDeckJson(js, deck, divId);
                            Dictionary<string, object> imp = p.WebDeckForTest.ImportTextForTest(jsonText, "deckwebaudit.json");
                            bool impOk = imp != null && imp.ContainsKey("ok") && Convert.ToBoolean(imp["ok"]);
                            int impCards = imp != null && imp.ContainsKey("deck") && ((Dictionary<string, object>)imp["deck"]).ContainsKey("cards")
                                ? ((System.Collections.IList)((Dictionary<string, object>)imp["deck"])["cards"]).Count : -1;
                            int impWarn = imp != null && imp.ContainsKey("warnings") ? ((System.Collections.IList)imp["warnings"]).Count : -1;
                            Log(logPath, "strict-import ok=" + impOk + " cards=" + impCards + " warnings=" + impWarn + " err=" + (imp != null && imp.ContainsKey("error") ? imp["error"] : "-"));
                            if (!impOk || impWarn < 2 || impCards >= 30 || impCards <= 0) fail++;

                            // P0-2 draft save / restore.
                            Dictionary<string, object> draft = BuildDraft(deck, divId, "__deckwebaudit_tmp", 3, js);
                            Dictionary<string, object> dirtyMsg = MakeDirtyMsg(draft, true, "__deckwebaudit_tmp", divId, 3);
                            p.WebDeckForTest.HandleMessageForTest(dirtyMsg);
                            bool dirty1 = p.WebDeckForTest.IsDirty;
                            string saveErr;
                            bool draftSaved = p.WebDeckForTest.SaveDraft(out saveErr);
                            string tempPath = DeckStore.PathFor("__deckwebaudit_tmp");
                            bool fileWritten = File.Exists(tempPath);
                            Log(logPath, "draft-save dirty=" + dirty1 + " saved=" + draftSaved + " file=" + fileWritten + " err=" + (saveErr ?? "-"));
                            if (!dirty1 || !draftSaved || !fileWritten) fail++;

                            // P1-3: rename an existing deck while editing; new content must survive and old file must go away.
                            Dictionary<string, object> draftDeck = draft["serialized"] as Dictionary<string, object>;
                            Dictionary<string, object> edited = new Dictionary<string, object>(draftDeck);
                            List<object> editedCards = new List<object>();
                            foreach (object ec in (System.Collections.IList)draftDeck["cards"]) editedCards.Add(ec);
                            editedCards.Add(editedCards[0]);
                            edited["cards"] = editedCards;
                            edited["name"] = "__deckwebaudit_renamed";
                            edited["path"] = tempPath;
                            Dictionary<string, object> ren = p.WebDeckForTest.SaveDeckForTest(edited);
                            string renPath = DeckStore.PathFor("__deckwebaudit_renamed");
                            DeckFile renFile = File.Exists(renPath) ? DeckStore.Load(renPath) : null;
                            bool renameOk = ren != null && ren.ContainsKey("ok") && Convert.ToBoolean(ren["ok"]) &&
                                            File.Exists(renPath) && !File.Exists(tempPath) && renFile != null && renFile.Cards.Count == 4;
                            Log(logPath, "rename-save ok=" + renameOk + " cards=" + (renFile == null ? -1 : renFile.Cards.Count) +
                                " oldGone=" + !File.Exists(tempPath) + " err=" + (ren != null && ren.ContainsKey("error") ? ren["error"] : "-"));
                            if (!renameOk) fail++;
                            tempPath = renPath;

                            // P1 collision: saving A under B's name must not overwrite B silently.
                            string aName = "__deckwebaudit_A";
                            string bName = "__deckwebaudit_B";
                            string cName = "__deckwebaudit_C";
                            Dictionary<string, object> pa = DeckPayloadWithCards(deck, aName, 2);
                            Dictionary<string, object> pb = DeckPayloadWithCards(deck, bName, 3);
                            Dictionary<string, object> ra = p.WebDeckForTest.SaveDeckForTest(pa);
                            Dictionary<string, object> rb = p.WebDeckForTest.SaveDeckForTest(pb);
                            string pathA = DeckStore.PathFor(aName);
                            string pathB = DeckStore.PathFor(bName);
                            string pathC = DeckStore.PathFor(cName);
                            bool setupOk = ra != null && Convert.ToBoolean(ra["ok"]) && rb != null && Convert.ToBoolean(rb["ok"]) &&
                                           File.Exists(pathA) && File.Exists(pathB);
                            if (!setupOk) { Log(logPath, "collision setup failed"); fail++; }

                            Dictionary<string, object> aAsB = DeckPayloadWithCards(deck, bName, 4);
                            aAsB["path"] = pathA;
                            p.WebDeckForTest.SetOverwriteDecisionForTest(0);
                            Dictionary<string, object> cancel = p.WebDeckForTest.SaveDeckForTest(aAsB);
                            DeckFile fbAfterCancel = DeckStore.Load(pathB);
                            bool cancelOk = cancel != null && !Convert.ToBoolean(cancel["ok"]) &&
                                            File.Exists(pathA) && fbAfterCancel != null && fbAfterCancel.Cards.Count == 3;
                            Log(logPath, "collision cancel ok=" + cancelOk + " Bcards=" + (fbAfterCancel == null ? -1 : fbAfterCancel.Cards.Count) +
                                " Aexists=" + File.Exists(pathA) + " err=" + (cancel != null && cancel.ContainsKey("error") ? cancel["error"] : "-"));
                            if (!cancelOk) fail++;

                            p.WebDeckForTest.SetOverwriteDecisionForTest(1);
                            Dictionary<string, object> overwrite = p.WebDeckForTest.SaveDeckForTest(aAsB);
                            DeckFile fbAfterOverwrite = DeckStore.Load(pathB);
                            bool overwriteOk = overwrite != null && Convert.ToBoolean(overwrite["ok"]) &&
                                               fbAfterOverwrite != null && fbAfterOverwrite.Cards.Count == 4 && !File.Exists(pathA);
                            Log(logPath, "collision overwrite ok=" + overwriteOk + " Bcards=" + (fbAfterOverwrite == null ? -1 : fbAfterOverwrite.Cards.Count) +
                                " Agone=" + !File.Exists(pathA));
                            if (!overwriteOk) fail++;

                            Dictionary<string, object> bAsC = DeckPayloadWithCards(deck, cName, 5);
                            bAsC["path"] = pathB;
                            Dictionary<string, object> rc = p.WebDeckForTest.SaveDeckForTest(bAsC);
                            DeckFile fc = DeckStore.Load(pathC);
                            bool freeNameOk = rc != null && Convert.ToBoolean(rc["ok"]) && fc != null && fc.Cards.Count == 5 && !File.Exists(pathB);
                            Log(logPath, "collision free-name ok=" + freeNameOk + " Ccards=" + (fc == null ? -1 : fc.Cards.Count) + " Bgone=" + !File.Exists(pathB));
                            if (!freeNameOk) fail++;

                            Dictionary<string, object> samePath = DeckPayloadWithCards(deck, cName, 6);
                            samePath["path"] = pathC;
                            p.WebDeckForTest.SetOverwriteDecisionForTest(0);
                            Dictionary<string, object> rsame = p.WebDeckForTest.SaveDeckForTest(samePath);
                            DeckFile fcSame = DeckStore.Load(pathC);
                            bool samePathOk = rsame != null && Convert.ToBoolean(rsame["ok"]) && fcSame != null && fcSame.Cards.Count == 6;
                            Log(logPath, "collision same-path ok=" + samePathOk + " Ccards=" + (fcSame == null ? -1 : fcSame.Cards.Count));
                            if (!samePathOk) fail++;

                            Dictionary<string, object> newSame = DeckPayloadWithCards(deck, cName, 1);
                            p.WebDeckForTest.SetOverwriteDecisionForTest(0);
                            Dictionary<string, object> rnew = p.WebDeckForTest.SaveDeckForTest(newSame);
                            DeckFile fcKept = DeckStore.Load(pathC);
                            bool newRejectOk = rnew != null && !Convert.ToBoolean(rnew["ok"]) && fcKept != null && fcKept.Cards.Count == 6;
                            Log(logPath, "collision new-reject ok=" + newRejectOk + " Ccards=" + (fcKept == null ? -1 : fcKept.Cards.Count));
                            if (!newRejectOk) fail++;

                            p.WebDeckForTest.SetOverwriteDecisionForTest(1);
                            Dictionary<string, object> rnewOver = p.WebDeckForTest.SaveDeckForTest(newSame);
                            DeckFile fcOver = DeckStore.Load(pathC);
                            bool newOverwriteOk = rnewOver != null && Convert.ToBoolean(rnewOver["ok"]) && fcOver != null && fcOver.Cards.Count == 1;
                            Log(logPath, "collision new-overwrite ok=" + newOverwriteOk + " Ccards=" + (fcOver == null ? -1 : fcOver.Cards.Count));
                            if (!newOverwriteOk) fail++;
                            p.WebDeckForTest.SetOverwriteDecisionForTest(-1);

                            try { if (File.Exists(pathA)) File.Delete(pathA); } catch { }
                            try { if (File.Exists(pathB)) File.Delete(pathB); } catch { }
                            try { if (File.Exists(pathC)) File.Delete(pathC); } catch { }

                            string copyName = "__deckwebaudit_copy";
                            Dictionary<string, object> dup = p.WebDeckForTest.DuplicateForTest(tempPath, copyName);
                            string copyPath = DeckStore.PathFor(copyName);
                            bool dupOk = dup != null && dup.ContainsKey("ok") && Convert.ToBoolean(dup["ok"]) && File.Exists(copyPath);
                            System.Collections.IList decksAfterDup = js.DeserializeObject(p.WebDeckForTest.SavedDecksJsonForTest()) as System.Collections.IList;
                            Log(logPath, "clone ok=" + dupOk + " list=" + (decksAfterDup == null ? -1 : decksAfterDup.Count) + " err=" + (dup != null && dup.ContainsKey("error") ? dup["error"] : "-"));
                            if (!dupOk || decksAfterDup == null || decksAfterDup.Count < 2) fail++;

                            Dictionary<string, object> del1 = p.WebDeckForTest.DeleteForTest(tempPath);
                            Dictionary<string, object> del2 = p.WebDeckForTest.DeleteForTest(copyPath);
                            bool delOk = del1 != null && del1.ContainsKey("ok") && Convert.ToBoolean(del1["ok"]) &&
                                         del2 != null && del2.ContainsKey("ok") && Convert.ToBoolean(del2["ok"]) &&
                                         !File.Exists(tempPath) && !File.Exists(copyPath);
                            System.Collections.IList decksAfterDel = js.DeserializeObject(p.WebDeckForTest.SavedDecksJsonForTest()) as System.Collections.IList;
                            Log(logPath, "delete ok=" + delOk + " list=" + (decksAfterDel == null ? -1 : decksAfterDel.Count));
                            if (!delOk || decksAfterDel == null || decksAfterDel.Count < 1) fail++;
                            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                            try { if (File.Exists(copyPath)) File.Delete(copyPath); } catch { }
                            try
                            {
                                foreach (string ff in Directory.GetFiles(DeckStore.Dir, "__deckwebaudit*"))
                                    File.Delete(ff);
                            }
                            catch { }

                            p.WebDeckForTest.HandleMessageForTest(MakeDirtyMsg(draft, true, "__deckwebaudit_tmp", divId, 3));
                            p.WebDeckForTest.ReloadForTest();
                            for (int i = 0; i < 200 && !p.WebReadyForShot; i++) Pump(100);
                            Log(logPath, "restore-ready=" + p.WebReadyForShot + " state=" + p.WebStateForShot());
                            Pump(4000);
                            string restored = EvalFontProbe(ev, "JSON.stringify(window.__warnerdDeck.getState())", 8000);
                            Log(logPath, "restore state=" + restored);
                            string restoredText = JsonText(restored);
                            bool restoreOk = restoredText.IndexOf("\"dirty\":true", StringComparison.Ordinal) >= 0 &&
                                             restoredText.IndexOf("\"cardCount\":3", StringComparison.Ordinal) >= 0 &&
                                             restoredText.IndexOf("\"view\":\"studio\"", StringComparison.Ordinal) >= 0;
                            if (!restoreOk) fail++;

                            p.WebDeckForTest.HandleMessageForTest(MakeDirtyMsg(draft, false, "__deckwebaudit_tmp", divId, 3));
                            if (p.WebDeckForTest.IsDirty) fail++;
                        }

                        EvalFontProbe(ev, "(function(){window.__warnerdDeck.switchTab('analytics');return 'ok';})()", 6000);
                        Pump(1200);
                        string anaText = EvalFontProbe(ev, "document.body.innerText.slice(0,5000)", 8000);
                        bool anaOk = anaText != null && (anaText.IndexOf("编成风险", StringComparison.Ordinal) >= 0 || anaText.IndexOf("开局", StringComparison.Ordinal) >= 0);
                        Log(logPath, "analytics-text=" + anaOk);
                        if (!anaOk) fail++;

                        EvalFontProbe(ev, "(function(){window.__warnerdDeck.switchTab('edit');return 'ok';})()", 6000);
                        Pump(1000);
                        string grid1280 = JsonText(EvalFontProbe(ev, "(function(){var e=document.querySelector('.studio-split');return e?getComputedStyle(e).gridTemplateColumns:'';})()", 6000));
                        f.MinimumSize = Size.Empty;
                        f.ClientSize = new Size(980, 800);
                        Pump(1200);
                        string grid980 = JsonText(EvalFontProbe(ev, "(function(){var e=document.querySelector('.studio-split');return e?getComputedStyle(e).gridTemplateColumns:'';})()", 6000));
                        string txt980 = EvalFontProbe(ev, "document.body.innerText.slice(0,2000)", 6000);
                        string panes980 = JsonText(EvalFontProbe(ev, "(function(){var p=document.querySelectorAll('.studio-split > *');if(p.length<2)return '[]';var a=p[0].getBoundingClientRect(),b=p[1].getBoundingClientRect();return JSON.stringify({aTop:Math.round(a.top),aBottom:Math.round(a.bottom),bTop:Math.round(b.top),bBottom:Math.round(b.bottom),overlap:!(a.bottom<=b.top+0.5||b.bottom<=a.top+0.5)});})()", 6000));
                        bool paneNoOverlap = panes980 != null && panes980.IndexOf("\"overlap\":false", StringComparison.Ordinal) >= 0;
                        bool narrowOk = grid980 != null && grid980.IndexOf(" ") < 0 && txt980 != null && txt980.IndexOf("师团可用兵池", StringComparison.Ordinal) >= 0 && paneNoOverlap;
                        Log(logPath, "grid1280=" + grid1280 + " grid980=" + grid980 + " panes=" + panes980 + " narrow=" + narrowOk + " overlapFree=" + paneNoOverlap);
                        if (!narrowOk) fail++;
                        f.ClientSize = new Size(1280, 800);
                        Pump(600);

                        p.ForceGdiFallbackForTest();
                        Pump(500);
                        Log(logPath, "fallback=" + p.WebDeckFallbackForTest);
                        if (!p.WebDeckFallbackForTest) fail++;
                    }
                    f.Close();
                }
            }
            catch (Exception ex) { Log(logPath, "EX " + ex.GetType().Name + ": " + ex.Message + "\r\n" + ex.StackTrace); fail++; }
            Log(logPath, "failed=" + fail);
            Environment.ExitCode = fail == 0 ? 0 : 1;
            return;
        }
        if (args.Length > 1 && args[1] == "/heroaudit")
        {
            string logPath = Path.Combine(Application.StartupPath, "heroaudit-log.txt");
            try
            {
                using (AppForm f = new AppForm())
                {
                    ShowHeadless(f);
                    Pump(350);
                    f.SetVersion("20261023_1", false);
                    f.ClientSize = new Size(1120, 720);
                    f.ShowSection(0);
                    Pump(350);
                    UnitPage p = f.UnitPageForTest;
                    string[] ids = { "Unit_M1A1_Abrams_US", "Unit_BMP_2_SOV", "Unit_M60A1_RISE_Passive_US", "Unit_AMX_30_B2_FR", "Unit_Leopard_1A1_RFA", "Unit_M35_supply_US", "Unit_M35_trans_US" };
                    foreach (string id in ids)
                    {
                        p.DebugSelectUnit(id);
                        Pump(100);
                        p.DetailForTest.DebugPaintProbe();
                        Log(logPath, "hero=" + id + " " + p.DetailForTest.DebugHero());
                        Shot(f, Path.Combine(Application.StartupPath, "shots", "hero-" + id.Replace("Unit_", "").ToLowerInvariant() + ".png"));
                    }
                    f.ClientSize = new Size(1280, 800);
                    Pump(220);
                    p.DebugSelectUnit("Unit_M1A1_Abrams_US");
                    p.DetailForTest.DebugPaintProbe();
                    Log(logPath, "hero-wide=" + p.DetailForTest.DebugHero());
                    Shot(f, Path.Combine(Application.StartupPath, "shots", "hero-m1a1-1280.png"));
                    f.Close();
                }
            }
            catch (Exception ex) { Log(logPath, "EX " + ex.GetType().Name + ": " + ex.Message); Environment.ExitCode = 1; return; }
            return;
        }
        if (args.Length > 1 && args[1] == "/unitaudit")
        {
            string logPath = Path.Combine(Application.StartupPath, "unitaudit-log.txt");
            int fail = 0;
            try
            {
                using (AppForm f = new AppForm())
                {
                    ShowHeadless(f);
                    Pump(350);
                    f.SetVersion("20261023_1", false);
                    Pump(250);
                    f.ShowSection(0);
                    Pump(400);
                    UnitPage p = f.UnitPageForTest;
                    Log(logPath, "division-index=" + p.DebugDivisionIndex("Unit_M1A1_Abrams_US"));
#if DPI_CANDIDATE
                    // This audit requests fixed *physical* client sizes below the normal DPI minimum.
                    f.MinimumSize = Size.Empty;
                    string auditCopy = null;
                    p.DetailForTest.CopyProbe = delegate(string value) { auditCopy = value; };
#endif
                    string[] samples = { "Unit_2K11_KRUG_DDR", "Unit_SAS_G_UK", "Unit_M1_Abrams_CMD_US", "Unit_Mi_8TV_s57_32_SOV", "Unit_F16E_AA2_US", "Unit_Alvis_Stalwart_UK" };
                    foreach (string sid in samples) {
                        p.DebugSelectUnit(sid);
                        string ds = p.DetailForTest.DebugState();
                        string wl = p.DetailForTest.DebugWeaponLabels();
                        Log(logPath, "detail=" + sid + " " + ds);
                        Log(logPath, "weapons=" + sid + " " + wl);
                        int want = sid == "Unit_2K11_KRUG_DDR" ? 1 : sid == "Unit_SAS_G_UK" ? 4 :
                            sid == "Unit_M1_Abrams_CMD_US" ? 6 : sid == "Unit_Mi_8TV_s57_32_SOV" ? 3 :
                            sid == "Unit_F16E_AA2_US" ? 3 : 0;
                        if (ds.IndexOf("weapons=" + want + " ") < 0) fail++;
                        if (ds.IndexOf("avail=") < 0 || ds.IndexOf("avail=0 ") >= 0) fail++;
                        if (want > 0 && wl.IndexOf("#" + want + ":") < 0) fail++;
                        if (sid == "Unit_2K11_KRUG_DDR" && ds.IndexOf("雷达防空=✔") < 0) fail++;
                        if (sid == "Unit_SAS_G_UK" && ds.IndexOf("速度=26.4") < 0) fail++;
                        if (sid == "Unit_M1_Abrams_CMD_US" && ds.IndexOf("正面装甲=16") < 0) fail++;
                        if (sid == "Unit_Mi_8TV_s57_32_SOV" && ds.IndexOf("低飞高度=26") < 0) fail++;
                        if (sid == "Unit_F16E_AA2_US" && ds.IndexOf("回转半径=1300") < 0) fail++;
                    }
                    p.DebugSelectUnit("Unit_SAS_G_UK");
                    p.DetailForTest.DebugSetTrait("_choc", false);
                    p.DetailForTest.DebugSetXp(2);
                    p.DetailForTest.DebugPaintProbe();
                    string click2 = p.DetailForTest.DebugClickWeapon(1);
                    Log(logPath, "sas-click2=" + click2);
                    if (click2.IndexOf("sel=1") < 0 || click2.IndexOf("xp=2") < 0 ||
                        click2.IndexOf("traitsOff=1") < 0 || click2.IndexOf("collapsedWeapons=False") < 0) fail++;
                    string click4 = p.DetailForTest.DebugClickWeapon(3);
                    if (click4.IndexOf("sel=3") < 0 || click4.IndexOf("collapsedWeapons=False") < 0) fail++;
                    string title1 = p.DetailForTest.DebugClickKey("weapons");
                    Log(logPath, "sas-title-collapse=" + title1);
                    if (title1.IndexOf("collapsedWeapons=True") < 0) fail++;
                    p.DetailForTest.DebugClickKey("weapons");
                    if (p.DetailForTest.DebugState().IndexOf("collapsedWeapons=False") < 0) fail++;
                    p.DetailForTest.DebugScroll(80);
                    p.DetailForTest.DebugPaintProbe();
                    string title2 = p.DetailForTest.DebugClickKey("weapons");
                    if (title2.IndexOf("collapsedWeapons=True") < 0) fail++;
                    p.DetailForTest.DebugClickKey("weapons");
                    string kd = p.DetailForTest.DebugProcessKey(Keys.Down);
                    if (kd.IndexOf("sel=") < 0) fail++;
                    string ku = p.DetailForTest.DebugProcessKey(Keys.Up);
                    string kend = p.DetailForTest.DebugProcessKey(Keys.End);
                    string khome = p.DetailForTest.DebugProcessKey(Keys.Home);
                    if (khome.IndexOf("sel=0") < 0) fail++;
                    p.DebugSelectUnit("Unit_Mi_8TV_s57_32_SOV");
                    p.DetailForTest.DebugSelectWeapon(1);
                    p.DetailForTest.DebugPaintProbe();
                    string langBefore = p.DetailForTest.DebugState();
                    f.SetLanguageForTest(true);
                    string langEn = p.DetailForTest.DebugState();
                    if (langEn.IndexOf("en=True") < 0 || langEn.IndexOf("sel=1") < 0) fail++;
                    f.SetLanguageForTest(false);
                    string langZh = p.DetailForTest.DebugState();
                    if (langZh.IndexOf("en=False") < 0 || langZh.IndexOf("sel=1") < 0) fail++;
                    p.DetailForTest.DebugSelectWeapon(2);
                    string sw = p.DetailForTest.DebugState();
                    if (sw.IndexOf("sel=2") < 0) fail++;
                    string sk = p.DetailForTest.DebugKey(Keys.Up);
                    if (sk.IndexOf("sel=1") < 0) fail++;
                    p.DebugSelectUnit("Unit_Mi_8TV_s57_32_SOV");
                    if (p.DetailForTest.DebugState().IndexOf("sel=1") < 0) fail++;
                    p.DetailForTest.DebugSelectWeapon(0);
                    p.DebugSelectUnit("Unit_M1_Abrams_CMD_US");
                    if (p.DetailForTest.DebugToggleAvailability().IndexOf("divOpen=True") < 0) fail++;
                    p.DetailForTest.DebugToggleAvailability();
                    p.DetailForTest.DebugSelectWeapon(1);
                    f.ShowCompare("Unit_M1_Abrams_CMD_US");
                    Pump(250);
                    f.ComparePageForTest.DebugBack();
                    Pump(220);
                    if (p.DetailForTest.DebugState().IndexOf("sel=1") < 0) fail++;
                    Log(logPath, "weapon-return=" + p.DetailForTest.DebugState());
                    f.ClientSize = new Size(1120, 720);
                    Pump(250);
                    p.DebugSelectUnit("Unit_BRDM_2_SOV");
                    p.DetailForTest.DebugToggleAvailability();
                    p.DetailForTest.DebugPaintProbe();
                    string popupEnd = p.DetailForTest.DebugProcessKey(Keys.End);
                    if (!popupEnd.Contains("divOpen=True") || !popupEnd.Contains("sel=0 ")) fail++;
                    p.DetailForTest.DebugProcessKey(Keys.Escape);
                    p.DetailForTest.DebugProcessKey(Keys.End);
                    string vw = p.DetailForTest.DebugWeaponView();
                    Log(logPath, "keyboard-end=" + vw);
                    int vtop = 0, vbottom = 0, vclient = 0;
                    foreach (string part in vw.Split(' ')) {
                        if (part.StartsWith("top=")) int.TryParse(part.Substring(4), out vtop);
                        if (part.StartsWith("bottom=")) int.TryParse(part.Substring(7), out vbottom);
                        if (part.StartsWith("clientH=")) int.TryParse(part.Substring(8), out vclient);
                    }
                    if (vw.IndexOf("sel=1") < 0 || vw.IndexOf("valid=True") < 0) fail++;
                    if (vtop < 0 || vbottom > vclient) fail++;
                    p.DetailForTest.DebugScroll(550);
                    p.DetailForTest.DebugPaintProbe();
                    p.DetailForTest.DebugProcessKey(Keys.Home);
                    string vw2 = p.DetailForTest.DebugWeaponView();
                    Log(logPath, "keyboard-home=" + vw2);
                    if (vw2.IndexOf("sel=0") < 0 || vw2.IndexOf("valid=True") < 0) fail++;
                    int htop = 0, hbottom = 0, hclient = 0;
                    foreach (string part in vw2.Split(' ')) {
                        if (part.StartsWith("top=")) int.TryParse(part.Substring(4), out htop);
                        if (part.StartsWith("bottom=")) int.TryParse(part.Substring(7), out hbottom);
                        if (part.StartsWith("clientH=")) int.TryParse(part.Substring(8), out hclient);
                    }
                    if (htop < 0 || hbottom > hclient) fail++;
                    p.DetailForTest.DebugPaintProbe();
                    p.DetailForTest.DebugClickKey("weapons");
                    string beforeScroll = p.DetailForTest.DebugWeaponView();
                    p.DetailForTest.DebugProcessKey(Keys.End);
                    string afterScroll = p.DetailForTest.DebugWeaponView();
                    Log(logPath, "collapsed-key=" + beforeScroll + " => " + afterScroll);
                    if (afterScroll.IndexOf("collapsed=True") < 0 || afterScroll.IndexOf("valid=False") < 0) fail++;
                    f.ClientSize = new Size(1280, 800);
                    Pump(200);
                    string s1 = p.DebugFilter("美国", "全部国家", "全部栏位");
                    Log(logPath, "cn-search=" + s1);
                    if (s1.IndexOf("count=506") < 0) fail++;
                    Shot(f, Path.Combine(Application.StartupPath, "shots", "unit-cnsearch.png"));
                    string s1b = p.DebugFilter("US", "全部国家", "全部栏位");
                    Log(logPath, "code-search=" + s1b);
                    if (s1b.IndexOf("count=0") >= 0) fail++;
                    string s1c = p.DebugFilter("", "US", "Tanks");
                    Log(logPath, "country-factory=" + s1c);
                    if (s1c.IndexOf("count=0") >= 0) fail++;
                    string s2 = p.DebugFilter("zzzz-no-such-unit", "全部国家", "全部栏位");
                    Log(logPath, "empty=" + s2);
                    if (s2.IndexOf("count=0") < 0) fail++;
                    Shot(f, Path.Combine(Application.StartupPath, "shots", "unit-empty.png"));
                    string s3 = p.DebugClearFilters();
                    Log(logPath, "clear=" + s3);
                    if (s3.IndexOf("count=3341") < 0) fail++;
                    string before = p.DebugCore();
                    f.ShowCompare("Unit_M1A1_Abrams_US");
                    Pump(300);
                    f.ComparePageForTest.DebugBack();
                    Pump(250);
                    string after = p.DebugCore();
                    Log(logPath, "return-before=" + before);
                    Log(logPath, "return-after=" + after);
                    if (before != after) fail++;
                    string s4 = p.DebugScrollDrag(80);
                    Log(logPath, "scroll-down=" + s4);
                    string s5 = p.DebugScrollDrag(100000);
                    Log(logPath, "scroll-end=" + s5);
                    if (s5.IndexOf("scroll=") < 0 || s5.IndexOf("max=") < 0) fail++;
                    p.DebugFilter("美国", "全部国家", "全部栏位");
                    p.DebugScrollDrag(80);
                    string before2 = p.DebugCore();
                    f.ShowCompare("Unit_M1A1_Abrams_US");
                    Pump(300);
                    f.ComparePageForTest.DebugBack();
                    Pump(250);
                    string after2 = p.DebugCore();
                    Log(logPath, "filter-return-before=" + before2);
                    Log(logPath, "filter-return-after=" + after2);
                    if (before2 != after2) fail++;
                    p.DebugSelectUnit("Unit_M35_supply_US");
                    string d35 = p.DetailForTest.DebugOpenDivisions();
                    Log(logPath, "m35-divisions=" + d35 + " hero=" + p.DetailForTest.DebugHero());
                    if (d35.IndexOf("count=8") < 0 || d35.IndexOf("popup=shown") < 0) fail++;
                    string d35scroll = p.DetailForTest.DebugScrollDivisions(2);
                    Log(logPath, "m35-divisions-scroll=" + d35scroll);
                    if (d35scroll.IndexOf("scroll=2") < 0) fail++;
                    p.DetailForTest.DebugProcessKey(Keys.Escape);
                    if (p.DetailForTest.DebugState().IndexOf("divOpen=False") < 0) fail++;
                    p.DebugSelectUnit("Unit_M1A1_Abrams_US");
                    string d1 = p.DetailForTest.DebugOpenDivisions();
                    Log(logPath, "m1-divisions=" + d1);
                    if (d1.IndexOf("count=3") < 0 || d1.IndexOf("popup=shown") < 0) fail++;
                    string divBefore = p.DetailForTest.DebugState();
                    p.DetailForTest.DebugPaintProbe();
                    string clickOutside = p.DetailForTest.DebugClickKey("weapon:1");
                    Log(logPath, "m1-div-outside=" + clickOutside);
                    if (clickOutside.IndexOf("divOpen=False") < 0 || clickOutside.IndexOf("sel=1") < 0) fail++;
                    if (p.DetailForTest.DebugHero().IndexOf("portrait=none") >= 0) fail++;
                    p.DetailForTest.DebugPaintProbe();
                    p.DetailForTest.DebugClickKey("id:copy");
#if DPI_CANDIDATE
                    if (auditCopy != "Unit_M1A1_Abrams_US") fail++;
                    Log(logPath, "copy-target=in-memory");
#else
                    try { if (System.Windows.Forms.Clipboard.GetText() != "Unit_M1A1_Abrams_US") fail++; } catch { }
#endif
                    p.DebugSelectUnit("Unit_A10_Thunderbolt_II_US");
                    p.DetailForTest.DebugPaintProbe();
                    string traitMore = p.DetailForTest.DebugClickKey("traits:more");
                    p.DetailForTest.DebugPaintProbe();
                    Log(logPath, "trait-expand=" + traitMore + " hero=" + p.DetailForTest.DebugHero());
                    p.DebugClearFilters();
                    Shot(f, Path.Combine(Application.StartupPath, "shots", "unit-single-row.png"));
                }
            }
            catch (Exception ex) { Log(logPath, "EX " + ex.GetType().Name + ": " + ex.Message + " | " + ex.StackTrace); fail++; }
            Log(logPath, "failed=" + fail);
            Environment.ExitCode = fail == 0 ? 0 : 1;
            return;
        }
        if (args.Length > 1 && args[1] == "/deckaudit")
        {
            string logPath = Path.Combine(Application.StartupPath, "deckaudit-log.txt");
            int fail = 0;
            try
            {
                using (AppForm f = new AppForm())
                {
                    ShowHeadless(f);
                    Pump(350);
                    f.ShowSection(1);
                    Pump(450);
                    DeckPage p = f.DeckPageForTest;
                    p.ForceGdiFallbackForTest();
#if DPI_CANDIDATE
                    // Let the narrow test below reach the requested physical width.
                    f.MinimumSize = Size.Empty;
#endif
                    Pump(250);
                    Log(logPath, "initial=" + p.DebugState());
                    Shot(f, Path.Combine(Application.StartupPath, "shots", "deck-before-plus.png"));
                    Pump(80);
                    string pg = p.DebugPlusProbe(); Log(logPath, "plus-probe=" + pg);
                    if (pg.IndexOf("plus.full=True") < 0 || pg.IndexOf("plus.center=True") < 0) fail++;
                    string click = p.DebugClickFirstPlus(); Log(logPath, "plus-click=" + click);
                    if (click.IndexOf("cards=1/") < 0) fail++;
                    p.DebugRemoveFirst();
                    string strict = p.DebugLoadStrict(); Log(logPath, "strict-load=" + strict);
                    if (strict.IndexOf("cards=1/") < 0) fail++;
                    p.DebugRemoveFirst();
                    string ident = p.DebugCountIdentity(); Log(logPath, "identity=" + ident);
                    if (ident.IndexOf("nullCount=1") < 0 || ident.IndexOf("nullWithForeign=1") < 0 ||
                        ident.IndexOf("idCount=1") < 0 || ident.IndexOf("ambiguousRejected=True") < 0) fail++;
                    string id = p.DebugFindMax(3);
                    Log(logPath, "unit-max3=" + (id ?? "missing"));
                    if (id == null) fail++;
                    if (id != null)
                    {
                        string a1 = p.DebugAdd(id, 3); Log(logPath, "add3=" + a1);
                        if (a1.IndexOf("count=0/3") < 0) fail++;
                        string same1 = p.DebugState();
                        bool sameOk = f.SetVersion(AppState.CurrentVersion, false);
                        string same2 = p.DebugState();
                        Log(logPath, "same-version-noop=" + sameOk + " " + same1 + " -> " + same2);
                        if (!sameOk || same1 != same2) fail++;
                        string rb = p.DebugImportRollback(); Log(logPath, "import-rollback=" + rb);
                        if (rb.IndexOf("dirty=True") < 0 || rb.IndexOf("cards=3/") < 0) fail++;
                        Pump(150);
                        Shot(f, Path.Combine(Application.StartupPath, "shots", "deck-count-full.png"));
                        string r1 = p.DebugRemoveFirst(); Log(logPath, "remove=" + r1);
                        if (r1.IndexOf("count=1/3") < 0) fail++;
                    }
                    string id0 = p.DebugFindUnknownMax(); Log(logPath, "unit-unknown-max=" + (id0 ?? "none"));
                    if (id0 != null)
                    {
                        string u1 = p.DebugAdd(id0, 1); Log(logPath, "unknown-add=" + u1);
                        string c0 = p.DebugCountById(id0); Log(logPath, "unknown-count=" + c0);
                        if (c0.IndexOf("—") < 0) fail++;
                    }
                    string q1 = p.DebugSearch("MECH"); Log(logPath, "search=" + q1);
                    string q2 = p.DebugSearch(""); Log(logPath, "search-clear=" + q2);
                    string q3 = p.DebugSearch("__no_such_unit__"); Log(logPath, "search-empty=" + q3);
                    if (q3.IndexOf("pool=0") < 0) fail++;
                    Pump(120);
                    Shot(f, Path.Combine(Application.StartupPath, "shots", "deck-search-empty.png"));
                    p.DebugSearch("");
                    f.ClientSize = new Size(1120, 720);
                    Pump(250);
                    p.DebugDeckView(false);
                    Pump(120);
                    Shot(f, Path.Combine(Application.StartupPath, "shots", "deck-narrow-pool.png"));
                    string v1 = p.DebugDeckView(true); Log(logPath, "narrow-deck=" + v1);
                    if (v1.IndexOf("narrow=True") < 0 || v1.IndexOf("showDeck=True") < 0) fail++;
                    Shot(f, Path.Combine(Application.StartupPath, "shots", "deck-narrow-new.png"));
                    p.DebugDeckView(false);
                    f.ClientSize = new Size(1280, 800);
                    Pump(200);
                    Shot(f, Path.Combine(Application.StartupPath, "shots", "deck-new.png"));
                }
            }
            catch (Exception ex) { Log(logPath, "EX " + ex.GetType().Name + ": " + ex.Message + " | " + ex.StackTrace); fail++; }
            Log(logPath, "failed=" + fail);
            Environment.ExitCode = fail == 0 ? 0 : 1;
            return;
        }
        if (args.Length > 1 && args[1] == "/compareaudit")
        {
            string logPath = Path.Combine(Application.StartupPath, "compareaudit-log.txt");
            int fail = 0;
            try
            {
                using (AppForm f = new AppForm())
                {
                    ShowHeadless(f);
#if DPI_CANDIDATE
                    // Exercise overflow at the historical physical test viewport, not a wider scaled window.
                    f.MinimumSize = Size.Empty;
                    f.ClientSize = new Size(1280, 800);
                    Log(logPath, "compare-viewport=" + f.ClientSize);
#endif
                    Pump(400);
                    f.ShowCompare("Unit_M1A1_Abrams_US");
                    Pump(600);
                    UnitComparePage p = f.ComparePageForTest;
                    Log(logPath, "initial=" + p.DebugState());
                    p.DebugSetCross("20261016_1", "20261023_1", "Unit_M1A1_Abrams_US", true);
                    string s1 = p.DebugState(); Log(logPath, "cross-valid=" + s1);
                    if (s1.IndexOf("valid=True") < 0 || s1.IndexOf("data=True") < 0) fail++;
                    Pump(250);
                    Shot(f, Path.Combine(Application.StartupPath, "shots", "compare-cross.png"));
                    string hs = p.DebugHScroll(30); Log(logPath, "hscroll=" + hs);
                    if (hs.IndexOf("h=30") < 0 || hs.IndexOf("hMax=0") >= 0) fail++;
                    p.DebugHScroll(0);
                    string t1 = p.DebugEditUnit(true, "not-a-real-unit"); Log(logPath, "text-pending=" + t1);
                    if (t1.IndexOf("pendingA=True") < 0 || t1.IndexOf("data=True") >= 0 || t1.IndexOf("canCompare=True") >= 0) fail++;
                    string t2 = p.DebugSelectUnit(true, "Unit_M1A1_Abrams_US"); Log(logPath, "text-restored=" + t2);
                    if (t2.IndexOf("pendingA=False") < 0 || t2.IndexOf("valid=True") < 0) fail++;
                    p.DebugSetCross("20261016_1", "20261023_1", "Unit_M1A1_Abrams_US", true);
                    p.DebugSetCross("20261016_1", "20261023_1", "Unit_2K12_KUB_HON", false);
                    string s2 = p.DebugState(); Log(logPath, "cross-missing=" + s2);
                    if (s2.IndexOf("valid=False") < 0 || s2.IndexOf("data=False") < 0 || s2.IndexOf("缺少") < 0) fail++;
                    Pump(250);
                    Shot(f, Path.Combine(Application.StartupPath, "shots", "compare-missing.png"));
                    string r1 = p.DebugChangeVersion(true, "20261023_1"); Log(logPath, "missing-old-switch=" + r1);
                    if (r1.IndexOf("target=Unit_2K12_KUB_HON") < 0 || r1.IndexOf("data=True") >= 0) fail++;
                    string r2 = p.DebugChangeVersion(true, "20261016_1"); Log(logPath, "missing-old-back=" + r2);
                    if (r2.IndexOf("target=Unit_2K12_KUB_HON") < 0 || r2.IndexOf("data=True") >= 0) fail++;
                    string r3 = p.DebugChangeVersion(false, "20261016_1"); Log(logPath, "missing-both-back=" + r3);
                    if (r3.IndexOf("target=Unit_2K12_KUB_HON") < 0 || r3.IndexOf("valid=True") < 0) fail++;
                    p.CompareNow();
                    string r4 = p.DebugState(); Log(logPath, "missing-restored=" + r4);
                    if (r4.IndexOf("data=True") < 0 || r4.IndexOf("target=Unit_2K12_KUB_HON") < 0) fail++;
                    p.DebugSetCross("20261016_1", "20261023_1", "Unit_M1A1_Abrams_US", true);
                    p.DebugSetCross("20261016_1", "20261016_1", "Unit_M1A1_Abrams_US", false);
                    string s3 = p.DebugState(); Log(logPath, "b-version-changed=" + s3);
                    if (s3.IndexOf("data=True") >= 0) fail++;
                    p.DebugSetSame("20261023_1", "Unit_M1A1_Abrams_US", "Unit_2S1_POL", true);
                    string s4 = p.DebugState(); Log(logPath, "same-valid=" + s4);
                    if (s4.IndexOf("mode=Same") < 0 || s4.IndexOf("valid=True") < 0 || s4.IndexOf("data=True") < 0) fail++;
                    Pump(250);
                    Shot(f, Path.Combine(Application.StartupPath, "shots", "compare-same.png"));
                    string s5 = p.DebugChangeSameUnit1("Unit_2K11_KRUG_DDR"); Log(logPath, "same-unit1-change=" + s5);
                    if (s5.IndexOf("sameB=Unit_2S1_POL") < 0) fail++;
                    p.DebugSetSame("20261016_1", "Unit_M1A1_Abrams_US", "Unit_2S1_POL", false);
                    string s6 = p.DebugState(); Log(logPath, "same-version-changed=" + s6);
                    if (s6.IndexOf("verA=20261016_1 verB=20261016_1") < 0 || s6.IndexOf("data=True") >= 0) fail++;
                    string fl1 = p.DebugFieldLabel("DeployTime"); Log(logPath, "field-deploy=" + fl1);
                    string fl2 = p.DebugFieldLabel("ShotsCountPerSalvo"); Log(logPath, "field-shots=" + fl2);
                    if (fl1.IndexOf("架设时间") < 0 || fl1.IndexOf("s") < 0) fail++;
                    if (fl2.IndexOf("齐射发数") < 0) fail++;
                    string gs1 = p.DebugToggleField("PhysicalDamages", false); Log(logPath, "group-off=" + gs1);
                    if (gs1.IndexOf("武器=Indeterminate") < 0) fail++;
                    string gs2 = p.DebugToggleField("PhysicalDamages", true); Log(logPath, "group-on=" + gs2);
                    if (gs2.IndexOf("武器=Checked") < 0) fail++;
                    p.DebugSetSame("20261023_1", "Unit_M1A1_Abrams_US", "Unit_2S19_MstaS_SOV", true);
                    string fv1 = p.DebugFieldValue("DeployTime"); Log(logPath, "field-deploy-value=" + fv1);
                    string fv2 = p.DebugFieldValue("ShotsCountPerSalvo"); Log(logPath, "field-shots-value=" + fv2);
                    if (fv1.IndexOf("s") < 0) fail++;
                    p.DebugSetSame("20261016_1", "Unit_2K12_KUB_HON", "Unit_2S1_POL", true);
                    string x1 = p.DebugState(); Log(logPath, "same-missing-valid=" + x1);
                    p.DebugChangeVersion(true, "20261023_1");
                    string x2 = p.DebugState(); Log(logPath, "same-missing-out=" + x2);
                    if (x2.IndexOf("sameA=Unit_2K12_KUB_HON") < 0 || x2.IndexOf("data=True") >= 0) fail++;
                    p.DebugChangeVersion(true, "20261016_1");
                    string x3 = p.DebugState(); Log(logPath, "same-missing-back=" + x3);
                    if (x3.IndexOf("sameA=Unit_2K12_KUB_HON") < 0 || x3.IndexOf("data=True") >= 0) fail++;
                    p.CompareNow();
                    p.DebugSetSame("20261023_1", "Unit_M1A1_Abrams_US", "Unit_2S1_POL", true);
                    string y1 = p.DebugEditUnit(false, "not-a-real-unit"); Log(logPath, "same-text-pending=" + y1);
                    if (y1.IndexOf("pendingB=True") < 0 || y1.IndexOf("data=True") >= 0) fail++;
                    string y2 = p.DebugSelectUnit(false, "Unit_2S1_POL"); Log(logPath, "same-text-restored=" + y2);
                    if (y2.IndexOf("pendingB=False") < 0 || y2.IndexOf("valid=True") < 0) fail++;
                    p.DebugSetSame("20261023_1", "Unit_A10_Thunderbolt_II_US", "Unit_M1A1_Abrams_US", true);
                    string e1 = p.DebugFieldValue("Ecm"); Log(logPath, "ecm=" + e1);
                    string b1 = p.DebugFieldLabel("BombTime"); Log(logPath, "bomb-label=" + b1);
                    string b2 = p.DebugFieldValue("BombTime"); Log(logPath, "bomb-value=" + b2);
                    if (e1.IndexOf("20%") < 0) fail++;
                    if (b1.IndexOf("落弹时间") < 0 || b2.IndexOf("s") < 0) fail++;
                    p.DebugSetSame("20261016_1", "Unit_M1A1_Abrams_US", "Unit_2K11_KRUG_DDR", true);
                    f.ClientSize = new Size(1120, 720);
                    Pump(250);
                    Shot(f, Path.Combine(Application.StartupPath, "shots", "compare-narrow.png"));
                    f.ClientSize = new Size(1280, 800);
                    Pump(200);
                    string s7 = p.DebugAa(); Log(logPath, "aa=" + s7);
                    if (s7.IndexOf("A=False") < 0 || s7.IndexOf("B=True") < 0) fail++;
                }
            }
            catch (Exception ex) { Log(logPath, "EX " + ex.GetType().Name + ": " + ex.Message + " | " + ex.StackTrace); fail++; }
            Log(logPath, "failed=" + fail);
            Environment.ExitCode = fail == 0 ? 0 : 1;
            return;
        }
        if (args.Length > 1 && args[1] == "/compare")
        {
            string outPath = args.Length > 2 ? args[2] : Path.Combine(Application.StartupPath, "compare.png");
            string logPath = Path.Combine(Application.StartupPath, "compare-log.txt");
            try
            {
                Log(logPath, "start");
                if (string.IsNullOrEmpty(AppState.CurrentVersion))
                {
                    string[] fs = Directory.Exists(AppState.CacheDir) ? Directory.GetFiles(AppState.CacheDir, "20261023_1.json") : new string[0];
                    AppState.CurrentVersion = fs.Length > 0 ? "20261023_1" : "";
                }
                using (AppForm f = new AppForm())
                {
                    Log(logPath, "form");
                    ShowHeadless(f);
                    Pump(300);
                    Log(logPath, "shown");
                    f.ShowCompare("Unit_M1A1_Abrams_US");
                    Pump(700);
                    Log(logPath, "compared");
                    Shot(f, outPath);
                    f.Close();
                }
            }
            catch (Exception ex) { Log(logPath, "EX " + ex.GetType().Name + ": " + ex.Message + " | " + ex.StackTrace); }
            return;
        }
        if (args.Length > 1 && args[1] == "/importdir" || args.Length > 2 && args[1] == "/importzip")
        {
            string logPath = Path.Combine(Application.StartupPath, "snapimport-log.txt");
            try
            {
                SnapshotImportResult r = args[1] == "/importdir"
                    ? SnapshotStore.ImportDir(args[2])
                    : SnapshotStore.ImportZip(args[2], args.Length > 3 ? args[3] : null);
                Log(logPath, "name=" + r.Name + " units=" + r.Units + " path=" + r.Path + " err=" + (r.Error == null ? "-" : r.Error) +
                    " deckdata=" + (r.DeckDataStatus ?? "-") + " deckentries=" + r.DeckDataEntries);
            }
            catch (Exception ex)
            {
                Log(logPath, "EX " + ex.GetType().Name + ": " + ex.Message);
            }
            return;
        }
        if (args.Length > 2 && args[1] == "/deckimportui")
        {
            string logPath = Path.Combine(Application.StartupPath, "deckimportui-log.txt");
            try
            {
                using (AppForm f = new AppForm())
                {
                    ShowHeadless(f);
                    Pump(400);
                    f.ShowSection(1);
                    Pump(300);
                    string err;
                    bool ok = f.ImportDeckCode(args[2], out err);
                    Log(logPath, "ok=" + ok + " err=" + (err ?? "-"));
                    f.Close();
                }
            }
            catch (Exception ex) { Log(logPath, "EX " + ex.GetType().Name + ": " + ex.Message); }
            return;
        }
        if (args.Length > 1 && args[1] == "/deckimport")
        {
            string logPath = Path.Combine(Application.StartupPath, "deckimport-log.txt");
            Environment.ExitCode = 1;
            try
            {
                if (args.Length > 3) AppState.CurrentVersion = args[3];
                else if (string.IsNullOrEmpty(AppState.CurrentVersion)) AppState.CurrentVersion = "20261023_1";
                List<DivisionItem> divs = DivisionCatalog.Load();
                if (!DeckCodec.Ensure(DivisionCatalog.VersionDir)) { Log(logPath, "codec " + DeckCodec.LastError); return; }
                string fixture = args.Length > 2 ? args[2] : "FhJlhoxNBGgAABqAAEHIAASEIfcF5h949mH4guQNFSTh+AXsH3UC4TVSUB+ETaAAhjoACGOgAEJ4AARC4ABCMgAER+AARH4ABMlgAGLGAARhIABSSAAAKOH4kkQfiNJAAEYwAAguCRdBpgAFDuAAUO4AAGuh+AoGAARqIjWLwmQwgA==";
                DeckCodeData code = DeckCodec.Decode(fixture);
                if (code == null) { Log(logPath, "decode " + DeckCodec.LastError); return; }
                string divName = DeckCodec.DivisionName(code.DivisionCode);
                Log(logPath, "decoded div=" + code.DivisionCode + " " + divName + " cards=" + code.Cards.Count);
                DivisionItem d = null;
                foreach (DivisionItem x in divs) if (x.Descriptor == divName || x.Id == divName) { d = x; break; }
                if (d == null) { Log(logPath, "division missing " + divName); return; }
                string err;
                List<Slot> slots = DeckService.LoadSlots(d, out err);
                if (slots == null) { Log(logPath, "slots " + err); return; }
                int ok = 0;
                int ap = 0;
                System.Collections.Generic.Dictionary<Slot, int> slotUsed = new System.Collections.Generic.Dictionary<Slot, int>();
                System.Collections.Generic.Dictionary<string, int> unitCount = new System.Collections.Generic.Dictionary<string, int>();
                foreach (DeckCodeCard cc in code.Cards)
                {
                    string un = DeckCodec.UnitName(cc.UnitCode);
                    PoolUnit u = null;
                    Slot slot = null;
                    foreach (Slot s in slots) { foreach (PoolUnit p in s.Pool) if (p.UnitId == un) { u = p; slot = s; break; } if (u != null) break; }
                    if (u == null) { Log(logPath, "missing " + un); continue; }
                    if (cc.Vet < 0 || cc.Vet >= u.Vet.Length || !u.Vet[cc.Vet]) { Log(logPath, "vet " + un + " " + cc.Vet); continue; }
                    if (cc.TransportCode == 0 && !u.WithoutTransport) { Log(logPath, "need transport " + un); continue; }
                    if (cc.TransportCode > 0)
                    {
                        string tn = DeckCodec.UnitName(cc.TransportCode);
                        if (u.TransportIds.IndexOf(tn) < 0) { Log(logPath, "transport " + un + " " + tn); continue; }
                    }
                    int used;
                    slotUsed.TryGetValue(slot, out used);
                    if (used >= slot.Costs.Length) { Log(logPath, "slot full " + slot.Name); continue; }
                    int uc;
                    unitCount.TryGetValue(u.UnitId, out uc);
                    if (u.MaxPack > 0 && uc >= u.MaxPack) { Log(logPath, "maxpack " + un); continue; }
                    ap += slot.Costs[used];
                    slotUsed[slot] = used + 1;
                    unitCount[u.UnitId] = uc + 1;
                    ok++;
                }
                Log(logPath, "div=" + d.Id + " cards=" + code.Cards.Count + " valid=" + ok + " ap=" + ap + "/" + d.MaxAP);
                Environment.ExitCode = (ok == code.Cards.Count && ap <= d.MaxAP) ? 0 : 1;
            }
            catch (Exception ex) { Log(logPath, "EX " + ex.GetType().Name + ": " + ex.Message); }
            return;
        }
        if (args.Length > 1 && args[1] == "/deckcode")
        {
            string logPath = Path.Combine(Application.StartupPath, "deckcode-log.txt");
            Environment.ExitCode = 1;
            try
            {
                if (args.Length > 2) AppState.CurrentVersion = args[2];
                else if (string.IsNullOrEmpty(AppState.CurrentVersion)) AppState.CurrentVersion = "20261023_1";
                if (string.IsNullOrEmpty(DivisionCatalog.VersionDir)) DivisionCatalog.Load();
                if (!DeckCodec.Ensure(DivisionCatalog.VersionDir)) { Log(logPath, "load FAIL " + DeckCodec.LastError); return; }
                string fixture = "FhJlhoxNBGgAABqAAEHIAASEIfcF5h949mH4guQNFSTh+AXsH3UC4TVSUB+ETaAAhjoACGOgAEJ4AARC4ABCMgAER+AARH4ABMlgAGLGAARhIABSSAAAKOH4kkQfiNJAAEYwAAguCRdBpgAFDuAAUO4AAGuh+AoGAARqIjWLwmQwgA==";
                DeckCodeData d = DeckCodec.Decode(fixture);
                if (d == null) { Log(logPath, "decode FAIL " + DeckCodec.LastError); return; }
                string err;
                string enc = DeckCodec.EncodeCards(d.Cards, d.DivisionCode, out err);
                Log(logPath, "div=" + d.DivisionCode + " " + DeckCodec.DivisionName(d.DivisionCode) +
                    " cards=" + d.NumberCards + " xpBits=" + d.XpBits + " unitBits=" + d.UnitBits);
                Log(logPath, "first=" + DeckCodec.UnitName(d.Cards[0].UnitCode) + "/" + d.Cards[0].UnitCode +
                    " card18=" + DeckCodec.UnitName(d.Cards[17].UnitCode) + "/" + d.Cards[17].UnitCode +
                    " card19=" + DeckCodec.UnitName(d.Cards[18].UnitCode) + "/" + d.Cards[18].UnitCode);
                bool codecOk = enc == fixture;
                Log(logPath, "roundtrip=" + codecOk + " len=" + (enc == null ? 0 : enc.Length) + " err=" + (err ?? "-"));
                Environment.ExitCode = codecOk ? 0 : 1;
                Log(logPath, "enc=" + enc);
            }
            catch (Exception ex) { Log(logPath, "EX " + ex.GetType().Name + ": " + ex.Message); }
            return;
        }
        if (args.Length > 1 && args[1] == "/deckio")
        {
            string logPath = Path.Combine(Application.StartupPath, "deckio-log.txt");
            Log(logPath, DeckStore.SelfTest());
            Environment.ExitCode = DeckStore.LastSelfTestOk ? 0 : 1;
            return;
        }
        if (args.Length > 1 && args[1] == "/sourcetest")
        {
            string logPath = Path.Combine(Application.StartupPath, "sourcetest-log.txt");
            int ok = 0, bad = 0;
            try
            {
                foreach (string f in Directory.GetFiles(AppState.CacheDir, "*.json"))
                {
                    string n = Path.GetFileNameWithoutExtension(f);
                    if (n.StartsWith("_")) continue;
                    string dir = SnapshotStore.ResolveVersionDir(n);
                    Log(logPath, n + " -> " + (dir ?? ("FAIL " + SnapshotStore.LastError)));
                    if (dir == null) bad++; else ok++;
                }
                Log(logPath, "ok=" + ok + " bad=" + bad);
                Environment.ExitCode = bad == 0 ? 0 : 1;
            }
            catch (Exception ex) { Log(logPath, "EX " + ex.GetType().Name + ": " + ex.Message); Environment.ExitCode = 1; }
            return;
        }
        if (args.Length > 1 && args[1] == "/corecheck")
        {
            string logPath = Path.Combine(Application.StartupPath, "corecheck-log.txt");
            Environment.ExitCode = 1;
            string testMode = Environment.GetEnvironmentVariable("WARNERD_CORE_TEST");
            if (testMode == "missing") { Log(logPath, "FAIL injected missing snapshot"); return; }
            try
            {
                SnapshotBundle oldSnap = SnapshotService.LoadCache("20261016_1");
                SnapshotBundle newSnap = SnapshotService.LoadCache("20261023_1");
                Log(logPath, "old=" + (oldSnap == null ? ("FAIL " + SnapshotService.LastError) :
                    (oldSnap.Name + " units=" + oldSnap.Data.Units.Count + " tokens=" + oldSnap.Tokens.Count + " dir=" + oldSnap.SourceDir)));
                Log(logPath, "new=" + (newSnap == null ? ("FAIL " + SnapshotService.LastError) :
                    (newSnap.Name + " units=" + newSnap.Data.Units.Count + " tokens=" + newSnap.Tokens.Count + " dir=" + newSnap.SourceDir)));
                if (oldSnap == null || newSnap == null) { Log(logPath, "FAIL 快照缺失"); return; }

                string html;
                PatchNotesCore.NoteResult r = SnapshotService.CompareSnapshots(oldSnap, newSnap, out html);
                if (r == null || html == null)
                {
                    Log(logPath, "FAIL 比较返回空：" + (SnapshotService.LastError ?? "未知错误"));
                    return;
                }
                string outHtml = Path.Combine(Application.StartupPath, "corecheck.html");
                File.WriteAllText(outHtml, html, new UTF8Encoding(false));
                int fallback = html.Split(new string[] { "class=\"uname\">Unit_" }, StringSplitOptions.None).Length - 1;
                if (testMode == "fallback") fallback = 1;
                Log(logPath, "compare OK units=" + r.StatUnits + " changes=" + r.StatChanges + " fallback=" + fallback + " html=" + outHtml);
                if (fallback != 0) { Log(logPath, "FAIL fallback 非零：" + fallback); return; }
                Environment.ExitCode = 0;
            }
            catch (Exception ex)
            {
                Log(logPath, "EX " + ex.GetType().Name + ": " + ex.Message);
                Environment.ExitCode = 1;
            }
            return;
        }
        if (args.Length > 1 && args[1] == "/switchtest")
        {
            string logPath = Path.Combine(Application.StartupPath, "switchtest-log.txt");
            int failed = 0;
            try
            {
                foreach (string ver in new string[] { "20261016_1", "20261023_1" })
                {
                    AppState.CurrentVersion = ver;
                    List<DivisionItem> ds = DivisionCatalog.LoadForSnapshot(ver);
                    DivisionItem d = null;
                    foreach (DivisionItem x in ds) if (x.Id == "BEL_16e_Mecanisee_multi") { d = x; break; }
                    string err;
                    List<Slot> slots = d == null ? null : DeckService.LoadSlots(d, out err);
                    int units = 0;
                    if (slots != null) foreach (Slot s in slots) units += s.Pool.Length;
                    bool ok = d != null && slots != null && slots.Count > 0 &&
                        (DivisionCatalog.VersionDir ?? "").IndexOf(ver.Split('_')[0], StringComparison.OrdinalIgnoreCase) >= 0;
                    Log(logPath, ver + " dir=" + (DivisionCatalog.VersionDir ?? "-") + " divs=" + ds.Count + " slots=" +
                        (slots == null ? 0 : slots.Count) + " units=" + units + " source=" + DivisionCatalog.SourceLabel + " ok=" + ok);
                    if (!ok) failed++;
                }
                Log(logPath, "failed=" + failed);
                Environment.ExitCode = failed == 0 ? 0 : 1;
            }
            catch (Exception ex) { Log(logPath, "EX " + ex.GetType().Name + ": " + ex.Message); Environment.ExitCode = 1; }
            return;
        }
        if (args.Length > 1 && args[1] == "/deckdata")
        {
            string logPath = Path.Combine(Application.StartupPath, "deckdata-log.txt");
            try
            {
                if (args.Length > 3) AppState.CurrentVersion = args[3];
                else if (string.IsNullOrEmpty(AppState.CurrentVersion)) AppState.CurrentVersion = "20261023_1";
                List<DivisionItem> divs = DivisionCatalog.Load();
                DivisionItem d = null;
                string want = args.Length > 2 ? args[2] : "BEL_16e_Mecanisee_multi";
                foreach (DivisionItem x in divs) if (x.Id == want) { d = x; break; }
                if (d == null && divs.Count > 0) d = divs[0];
                string err;
                List<Slot> slots = DeckService.LoadSlots(d, out err);
                Log(logPath, "div=" + (d == null ? "-" : d.Id) + " slots=" + (slots == null ? 0 : slots.Count) + " err=" + (err == null ? "-" : err) +
                    " loadedUnits=" + DeckService.DebugUnits + " loadedRules=" + DeckService.DebugRules);
                if (slots != null)
                {
                    int totalUnits = 0;
                    foreach (Slot s in slots)
                    {
                        totalUnits += s.Pool.Length;
                        int ap = 0;
                        for (int i = 0; i < s.Costs.Length && i < 3; i++) ap += s.Costs[i];
                        Log(logPath, "slot=" + s.Name + " units=" + s.Pool.Length + " costs=" + s.Costs.Length +
                            " first=" + (s.Pool.Length > 0 ? s.Pool[0].Name + "/" + s.Pool[0].UnitPrice +
                                " qty=" + (s.Pool[0].Quantities != null && s.Pool[0].SelectedVet < s.Pool[0].Quantities.Length ? s.Pool[0].Quantities[s.Pool[0].SelectedVet] : 0) +
                                " max=" + s.Pool[0].MaxPack : "-"));
                    }
                    Log(logPath, "totalUnits=" + totalUnits);
                }
            }
            catch (Exception ex)
            {
                Log(logPath, "EX " + ex.GetType().Name + ": " + ex.Message);
            }
            return;
        }
        if (args.Length > 1 && args[1] == "/option")
        {
            string outPath = args.Length > 2 ? args[2] : Path.Combine(Application.StartupPath, "option.png");
            using (OptionPickerForm f = new OptionPickerForm("运输载具",
                new string[] { "M113  (+15)", "M109A3  (+25)", "无运输" }, 0))
            {
                ShowHeadless(f);
                Pump(500);
                Shot(f, outPath);
                f.Close();
            }
            return;
        }
        if (args.Length > 1 && args[1] == "/picker")
        {
            string outPath = args.Length > 2 ? args[2] : Path.Combine(Application.StartupPath, "picker.png");
            string q = args.Length > 3 ? args[3] : "";
            if (string.IsNullOrEmpty(AppState.CurrentVersion)) AppState.CurrentVersion = "20261023_1";
            List<DivisionItem> items = DivisionCatalog.Load();
            using (DivisionPickerForm f = new DivisionPickerForm(items, "BEL_16e_Mecanisee_multi"))
            {
                ShowHeadless(f);
                f.SetQuery(q);
                Pump(600);
                Shot(f, outPath);
                f.Close();
            }
            return;
        }
        if (args.Length > 1 && args[1] == "/library")
        {
            string outPath = args.Length > 2 ? args[2] : Path.Combine(Application.StartupPath, "library.png");
            List<DeckCardRecord> cards = new List<DeckCardRecord>();
            DeckCardRecord a = new DeckCardRecord();
            a.Slot = "Infantry"; a.Unit = "RIFLES"; a.Vet = 0; a.Transport = "M113"; a.UnitPrice = 50; a.TransportPrice = 15;
            cards.Add(a);
            DeckCardRecord b = new DeckCardRecord();
            b.Slot = "Tanks"; b.Unit = "TANKS"; b.Vet = 0; b.UnitPrice = 150;
            cards.Add(b);
            DeckCardRecord c = new DeckCardRecord();
            c.Slot = "Logistic"; c.Unit = "SUPPLY TRUCK"; c.Vet = 0; c.UnitPrice = 40;
            cards.Add(c);
            string p1 = DeckStore.Save("示例卡组 A", "BEL_16e_Mecanisee_multi", "比利时第16装甲师", cards);
            string p2 = DeckStore.Save("示例卡组 B", "US_3rd_Arm_multi", "美国第3装甲师", cards);
            using (DeckLibraryForm f = new DeckLibraryForm())
            {
                ShowHeadless(f);
                Pump(700);
                Shot(f, outPath);
                f.Close();
            }
            try { File.Delete(p1); File.Delete(p2); } catch { }
            return;
        }
        if (args.Length > 1 && args[1] == "/shot")
        {
            string page = args.Length > 2 ? args[2] : "home";
            string outPath = args.Length > 3 ? args[3] : Path.Combine(Application.StartupPath, "shot.png");
            string logPath = Path.Combine(Application.StartupPath, "shot-log.txt");
            try
            {
                Log(logPath, "start page=" + page + " out=" + outPath);
                AppForm f = new AppForm();
                Log(logPath, "form created");
                ShowHeadless(f);
                Log(logPath, "form shown");
                Pump(500);
                Log(logPath, "pumped initial");
                if (page == "homebgdark") HomeBackgroundStore.SetTransient("FRG_Inf_1.png", 75);
                else if (page == "homebglight") HomeBackgroundStore.SetTransient("GB_Armor_1.png", 75);
                else if (page == "homebg75") HomeBackgroundStore.SetTransient("US_UMSC_1.png", 75);
                else if (page == "homebg0") HomeBackgroundStore.SetTransient("GB_Armor_1.png", 0);
                else if (page == "homebgnone") HomeBackgroundStore.SetTransient(null, 75);
                else if (page == "homebgmin") { HomeBackgroundStore.SetTransient("GB_Armor_1.png", 75); f.ClientSize = new Size(1120, 720); }
                else if (page == "homebgcyan") { HomeBackgroundStore.SetTransient("US_UMSC_1.png", 75); f.SetPaletteForShot(true); }
                else if (page == "homehard") { HomeUiMode.Layout = HomeLayout.Hardcore; f.HomePageForTest.SetLayout(); f.ShowHome(); }
                else if (page == "homebrief") { HomeUiMode.Layout = HomeLayout.Briefing; f.HomePageForTest.SetLayout(); f.ShowHome(); }
                else if (page == "homeen") { f.SetLanguageForTest(true); f.ShowHome(); }
                if (page == "versions") f.ShowVersions();
                else if (page == "versionscyan") { f.SetPaletteForShot(true); f.ShowVersions(); }
                else if (page == "versionsalt") { f.ShowVersions(); Pump(250); f.VersionPageForTest.DebugSelect("20261016_1"); }
                else if (page == "versionsnarrow") { f.ClientSize = new Size(1120, 720); f.ShowVersions(); Pump(250); }
                else if (page == "versionsen") { f.SetLanguageForTest(true); f.ShowVersions(); Pump(250); }
                else if (page == "versions1120") { f.ClientSize = new Size(1120, 720); f.ShowVersions(); Pump(250); }
                else if (page == "versions1120enalt") { f.ClientSize = new Size(1120, 720); f.SetLanguageForTest(true); f.ShowVersions(); Pump(250); f.VersionPageForTest.DebugSelect("20261016_1"); }
                else if (page == "versions1280cyan") { f.ClientSize = new Size(1280, 800); f.SetPaletteForShot(true); f.ShowVersions(); Pump(250); }
                else if (page == "versions1280cyanalt") { f.ClientSize = new Size(1280, 800); f.SetPaletteForShot(true); f.SetLanguageForTest(true); f.ShowVersions(); Pump(250); f.VersionPageForTest.DebugSelect("20261016_1"); }
                else if (page == "versions1536") { f.ClientSize = new Size(1536, 864); f.ShowVersions(); Pump(250); }
                else if (page == "unit") f.ShowSection(0);
                else if (page.StartsWith("unit:", StringComparison.Ordinal)) { f.ShowSection(0); Pump(250); f.UnitPageForTest.DebugSelectUnit(page.Substring(5)); }
                else if (page.StartsWith("unitavail:", StringComparison.Ordinal)) { f.ShowSection(0); Pump(250); f.UnitPageForTest.DebugSelectUnit(page.Substring(10)); f.UnitPageForTest.DetailForTest.DebugToggleAvailability(); }
                else if (page.StartsWith("unitmove:", StringComparison.Ordinal)) { f.ShowSection(0); Pump(250); f.UnitPageForTest.DebugSelectUnit(page.Substring(9)); f.UnitPageForTest.DetailForTest.DebugScroll(430); }
                else if (page == "unitcyan") { f.SetPaletteForShot(true); f.ShowSection(0); }
                else if (page == "uniten") { f.SetLanguageForTest(true); f.ShowSection(0); }
                else if (page == "unitnarrow") { f.ClientSize = new Size(1120, 720); f.ShowSection(0); }
                else if (page == "unitm35") { f.ClientSize = new Size(1280, 800); f.SetVersion("20261023_1", false); f.ShowSection(0); Pump(250); f.UnitPageForTest.DebugSelectUnit("Unit_M35_supply_US"); }
                else if (page == "unitm35div") { f.ClientSize = new Size(1280, 800); f.SetVersion("20261023_1", false); f.ShowSection(0); Pump(250); f.UnitPageForTest.DebugSelectUnit("Unit_M35_supply_US"); Pump(120); f.UnitPageForTest.DetailForTest.DebugOpenDivisions(); }
                else if (page == "unitm1v23") { f.ClientSize = new Size(1120, 720); f.SetVersion("20261023_1", false); f.ShowSection(0); Pump(250); f.UnitPageForTest.DebugSelectUnit("Unit_M1A1_Abrams_US"); }
                else if (page == "unitm1wide") { f.ClientSize = new Size(1280, 800); f.SetVersion("20261023_1", false); f.ShowSection(0); Pump(250); f.UnitPageForTest.DebugSelectUnit("Unit_M1A1_Abrams_US"); }
                else if (page == "unitm35trans") { f.ClientSize = new Size(1280, 800); f.SetVersion("20261023_1", false); f.ShowSection(0); Pump(250); f.UnitPageForTest.DebugSelectUnit("Unit_M35_trans_US"); }
                else if (page == "unitm35current") { f.ClientSize = new Size(1280, 800); f.ShowSection(0); Pump(250); f.UnitPageForTest.DebugSelectUnit("Unit_M35_supply_US"); }
                else if (page == "unittrait") { f.ClientSize = new Size(1120, 720); f.SetVersion("20261023_1", false); f.ShowSection(0); Pump(250); f.UnitPageForTest.DebugSelectUnit("Unit_LAV_MEWSS_US"); Pump(100); f.UnitPageForTest.DetailForTest.DebugPaintProbe(); f.UnitPageForTest.DetailForTest.DebugClickKey("traits:more"); Pump(100); }
                else if (page == "unittrait2") { f.ClientSize = new Size(1120, 720); f.SetVersion("20261023_1", false); f.ShowSection(0); Pump(250); f.UnitPageForTest.DebugSelectUnit("Unit_Fallschirmjager_FalseFlag_CMD_DDR"); Pump(100); f.UnitPageForTest.DetailForTest.DebugPaintProbe(); f.UnitPageForTest.DetailForTest.DebugClickKey("traits:more"); Pump(100); }
                else if (page == "unitnodiv") { f.ClientSize = new Size(1280, 800); f.ShowSection(0); Pump(250); f.UnitPageForTest.DebugSelectUnit("Unit_M35_supply_US"); }
                else if (page == "unitm1en") { f.ClientSize = new Size(1120, 720); f.SetVersion("20261023_1", false); f.SetLanguageForTest(true); f.ShowSection(0); Pump(250); f.UnitPageForTest.DebugSelectUnit("Unit_M1A1_Abrams_US"); }
                else if (page == "unitm1cyan") { f.ClientSize = new Size(1120, 720); f.SetVersion("20261023_1", false); f.SetPaletteForShot(true); f.ShowSection(0); Pump(250); f.UnitPageForTest.DebugSelectUnit("Unit_M1A1_Abrams_US"); }
                else if (page == "unitm35div2") { f.ClientSize = new Size(1280, 800); f.SetVersion("20261023_1", false); f.ShowSection(0); Pump(250); f.UnitPageForTest.DebugSelectUnit("Unit_M35_supply_US"); Pump(120); f.UnitPageForTest.DetailForTest.DebugOpenDivisions(); f.UnitPageForTest.DetailForTest.DebugScrollDivisions(2); }
                else if (page == "unitf15") { f.ClientSize = new Size(1120, 720); f.SetVersion("20261023_1", false); f.ShowSection(0); Pump(250); f.UnitPageForTest.DebugSelectUnit("Unit_F15C_Eagle_AA2_US"); }
                else if (page == "unitsas") { f.ClientSize = new Size(1120, 720); f.SetVersion("20261023_1", false); f.ShowSection(0); Pump(250); f.UnitPageForTest.DebugSelectUnit("Unit_SAS_G_UK"); }
                else if (page == "unit2k11") { f.ClientSize = new Size(1120, 720); f.SetVersion("20261023_1", false); f.ShowSection(0); Pump(250); f.UnitPageForTest.DebugSelectUnit("Unit_2K11_KRUG_DDR"); }
                else if (page == "unitm35cyan") { f.ClientSize = new Size(1280, 800); f.SetVersion("20261023_1", false); f.SetPaletteForShot(true); f.ShowSection(0); Pump(250); f.UnitPageForTest.DebugSelectUnit("Unit_M35_supply_US"); }


                else if (page == "unitsingle") { f.MinimumSize = Size.Empty; f.ClientSize = new Size(980, 760); f.ShowSection(0); }
                else if (page == "unitv16") { f.SetVersion("20261016_1", false); f.ShowSection(0); }
                else if (page == "settingscyan") { f.SetPaletteForShot(true); f.OpenSettings(); }
                else if (page == "deck") f.ShowSection(1);
                else if (page == "deckgdi") { f.ShowSection(1); Pump(300); f.DeckPageForTest.ForceGdiFallbackForTest(); Pump(300); }
                else if (page == "decknarrow") { f.ClientSize = new Size(1120, 720); f.ShowSection(1); f.SeedDeckForShot(); }
                else if (page == "deckfilled") { f.ShowSection(1); f.SeedDeckForShot(); }
                else if (page == "patch") f.ShowSection(2);
                else if (page == "other") f.ShowSection(3);
                else if (page == "settings") f.OpenSettings();
                Log(logPath, "navigated");
                Pump(700);
                Log(logPath, "pumped page");
                Pump(120);
                Shot(f, outPath);
                Log(logPath, "shot saved");
                f.Close();
                Log(logPath, "closed");
            }
            catch (Exception ex)
            {
                Log(logPath, "EX " + ex.GetType().Name + ": " + ex.Message);
            }
            return;
        }

        ThemePreference.Load();
        using (StartupSplash splash = new StartupSplash())
        {
            splash.Show();
            splash.Refresh();
            Application.DoEvents();
            using (AppForm app = new AppForm())
            {
                app.Shown += delegate { splash.FinishWhenReady(); };
                Application.Run(app);
            }
        }
    }

    [DllImport("user32.dll")]
    static extern int GetWindowLong(IntPtr handle, int index);

    static int CheckVersionListScroll(VersionPage page, int width, int expectedItems, string logPath)
    {
        Pump(200);
        ListView list = (ListView)page.PreferredFocus;
        const int GWL_STYLE = -16, WS_HSCROLL = 0x00100000, WS_VSCROLL = 0x00200000;
        int style = GetWindowLong(list.Handle, GWL_STYLE);
        bool horizontal = (style & WS_HSCROLL) != 0;
        bool vertical = (style & WS_VSCROLL) != 0;
        int columns = 0;
        foreach (ColumnHeader column in list.Columns) columns += column.Width;
        bool needVertical = width == 1120 || expectedItems == 25;
        bool passed = list.Items.Count == expectedItems && columns == list.ClientSize.Width &&
            !horizontal && vertical == needVertical;
        Log(logPath, width + " items=" + list.Items.Count + " horizontal=" + horizontal +
            " vertical=" + vertical + " pass=" + passed + " " + page.DebugMetrics());
        return passed ? 0 : 1;
    }

    // ===== 第 8 轮 P2-2：/fontaudit 严格字体校验 =====
    // 对每组 (font, weight, sampleText)：等待 document.fonts.load 完成，要求
    //   1) 返回 FontFace[] 非空；2) 每项 status === 'loaded'；3) 同参数 document.fonts.check === true。
    // 任一项失败 / 异常 / 超时 / 页面未就绪 → 非零退出码。
    static string EvalFontProbe(Func<string, Task<string>> eval, string script, int waitMs)
    {
        Task<string> t;
        try { t = eval(script); } catch { return null; }
        for (int waited = 0; waited < waitMs && !t.IsCompleted; waited += 30) Pump(30);
        if (!t.IsCompleted || t.IsFaulted || t.IsCanceled) return null;
        try { return t.Result; } catch { return null; }
    }

    static string JsonText(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        if (s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"') s = s.Substring(1, s.Length - 2);
        return s.Replace("\\\"", "\"").Replace("\\\\", "\\").Replace("\\n", " ").Replace("\\r", " ").Replace("\\t", " ");
    }

    static bool FontAuditPage(string page, Func<string, Task<string>> eval, string logPath)
    {
        const string arm = @"(function(){
  try{
    var probes=[
      ['sg','700 16px ""Space Grotesk""','LEOPARD 2A4'],
      ['arch','500 14px ""Archivo""','TANK GUN'],
      ['mono','400 14px ""IBM Plex Mono""','2275m 0123456789'],
      ['tech','400 14px ""Share Tech Mono""','SIDE A DIFF'],
      ['sc','400 14px ""IBM Plex Sans SC""','装甲穿深射程老练度']
    ];
    var P={done:false,ok:false,items:[],err:''};
    window.__fontAudit=P;
    var jobs=[];
    for(var i=0;i<probes.length;i++){
      (function(p,idx){
        jobs.push(document.fonts.load(p[1],p[2]).then(function(faces){
          var st=[],loaded=true,check=false;
          for(var k=0;k<faces.length;k++){ st.push(faces[k].status); if(faces[k].status!=='loaded') loaded=false; }
          try{ check=document.fonts.check(p[1],p[2]); }catch(e){ check=false; }
          var pass=(faces.length>0 && loaded && check===true);
          P.items[idx]=p[0]+' n='+faces.length+' st='+(st.join(',')||'-')+' check='+check+' ok='+pass;
          return pass;
        },function(e){
          P.items[idx]=p[0]+' LOAD-ERROR '+String(e).replace(/[""\\\r\n]/g,' ');
          return false;
        }));
      })(probes[i],i);
    }
    Promise.all(jobs).then(function(rs){
      var all=true; for(var j=0;j<rs.length;j++){ if(rs[j]!==true) all=false; }
      P.ok=all; P.done=true;
    },function(e){
      P.err=String(e).replace(/[""\\\r\n]/g,' '); P.ok=false; P.done=true;
    });
  }catch(e){ window.__fontAudit={done:true,ok:false,items:[],err:String(e)}; }
  return 1;
})()";
        string armed = EvalFontProbe(eval, arm, 15000);
        if (armed == null) { Log(logPath, page + " ARM-FAIL (script error / page busy)"); return false; }
        bool done = false;
        for (int i = 0; i < 300 && !done; i++)
        {
            string d = EvalFontProbe(eval, "(window.__fontAudit&&window.__fontAudit.done)?1:0", 2000);
            if (d == "1") { done = true; break; }
            Pump(100);
        }
        if (!done) { Log(logPath, page + " TIMEOUT waiting document.fonts.load"); return false; }
        string okFlag = EvalFontProbe(eval, "(window.__fontAudit&&window.__fontAudit.ok)?1:0", 2000);
        string items = JsonText(EvalFontProbe(eval, "(window.__fontAudit?window.__fontAudit.items.join(' || '):'')", 3000));
        string err = JsonText(EvalFontProbe(eval, "(window.__fontAudit&&window.__fontAudit.err)?window.__fontAudit.err:''", 2000));
        bool pass = okFlag == "1";
        Log(logPath, page + " ok=" + pass + " items=" + items + (string.IsNullOrEmpty(err) ? "" : " err=" + err));
        return pass;
    }

    static bool FontCheckOne(string logPath, string tag, Font f, string expected, Graphics g)
    {
        string fam = f == null ? "-" : f.FontFamily.Name;
        string gdi = EndfieldFonts.GdiFace(f);
        int w = 0, h = 0;
        if (g != null && f != null)
        {
            try { SizeF s = g.MeasureString("WARNerd 装甲 0123", f); w = (int)Math.Ceiling(s.Width); h = (int)Math.Ceiling(s.Height); }
            catch { w = h = -1; }
        }
        bool bad = fam.IndexOf("Microsoft Sans Serif", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   gdi.IndexOf("Microsoft Sans Serif", StringComparison.OrdinalIgnoreCase) >= 0;
        bool ok = f != null && !bad &&
                  string.Equals(fam, expected, StringComparison.OrdinalIgnoreCase) &&
                  gdi.IndexOf(expected, StringComparison.OrdinalIgnoreCase) >= 0;
        Log(logPath, tag + " family=" + fam + " gdi=" + gdi + " gdiplus=" + w + "x" + h +
            " expected=" + expected + " " + (ok ? "PASS" : "FAIL"));
        return ok;
    }

    static string Sha256Hex(byte[] data)
    {
        using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
        {
            byte[] h = sha.ComputeHash(data);
            StringBuilder sb = new StringBuilder(h.Length * 2);
            foreach (byte b in h) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }
    }

    static List<object> DeckPayloadCards(Dictionary<string, object> deck)
    {
        List<object> cards = new List<object>();
        if (deck == null || !deck.ContainsKey("cards")) return cards;
        foreach (object o in (System.Collections.IList)deck["cards"])
        {
            Dictionary<string, object> c = o as Dictionary<string, object>;
            if (c == null) continue;
            Dictionary<string, object> x = new Dictionary<string, object>();
            x["slot"] = c.ContainsKey("cat") ? c["cat"] : (c.ContainsKey("slot") ? c["slot"] : "");
            x["unitId"] = c.ContainsKey("unitId") ? c["unitId"] : "";
            x["unit"] = c.ContainsKey("unitName") ? c["unitName"] : (c.ContainsKey("unit") ? c["unit"] : "");
            x["vet"] = c.ContainsKey("vet") ? c["vet"] : 0;
            x["transportId"] = c.ContainsKey("transportId") ? c["transportId"] : null;
            x["transport"] = c.ContainsKey("transportName") ? c["transportName"] : (c.ContainsKey("transport") ? c["transport"] : null);
            x["unitPrice"] = c.ContainsKey("unitPrice") ? c["unitPrice"] : 0;
            x["transportPrice"] = c.ContainsKey("transportPrice") ? c["transportPrice"] : 0;
            cards.Add(x);
        }
        return cards;
    }

    static Dictionary<string, object> DeckPayloadWithCards(Dictionary<string, object> deck, string name, int count)
    {
        List<object> src = DeckPayloadCards(deck);
        List<object> cards = new List<object>();
        for (int i = 0; i < count && src.Count > 0; i++)
        {
            Dictionary<string, object> c = src[i % src.Count] as Dictionary<string, object>;
            Dictionary<string, object> x = new Dictionary<string, object>();
            foreach (KeyValuePair<string, object> kv in c) x[kv.Key] = kv.Value;
            cards.Add(x);
        }
        Dictionary<string, object> payload = new Dictionary<string, object>();
        payload["name"] = name;
        payload["division"] = deck["divId"];
        payload["divisionName"] = deck.ContainsKey("divZh") ? deck["divZh"] : "";
        payload["cards"] = cards;
        return payload;
    }

    static List<object> DecPayloadCards(Dictionary<string, object> dec)
    {
        List<object> cards = new List<object>();
        if (dec == null || !dec.ContainsKey("cards")) return cards;
        foreach (object o in (System.Collections.IList)dec["cards"])
        {
            Dictionary<string, object> c = o as Dictionary<string, object>;
            if (c == null) continue;
            Dictionary<string, object> x = new Dictionary<string, object>();
            x["slot"] = c.ContainsKey("cat") ? c["cat"] : "";
            x["unitId"] = c.ContainsKey("unitId") ? c["unitId"] : "";
            x["unit"] = c.ContainsKey("unitName") ? c["unitName"] : "";
            x["vet"] = c.ContainsKey("vet") ? c["vet"] : 0;
            x["transportId"] = c.ContainsKey("transportId") ? c["transportId"] : null;
            x["transport"] = c.ContainsKey("transportName") ? c["transportName"] : null;
            x["unitPrice"] = c.ContainsKey("unitPrice") ? c["unitPrice"] : 0;
            x["transportPrice"] = c.ContainsKey("transportPrice") ? c["transportPrice"] : 0;
            cards.Add(x);
        }
        return cards;
    }

    static string BuildBadDeckJson(System.Web.Script.Serialization.JavaScriptSerializer js, Dictionary<string, object> deck, string divId)
    {
        Dictionary<string, object> root = new Dictionary<string, object>();
        root["schema"] = 1;
        root["name"] = "__deckwebaudit_bad";
        root["division"] = divId;
        root["divisionName"] = "";
        root["updatedAt"] = "2026-12-09 00:00:00";
        List<object> src = DeckPayloadCards(deck);
        List<object> cards = new List<object>();
        Dictionary<string, object> first = src.Count > 0 ? src[0] as Dictionary<string, object> : null;
        for (int i = 0; i < 30 && first != null; i++)
        {
            Dictionary<string, object> c = new Dictionary<string, object>();
            foreach (KeyValuePair<string, object> kv in first) c[kv.Key] = kv.Value;
            c["transport"] = "__NO_SUCH_TRANSPORT__";
            cards.Add(c);
        }
        root["cards"] = cards;
        return js.Serialize(root);
    }

    static Dictionary<string, object> BuildDraft(Dictionary<string, object> deck, string divId, string name, int take,
        System.Web.Script.Serialization.JavaScriptSerializer js)
    {
        Dictionary<string, object> draft = new Dictionary<string, object>();
        List<object> payloadCards = DeckPayloadCards(deck);
        List<object> picked = new List<object>();
        for (int i = 0; i < payloadCards.Count && picked.Count < take; i++) picked.Add(payloadCards[i]);
        List<object> jsCards = new List<object>();
        foreach (object o in picked)
        {
            Dictionary<string, object> c = o as Dictionary<string, object>;
            if (c == null) continue;
            Dictionary<string, object> x = new Dictionary<string, object>();
            x["uid"] = "audit_" + jsCards.Count;
            x["cat"] = c["slot"];
            x["unitId"] = c["unitId"];
            x["unitName"] = c["unit"];
            x["vet"] = c["vet"];
            x["transportId"] = c["transportId"];
            x["transportName"] = c["transport"];
            x["qty"] = 1;
            x["unitPrice"] = c["unitPrice"];
            x["transportPrice"] = c["transportPrice"];
            jsCards.Add(x);
        }
        Dictionary<string, object> payload = new Dictionary<string, object>();
        payload["name"] = name;
        payload["division"] = divId;
        payload["divisionName"] = "";
        payload["cards"] = picked;
        draft["view"] = "studio";
        draft["studioTab"] = "edit";
        draft["deckId"] = null;
        draft["deckPath"] = null;
        draft["deckName"] = name;
        draft["divId"] = divId;
        draft["dirty"] = true;
        draft["cards"] = jsCards;
        // Real frontend payload: serialized is a JSON object, not a string.
        draft["serialized"] = payload;
        return draft;
    }

    static Dictionary<string, object> MakeDirtyMsg(Dictionary<string, object> draft, bool dirty, string name, string divId, int count)
    {
        Dictionary<string, object> msg = new Dictionary<string, object>();
        msg["type"] = "dirtyChanged";
        msg["dirty"] = dirty;
        msg["view"] = "studio";
        msg["studioTab"] = "edit";
        msg["deckName"] = name;
        msg["divId"] = divId;
        msg["cardCount"] = count;
        msg["draft"] = draft;
        return msg;
    }

    static void Log(string path, string msg)
    {
        try { File.AppendAllText(path, DateTime.Now.ToString("HH:mm:ss.fff") + " " + msg + "\r\n"); }
        catch { }
    }

    static void Pump(int ms)
    {
        DateTime end = DateTime.Now.AddMilliseconds(ms);
        while (DateTime.Now < end)
        {
            Application.DoEvents();
            Thread.Sleep(30);
        }
    }

    internal static void Shot(Form f, string path)
    {
        Shot(f, path, null, Rectangle.Empty);
    }

    static void Shot(Form f, string path, byte[] overlay, Rectangle bounds)
    {
        using (Bitmap bmp = new Bitmap(f.Width, f.Height))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                IntPtr hdc = g.GetHdc();
                PrintWindow(f.Handle, hdc, 0);
                g.ReleaseHdc(hdc);
                if (overlay != null && !bounds.IsEmpty) {
                    using (MemoryStream stream = new MemoryStream(overlay))
                    using (Image img = Image.FromStream(stream)) g.DrawImage(img, bounds);
                }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            bmp.Save(path, ImageFormat.Png);
        }
    }

    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr hWnd);

    /// <summary>诊断/截图窗口：离屏显示，不进任务栏，结束后把前台还给原窗口。</summary>
    static void ShowHeadless(Form f)
    {
        IntPtr prev = GetForegroundWindow();
        f.ShowInTaskbar = false;
        f.StartPosition = FormStartPosition.Manual;
        f.Location = new Point(-20000, -20000);
        f.Show();
        if (prev != IntPtr.Zero) SetForegroundWindow(prev);
    }
}

public partial class AppForm : Form
{
    Endfield.SurfacePanel topbar;
    Endfield.SurfacePanel status;
    Endfield.SurfacePanel host;
    Label lblBrand, lblCrumb, lblTag, lblStatus, lblRight;
    Endfield.ChipButton chipVersion, btnCN, btnEN;
    Endfield.ChipButton setYellow, setCyan, setSquare, setRound, setBriefing, setHardcore;
    Endfield.RoundButton btnBack, btnVersions, btnGear, btnToggleSidebar;
    ToolTip topTip;
    Panel settings;
    HomePage home;
    VersionPage versions;
    UnitComparePage comparePage;
    Page current;
    bool versionInitialized;
    public static bool SuppressCloseGuard;
    int pendingHomeEntry = -1;
    int lastHomeEntry;
    Control pageFocusBeforeSettings;

    public AppForm()
    {
        Text = "WARNerd";
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1280, 800);
        MinimumSize = new Size(1120, 720);
        DoubleBuffered = true;
        Font = Endfield.FBase;
        BackColor = Endfield.BgBase;
        KeyPreview = true;

        host = new Endfield.SurfacePanel();
        host.Dock = DockStyle.Fill;
        host.Bordered = false;
        Controls.Add(host);

        BuildTopBar();
        BuildStatus();

        HomeBackgroundStore.Initialize();
        HomeUiMode.Initialize();
        string newest = NewestCache();
        if (newest != null) AppState.CurrentVersion = newest;

        home = new HomePage(this);
        versions = new VersionPage(this);
        host.Controls.Add(home);
        host.Controls.Add(versions);
        host.Controls.Add(new UnitPage(this));
        host.Controls.Add(new DeckPage(this));
        host.Controls.Add(new PatchPage(this));
        host.Controls.Add(new OtherPage(this));
        foreach (Control c in host.Controls) c.Visible = false;

        BuildSettings();
        Resize += delegate { LayoutChrome(); };
        FormClosing += OnCloseGuard;

        if (newest != null) SetVersionForInit(newest);
        else { chipVersion.Text = "未选择版本"; LayoutChrome(); }

        ShowHome();
        ApplyTheme();
        Toast("WARNerd：快照库 / 单位详情 / 组卡 / 版本改动已接入。");
    }

    // ================= 顶层框架 =================

    void BuildTopBar()
    {
        topbar = new Endfield.SurfacePanel();
        topbar.Dock = DockStyle.Top;
        topbar.Height = 58;
        topbar.Bordered = false;
        topbar.Paint += delegate(object s, PaintEventArgs e)
        {
            using (var p = new Pen(Endfield.Line1)) e.Graphics.DrawLine(p, 0, topbar.Height - 1, topbar.Width, topbar.Height - 1);
        };
        Controls.Add(topbar);

        lblBrand = new Label();
        lblBrand.AutoSize = true;
        lblBrand.BackColor = Color.Transparent;
        lblBrand.ForeColor = Endfield.Txt;
        lblBrand.Font = Endfield.FBrand;
        lblBrand.Text = "WARNerd";
        lblBrand.UseMnemonic = false;
        topbar.Controls.Add(lblBrand);

        lblTag = new Label();
        lblTag.AutoSize = true;
        lblTag.BackColor = Color.Transparent;
        lblTag.ForeColor = Endfield.Txt2;
        lblTag.Font = Endfield.FSmall;
        lblTag.Text = "跨越边境 直至前线";
        lblTag.UseMnemonic = false;
        topbar.Controls.Add(lblTag);

        lblCrumb = new Label();
        lblCrumb.AutoSize = true;
        lblCrumb.BackColor = Color.Transparent;
        lblCrumb.ForeColor = Endfield.Txt2;
        lblCrumb.Font = Endfield.FSmall;
        lblCrumb.Text = "";
        lblCrumb.UseMnemonic = false;
        topbar.Controls.Add(lblCrumb);

        btnBack = MakeTopButton("← 主页", 76);
        btnBack.Font = Endfield.FTopCjk;
        btnBack.Click += delegate {
#if DPI_CANDIDATE
            if (current == preferences) { RequestSettingsBack(); return; }
#endif
            ShowHome();
        };

        btnVersions = MakeTopButton("版本管理", 92);
        btnVersions.Font = Endfield.FTopCjk;
        btnVersions.Click += delegate { ShowVersions(); };

        btnGear = MakeTopButton("⚙", 30);
        btnGear.Font = Endfield.FTopIcon;
        btnGear.Click += delegate { ToggleSettings(); };

        topTip = new ToolTip();
        btnToggleSidebar = MakeTopButton("", 30);
        btnToggleSidebar.Tag = "«";
        btnToggleSidebar.Visible = false;
        btnToggleSidebar.OverlayPaint += PaintSidebarToggleIcon;
        btnToggleSidebar.Click += delegate
        {
            UnitPage up = FindPage(typeof(UnitPage)) as UnitPage;
            if (up == null || !object.ReferenceEquals(current, up)) return;
            up.ToggleSidebar();
            RefreshSidebarButton();
            LayoutChrome();
        };

        btnCN = new Endfield.ChipButton();
        btnCN.Text = "CN";
        btnCN.Bounds = new Rectangle(0, 0, 40, 30);
        btnCN.Font = Endfield.FTopLatin;
        btnCN.Click += delegate { SetLanguagePublic(false); };
        btnCN.SetOn(true);
        topbar.Controls.Add(btnCN);

        btnEN = new Endfield.ChipButton();
        btnEN.Text = "EN";
        btnEN.Bounds = new Rectangle(0, 0, 40, 30);
        btnEN.Font = Endfield.FTopLatin;
        btnEN.Click += delegate { SetLanguagePublic(true); };
        topbar.Controls.Add(btnEN);

        chipVersion = new Endfield.ChipButton();
        chipVersion.Height = 30;
        chipVersion.Text = "未选择版本";
        chipVersion.Font = Endfield.FTopCjk;
        chipVersion.Click += delegate { ShowVersions(); };
        topbar.Controls.Add(chipVersion);
    }

    Endfield.RoundButton MakeTopButton(string text, int w)
    {
        var b = new Endfield.RoundButton();
        b.Text = text;
        b.Width = w;
        b.Height = 30;
        b.UseMnemonic = false;
        Endfield.StyleButton(b, false);
        topbar.Controls.Add(b);
        return b;
    }

    void BuildStatus()
    {
        status = new Endfield.SurfacePanel();
        status.Dock = DockStyle.Bottom;
        status.Height = 26;
        status.Bordered = false;
        status.Paint += delegate(object s, PaintEventArgs e)
        {
            using (var p = new Pen(Endfield.Line1)) e.Graphics.DrawLine(p, 0, 0, status.Width, 0);
        };
        Controls.Add(status);

        lblStatus = new Label();
        lblStatus.AutoSize = false;
        lblStatus.BackColor = Color.Transparent;
        lblStatus.ForeColor = Endfield.Txt2;
        lblStatus.Font = Endfield.FSmall;
        lblStatus.Text = "";
        lblStatus.UseMnemonic = false;
        status.Controls.Add(lblStatus);

        lblRight = new Label();
        lblRight.AutoSize = false;
        lblRight.BackColor = Color.Transparent;
        lblRight.ForeColor = Endfield.Txt2;
        lblRight.Font = Endfield.FSmall;
        lblRight.TextAlign = ContentAlignment.MiddleRight;
        lblRight.Text = "WARNerd · 快照库已接入";
        lblRight.UseMnemonic = false;
        status.Controls.Add(lblRight);
    }

    void BuildSettings()
    {
        settings = new Panel();
        settings.Size = new Size(300, 232);
        settings.BackColor = Endfield.BgOverlay;
        settings.Visible = false;
        settings.Paint += delegate(object s, PaintEventArgs e)
        {
            Endfield.StrokeRect(e.Graphics, settings.ClientRectangle, Endfield.Line2);
        };
        Controls.Add(settings);

        Label l1 = SettingLabel("配色", 16, 14);
        settings.Controls.Add(l1);
        var c1 = SettingChip("谷地黄", 74, 10, delegate { Endfield.SetPalette(false); ThemePreference.Save(); ApplyTheme(); });
        var c2 = SettingChip("武陵青", 156, 10, delegate { Endfield.SetPalette(true); ThemePreference.Save(); ApplyTheme(); });
        setYellow = c1; setCyan = c2;
        settings.Controls.Add(c1); settings.Controls.Add(c2);
        c1.SetOn(!Endfield.Wuling); c2.SetOn(Endfield.Wuling);

        Label l2 = SettingLabel("圆角", 16, 52);
        settings.Controls.Add(l2);
        var c3 = SettingChip("直角", 74, 48, delegate { Endfield.SetRound(false); ThemePreference.Save(); ApplyTheme(); });
        var c4 = SettingChip("圆角", 156, 48, delegate { Endfield.SetRound(true); ThemePreference.Save(); ApplyTheme(); });
        setSquare = c3; setRound = c4;
        settings.Controls.Add(c3); settings.Controls.Add(c4);
        c3.SetOn(Endfield.Radius <= 0);
        c4.SetOn(Endfield.Radius > 0);

        Label l3 = SettingLabel("首页", 16, 92);
        settings.Controls.Add(l3);
        var c5 = SettingChip("简报", 74, 88, delegate { SetHomeLayout(HomeLayout.Briefing); });
        var c6 = SettingChip("硬核", 156, 88, delegate { SetHomeLayout(HomeLayout.Hardcore); });
        setBriefing = c5; setHardcore = c6;
        settings.Controls.Add(c5); settings.Controls.Add(c6);
        c5.SetOn(HomeUiMode.Layout == HomeLayout.Briefing);
        c6.SetOn(HomeUiMode.Layout == HomeLayout.Hardcore);

        Button bHome = new Button();
        bHome.Text = "主页背景…";
        bHome.UseMnemonic = false;
        bHome.Tag = "normal";
        Endfield.StyleButton(bHome, false);
        bHome.Bounds = new Rectangle(16, 128, 268, 30);
        bHome.Click += delegate
        {
            Page beforePage = current;
            settings.Visible = false;
            using (HomeBackgroundForm f = new HomeBackgroundForm(home))
            {
                if (f.ShowDialog(this) == DialogResult.OK && home != null) home.Invalidate(true);
            }
            SettingsClosed(beforePage);
        };
        settings.Controls.Add(bHome);

        Label note = new Label();
        note.AutoSize = false;
        note.Bounds = new Rectangle(16, 168, 268, 52);
        note.BackColor = Endfield.BgOverlay;
        note.ForeColor = Endfield.Txt2;
        note.Font = Endfield.FSmall;
        note.Text = "简报为默认首页；硬核保留四卡。背景与遮罩只作用于主页。";
        note.UseMnemonic = false;
        settings.Controls.Add(note);
    }

    void SetHomeLayout(HomeLayout layout)
    {
        if (current == home && home != null)
        {
            lastHomeEntry = home.ActiveEntry;
            pendingHomeEntry = home.ActiveEntry;
        }
        HomeUiMode.SetLayout(layout);
        if (home != null) home.SetLayout();
        ApplyHomeChrome();
        LayoutChrome();
        if (setBriefing != null) setBriefing.SetOn(layout == HomeLayout.Briefing);
        if (setHardcore != null) setHardcore.SetOn(layout == HomeLayout.Hardcore);
    }

    Label SettingLabel(string text, int x, int y)
    {
        Label l = new Label();
        l.AutoSize = true;
        l.Location = new Point(x, y + 6);
        l.BackColor = Endfield.BgOverlay;
        l.ForeColor = Endfield.Txt;
        l.Font = Endfield.FBase;
        l.Text = text;
        l.UseMnemonic = false;
        return l;
    }

    Endfield.ChipButton SettingChip(string text, int x, int y, EventHandler h)
    {
        var c = new Endfield.ChipButton();
        c.Text = text;
        c.Bounds = new Rectangle(x, y, 74, 28);
        c.UseMnemonic = false;
        c.Click += h;
        return c;
    }

    void SetLang(bool en)
    {
        btnCN.SetOn(!en);
        btnEN.SetOn(en);
        lblTag.Text = en ? "Over the Frontier, Into the Front" : "跨越边境 直至前线";
        if (btnBack != null) { btnBack.Text = en ? "← HOME" : "← 主页"; btnBack.Font = en ? Endfield.FTopLatin : Endfield.FTopCjk; }
        if (btnVersions != null) { btnVersions.Text = en ? "VERSIONS" : "版本管理"; btnVersions.Font = en ? Endfield.FTopLatin : Endfield.FTopCjk; }
        if (lblTag != null) lblTag.Font = en ? Endfield.FTopLatinRegular : Endfield.FTopCjkRegular;
        if (lblCrumb != null) lblCrumb.Font = en ? Endfield.FTopLatinRegular : Endfield.FTopCjkRegular;
        if (chipVersion != null) chipVersion.Font = en ? Endfield.FTopLatin : Endfield.FTopCjk;
        if (current == versions) lblCrumb.Text = en ? " / VERSIONS" : " / 版本管理";
        Page upPage = FindPage(typeof(UnitPage));
        if (current == upPage) lblCrumb.Text = en ? " / UNIT DETAILS" : " / 单位详情";
        AppState.DetailEnglish = en;
        var patch = FindPage(typeof(PatchPage)) as PatchPage;
        if (current == patch) lblCrumb.Text = en ? " / PATCH NOTES" : " / 版本改动";
        if (patch != null) patch.SyncAppearance();
        Page up = FindPage(typeof(UnitPage));
        if (up != null) ((UnitPage)up).SetEnglish(en);
        if (comparePage != null) comparePage.SetEnglish(en);
        Page deckPage = FindPage(typeof(DeckPage));
        if (deckPage != null) ((DeckPage)deckPage).SetLang(en);
        if (current == deckPage) lblCrumb.Text = en ? " / DECK STUDIO" : " / 师团组卡";
        if (current == comparePage) lblCrumb.Text = en ? " / UNIT COMPARE" : " / 单位对比";
        if (home != null) home.RefreshLanguage();
        if (versions != null) versions.RefreshLanguage();
        BroadcastSettingsLanguage(en);
        RefreshMeta();
        RefreshSidebarButton();
        LayoutChrome();
        Toast(en ? "首页、版本管理与详情页已切换英文；其他区域翻译另议。" : "当前为中文界面。");
    }

    // 双模式统一：DPI 模式由 SettingsHost.cs 实现并广播 settings.language 事件；
    // 标准模式不编译 SettingsHost.cs，未实现的 partial 方法调用由编译器安全移除。
    partial void BroadcastSettingsLanguage(bool en);

    public void SetLanguageForTest(bool en)
    {
        SetLang(en);
    }

    /// <summary>PREVIEW3-01 截图/专项自测用：一次性切换配色、圆角、主页布局并完成全量应用。</summary>
    public void Preview3ApplyThemeForTest(bool wuling, bool round, bool hardcore)
    {
        Endfield.SetPalette(wuling);
        Endfield.SetRound(round);
        HomeUiMode.SetLayout(hardcore ? HomeLayout.Hardcore : HomeLayout.Briefing);
        if (home != null) home.SetLayout();
        ApplyHomeChrome();
        ApplyTheme();
        LayoutChrome();
        Invalidate(true);
    }

    public bool Preview3LegacyPanelVisibleForTest { get { return settings != null && settings.Visible; } }

    /// <summary>PREVIEW3-01 持久化自测：标准版走旧设置面板真实点击；DPI 版正常路径为 WebView2 设置页，这里直接写盘并全量应用。</summary>
    public void Preview3ApplyLegacyRound(bool round)
    {
#if DPI_CANDIDATE
        Endfield.SetRound(round);
        ThemePreference.Save();
        ApplyTheme();
#else
        if (settings != null && !settings.Visible) OpenSettings();
        if (settings != null && settings.Visible)
        {
            Endfield.ChipButton target = round ? setRound : setSquare;
            if (target != null) target.PerformClick();
        }
        else { Endfield.SetRound(round); ThemePreference.Save(); ApplyTheme(); }
#endif
    }

    public string Preview3ChromeStateForTest()
    {
        StringBuilder sb = new StringBuilder();
        Button[] top = new Button[] { btnBack, btnVersions, btnGear, btnToggleSidebar, btnCN, btnEN, chipVersion };
        foreach (Button b in top)
            sb.Append(b == null ? "null" : (b.GetType().Name + (b.Region == null ? ":noRegion" : ":REGION!"))).Append(' ');
        sb.Append("radius=").Append(Endfield.Radius);
        sb.Append(" legacySquareOn=").Append(setSquare != null && setSquare.On);
        sb.Append(" legacyRoundOn=").Append(setRound != null && setRound.On);
        sb.Append(" panelVisible=").Append(settings != null && settings.Visible);
        sb.Append(" chipOn=").Append((btnCN != null && btnCN.On) + "/" + (btnEN != null && btnEN.On));
        return sb.ToString();
    }

    public void SetPaletteForShot(bool wuling)
    {
        Endfield.SetPalette(wuling);
        ApplyTheme();
    }

    void ApplyTheme()
    {
        var patch = FindPage(typeof(PatchPage)) as PatchPage; if (patch != null) patch.SyncAppearance();
        Endfield.StyleButton(btnBack, false);
        Endfield.StyleButton(btnVersions, false);
        Endfield.StyleButton(btnGear, false);
        Endfield.StyleButton(btnToggleSidebar, false);
        btnBack.Invalidate();
        btnVersions.Invalidate();
        btnGear.Invalidate();
        btnToggleSidebar.Invalidate();
        chipVersion.Apply();
        btnCN.Apply();
        btnEN.Apply();
        if (home != null) home.RefreshTheme();
        Page unitPage = FindPage(typeof(UnitPage));
        if (unitPage != null) ((UnitPage)unitPage).SetTheme(Endfield.Wuling);
        if (comparePage != null) comparePage.SetTheme(Endfield.Wuling);
        Page deckPage = FindPage(typeof(DeckPage));
        if (deckPage != null) ((DeckPage)deckPage).SetTheme(Endfield.Wuling);
        if (setYellow != null) { setYellow.SetOn(!Endfield.Wuling); setCyan.SetOn(Endfield.Wuling); }
        if (setSquare != null) { setSquare.SetOn(Endfield.Radius <= 0); setRound.SetOn(Endfield.Radius > 0); }
        RestyleButtons(host);
        RestyleButtons(this);
        bool topEn = AppState.DetailEnglish;
        if (btnBack != null) btnBack.Font = topEn ? Endfield.FTopLatin : Endfield.FTopCjk;
        if (btnVersions != null) btnVersions.Font = topEn ? Endfield.FTopLatin : Endfield.FTopCjk;
        if (btnGear != null) btnGear.Font = Endfield.FTopIcon;
        if (btnCN != null) btnCN.Font = Endfield.FTopLatin;
        if (btnEN != null) btnEN.Font = Endfield.FTopLatin;
        if (chipVersion != null) chipVersion.Font = topEn ? Endfield.FTopLatin : Endfield.FTopCjk;
        if (lblTag != null) lblTag.Font = topEn ? Endfield.FTopLatinRegular : Endfield.FTopCjkRegular;
        if (lblCrumb != null) lblCrumb.Font = topEn ? Endfield.FTopLatinRegular : Endfield.FTopCjkRegular;
        Invalidate(true);
    }

    static void RestyleButtons(Control parent)
    {
        if (parent == null) return;
        foreach (Control c in parent.Controls)
        {
            Button b = c as Button;
            if (b != null)
            {
                bool selfPainted = b is Endfield.ChipButton || b is Endfield.RoundButton;
                if (selfPainted)
                {
                    // 自绘圆角按钮不用 Region 硬裁剪：若历史状态残留 Region 则清除后重绘。
                    if (b.Region != null)
                    {
                        Region old = b.Region;
                        try { b.Region = null; old.Dispose(); } catch { }
                    }
                    b.Invalidate();
                }
                else
                {
                    Endfield.StyleButton(b, b.Tag != null && b.Tag.ToString() == "primary");
                    Endfield.RoundControl(b);
                }
            }
            if (c.HasChildren) RestyleButtons(c);
        }
    }

    void LayoutChrome()
    {
        if (topbar == null) return;
#if DPI_CANDIDATE
        LayoutDpiChrome();
#else
        int pad = 18, h = 30, y = (topbar.Height - h) / 2;
        int right = topbar.ClientSize.Width - pad;

        btnEN.SetBounds(right - 40, y, 40, h); right -= 46;
        btnCN.SetBounds(right - 40, y, 40, h); right -= 48;
        btnGear.SetBounds(right - 30, y, 30, h); right -= 38;
        btnVersions.SetBounds(right - 92, y, 92, h); right -= 102;

        int cw = TextRenderer.MeasureText(chipVersion.Text, chipVersion.Font).Width + 26;
        if (cw < 170) cw = 170;
        if (cw > 300) cw = 300;
        chipVersion.SetBounds(right - cw, y, cw, h);
        right -= cw + 12;

        btnBack.SetBounds(pad, y, 76, h);
        int bx = btnBack.Visible ? pad + 76 + 12 : pad;
        lblBrand.Location = new Point(bx, 8);
        lblCrumb.Location = new Point(bx + lblBrand.Width + 14, 14);
        if (btnToggleSidebar != null) btnToggleSidebar.SetBounds(lblCrumb.Right + 10, y, 30, h);
        lblTag.Location = new Point(bx, 34);

        if (status != null)
        {
            lblStatus.SetBounds(16, 4, status.ClientSize.Width - 280, 18);
            lblRight.SetBounds(status.ClientSize.Width - 260, 4, 244, 18);
        }
        if (settings != null)
            settings.Location = new Point(ClientSize.Width - settings.Width - 18, (topbar != null && topbar.Visible ? topbar.Height : 0) + 8);
#endif
    }

    public void RefreshSidebarChrome()
    {
        RefreshSidebarButton();
        LayoutChrome();
    }

    void PaintSidebarToggleIcon(object sender, PaintEventArgs e)
    {
        Button b = sender as Button;
        if (b == null) return;
        UnitPage up = FindPage(typeof(UnitPage)) as UnitPage;
        bool collapsed = up != null && up.SidebarCollapsed;
        Graphics g = e.Graphics;
        int w = 15, h = 11;
        int x = (b.ClientSize.Width - (w + 1)) / 2;
        int y = (b.ClientSize.Height - (h + 1)) / 2;
        int split = x + 5;
        if (!collapsed)
        {
            using (SolidBrush fill = new SolidBrush(Endfield.Accent))
                g.FillRectangle(fill, x + 1, y + 1, 4, h - 1);
        }
        using (Pen pen = new Pen(Endfield.Txt, 1f))
        {
            g.DrawRectangle(pen, x, y, w, h);
            g.DrawLine(pen, split, y, split, y + h);
        }
    }

    void RefreshSidebarButton()
    {
        if (btnToggleSidebar == null) return;
        UnitPage up = FindPage(typeof(UnitPage)) as UnitPage;
        bool show = up != null && object.ReferenceEquals(current, up);
        btnToggleSidebar.Visible = show;
        if (!show) return;
        bool collapsed = up.SidebarCollapsed;
        btnToggleSidebar.Text = "";
        btnToggleSidebar.Tag = collapsed ? "»" : "«";
        string tip = collapsed
            ? (AppState.DetailEnglish ? "Show unit roster" : "展开单位列表")
            : (AppState.DetailEnglish ? "Hide unit roster" : "收起单位列表");
        btnToggleSidebar.AccessibleName = tip;
        if (topTip != null) topTip.SetToolTip(btnToggleSidebar, tip);
        btnToggleSidebar.Invalidate();
    }

    // ================= 导航 =================

    public void ShowHome()
    {
        int entry = lastHomeEntry;
        ShowPage(home);
        lblCrumb.Text = "";
        RefreshSidebarButton();
        LayoutChrome();
        RestoreHomeEntry(entry);
    }

    void RestoreHomeEntry(int entry)
    {
        if (home == null) return;
        if (entry < 0) entry = 0;
        lastHomeEntry = entry;
        home.FocusEntry(entry);
        try
        {
            if (IsHandleCreated)
                BeginInvoke(new MethodInvoker(delegate
                {
                    if (current == home && home.Visible) home.FocusEntry(entry);
                }));
        }
        catch { }
    }

    static bool FocusPageChild(Page page, Control control)
    {
        return control != null && page.Contains(control) && control.CanFocus && control.Focus();
    }

    void SettingsClosed(Page page)
    {
        int entry = pendingHomeEntry;
        Control originalFocus = pageFocusBeforeSettings;
        pendingHomeEntry = -1;
        pageFocusBeforeSettings = null;
        if (page == null || current != page || !page.Visible) return;
        if (page == home)
            RestoreHomeEntry(entry < 0 ? home.ActiveEntry : entry);
        else if (!FocusPageChild(page, originalFocus) && !FocusPageChild(page, page.PreferredFocus))
            page.Focus();
    }

    public void OpenSettings()
    {
#if DPI_CANDIDATE
        if (!legacySettings) { ShowPreferences(); return; }
#endif
        if (settings == null || settings.Visible) return;
        pendingHomeEntry = current == home && home != null ? home.ActiveEntry : -1;
        pageFocusBeforeSettings = current == null || current == home ? null : current.LastFocusedChild;
        settings.Visible = true;
        settings.BringToFront();
        ApplyHomeChrome();
    }

    public void ToggleSettings()
    {
#if DPI_CANDIDATE
        if (preferences != null && current == preferences) { RequestSettingsBack(); return; }
#endif
        if (settings == null) return;
        if (settings.Visible)
        {
            Page page = current;
            settings.Visible = false;
            SettingsClosed(page);
            return;
        }
        OpenSettings();
    }

    public void SetLanguagePublic(bool en)
    {
        SetLang(en);
#if DPI_CANDIDATE
        if (!dpiReady) return;
        try {
            // Only persist the language. Do not commit a fullscreen trial or settings draft.
            WindowSnapshot saved=File.Exists(DisplayPath)
                ? codec.Deserialize<WindowSnapshot>(File.ReadAllText(DisplayPath))
                : (displayTrial!=null?displayTrial.original:SnapshotWindow());
            saved.english=en;
            SaveDisplay(saved);
        } catch(Exception ex) { Toast(ex.Message); }
#endif
    }

    void ApplyHomeChrome()
    {
        bool full = object.ReferenceEquals(current, home) && HomeUiMode.Layout == HomeLayout.Briefing;
        if (topbar != null) topbar.Visible = !full;
        if (status != null) status.Visible = !full;
        if (settings != null && settings.Visible) settings.BringToFront();
    }

    public void SeedDeckForShot()
    {
        Page p = FindPage(typeof(DeckPage));
        if (p != null) ((DeckPage)p).SeedDemoForShot();
    }

    public void ShowVersions()
    {
        versions.Reload();
        ShowPage(versions);
        lblCrumb.Text = AppState.DetailEnglish ? " / VERSIONS" : " / 版本管理";
        RefreshSidebarButton();
        LayoutChrome();
    }

    public UnitComparePage ComparePageForTest { get { return comparePage; } }

    public UnitPage UnitPageForTest { get { return (UnitPage)FindPage(typeof(UnitPage)); } }
    public bool SidebarToggleVisibleForTest { get { return btnToggleSidebar != null && btnToggleSidebar.Visible; } }
    public string SidebarToggleTextForTest { get { return btnToggleSidebar == null ? "" : Convert.ToString(btnToggleSidebar.Tag ?? btnToggleSidebar.Text ?? ""); } }
    public Page CurrentPageForTest { get { return current; } }
    public HomePage HomePageForTest { get { return home; } }
    public VersionPage VersionPageForTest { get { return versions; } }

    public DeckPage DeckPageForTest { get { return (DeckPage)FindPage(typeof(DeckPage)); } }
    public PatchPage PatchPageForTest { get { return FindPage(typeof(PatchPage)) as PatchPage; } }

    void OnCloseGuard(object sender, FormClosingEventArgs e)
    {
        if (SuppressCloseGuard) return;
        Page dp = FindPage(typeof(DeckPage));
        if (dp != null && !((DeckPage)dp).ConfirmVersionChange()) e.Cancel = true;
    }

    public void ShowUnitDetail(string unitId)
    {
        ShowSection(0);
        UnitPage up = FindPage(typeof(UnitPage)) as UnitPage;
        if (up != null && !string.IsNullOrEmpty(unitId))
        {
            if (!unitId.StartsWith("Unit_", StringComparison.Ordinal)) unitId = "Unit_" + unitId;
            up.DebugSelectUnit(unitId);
        }
    }

    public void ShowCompare(string unitId)
    {
        if (comparePage == null)
        {
            comparePage = new UnitComparePage();
            comparePage.BackRequested += delegate { ShowSection(0); };
            comparePage.Visible = false;
            host.Controls.Add(comparePage);
        }
        comparePage.SetContext(AppState.CurrentVersion, unitId);
        ShowPage(comparePage);
        lblCrumb.Text = AppState.DetailEnglish ? " / UNIT COMPARE" : " / 单位对比";
        RefreshSidebarButton();
        LayoutChrome();
    }

    public bool ShowPatchCompare(string versionA, string versionB)
    {
        PatchPage patch = FindPage(typeof(PatchPage)) as PatchPage;
        if (patch == null) return false;
        if (!patch.SelectVersionPair(versionA, versionB)) return false;
        ShowPage(patch);
        lblCrumb.Text = AppState.DetailEnglish ? " / PATCH NOTES" : " / 版本改动";
        RefreshSidebarButton();
        LayoutChrome();
        Toast(AppState.DetailEnglish
            ? "Preselected patch comparison: " + patch.SelectedOldForTest + " → " + patch.SelectedNewForTest
            : "已预选版本对比：" + patch.SelectedOldForTest + " → " + patch.SelectedNewForTest);
        return true;
    }

    public void ShowSection(int index)
    {
        Page p = null;
        string crumb = "";
        if (index == 0) { p = FindPage(typeof(UnitPage)); crumb = AppState.DetailEnglish ? " / UNIT DETAILS" : " / 单位详情"; }
        else if (index == 1) { p = FindPage(typeof(DeckPage)); crumb = " / 师团组卡"; }
        else if (index == 2) { p = FindPage(typeof(PatchPage)); if (p != null) ((PatchPage)p).ReloadVersions(); crumb = AppState.DetailEnglish ? " / PATCH NOTES" : " / 版本改动"; }
        else { p = FindPage(typeof(OtherPage)); crumb = " / 其他"; }
        ShowPage(p);
        lblCrumb.Text = crumb;
        RefreshSidebarButton();
        LayoutChrome();
    }

    Page FindPage(Type t)
    {
        foreach (Control c in host.Controls)
            if (t.IsInstanceOfType(c)) return (Page)c;
        return null;
    }

    void ShowPage(Page p)
    {
        if (p == null) return;
        if (current == home && home != null) lastHomeEntry = home.ActiveEntry;
        if (current != null) current.Visible = false;
        current = p;
        p.Visible = true;
        p.BringToFront();
        btnBack.Visible = !object.ReferenceEquals(p, home);
        if (btnVersions != null) btnVersions.Visible = !object.ReferenceEquals(p, versions);
        ApplyHomeChrome();
        LayoutChrome();
        p.Invalidate(true);
    }

    public bool ImportDeckCode(string code, out string error)
    {
        Page p = FindPage(typeof(DeckPage));
        if (p == null) { error = "DeckPage 不存在"; return false; }
        DeckPage d = (DeckPage)p;
        bool ok = d.ImportCodeText(code);
        error = d.LastImportError;
        return ok;
    }

    public bool SetVersion(string name) { return SetVersion(name, true); }

    bool SetVersionForInit(string name) { return ApplyVersion(name, false, true, true); }

    public bool SetVersionAfterDelete(string name, bool toast) { return ApplyVersion(name, toast, false, true); }

    public bool ConfirmDeckChanges()
    {
        Page dp = FindPage(typeof(DeckPage));
        return dp == null || ((DeckPage)dp).ConfirmVersionChange();
    }

    public void GeneratePatchForShot()
    {
        Page p = FindPage(typeof(PatchPage));
        if (p != null) ((PatchPage)p).GenerateNow();
    }

    public bool PatchReadyForShot()
    {
        Page p = FindPage(typeof(PatchPage));
        return p != null && ((PatchPage)p).HasHtml;
    }

    public bool PatchRunningForShot()
    {
        Page p = FindPage(typeof(PatchPage));
        return p != null && ((PatchPage)p).IsGenerating;
    }

    public string PatchStatusForShot()
    {
        Page p = FindPage(typeof(PatchPage));
        return p == null ? "missing page" : ((PatchPage)p).GenerationStatus;
    }

    public Task<byte[]> CapturePatchForShot()
    {
        Page p = FindPage(typeof(PatchPage));
        return p == null ? Task.FromResult<byte[]>(null) : ((PatchPage)p).CaptureBrowserForShot();
    }

    public Rectangle PatchBrowserBoundsForShot()
    {
        Page p = FindPage(typeof(PatchPage));
        return p == null ? Rectangle.Empty : ((PatchPage)p).BrowserBoundsForShot();
    }

    public bool SetVersion(string name, bool toast)
    {
        return ApplyVersion(name, toast, false, false);
    }

    bool ApplyVersion(string name, bool toast, bool forceReload, bool skipGuard)
    {
        string next = name == null ? "" : name;
        bool same = next == AppState.CurrentVersion;
        if (!skipGuard && !same)
        {
            Page dp = FindPage(typeof(DeckPage));
            if (dp != null && !((DeckPage)dp).ConfirmVersionChange()) return false;
        }
        // Re-selecting the active version is a safe no-op; it must not rebuild the deck.
        if (!forceReload && versionInitialized && same) return true;
        AppState.CurrentVersion = next;
        chipVersion.Text = string.IsNullOrEmpty(AppState.CurrentVersion) ? "未选择版本" : "当前版本：" + AppState.CurrentVersion + " · " + AppState.CacheCount + " 份";
        LayoutChrome();
        RefreshMeta();
        Page p = FindPage(typeof(DeckPage));
        if (p != null) ((DeckPage)p).ReloadForVersion();
        Page up = FindPage(typeof(UnitPage));
        if (up != null) ((UnitPage)up).ReloadForVersion();
        if (comparePage != null) comparePage.OnMainVersionChanged(AppState.CurrentVersion);
        versionInitialized = true;
        if (toast) Toast("已切换当前版本：" + AppState.CurrentVersion);
        if (home != null) home.Invalidate(true);
        return true;
    }

    public void RefreshMeta()
    {
        int n = 0;
        try
        {
            if (Directory.Exists(AppState.CacheDir))
                foreach (string f in Directory.GetFiles(AppState.CacheDir, "*.json"))
                    if (!Path.GetFileName(f).StartsWith("_")) n++;
        }
        catch { }
        AppState.CacheCount = n;
        if (chipVersion != null)
        {
            if (string.IsNullOrEmpty(AppState.CurrentVersion))
                chipVersion.Text = AppState.DetailEnglish ? "NO VERSION" : "未选择版本";
            else
                chipVersion.Text = AppState.DetailEnglish
                    ? "VERSION: " + AppState.CurrentVersion + " · " + n + " SNAPSHOTS"
                    : "当前版本：" + AppState.CurrentVersion + " · " + n + " 份";
            chipVersion.Font = AppState.DetailEnglish ? Endfield.FTopLatin : Endfield.FTopCjk;
        }
    }

    string NewestCache()
    {
        try
        {
            if (!Directory.Exists(AppState.CacheDir)) return null;
            string best = null;
            DateTime bt = DateTime.MinValue;
            foreach (string f in Directory.GetFiles(AppState.CacheDir, "*.json"))
            {
                if (Path.GetFileName(f).StartsWith("_")) continue;
                DateTime t = File.GetLastWriteTime(f);
                if (t > bt) { bt = t; best = Path.GetFileNameWithoutExtension(f); }
            }
            return best;
        }
        catch { return null; }
    }

    public void Toast(string text)
    {
        if (lblStatus != null) lblStatus.Text = text;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        Endfield.DrawBackdrop(e.Graphics, ClientSize.Width, ClientSize.Height, Point.Empty);
    }
}
