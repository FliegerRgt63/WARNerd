using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

// =====================================================================
// 单位详情：左列表 + 右详情（线框）；“对比…”按钮预留
// =====================================================================
public class UnitPage : Page
{
    readonly AppForm app;
    Button btnCompare;
    Endfield.InputBox search;
    ComboBox cmbCountry, cmbFactory;
    UnitDetailPanel detail;
    UnitDetailWebPanel webDetail;
    bool webFallback;
    bool sidebarCollapsed;
    string lastShownId;
    SnapshotBundle bundle;
    readonly List<PatchNotesCore.UnitInfo> all = new List<PatchNotesCore.UnitInfo>();
    readonly List<PatchNotesCore.UnitInfo> view = new List<PatchNotesCore.UnitInfo>();
    Dictionary<string, double[]> thresholds;
    int selected = -1;
    int scroll = 0;
    int maxScroll = 0;
    Rectangle listRect;
    int rowH = 52;
    bool suppressFilter;
    Rectangle clearHit = Rectangle.Empty;
    ToolTip tip;
    int tipIndex = -1;
    string tipText;
    bool ensureOnDraw;
    Rectangle scrollTrack = Rectangle.Empty;
    Rectangle scrollThumb = Rectangle.Empty;
    bool dragScroll;
    bool suppressClick;
    int dragOffsetY;
    Rectangle lastScrollVisual = Rectangle.Empty;
    static string divIndexVersion;
    static Dictionary<string, List<DivisionItem>> divIndex;
    static Dictionary<string, List<UnitDivisionMembership>> webDivIndex;
    static string divIndexStatus = "";

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);
    const int EM_SETCUEBANNER = 0x1501;

    public override Control PreferredFocus
    {
        get { return !sidebarCollapsed && search != null && search.Visible ? (Control)search.Box : null; }
    }

    public UnitPage(AppForm a) : base("单位详情")
    {
        app = a;
        btnCompare = Mbtn("对比…", 90, delegate { OpenCompare(); });

        search = new Endfield.InputBox();
        search.BackColor = Endfield.BgBase;
        search.Box.Font = Endfield.FSmall;
        search.Box.Enter += delegate { CloseTransientDetails(); };
        search.Box.TextChanged += delegate { if (!suppressFilter) { CloseTransientDetails(); Filter(); } };
        Controls.Add(search);

        cmbCountry = MakeCombo();
        cmbFactory = MakeCombo();
        cmbCountry.Enter += delegate { CloseTransientDetails(); };
        cmbFactory.Enter += delegate { CloseTransientDetails(); };
        cmbCountry.SelectedIndexChanged += delegate { if (!suppressFilter) Filter(); };
        cmbFactory.SelectedIndexChanged += delegate { if (!suppressFilter) Filter(); };

        detail = new UnitDetailPanel();
        detail.BackColor = Endfield.BgBase;
        detail.Visible = false;
        Controls.Add(detail);

        webDetail = new UnitDetailWebPanel();
        webDetail.SetTheme(Endfield.Wuling);
        webDetail.SetLang(AppState.DetailEnglish);
        webDetail.FallbackNeeded += delegate { BeginInvoke(new Action(UseGdiFallback)); };
        webDetail.CompareRequested += delegate(object sender, string id) { OpenCompare(id); };
        Controls.Add(webDetail);

        tip = new ToolTip();
        tip.InitialDelay = 450;
        tip.ReshowDelay = 80;
        tip.AutoPopDelay = 6000;
        tip.ShowAlways = false;

        SetCue(search.Box, AppState.DetailEnglish ? "Search unit name, ID or country" : "搜索单位名称、代码或国家");
        ReloadForVersion();
    }

    ComboBox MakeCombo()
    {
        ComboBox c = new ComboBox();
        c.DropDownStyle = ComboBoxStyle.DropDownList;
        c.BackColor = Endfield.BgLayer1;
        c.ForeColor = Endfield.Txt;
        c.FlatStyle = FlatStyle.Flat;
        c.Font = Endfield.FTiny;
        Controls.Add(c);
        return c;
    }

    static void SetCue(TextBox box, string text)
    {
        if (box == null) return;
        try { SendMessage(box.Handle, EM_SETCUEBANNER, (IntPtr)1, text); }
        catch { }
    }

    void CloseTransientDetails()
    {
        if (detail != null) detail.CloseTransient();
        if (webDetail != null && !webFallback) webDetail.CloseTransient();
    }

    public void ReloadForVersion()
    {
        string keepId = CurrentId();
        bundle = SnapshotService.LoadCache(AppState.CurrentVersion);
        if (bundle == null) bundle = SnapshotService.LoadDir(DivisionCatalog.VersionDir);
        all.Clear();
        if (bundle != null && bundle.Data != null)
        {
            string dir = string.IsNullOrEmpty(bundle.SourceDir) ? DivisionCatalog.VersionDir : bundle.SourceDir;
            try
            {
                if (bundle.Data.Traits.Spec.Count == 0 && !string.IsNullOrEmpty(dir))
                    PatchNotesCore.ParseTraits(new PatchNotesCore.DirSrc(dir), bundle.Data);
            }
            catch { }
            try
            {
                if (bundle.Data.TierOpticsV.Count == 0 && !string.IsNullOrEmpty(dir))
                    PatchNotesCore.ParseTiers(new PatchNotesCore.DirSrc(dir), bundle.Data);
            }
            catch { }

            foreach (PatchNotesCore.UnitInfo u in bundle.Data.Units.Values) all.Add(u);
            all.Sort(delegate(PatchNotesCore.UnitInfo x, PatchNotesCore.UnitInfo y)
            {
                return string.Compare(x.Display(bundle.Tokens), y.Display(bundle.Tokens), StringComparison.CurrentCulture);
            });
            thresholds = UnitDetailPanel.ComputeThresholds(all);
        }
        FillFilters();
        Filter();
        if (view.Count > 0)
        {
            bool ok = !string.IsNullOrEmpty(keepId) && SelectById(keepId);
            if (!ok && string.IsNullOrEmpty(keepId)) ok = SelectById("Unit_M1A1_Abrams_US");
            if (!ok) selected = 0;
        }
        else selected = -1;
        scroll = 0;
        ensureOnDraw = true;
        ClearTip();
        EnsureSelectedVisible();
        ShowDetail();
        LayoutPanels();
        Invalidate();
    }

    void FillFilters()
    {
        string c = cmbCountry.SelectedItem as string;
        string f = cmbFactory.SelectedItem as string;
        SortedSet<string> countries = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        SortedSet<string> factories = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (PatchNotesCore.UnitInfo u in all)
        {
            if (!string.IsNullOrEmpty(u.Country)) countries.Add(CountryLabel(u.Country));
            if (!string.IsNullOrEmpty(u.Factory)) factories.Add(FactoryLabel(u.Factory));
        }
        suppressFilter = true;
        cmbCountry.Items.Clear(); cmbCountry.Items.Add(AllCountry);
        foreach (string s in countries) cmbCountry.Items.Add(s);
        cmbFactory.Items.Clear(); cmbFactory.Items.Add(AllFactory);
        foreach (string s in factories) cmbFactory.Items.Add(s);
        cmbCountry.SelectedItem = c != null && cmbCountry.Items.Contains(c) ? c : AllCountry;
        cmbFactory.SelectedItem = f != null && cmbFactory.Items.Contains(f) ? f : AllFactory;
        suppressFilter = false;
    }

    string CurrentId()
    {
        return selected >= 0 && selected < view.Count ? view[selected].Id : null;
    }

    bool SelectById(string id)
    {
        if (string.IsNullOrEmpty(id)) return false;
        for (int i = 0; i < view.Count; i++)
            if (view[i].Id == id) { selected = i; return true; }
        return false;
    }

    void Filter()
    {
        Filter(CurrentId());
    }

    void Filter(string keepId)
    {
        string q = search == null ? "" : search.Text.Trim().ToLowerInvariant();
        string country = cmbCountry == null ? null : cmbCountry.SelectedItem as string;
        string factory = cmbFactory == null ? null : cmbFactory.SelectedItem as string;
        view.Clear();
        foreach (PatchNotesCore.UnitInfo u in all)
        {
            if (!IsAllCountry(country) && !string.Equals(CountryLabel(u.Country), country, StringComparison.OrdinalIgnoreCase)) continue;
            if (!IsAllFactory(factory) && !string.Equals(FactoryLabel(u.Factory), factory, StringComparison.OrdinalIgnoreCase)) continue;
            if (q.Length > 0)
            {
                string name = u.Display(bundle == null ? null : bundle.Tokens).ToLowerInvariant();
                string countryLabel = CountryLabel(u.Country).ToLowerInvariant();
                if (name.IndexOf(q, StringComparison.Ordinal) < 0 &&
                    (u.Id ?? "").ToLowerInvariant().IndexOf(q, StringComparison.Ordinal) < 0 &&
                    (u.Country ?? "").ToLowerInvariant().IndexOf(q, StringComparison.Ordinal) < 0 &&
                    countryLabel.IndexOf(q, StringComparison.Ordinal) < 0)
                    continue;
            }
            view.Add(u);
        }
        bool restored = !string.IsNullOrEmpty(keepId) && SelectById(keepId);
        if (!restored) selected = view.Count > 0 ? 0 : -1;
        scroll = 0;
        if (view.Count == 0)
        {
            maxScroll = 0;
            scrollTrack = Rectangle.Empty;
            scrollThumb = Rectangle.Empty;
        }
        ensureOnDraw = true;
        ClearTip();
        EnsureSelectedVisible();
        ShowDetail();
        Invalidate();
    }

    void EnsureSelectedVisible()
    {
        if (selected < 0 || listRect.Height <= 0) return;
        int contentH = view.Count * rowH;
        maxScroll = Math.Max(0, contentH - listRect.Height);
        int top = selected * rowH;
        int bottom = top + rowH;
        if (top < scroll) scroll = top;
        else if (bottom > scroll + listRect.Height) scroll = bottom - listRect.Height;
        if (scroll < 0) scroll = 0;
        if (scroll > maxScroll) scroll = maxScroll;
    }

    void ClearFilters()
    {
        suppressFilter = true;
        if (search != null) search.Text = "";
        if (cmbCountry != null) cmbCountry.SelectedItem = AllCountry;
        if (cmbFactory != null) cmbFactory.SelectedItem = AllFactory;
        suppressFilter = false;
        Filter();
    }

    bool FilterActive()
    {
        string country = cmbCountry == null ? null : cmbCountry.SelectedItem as string;
        string factory = cmbFactory == null ? null : cmbFactory.SelectedItem as string;
        return (search != null && search.Text.Trim().Length > 0) ||
            (!IsAllCountry(country)) || (!IsAllFactory(factory));
    }

    void ShowDetail()
    {
        if (detail == null) return;
        if (selected < 0 || selected >= view.Count)
        {
            detail.Clear();
            if (webDetail != null && !webFallback) webDetail.Clear();
            lastShownId = null;
            return;
        }
        PatchNotesCore.UnitInfo u = view[selected];
        List<PatchNotesCore.WeaponSig> ws = null;
        if (bundle != null && bundle.Data != null) bundle.Data.Weapons.TryGetValue(u.Id, out ws);
        if (bundle == null || bundle.Data == null) return;
        detail.SetUnit(u.Display(bundle.Tokens), u, ws, thresholds, AppState.DetailEnglish,
            bundle.Data.TierOpticsV, bundle.Data.TierOpticsL,
            bundle.Data.TierOpticsAirV, bundle.Data.TierOpticsAirL,
            bundle.Data.TierStealthV, bundle.Data.TierStealthL,
            bundle.Data.TierAgilityV, bundle.Data.TierAgilityL,
            bundle.Data.Traits);
        List<DivisionItem> divs;
        List<UnitDivisionMembership> webDivs;
        string divStatus;
        AvailableDivisions(u.Id, out divs, out webDivs, out divStatus);
        detail.SetAvailableDivisions(divs, divStatus);
        if (webDetail != null && !webFallback)
        {
            bool preserve = string.Equals(lastShownId, u.Id, StringComparison.Ordinal);
            Dictionary<string, object> dto = UnitDetailDtoBuilder.Build(u, bundle.Tokens, ws, webDivs, divStatus);
            webDetail.SetUnit(dto, preserve);
        }
        lastShownId = u.Id;
    }

    void UseGdiFallback()
    {
        if (webFallback || IsDisposed) return;
        webFallback = true;
        try
        {
            if (webDetail != null) { Controls.Remove(webDetail); webDetail.Dispose(); webDetail = null; }
        }
        catch { }
        if (detail != null) { detail.Visible = true; detail.BringToFront(); }
        ShowDetail();
        LayoutPanels();
        Invalidate();
    }

    public string DebugDivisionIndex(string unitId)
    {
        EnsureDivisionIndex();
        List<DivisionItem> hits;
        int n = divIndex == null ? 0 : divIndex.Count;
        int hit = divIndex != null && divIndex.TryGetValue(DeckUnitId(unitId), out hits) ? hits.Count : 0;
        string sample = "";
        if (divIndex != null && divIndex.Count > 0)
            foreach (string k in divIndex.Keys) { sample = k; break; }
        return "ver=" + AppState.CurrentVersion + " status=" + divIndexStatus + " units=" + n +
            " hit=" + hit + " sample=" + sample + " src=" + DivisionCatalog.SourceLabel;
    }

    void AvailableDivisions(string unitId, out List<DivisionItem> divisions, out List<UnitDivisionMembership> web, out string status)
    {
        divisions = new List<DivisionItem>();
        web = new List<UnitDivisionMembership>();
        status = "";
        EnsureDivisionIndex();
        status = divIndexStatus;
        List<DivisionItem> hit;
        if (divIndex != null && divIndex.TryGetValue(DeckUnitId(unitId), out hit))
            divisions.AddRange(hit);
        List<UnitDivisionMembership> wh;
        if (webDivIndex != null && webDivIndex.TryGetValue(DeckUnitId(unitId), out wh))
            web.AddRange(wh);
    }

    static void AddWebMembership(string unitId, DivisionItem d, UnitRulePack r, bool asTransport)
    {
        if (string.IsNullOrEmpty(unitId) || d == null || r == null) return;
        string key = DeckUnitId(unitId);
        List<UnitDivisionMembership> list;
        if (!webDivIndex.TryGetValue(key, out list))
        {
            list = new List<UnitDivisionMembership>();
            webDivIndex[key] = list;
        }
        UnitDivisionMembership existing = list.Find(delegate(UnitDivisionMembership x) { return x.Division.Id == d.Id; });
        if (existing != null)
        {
            if (!asTransport)
            {
                existing.AsTransport = false;
                existing.MaxPack = r.MaxPack;
                existing.PerPack = r.PerPack;
                existing.XpMul = r.XpMul ?? new double[0];
            }
            return;
        }
        UnitDivisionMembership m = new UnitDivisionMembership();
        m.Division = d;
        m.MaxPack = r.MaxPack;
        m.PerPack = r.PerPack;
        m.XpMul = r.XpMul ?? new double[0];
        m.AsTransport = asTransport;
        list.Add(m);
    }

    static string DeckUnitId(string id)
    {
        return string.IsNullOrEmpty(id) ? "" : (id.StartsWith("Unit_", StringComparison.Ordinal) ? id.Substring(5) : id);
    }

    static void EnsureDivisionIndex()
    {
        string ver = AppState.CurrentVersion;
        if (divIndexVersion == ver && divIndex != null) return;
        divIndexVersion = ver;
        divIndex = new Dictionary<string, List<DivisionItem>>(StringComparer.OrdinalIgnoreCase);
        webDivIndex = new Dictionary<string, List<UnitDivisionMembership>>(StringComparer.OrdinalIgnoreCase);
        divIndexStatus = "";
        List<DivisionItem> divisions = DivisionCatalog.LoadForSnapshot(ver);
        if (divisions == null || divisions.Count == 0)
        {
            divIndexStatus = "师团数据不可用";
            return;
        }
        int failed = 0;
        foreach (DivisionItem d in divisions)
        {
            string err;
            List<Slot> slots = DeckService.LoadSlots(d, out err);
            if (slots == null) { failed++; continue; }
            foreach (Slot s in slots)
            {
                if (s.Pool == null) continue;
                foreach (PoolUnit p in s.Pool)
                {
                    if (string.IsNullOrEmpty(p.UnitId)) continue;
                    string key = DeckUnitId(p.UnitId);
                    List<DivisionItem> list;
                    if (!divIndex.TryGetValue(key, out list))
                    {
                        list = new List<DivisionItem>();
                        divIndex[key] = list;
                    }
                    if (!list.Exists(delegate(DivisionItem x) { return x.Id == d.Id; })) list.Add(d);
                }
            }
            Dictionary<string, UnitRulePack> rawRules = DivisionCatalog.LoadUnitRules(d);
            if (rawRules != null)
                foreach (KeyValuePair<string, UnitRulePack> rk in rawRules)
                {
                    AddWebMembership(rk.Key, d, rk.Value, false);
                    foreach (string tid in rk.Value.Transports) AddWebMembership(tid, d, rk.Value, true);
                }
        }
        if (failed > 0)
        {
            divIndexStatus = "师团数据不可用";
            divIndex.Clear();
            return;
        }
        foreach (List<DivisionItem> list in divIndex.Values)
            list.Sort(delegate(DivisionItem a, DivisionItem b) { return string.Compare(a.Zh, b.Zh, StringComparison.CurrentCulture); });
        if (webDivIndex != null)
            foreach (List<UnitDivisionMembership> list in webDivIndex.Values)
                list.Sort(delegate(UnitDivisionMembership a, UnitDivisionMembership b) { return string.Compare(a.Division.Zh, b.Division.Zh, StringComparison.CurrentCulture); });
    }

    void OpenCompare() { OpenCompare(null); }

    void OpenCompare(string id)
    {
        if (string.IsNullOrEmpty(id) && selected >= 0 && selected < view.Count) id = view[selected].Id;
        app.ShowCompare(id);
    }

    public bool SidebarCollapsed { get { return sidebarCollapsed; } }
    public void ToggleSidebar() { SetSidebarCollapsed(!sidebarCollapsed); }
    public void SetSidebarCollapsed(bool collapsed)
    {
        if (sidebarCollapsed == collapsed) return;
        sidebarCollapsed = collapsed;
        CloseTransientDetails();
        LayoutPanels();
        if (app != null) app.RefreshSidebarChrome();
        Invalidate();
    }

    int U(int designPixels)
    {
#if DPI_CANDIDATE
        return (designPixels * DeviceDpi + 48) / 96;
#else
        return designPixels;
#endif
    }
    int ContentTop { get { return U(webFallback ? 44 : 12); } }
    Rectangle RosterBounds()
    {
        return new Rectangle(U(28), ContentTop, U(318), Math.Max(1, ClientSize.Height - U(40) - ContentTop));
    }
#if DPI_CANDIDATE
    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        LayoutPanels();
        Invalidate(true);
    }
#endif

    void LayoutPanels()
    {
        int top = ContentTop, bottom = ClientSize.Height - U(40);
        int nextHeight = U(52);
        if (nextHeight != rowH) {
            scroll = (int)(((long)scroll * nextHeight + rowH / 2) / rowH);
            rowH = nextHeight;
            lastScrollVisual = Rectangle.Empty;
        }
        if (btnCompare != null)
        {
            btnCompare.Visible = webFallback;
            if (webFallback) btnCompare.SetBounds(ClientSize.Width - U(118), U(6), U(90), U(30));
        }

        if (!sidebarCollapsed)
        {
            if (search != null) search.Visible = true;
            if (cmbCountry != null) cmbCountry.Visible = true;
            if (cmbFactory != null) cmbFactory.Visible = true;
            Rectangle left = RosterBounds();
            if (search != null) search.SetBounds(left.X + U(12), top + U(38), left.Width - U(24), U(28));
            if (cmbCountry != null) cmbCountry.SetBounds(left.X + U(12), top + U(74), U(141), U(24));
            if (cmbFactory != null) cmbFactory.SetBounds(left.X + U(157), top + U(74), U(141), U(24));
            Rectangle bounds = new Rectangle(left.Right, top, ClientSize.Width - left.Right - U(28), bottom - top);
            if (detail != null) detail.Bounds = bounds;
            if (webDetail != null) webDetail.Bounds = bounds;
        }
        else
        {
            if (search != null) search.Visible = false;
            if (cmbCountry != null) cmbCountry.Visible = false;
            if (cmbFactory != null) cmbFactory.Visible = false;
            Rectangle bounds = new Rectangle(U(28), top, ClientSize.Width - U(56), bottom - top);
            if (detail != null) detail.Bounds = bounds;
            if (webDetail != null) webDetail.Bounds = bounds;
        }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible && webDetail != null)
        {
            try { BeginInvoke(new Action(delegate { if (webDetail != null) webDetail.EnsureStarted(); })); } catch { }
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutPanels();
    }

    int RowAt(Point p)
    {
        if (!listRect.Contains(p)) return -1;
        int i = (p.Y - listRect.Y + scroll) / rowH;
        if (i < 0 || i >= view.Count) return -1;
        int rowY = listRect.Y + i * rowH - scroll;
        if (rowY + rowH <= listRect.Top || rowY >= listRect.Bottom) return -1;
        return i;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left) CloseTransientDetails();
        if (e.Button != MouseButtons.Left) return;
        if (scrollThumb.Contains(e.Location))
        {
            dragScroll = true;
            suppressClick = true;
            dragOffsetY = e.Y - scrollThumb.Y;
            Capture = true;
            ClearTip();
            return;
        }
        if (scrollTrack.Contains(e.Location) && maxScroll > 0)
        {
            int th = Math.Max(1, scrollThumb.Height);
            int y = e.Y - th / 2;
            SetScrollFromThumb(y);
            dragScroll = true;
            suppressClick = true;
            dragOffsetY = th / 2;
            Capture = true;
            ClearTip();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (dragScroll)
        {
            dragScroll = false;
            Capture = false;
            Invalidate();
        }
    }

    void SetScrollFromThumb(int thumbY)
    {
        ensureOnDraw = false;
        if (scrollTrack.Height <= 0 || scrollThumb.Height <= 0) return;
        int travel = Math.Max(1, scrollTrack.Height - scrollThumb.Height);
        int y = thumbY;
        if (y < scrollTrack.Y) y = scrollTrack.Y;
        if (y > scrollTrack.Bottom - scrollThumb.Height) y = scrollTrack.Bottom - scrollThumb.Height;
        scroll = (int)Math.Round((double)(y - scrollTrack.Y) * maxScroll / travel);
        if (scroll < 0) scroll = 0;
        if (scroll > maxScroll) scroll = maxScroll;
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        CloseTransientDetails();
        bool wasScroll = suppressClick;
        suppressClick = false;
        if (wasScroll) return;
        if (clearHit.Contains(e.Location)) { ClearFilters(); return; }
        int i = RowAt(e.Location);
        if (i >= 0)
        {
            selected = i;
            ClearTip();
            ShowDetail();
            Invalidate();
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (listRect.Contains(e.Location) && maxScroll > 0)
        {
            ensureOnDraw = false;
            scroll -= (e.Delta / 120) * 3 * rowH;
            if (scroll < 0) scroll = 0;
            if (scroll > maxScroll) scroll = maxScroll;
            ClearTip();
            Invalidate();
            return;
        }
        base.OnMouseWheel(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragScroll)
        {
            SetScrollFromThumb(e.Y - dragOffsetY);
            ClearTip();
            Invalidate();
            return;
        }
        UpdateTip(e.Location);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        ClearTip();
    }

    void UpdateTip(Point p)
    {
        if (tip == null || view.Count == 0 || !listRect.Contains(p))
        {
            ClearTip();
            return;
        }
        int i = RowAt(p);
        if (i < 0 || i >= view.Count) { ClearTip(); return; }
        string name = view[i].Display(bundle == null ? null : bundle.Tokens);
        UnitCols c = Columns(new Rectangle(listRect.X, listRect.Y, listRect.Width, rowH));
        int need = TextRenderer.MeasureText(name, Endfield.FBold).Width;
        if (need <= c.NameW) { ClearTip(); return; }
        if (i == tipIndex && name == tipText) return;
        tipIndex = i;
        tipText = name;
        tip.SetToolTip(this, name);
    }

    void ClearTip()
    {
        if (tip != null && (tipIndex >= 0 || tipText != null)) tip.SetToolTip(this, "");
        tipIndex = -1;
        tipText = null;
    }

    struct UnitCols
    {
        public int NameX, NameW, CountryX, CountryW, FactoryX, FactoryW, PriceX, PriceW;
        public int BadgeX, BadgeY, BadgeW, BadgeH;
    }

    UnitCols Columns(Rectangle row)
    {
        UnitCols c = new UnitCols();
        int pad = U(10), priceW = U(64);
        c.NameX = row.X + pad;
        c.PriceW = priceW;
        c.PriceX = row.Right - pad - priceW;
        c.BadgeW = U(32);
        c.BadgeH = U(17);
        c.BadgeX = c.PriceX - U(9) - c.BadgeW;
        c.BadgeY = row.Y + U(7);
        c.NameW = Math.Max(U(48), c.BadgeX - U(8) - c.NameX);
        c.CountryX = c.NameX;
        c.CountryW = Math.Max(40, c.PriceX - 8 - c.CountryX);
        c.FactoryX = c.CountryX;
        c.FactoryW = c.CountryW;
        return c;
    }

    static bool EnPage { get { return AppState.DetailEnglish; } }
    static string AllCountry { get { return EnPage ? "ALL COUNTRIES" : "全部国家"; } }
    static string AllFactory { get { return EnPage ? "ALL TABS" : "全部栏位"; } }
    static bool IsAllCountry(string v) { return string.IsNullOrEmpty(v) || v == "全部国家" || v == "ALL COUNTRIES"; }
    static bool IsAllFactory(string v) { return string.IsNullOrEmpty(v) || v == "全部栏位" || v == "ALL TABS"; }

    static string CountryLabel(string code)
    {
        if (string.IsNullOrEmpty(code)) return "—";
        string v;
        if (EnPage && UnitDetailPanel.EN.TryGetValue(code, out v) && !string.IsNullOrEmpty(v)) return v;
        if (UnitDetailPanel.CN.TryGetValue(code, out v) && !string.IsNullOrEmpty(v)) return v;
        return code;
    }

    static string FactoryLabel(string code)
    {
        if (string.IsNullOrEmpty(code)) return "—";
        if (EnPage) return code; // inspector's short labels (TNK/INF/LOG/AA...) are already clear
        string v;
        if (UnitDetailPanel.FAC_CN.TryGetValue(code, out v) && !string.IsNullOrEmpty(v)) return v;
        return code;
    }

    static string PriceLabel(string price)
    {
        return string.IsNullOrEmpty(price) ? "—" : price.Trim();
    }

    static TextFormatFlags CellFlags(bool right)
    {
        return TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsClipping |
            (right ? TextFormatFlags.Right : 0);
    }

    void DrawHeader(Graphics g, Rectangle list)
    {
        int y = list.Y - U(26);
        Wf.T(g, EnPage ? "UNIT / COUNTRY · TAB" : "单位 / 国家 · 栏位", Endfield.FTiny, Endfield.Txt2,
            new Rectangle(list.X + U(10), y, list.Width - U(90), U(20)), CellFlags(false));
        Wf.T(g, EnPage ? "CP" : "费用 CP", Endfield.FTiny, Endfield.Txt2,
            new Rectangle(list.Right - U(74), y, U(64), U(20)), CellFlags(true));
    }

    void DrawRow(Graphics g, Rectangle row, PatchNotesCore.UnitInfo u, bool on, bool alt)
    {
        if (on) Wf.FillCard(g, row, Endfield.Accent, 28);
        else if (alt) using (SolidBrush b = new SolidBrush(Endfield.BgLayer2)) g.FillRectangle(b, row);
        bool pact = string.Equals(u.Coalition, "PACT", StringComparison.OrdinalIgnoreCase);
        Color bar = on ? Endfield.Accent : (pact ? Color.FromArgb(255, 107, 97) : Color.FromArgb(88, 166, 255));
        using (SolidBrush b = new SolidBrush(bar)) g.FillRectangle(b, row.X, row.Y, 4, row.Height);
        UnitCols c = Columns(row);
        Color fg = on ? Endfield.Accent : Endfield.Txt;
        Color sub = on ? Endfield.Txt : Endfield.Txt2;
        string name = u.Display(bundle == null ? null : bundle.Tokens);
        Wf.T(g, name, Endfield.FBold, fg, new Rectangle(c.NameX, row.Y + U(5), c.NameW, U(21)), CellFlags(false));
        UnitRoleBadge.Draw(g, u, new Rectangle(c.BadgeX, c.BadgeY, c.BadgeW, c.BadgeH), fg);
        Wf.T(g, "CP", Endfield.FTiny, Endfield.Txt2, new Rectangle(c.PriceX, row.Y + U(5), c.PriceW, U(15)), CellFlags(true));
        string meta = CountryLabel(u.Country) + " · " + FactoryLabel(u.Factory);
        Wf.T(g, meta, Endfield.FSmall, sub, new Rectangle(c.CountryX, row.Y + U(27), c.CountryW, U(18)), CellFlags(false));
        Wf.T(g, PriceLabel(u.Price), Endfield.FL1B, fg, new Rectangle(c.PriceX, row.Y + U(24), c.PriceW, U(23)), CellFlags(true));
    }

    protected override void Draw(Graphics g, Rectangle r)
    {
        // The global breadcrumb already names the page; WebView2 mode has no native toolbar row.
        int top = ContentTop, bottom = ClientSize.Height - U(40);
        Rectangle left = RosterBounds();
        if (!sidebarCollapsed)
        {
            Wf.FillCard(g, left, Endfield.BgLayer1, 208);
            Endfield.StrokeRect(g, left, Endfield.Line1);
            Wf.T(g, EnPage ? "UNIT INDEX" : "单位列表", Endfield.FTinyL, Endfield.Accent, left.X + U(12), left.Y + U(9));
            Wf.T(g, (EnPage ? "RESULTS " : "结果 ") + view.Count + " / " + all.Count, Endfield.FTiny, Endfield.Txt2,
                new Rectangle(left.Right - U(170), left.Y + U(10), U(156), U(18)), TextFormatFlags.Right | TextFormatFlags.EndEllipsis);

            int listTop = left.Y + U(130);
            listRect = new Rectangle(left.X + U(8), listTop, left.Width - U(28), Math.Max(1, left.Bottom - listTop - U(8)));
            int contentH = view.Count * rowH;
            maxScroll = Math.Max(0, contentH - listRect.Height);
            if (scroll < 0) scroll = 0;
            if (scroll > maxScroll) scroll = maxScroll;
            clearHit = Rectangle.Empty;
            if (ensureOnDraw)
            {
                EnsureSelectedVisible();
                ensureOnDraw = false;
            }

            DrawHeader(g, listRect);
            if (lastScrollVisual.Width > 0)
            {
                using (SolidBrush b = new SolidBrush(Endfield.BgLayer1)) g.FillRectangle(b, lastScrollVisual);
                lastScrollVisual = Rectangle.Empty;
            }

            if (view.Count == 0)
            {
                Wf.T(g, all.Count == 0 ? "当前快照没有单位" : "没有匹配的单位", Endfield.FSmall, Endfield.Txt2,
                    new Rectangle(listRect.X + 18, listRect.Y + 18, listRect.Width - 36, 24),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                if (FilterActive())
                {
                    Rectangle cr = new Rectangle(listRect.X + U(18), listRect.Y + U(50), U(110), U(26));
                    Wf.FillCard(g, cr, Endfield.BgLayer2, 220);
                    Endfield.StrokeRect(g, cr, Endfield.Line1);
                    Wf.T(g, "清除筛选", Endfield.FSmall, Endfield.Txt,
                        new Rectangle(cr.X + 8, cr.Y, cr.Width - 16, cr.Height),
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                    clearHit = cr;
                }
            }

            GraphicsState st = g.Save();
            g.SetClip(listRect, CombineMode.Intersect);
            for (int i = 0; i < view.Count; i++)
            {
                int y = listRect.Y + i * rowH - scroll;
                if (y + rowH <= listRect.Top || y >= listRect.Bottom) continue;
                DrawRow(g, new Rectangle(listRect.X, y, listRect.Width, rowH), view[i], i == selected, i % 2 == 1);
            }
            g.Restore(st);

            scrollTrack = Rectangle.Empty;
            scrollThumb = Rectangle.Empty;
            if (maxScroll > 0)
            {
                int th = Math.Max(24, (int)((long)listRect.Height * listRect.Height / Math.Max(1, contentH)));
                th = Math.Min(th, listRect.Height);
                int sy = listRect.Y + (int)((long)(listRect.Height - th) * scroll / Math.Max(1, maxScroll));
                scrollTrack = new Rectangle(left.Right - U(14), listRect.Y, U(10), listRect.Height);
                scrollThumb = new Rectangle(scrollTrack.X, sy, scrollTrack.Width, th);
                using (SolidBrush b = new SolidBrush(Endfield.BgLayer2)) g.FillRectangle(b, scrollTrack);
                using (SolidBrush b = new SolidBrush(Endfield.Txt2)) g.FillRectangle(b, scrollThumb);
                lastScrollVisual = scrollTrack;
            }
        }
        else
        {
            listRect = Rectangle.Empty;
            scrollTrack = Rectangle.Empty;
            scrollThumb = Rectangle.Empty;
            clearHit = Rectangle.Empty;
            maxScroll = 0;
            ensureOnDraw = false;
            if (lastScrollVisual.Width > 0)
            {
                using (SolidBrush b = new SolidBrush(Endfield.BgBase)) g.FillRectangle(b, lastScrollVisual);
                lastScrollVisual = Rectangle.Empty;
            }
            ClearTip();
        }

        int footerX = sidebarCollapsed ? U(28) : left.Right + U(16);
        Wf.T(g, EnPage ? "Detail cards scroll; source: " + (bundle == null || string.IsNullOrEmpty(bundle.SourceDir) ? "unbound" : Path.GetFileName(bundle.SourceDir)) + ". Groups: armor / mobility / optics / other / air / weapons."
            : "详情卡片可直接滚动；" + (bundle == null || string.IsNullOrEmpty(bundle.SourceDir) ? "数据源未绑定" : "数据源：" + Path.GetFileName(bundle.SourceDir)) + "；对照 Inspector 的装甲/机动/侦测/其他/飞行/武器分组。", Endfield.FTiny,
            Endfield.Txt2, new Rectangle(footerX, ClientSize.Height - U(28), ClientSize.Width - footerX - U(28), U(18)),
            TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
    }

    public string DebugState()
    {
        return "count=" + view.Count + " selected=" + (CurrentId() ?? "-") + " scroll=" + scroll +
            " max=" + maxScroll + " trackH=" + scrollTrack.Height + " thumbH=" + scrollThumb.Height +
            " query=" + (search == null ? "" : search.Text);
    }

    public void DebugSetScrollPixel(int value) { scroll = Math.Max(0, Math.Min(value, Math.Max(0, maxScroll))); Invalidate(); }

#if DPI_CANDIDATE
    internal string AuditPartialClick()
    {
        if (view.Count < 2 || maxScroll != 2) throw new InvalidOperationException("Expected two pixel overflow: "+DebugClipProbe());
        int x = listRect.Left + U(16), y = listRect.Top + 1;
        OnMouseWheel(new MouseEventArgs(MouseButtons.None,0,x,y,-120));
        Update();
        if (scroll != 2) throw new InvalidOperationException("Wheel " + DebugClipProbe());
        foreach(int i in new int[]{1,0}) {
            var e=new MouseEventArgs(MouseButtons.Left,1,x,y+i*rowH,0);
            OnMouseDown(e);
            OnMouseUp(e);
            OnMouseClick(e);
            Update();
            if(selected != i)throw new InvalidOperationException("Wrong row "+i+" "+DebugState());
        }
        return DebugClipProbe()+" "+DebugState();
    }
    internal int PartialHeightAdjustment { get { return view.Count*rowH-2-listRect.Height; } }

    internal string AuditRosterHits()
    {
        int old = scroll, probes = 0;
        int step = (52 * DeviceDpi + 48) / 96;
        if (rowH != step || listRect.Height < 1 || view.Count < 2 ||
            maxScroll != Math.Max(0, view.Count * step - listRect.Height))
            throw new InvalidOperationException("Roster layout: " + DebugState());
        try {
            foreach (int target in new int[] { 0, 2, step - 1, step, maxScroll / 2, maxScroll }) {
                DebugSetScrollPixel(target);
                Update();
                for (int y = -1; y <= listRect.Height; ++y) {
                    int expected = (scroll + y) / step;
                    if (y < 0 || y == listRect.Height || expected >= view.Count) expected = -1;
                    int actual = RowAt(new Point(listRect.Left + 5, listRect.Top + y));
                    if (actual != expected) throw new InvalidOperationException("Hit at " + y + " " + DebugClipProbe());
                    probes++;
                }
            }
            return "hits=" + probes + " row=" + step + " " + DebugClipProbe();
        } finally { DebugSetScrollPixel(old); Update(); }
    }
#endif

    public string DebugClipProbe()
    {
        int t = RowAt(new Point(listRect.X + 10, listRect.Y + 1));
        int b = RowAt(new Point(listRect.X + 10, listRect.Bottom - 2));
        int above = RowAt(new Point(listRect.X + 10, listRect.Y - 1));
        int below = RowAt(new Point(listRect.X + 10, listRect.Bottom));
        return "listY=" + listRect.Y + " listH=" + listRect.Height + " scroll=" + scroll +
            " max=" + maxScroll + " top=" + t + " bottom=" + b + " above=" + above + " below=" + below;
    }

    public string DebugCore()
    {
        return "count=" + view.Count + " selected=" + (CurrentId() ?? "-") + " scroll=" + scroll +
            " max=" + maxScroll + " query=" + (search == null ? "" : search.Text);
    }

    public UnitDetailPanel DetailForTest { get { return detail; } }
    public UnitDetailWebPanel WebDetailForTest { get { return webDetail; } }

    public void SetTheme(bool wuling) { if (webDetail != null) webDetail.SetTheme(wuling); }

    public bool WebReadyForShot { get { return webDetail != null && webDetail.IsReady; } }
    public string WebDtoForShot { get { return webDetail == null ? null : webDetail.LastUnitJson; } }
    public async Task<string> WebTextForShot()
    {
        return webDetail == null ? null : await webDetail.EvaluateAsync("document.body.innerText.slice(0,1200)");
    }
    public async Task<string> WebEvaluateForShot(string script)
    {
        return webDetail == null ? null : await webDetail.EvaluateAsync(script);
    }
    public void WebReloadForShot()
    {
        if (webDetail != null) webDetail.ReloadForTest();
    }
    public void WebFocusSearchForShot()
    {
        if (search != null && search.Box != null) search.Box.Focus();
    }
    public string WebStateForShot()
    {
        return webDetail == null ? "-" : webDetail.DebugState();
    }
    public bool WebFallbackForShot { get { return webFallback; } }
    public bool NativeCompareVisibleForTest { get { return btnCompare != null && btnCompare.Visible; } }
    public void ForceGdiFallbackForTest() { UseGdiFallback(); }

    public void ShutdownWebForTest()
    {
        webFallback = true;
        if (webDetail != null)
        {
            try { Controls.Remove(webDetail); webDetail.Dispose(); } catch { }
            webDetail = null;
        }
    }

    public bool SearchVisibleForTest { get { return search != null && search.Visible; } }
    public void SetScrollForTest(int value) { scroll = Math.Max(0, value); Invalidate(); }
    public async Task<byte[]> CaptureWebForShot()
    {
        if (webDetail == null) return null;
        byte[] png = await webDetail.CapturePreviewAsync();
        if (png == null) png = webDetail.CaptureWindowPng();
        return png;
    }
    public byte[] CaptureWebWindowForShot()
    {
        return webDetail == null ? null : webDetail.CaptureWindowPng();
    }
    public Rectangle WebBoundsForShot()
    {
        if (webDetail == null || FindForm() == null) return Rectangle.Empty;
        Point screen = webDetail.PointToScreen(Point.Empty);
        Point form = FindForm().Location;
        return new Rectangle(screen.X - form.X, screen.Y - form.Y, webDetail.Width, webDetail.Height);
    }

    public void SetEnglish(bool en) {
        if (detail != null) detail.SetLang(en);
        if (webDetail != null) webDetail.SetLang(en);
        if (btnCompare != null) btnCompare.Text = en ? "Compare…" : "对比…";
        SetCue(search.Box, en ? "Search unit name, ID or country" : "搜索单位名称、代码或国家");
        FillFilters();
        Filter();
        LayoutPanels();
    }

    public string DebugSelectUnit(string id)
    {
        if (!SelectById(id)) return "missing";
        selected = view.IndexOf(FindById(id));
        if (selected < 0) return "missing";
        EnsureSelectedVisible();
        ShowDetail();
        Invalidate();
        return "selected=" + id + " " + DebugCore();
    }

    PatchNotesCore.UnitInfo FindById(string id)
    {
        foreach (PatchNotesCore.UnitInfo u in view) if (u.Id == id) return u;
        return null;
    }

    public string DebugFilter(string q, string country, string factory)
    {
        suppressFilter = true;
        search.Text = q ?? "";
        if (country != null) {
            string want = CountryLabel(country);
            cmbCountry.SelectedItem = cmbCountry.Items.Contains(want) ? want : country;
        }
        if (factory != null) {
            string want = FactoryLabel(factory);
            cmbFactory.SelectedItem = cmbFactory.Items.Contains(want) ? want : factory;
        }
        suppressFilter = false;
        Filter();
        return DebugState();
    }

    public string DebugClearFilters()
    {
        ClearFilters();
        return DebugState();
    }

    public string DebugScrollDrag(int delta)
    {
        if (scrollThumb.Height > 0) SetScrollFromThumb(scrollThumb.Y + delta);
        Invalidate();
        return DebugState();
    }

}
// =====================================================================
// 师团组卡：左池 / 右组，AP 计量；导入入口预留
// =====================================================================
public class DeckPage : Page
{
    struct Hit
    {
        public Rectangle R;
        public int A;
        public int B;
        public int C;
    }

    readonly AppForm app;
    public string LastImportError;
    DivisionItem importOldDiv;
    Slot[] importOldSlots;
    int importOldActive;
    bool importHadBackup;
    bool importOldDirty, importOldShowDeck;
    string importOldQuery;
    int importOldPoolScroll, importOldDeckScroll;
    Button btnImport, btnExportCode, btnSave, btnDivision, btnLibrary;
    List<DivisionItem> divisions;
    DivisionItem division;
    Slot[] slots;
    int maxAP = 50;
    int activeSlot = 0;
    int poolScroll = 0;
    int poolMaxScroll = 0;
    int deckScroll = 0;
    int deckMaxScroll = 0;
    Rectangle poolRect;
    Rectangle deckRect;
    readonly List<Hit> plusHits = new List<Hit>();
    readonly List<Hit> minusHits = new List<Hit>();
    readonly List<Hit> tabHits = new List<Hit>();
    readonly List<Hit> trackHits = new List<Hit>();
    readonly List<Hit> vetHits = new List<Hit>();
    readonly List<Hit> transHits = new List<Hit>();
    readonly List<Hit> cardVetHits = new List<Hit>();
    readonly List<Hit> cardTransHits = new List<Hit>();
    Endfield.InputBox poolSearch;
    Button btnClearPool, btnPoolView, btnDeckView;
    readonly List<PoolUnit> poolView = new List<PoolUnit>();
    string poolQuery = "";
    bool narrowMode, showDeckPane;
    Rectangle poolTrack, poolThumb, deckTrack, deckThumb, clearSearchHit;
    bool dragPool, dragDeck, suppressClick;
    int dragPoolOffset, dragDeckOffset;
    ToolTip deckTip;
    Cols poolCols;
    bool dirty;
    UnitDeckWebPanel webDeck;
    bool webFallback;

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);
    const int EM_SETCUEBANNER = 0x1501;
    static void SetCue(TextBox box, string text)
    {
        if (box == null) return;
        try { SendMessage(box.Handle, EM_SETCUEBANNER, (IntPtr)1, text); } catch { }
    }

    public override Control PreferredFocus
    {
        get { return poolSearch != null && poolSearch.Visible ? (Control)poolSearch.Box : null; }
    }

    public DeckPage(AppForm a) : base("师团组卡")
    {
        app = a;
        divisions = DivisionCatalog.LoadForSnapshot(AppState.CurrentVersion);
        if (divisions.Count == 0) app.Toast("师团数据源未绑定：" + (DivisionCatalog.LastError ?? "未知错误"));
        division = FindDivision(divisions, "BEL_16e_Mecanisee_multi");
        if (division == null && divisions.Count > 0) division = divisions[0];
        maxAP = division == null ? 50 : division.MaxAP;

        btnImport = Mbtn("导入卡组代码…", 130, delegate { ImportCode(); });
        btnExportCode = Mbtn("导出卡组代码", 120, delegate { ExportCode(); });
        btnSave = Mbtn("保存卡组", 90, delegate { SaveDeck(); });
        btnLibrary = Mbtn("卡组库", 90, delegate { OpenLibrary(); });

        btnDivision = Mbtn("", 300, delegate { OpenPicker(); });
        btnDivision.Height = 34;
        btnDivision.TextAlign = ContentAlignment.MiddleLeft;
        btnDivision.Padding = new Padding(10, 0, 0, 0);
        btnDivision.AutoEllipsis = true;
        ApplyDivisionText();

        poolSearch = new Endfield.InputBox();
        poolSearch.BackColor = Endfield.BgBase;
        poolSearch.Box.Font = Endfield.FSmall;
        poolSearch.Box.TextChanged += delegate { poolQuery = poolSearch.Text == null ? "" : poolSearch.Text.Trim(); poolScroll = 0; RebuildPoolView(); Invalidate(); };
        Controls.Add(poolSearch);
        btnClearPool = Mbtn("清除", 52, delegate { ClearPoolSearch(); });
        btnClearPool.Height = 26; Controls.Add(btnClearPool);
        btnPoolView = Mbtn("卡池", 80, delegate { showDeckPane = false; Invalidate(); });
        btnDeckView = Mbtn("我的卡组", 170, delegate { showDeckPane = true; Invalidate(); });
        btnPoolView.Height = 28; btnDeckView.Height = 28;
        btnPoolView.Visible = false; btnDeckView.Visible = false;
        Controls.Add(btnPoolView); Controls.Add(btnDeckView);
        deckTip = new ToolTip();
        deckTip.InitialDelay = 450; deckTip.ReshowDelay = 80; deckTip.AutoPopDelay = 6000;
        SetCue(poolSearch.Box, "搜索单位名称或 ID");

        webDeck = new UnitDeckWebPanel();
        webDeck.SetTheme(Endfield.Wuling);
        webDeck.SetLang(AppState.DetailEnglish);
        webDeck.FallbackNeeded += delegate { try { BeginInvoke(new Action(UseGdiFallback)); } catch { } };
        webDeck.UnitDetailRequested += delegate(object sender, string id) { if (app != null) app.ShowUnitDetail(id); };
        webDeck.UnitCompareRequested += delegate(object sender, string id) { if (app != null) app.ShowCompare(id); };
        Controls.Add(webDeck);

        ApplyDivision(division, false);
        LayoutDeckWeb();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutDeckWeb();
        if (btnImport == null) return;
        int right = ClientSize.Width - 28;
        btnLibrary.SetBounds(right - 90, 20, 90, 30);
        right -= 98;
        btnSave.SetBounds(right - 90, 20, 90, 30);
        right -= 98;
        btnExportCode.SetBounds(right - 120, 20, 120, 30);
        right -= 128;
        btnImport.SetBounds(right - 130, 20, 130, 30);
        if (btnDivision != null) btnDivision.SetBounds(28, 88, 300, 34);
    }

    void LayoutDeckWeb()
    {
        if (webDeck == null || webFallback) return;
        webDeck.Bounds = new Rectangle(0, 0, ClientSize.Width, ClientSize.Height);
        webDeck.BringToFront();
        SetLegacyVisible(false);
    }

    void SetLegacyVisible(bool visible)
    {
        if (!visible)
        {
            if (btnImport != null) btnImport.Visible = false;
            if (btnExportCode != null) btnExportCode.Visible = false;
            if (btnSave != null) btnSave.Visible = false;
            if (btnLibrary != null) btnLibrary.Visible = false;
            if (btnDivision != null) btnDivision.Visible = false;
            if (poolSearch != null) poolSearch.Visible = false;
            if (btnClearPool != null) btnClearPool.Visible = false;
            if (btnPoolView != null) btnPoolView.Visible = false;
            if (btnDeckView != null) btnDeckView.Visible = false;
        }
        else
        {
            if (btnImport != null) btnImport.Visible = true;
            if (btnExportCode != null) btnExportCode.Visible = true;
            if (btnSave != null) btnSave.Visible = true;
            if (btnLibrary != null) btnLibrary.Visible = true;
            if (btnDivision != null) btnDivision.Visible = true;
        }
    }

    void UseGdiFallback()
    {
        if (webFallback || IsDisposed) return;
        webFallback = true;
        if (webDeck != null)
        {
            try { Controls.Remove(webDeck); webDeck.Dispose(); } catch { }
            webDeck = null;
        }
        SetLegacyVisible(true);
        ApplyDivision(division, false);
        Invalidate();
    }

    public void ForceGdiFallbackForTest() { UseGdiFallback(); }

    public void ShutdownWebForTest()
    {
        webFallback = true;
        if (webDeck != null)
        {
            try { Controls.Remove(webDeck); webDeck.Dispose(); } catch { }
            webDeck = null;
        }
    }

    public void SetTheme(bool wuling)
    {
        if (webDeck != null && !webFallback) webDeck.SetTheme(wuling);
        Invalidate();
    }

    public void SetLang(bool en)
    {
        if (webDeck != null && !webFallback) webDeck.SetLang(en);
        Invalidate();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible && webDeck != null && !webFallback)
        {
            try { BeginInvoke(new Action(delegate { if (webDeck != null) webDeck.EnsureStarted(); })); } catch { }
        }
    }

    protected override void Draw(Graphics g, Rectangle r)
    {
        if (!webFallback && webDeck != null)
        {
            SetLegacyVisible(false);
            return;
        }
        plusHits.Clear(); minusHits.Clear(); tabHits.Clear(); trackHits.Clear();
        vetHits.Clear(); transHits.Clear(); cardVetHits.Clear(); cardTransHits.Clear();
        clearSearchHit = Rectangle.Empty;
        poolTrack = Rectangle.Empty; poolThumb = Rectangle.Empty;
        deckTrack = Rectangle.Empty; deckThumb = Rectangle.Empty;

        Wf.T(g, "师团组卡", Endfield.FName, Endfield.Txt, 28, 18);
        Wf.T(g, "左侧选择单位；卡数=剩余/上限，选满自动隐藏；运输价计入合计。", Endfield.FSmall,
            Endfield.Txt2, 28, 50);

        int totalAP = slots == null ? 0 : TotalAP();
        Rectangle ap = new Rectangle(344, 88, 260, 34);
        Wf.Meter(g, ap, totalAP / (double)Math.Max(1, maxAP), Endfield.Accent);
        Color apFg = totalAP * ap.Width / Math.Max(1, maxAP) > 22 ? Endfield.Ink : Endfield.Txt2;
        Wf.T(g, "AP", Endfield.FTiny, apFg, ap.X + 10, ap.Y + 10);
        Wf.T(g, totalAP + " / " + maxAP + " · 剩余 " + (maxAP - totalAP), Endfield.FSmall, Endfield.Txt,
            ap.Right + 14, ap.Y + 10);

        narrowMode = ClientSize.Width <= 1120;
        bool showPool = !narrowMode || !showDeckPane;
        bool showDeck = !narrowMode || showDeckPane;

        btnPoolView.Visible = narrowMode;
        btnDeckView.Visible = narrowMode;
        if (narrowMode)
        {
            btnDeckView.SetBounds(ClientSize.Width - 28 - 170, 88, 170, 28);
            btnPoolView.SetBounds(btnDeckView.Left - 8 - 80, 88, 80, 28);
            UpdateViewTabs();
            btnPoolView.BackColor = showDeckPane ? Endfield.BgLayer1 : Endfield.Accent;
            btnPoolView.ForeColor = showDeckPane ? Endfield.Txt : Endfield.Ink;
            btnDeckView.BackColor = showDeckPane ? Endfield.Accent : Endfield.BgLayer1;
            btnDeckView.ForeColor = showDeckPane ? Endfield.Ink : Endfield.Txt;
        }

        int top = 140, bottom = ClientSize.Height - 44;
        Rectangle pool, deck;
        if (narrowMode)
        {
            pool = new Rectangle(28, top, ClientSize.Width - 56, bottom - top);
            deck = pool;
        }
        else
        {
            int leftW = (int)((ClientSize.Width - 56 - 18) * 0.54);
            pool = new Rectangle(28, top, leftW, bottom - top);
            deck = new Rectangle(pool.Right + 18, top, ClientSize.Width - pool.Right - 18 - 28, bottom - top);
        }

        bool hasData = slots != null && slots.Length > 0;
        poolSearch.Visible = showPool && hasData;
        btnClearPool.Visible = showPool && hasData && poolQuery.Length > 0;
        if (showPool && hasData)
        {
            int searchW = Math.Max(80, pool.Width - 20 - (poolQuery.Length > 0 ? 60 : 0));
            poolSearch.SetBounds(pool.X + 10, pool.Y + 58, searchW, 26);
            btnClearPool.SetBounds(pool.Right - 62, pool.Y + 58, 52, 26);
        }

        if (showPool)
        {
            Wf.Card(g, pool, "总卡池（按栏位）");
            poolRect = Rectangle.Empty;
            if (!hasData)
            {
                Wf.T(g, "没有卡池数据。", Endfield.FSmall, Endfield.Txt2, pool.X + 16, pool.Y + 54);
            }
            else
            {
                int n = slots.Length;
                int tabW = Math.Min(92, Math.Max(52, (pool.Width - 20) / Math.Max(1, n)));
                for (int i = 0; i < n; i++)
                {
                    Rectangle tab = new Rectangle(pool.X + 10 + i * tabW, pool.Y + 30, tabW - 4, 24);
                    bool on = i == activeSlot;
                    using (SolidBrush b = new SolidBrush(on ? Endfield.Accent : Endfield.BgLayer1)) g.FillRectangle(b, tab);
                    Endfield.StrokeRect(g, tab, on ? Endfield.Accent : Endfield.Line1);
                    Wf.T(g, slots[i].Name, on ? Endfield.FBold : Endfield.FSmall, on ? Endfield.Ink : Endfield.Txt,
                        new Rectangle(tab.X + 6, tab.Y + 4, tab.Width - 10, 16),
                        TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
                    tabHits.Add(new Hit { R = tab, A = i, B = 0 });
                }

                int contentRight = pool.Right - 30;   // reserve the scrollbar lane, never overlap the + button
                Cols cL = new Cols();
                cL.Name = pool.X + 10;
                cL.NameW = Math.Max(120, Math.Min(300, contentRight - 28 - cL.Name - 66 - 52 - 104 - 70 - 100 - 8));
                cL.Card = cL.Name + cL.NameW; cL.CardW = 66;
                cL.Qty = cL.Card + cL.CardW; cL.QtyW = 52;
                cL.Vet = cL.Qty + cL.QtyW; cL.VetW = 104;
                cL.Trans = cL.Vet + cL.VetW;
                cL.PriceW = 70;
                cL.Tail = contentRight - 28;
                cL.TransW = Math.Max(70, cL.Tail - cL.Trans - cL.PriceW - 8);
                cL.Price = cL.Trans + cL.TransW;
                poolCols = cL;
                DrawCols(g, cL, pool.Y + 92);

                Rectangle list = new Rectangle(pool.X + 4, pool.Y + 112, contentRight - (pool.X + 4), pool.Bottom - (pool.Y + 112) - 8);
                poolRect = list;
                Slot active = slots[activeSlot];
                int rowH = 40;
                int contentH = poolView.Count * rowH;
                poolMaxScroll = Math.Max(0, contentH - list.Height);
                if (poolScroll < 0) poolScroll = 0;
                if (poolScroll > poolMaxScroll) poolScroll = poolMaxScroll;

                if (poolView.Count == 0)
                {
                    string msg = SlotAllExhausted(active) ? "本栏位单位已全部选满" :
                        (poolQuery.Length > 0 ? "没有匹配的单位" : "没有可选单位");
                    Wf.T(g, msg, Endfield.FSmall, Endfield.Txt2,
                        new Rectangle(list.X + 14, list.Y + 18, list.Width - 28, 20),
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.PreserveGraphicsClipping);
                    if (poolQuery.Length > 0)
                    {
                        Rectangle cr = new Rectangle(list.X + 14, list.Y + 48, 96, 26);
                        Wf.FillCard(g, cr, Endfield.BgLayer2, 220);
                        Endfield.StrokeRect(g, cr, Endfield.Line1);
                        Wf.T(g, "清除搜索", Endfield.FSmall, Endfield.Txt,
                            new Rectangle(cr.X + 8, cr.Y, cr.Width - 16, cr.Height),
                            TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                        clearSearchHit = cr;
                    }
                }

                GraphicsState st = g.Save();
                g.SetClip(list);
                for (int i = 0; i < poolView.Count; i++)
                {
                    int y = list.Y + i * rowH - poolScroll;
                    if (y + rowH <= list.Y || y >= list.Bottom) continue;
                    PoolUnit u = poolView[i];
                    int price = u.UnitPrice + (string.IsNullOrEmpty(u.Transport) ? 0 : u.TransportPrice);
                    bool canAdd = CanAdd(active, u);
                    DrawRow(g, cL, y, rowH, u.Name, CardCountText(active, u), QuantityOf(u, u.SelectedVet),
                        u.Vet, u.SelectedVet, price, u.Transport, u.TransportPrice, i % 2 == 1, false, canAdd);
                    plusHits.Add(new Hit { R = new Rectangle(cL.Tail - 2, y + 7, 26, 26), A = activeSlot, B = i });
                    for (int k = 0; k < 4; k++)
                        vetHits.Add(new Hit { R = new Rectangle(cL.Vet + k * 27, y + 8, 25, rowH - 16), A = activeSlot, B = i, C = k });
                    transHits.Add(new Hit { R = new Rectangle(cL.Trans, y + 7, cL.TransW - 6, rowH - 14), A = activeSlot, B = i });
                }
                g.Restore(st);

                if (poolMaxScroll > 0)
                {
                    int th = Math.Max(24, (int)((long)list.Height * list.Height / Math.Max(1, contentH)));
                    th = Math.Min(th, list.Height);
                    int sy = list.Y + (int)((long)(list.Height - th) * poolScroll / Math.Max(1, poolMaxScroll));
                    poolTrack = new Rectangle(pool.Right - 14, list.Y, 10, list.Height);
                    poolThumb = new Rectangle(poolTrack.X, sy, 10, th);
                    using (SolidBrush b = new SolidBrush(Endfield.BgLayer2)) g.FillRectangle(b, poolTrack);
                    using (SolidBrush b = new SolidBrush(Endfield.Txt2)) g.FillRectangle(b, poolThumb);
                }
            }
        }
        else poolRect = Rectangle.Empty;

        if (showDeck)
        {
            Wf.Card(g, deck, "我的卡组（卡槽 / AP）" + (dirty ? " *未保存" : ""));
            deckRect = Rectangle.Empty;
            if (!hasData)
            {
                Wf.T(g, "没有卡组数据。", Endfield.FSmall, Endfield.Txt2, deck.X + 16, deck.Y + 40);
            }
            else
            {
                Rectangle list = new Rectangle(deck.X + 4, deck.Y + 30, deck.Width - 30, deck.Bottom - (deck.Y + 30) - 8);
                deckRect = list;
                int deckContentH = 0;
                foreach (Slot s in slots) deckContentH += 24 + s.Cards.Count * 34 + 6;
                deckMaxScroll = Math.Max(0, deckContentH - list.Height);
                if (deckScroll < 0) deckScroll = 0;
                if (deckScroll > deckMaxScroll) deckScroll = deckMaxScroll;

                GraphicsState st2 = g.Save();
                g.SetClip(list);
                int rowY = list.Y - deckScroll;
                for (int si = 0; si < slots.Length; si++)
                {
                    Slot sl = slots[si];
                    Rectangle tr = new Rectangle(deck.X + 6, rowY, deck.Width - 20, 24);
                    if (si == activeSlot)
                        using (SolidBrush b = new SolidBrush(Endfield.BgLayer2)) g.FillRectangle(b, tr);
                    if (tr.Bottom >= list.Top && tr.Top <= list.Bottom)
                    {
                        DrawSlotHeader(g, deck, sl, si, rowY);
                        trackHits.Add(new Hit { R = tr, A = si, B = 0 });
                    }
                    rowY += 24;

                    for (int ci = 0; ci < sl.Cards.Count; ci++)
                    {
                        Rectangle cr = new Rectangle(deck.X + 8, rowY, deck.Width - 24, 34);
                        if (cr.Bottom >= list.Top && cr.Top <= list.Bottom)
                        {
                            DrawDeckCard(g, deck, sl, ci, rowY);
                            minusHits.Add(new Hit { R = new Rectangle(deck.Right - 52, rowY + 4, 24, 26), A = si, B = ci });
                            cardVetHits.Add(new Hit { R = new Rectangle(deck.X + 196, rowY + 4, 40, 26), A = si, B = ci });
                            cardTransHits.Add(new Hit { R = new Rectangle(deck.X + 238, rowY + 4, Math.Max(24, Math.Min(deck.X + 380, deck.Right - 96) - (deck.X + 238) - 8), 26), A = si, B = ci });
                        }
                        rowY += 34;
                    }
                    rowY += 6;
                }
                g.Restore(st2);

                if (deckMaxScroll > 0)
                {
                    int th = Math.Max(24, (int)((long)list.Height * list.Height / Math.Max(1, deckContentH)));
                    th = Math.Min(th, list.Height);
                    int sy = list.Y + (int)((long)(list.Height - th) * deckScroll / Math.Max(1, deckMaxScroll));
                    deckTrack = new Rectangle(deck.Right - 14, list.Y, 10, list.Height);
                    deckThumb = new Rectangle(deckTrack.X, sy, 10, th);
                    using (SolidBrush b = new SolidBrush(Endfield.BgLayer2)) g.FillRectangle(b, deckTrack);
                    using (SolidBrush b = new SolidBrush(Endfield.Txt2)) g.FillRectangle(b, deckThumb);
                }

                if (TotalAP() == 0)
                    Wf.T(g, "空卡组：点左侧 + 加入", Endfield.FSmall, Endfield.Txt2, deck.X + 12, deck.Bottom - 26);
            }
        }
        else deckRect = Rectangle.Empty;

        if (narrowMode)
        {
            Wf.T(g, "窄窗口：点击“卡池 / 我的卡组”切换；当前保留栏位、搜索和滚动位置。", Endfield.FTiny,
                Endfield.Txt2, new Rectangle(28, 120, ClientSize.Width - 56, 16),
                TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }

        Wf.T(g, "卡数=剩余/上限；运输价已计入合计；保存前校验：后勤栏至少 1 个单位。｜" + DivisionCatalog.SourceLabel,
            Endfield.FSmall, Endfield.Txt2,
            new Rectangle(28, ClientSize.Height - 34, ClientSize.Width - 56, 18),
            TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
    }

    static bool SlotAllExhausted(Slot s)
    {
        if (s == null || s.Pool == null || s.Pool.Length == 0) return false;
        bool had = false;
        foreach (PoolUnit u in s.Pool)
        {
            if (u.MaxPack <= 0) return false;
            had = true;
            if (CountCards(s, u) < u.MaxPack) return false;
        }
        return had;
    }

    void InitMockSlots()
    {
        slots = new Slot[5];
        slots[0] = MakeSlot("Infantry", new int[] { 1, 1, 1, 1, 1, 1, 1, 1, 2, 2 },
            new PoolUnit[] {
                P("RIFLES", 50, "M113", 15, new bool[] { true, true, true, false }),
                P("ENGINEERS", 65, "M113", 15, new bool[] { true, true, true, false })
            });
        slots[1] = MakeSlot("Tanks", new int[] { 1, 1, 1, 2, 2, 3, 3 },
            new PoolUnit[] {
                P("TANKS", 150, null, 0, new bool[] { true, true, true, true }),
                P("TANKS CMD", 170, null, 0, new bool[] { true, true, true, false })
            });
        slots[2] = MakeSlot("Recons", new int[] { 1, 1, 1, 1, 2, 3, 3 },
            new PoolUnit[] {
                P("RECON", 80, null, 0, new bool[] { true, true, true, false }),
                P("SNIPER", 75, null, 0, new bool[] { true, false, false, false })
            });
        slots[3] = MakeSlot("Art", new int[] { 1, 1, 1, 2, 2, 3, 3 },
            new PoolUnit[] {
                P("ARTY", 110, null, 0, new bool[] { true, true, true, false }),
                P("MLRS", 95, null, 0, new bool[] { true, true, false, false })
            });
        slots[4] = MakeSlot("Logistic", new int[] { 1, 1, 1, 2, 3, 3, 3 },
            new PoolUnit[] {
                P("SUPPLY TRUCK", 40, null, 0, new bool[] { true, true, true, false }),
                P("FUEL TRUCK", 45, null, 0, new bool[] { true, true, true, false })
            });

        for (int k = 0; k < 8; k++) Seed(0, k % 2);
        for (int k = 0; k < 5; k++) Seed(1, k % 2);
        for (int k = 0; k < 4; k++) Seed(2, k % 2);
        for (int k = 0; k < 3; k++) Seed(3, k % 2);
        Seed(4, 0);   // 默认给 1 个后勤，保存规则可通过；删掉后保存会被拒绝
    }

    static Slot MakeSlot(string name, int[] costs, PoolUnit[] pool)
    {
        Slot s = new Slot();
        s.Name = name;
        s.Costs = costs;
        s.Pool = pool;
        return s;
    }

    static PoolUnit P(string name, int price, string trans, int transPrice, bool[] vet)
    {
        PoolUnit u = new PoolUnit();
        u.Name = name;
        u.UnitPrice = price;
        u.Transport = trans;
        u.TransportPrice = transPrice;
        u.Vet = vet;
        u.Quantities = new int[] { 6, 8, 9, 12 };
        if (!string.IsNullOrEmpty(trans))
        {
            u.Transports.Add(trans);
            u.TransportPrices.Add(transPrice);
            u.SelectedTransport = 0;
        }
        for (int i = 0; i < vet.Length; i++)
            if (vet[i]) { u.SelectedVet = i; break; }
        return u;
    }

    static int CountCards(Slot s, PoolUnit u)
    {
        if (s == null || u == null) return 0;
        int n = 0;
        foreach (Card c in s.Cards)
        {
            bool cardHasId = !string.IsNullOrEmpty(c.UnitId);
            bool unitHasId = !string.IsNullOrEmpty(u.UnitId);
            if (cardHasId && unitHasId)
            {
                if (string.Equals(c.UnitId, u.UnitId, StringComparison.OrdinalIgnoreCase)) n++;
            }
            else if (!cardHasId && !unitHasId)
            {
                if (string.Equals(c.Unit ?? "", u.Name ?? "", StringComparison.Ordinal)) n++;
            }
        }
        return n;
    }

    void RebuildPoolView()
    {
        poolView.Clear();
        if (slots == null || slots.Length == 0 || activeSlot < 0 || activeSlot >= slots.Length) return;
        Slot s = slots[activeSlot];
        string q = (poolQuery ?? "").Trim().ToLowerInvariant();
        foreach (PoolUnit u in s.Pool)
        {
            if (q.Length > 0)
            {
                string name = (u.Name ?? "").ToLowerInvariant();
                string id = (u.UnitId ?? "").ToLowerInvariant();
                if (name.IndexOf(q, StringComparison.Ordinal) < 0 && id.IndexOf(q, StringComparison.Ordinal) < 0) continue;
            }
            if (u.MaxPack > 0 && CountCards(s, u) >= u.MaxPack) continue;
            poolView.Add(u);
        }
        if (poolScroll < 0) poolScroll = 0;
        UpdateViewTabs();
    }

    void ClearPoolSearch()
    {
        if (poolSearch != null && poolSearch.Text.Length > 0)
        {
            poolSearch.Text = "";
            return;
        }
        poolQuery = "";
        poolScroll = 0;
        RebuildPoolView();
        Invalidate();
    }

    void UpdateViewTabs()
    {
        if (btnDeckView == null) return;
        int n = 0;
        if (slots != null) foreach (Slot s in slots) n += s.Cards.Count;
        btnDeckView.Text = "我的卡组 " + n + "张 / " + (slots == null ? 0 : TotalAP()) + "AP";
        btnDeckView.Width = 170;
        if (btnPoolView != null) btnPoolView.Width = 80;
    }

    static string CardCountText(Slot s, PoolUnit u)
    {
        if (u == null || u.MaxPack <= 0) return "—";
        int n = CountCards(s, u);
        return Math.Max(0, u.MaxPack - n) + "/" + u.MaxPack;
    }

    static string NoAddReason(Slot s, PoolUnit u, int totalAP, int maxAP)
    {
        if (s == null || u == null) return "无单位";
        if (u.MaxPack > 0 && CountCards(s, u) >= u.MaxPack) return "单位卡数已满";
        if (s.Cards.Count >= s.Costs.Length) return "栏位卡槽已满";
        if (totalAP + s.Costs[s.Cards.Count] > maxAP) return "AP 不足";
        return null;
    }

    bool CanAdd(Slot s, PoolUnit u)
    {
        return NoAddReason(s, u, TotalAP(), maxAP) == null;
    }

    void AddView(int si, int vi)
    {
        if (slots == null || si < 0 || si >= slots.Length || vi < 0 || vi >= poolView.Count) return;
        AddUnit(si, poolView[vi]);
    }

    void AddUnit(int si, PoolUnit u)
    {
        if (slots == null || si < 0 || si >= slots.Length || u == null) return;
        Slot s = slots[si];
        if (s.Cards.Count >= s.Costs.Length) { app.Toast("该栏位卡槽已满。"); return; }
        int cost = s.Costs[s.Cards.Count];
        if (TotalAP() + cost > maxAP) { app.Toast("AP 超出上限，无法加入。"); return; }
        if (u.MaxPack > 0 && CountCards(s, u) >= u.MaxPack) { app.Toast("该单位最多 " + u.MaxPack + " 张卡，已到上限。"); return; }
        Card c = new Card();
        c.UnitId = u.UnitId; c.Unit = u.Name; c.Vet = u.SelectedVet;
        c.UnitPrice = u.UnitPrice;
        c.Transport = u.Transport; c.TransportPrice = u.TransportPrice;
        c.TransportId = u.SelectedTransport >= 0 && u.SelectedTransport < u.TransportIds.Count ? u.TransportIds[u.SelectedTransport] : null;
        c.Quantity = QuantityOf(u, c.Vet);
        s.Cards.Add(c);
        dirty = true;
        RebuildPoolView();
        UpdateViewTabs();
        app.Toast("加入 " + u.Name + "（" + c.Quantity + "x，该卡 " + cost + " AP，合计 " + TotalAP() + "/" + maxAP + "）");
        Invalidate();
    }

    static int QuantityOf(PoolUnit u, int vet)
    {
        if (u == null || u.Quantities == null || vet < 0 || vet >= u.Quantities.Length) return 0;
        return u.Quantities[vet];
    }

    void Seed(int si, int ui)
    {
        Slot s = slots[si];
        PoolUnit u = s.Pool[ui];
        Card c = new Card();
        c.UnitId = u.UnitId;
        c.Unit = u.Name;
        c.Vet = u.SelectedVet;
        c.UnitPrice = u.UnitPrice;
        c.Transport = u.Transport;
        c.TransportPrice = u.TransportPrice;
        c.TransportId = u.SelectedTransport >= 0 && u.SelectedTransport < u.TransportIds.Count ? u.TransportIds[u.SelectedTransport] : null;
        c.Quantity = QuantityOf(u, c.Vet);
        s.Cards.Add(c);
    }

    static int LowestVet(bool[] vet)
    {
        for (int i = 0; i < vet.Length; i++) if (vet[i]) return i;
        return 0;
    }

    int SlotAP(int si)
    {
        Slot s = slots[si];
        int ap = 0;
        for (int i = 0; i < s.Cards.Count && i < s.Costs.Length; i++) ap += s.Costs[i];
        return ap;
    }

    int TotalAP()
    {
        int ap = 0;
        if (slots == null) return 0;
        for (int s = 0; s < slots.Length; s++) ap += SlotAP(s);
        return ap;
    }

    void Add(int si, int ui)
    {
        Slot s = slots[si];
        PoolUnit u = s.Pool[ui];
        if (s.Cards.Count >= s.Costs.Length)
        {
            app.Toast("该栏位卡槽已满。");
            return;
        }
        int cost = s.Costs[s.Cards.Count];
        if (TotalAP() + cost > maxAP)
        {
            app.Toast("AP 超出上限，无法加入。");
            return;
        }
        int owned = CountCards(s, u);
        if (u.MaxPack > 0 && owned >= u.MaxPack)
        {
            app.Toast("该单位最多 " + u.MaxPack + " 张卡，已到上限。");
            return;
        }
        Card c = new Card();
        c.UnitId = u.UnitId;
        c.Unit = u.Name;
        c.Vet = u.SelectedVet;
        c.UnitPrice = u.UnitPrice;
        c.Transport = u.Transport;
        c.TransportPrice = u.TransportPrice;
        c.TransportId = u.SelectedTransport >= 0 && u.SelectedTransport < u.TransportIds.Count ? u.TransportIds[u.SelectedTransport] : null;
        c.Quantity = QuantityOf(u, c.Vet);
        s.Cards.Add(c);
        app.Toast("加入 " + u.Name + "（" + c.Quantity + "x，该卡 " + cost + " AP，合计 " + TotalAP() + "/" + maxAP + "）");
        Invalidate();
    }

    void Remove(int si, int ci)
    {
        if (ci < 0 || ci >= slots[si].Cards.Count) return;
        slots[si].Cards.RemoveAt(ci);
        dirty = true;
        RebuildPoolView();
        UpdateViewTabs();
        app.Toast("已移除一张卡，AP 退回。");
        Invalidate();
    }

    void DrawSlotHeader(Graphics g, Rectangle deck, Slot sl, int si, int y)
    {
        Wf.T(g, sl.Name, Endfield.FSmall, Endfield.Accent, new Rectangle(deck.X + 12, y + 4, 76, 16),
            TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsClipping);
        Wf.T(g, sl.Cards.Count + "/" + sl.Costs.Length, Endfield.FSmall, Endfield.Txt2, new Rectangle(deck.X + 92, y + 4, 54, 16),
            TextFormatFlags.Left | TextFormatFlags.PreserveGraphicsClipping);

        int costX = deck.X + 150;
        int apX = deck.Right - 92;
        int avail = Math.Max(20, apX - 8 - costX);
        int cw = Math.Max(10, Math.Min(20, avail / Math.Max(1, sl.Costs.Length)));
        for (int i = 0; i < sl.Costs.Length; i++)
        {
            Rectangle cell = new Rectangle(costX + i * cw, y + 2, Math.Max(8, cw - 2), 18);
            bool filled = i < sl.Cards.Count;
            bool next = i == sl.Cards.Count;
            Color bg, fg, bd;
            if (filled) { bg = Endfield.Accent; fg = Endfield.Ink; bd = Endfield.Accent; }
            else if (next) { bg = Endfield.BgLayer1; fg = Endfield.Accent; bd = Endfield.Accent; }
            else { bg = Endfield.BgBase; fg = Endfield.Txt2; bd = Endfield.Line1; }
            using (SolidBrush b = new SolidBrush(bg)) g.FillRectangle(b, cell);
            Endfield.StrokeRect(g, cell, filled ? Endfield.BgBase : bd);
            TextRenderer.DrawText(g, sl.Costs[i].ToString(), Endfield.FTiny, cell, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping);
        }

        Wf.T(g, SlotAP(si) + " AP", Endfield.FSmall, Endfield.Txt,
            new Rectangle(apX, y + 4, 62, 16), TextFormatFlags.Right | TextFormatFlags.PreserveGraphicsClipping);
    }

    void DrawDeckCard(Graphics g, Rectangle deck, Slot sl, int i, int y)
    {
        Card c = sl.Cards[i];
        if (i % 2 == 1)
            using (SolidBrush b = new SolidBrush(Endfield.BgLayer2)) g.FillRectangle(b, deck.X + 8, y, deck.Width - 24, 34);
        using (SolidBrush b = new SolidBrush(Endfield.Accent)) g.FillRectangle(b, deck.X + 10, y + 2, 3, 30);

        int qtyX = deck.X + 154;
        int vetX = deck.X + 196;
        int transX = deck.X + 238;
        int priceX = Math.Min(deck.X + 380, deck.Right - 96);
        int transW = Math.Max(24, priceX - transX - 8);
        Wf.T(g, c.Unit, Endfield.FSmall, Endfield.Txt, new Rectangle(deck.X + 20, y + 8, qtyX - deck.X - 26, 18),
            TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsClipping);
        Wf.T(g, c.Quantity + "x", Endfield.FSmall, Endfield.Txt, new Rectangle(qtyX, y + 8, 38, 18),
            TextFormatFlags.Left | TextFormatFlags.PreserveGraphicsClipping);
        Wf.T(g, c.Vet + "★ ▾", Endfield.FSmall, Endfield.Txt2, new Rectangle(vetX, y + 8, 42, 18),
            TextFormatFlags.Left | TextFormatFlags.PreserveGraphicsClipping);
        string tr = string.IsNullOrEmpty(c.Transport) ? "—" : c.Transport + (c.TransportPrice > 0 ? " +" + c.TransportPrice : "") + " ▾";
        Wf.T(g, tr, Endfield.FSmall, Endfield.Txt2, new Rectangle(transX, y + 8, transW, 18),
            TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsClipping);
        int price = c.UnitPrice + (string.IsNullOrEmpty(c.Transport) ? 0 : c.TransportPrice);
        Wf.T(g, price + " pts", Endfield.FSmall, Endfield.Txt, new Rectangle(priceX, y + 8, 64, 18),
            TextFormatFlags.Right | TextFormatFlags.PreserveGraphicsClipping);
        Wf.T(g, "×", Endfield.FSmall, Endfield.Txt2, new Rectangle(deck.Right - 50, y + 8, 22, 18),
            TextFormatFlags.Left | TextFormatFlags.PreserveGraphicsClipping);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        if (poolThumb.Contains(e.Location))
        {
            dragPool = true; suppressClick = true; dragPoolOffset = e.Y - poolThumb.Y;
            Capture = true; ClearDeckTip(); return;
        }
        if (poolTrack.Contains(e.Location) && poolMaxScroll > 0)
        {
            int th = Math.Max(1, poolThumb.Height);
            SetPoolScrollFromThumb(e.Y - th / 2);
            dragPool = true; suppressClick = true; dragPoolOffset = th / 2;
            Capture = true; ClearDeckTip(); return;
        }
        if (deckThumb.Contains(e.Location))
        {
            dragDeck = true; suppressClick = true; dragDeckOffset = e.Y - deckThumb.Y;
            Capture = true; ClearDeckTip(); return;
        }
        if (deckTrack.Contains(e.Location) && deckMaxScroll > 0)
        {
            int th = Math.Max(1, deckThumb.Height);
            SetDeckScrollFromThumb(e.Y - th / 2);
            dragDeck = true; suppressClick = true; dragDeckOffset = th / 2;
            Capture = true; ClearDeckTip();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (dragPool || dragDeck) { dragPool = false; dragDeck = false; Capture = false; Invalidate(); }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragPool) { SetPoolScrollFromThumb(e.Y - dragPoolOffset); ClearDeckTip(); Invalidate(); return; }
        if (dragDeck) { SetDeckScrollFromThumb(e.Y - dragDeckOffset); ClearDeckTip(); Invalidate(); return; }
        UpdateDeckTip(e.Location);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        ClearDeckTip();
    }

    void SetPoolScrollFromThumb(int thumbY)
    {
        if (poolTrack.Height <= 0 || poolThumb.Height <= 0) return;
        int travel = Math.Max(1, poolTrack.Height - poolThumb.Height);
        int y = Math.Max(poolTrack.Y, Math.Min(thumbY, poolTrack.Bottom - poolThumb.Height));
        poolScroll = (int)Math.Round((double)(y - poolTrack.Y) * poolMaxScroll / travel);
        if (poolScroll < 0) poolScroll = 0;
        if (poolScroll > poolMaxScroll) poolScroll = poolMaxScroll;
    }

    void SetDeckScrollFromThumb(int thumbY)
    {
        if (deckTrack.Height <= 0 || deckThumb.Height <= 0) return;
        int travel = Math.Max(1, deckTrack.Height - deckThumb.Height);
        int y = Math.Max(deckTrack.Y, Math.Min(thumbY, deckTrack.Bottom - deckThumb.Height));
        deckScroll = (int)Math.Round((double)(y - deckTrack.Y) * deckMaxScroll / travel);
        if (deckScroll < 0) deckScroll = 0;
        if (deckScroll > deckMaxScroll) deckScroll = deckMaxScroll;
    }

    void UpdateDeckTip(Point p)
    {
        if (deckTip == null) return;
        if (poolRect.Contains(p) && poolCols != null)
        {
            int i = (p.Y - poolRect.Y + poolScroll) / 40;
            if (i >= 0 && i < poolView.Count)
            {
                PoolUnit u = poolView[i];
                string reason = NoAddReason(slots[activeSlot], u, TotalAP(), maxAP);
                if (reason != null) { deckTip.SetToolTip(this, reason); return; }
                string nm = u.Name ?? "";
                bool nameCut = TextRenderer.MeasureText(nm, Endfield.FSmall).Width > poolCols.NameW - 8;
                bool transCut = !string.IsNullOrEmpty(u.Transport) &&
                    TextRenderer.MeasureText(u.Transport + " ▾ +" + u.TransportPrice, Endfield.FSmall).Width > poolCols.TransW - 46;
                if (nameCut || transCut)
                {
                    deckTip.SetToolTip(this, nameCut && transCut ? nm + " / " + u.Transport : (nameCut ? nm : u.Transport));
                    return;
                }
            }
        }
        if (deckRect.Contains(p))
        {
            int y = deckRect.Y - deckScroll;
            foreach (Slot s in slots)
            {
                y += 24;
                for (int ci = 0; ci < s.Cards.Count; ci++)
                {
                    if (p.Y >= y && p.Y < y + 34)
                    {
                        string nm = s.Cards[ci].Unit ?? "";
                        int nameW = Math.Max(30, (int)(154 - 26));
                        if (TextRenderer.MeasureText(nm, Endfield.FSmall).Width > nameW)
                        {
                            deckTip.SetToolTip(this, nm);
                            return;
                        }
                    }
                    y += 34;
                }
                y += 6;
            }
        }
        ClearDeckTip();
    }

    void ClearDeckTip()
    {
        if (deckTip != null) deckTip.SetToolTip(this, "");
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        Focus();
        bool wasScroll = suppressClick;
        suppressClick = false;
        if (wasScroll) return;
        if (clearSearchHit.Contains(e.Location)) { ClearPoolSearch(); return; }

        for (int i = 0; i < tabHits.Count; i++)
            if (tabHits[i].R.Contains(e.Location))
            {
                activeSlot = tabHits[i].A;
                poolScroll = 0;
                RebuildPoolView();
                Invalidate();
                return;
            }
        for (int i = 0; i < trackHits.Count; i++)
            if (trackHits[i].R.Contains(e.Location) && deckRect.Contains(e.Location))
            {
                activeSlot = trackHits[i].A;
                poolScroll = 0;
                RebuildPoolView();
                Invalidate();
                return;
            }
        for (int i = 0; i < vetHits.Count; i++)
            if (vetHits[i].R.Contains(e.Location) && poolRect.Contains(e.Location)) { SelectPoolVet(vetHits[i].A, vetHits[i].B, vetHits[i].C); return; }
        for (int i = 0; i < transHits.Count; i++)
            if (transHits[i].R.Contains(e.Location) && poolRect.Contains(e.Location)) { PickPoolTransport(transHits[i].A, transHits[i].B, e.Location); return; }
        for (int i = 0; i < cardVetHits.Count; i++)
            if (cardVetHits[i].R.Contains(e.Location) && deckRect.Contains(e.Location)) { PickCardVet(cardVetHits[i].A, cardVetHits[i].B, e.Location); return; }
        for (int i = 0; i < cardTransHits.Count; i++)
            if (cardTransHits[i].R.Contains(e.Location) && deckRect.Contains(e.Location)) { PickCardTransport(cardTransHits[i].A, cardTransHits[i].B, e.Location); return; }
        for (int i = 0; i < plusHits.Count; i++)
            if (plusHits[i].R.Contains(e.Location) && poolRect.Contains(e.Location)) { AddView(plusHits[i].A, plusHits[i].B); return; }
        for (int i = 0; i < minusHits.Count; i++)
            if (minusHits[i].R.Contains(e.Location) && deckRect.Contains(e.Location)) { Remove(minusHits[i].A, minusHits[i].B); return; }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (poolRect.Contains(e.Location) && poolMaxScroll > 0)
        {
            poolScroll -= (e.Delta / 120) * 3 * 40;
            if (poolScroll < 0) poolScroll = 0;
            if (poolScroll > poolMaxScroll) poolScroll = poolMaxScroll;
            ClearDeckTip();
            Invalidate();
            return;
        }
        if (deckRect.Contains(e.Location) && deckMaxScroll > 0)
        {
            deckScroll -= (e.Delta / 120) * 3 * 34;
            if (deckScroll < 0) deckScroll = 0;
            if (deckScroll > deckMaxScroll) deckScroll = deckMaxScroll;
            ClearDeckTip();
            Invalidate();
            return;
        }
        base.OnMouseWheel(e);
    }

    void SelectPoolVet(int si, int pi, int lvl)
    {
        if (si < 0 || si >= slots.Length) return;
        Slot s = slots[si];
        if (pi < 0 || pi >= poolView.Count) return;
        PoolUnit u = poolView[pi];
        if (lvl < 0 || lvl >= u.Vet.Length || !u.Vet[lvl]) return;
        u.SelectedVet = lvl;
        Invalidate();
    }

    void PickPoolTransport(int si, int pi, Point at)
    {
        if (si < 0 || si >= slots.Length) return;
        Slot s = slots[si];
        if (pi < 0 || pi >= poolView.Count) return;
        PoolUnit u = poolView[pi];

        List<string> labels = new List<string>();
        List<int> idx = new List<int>();
        BuildTransportChoices(u, labels, idx);
        if (labels.Count == 0) { app.Toast("该单位没有运输选项。"); return; }

        int cur = idx.IndexOf(u.SelectedTransport);
        if (cur < 0) cur = 0;
        int sel = OptionPicker.Pick(this, PointToScreen(at), "运输载具", labels.ToArray(), cur);
        if (sel >= 0 && sel < idx.Count)
        {
            int t = idx[sel];
            if (t < 0) { u.SelectedTransport = -1; u.Transport = null; u.TransportPrice = 0; }
            else
            {
                u.SelectedTransport = t;
                u.Transport = u.Transports[t];
                u.TransportPrice = u.TransportPrices[t];
            }
            Invalidate();
        }
    }

    void PickCardVet(int si, int ci, Point at)
    {
        if (si < 0 || si >= slots.Length) return;
        Slot s = slots[si];
        if (ci < 0 || ci >= s.Cards.Count) return;
        Card c = s.Cards[ci];
        PoolUnit u = FindPoolForCard(s, c);
        if (u == null) { app.Toast("找不到该单位的卡池数据。"); return; }

        List<string> labels = new List<string>();
        List<int> levels = new List<int>();
        for (int i = 0; i < u.Vet.Length; i++)
            if (u.Vet[i]) { levels.Add(i); labels.Add(i + "★"); }
        if (labels.Count == 0) return;

        int cur = levels.IndexOf(c.Vet);
        if (cur < 0) cur = 0;
        int sel = OptionPicker.Pick(this, PointToScreen(at), "老练度", labels.ToArray(), cur);
        if (sel >= 0 && sel < levels.Count) { c.Vet = levels[sel]; c.Quantity = QuantityOf(u, c.Vet); dirty = true; Invalidate(); }
    }

    void PickCardTransport(int si, int ci, Point at)
    {
        if (si < 0 || si >= slots.Length) return;
        Slot s = slots[si];
        if (ci < 0 || ci >= s.Cards.Count) return;
        Card c = s.Cards[ci];
        PoolUnit u = FindPoolForCard(s, c);
        if (u == null) { app.Toast("找不到该单位的卡池数据。"); return; }

        List<string> labels = new List<string>();
        List<int> idx = new List<int>();
        BuildTransportChoices(u, labels, idx);
        if (labels.Count == 0) { app.Toast("该单位没有运输选项。"); return; }

        int cur = 0;
        for (int i = 0; i < idx.Count; i++)
        {
            int t = idx[i];
            string name = t < 0 ? null : u.Transports[t];
            if ((name == null && string.IsNullOrEmpty(c.Transport)) || name == c.Transport) { cur = i; break; }
        }
        int sel = OptionPicker.Pick(this, PointToScreen(at), "运输载具", labels.ToArray(), cur);
        if (sel >= 0 && sel < idx.Count)
        {
            int t = idx[sel];
            if (t < 0) { c.TransportId = null; c.Transport = null; c.TransportPrice = 0; }
            else { c.TransportId = u.TransportIds[t]; c.Transport = u.Transports[t]; c.TransportPrice = u.TransportPrices[t]; }
            dirty = true;
            Invalidate();
        }
    }

    static void BuildTransportChoices(PoolUnit u, List<string> labels, List<int> idx)
    {
        if (u.WithoutTransport) { labels.Add("无运输"); idx.Add(-1); }
        for (int i = 0; i < u.Transports.Count; i++)
        {
            string suffix = u.TransportPrices[i] > 0 ? "  (+" + u.TransportPrices[i] + ")" : "";
            labels.Add(u.Transports[i] + suffix);
            idx.Add(i);
        }
    }

    public void SeedDemoForShot()
    {
        if (slots == null) return;
        foreach (Slot s in slots) s.Cards.Clear();
        SeedOnePerSlot();
        dirty = true;
        RebuildPoolView();
        UpdateViewTabs();
        Invalidate();
    }

    public void ReloadForVersion()
    {
        string oldId = division == null ? null : division.Id;
        divisions = DivisionCatalog.LoadForSnapshot(AppState.CurrentVersion);
        division = FindDivision(divisions, oldId);
        if (division == null && divisions.Count > 0) division = divisions[0];
        if (divisions.Count == 0)
        {
            slots = new Slot[0];
            btnDivision.Text = "数据源未绑定：" + (DivisionCatalog.LastError ?? "未知错误");
            Invalidate();
            app.Toast("切换版本失败：" + (DivisionCatalog.LastError ?? "无法解析快照数据源"));
            return;
        }
        ApplyDivision(division, false);
        if (!webFallback && webDeck != null) webDeck.RefreshForVersion();
        app.Toast("已按当前版本重建卡池：" + AppState.CurrentVersion + "｜" + DivisionCatalog.SourceLabel);
    }

    void ApplyDivision(DivisionItem d, bool seed)
    {
        division = d;
        maxAP = d == null ? 50 : d.MaxAP;
        ApplyDivisionText();

        string err = null;
        List<Slot> real = d == null ? null : DeckService.LoadSlots(d, out err);
        if (real == null || real.Count == 0)
        {
            slots = new Slot[0];
            poolView.Clear();
            Invalidate();
            app.Toast("师团卡池加载失败：" + (err == null ? "未知错误" : err) + "｜" + DivisionCatalog.SourceLabel);
            return;
        }

        slots = real.ToArray();
        activeSlot = 0;
        for (int i = 0; i < slots.Length; i++)
            if (slots[i].Name == "Infantry") { activeSlot = i; break; }
        poolScroll = 0;
        dirty = false;
        RebuildPoolView();
        if (seed) { SeedOnePerSlot(); dirty = true; }
        UpdateViewTabs();
        Invalidate();

        int units = 0;
        foreach (Slot s in slots) units += s.Pool.Length;
        app.Toast("已加载 " + division.Zh + "：" + slots.Length + " 栏 / " + units + " 个单位");
    }

    void SeedOnePerSlot()
    {
        foreach (Slot s in slots)
        {
            if (s.Pool.Length == 0 || s.Cards.Count >= s.Costs.Length) continue;
            PoolUnit u = s.Pool[0];
            Card c = new Card();
            c.UnitId = u.UnitId;
            c.Unit = u.Name;
            c.Vet = u.SelectedVet;
            c.UnitPrice = u.UnitPrice;
            c.Transport = u.Transport;
            c.TransportPrice = string.IsNullOrEmpty(u.Transport) ? 0 : u.TransportPrice;
            c.TransportId = u.SelectedTransport >= 0 && u.SelectedTransport < u.TransportIds.Count ? u.TransportIds[u.SelectedTransport] : null;
            c.Quantity = QuantityOf(u, c.Vet);
            s.Cards.Add(c);
        }
    }

    void ApplyDivisionText()
    {
        if (btnDivision == null) return;
        btnDivision.Text = division == null ? "（无师团数据）" : division.Zh + "  /  " + division.En;
    }

    static DivisionItem FindDivision(List<DivisionItem> list, string id)
    {
        if (list == null) return null;
        foreach (DivisionItem d in list) if (d.Id == id) return d;
        return null;
    }

    public void OpenPicker()
    {
        if (divisions == null || divisions.Count == 0) { app.Toast("未找到师团数据。"); return; }
        using (DivisionPickerForm f = new DivisionPickerForm(divisions, division == null ? "" : division.Id))
        {
            Point p = btnDivision.PointToScreen(new Point(0, btnDivision.Height));
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            if (p.Y + f.Height > wa.Bottom) p.Y = btnDivision.PointToScreen(new Point(0, 0)).Y - f.Height;
            if (p.X + f.Width > wa.Right) p.X = wa.Right - f.Width;
            if (p.X < wa.Left) p.X = wa.Left;
            if (p.Y < wa.Top) p.Y = wa.Top;
            f.Location = p;
            if (PopupHost.Show(f, this) == DialogResult.OK && f.Selected != null)
            {
                if (division != null && f.Selected.Id == division.Id)
                {
                    app.Toast("当前师团未变化");
                    return;
                }
                if (!ConfirmDiscard()) return;
                ApplyDivision(f.Selected, false);
                app.Toast("已选择 " + division.Zh + "（按该师真实编制重建卡池）");
            }
        }
    }

    void ImportCode()
    {
        using (DeckCodeDialog dlg = new DeckCodeDialog("导入卡组代码"))
        {
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            ImportCodeText(dlg.Code);
        }
    }

    public bool ImportCodeText(string code)
    {
        LastImportError = null;
        if (!DeckCodec.Ensure(DivisionCatalog.VersionDir)) { LastImportError = DeckCodec.LastError; app.Toast(LastImportError); return false; }
        DeckCodeData data = DeckCodec.Decode(code);
        if (data == null) { LastImportError = DeckCodec.LastError; app.Toast(LastImportError); return false; }
        if (data.Modded) { LastImportError = "该卡组码标记为 modded=true，拒绝导入。"; app.Toast(LastImportError); return false; }
        string divName = DeckCodec.DivisionName(data.DivisionCode);
        DivisionItem d = null;
        foreach (DivisionItem x in divisions)
            if (x.Descriptor == divName || x.Id == divName || x.Id == divName + "_multi") { d = x; break; }
        if (d == null) { LastImportError = "当前快照找不到该师团：" + (divName ?? data.DivisionCode.ToString()); app.Toast(LastImportError); return false; }

        if (!ConfirmDiscard()) { LastImportError = "已取消导入"; app.Toast(LastImportError); return false; }
        importOldDiv = division;
        importOldSlots = slots;
        importOldActive = activeSlot;
        importOldDirty = dirty;
        importOldQuery = poolQuery;
        importOldPoolScroll = poolScroll;
        importOldDeckScroll = deckScroll;
        importOldShowDeck = showDeckPane;
        importHadBackup = true;
        ApplyDivision(d, false);
        if (slots == null || slots.Length == 0) return FailImport(d, "该师团卡池为空");
        try
        {
        foreach (DeckCodeCard cc in data.Cards)
        {
            string unitName = DeckCodec.UnitName(cc.UnitCode);
            Slot slot = null;
            PoolUnit u = null;
            foreach (Slot s in slots)
            {
                foreach (PoolUnit p in s.Pool)
                    if (string.Equals(p.UnitId, unitName, StringComparison.OrdinalIgnoreCase)) { slot = s; u = p; break; }
                if (u != null) break;
            }
            if (u == null) return FailImport(d, "单位不在该师编成：" + unitName);
            if (cc.Vet < 0 || cc.Vet >= u.Vet.Length || !u.Vet[cc.Vet]) return FailImport(d, "老练度不可用：" + unitName + " vet=" + cc.Vet);
            if (slot.Cards.Count >= slot.Costs.Length) return FailImport(d, "栏位已满：" + slot.Name);
            int cost = slot.Costs[slot.Cards.Count];
            if (TotalAP() + cost > maxAP) return FailImport(d, "AP 超限：" + TotalAP() + "+" + cost + " > " + maxAP);
            if (u.MaxPack > 0 && CountCards(slot, u) >= u.MaxPack) return FailImport(d, "超过 MaxPack：" + unitName);

            string transportName = null;
            string transportId = null;
            int transportPrice = 0;
            if (cc.TransportCode == 0 && !u.WithoutTransport) return FailImport(d, "该单位必须选择运输：" + unitName);
            if (cc.TransportCode > 0)
            {
                transportName = DeckCodec.UnitName(cc.TransportCode);
                int ti = -1;
                for (int i = 0; i < u.TransportIds.Count; i++)
                    if (string.Equals(u.TransportIds[i], transportName, StringComparison.OrdinalIgnoreCase)) { ti = i; break; }
                if (ti < 0) return FailImport(d, "运输不在可选列表：" + unitName + " -> " + transportName);
                transportId = u.TransportIds[ti];
                transportName = u.Transports[ti];
                transportPrice = u.TransportPrices[ti];
            }

            Card c = new Card();
            c.UnitId = u.UnitId;
            c.Unit = u.Name;
            c.Vet = cc.Vet;
            c.UnitPrice = u.UnitPrice;
            c.TransportId = transportId;
            c.Transport = transportName;
            c.TransportPrice = transportPrice;
            c.Quantity = QuantityOf(u, cc.Vet);
            slot.Cards.Add(c);
        }
        }
        catch (Exception ex) { return FailImport(d, "导入异常：" + ex.Message); }
        importHadBackup = false;
        dirty = true;
        RebuildPoolView();
        UpdateViewTabs();
        Invalidate();
        app.Toast("已导入卡组代码：" + d.Zh + "，" + data.Cards.Count + " 张卡。");
        return true;
    }

    bool FailImport(DivisionItem d, string msg)
    {
        LastImportError = msg;
        if (importHadBackup)
        {
            division = importOldDiv;
            slots = importOldSlots;
            activeSlot = importOldActive;
            maxAP = division == null ? 50 : division.MaxAP;
            btnDivision.Text = division == null ? "（无师团数据）" : division.Zh + "  /  " + division.En;
            dirty = importOldDirty;
            poolQuery = importOldQuery ?? "";
            poolSearch.Text = poolQuery;
            poolScroll = importOldPoolScroll;
            deckScroll = importOldDeckScroll;
            showDeckPane = importOldShowDeck;
            importHadBackup = false;
            RebuildPoolView();
            UpdateViewTabs();
            Invalidate();
        }
        app.Toast("卡组码校验失败：" + msg + "；已保留原卡组");
        return false;
    }

    void ExportCode()
    {
        if (division == null) { app.Toast("没有师团。"); return; }
        if (!DeckCodec.Ensure(DivisionCatalog.VersionDir)) { app.Toast(DeckCodec.LastError); return; }
        string err;
        string code = DeckCodec.Encode(slots, division, out err);
        if (code == null) { app.Toast("导出失败：" + err); return; }
        try { Clipboard.SetText(code); app.Toast("卡组代码已复制到剪贴板（" + code.Length + " 字符）。"); }
        catch (Exception ex) { app.Toast("复制失败：" + ex.Message); }
    }

    bool SaveDeck()
    {
        if (division == null) { app.Toast("没有可用师团。"); return false; }

        Slot log = FindSlot("Logistic");
        if (log == null || log.Cards.Count == 0)
        {
            app.Toast("后勤栏没有单位，无法保存卡组。");
            MessageBox.Show(this, "后勤栏（Logistic）至少要放 1 个单位，才能保存卡组。",
                "无法保存", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        string def = division.Zh + " · " + DateTime.Now.ToString("MM-dd");
        string name = NameDialog.Ask(this, def);
        if (name == null) return false;

        string path = DeckStore.PathFor(name);
        if (File.Exists(path))
        {
            if (MessageBox.Show(this, "同名卡组已存在，覆盖？\n" + path, "保存卡组",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return false;
        }

        List<DeckCardRecord> cards = new List<DeckCardRecord>();
        foreach (Slot s in slots)
        {
            foreach (Card c in s.Cards)
            {
                DeckCardRecord r = new DeckCardRecord();
                r.Slot = s.Name;
                r.UnitId = c.UnitId;
                r.Unit = c.Unit;
                r.Vet = c.Vet;
                r.Transport = c.Transport;
                r.UnitPrice = c.UnitPrice;
                r.TransportPrice = c.TransportPrice;
                cards.Add(r);
            }
        }

        string saved = DeckStore.Save(name, division.Id, division.Zh, cards);
        if (saved == null) { app.Toast("保存失败：" + (DeckStore.LastError ?? "未知错误")); return false; }
        dirty = false;
        UpdateViewTabs();
        app.Toast("已保存 " + cards.Count + " 张：" + saved);
        return true;
    }

    bool ConfirmDiscard()
    {
        if (!dirty) return true;
        DialogResult r = MessageBox.Show(this, "当前卡组有未保存修改。\n是否先保存？",
            "未保存的卡组", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
        if (r == DialogResult.Cancel) return false;
        if (r == DialogResult.No) return true;
        return SaveDeck();
    }

    public bool ConfirmVersionChange()
    {
        if (!webFallback && webDeck != null)
        {
            if (!webDeck.IsDirty) return true;
            DialogResult r = MessageBox.Show(this, "当前卡组有未保存修改。\n是否先保存到本地卡组库？",
                "未保存的卡组", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
            if (r == DialogResult.Cancel) return false;
            if (r == DialogResult.No) return true;
            string err;
            if (!webDeck.SaveDraft(out err))
            {
                MessageBox.Show(this, "卡组保存失败：" + (err ?? "未知错误"), "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            return true;
        }
        return ConfirmDiscard();
    }

    void OpenLibrary()
    {
        using (DeckLibraryForm f = new DeckLibraryForm())
        {
            if (f.ShowDialog(this) == DialogResult.OK && f.SelectedPath != null) LoadDeck(f.SelectedPath);
        }
    }

    void LoadDeck(string path)
    {
        DeckFile df = DeckStore.Load(path);
        if (df == null) { app.Toast("卡组读取失败：" + (DeckStore.LastError ?? path)); return; }
        if (!ConfirmDiscard()) return;

        DivisionItem d = FindDivision(divisions, df.Division);
        if (d != null && (division == null || division.Id != d.Id))
            ApplyDivision(d, false);
        else if (slots != null)
            foreach (Slot s in slots) s.Cards.Clear();
        int loaded = 0, skipped = 0;
        List<string> problems = new List<string>();
        foreach (DeckCardRecord rec in df.Cards)
        {
            Slot s = FindSlot(rec.Slot);
            if (s == null || s.Cards.Count >= s.Costs.Length) { skipped++; continue; }
            PoolUnit u;
            if (!string.IsNullOrEmpty(rec.UnitId))
            {
                u = FindPoolById(s, rec.UnitId);
                if (u == null)
                {
                    skipped++;
                    if (problems.Count < 8) problems.Add("ID 不存在：" + rec.UnitId);
                    continue;
                }
            }
            else
            {
                u = FindUniquePoolByName(s, rec.Unit);
                if (u == null)
                {
                    skipped++;
                    if (problems.Count < 8) problems.Add("缺 ID 且名称缺失/不唯一：" + (rec.Unit ?? "?"));
                    continue;
                }
            }

            int vet = rec.Vet;
            if (vet < 0 || vet > 3 || !u.Vet[vet]) vet = LowestVet(u.Vet);

            int owned = CountCards(s, u);
            if (u.MaxPack > 0 && owned >= u.MaxPack) { skipped++; continue; }

            Card c = new Card();
            c.UnitId = u.UnitId;
            c.Unit = rec.Unit;
            c.Vet = vet;
            c.UnitPrice = rec.UnitPrice;
            c.Transport = rec.Transport;
            c.TransportPrice = string.IsNullOrEmpty(rec.Transport) ? 0 : rec.TransportPrice;
            int ti = u.Transports.IndexOf(rec.Transport);
            c.TransportId = ti >= 0 && ti < u.TransportIds.Count ? u.TransportIds[ti] : null;
            c.Quantity = QuantityOf(u, vet);
            s.Cards.Add(c);
            loaded++;
        }

        dirty = false;
        RebuildPoolView();
        UpdateViewTabs();
        Invalidate();
        Slot log = FindSlot("Logistic");
        string note = (log == null || log.Cards.Count == 0) ? "；后勤栏为空，保存前需补后勤" : "";
        if (problems.Count > 0) note += "；未匹配：" + string.Join("；", problems.ToArray());
        app.Toast("已载入 " + df.Name + "（" + loaded + " 张" + (skipped > 0 ? "，跳过 " + skipped : "") + note + "）：" + path);
    }

    Slot FindSlot(string name)
    {
        foreach (Slot s in slots) if (s.Name == name) return s;
        return null;
    }

    static PoolUnit FindPool(Slot s, string unit)
    {
        foreach (PoolUnit u in s.Pool) if (u.Name == unit) return u;
        return null;
    }

    static PoolUnit FindPoolById(Slot s, string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        foreach (PoolUnit u in s.Pool) if (string.Equals(u.UnitId, id, StringComparison.OrdinalIgnoreCase)) return u;
        return null;
    }

    static PoolUnit FindUniquePoolByName(Slot s, string name)
    {
        if (s == null || string.IsNullOrEmpty(name)) return null;
        PoolUnit found = null;
        foreach (PoolUnit u in s.Pool)
        {
            if (!string.Equals(u.Name ?? "", name, StringComparison.Ordinal)) continue;
            if (found != null) return null;
            found = u;
        }
        return found;
    }

    static PoolUnit FindPoolForCard(Slot s, Card c)
    {
        if (c == null) return null;
        if (!string.IsNullOrEmpty(c.UnitId)) return FindPoolById(s, c.UnitId);
        return FindUniquePoolByName(s, c.Unit);
    }

    class Cols
    {
        public int Name, NameW, Card, CardW, Qty, QtyW, Vet, VetW, Price, PriceW, Trans, TransW, Tail;
    }

    static void DrawCols(Graphics g, Cols c, int y)
    {
        Wf.T(g, "单位", Endfield.FTiny, Endfield.Txt2, c.Name, y);
        Wf.T(g, "卡数 剩/限", Endfield.FTiny, Endfield.Txt2, c.Card, y);
        Wf.T(g, "数量", Endfield.FTiny, Endfield.Txt2, c.Qty, y);
        Wf.T(g, "老练", Endfield.FTiny, Endfield.Txt2, c.Vet, y);
        Wf.T(g, "运输", Endfield.FTiny, Endfield.Txt2, c.Trans, y);
        Wf.T(g, "合计", Endfield.FTiny, Endfield.Txt2, c.Price, y);
    }

    static void DrawRow(Graphics g, Cols c, int y, int h, string name, string cards, int qty, bool[] vet, int sel,
        int price, string trans, int tprice, bool alt, bool deckSide, bool canAdd)
    {
        Rectangle row = new Rectangle(c.Name - 6, y, c.Tail + 22 - (c.Name - 6), h);
        if (alt) using (SolidBrush b = new SolidBrush(Endfield.BgLayer2)) g.FillRectangle(b, row);

        Wf.T(g, name, Endfield.FSmall, Endfield.Txt,
            new Rectangle(c.Name, y + 11, c.NameW - 8, 16),
            TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsClipping);

        Wf.T(g, cards, Endfield.FSmall, cards == "—" ? Endfield.Txt2 : Endfield.Txt,
            new Rectangle(c.Card, y + 11, c.CardW - 4, 16),
            TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsClipping);

        Wf.T(g, qty + "x", Endfield.FSmall, Endfield.Txt,
            new Rectangle(c.Qty, y + 11, c.QtyW - 4, 16),
            TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsClipping);

        for (int k = 0; k < 4; k++)
        {
            Rectangle cell = new Rectangle(c.Vet + k * 27, y + 8, 25, h - 16);
            Color bg, fg, bd;
            if (!vet[k]) { bg = Endfield.BgBase; fg = Endfield.Line2; bd = Endfield.Line1; }
            else if (k == sel) { bg = Endfield.Accent; fg = Endfield.Ink; bd = Endfield.Accent; }
            else { bg = Endfield.BgLayer1; fg = Endfield.Txt2; bd = Endfield.Line1; }
            using (SolidBrush b = new SolidBrush(bg)) g.FillRectangle(b, cell);
            Endfield.StrokeRect(g, cell, bd);
            TextRenderer.DrawText(g, k + "★", Endfield.FTiny, cell, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
                TextFormatFlags.PreserveGraphicsClipping);
        }

        Rectangle tr = new Rectangle(c.Trans, y + 7, c.TransW - 6, h - 14);
        using (SolidBrush b = new SolidBrush(Endfield.BgBase)) g.FillRectangle(b, tr);
        Endfield.StrokeRect(g, tr, Endfield.Line2);
        Wf.T(g, string.IsNullOrEmpty(trans) ? "—" : trans + " ▾", Endfield.FSmall,
            string.IsNullOrEmpty(trans) ? Endfield.Txt2 : Endfield.Txt,
            new Rectangle(tr.X + 6, tr.Y + 4, tr.Width - 46, 16),
            TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsClipping);
        if (tprice > 0)
            Wf.T(g, "+" + tprice, Endfield.FSmall, Endfield.Txt2,
                new Rectangle(tr.Right - 40, tr.Y + 4, 34, 16), TextFormatFlags.Right | TextFormatFlags.PreserveGraphicsClipping);

        Wf.T(g, price + " pts", Endfield.FSmall, Endfield.Txt,
            new Rectangle(c.Price, y + 11, c.PriceW - 4, 16),
            TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsClipping);

        Wf.T(g, deckSide ? "×" : "+", Endfield.FTitle,
            deckSide ? Endfield.Txt2 : (canAdd ? Endfield.Accent : Endfield.Line2),
            new Rectangle(c.Tail, y + 8, 26, h - 8), TextFormatFlags.Left | TextFormatFlags.PreserveGraphicsClipping);
    }
    public string DebugPlusProbe()
    {
        if (plusHits.Count == 0) return "plus=none";
        Hit h = plusHits[0];
        Point center = new Point(h.R.Left + h.R.Width / 2, h.R.Top + h.R.Height / 2);
        return "plus.full=" + poolRect.Contains(h.R) + " plus.center=" + poolRect.Contains(center) +
            " plus.rect=" + h.R + " list=" + poolRect;
    }

    public string DebugClickFirstPlus()
    {
        if (plusHits.Count == 0) return "plus=none";
        Hit h = plusHits[0];
        OnMouseClick(new MouseEventArgs(MouseButtons.Left, 1, h.R.Left + h.R.Width / 2, h.R.Top + h.R.Height / 2, 0));
        return DebugState();
    }

    public string DebugCountIdentity()
    {
        Slot s = new Slot();
        s.Costs = new int[] { 1 };
        PoolUnit u = new PoolUnit();
        u.Name = "A";
        u.MaxPack = 3;
        Card c1 = new Card(); c1.Unit = "A";
        Card c2 = new Card(); c2.Unit = "B";
        s.Cards.Add(c1); s.Cards.Add(c2);
        int nullCount = CountCards(s, u);
        Card c3 = new Card(); c3.UnitId = "OTHER"; c3.Unit = "A";
        s.Cards.Add(c3);
        int nullWithForeign = CountCards(s, u);
        Card c4 = new Card(); c4.UnitId = "A"; c4.Unit = "DIFFERENT";
        s.Cards.Add(c4);
        PoolUnit u2 = new PoolUnit(); u2.UnitId = "A"; u2.Name = "A"; u2.MaxPack = 3;
        int idCount = CountCards(s, u2);
        Slot amb = new Slot(); amb.Costs = new int[] { 1 };
        PoolUnit a1 = new PoolUnit(); a1.Name = "DUP";
        PoolUnit a2 = new PoolUnit(); a2.Name = "DUP";
        amb.Pool = new PoolUnit[] { a1, a2 };
        bool ambiguous = FindUniquePoolByName(amb, "DUP") == null;
        return "nullCount=" + nullCount + " nullWithForeign=" + nullWithForeign +
            " idCount=" + idCount + " ambiguousRejected=" + ambiguous;
    }

    public string DebugImportRollback()
    {
        if (slots == null || activeSlot < 0 || activeSlot >= slots.Length) return "nodata";
        int cards = slots[activeSlot].Cards.Count;
        bool oldDirty = dirty;
        string oldQuery = poolQuery;
        int oldPoolScroll = poolScroll, oldDeckScroll = deckScroll;
        bool oldShowDeck = showDeckPane;
        importOldDiv = division;
        importOldSlots = slots;
        importOldActive = activeSlot;
        importOldDirty = oldDirty;
        importOldQuery = oldQuery;
        importOldPoolScroll = oldPoolScroll;
        importOldDeckScroll = oldDeckScroll;
        importOldShowDeck = oldShowDeck;
        importHadBackup = true;
        ApplyDivision(division, false);
        FailImport(division, "audit-rollback");
        return "dirty=" + dirty + " cards=" + (slots[activeSlot].Cards.Count) + "/" + slots[activeSlot].Costs.Length +
            " expectedCards=" + cards + " query=" + (poolQuery ?? "");
    }

    public string DebugLoadStrict()
    {
        if (slots == null || activeSlot < 0 || activeSlot >= slots.Length) return "nodata";
        Slot s = slots[activeSlot];
        PoolUnit sample = null;
        foreach (PoolUnit u in s.Pool) if (!string.IsNullOrEmpty(u.Name)) { sample = u; break; }
        if (sample == null) return "nosample";
        string path = Path.Combine(Application.StartupPath, "warnerd-strict-" + Guid.NewGuid().ToString("N") + ".json");
        string js = "{\"schema\":1,\"name\":\"strict-audit\",\"division\":\"" + division.Id +
            "\",\"divisionName\":\"audit\",\"updatedAt\":\"2026-11-05 00:00:00\",\"cards\":[" +
            "{\"slot\":\"" + s.Name + "\",\"unitId\":\"NONEXISTENT_ID\",\"unit\":\"" + sample.Name + "\",\"vet\":0,\"transport\":null,\"unitPrice\":0,\"transportPrice\":0}," +
            "{\"slot\":\"" + s.Name + "\",\"unitId\":null,\"unit\":\"" + sample.Name + "\",\"vet\":0,\"transport\":null,\"unitPrice\":0,\"transportPrice\":0}]}";
        try
        {
            File.WriteAllText(path, js, new UTF8Encoding(false));
            dirty = false;
            LoadDeck(path);
            return "cards=" + slots[activeSlot].Cards.Count + "/" + slots[activeSlot].Costs.Length + " " + DebugState();
        }
        finally { try { if (File.Exists(path)) File.Delete(path); } catch { } }
    }

    public string DebugState()
    {
        narrowMode = ClientSize.Width <= 1120;
        Slot s = (slots != null && activeSlot >= 0 && activeSlot < slots.Length) ? slots[activeSlot] : null;
        string cards = s == null ? "-" : s.Cards.Count + "/" + s.Costs.Length;
        return "slot=" + (s == null ? "-" : s.Name) + " cards=" + cards + " pool=" + poolView.Count +
            " dirty=" + dirty + " narrow=" + narrowMode + " showDeck=" + showDeckPane +
            " query=" + (poolQuery ?? "") + " ap=" + (slots == null ? 0 : TotalAP());
    }

    public string DebugFindMax(int max)
    {
        if (slots == null || activeSlot < 0 || activeSlot >= slots.Length) return null;
        foreach (PoolUnit u in slots[activeSlot].Pool) if (u.MaxPack == max) return u.UnitId;
        return null;
    }

    public string DebugFindUnknownMax()
    {
        if (slots == null) return null;
        for (int si = 0; si < slots.Length; si++)
        {
            foreach (PoolUnit u in slots[si].Pool)
                if (u.MaxPack <= 0)
                {
                    activeSlot = si;
                    poolScroll = 0;
                    RebuildPoolView();
                    return u.UnitId;
                }
        }
        return null;
    }

    public string DebugCountById(string id)
    {
        if (slots == null || activeSlot < 0 || activeSlot >= slots.Length) return "-";
        foreach (PoolUnit u in slots[activeSlot].Pool)
            if (u.UnitId == id) return CardCountText(slots[activeSlot], u);
        return "-";
    }

    public string DebugAdd(string id, int n)
    {
        if (slots == null || activeSlot < 0 || activeSlot >= slots.Length) return "nodata";
        PoolUnit u = null;
        foreach (PoolUnit x in slots[activeSlot].Pool) if (x.UnitId == id) { u = x; break; }
        if (u == null) return "missing";
        for (int i = 0; i < n; i++) AddUnit(activeSlot, u);
        Invalidate();
        return DebugState() + " count=" + CardCountText(slots[activeSlot], u);
    }

    public string DebugRemoveFirst()
    {
        if (slots == null || activeSlot < 0 || activeSlot >= slots.Length) return "nodata";
        if (slots[activeSlot].Cards.Count == 0) return "empty";
        PoolUnit u = FindPoolForCard(slots[activeSlot], slots[activeSlot].Cards[0]);
        Remove(activeSlot, 0);
        string count = u == null ? "-" : CardCountText(slots[activeSlot], u);
        return DebugState() + " count=" + count;
    }

    public string DebugSearch(string q)
    {
        poolSearch.Text = q ?? "";
        return DebugState();
    }

    public string DebugDeckView(bool on)
    {
        showDeckPane = on;
        Invalidate();
        return DebugState();
    }

    public bool DebugDirty { get { return (!webFallback && webDeck != null) ? webDeck.IsDirty : dirty; } }

    public UnitDeckWebPanel WebDeckForTest { get { return webDeck; } }
    public bool WebDeckFallbackForTest { get { return webFallback; } }

    public bool WebReadyForShot { get { return webDeck != null && webDeck.IsReady; } }
    public string WebStateForShot() { return webDeck == null ? "-" : webDeck.DebugState(); }
    public string WebDivisionForTest(string divId) { return webDeck == null ? "null" : webDeck.RequestDivisionForTest(divId); }

    public async Task<string> WebEvaluateForShot(string script)
    {
        return webDeck == null ? null : await webDeck.EvaluateAsync(script);
    }

    public async Task<string> WebTextForShot()
    {
        return webDeck == null ? null : await webDeck.EvaluateAsync("document.body.innerText.slice(0,2000)");
    }

    public async Task<byte[]> CaptureWebForShot()
    {
        if (webDeck == null) return null;
        byte[] png = await webDeck.CapturePreviewAsync();
        if (png == null) png = webDeck.CaptureWindowPng();
        return png;
    }

    public Rectangle WebBoundsForShot()
    {
        if (webDeck == null || FindForm() == null) return Rectangle.Empty;
        Point screen = webDeck.PointToScreen(Point.Empty);
        Point form = FindForm().Location;
        return new Rectangle(screen.X - form.X, screen.Y - form.Y, webDeck.Width, webDeck.Height);
    }

}

// =====================================================================
// W1-04C-BE：宿主双轨桥接、离线数据岛与出口脱敏（bridge-v1 §7.3）
// 所有方法均为纯函数，便于在无 UI 的自动化验证中直接复用生产代码。
// =====================================================================
public static class W104cHostBridge
{
    public const string Protocol = "warnerd-bridge-v1";
    public const string OfflineSnapshotPlaceholder = "<script type=\"application/json\" id=\"warnerd-offline-snapshot\">null</script>";
    public const string OfflineSnapshotOpenTag = "<script type=\"application/json\" id=\"warnerd-offline-snapshot\">";
    public const string LegacyExportPlaceholder = "const exportDocument = null;";
    public const string LocalPathRedaction = "[redacted-path]";
    public const int MaxJsonDepth = 64;
    public const int MaxClientMessageLength = 4096;

    static readonly string[] StudioAllowed = new string[] { "studio.generate", "studio.exportHtml", "studio.unit", "studio.rendered" };
    static readonly string[] SettingsAllowed = new string[] { "settings.init", "settings.ready", "settings.draft", "settings.trial", "settings.apply", "settings.restore", "settings.leave" };
    static readonly HashSet<string> LocalPathKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "sourceDir", "sourcePath", "localPath", "absolutePath", "rootDir", "baseDir", "installDir", "gameDir", "fullPath"
    };
    static readonly Regex LocalPathPattern = new Regex(
        @"(?:[A-Za-z]:[\\/]|\\\\[^\s\\/""'<>|]+\\|/(?:Users|home|tmp|var|etc)/|file:/{2,3})[^\s""'<>|]*",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    static readonly Regex ActionTokenPattern = new Regex(@"^[A-Za-z0-9._-]{1,64}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool IsStudioActionAllowed(string action) { return action != null && Array.IndexOf(StudioAllowed, action) >= 0; }
    public static bool IsSettingsActionAllowed(string action) { return action != null && Array.IndexOf(SettingsAllowed, action) >= 0; }
    public static bool IsForbiddenKey(string key) { return key == "__proto__" || key == "constructor" || key == "prototype"; }

    public static string RedactLocalPaths(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        return LocalPathPattern.Replace(text, LocalPathRedaction);
    }

    // 防御纵深：序列化后的 JSON 文本中若混入本机盘符/绝对路径，同样替换为占位符。
    public static string RedactLocalPathsInJsonText(string json)
    {
        return RedactLocalPaths(json);
    }

    // 扫描 JSON 原始文本中的属性名（含转义键名），任何位置出现原型污染键一律拒绝。
    public static bool ContainsForbiddenKey(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return false;
        int i = 0, n = raw.Length;
        while (i < n)
        {
            if (raw[i] != '"') { i++; continue; }
            int start = i;
            i++;
            bool closed = false;
            while (i < n)
            {
                char c = raw[i];
                if (c == '\\') { i += 2; continue; }
                if (c == '"') { i++; closed = true; break; }
                i++;
            }
            if (!closed) break;
            int j = i;
            while (j < n && char.IsWhiteSpace(raw[j])) j++;
            if (j < n && raw[j] == ':')
            {
                string token = raw.Substring(start, i - start);
                // 绝大多数属性名与三个禁止键无关；只有可能命中的候选才解码键名，
                // 避免大型报告 JSON 上为每个属性创建反序列化器造成性能损耗。
                if (token.IndexOf("proto", StringComparison.Ordinal) < 0
                    && token.IndexOf("constructor", StringComparison.Ordinal) < 0
                    && token.IndexOf('\\') < 0) continue;
                string key = null;
                try { key = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<string>(token); }
                catch (Exception) { key = null; }
                if (key != null && IsForbiddenKey(key)) return true;
            }
        }
        return false;
    }

    static bool JsonDepthAllowed(string raw)
    {
        int depth = 0;
        bool inStr = false, esc = false;
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (inStr)
            {
                if (esc) esc = false;
                else if (c == '\\') esc = true;
                else if (c == '"') inStr = false;
                continue;
            }
            if (c == '"') inStr = true;
            else if (c == '{' || c == '[')
            {
                depth++;
                if (depth > MaxJsonDepth) return false;
            }
            else if (c == '}' || c == ']') depth--;
        }
        return true;
    }

    static bool ContainsForbiddenKeyInObject(object value, int depth)
    {
        if (value == null || depth > 96) return false;
        Dictionary<string, object> dict = value as Dictionary<string, object>;
        if (dict != null)
        {
            foreach (KeyValuePair<string, object> kv in dict)
            {
                if (IsForbiddenKey(kv.Key)) return true;
                if (ContainsForbiddenKeyInObject(kv.Value, depth + 1)) return true;
            }
            return false;
        }
        object[] arr = value as object[];
        if (arr != null)
        {
            for (int i = 0; i < arr.Length; i++)
                if (ContainsForbiddenKeyInObject(arr[i], depth + 1)) return true;
        }
        return false;
    }

    // 双轨受理：warnerd-bridge-v1 请求信封 + 现网旧消息形状。
    // 成功时 action 为规范动作名、payload 为消息字典；失败时 errorCode 为脱敏错误码。
    public static bool TryNormalizeClientRequest(string raw, bool settingsTrack,
        out string action, out Dictionary<string, object> payload, out string errorCode,
        out string envelopeId, out long envelopeSeq, out bool isV1)
    {
        action = "";
        payload = null;
        errorCode = null;
        envelopeId = "";
        envelopeSeq = 0;
        isV1 = false;
        if (string.IsNullOrEmpty(raw) || raw.Length > 262144) { errorCode = "CONTRACT_SCHEMA_INVALID"; return false; }
        if (!JsonDepthAllowed(raw)) { errorCode = "CONTRACT_SCHEMA_INVALID"; return false; }
        if (ContainsForbiddenKey(raw)) { errorCode = "CONTRACT_SCHEMA_INVALID"; return false; }
        System.Web.Script.Serialization.JavaScriptSerializer ser = new System.Web.Script.Serialization.JavaScriptSerializer();
        ser.MaxJsonLength = int.MaxValue;
        object parsed;
        try { parsed = ser.DeserializeObject(raw); }
        catch (Exception) { errorCode = "JSON_PARSE_ERROR"; return false; }
        if (parsed == null) { errorCode = "CONTRACT_SCHEMA_INVALID"; return false; }
        if (ContainsForbiddenKeyInObject(parsed, 0)) { errorCode = "CONTRACT_SCHEMA_INVALID"; return false; }
        Dictionary<string, object> dict = parsed as Dictionary<string, object>;
        if (dict == null)
        {
            string literal = parsed as string;
            if (!settingsTrack && literal == "rendered")
            {
                action = "studio.rendered";
                payload = new Dictionary<string, object>();
                return true;
            }
            errorCode = "CONTRACT_SCHEMA_INVALID";
            return false;
        }
        object protoObj;
        if (dict.TryGetValue("protocol", out protoObj) && protoObj != null)
        {
            string protocol = protoObj as string;
            if (protocol == null || protocol != Protocol) { errorCode = "CONTRACT_VERSION_UNSUPPORTED"; return false; }
            isV1 = true;
            object idObj;
            if (dict.TryGetValue("id", out idObj) && idObj is string)
            {
                string id = (string)idObj;
                if (id.Length > 0 && id.Length <= 128) envelopeId = id;
            }
            object seqObj;
            if (dict.TryGetValue("seq", out seqObj))
            {
                if (seqObj is int) { int si = (int)seqObj; if (si > 0) envelopeSeq = si; }
                else if (seqObj is long) { long sl = (long)seqObj; if (sl > 0) envelopeSeq = sl; }
            }
            object actionObj;
            string requested = null;
            if (dict.TryGetValue("action", out actionObj) && actionObj is string)
            {
                requested = (string)actionObj;
                if (ActionTokenPattern.IsMatch(requested)) action = requested;
            }
            object typeObj;
            string type = null;
            if (dict.TryGetValue("type", out typeObj)) type = typeObj as string;
            if (type != "request") { errorCode = "CONTRACT_SCHEMA_INVALID"; return false; }
            string[] allowed = settingsTrack ? SettingsAllowed : StudioAllowed;
            if (requested == null || Array.IndexOf(allowed, requested) < 0) { errorCode = "ACTION_FORBIDDEN"; return false; }
            object payloadObj;
            Dictionary<string, object> pd = new Dictionary<string, object>();
            if (dict.TryGetValue("payload", out payloadObj) && payloadObj != null)
            {
                pd = payloadObj as Dictionary<string, object>;
                if (pd == null) { errorCode = "CONTRACT_SCHEMA_INVALID"; return false; }
            }
            action = requested;
            payload = pd;
            return true;
        }
        if (settingsTrack)
        {
            object typeObj;
            string type = null;
            if (dict.TryGetValue("type", out typeObj)) type = typeObj as string;
            if (string.IsNullOrEmpty(type)) { errorCode = "CONTRACT_SCHEMA_INVALID"; return false; }
            string candidate = "settings." + type;
            if (!IsSettingsActionAllowed(candidate)) { errorCode = "ACTION_FORBIDDEN"; return false; }
            action = candidate;
            payload = dict;
            return true;
        }
        object studioTypeObj;
        if (dict.TryGetValue("type", out studioTypeObj) && studioTypeObj != null)
        {
            string t = studioTypeObj as string;
            if (t == "generate") { action = "studio.generate"; payload = dict; return true; }
            if (t == "exportHtml") { action = "studio.exportHtml"; payload = dict; return true; }
            if (t != null) { errorCode = "ACTION_FORBIDDEN"; return false; }
        }
        object unitObj, oldObj;
        if (dict.TryGetValue("unit", out unitObj) && dict.TryGetValue("old", out oldObj) && unitObj is string && oldObj is bool)
        {
            action = "studio.unit";
            payload = dict;
            return true;
        }
        errorCode = "CONTRACT_SCHEMA_INVALID";
        return false;
    }

    public static string EscapeForScriptData(string json)
    {
        if (json == null) return "";
        return json.Replace("<", "\\u003c").Replace("\u2028", "\\u2028").Replace("\u2029", "\\u2029");
    }

    // 数据岛优先；模板无数据岛占位时回退现网 const exportDocument = null; 词法绑定。
    public static string BuildExportDocument(string template, string sanitizedJson)
    {
        if (template == null) throw new InvalidOperationException("导出模板为空。");
        string escaped = EscapeForScriptData(sanitizedJson ?? "");
        string document;
        int island = template.IndexOf(OfflineSnapshotPlaceholder, StringComparison.Ordinal);
        if (island >= 0)
        {
            string replacement = OfflineSnapshotOpenTag + escaped + "</script>";
            document = template.Substring(0, island) + replacement + template.Substring(island + OfflineSnapshotPlaceholder.Length);
        }
        else if (template.IndexOf(LegacyExportPlaceholder, StringComparison.Ordinal) >= 0)
            document = template.Replace(LegacyExportPlaceholder, "const exportDocument = " + escaped + ";");
        else
            throw new InvalidOperationException("导出模板缺少离线快照占位符。");
        // 离线导出物不得保留仅宿主机虚拟主机可解析的字体样式表引用。
        return document.Replace("<link rel=\"stylesheet\" href=\"https://warnerd-assets.local/fonts/warnerd-fonts.css\">", "");
    }

    static bool IsLocalPathKey(string key)
    {
        return key != null && LocalPathKeys.Contains(key);
    }

    static object SanitizeReportValue(object value, int depth)
    {
        if (depth > MaxJsonDepth) throw new InvalidOperationException("报告结构超出安全深度。");
        Dictionary<string, object> dict = value as Dictionary<string, object>;
        if (dict != null)
        {
            Dictionary<string, object> clean = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, object> kv in dict)
            {
                if (IsForbiddenKey(kv.Key)) throw new InvalidOperationException("报告包含不安全字段。");
                if (IsLocalPathKey(kv.Key)) continue;
                clean[kv.Key] = SanitizeReportValue(kv.Value, depth + 1);
            }
            return clean;
        }
        object[] arr = value as object[];
        if (arr != null)
        {
            object[] clean = new object[arr.Length];
            for (int i = 0; i < arr.Length; i++) clean[i] = SanitizeReportValue(arr[i], depth + 1);
            return clean;
        }
        string s = value as string;
        if (s != null)
        {
            if (LocalPathPattern.IsMatch(s)) return LocalPathRedaction;
            return s;
        }
        return value;
    }

    // 宿主出口强制脱敏：递归剥离 sourceDir 等本机路径字段，并清除字符串中的盘符/绝对路径。
    // 解析或深度校验失败时抛出异常（Fail-Closed），调用方不得回退发送原始 JSON。
    public static string SanitizeReportJson(string json)
    {
        if (string.IsNullOrEmpty(json)) throw new InvalidOperationException("报告内容为空。");
        if (!JsonDepthAllowed(json)) throw new InvalidOperationException("报告结构超出安全深度。");
        if (ContainsForbiddenKey(json)) throw new InvalidOperationException("报告包含不安全字段。");
        System.Web.Script.Serialization.JavaScriptSerializer ser = new System.Web.Script.Serialization.JavaScriptSerializer();
        ser.MaxJsonLength = int.MaxValue;
        object parsed = ser.DeserializeObject(json);
        if (!(parsed is Dictionary<string, object>)) throw new InvalidOperationException("报告 JSON 格式无效。");
        object clean = SanitizeReportValue(parsed, 0);
        return ser.Serialize(clean);
    }

    public static string BuildStudioReportMessage(string lang, bool cyan, bool round,
        string oldVer, string newVer, long elapsedMs, bool cacheHit,
        string sanitizedDoc, long seq, int reqId)
    {
        if (string.IsNullOrEmpty(sanitizedDoc)) throw new InvalidOperationException("报告内容为空。");
        System.Web.Script.Serialization.JavaScriptSerializer ser = new System.Web.Script.Serialization.JavaScriptSerializer();
        ser.MaxJsonLength = int.MaxValue;
        Dictionary<string, object> d = new Dictionary<string, object>();
        d["type"] = "report";
        d["lang"] = lang ?? "zh";
        d["cyan"] = cyan;
        d["round"] = round;
        d["oldVer"] = oldVer ?? "";
        d["newVer"] = newVer ?? "";
        d["elapsedMs"] = elapsedMs;
        d["cacheHit"] = cacheHit;
        d["seq"] = seq;
        d["reqId"] = reqId;
        string meta = ser.Serialize(d);
        if (meta.Length < 2 || meta[meta.Length - 1] != '}') throw new InvalidOperationException("报告消息序列化失败。");
        return meta.Substring(0, meta.Length - 1) + ",\"doc\":" + sanitizedDoc + "}";
    }

    // 发往页面的错误消息统一脱敏：含本机路径、原始堆栈/异常类型或非中文原文时回退到受控中文提示。
    public static string SanitizeErrorMessage(string message, string fallback)
    {
        string safeFallback = string.IsNullOrEmpty(fallback) ? "操作失败，请重试。" : fallback;
        if (string.IsNullOrEmpty(message)) return safeFallback;
        string text = message;
        if (LocalPathPattern.IsMatch(text)
            || text.IndexOf("Exception", StringComparison.OrdinalIgnoreCase) >= 0
            || text.IndexOf("StackTrace", StringComparison.OrdinalIgnoreCase) >= 0
            || text.IndexOf(" at ", StringComparison.Ordinal) >= 0
            || text.IndexOf(".cs", StringComparison.OrdinalIgnoreCase) >= 0
            || text.IndexOf("System.", StringComparison.Ordinal) >= 0)
            return safeFallback;
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\r' || c == '\n' || c == '\t') { sb.Append(' '); continue; }
            if (char.IsControl(c)) continue;
            sb.Append(c);
        }
        string cleaned = sb.ToString().Trim();
        if (cleaned.Length == 0) return safeFallback;
        bool hasCjk = false;
        for (int i = 0; i < cleaned.Length; i++)
            if (cleaned[i] >= '\u4e00' && cleaned[i] <= '\u9fff') { hasCjk = true; break; }
        if (!hasCjk) return safeFallback;
        if (cleaned.Length > 160) cleaned = cleaned.Substring(0, 160) + "…";
        return cleaned;
    }

    public static string SettingsFailureMessage(Exception ex)
    {
        if (ex == null) return "设置操作失败，请重试。";
        string m = ex.Message ?? "";
        if (ex is InvalidDataException)
        {
            if (m.IndexOf("Invalid display settings", StringComparison.OrdinalIgnoreCase) >= 0) return "显示设置无效，请检查分辨率与选项。";
            if (m.IndexOf("Invalid background", StringComparison.OrdinalIgnoreCase) >= 0) return "背景选择无效，请重新选择。";
            return "设置内容无效，请检查后重试。";
        }
        if (ex is InvalidOperationException)
        {
            if (m.IndexOf("Trial already active", StringComparison.OrdinalIgnoreCase) >= 0) return "已有待确认的显示预览，请先保留或还原。";
            if (m.IndexOf("Display trial expired", StringComparison.OrdinalIgnoreCase) >= 0
                || m.IndexOf("Try the display settings first", StringComparison.OrdinalIgnoreCase) >= 0)
                return "显示预览已过期或尚未就绪，请重新预览后再应用。";
            return "当前设置状态不允许此操作，请重试。";
        }
        if (ex is UnauthorizedAccessException) return "设置保存失败，请检查文件访问权限。";
        if (ex is IOException) return "设置保存失败，请检查文件访问后重试。";
        return "设置操作失败，请重试。";
    }

    public static Dictionary<string, object> BuildBridgeErrorResponse(string id, long seq, string action,
        string code, string detailSanitized, string reason)
    {
        string safeCode = string.IsNullOrEmpty(code) ? "CONTRACT_SCHEMA_INVALID" : code;
        Dictionary<string, object> error = new Dictionary<string, object>();
        error["code"] = safeCode;
        error["category"] = safeCode == "ACTION_FORBIDDEN" ? "security" : "contract";
        error["retryable"] = false;
        error["userMessageKey"] = safeCode == "ACTION_FORBIDDEN" ? "err.action_forbidden" : "err.contract_schema_invalid";
        string detail = RedactLocalPaths(detailSanitized ?? "");
        if (detail.Length > 200) detail = detail.Substring(0, 200);
        error["detailSanitized"] = detail;
        error["source"] = "host";
        if (!string.IsNullOrEmpty(reason)) error["reason"] = reason;
        Dictionary<string, object> response = new Dictionary<string, object>();
        response["protocol"] = Protocol;
        response["type"] = "response";
        response["id"] = string.IsNullOrEmpty(id) ? null : id;
        response["seq"] = seq;
        response["action"] = (action != null && ActionTokenPattern.IsMatch(action)) ? action : "";
        response["ok"] = false;
        response["data"] = null;
        response["error"] = error;
        response["timestampUtc"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
        return response;
    }
}

// =====================================================================
// 版本改动：旧/新 + 三视角（师级 / 单项 / 省流）
// =====================================================================
public class PatchPage : Page
{
    const string StudioUrl = "https://warnerd-patch.local/index.html";
    readonly AppForm app;
    WebView2 browser;
    CoreWebView2 core;
    CoreWebView2Environment webEnv;
    Task browserInitTask;
    int patchRestarts;
    bool restoreReport;
    readonly Button retryBrowser = new Button();
    readonly Label browserNotice = new Label();
    BackgroundWorker worker;
    string html;
    string status = "";
    string reportOld, reportNew;
    long reportElapsedMs;
    bool reportCacheHit;
    bool generating, reportRendered, pageReady, browserStarted, autoGeneratePending, autoGenerateRequested;
    int revision, runningRevision;
    long postSeq;
    int reportRevision;
    string documentUrl;
    string pendingOld, pendingNew;
    bool hasPending;
    bool pendingForceSelect;
    readonly List<SnapVersion> versions = new List<SnapVersion>();
    string defaultOld = "", defaultNew = "";
    string shotScenario = "", shotTheme = "yellow", shotLang = "zh";
    int shotWidth;
    int shotStage;

    sealed class SnapVersion
    {
        public string Id, Date, Tag;
    }

    sealed class PatchResult
    {
        public string Html, OldVersion, NewVersion;
        public long ElapsedMs;
        public bool CacheHit;
        public int Revision;
    }

    public PatchPage(AppForm a) : base("版本改动")
    {
        app = a;
        browserNotice.Dock = DockStyle.Top;
        browserNotice.Height = 50;
        browserNotice.TextAlign = ContentAlignment.MiddleLeft;
        browserNotice.ForeColor = SystemColors.ControlLightLight;
        retryBrowser.Dock = DockStyle.Top;
        retryBrowser.Height = 32;
        retryBrowser.Visible = false;
        retryBrowser.Click += delegate { patchRestarts=0; browserStarted=false; BeginBrowserStartup(); };
        Controls.Add(retryBrowser);
        Controls.Add(browserNotice);
        ParseShotArgs();
        RefreshVersions();
        worker = new BackgroundWorker();
        worker.DoWork += delegate(object s, DoWorkEventArgs e)
        {
            object[] args = (object[])e.Argument;
            string oldName = (string)args[0], newName = (string)args[1];
            int req = (int)args[2];
            bool developer = Array.Exists(Environment.GetCommandLineArgs(), arg => arg == "/patchdev");
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            string document = SnapshotService.StudioDocument(oldName, newName, developer);
            bool hit = SnapshotService.LastCacheHit;
            sw.Stop();
            e.Result = new PatchResult { Html = document, OldVersion = oldName, NewVersion = newName, ElapsedMs = sw.ElapsedMilliseconds, CacheHit = hit, Revision = req };
        };
        worker.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs e)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { try { BeginInvoke(new Action(delegate { CompleteGeneration(e); })); } catch (InvalidOperationException) { } }
            else CompleteGeneration(e);
        };
    }

    void RefreshVersions()
    {
        string selectedOld = defaultOld, selectedNew = defaultNew;
        List<string> names = new List<string>();
        try
        {
            foreach (string f in Directory.GetFiles(SnapshotStore.CacheDir, "*.json"))
            {
                string n = Path.GetFileNameWithoutExtension(f);
                if (!n.StartsWith("_")) names.Add(n);
            }
        }
        catch { }
        names.Sort(StringComparer.Ordinal);
        Dictionary<string, SnapshotStore.SourceRec> sources = SnapshotStore.LoadSources();
        versions.Clear();
        foreach (string n in names)
        {
            SnapshotStore.SourceRec rec;
            sources.TryGetValue(n, out rec);
            string date = rec == null ? "" : (rec.Date ?? "");
            if (string.IsNullOrEmpty(date))
            {
                try { date = File.GetLastWriteTime(Path.Combine(SnapshotStore.CacheDir, n + ".json")).ToString("yyyy-MM-dd"); } catch { }
            }
            string tag = n == "base" ? "CURRENT" : (n.EndsWith("_VIP", StringComparison.OrdinalIgnoreCase) ? "VIP" : (n.EndsWith("_stable", StringComparison.OrdinalIgnoreCase) ? "STABLE" : "RELEASE"));
            versions.Add(new SnapVersion { Id = n, Date = date, Tag = tag });
        }
        versions.Sort(delegate(SnapVersion x, SnapVersion y)
        {
            int c = string.Compare(x.Date, y.Date, StringComparison.Ordinal);
            return c != 0 ? c : string.Compare(x.Id, y.Id, StringComparison.Ordinal);
        });
        if (versions.Count >= 2)
        {
            defaultOld = versions[versions.Count - 2].Id;
            defaultNew = versions[versions.Count - 1].Id;
        }
        else
        {
            defaultOld = versions.Count == 1 ? versions[0].Id : "";
            defaultNew = "";
        }
        if (!string.IsNullOrEmpty(selectedOld) && FindVersion(selectedOld) != null) defaultOld = selectedOld;
        if (!string.IsNullOrEmpty(selectedNew) && FindVersion(selectedNew) != null) defaultNew = selectedNew;
    }

    SnapVersion FindVersion(string id)
    {
        for (int i = 0; i < versions.Count; i++) if (versions[i].Id == id) return versions[i];
        return null;
    }

    int FindVersionIndex(string id)
    {
        for (int i = 0; i < versions.Count; i++) if (versions[i].Id == id) return i;
        return -1;
    }

    public void ReloadVersions()
    {
        RefreshVersions();
        if (pageReady) PostVersions(false);
    }

    public bool SelectVersionPair(string versionA, string versionB)
    {
        RefreshVersions();
        if (string.IsNullOrEmpty(versionA) || string.IsNullOrEmpty(versionB) || versionA == versionB) return false;
        int idxA = FindVersionIndex(versionA);
        int idxB = FindVersionIndex(versionB);
        if (idxA < 0 || idxB < 0) return false;
        defaultOld = idxA < idxB ? versions[idxA].Id : versions[idxB].Id;
        defaultNew = idxA < idxB ? versions[idxB].Id : versions[idxA].Id;
        if (pageReady)
        {
            pendingForceSelect = false;
            PostVersions(true);
        }
        else
        {
            pendingForceSelect = true;
        }
        return true;
    }

    public string SelectedOldForTest { get { return defaultOld; } }
    public string SelectedNewForTest { get { return defaultNew; } }

    public void SyncAppearance()
    {
        if (pageReady) PostAppearance();
    }

    static string ResolveAssetsDir()
    {
        try
        {
            string cur = Application.StartupPath;
            for (int i = 0; i < 5 && !string.IsNullOrEmpty(cur); i++)
            {
                string cand = Path.Combine(cur, "assets");
                if (Directory.Exists(cand)) return cand;
                DirectoryInfo parent = Directory.GetParent(cur);
                if (parent == null) break;
                cur = parent.FullName;
            }
        }
        catch { }
        return null;
    }

    void ResetBrowserControl()
    {
        pageReady = false;
        core = null;
        webEnv = null;
        if (browser != null)
        {
            try { Controls.Remove(browser); } catch { }
            try { browser.Dispose(); } catch { }
            browser = null;
        }
    }

    Task EnsureBrowserAsync()
    {
        if (core != null && pageReady) return Task.FromResult(0);
        if (browserInitTask != null) return browserInitTask;
        browserInitTask = EnsureBrowserCoreAsync();
        return browserInitTask;
    }

    async Task EnsureBrowserCoreAsync()
    {
        try
        {
            if (!(System.Threading.SynchronizationContext.Current is WindowsFormsSynchronizationContext))
                System.Threading.SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            if (browser == null)
            {
                browser = new WebView2();
                browser.DefaultBackgroundColor = Endfield.BgBase;
                browser.Dock = DockStyle.Fill;
                Controls.Add(browser);
                PositionBrowser();
            }
            EmbeddedWebView.PrepareLoader();
            CoreWebView2EnvironmentOptions options = new CoreWebView2EnvironmentOptions(
                "--disable-background-timer-throttling --disable-renderer-backgrounding --disable-backgrounding-occluded-windows --disable-features=CalculateNativeWinOcclusion");
            Task<CoreWebView2Environment> create = CoreWebView2Environment.CreateAsync(null, EmbeddedWebView.UserDataFolder, options);
            if (await Task.WhenAny(create, Task.Delay(30000)) != create) throw new TimeoutException("WebView2 启动超时");
            CoreWebView2Environment env = await create;
            if (IsDisposed || browser == null) return;
            webEnv = env;
            Task initialize = browser.EnsureCoreWebView2Async(env);
            if (await Task.WhenAny(initialize, Task.Delay(30000)) != initialize) throw new TimeoutException("WebView2 初始化超时");
            await initialize;
            if (IsDisposed || browser == null) return;
            core = browser.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            string assetsDir = ResolveAssetsDir();
            if (!string.IsNullOrEmpty(assetsDir))
            {
                try { core.SetVirtualHostNameToFolderMapping("warnerd-assets.local", assetsDir, CoreWebView2HostResourceAccessKind.Allow); }
                catch { }
            }
            documentUrl = StudioUrl + "?shell=1";
            core.AddWebResourceRequestedFilter(StudioUrl + "*", CoreWebView2WebResourceContext.Document);
            core.WebResourceRequested += delegate(object sender, CoreWebView2WebResourceRequestedEventArgs e)
            {
                if (e.Request.Uri == documentUrl)
                    e.Response = env.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(StudioTemplate())), 200, "OK", "Content-Type: text/html; charset=utf-8");
            };
            core.NavigationStarting += delegate(object sender, CoreWebView2NavigationStartingEventArgs e)
            {
                e.Cancel = e.Uri != documentUrl && e.Uri != "about:blank";
            };
            var navigation = new TaskCompletionSource<bool>();
            core.ProcessFailed += delegate(object sender, CoreWebView2ProcessFailedEventArgs e)
            {
                if (sender != core || IsDisposed || Disposing || !IsHandleCreated) return;
                var kind=e.ProcessFailedKind;
                if (kind!=CoreWebView2ProcessFailedKind.BrowserProcessExited &&
                    kind!=CoreWebView2ProcessFailedKind.RenderProcessExited) return;
                if (navigation.TrySetException(new IOException("WebView2 "+kind))) return;
                BeginInvoke((MethodInvoker)delegate {
                    if (IsDisposed || Disposing || sender!=core) return;
                    restoreReport=!worker.IsBusy && !string.IsNullOrEmpty(html);
                    reportRendered=false;
                    ResetBrowserControl();
                    browserStarted=false;
                    if (++patchRestarts<=2) { BeginBrowserStartup(); return; }
                    browserStarted=true;
                    generating=false;
                    UseWaitCursor=false;
                    browserNotice.Text=AppState.DetailEnglish?"Report view interrupted. Retry to reopen.":"报告视图中断，请重新加载。";
                    browserNotice.Visible=true;
                    retryBrowser.Text=AppState.DetailEnglish?"Retry":"重新加载";
                    retryBrowser.Visible=true;
                });
            };
            core.NavigationCompleted += delegate(object sender, CoreWebView2NavigationCompletedEventArgs e)
            {
                if (IsDisposed || sender != core) return;
                if (!e.IsSuccess)
                {
                    navigation.TrySetException(new IOException("NavigationCompleted: " + e.WebErrorStatus));
                    return;
                }
                if (browser != null && browser.Source != null && browser.Source.AbsoluteUri == documentUrl)
                {
                    pageReady = true; browserStarted = true;
                    browserNotice.Visible = false;
                    retryBrowser.Visible = false;
                    PositionBrowser();
                    bool forceSelect = pendingForceSelect;
                    pendingForceSelect = false;
                    PostVersions(forceSelect); PostAppearance();
                    if (autoGeneratePending)
                    {
                        autoGeneratePending = false;
                        StartGeneration(defaultOld, defaultNew);
                    }
                    else if (restoreReport && !worker.IsBusy) PostReport();
                    restoreReport=false;
                    navigation.TrySetResult(true);
                }
            };
            core.WebMessageReceived += delegate(object sender, CoreWebView2WebMessageReceivedEventArgs e)
            {
                if (sender != core || e.Source != documentUrl || string.IsNullOrEmpty(e.WebMessageAsJson) || e.WebMessageAsJson.Length > W104cHostBridge.MaxClientMessageLength) return;
                HandleStudioMessage(e.WebMessageAsJson);
            };
            core.Navigate(documentUrl);
            if (await Task.WhenAny(navigation.Task, Task.Delay(30000)) != navigation.Task)
                throw new TimeoutException("NavigationCompleted: timeout");
            await navigation.Task;
        }
        finally
        {
            browserInitTask = null;
        }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        BeginBrowserStartup();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        BeginBrowserStartup();
    }

    void BeginBrowserStartup()
    {
        if (app == null || !Visible || !IsHandleCreated || browserStarted || IsDisposed || Disposing) return;
        browserStarted = true;
        retryBrowser.Visible = false;
        browserNotice.Text = AppState.DetailEnglish ? "Opening Patch Notes…" : "正在打开版本改动…";
        browserNotice.Visible = true;
        BeginInvoke(new Action(async delegate
        {
            if (IsDisposed || Disposing) return;
            if (!Visible) { browserStarted = false; return; }
            PrepareShotWindow();
            await StartBrowserAsync();
        }));
    }

    void ParseShotArgs()
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "/patch" && i + 3 < args.Length)
            {
                shotScenario = args[i + 2];
                shotWidth = 0;
                if (i + 3 < args.Length) int.TryParse(args[i + 3], out shotWidth);
                shotTheme = i + 4 < args.Length ? args[i + 4] : "yellow";
                shotLang = i + 5 < args.Length ? args[i + 5] : "zh";
                return;
            }
        }
    }

    void PrepareShotWindow()
    {
        if (string.IsNullOrEmpty(shotScenario)) return;
        Form f = FindForm();
        if (f == null) return;
        try
        {
            if (shotWidth > 0) f.ClientSize = new Size(shotWidth, Math.Max(680, Math.Min(720, Screen.PrimaryScreen.WorkingArea.Height - 60)));
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(40, 20);
            f.ShowInTaskbar = true;
            f.TopMost = true;
            f.Activate();
            if (shotTheme == "cyan") app.SetPaletteForShot(true);
            if (shotLang == "en") app.SetLanguageForTest(true);
            f.BringToFront();
        }
        catch { }
    }

    void FinishRendered()
    {
        reportRendered = true;
        generating = false;
        autoGenerateRequested = false;
        status = reportOld + " → " + reportNew;
        UseWaitCursor = false;
        if (hasPending) StartPending();
    }

    async void ApplyShotScenario()
    {
        try
        {
            if (shotScenario == "clickgen")
            {
                if (shotStage == 0)
                {
                    shotStage = 1;
                    generating = false;
                    UseWaitCursor = false;
                    await core.ExecuteScriptAsync("window.__R10__.setDraft('20261023_1','20261127_1');document.getElementById('btnGenerate').click();");
                    return;
                }
                string stateJson = await core.ExecuteScriptAsync("JSON.stringify(window.__R10__.getState())");
                try { File.WriteAllText(Path.Combine(Application.StartupPath, "r10-gen-click-test.txt"), stateJson, new UTF8Encoding(false)); } catch { }
                FinishRendered();
                return;
            }
            string script = "";
            if (shotScenario == "stale") script = "window.__R10__.setDraft('20261023_1','20261127_1');window.__R10__.openExport();";
            else if (shotScenario == "loading") script = "window.__R10__.setLoading();";
            else if (shotScenario == "same") script = "window.__R10__.setSame();";
            if (shotScenario == "nav")
            {
                string nav = await core.ExecuteScriptAsync("(function(){var b=document.querySelector('[data-jump-div]');if(!b)return 'missing';var t0=window.__PATCH_APP__.getState().renderToken;b.click();var a=window.__PATCH_APP__.getState().openDivCount;b.click();var c=window.__PATCH_APP__.getState().openDivCount;var t1=window.__PATCH_APP__.getState().renderToken;return JSON.stringify({opened:a,closed:c,renderTokenSame:t0===t1});})()");
                try { File.WriteAllText(Path.Combine(Application.StartupPath, "r10-nav-test.txt"), nav, new UTF8Encoding(false)); } catch { }
            }
            if (!string.IsNullOrEmpty(script)) await core.ExecuteScriptAsync(script);
            await System.Threading.Tasks.Task.Delay(350);
        }
        catch { }
        FinishRendered();
    }

    async System.Threading.Tasks.Task StartBrowserAsync()
    {
        Exception failure = null;
        try { await EnsureBrowserAsync(); }
        catch (Exception ex) { failure = ex; }
        if (failure == null) return;
        if (IsDisposed || Disposing) return;
        ResetBrowserControl();
        browserInitTask = null;
        browserStarted = false;
        status = (AppState.DetailEnglish ? "Cannot open Patch Notes: " : "无法打开版本改动：")
            + W104cHostBridge.SanitizeErrorMessage(failure.Message, AppState.DetailEnglish ? "Please retry." : "请重试。");
        browserNotice.Text = status;
        browserNotice.Visible = true;
        retryBrowser.Text = AppState.DetailEnglish ? "Retry" : "重新加载";
        retryBrowser.Visible = true;
        try
        {
            File.AppendAllText(Path.Combine(AppState.CacheDir, "patch-startup.log"),
                DateTime.Now.ToString("s") + " " + failure + Environment.NewLine);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    static string PayloadString(Dictionary<string, object> payload, string key)
    {
        if (payload == null) return "";
        object value;
        if (!payload.TryGetValue(key, out value) || value == null) return "";
        return Convert.ToString(value);
    }

    // 双轨受理 studio.*：warnerd-bridge-v1 请求信封 + 现网旧消息形状。
    void HandleStudioMessage(string raw)
    {
        string action;
        Dictionary<string, object> payload;
        string errorCode;
        string envelopeId;
        long envelopeSeq;
        bool isV1;
        if (!W104cHostBridge.TryNormalizeClientRequest(raw, false, out action, out payload, out errorCode,
            out envelopeId, out envelopeSeq, out isV1))
        {
            RejectStudioMessage(errorCode, envelopeId, envelopeSeq, action, isV1);
            return;
        }
        if (action == "studio.generate")
        {
            StartGeneration(PayloadString(payload, "oldVer"), PayloadString(payload, "newVer"));
            return;
        }
        if (action == "studio.exportHtml")
        {
            // 宿主忽略载荷中的路径/文件名，仅导出当前已载入报告。
            ExportLoaded();
            return;
        }
        if (action == "studio.unit")
        {
            string uid = payload != null && payload.ContainsKey("unit") ? payload["unit"] as string : null;
            object oldObj = payload != null && payload.ContainsKey("old") ? payload["old"] : null;
            if (!(oldObj is bool)) return;
            if (string.IsNullOrEmpty(uid) || uid.Length > 250 || string.IsNullOrEmpty(reportOld)) return;
            if (app.SetVersion((bool)oldObj ? reportOld : reportNew, false)) app.ShowUnitDetail(uid);
            return;
        }
        if (action == "studio.rendered")
        {
            if (!string.IsNullOrEmpty(shotScenario)) { ApplyShotScenario(); return; }
            FinishRendered();
            return;
        }
    }

    void RejectStudioMessage(string errorCode, string envelopeId, long envelopeSeq, string echoAction, bool isV1)
    {
        string code = string.IsNullOrEmpty(errorCode) ? "CONTRACT_SCHEMA_INVALID" : errorCode;
        string message = code == "ACTION_FORBIDDEN" ? "不支持的操作。" : "消息格式无效，已拒绝。";
        if (isV1 && core != null)
        {
            Dictionary<string, object> response = W104cHostBridge.BuildBridgeErrorResponse(
                envelopeId, envelopeSeq, echoAction, code, message,
                code == "ACTION_FORBIDDEN" ? "action_not_in_allowlist" : "invalid_message");
            try
            {
                System.Web.Script.Serialization.JavaScriptSerializer ser = new System.Web.Script.Serialization.JavaScriptSerializer();
                ser.MaxJsonLength = int.MaxValue;
                core.PostWebMessageAsJson(ser.Serialize(response));
            }
            catch (InvalidOperationException) { }
            catch (System.Runtime.InteropServices.COMException) { }
            return;
        }
        PostError(message);
    }

    long NextPostSeq()
    {
        postSeq++;
        return postSeq;
    }

    int CurrentRequestId()
    {
        return runningRevision > 0 ? runningRevision : revision;
    }

    void LogPatchHostError(string stage, Exception ex)
    {
        try
        {
            string dir = AppState.CacheDir;
            if (string.IsNullOrEmpty(dir)) return;
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "patch-host.log"),
                DateTime.UtcNow.ToString("s") + " " + stage + " " + (ex == null ? "" : ex.ToString()) + Environment.NewLine);
        }
        catch (Exception) { }
    }

    async void CompleteGeneration(RunWorkerCompletedEventArgs e)
    {
        if (IsDisposed) return;
        if (e.Error != null || e.Cancelled)
        {
            if (e.Error != null) LogPatchHostError("generate", e.Error);
            FinishGenerationFailure(e.Error != null ? "生成报告失败，请检查快照后重试。" : "生成已取消");
            return;
        }
        PatchResult result = e.Result as PatchResult;
        if (result == null)
        {
            FinishGenerationFailure("生成结果为空");
            return;
        }
        if (result.Revision != revision)
        {
            generating = false;
            UseWaitCursor = false;
            if (hasPending) StartPending();
            return;
        }
        try
        {
            if (core == null || !pageReady) await EnsureBrowserAsync();
            if (IsDisposed) return;
            html = result.Html;
            reportOld = result.OldVersion;
            reportNew = result.NewVersion;
            reportElapsedMs = result.ElapsedMs;
            reportCacheHit = result.CacheHit;
            reportRevision = result.Revision;
            reportRendered = false;
            status = "正在渲染 " + reportOld + " → " + reportNew;
            PostReport();
        }
        catch (Exception ex)
        {
            LogPatchHostError("display-report", ex);
            FinishGenerationFailure("无法显示报告，请重试。");
        }
    }

    void FinishGenerationFailure(string message)
    {
        string safeMessage = W104cHostBridge.SanitizeErrorMessage(message, "生成失败，请重试。");
        generating = false;
        autoGenerateRequested = false;
        reportRendered = false;
        UseWaitCursor = false;
        status = "生成失败：" + safeMessage;
        if (hasPending) StartPending();
        else PostError(safeMessage);
    }

    void StartPending()
    {
        if (!hasPending) return;
        hasPending = false;
        StartGeneration(pendingOld, pendingNew);
    }

    void StartGeneration(string oldName, string newName)
    {
        if (string.IsNullOrEmpty(oldName) || string.IsNullOrEmpty(newName))
        {
            UseWaitCursor = false;
            PostError("请选择旧/新快照。");
            return;
        }
        if (oldName == newName)
        {
            UseWaitCursor = false;
            PostError("旧/新快照不能相同。");
            return;
        }
        if (FindVersion(oldName) == null || FindVersion(newName) == null)
        {
            UseWaitCursor = false;
            PostError("快照列表已变化，请重新选择。");
            return;
        }
        if (generating || worker.IsBusy)
        {
            hasPending = true;
            pendingOld = oldName;
            pendingNew = newName;
            revision++;
            return;
        }
        revision++;
        runningRevision = revision;
        generating = true;
        reportRendered = false;
        UseWaitCursor = true;
        status = "正在解析快照并生成改动…";
        PostLoading(runningRevision, oldName, newName);
        worker.RunWorkerAsync(new object[] { oldName, newName, runningRevision });
    }

    void PostLoading(int req, string oldName, string newName)
    {
        if (core == null) return;
        Dictionary<string, object> d = new Dictionary<string, object>();
        d["type"] = "loading"; d["reqId"] = req; d["oldVer"] = oldName; d["newVer"] = newName;
        d["stageZh"] = "正在检查快照并生成差异…"; d["stageEn"] = "Checking snapshots and computing the diff…";
        Post(d);
    }

    void PostError(string message)
    {
        if (core == null) return;
        string safeMessage = W104cHostBridge.SanitizeErrorMessage(message, "操作失败，请重试。");
        Dictionary<string, object> d = new Dictionary<string, object>();
        d["type"] = "error"; d["message"] = safeMessage; d["reqId"] = CurrentRequestId();
        Post(d);
    }

    void PostReport()
    {
        if (core == null || string.IsNullOrEmpty(html)) return;
        string safeDoc;
        try
        {
            safeDoc = W104cHostBridge.SanitizeReportJson(html);
        }
        catch (Exception ex)
        {
            LogPatchHostError("sanitize-report", ex);
            generating = false;
            autoGenerateRequested = false;
            reportRendered = false;
            UseWaitCursor = false;
            PostError("报告数据安全检查失败，请重新生成。");
            return;
        }
        string lang = AppState.DetailEnglish ? "en" : "zh";
        long seq = NextPostSeq();
        int reqId = reportRevision > 0 ? reportRevision : CurrentRequestId();
        string message;
        try
        {
            message = W104cHostBridge.BuildStudioReportMessage(lang, Endfield.Wuling, Endfield.Radius > 0,
                reportOld, reportNew, reportElapsedMs, reportCacheHit, safeDoc, seq, reqId);
        }
        catch (Exception ex)
        {
            LogPatchHostError("build-report", ex);
            generating = false;
            autoGenerateRequested = false;
            UseWaitCursor = false;
            PostError("报告消息生成失败，请重新生成。");
            return;
        }
        try { core.PostWebMessageAsJson(message); }
        catch (Exception)
        {
            generating = false;
            autoGenerateRequested = false;
            UseWaitCursor = false;
        }
    }

    void PostVersions() { PostVersions(false); }

    void PostVersions(bool forceSelect)
    {
        if (core == null) return;
        List<object> list = new List<object>();
        for (int i = 0; i < versions.Count; i++)
            list.Add(new Dictionary<string, object> { { "id", versions[i].Id }, { "date", versions[i].Date }, { "tag", versions[i].Tag } });
        Dictionary<string, object> d = new Dictionary<string, object>();
        d["type"] = "versions"; d["versions"] = list; d["oldVer"] = defaultOld; d["newVer"] = defaultNew;
        if (forceSelect) d["forceSelect"] = true;
        d["lang"] = AppState.DetailEnglish ? "en" : "zh"; d["cyan"] = Endfield.Wuling;
        d["round"] = Endfield.Radius > 0;
        d["reqId"] = CurrentRequestId();
        Post(d);
    }

    void PostAppearance()
    {
        if (core == null) return;
        Dictionary<string, object> d = new Dictionary<string, object>();
        d["type"] = "appearance"; d["lang"] = AppState.DetailEnglish ? "en" : "zh"; d["cyan"] = Endfield.Wuling;
        d["round"] = Endfield.Radius > 0;
        d["reqId"] = CurrentRequestId();
        Post(d);
    }

    void Post(Dictionary<string, object> d)
    {
        if (core == null || d == null) return;
        if (!d.ContainsKey("seq")) d["seq"] = NextPostSeq();
        try
        {
            System.Web.Script.Serialization.JavaScriptSerializer ser = new System.Web.Script.Serialization.JavaScriptSerializer();
            ser.MaxJsonLength = int.MaxValue;
            core.PostWebMessageAsJson(ser.Serialize(d));
        }
        catch (InvalidOperationException) { }
        catch (System.Runtime.InteropServices.COMException) { }
    }

    static string JsonEscape(string s)
    {
        return (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
    }

    void ExportLoaded()
    {
        if (string.IsNullOrEmpty(html) || string.IsNullOrEmpty(reportOld) || string.IsNullOrEmpty(reportNew))
        {
            app.Toast("先生成改动。");
            return;
        }
        using (SaveFileDialog f = new SaveFileDialog())
        {
            f.Filter = "HTML|*.html";
            f.FileName = "patch-notes-" + reportOld + "-to-" + reportNew + ".html";
            if (f.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                File.WriteAllText(f.FileName, ExportDocument(), new UTF8Encoding(false));
                app.Toast("已导出离线报告。");
            }
            catch (Exception ex)
            {
                LogPatchHostError("export", ex);
                app.Toast("导出失败：" + W104cHostBridge.SanitizeErrorMessage(ex.Message, "请检查目标位置后重试。"));
            }
        }
    }

    static string StudioTemplate()
    {
        using (var stream = typeof(PatchPage).Assembly.GetManifestResourceStream("patch.studio.html"))
        using (var reader = new StreamReader(stream, Encoding.UTF8)) return reader.ReadToEnd();
    }

    string ExportDocument()
    {
        bool developer = Array.Exists(Environment.GetCommandLineArgs(), arg => arg == "/patchdev");
        PatchNotesCore.ValidateExportJson(html, developer);
        string safeJson = W104cHostBridge.SanitizeReportJson(html);
        return W104cHostBridge.BuildExportDocument(StudioTemplate(), safeJson);
    }

    void PositionBrowser()
    {
        if (browser != null)
        {
            browser.Bounds = ClientRectangle;
            if (browser.Visible && pageReady) browser.BringToFront();
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        PositionBrowser();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        PositionBrowser();
    }

    protected override void Draw(Graphics g, Rectangle r)
    {
        // The command bar and report are rendered by the embedded studio.
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            try { if (worker != null) worker.Dispose(); } catch { }
            try { if (browser != null) browser.Dispose(); } catch { }
        }
        base.Dispose(disposing);
    }

    public bool HasHtml { get { return html != null && reportRendered; } }
    public bool IsGenerating { get { return generating || (autoGenerateRequested && !reportRendered); } }
    public string GenerationStatus { get { return status; } }

    public void GenerateNow() { GeneratePatchForShot(); }

    public void GeneratePatchForShot()
    {
        autoGenerateRequested = true;
        if (pageReady && !generating) StartGeneration(defaultOld, defaultNew);
        else autoGeneratePending = true;
    }

    public bool PatchReadyForShot() { return reportRendered && html != null && !generating; }
    public bool PatchRunningForShot() { return autoGenerateRequested && !PatchReadyForShot() || generating; }
    public string PatchStatusForShot() { return status; }

    public async Task<byte[]> CaptureBrowserForShot()
    {
        if (core == null || !PatchReadyForShot()) return null;
        using (MemoryStream stream = new MemoryStream())
        {
            await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
            return stream.ToArray();
        }
    }

    public Rectangle BrowserBoundsForShot()
    {
        if (browser == null || FindForm() == null) return Rectangle.Empty;
        Point screen = browser.PointToScreen(Point.Empty);
        Point form = FindForm().Location;
        return new Rectangle(screen.X - form.X, screen.Y - form.Y, browser.Width, browser.Height);
    }
}

// =====================================================================
// 其他：占位
// =====================================================================
public class OtherPage : Page
{
    public OtherPage(AppForm a) : base("其他") { }

    protected override void Draw(Graphics g, Rectangle r)
    {
        Wf.T(g, "其他", Endfield.FName, Endfield.Txt, 28, 18);
        Wf.T(g, "预留给游戏机制、术语与工具类内容；每个卡片是一个独立模块。", Endfield.FSmall,
            Endfield.Txt2, 28, 50);

        Rectangle area = new Rectangle(28, 88, ClientSize.Width - 56, ClientSize.Height - 88 - 40);
        Wf.Dashed(g, area, Endfield.Line2);
        Wf.T(g, "其他 · 待定", Endfield.FTitleBig, Endfield.Txt2, area.X + 24, area.Y + 24);
        Wf.T(g, "候选：机制百科（弹道 / 修饰符 / 压制自愈）· 数值计算器 · 术语表 · 数据校验工具。",
            Endfield.FSmall, Endfield.Txt2, area.X + 24, area.Y + 58);

        string[] cand = { "机制百科", "数值计算器", "术语表" };
        int x = area.X + 24;
        for (int i = 0; i < cand.Length; i++)
        {
            Rectangle card = new Rectangle(x, area.Y + 100, 220, 96);
            Wf.Card(g, card, null);
            Wf.T(g, cand[i], Endfield.FBase, Endfield.Txt, card.X + 14, card.Y + 16);
            Wf.T(g, "待接入", Endfield.FSmall, Endfield.Txt2, card.X + 14, card.Y + 44);
            x += 236;
        }
    }
}
