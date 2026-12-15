using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Drawing;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

// Runs against isolated copies made by tools/check-patch.bat.
class PatchVerify
{
    static void Assert(bool ok, string message) { if (!ok) throw new Exception(message); }
    static object Field(object target, string name) { return target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target); }
    static void Wait(Task t, int seconds) {
        DateTime end = DateTime.UtcNow.AddSeconds(seconds);
        while (!t.IsCompleted && DateTime.UtcNow < end) { Application.DoEvents(); Thread.Sleep(25); }
        Assert(t.IsCompleted, "async operation timed out");
        if (t.IsFaulted) throw t.Exception;
    }
    static string Js(WebView2 browser, string script) { Task<string> t = browser.CoreWebView2.ExecuteScriptAsync(script); Wait(t, 20); return t.Result; }
    static void WaitReport(PatchPage page) {
        DateTime end = DateTime.UtcNow.AddSeconds(120);
        while (page.IsGenerating && DateTime.UtcNow < end) { Application.DoEvents(); Thread.Sleep(25); }
        Assert(!page.IsGenerating && page.HasHtml, "report failed: " + page.GenerationStatus);
    }
    [STAThread]
    static int Main() {
        typeof(AppForm).Assembly.GetType("EmbeddedWebView").GetMethod("Register", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
        try { return Run(); }
        catch (Exception ex) { Console.WriteLine("PATCH CHECK FAILED: " + ex); return 1; }
    }
    static int Run() {
        Console.WriteLine("Checking version comparison and loading indicator...");
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        Type state = typeof(AppForm).Assembly.GetType("AppState");
        state.GetField("CacheDir").SetValue(null, Path.Combine(Application.StartupPath, "cache"));
        using (AppForm form = new AppForm()) {
            form.ShowInTaskbar = false; form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-20000, -20000); form.Show(); form.ShowSection(2); Application.DoEvents();
            Control host = (Control)Field(form, "host"); PatchPage page = null;
            foreach (Control c in host.Controls) if (c is PatchPage) page = (PatchPage)c;
            Assert(page != null, "patch page missing");
            ComboBox old = (ComboBox)Field(page, "cmbOld"), newer = (ComboBox)Field(page, "cmbNew");
            Button export = (Button)Field(page, "btnExport");
            Control progress = (Control)Field(page, "progress");
            Assert(!progress.Visible, "loading indicator visible before generation");
            int ticks = 0; System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
            timer.Interval = 100; timer.Tick += delegate { ticks++; }; timer.Start();
            form.GeneratePatchForShot();
            Console.WriteLine("Waiting for the first report...");
            Assert(!old.Enabled && !newer.Enabled && !export.Enabled, "selectors or export active while generating");
            Assert(progress.Visible, "loading indicator not visible while generating");
            int initialOffset = (int)Field(progress, "offset");
            DateTime animationEnd = DateTime.UtcNow.AddMilliseconds(350);
            while (DateTime.UtcNow < animationEnd) { Application.DoEvents(); Thread.Sleep(15); }
            Assert((int)Field(progress, "offset") != initialOffset, "loading indicator did not animate");
            WaitReport(page); timer.Stop();
            Console.WriteLine("Checking the rendered report...");
            Assert(!progress.Visible, "loading indicator remained visible after success");
            Assert(ticks >= 5, "UI did not process timer events during generation");
            Assert((string)Field(page, "reportOld") == "20261016_1" && (string)Field(page, "reportNew") == "20261023_1", "wrong report pair");
            Assert((int)Field(page, "missingAssets") == 0, "expected report assets were missing");
            WebView2 browser = (WebView2)Field(page, "browser");
            string display = "[getComputedStyle(document.getElementById('viewDiv')).display,getComputedStyle(document.getElementById('viewUnit')).display,getComputedStyle(document.getElementById('viewTldr')).display].join('|')";
            Assert(Js(browser, display) == "\"block|none|none\"", "division view not visible");
            Assert(Js(browser, "(function(){var e=document.querySelector('[class*=\"flag-country_\"]');return !!e && getComputedStyle(e).backgroundImage.indexOf('data:image/')>=0;})()") == "true", "flag not embedded in rendered report");
            Assert(Js(browser, "getComputedStyle(document.body,'::before').backgroundImage") == "\"none\"", "report background image still visible");
            Assert(Js(browser, "document.getElementById('tabUnit').click();" + display) == "\"none|block|none\"", "unit view not visible");
            Assert(Js(browser, "document.getElementById('tabTldr').click();" + display) == "\"none|none|block\"", "summary view not visible");
            Assert(Js(browser, "document.getElementById('filter').value='zzzz-no-such-unit';document.getElementById('filter').dispatchEvent(new Event('input'));getComputedStyle(document.getElementById('noMatch')).display") == "\"block\"", "search empty state failed");
            Assert(Js(browser, "document.getElementById('langEN').click();document.body.classList.contains('lang-en')") == "true", "language switch failed");
            Js(browser, "document.getElementById('langCN').click();document.getElementById('filter').value='';document.getElementById('filter').dispatchEvent(new Event('input'));document.getElementById('tabDiv').click();");
            Task<byte[]> capture = page.CaptureBrowserForShot(); Wait(capture, 20);
            Assert(capture.Result != null && capture.Result.Length > 1000, "browser capture failed");
            File.WriteAllBytes(Path.Combine(Application.StartupPath, "browser-preview.png"), capture.Result);
            string html = (string)Field(page, "html"), path = (string)Field(page, "reportPath");
            Assert(html == File.ReadAllText(path) && html.IndexOf("__RES__/", StringComparison.Ordinal) < 0, "preview/export content or assets differ");
            Assert(!html.Contains("WARNOanime.jpg") && !html.Contains("body::before"), "report background image still included in export");
            Assert(html.Contains("20261016_1 → 20261023_1"), "report version label missing");
            string addedSnapshot = Path.Combine(Application.StartupPath, "cache", "20991231_test.json");
            File.Copy(Path.Combine(Application.StartupPath, "cache", "20261023_1.json"), addedSnapshot, true);
            page.ReloadVersions();
            Assert(old.Items.Contains("20991231_test") && newer.Items.Contains("20991231_test") && page.HasHtml, "new snapshot not listed or current report lost");
            File.Delete(addedSnapshot); page.ReloadVersions();
            old.SelectedItem = "20261023_1"; Application.DoEvents();
            Assert(!page.HasHtml && !export.Enabled, "old report still exportable after version change");
            newer.SelectedItem = "20261016_1"; form.GeneratePatchForShot(); WaitReport(page);
            Console.WriteLine("Checking the reverse comparison and failure state...");
            Assert((string)Field(page, "reportOld") == "20261023_1" && (string)Field(page, "reportNew") == "20261016_1", "reverse pair wrong");
            html = (string)Field(page, "html"); Assert(html.Contains("20261023_1 → 20261016_1"), "reverse report version label missing");
            old.Items.Add("nonexistent-test"); old.SelectedItem = "nonexistent-test"; form.GeneratePatchForShot();
            DateTime end = DateTime.UtcNow.AddSeconds(30);
            while (page.IsGenerating && DateTime.UtcNow < end) { Application.DoEvents(); Thread.Sleep(25); }
            Assert(!page.IsGenerating && !page.HasHtml && !export.Enabled && page.GenerationStatus.Contains("nonexistent-test"), "failure retained stale report");
            Assert(!progress.Visible, "loading indicator remained visible after failure");
            Console.WriteLine("PATCH CHECK OK: UI ticks=" + ticks + "; three views, search, language, embedded assets, snapshot refresh, forward/reverse versions, failure state");
            timer.Dispose(); form.Close();
        }
        return 0;
    }
}
