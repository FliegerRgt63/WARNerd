using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

public class CompareRequestArgs
{
    public string Mode;
    public string VerA;
    public string VerB;
    public string IdA;
    public string IdB;
}

/// <summary>WebView2 host for the verified unit-compare template. C# only bridges JSON and falls back to GDI.</summary>
public class UnitCompareWebPanel : Panel
{
    const string HtmlResource = "unit.compare.view.html";
    WebView2 browser;
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    bool pageReady, failed, disposed, initStarted;
    int initAttempts, recoveryAttempts;
    System.Windows.Forms.Timer retryTimer;
    string pendingInitJson, pendingCatalogAJson, pendingCatalogBJson;
    Dictionary<string, object> lastInitPayload;
    Dictionary<string, object> lastComparePayload;
    bool hasState;
    int lastVetA, lastVetB, lastWeaponA, lastWeaponB;
    bool lastVetSync, lastDiffOnly;
    string theme = "yellow", lang = "zh";

    public event EventHandler FallbackNeeded;
    public event EventHandler BackToDetailRequested;
    public event EventHandler<CompareRequestArgs> CompareRequested;
    public bool IsReady { get { return pageReady && !failed; } }
    public bool Failed { get { return failed; } }
    public string LastMode { get; private set; }
    public string LastVerA { get; private set; }
    public string LastVerB { get; private set; }
    public string LastIdA { get; private set; }
    public string LastIdB { get; private set; }
    public int LastVetA { get { return lastVetA; } }
    public int LastVetB { get { return lastVetB; } }
    public int LastWeaponA { get { return lastWeaponA; } }
    public int LastWeaponB { get { return lastWeaponB; } }
    public bool LastVetSync { get { return lastVetSync; } }
    public bool LastDiffOnly { get { return lastDiffOnly; } }

    public UnitCompareWebPanel()
    {
        BackColor = Endfield.BgBase;
        DoubleBuffered = true;
        theme = Endfield.Wuling ? "cyan" : "yellow";
        lang = AppState.DetailEnglish ? "en" : "zh";
        browser = NewBrowser();
        Controls.Add(browser);
    }

    WebView2 NewBrowser()
    {
        WebView2 b = new WebView2();
        b.Dock = DockStyle.Fill;
        b.DefaultBackgroundColor = Endfield.BgBase;
        b.Leave += delegate { try { BeginInvoke(new Action(CloseTransient)); } catch { } };
        return b;
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible && !initStarted && IsHandleCreated) EnsureStarted();
    }

    public async System.Threading.Tasks.Task<string> EvaluateAsync(string script)
    {
        if (!IsReady || browser == null || browser.CoreWebView2 == null) return null;
        return await browser.CoreWebView2.ExecuteScriptAsync(script);
    }

    public async System.Threading.Tasks.Task<byte[]> CapturePreviewAsync()
    {
        if (!IsReady || browser == null || browser.CoreWebView2 == null) return null;
        using (MemoryStream stream = new MemoryStream())
        {
            await browser.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
            return stream.ToArray();
        }
    }

    [DllImport("user32.dll")]
    static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

    public byte[] CaptureWindowPng()
    {
        if (!IsReady || browser == null || !browser.IsHandleCreated) return null;
        try
        {
            using (Bitmap bmp = new Bitmap(Math.Max(1, browser.Width), Math.Max(1, browser.Height)))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    IntPtr hdc = g.GetHdc();
                    PrintWindow(browser.Handle, hdc, 0);
                    g.ReleaseHdc(hdc);
                }
                using (MemoryStream stream = new MemoryStream()) { bmp.Save(stream, System.Drawing.Imaging.ImageFormat.Png); return stream.ToArray(); }
            }
        }
        catch { return null; }
    }

    public void ReloadForTest()
    {
        if (!IsReady || browser == null || browser.CoreWebView2 == null) return;
        pageReady = false;
        browser.CoreWebView2.Reload();
    }

    public void EnsureStarted()
    {
        if (initStarted || disposed || !IsHandleCreated) return;
        initStarted = true;
        try { CreateControl(); browser.CreateControl(); } catch { }
        BeginInitialize();
    }

    async void BeginInitialize()
    {
        if (!(SynchronizationContext.Current is WindowsFormsSynchronizationContext))
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        try
        {
            EmbeddedWebView.PrepareLoader();
            CoreWebView2EnvironmentOptions options = new CoreWebView2EnvironmentOptions(
                "--disable-background-timer-throttling --disable-renderer-backgrounding --disable-backgrounding-occluded-windows --disable-features=CalculateNativeWinOcclusion");
            CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, EmbeddedWebView.UserDataFolder, options);
            await browser.EnsureCoreWebView2Async(env);
            if (disposed || IsDisposed) return;
            browser.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            browser.CoreWebView2.Settings.AreDevToolsEnabled = false;
            browser.CoreWebView2.Settings.AreBrowserAcceleratorKeysEnabled = false;
            browser.CoreWebView2.Settings.IsStatusBarEnabled = false;
            browser.CoreWebView2.WebMessageReceived += OnWebMessage;
            browser.CoreWebView2.ProcessFailed += OnProcessFailed;
            MapHosts(browser.CoreWebView2);
            string html = ReadHtml();
            if (string.IsNullOrEmpty(html)) throw new InvalidOperationException("嵌入资源 unit.compare.view.html 缺失");
            browser.CoreWebView2.NavigateToString(html);
        }
        catch (Exception ex)
        {
            if (ex is COMException && initAttempts < 4 && !disposed)
            {
                initAttempts++;
                try
                {
                    retryTimer = new System.Windows.Forms.Timer();
                    retryTimer.Interval = 500;
                    retryTimer.Tick += delegate { retryTimer.Stop(); retryTimer.Dispose(); retryTimer = null; BeginInitialize(); };
                    retryTimer.Start();
                    return;
                }
                catch { }
            }
            Fail(ex);
        }
    }

    string ReadHtml()
    {
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(HtmlResource))
        {
            if (s == null) return null;
            using (StreamReader r = new StreamReader(s, System.Text.Encoding.UTF8))
                return r.ReadToEnd();
        }
    }

    static void MapHosts(CoreWebView2 core)
    {
        try
        {
            string assets = Path.Combine(Application.StartupPath, "assets");
            if (Directory.Exists(assets))
                core.SetVirtualHostNameToFolderMapping("warnerd-assets.local", assets, CoreWebView2HostResourceAccessKind.Allow);
            string portraits = UnitPortraits.Root;
            if (!string.IsNullOrEmpty(portraits) && Directory.Exists(portraits))
                core.SetVirtualHostNameToFolderMapping("warnerd-portraits.local", portraits, CoreWebView2HostResourceAccessKind.Allow);
        }
        catch { }
    }

    void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            Dictionary<string, object> msg = json.DeserializeObject(e.WebMessageAsJson) as Dictionary<string, object>;
            if (msg == null) return;
            string type = Convert.ToString(msg.ContainsKey("type") ? msg["type"] : null);
            if (type == "ready")
            {
                pageReady = true;
                recoveryAttempts = 0;
                SendCached();
            }
            else if (type == "requestCompare")
            {
                CompareRequestArgs a = new CompareRequestArgs();
                a.Mode = Convert.ToString(msg.ContainsKey("mode") ? msg["mode"] : null);
                a.VerA = Convert.ToString(msg.ContainsKey("verA") ? msg["verA"] : null);
                a.VerB = Convert.ToString(msg.ContainsKey("verB") ? msg["verB"] : null);
                a.IdA = Convert.ToString(msg.ContainsKey("idA") ? msg["idA"] : null);
                a.IdB = Convert.ToString(msg.ContainsKey("idB") ? msg["idB"] : null);
                hasState = false;
                EventHandler<CompareRequestArgs> h = CompareRequested;
                if (h != null) Dispatch(delegate { h(this, a); });
            }
            else if (type == "backToDetail")
            {
                EventHandler h = BackToDetailRequested;
                if (h != null) Dispatch(delegate { h(this, EventArgs.Empty); });
            }
            else if (type == "stateChanged")
            {
                LastMode = Convert.ToString(msg.ContainsKey("mode") ? msg["mode"] : null);
                LastVerA = Convert.ToString(msg.ContainsKey("verA") ? msg["verA"] : null);
                LastVerB = Convert.ToString(msg.ContainsKey("verB") ? msg["verB"] : null);
                LastIdA = Convert.ToString(msg.ContainsKey("idA") ? msg["idA"] : null);
                LastIdB = Convert.ToString(msg.ContainsKey("idB") ? msg["idB"] : null);
                lastVetA = Int(msg, "vetA"); lastVetB = Int(msg, "vetB");
                lastWeaponA = Int(msg, "wIdxA"); lastWeaponB = Int(msg, "wIdxB");
                lastVetSync = Bool(msg, "vetSync"); lastDiffOnly = Bool(msg, "diffOnly");
                hasState = true;
                if (lastComparePayload != null)
                {
                    lastComparePayload["vetA"] = lastVetA;
                    lastComparePayload["vetB"] = lastVetB;
                    lastComparePayload["wIdxA"] = lastWeaponA;
                    lastComparePayload["wIdxB"] = lastWeaponB;
                    lastComparePayload["vetSync"] = lastVetSync;
                    lastComparePayload["diffOnly"] = lastDiffOnly;
                }
            }
        }
        catch { }
    }

    void Dispatch(Action a)
    {
        try
        {
            if (InvokeRequired) BeginInvoke(a);
            else a();
        }
        catch { }
    }

    static bool Bool(Dictionary<string, object> d, string k)
    {
        object v; return d.TryGetValue(k, out v) && v != null && Convert.ToBoolean(v);
    }

    static int Int(Dictionary<string, object> d, string k)
    {
        object v; int n;
        return d.TryGetValue(k, out v) && int.TryParse(Convert.ToString(v), out n) ? n : 0;
    }

    public void SetInit(List<string> versions, string mode, string verA, string verB, bool vetSync)
    {
        Dictionary<string, object> m = new Dictionary<string, object>();
        m["type"] = "setInit";
        m["versions"] = versions == null ? new List<string>() : versions;
        m["mode"] = mode;
        m["verA"] = verA ?? "";
        m["verB"] = verB ?? "";
        m["theme"] = theme;
        m["lang"] = lang;
        m["round"] = Endfield.Radius > 0;
        m["vetSync"] = vetSync;
        // P2：可选真实快照时间戳（unix 秒），前端 getVersionRoles 优先消费；缺失时前端自动兜底。
        Dictionary<string, object> times = new Dictionary<string, object>();
        if (versions != null)
        {
            DateTime epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            foreach (string v in versions)
            {
                try
                {
                    string path = Path.Combine(AppState.CacheDir, v + ".json");
                    if (File.Exists(path))
                        times[v] = (long)(File.GetLastWriteTimeUtc(path) - epoch).TotalSeconds;
                }
                catch { }
            }
        }
        if (times.Count > 0) m["versionTimes"] = times;
        lastInitPayload = m;
        pendingInitJson = json.Serialize(m);
        SendNow(m);
    }

    public void SetCatalog(string side, string version, List<object> units)
    {
        Dictionary<string, object> m = new Dictionary<string, object>();
        m["type"] = "setCatalog";
        m["side"] = side;
        m["version"] = version ?? "";
        m["units"] = units == null ? new List<object>() : units;
        string s = json.Serialize(m);
        if (side == "a" || side == "both") pendingCatalogAJson = s;
        if (side == "b" || side == "both") pendingCatalogBJson = s;
        SendNow(m);
    }

    public void SetComparison(string mode, string verA, string verB,
        Dictionary<string, object> unitA, Dictionary<string, object> unitB,
        string status, bool vetSync, bool preserveSelection)
    {
        SetComparison(mode, verA, verB, unitA, unitB, status, vetSync, preserveSelection, null, null, null, null, null, null);
    }

    public void SetComparison(string mode, string verA, string verB,
        Dictionary<string, object> unitA, Dictionary<string, object> unitB,
        string status, bool vetSync, bool preserveSelection,
        int? vetA, int? vetB, int? weaponA, int? weaponB, bool? sync, bool? diffOnly)
    {
        Dictionary<string, object> m = new Dictionary<string, object>();
        m["type"] = "setComparison";
        m["mode"] = mode;
        m["verA"] = verA ?? "";
        m["verB"] = verB ?? "";
        m["unitA"] = unitA;
        m["unitB"] = unitB;
        m["status"] = status ?? "";
        m["theme"] = theme;
        m["lang"] = lang;
        m["round"] = Endfield.Radius > 0;
        m["vetSync"] = vetSync;
        m["preserveSelection"] = preserveSelection;
        if (preserveSelection && !vetA.HasValue && !vetB.HasValue && hasState)
        {
            vetA = lastVetA; vetB = lastVetB;
            weaponA = lastWeaponA; weaponB = lastWeaponB;
            if (!sync.HasValue) sync = lastVetSync;
            if (!diffOnly.HasValue) diffOnly = lastDiffOnly;
        }
        if (vetA.HasValue) m["vetA"] = vetA.Value;
        if (vetB.HasValue) m["vetB"] = vetB.Value;
        if (weaponA.HasValue) m["wIdxA"] = weaponA.Value;
        if (weaponB.HasValue) m["wIdxB"] = weaponB.Value;
        if (sync.HasValue) m["vetSync"] = sync.Value;
        if (diffOnly.HasValue) m["diffOnly"] = diffOnly.Value;
        lastComparePayload = m;
        hasState = vetA.HasValue || vetB.HasValue || weaponA.HasValue || weaponB.HasValue;
        if (hasState)
        {
            lastVetA = vetA ?? 0; lastVetB = vetB ?? 0;
            lastWeaponA = weaponA ?? 0; lastWeaponB = weaponB ?? 0;
            if (sync.HasValue) lastVetSync = sync.Value;
            if (diffOnly.HasValue) lastDiffOnly = diffOnly.Value;
        }
        SendNow(m);
    }

    public void SetTheme(bool wuling)
    {
        theme = wuling ? "cyan" : "yellow";
        if (lastInitPayload != null) { lastInitPayload["theme"] = theme; lastInitPayload["round"] = Endfield.Radius > 0; pendingInitJson = json.Serialize(lastInitPayload); }
        if (lastComparePayload != null) lastComparePayload["theme"] = theme;
        if (lastComparePayload != null) lastComparePayload["round"] = Endfield.Radius > 0;
        Dictionary<string, object> m = Message("setTheme"); m["theme"] = theme; m["round"] = Endfield.Radius > 0;
        SendNow(m);
    }

    public void SetLang(bool en)
    {
        lang = en ? "en" : "zh";
        if (lastInitPayload != null) { lastInitPayload["lang"] = lang; pendingInitJson = json.Serialize(lastInitPayload); }
        if (lastComparePayload != null) lastComparePayload["lang"] = lang;
        Dictionary<string, object> m = Message("setLang"); m["lang"] = lang;
        SendNow(m);
    }

    public void CloseTransient()
    {
        SendNow(Message("closeTransient"));
    }

    public void Clear(string status)
    {
        pendingInitJson = null;
        pendingCatalogAJson = null;
        pendingCatalogBJson = null;
        lastInitPayload = null;
        lastComparePayload = null;
        hasState = false;
        Dictionary<string, object> m = Message("clear"); m["status"] = status ?? "";
        SendNow(m);
    }

    void SendCached()
    {
        if (!IsReady) return;
        if (!string.IsNullOrEmpty(pendingInitJson)) PostRaw(pendingInitJson);
        if (!string.IsNullOrEmpty(pendingCatalogAJson)) PostRaw(pendingCatalogAJson);
        if (!string.IsNullOrEmpty(pendingCatalogBJson)) PostRaw(pendingCatalogBJson);
        if (lastComparePayload != null)
        {
            if (hasState)
            {
                lastComparePayload["vetA"] = lastVetA;
                lastComparePayload["vetB"] = lastVetB;
                lastComparePayload["wIdxA"] = lastWeaponA;
                lastComparePayload["wIdxB"] = lastWeaponB;
                lastComparePayload["vetSync"] = lastVetSync;
                lastComparePayload["diffOnly"] = lastDiffOnly;
            }
            else
            {
                lastComparePayload.Remove("vetA"); lastComparePayload.Remove("vetB");
                lastComparePayload.Remove("wIdxA"); lastComparePayload.Remove("wIdxB");
                lastComparePayload.Remove("diffOnly");
            }
            PostRaw(json.Serialize(lastComparePayload));
        }
    }

    static Dictionary<string, object> Message(string type)
    {
        Dictionary<string, object> m = new Dictionary<string, object>();
        m["type"] = type;
        return m;
    }

    void SendNow(Dictionary<string, object> m)
    {
        if (IsReady) PostRaw(json.Serialize(m));
    }

    void PostRaw(string raw)
    {
        if (browser == null || browser.CoreWebView2 == null) return;
        try { browser.CoreWebView2.PostWebMessageAsJson(raw); } catch { }
    }

    void OnProcessFailed(object sender, CoreWebView2ProcessFailedEventArgs e)
    {
        if (disposed || failed) return;
        if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
        {
            Dispatch(delegate { RecoverBrowser(); });
            return;
        }
        pageReady = false;
        recoveryAttempts++;
        if (recoveryAttempts > 2) { Fail(new InvalidOperationException("Compare WebView2 process failed: " + e.ProcessFailedKind)); return; }
        try { if (browser != null && browser.CoreWebView2 != null) browser.CoreWebView2.NavigateToString(ReadHtml()); }
        catch (Exception ex) { Fail(ex); }
    }

    void RecoverBrowser()
    {
        if (disposed || failed) return;
        if (recoveryAttempts >= 2) { Fail(new InvalidOperationException("Compare WebView2 browser failed repeatedly")); return; }
        recoveryAttempts++;
        pageReady = false;
        try
        {
            if (browser != null) { Controls.Remove(browser); browser.Dispose(); browser = null; }
            browser = NewBrowser();
            Controls.Add(browser);
            initAttempts = 0;
            initStarted = true;
            BeginInitialize();
        }
        catch (Exception ex) { Fail(ex); }
    }

    void Fail(Exception ex)
    {
        if (failed || disposed) return;
        failed = true;
        try { File.AppendAllText(Path.Combine(Application.StartupPath, "compare-webview.log"), DateTime.Now + " " + ex + Environment.NewLine); } catch { }
        EventHandler h = FallbackNeeded;
        if (h != null) Dispatch(delegate { h(this, EventArgs.Empty); });
    }

    protected override void Dispose(bool disposing)
    {
        disposed = true;
        if (disposing && browser != null)
        {
            try { browser.Dispose(); } catch { }
            browser = null;
            if (retryTimer != null) { try { retryTimer.Dispose(); } catch { } retryTimer = null; }
        }
        base.Dispose(disposing);
    }
}
