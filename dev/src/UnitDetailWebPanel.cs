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

/// <summary>Unit detail WebView2 host. The HTML template is embedded and never modified here.</summary>
public class UnitDetailWebPanel : Panel
{
    const string AssetHost = "https://warnerd-assets.local/";
    const string PortraitHost = "https://warnerd-portraits.local/";
    const string HtmlResource = "unit.detail.view.html";

    WebView2 browser;
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    bool pageReady, failed, disposed, initStarted;
    int initAttempts;
    System.Windows.Forms.Timer retryTimer;
    string pendingUnitJson, pendingDivisionsJson;
    Dictionary<string, object> currentUnitDto;
    string currentDivisionsJson;
    int recoveryAttempts;
    string theme = "yellow", lang = "zh";
    int pendingWeapon = -1;

    public event EventHandler FallbackNeeded;
    public event EventHandler<string> CompareRequested;
    public bool IsReady { get { return pageReady && !failed; } }
    public bool Failed { get { return failed; } }
    public string LastUnitId { get; private set; }
    public string LastUnitJson { get; private set; }
    public int LastVetLevel { get; private set; }
    public int LastWeaponIndex { get; private set; }

    public UnitDetailWebPanel()
    {
        BackColor = Endfield.BgBase;
        DoubleBuffered = true;
        theme = Endfield.Wuling ? "cyan" : "yellow";
        lang = AppState.DetailEnglish ? "en" : "zh";
        browser = new WebView2();
        browser.Dock = DockStyle.Fill;
        browser.DefaultBackgroundColor = Endfield.BgBase;
        browser.Leave += delegate { try { BeginInvoke(new Action(CloseTransient)); } catch { } };
        Controls.Add(browser);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        StartInitialize();
    }

    WebView2 NewBrowser()
    {
        WebView2 b = new WebView2();
        b.Dock = DockStyle.Fill;
        b.DefaultBackgroundColor = Endfield.BgBase;
        b.Leave += delegate { try { BeginInvoke(new Action(CloseTransient)); } catch { } };
        return b;
    }

    void RecoverBrowser(string reason)
    {
        if (disposed || failed) return;
        if (recoveryAttempts >= 2)
        {
            Fail(new InvalidOperationException("WebView2 browser failed repeatedly: " + reason));
            return;
        }
        recoveryAttempts++;
        pageReady = false;
        try
        {
            if (browser != null)
            {
                Controls.Remove(browser);
                browser.Dispose();
                browser = null;
            }
            browser = NewBrowser();
            Controls.Add(browser);
            initAttempts = 0;
            initStarted = true;
            BeginInitialize();
        }
        catch (Exception ex) { Fail(ex); }
    }

    public void EnsureStarted()
    {
        if (initStarted || disposed || !IsHandleCreated) return;
        initStarted = true;
        try { CreateControl(); browser.CreateControl(); } catch { }
        BeginInitialize();
    }

    void StartInitialize()
    {
        if (initStarted || disposed || !Visible || !IsHandleCreated) return;
        EnsureStarted();
    }

    public void SetTheme(bool wuling)
    {
        theme = wuling ? "cyan" : "yellow";
        // A ready-page refresh may have cached the old theme inside pendingUnitJson.
        if (!IsReady && !string.IsNullOrEmpty(pendingUnitJson)) pendingUnitJson = null;
        SendNow(ThemeMessage());
    }

    public void SetLang(bool en)
    {
        lang = en ? "en" : "zh";
        if (!IsReady && !string.IsNullOrEmpty(pendingUnitJson)) pendingUnitJson = null;
        SendNow(Message("setLang", "lang", lang));
    }

    public void SetUnit(Dictionary<string, object> dto, bool preserveSelection)
    {
        string oldId = currentUnitDto == null ? null : Convert.ToString(currentUnitDto.ContainsKey("id") ? currentUnitDto["id"] : null);
        string newId = dto == null || !dto.ContainsKey("id") ? null : Convert.ToString(dto["id"]);
        currentUnitDto = dto;
        if (!string.Equals(oldId, newId, StringComparison.Ordinal)) currentDivisionsJson = null;
        Dictionary<string, object> m = new Dictionary<string, object>();
        m["type"] = "setUnit";
        m["payload"] = dto;
        m["theme"] = theme;
        m["lang"] = lang;
        m["round"] = Endfield.Radius > 0;
        m["preserveSelection"] = preserveSelection;
        pendingUnitJson = json.Serialize(m);
        LastUnitJson = pendingUnitJson;
        pendingWeapon = -1;
        SendPending();
    }

    public void SetAvailableDivisions(List<UnitDivisionMembership> divisions, string status)
    {
        List<object> arr = new List<object>();
        if (divisions != null) foreach (UnitDivisionMembership m in divisions) arr.Add(UnitDetailDtoBuilder.Division(m));
        Dictionary<string, object> msg = new Dictionary<string, object>();
        msg["type"] = "setDivisions";
        msg["divisions"] = arr;
        msg["status"] = status ?? "";
        currentDivisionsJson = json.Serialize(msg);
        pendingDivisionsJson = currentDivisionsJson;
        SendPending();
    }

    public void SelectWeapon(int index)
    {
        if (!IsReady) { pendingWeapon = index; return; }
        Dictionary<string, object> m = new Dictionary<string, object>();
        m["type"] = "selectWeapon";
        m["index"] = index;
        Post(m);
    }

    public void Clear()
    {
        pendingUnitJson = null;
        pendingDivisionsJson = null;
        currentUnitDto = null;
        currentDivisionsJson = null;
        pendingWeapon = -1;
        LastUnitId = null;
        LastVetLevel = 0;
        LastWeaponIndex = 0;
        if (IsReady) Post(Message("clear"));
    }

    public void CloseTransient()
    {
        if (IsReady) Post(Message("closeTransient"));
    }

    protected override void OnLeave(EventArgs e)
    {
        base.OnLeave(e);
        try { BeginInvoke(new Action(CloseTransient)); } catch { }
    }

    public void ReloadForTest()
    {
        if (!IsReady || browser == null || browser.CoreWebView2 == null) return;
        pageReady = false;
        browser.CoreWebView2.Reload();
    }

    public string DebugState()
    {
        return "webReady=" + pageReady + " failed=" + failed + " last=" + (LastUnitId ?? "-") +
            " vet=" + LastVetLevel + " weapon=" + LastWeaponIndex;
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
            if (string.IsNullOrEmpty(html)) throw new InvalidOperationException("嵌入资源 unit.detail.view.html 缺失");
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
                if (string.IsNullOrEmpty(pendingUnitJson) && currentUnitDto != null)
                {
                    Dictionary<string, object> m = new Dictionary<string, object>();
                    m["type"] = "setUnit";
                    m["payload"] = currentUnitDto;
                    m["theme"] = theme;
                    m["lang"] = lang;
                    m["round"] = Endfield.Radius > 0;
                    m["preserveSelection"] = true;
                    string id = Convert.ToString(currentUnitDto.ContainsKey("id") ? currentUnitDto["id"] : null);
                    if (string.Equals(id, LastUnitId, StringComparison.Ordinal))
                    {
                        m["vetLevel"] = LastVetLevel;
                        m["weaponIdx"] = LastWeaponIndex;
                    }
                    pendingUnitJson = json.Serialize(m);
                    pendingDivisionsJson = currentDivisionsJson;
                }
                SendPending();
            }
            else if (type == "openCompare")
            {
                string id = Convert.ToString(msg.ContainsKey("id") ? msg["id"] : null);
                EventHandler<string> h = CompareRequested;
                if (h != null)
                {
                    Action a = delegate { h(this, id); };
                    try
                    {
                        if (InvokeRequired) BeginInvoke(a);
                        else a();
                    }
                    catch { }
                }
            }
            else if (type == "copyId")
            {
                string id = Convert.ToString(msg.ContainsKey("id") ? msg["id"] : null);
                bool ok = false;
                if (!string.IsNullOrEmpty(id))
                {
                    try { Clipboard.SetText(id); ok = true; } catch { ok = false; }
                }
                Dictionary<string, object> res = Message("copyResult");
                res["ok"] = ok;
                res["id"] = id ?? "";
                Post(res);
            }
            else if (type == "stateChanged")
            {
                LastUnitId = Convert.ToString(msg.ContainsKey("unitId") ? msg["unitId"] : null);
                object v;
                int n;
                if (msg.TryGetValue("vetLevel", out v) && int.TryParse(Convert.ToString(v), out n)) LastVetLevel = n;
                if (msg.TryGetValue("weaponIdx", out v) && int.TryParse(Convert.ToString(v), out n)) LastWeaponIndex = n;
            }
        }
        catch { }
    }

    void OnProcessFailed(object sender, CoreWebView2ProcessFailedEventArgs e)
    {
        if (disposed || failed) return;
        if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
        {
            Action a = delegate { RecoverBrowser("BrowserProcessExited"); };
            try
            {
                if (InvokeRequired) BeginInvoke(a);
                else a();
            }
            catch { }
            return;
        }
        pageReady = false;
        recoveryAttempts++;
        if (recoveryAttempts > 2)
        {
            Fail(new InvalidOperationException("WebView2 process failed repeatedly: " + e.ProcessFailedKind));
            return;
        }
        try
        {
            if (browser != null && browser.CoreWebView2 != null)
                browser.CoreWebView2.NavigateToString(ReadHtml());
        }
        catch (Exception ex) { Fail(ex); }
    }

    void SendPending()
    {
        if (!pageReady || failed) return;
        // setUnit itself carries theme/lang. Avoid three renderAll() passes per selection.
        if (!string.IsNullOrEmpty(pendingUnitJson))
        {
            PostRaw(pendingUnitJson);
            pendingUnitJson = null;
        }
        else
        {
            SendNow(ThemeMessage());
            SendNow(Message("setLang", "lang", lang));
        }
        if (!string.IsNullOrEmpty(pendingDivisionsJson))
        {
            PostRaw(pendingDivisionsJson);
            pendingDivisionsJson = null;
        }
        if (pendingWeapon >= 0)
        {
            SelectWeaponNow(pendingWeapon);
            pendingWeapon = -1;
        }
    }

    void SelectWeaponNow(int index)
    {
        Dictionary<string, object> m = new Dictionary<string, object>();
        m["type"] = "selectWeapon";
        m["index"] = index;
        Post(m);
    }

    static Dictionary<string, object> Message(string type)
    {
        Dictionary<string, object> m = new Dictionary<string, object>();
        m["type"] = type;
        return m;
    }

    static Dictionary<string, object> Message(string type, string key, object value)
    {
        Dictionary<string, object> m = Message(type);
        m[key] = value;
        return m;
    }

    Dictionary<string, object> ThemeMessage()
    {
        Dictionary<string, object> m = Message("setTheme");
        m["theme"] = theme;
        m["round"] = Endfield.Radius > 0;
        return m;
    }

    void SendNow(Dictionary<string, object> message)
    {
        if (!IsReady) return;
        Post(message);
    }

    void Post(Dictionary<string, object> message)
    {
        try { PostRaw(json.Serialize(message)); } catch { }
    }

    void PostRaw(string raw)
    {
        if (browser == null || browser.CoreWebView2 == null) return;
        try { browser.CoreWebView2.PostWebMessageAsJson(raw); } catch { }
    }

    void Fail(Exception ex)
    {
        if (failed || disposed) return;
        failed = true;
        try { File.AppendAllText(Path.Combine(Application.StartupPath, "unit-webview.log"), DateTime.Now + " " + ex + Environment.NewLine); } catch { }
        EventHandler h = FallbackNeeded;
        if (h != null)
        {
            try
            {
                if (InvokeRequired) BeginInvoke(h, new object[] { this, EventArgs.Empty });
                else h(this, EventArgs.Empty);
            }
            catch { }
        }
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

/// <summary>Purely data-side DTO assembly for the verified HTML. Null means unknown; no synthetic supply/XP levels.</summary>
public static class UnitDetailDtoBuilder
{
    const string AssetHost = "https://warnerd-assets.local/";
    const string PortraitHost = "https://warnerd-portraits.local/";

    public static Dictionary<string, object> Build(PatchNotesCore.UnitInfo u, Dictionary<string, string> tokens,
        List<PatchNotesCore.WeaponSig> weapons, List<UnitDivisionMembership> divisions, string divisionStatus)
    {
        if (u == null) return null;
        Dictionary<string, object> d = new Dictionary<string, object>();
        d["id"] = u.Id;
        d["name"] = u.Display(tokens);
        d["co"] = u.Coalition;
        d["country"] = u.Country;
        d["factory"] = u.Factory;
        UnitRoleClassifier.Attach(d, u);
        d["price"] = N(u.Price);
        d["hp"] = N(u.Hp);
        d["speed"] = N(u.Speed);
        d["roadSpeed"] = N(u.RoadSpeed);
        d["planeSpeed"] = N(u.PlaneSpeed);
        d["agility"] = N(u.AgilityGRU);
        d["alt"] = N(u.AltGRU);
        d["flyAlt"] = N(u.FlyAltGRU);
        d["lowAlt"] = N(u.NearGroundAltGRU);
        d["deployTime"] = N(u.DeployTime);
        d["packTime"] = N(u.PackTime);
        d["bombMode"] = string.IsNullOrEmpty(u.BombMode) ? null : u.BombMode.Trim().ToLowerInvariant();
        d["bombDist"] = N(u.BombDist);
        d["bombTime"] = N(u.BombTime);
        d["armorFamily"] = ArmorFamily(u.ArmorFront);
        d["armor"] = new Dictionary<string, object> {
            { "front", ArmorN(u.ArmorFront) }, { "side", ArmorN(u.ArmorSides) },
            { "rear", ArmorN(u.ArmorRear) }, { "top", ArmorN(u.ArmorTop) }
        };
        d["era"] = Bool(u.Era);
        bool aps = false;
        if (weapons != null) foreach (PatchNotesCore.WeaponSig w in weapons) if (w != null)
        {
            if ((w.Traits ?? "").IndexOf("activeprotection", StringComparison.OrdinalIgnoreCase) >= 0) aps = true;
            double pr;
            if (w.Params.TryGetValue("MaximumRangeProjectileGRU", out pr) && pr > 0) aps = true;
        }
        d["aps"] = aps;
        double ecm;
        d["ecm"] = double.TryParse(u.Ecm, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out ecm)
            ? (object)(int)Math.Round(Math.Abs(ecm) * 100.0) : 0;
        d["danger"] = N(u.Dangerousness);
        d["aaRadar"] = !string.IsNullOrEmpty(u.AaRadar) && u.AaRadar != "0" && !string.Equals(u.AaRadar.Trim(), "false", StringComparison.OrdinalIgnoreCase);
        d["fuel"] = N(u.FuelCapacity);
        d["fuelDur"] = N(u.FuelMoveDuration);
        d["concealment"] = N(u.Concealment);
        d["vision"] = new Dictionary<string, object> { { "g", N(u.VisionStandard) }, { "h", N(u.VisionLow) }, { "a", N(u.VisionHigh) } };
        d["optics"] = new Dictionary<string, object> { { "g", N(u.OpticStandard) }, { "h", N(u.OpticLow) }, { "a", N(u.OpticHigh) }, { "ar", N(u.OpticAntiRadar) } };
        d["supply"] = N(u.SupplyCapacity);
        d["specialties"] = u.Specialties == null ? new List<string>() : new List<string>(u.Specialties);
        d["xpPack"] = u.XpPack;
        int[] vets = AllowedVets(u.XpPack);
        d["allowedVets"] = vets;
        d["defaultVet"] = DefaultVet(vets, divisions);
        d["xpLevels"] = null;
        string portrait = UnitPortraits.ResolveFileName(u.Id);
        d["portraitUrl"] = string.IsNullOrEmpty(portrait) ? null : PortraitHost + Uri.EscapeDataString(portrait);
        string kind = UnitThumbnail.Kind(u, AppState.CurrentVersion);
        string thumbFile = kind == "air_defense_mobile" ? "tunguska-left-reference"
            : (kind == "air_defense_towed" ? "ks19-left-reference" : kind);
        d["lineartUrl"] = string.IsNullOrEmpty(thumbFile) ? null : AssetHost + "unit-thumbnails/" + Uri.EscapeDataString(thumbFile) + ".png";
        d["divisionStatus"] = divisionStatus ?? "";
        d["divisions"] = DivisionList(divisions);
        d["weapons"] = WeaponList(weapons);
        return d;
    }

    public static Dictionary<string, object> Division(UnitDivisionMembership m)
    {
        Dictionary<string, object> d = new Dictionary<string, object>();
        DivisionItem x = m == null ? null : m.Division;
        d["id"] = x == null ? null : x.Id;
        d["zh"] = x == null ? null : x.Zh;
        d["en"] = x == null ? null : x.En;
        d["maxPack"] = m == null || !m.MaxPack.HasValue ? null : (object)m.MaxPack.Value;
        d["perPack"] = m == null || !m.PerPack.HasValue ? null : (object)m.PerPack.Value;
        d["xpMul"] = m == null || m.XpMul == null ? null : m.XpMul;
        d["asTransport"] = m != null && m.AsTransport;
        return d;
    }

    static List<object> DivisionList(List<UnitDivisionMembership> divisions)
    {
        List<object> list = new List<object>();
        if (divisions != null) foreach (UnitDivisionMembership m in divisions) list.Add(Division(m));
        return list;
    }

    static List<object> WeaponList(List<PatchNotesCore.WeaponSig> weapons)
    {
        List<object> list = new List<object>();
        if (weapons == null) return list;
        foreach (PatchNotesCore.WeaponSig w in weapons)
        {
            if (w == null) continue;
            string traits = w.Traits ?? "";
            bool aps = traits.IndexOf("activeprotection", StringComparison.OrdinalIgnoreCase) >= 0;
            double proj;
            if (w.Params.TryGetValue("MaximumRangeProjectileGRU", out proj) && proj > 0) aps = true;
            double pn = w.Penetration.HasValue ? w.Penetration.Value : 0;
            string apType = pn <= 0 ? "NONE" : (traits.IndexOf("HEAT", StringComparison.OrdinalIgnoreCase) >= 0 ? "HEAT" : "KINETIC");
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["rawId"] = w.Ammo;
            d["nameToken"] = null;
            d["nb"] = w.Nb;
            d["sv"] = w.Salvo;
            d["ta"] = w.TotalAmmo;
            d["pn"] = pn;
            d["apType"] = apType;
            d["apStepM"] = 175;
            d["caliber"] = w.Caliber;
            d["type"] = w.Type;
            d["traits"] = traits;
            d["sps"] = w.SplashSupp;
            d["dmn"] = w.DispMin;
            d["dmx"] = w.DispMax;
            d["pr"] = new Dictionary<string, double>(w.Params);
            d["aps"] = aps;
            list.Add(d);
        }
        return list;
    }

    static int[] AllowedVets(string xpPack)
    {
        string p = xpPack ?? "";
        if (p.IndexOf("avion", StringComparison.OrdinalIgnoreCase) >= 0 ||
            p.IndexOf("SF_v2", StringComparison.OrdinalIgnoreCase) >= 0)
            return new int[] { 1, 2, 3 };
        return new int[] { 0, 1, 2, 3 };
    }

    static int DefaultVet(int[] allowed, List<UnitDivisionMembership> divisions)
    {
        int fallback = allowed == null || allowed.Length == 0 ? 0 : allowed[0];
        int best = -1;
        if (divisions != null && allowed != null)
        foreach (UnitDivisionMembership m in divisions)
        {
            if (m == null || m.XpMul == null) continue;
            for (int i = 0; i < allowed.Length; i++)
            {
                int lv = allowed[i];
                if (lv >= 0 && lv < m.XpMul.Length && m.XpMul[lv] > 0)
                {
                    if (best < 0 || lv < best) best = lv;
                    break;
                }
            }
        }
        return best < 0 ? fallback : best;
    }

    static string ArmorFamily(string front)
    {
        if (string.IsNullOrEmpty(front)) return null;
        string s = front;
        const string prefix = "ResistanceFamily_";
        if (s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) s = s.Substring(prefix.Length);
        int colon = s.IndexOf(':');
        if (colon >= 0) s = s.Substring(0, colon);
        return string.IsNullOrEmpty(s) ? null : s.ToLowerInvariant();
    }

    static object N(string s)
    {
        double v;
        return double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? (object)v : null;
    }

    static object ArmorN(string s)
    {
        if (string.IsNullOrEmpty(s)) return null;
        int colon = s.IndexOf(':');
        if (colon >= 0) s = s.Substring(colon + 1);
        return N(s);
    }

    static bool Bool(string s)
    {
        return string.Equals(s, "true", StringComparison.OrdinalIgnoreCase) || s == "1";
    }
}
