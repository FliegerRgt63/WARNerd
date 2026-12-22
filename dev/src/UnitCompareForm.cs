using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

/// <summary>单位对比页：主窗口内页面；跨版本同单位 / 同版本双单位。</summary>
public class UnitComparePage : Page
{
    enum Mode { Cross, Same }

    class UnitChoice { public string Id; public string Display; public override string ToString() { return Display; } }
    class Def
    {
        public string Key, Group, Label, Zh;
        public bool Higher;
        public Func<PatchNotesCore.UnitInfo, PatchNotesCore.WeaponSig, double?> Get;
    }
    class Row
    {
        public bool Section, UnitLevel;
        public string Field;
        public string[] Values;
        public int[] Classes;
    }
    class Col { public bool A; public PatchNotesCore.WeaponSig W; }
    class WeaponTag { public bool A; public PatchNotesCore.WeaponSig W; }

    static readonly List<Def> defs = BuildDefs();
    static readonly Dictionary<string, string> GroupZh = new Dictionary<string, string> {
        { "WEAPON","武器" },{ "MISC","杂项" },{ "MOVEMENT","机动" },{ "ARMOR","装甲" },{ "OPTICS","侦测与观瞄" },{ "FLYING","飞行" }
    };

    Mode mode = Mode.Cross;
    bool loading, buildingRight, canCompare;
    bool unitAPending, unitBPending;
    string contextUnitId;
    string targetId, sameVer, sameAId, sameBId;
    string verA, verB;
    string lastKey;
    string crossVerA, crossVerB, crossTarget;
    bool crossSaved;
    bool fallbackPending;

    ComboBox cmbVerA, cmbVerB, cmbUnitA, cmbUnitB;
    Label lblVerA, lblVerB, lblUnitA, lblUnitB;
    Button btnCross, btnSame, btnCompare, btnBack;
    Panel filterPanel;
    CompareTable table;
    ToolTip tip;
    SnapshotBundle bundleA, bundleB;
    UnitCompareWebPanel webCompare;
    bool webFallback;
    List<PatchNotesCore.UnitInfo> unitsA = new List<PatchNotesCore.UnitInfo>();
    List<PatchNotesCore.UnitInfo> unitsB = new List<PatchNotesCore.UnitInfo>();
    List<PatchNotesCore.WeaponSig> waAll = new List<PatchNotesCore.WeaponSig>();
    List<PatchNotesCore.WeaponSig> wbAll = new List<PatchNotesCore.WeaponSig>();
    readonly Dictionary<PatchNotesCore.WeaponSig, bool> selA = new Dictionary<PatchNotesCore.WeaponSig, bool>();
    readonly Dictionary<PatchNotesCore.WeaponSig, bool> selB = new Dictionary<PatchNotesCore.WeaponSig, bool>();
    readonly Dictionary<string, bool> visible = new Dictionary<string, bool>();
    readonly List<CheckBox> fieldBoxes = new List<CheckBox>();
    readonly Dictionary<CheckBox, List<CheckBox>> groups = new Dictionary<CheckBox, List<CheckBox>>();

    public event EventHandler BackRequested;

    public UnitComparePage() : base("单位对比")
    {
        BackColor = Endfield.BgBase;
        ForeColor = Endfield.Txt;
        Font = Endfield.FBase;
        foreach (Def d in defs) visible[d.Key] = true;
        BuildUi();
        LoadVersions();
        SetContext(AppState.CurrentVersion, null);
    }

    public UnitComparePage(string version, string unitId) : base("单位对比")
    {
        BackColor = Endfield.BgBase;
        ForeColor = Endfield.Txt;
        Font = Endfield.FBase;
        foreach (Def d in defs) visible[d.Key] = true;
        BuildUi();
        LoadVersions();
        SetContext(version, unitId);
    }

    void BuildUi()
    {
        btnCross = MakeButton("跨版本同单位", 16, 10, 112, 28, delegate { SetMode(Mode.Cross); });
        btnSame = MakeButton("同版本双单位", 136, 10, 112, 28, delegate { SetMode(Mode.Same); });
        btnBack = MakeButton("← 单位详情", 0, 10, 104, 28, delegate { if (BackRequested != null) BackRequested(this, EventArgs.Empty); });
        btnCompare = MakeButton("对比", 0, 10, 80, 28, delegate { CompareNow(); });
        Endfield.StyleButton(btnCompare, true);
        Endfield.StyleButton(btnBack, false);

        lblVerA = MakeLabel();
        lblVerB = MakeLabel();
        lblUnitA = MakeLabel();
        lblUnitB = MakeLabel();

        cmbVerA = MakeCombo();
        cmbVerB = MakeCombo();
        cmbUnitA = MakeCombo();
        cmbUnitB = MakeCombo();
        cmbUnitA.DropDownStyle = ComboBoxStyle.DropDown;
        cmbUnitB.DropDownStyle = ComboBoxStyle.DropDown;
        cmbUnitA.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
        cmbUnitA.AutoCompleteSource = AutoCompleteSource.ListItems;
        cmbUnitB.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
        cmbUnitB.AutoCompleteSource = AutoCompleteSource.ListItems;
        cmbVerA.SelectedIndexChanged += delegate { if (!loading) VersionChanged(true); };
        cmbVerB.SelectedIndexChanged += delegate { if (!loading) VersionChanged(false); };
        cmbUnitA.SelectedIndexChanged += delegate { if (!loading) UnitChanged(true); };
        cmbUnitB.SelectedIndexChanged += delegate { if (!loading) UnitChanged(false); };
        cmbUnitA.TextChanged += delegate { if (!loading) UnitTextChanged(true); };
        cmbUnitB.TextChanged += delegate { if (!loading) UnitTextChanged(false); };

        tip = new ToolTip();
        tip.InitialDelay = 450;
        tip.ReshowDelay = 80;
        tip.AutoPopDelay = 6000;

        table = new CompareTable();
        table.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom;
        Controls.Add(table);

        filterPanel = new Panel();
        filterPanel.BackColor = Endfield.BgBase;
        filterPanel.AutoScroll = true;
        filterPanel.Anchor = AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom;
        Controls.Add(filterPanel);

        webCompare = new UnitCompareWebPanel();
        webCompare.Dock = DockStyle.Fill;
        webCompare.Visible = false;
        webCompare.FallbackNeeded += delegate
        {
            fallbackPending = true;
            try
            {
                if (IsHandleCreated) BeginInvoke(new Action(UseGdiFallback));
                else UseGdiFallback();
            }
            catch { UseGdiFallback(); }
        };
        webCompare.CompareRequested += delegate(object sender, CompareRequestArgs a) { OnWebCompareRequest(a); };
        webCompare.BackToDetailRequested += delegate { if (BackRequested != null) BackRequested(this, EventArgs.Empty); };
        Controls.Add(webCompare);

        ApplyModeVisibility();
        LayoutControls();
    }

    Button MakeButton(string text, int x, int y, int w, int h, EventHandler ev)
    {
        Button b = new Button();
        b.Text = text; b.Bounds = new Rectangle(x, y, w, h); b.UseMnemonic = false;
        Endfield.StyleButton(b, false);
        b.Click += ev;
        Controls.Add(b);
        return b;
    }

    ComboBox MakeCombo()
    {
        ComboBox c = new ComboBox();
        c.DropDownStyle = ComboBoxStyle.DropDownList;
        c.BackColor = Endfield.BgLayer1;
        c.ForeColor = Endfield.Txt;
        c.FlatStyle = FlatStyle.Flat;
        c.Font = Endfield.FSmall;
        c.MaxDropDownItems = 20;
        Controls.Add(c);
        return c;
    }

    Label MakeLabel()
    {
        Label l = new Label();
        l.AutoSize = false;
        l.AutoEllipsis = true;
        l.ForeColor = Endfield.Txt2;
        l.BackColor = Color.Transparent;
        l.Font = Endfield.FTiny;
        l.TextAlign = ContentAlignment.MiddleLeft;
        Controls.Add(l);
        return l;
    }

    void LoadVersions()
    {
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
        loading = true;
        cmbVerA.Items.Clear(); cmbVerB.Items.Clear();
        foreach (string n in names) { cmbVerA.Items.Add(n); cmbVerB.Items.Add(n); }
        loading = false;
    }

    void SelectVersion(ComboBox c, string name)
    {
        if (c.Items.Count == 0) return;
        int i = string.IsNullOrEmpty(name) ? -1 : c.Items.IndexOf(name);
        c.SelectedIndex = i >= 0 ? i : c.Items.Count - 1;
    }

    public void SetContext(string version, string unitId)
    {
        contextUnitId = unitId;
        List<string> vers = VersionNames();
        string oldVer = PreviousVersion(version);
        loading = true;
        mode = Mode.Cross;
        SelectVersion(cmbVerA, oldVer);
        SelectVersion(cmbVerB, version);
        targetId = unitId;
        sameVer = version;
        sameAId = unitId;
        sameBId = unitId;
        crossVerA = oldVer;
        crossVerB = version;
        crossTarget = unitId;
        crossSaved = true;
        unitAPending = false;
        unitBPending = false;
        ApplyModeVisibility();
        loading = false;
        ReloadAll();
        ClearResult(unitsA.Count == 0 ? "当前没有可用快照" : "已加载当前单位并自动对比");
        RefreshValidity();
        if (canCompare) CompareNow();
        SendWebState(false);
    }

    List<string> VersionNames()
    {
        List<string> list = new List<string>();
        foreach (object o in cmbVerA.Items) if (o != null) list.Add(Convert.ToString(o));
        return list;
    }

    string PreviousVersion(string version)
    {
        List<string> vers = VersionNames();
        if (vers.Count == 0) return version;
        int idx = vers.IndexOf(version);
        if (idx < 0) idx = vers.Count - 1;
        if (idx > 0) return vers[idx - 1];
        if (vers.Count > 1) return vers[1];
        return vers[idx];
    }

    void OnWebCompareRequest(CompareRequestArgs a)
    {
        if (a == null || webFallback) return;
        Mode oldMode = mode;
        Mode newMode = string.Equals(a.Mode, "same", StringComparison.OrdinalIgnoreCase) ? Mode.Same : Mode.Cross;
        string oldLastA = webCompare == null ? null : webCompare.LastIdA;
        string oldLastB = webCompare == null ? null : webCompare.LastIdB;
        int oldVetA = webCompare == null ? 0 : webCompare.LastVetA;
        int oldVetB = webCompare == null ? 0 : webCompare.LastVetB;
        int oldWepA = webCompare == null ? 0 : webCompare.LastWeaponA;
        int oldWepB = webCompare == null ? 0 : webCompare.LastWeaponB;
        bool swapped = oldMode == Mode.Same && newMode == Mode.Same &&
            !string.IsNullOrEmpty(oldLastA) && !string.IsNullOrEmpty(oldLastB) &&
            oldLastA != oldLastB && a.IdA == oldLastB && a.IdB == oldLastA;
        if (oldMode == Mode.Cross && newMode == Mode.Same)
        {
            crossVerA = verA;
            crossVerB = verB;
            crossTarget = targetId;
            crossSaved = true;
        }

        string va = a.VerA;
        string vb = newMode == Mode.Same ? a.VerA : a.VerB;
        string nextTarget = targetId;
        if (newMode == Mode.Cross)
        {
            if (oldMode == Mode.Same && crossSaved)
            {
                va = crossVerA;
                vb = crossVerB;
                nextTarget = crossTarget;
            }
            else if (!string.IsNullOrEmpty(a.IdA)) nextTarget = a.IdA;
            else if (string.IsNullOrEmpty(nextTarget) && !string.IsNullOrEmpty(a.IdB)) nextTarget = a.IdB;
        }
        if (newMode == Mode.Cross)
        {
            targetId = nextTarget;
            sameAId = !string.IsNullOrEmpty(a.IdA) ? a.IdA : sameAId;
            sameBId = !string.IsNullOrEmpty(a.IdB) ? a.IdB : sameBId;
        }
        else
        {
            sameAId = !string.IsNullOrEmpty(a.IdA) ? a.IdA : sameAId;
            sameBId = !string.IsNullOrEmpty(a.IdB) ? a.IdB : sameBId;
            targetId = !string.IsNullOrEmpty(sameAId) ? sameAId : targetId;
        }
        mode = newMode;
        loading = true;
        SelectVersion(cmbVerA, va);
        SelectVersion(cmbVerB, vb);
        if (mode == Mode.Same) sameVer = va;
        loading = false;
        ApplyModeVisibility();
        LayoutControls();
        ReloadAll();
        if (mode == Mode.Cross)
        {
            crossVerA = verA;
            crossVerB = verB;
            crossTarget = targetId;
            crossSaved = true;
        }
        if (swapped) SendWebState(false, oldVetB, oldVetA, oldWepB, oldWepA, null, null);
        else SendWebState(false);
    }

    void UseGdiFallback()
    {
        if (webFallback) return;
        webFallback = true;
        try
        {
            if (webCompare != null) { Controls.Remove(webCompare); webCompare.Dispose(); webCompare = null; }
        }
        catch { }
        ApplyModeVisibility();
        LayoutControls();
        Invalidate();
    }

    PatchNotesCore.UnitInfo FindFor(string id, bool a)
    {
        return Find(a ? unitsA : unitsB, id);
    }

    Dictionary<string, object> BuildWebDto(SnapshotBundle b, PatchNotesCore.UnitInfo u)
    {
        if (b == null || b.Data == null || u == null) return null;
        List<PatchNotesCore.WeaponSig> ws = null;
        b.Data.Weapons.TryGetValue(u.Id, out ws);
        return UnitDetailDtoBuilder.Build(u, b.Tokens, ws, null, "");
    }

    List<object> BuildCatalog(SnapshotBundle b)
    {
        List<object> list = new List<object>();
        if (b == null || b.Data == null) return list;
        foreach (PatchNotesCore.UnitInfo u in Sorted(b))
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["id"] = u.Id;
            d["name"] = u.Display(b.Tokens);
            d["co"] = u.Coalition;
            d["country"] = u.Country;
            d["factory"] = u.Factory;
            UnitRoleClassifier.Attach(d, u);
            double price;
            d["price"] = double.TryParse(u.Price, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out price) ? (object)price : null;
            list.Add(d);
        }
        return list;
    }

    string WebErrorStatus(string err, PatchNotesCore.UnitInfo a, PatchNotesCore.UnitInfo b, string idA, string idB)
    {
        bool en = AppState.DetailEnglish;
        if (a == null && !string.IsNullOrEmpty(idA))
            return en ? "Old version " + verA + " is missing unit " + idA
                      : "旧版本 " + verA + " 缺少单位 " + idA;
        if (b == null && !string.IsNullOrEmpty(idB))
            return en ? "New version " + verB + " is missing unit " + idB
                      : "新版本 " + verB + " 缺少单位 " + idB;
        if (string.IsNullOrEmpty(err)) return "";
        if (!en) return err;
        if (err.StartsWith("快照加载失败", StringComparison.Ordinal))
            return "Snapshot load failed: " + err.Substring("快照加载失败".Length).TrimStart('：', ':');
        if (err.IndexOf("缺少单位", StringComparison.Ordinal) >= 0) return "A compared unit is missing from the selected snapshot";
        if (err.IndexOf("文本未确认", StringComparison.Ordinal) >= 0) return "Select a valid unit from the candidate list";
        if (err.IndexOf("同一单位 ID", StringComparison.Ordinal) >= 0) return "Cross-version comparison requires the same unit ID";
        if (err.IndexOf("两侧版本不一致", StringComparison.Ordinal) >= 0) return "Same-version mode requires equal versions";
        if (err.IndexOf("请选择目标单位", StringComparison.Ordinal) >= 0) return "Select a target unit";
        if (err.IndexOf("请选择版本", StringComparison.Ordinal) >= 0) return "Select a version";
        if (err.IndexOf("请选择单位", StringComparison.Ordinal) >= 0) return "Select a unit";
        return err;
    }

    void SendWebState(bool preserve) { SendWebState(preserve, null, null, null, null, null, null); }

    void SendWebState(bool preserve, int? vetA, int? vetB, int? wIdxA, int? wIdxB, bool? vetSync, bool? diffOnly)
    {
        if (webCompare == null || webFallback) return;
        string idA = mode == Mode.Cross ? targetId : sameAId;
        string idB = mode == Mode.Cross ? targetId : sameBId;
        PatchNotesCore.UnitInfo a = FindFor(idA, true);
        PatchNotesCore.UnitInfo b = FindFor(idB, false);
        PatchNotesCore.UnitInfo va, vb; string err;
        bool valid = Validate(out va, out vb, out err);
        string status = valid ? "" : WebErrorStatus(err, a, b, idA, idB);
        Dictionary<string, object> da = BuildWebDto(bundleA, a);
        Dictionary<string, object> db = BuildWebDto(bundleB, b);
        if (da == null && string.IsNullOrEmpty(status)) status = WebErrorStatus(err, a, b, idA, idB);
        if (db == null && string.IsNullOrEmpty(status)) status = WebErrorStatus(err, null, b, idA, idB);
        webCompare.SetInit(VersionNames(), mode == Mode.Cross ? "cross" : "same", verA, verB, mode == Mode.Cross);
        webCompare.SetCatalog("a", verA, BuildCatalog(bundleA));
        webCompare.SetCatalog("b", verB, BuildCatalog(bundleB));
        webCompare.SetComparison(mode == Mode.Cross ? "cross" : "same", verA, verB, da, db, status,
            mode == Mode.Cross, preserve, vetA, vetB, wIdxA, wIdxB, vetSync, diffOnly);
    }

    public void SetTheme(bool wuling)
    {
        if (webCompare != null) webCompare.SetTheme(wuling);
        ApplyModeVisibility();
        LayoutControls();
        Invalidate();
    }

    public void SetEnglish(bool en)
    {
        if (webCompare != null) webCompare.SetLang(en);
        if (btnCross != null) btnCross.Text = en ? "Cross-version" : "跨版本同单位";
        if (btnSame != null) btnSame.Text = en ? "Same-version pair" : "同版本双单位";
        if (btnBack != null) btnBack.Text = en ? "← Unit details" : "← 单位详情";
        if (btnCompare != null) btnCompare.Text = en ? "Compare" : "对比";
        if (lblVerA != null) lblVerA.Text = mode == Mode.Cross ? (en ? "Old version" : "旧版本") : (en ? "Version" : "目标版本");
        if (lblVerB != null) lblVerB.Text = en ? "New version" : "新版本";
        if (lblUnitA != null) lblUnitA.Text = mode == Mode.Cross ? (en ? "Target unit" : "目标单位") : (en ? "Unit 1" : "单位 1");
        if (lblUnitB != null) lblUnitB.Text = en ? "Unit 2" : "单位 2";
        LayoutControls();
        if (webCompare != null && !webFallback) SendWebState(true);
    }

    public void OnMainVersionChanged(string version)
    {
        if (string.IsNullOrEmpty(version) || cmbVerA.Items.Count == 0) return;
        unitAPending = false;
        unitBPending = false;
        loading = true;
        SelectVersion(cmbVerA, version);
        if (mode == Mode.Same) SelectVersion(cmbVerB, version);
        loading = false;
        ReloadAll();
        ClearResult("主窗口版本已变化，请重新点“对比”");
        RefreshValidity();
        SendWebState(false);
    }

    void SetMode(Mode m)
    {
        if (loading) return;
        string oldA = SelectedId(cmbUnitA);
        string oldB = SelectedId(cmbUnitB);
        unitAPending = false;
        unitBPending = false;
        loading = true;
        if (m == Mode.Cross)
        {
            if (!string.IsNullOrEmpty(oldA)) targetId = oldA;
            else if (string.IsNullOrEmpty(targetId)) targetId = contextUnitId;
        }
        else
        {
            sameVer = cmbVerA.SelectedItem as string;
            if (!string.IsNullOrEmpty(oldA)) sameAId = oldA;
            else if (string.IsNullOrEmpty(sameAId)) sameAId = contextUnitId;
            if (!string.IsNullOrEmpty(oldB)) sameBId = oldB;
            else if (string.IsNullOrEmpty(sameBId)) sameBId = oldA ?? contextUnitId;
            SelectVersion(cmbVerB, sameVer);
        }
        mode = m;
        loading = false;
        ApplyModeVisibility();
        LayoutControls();
        ReloadAll();
        ClearResult("已切换对比模式，请选择单位后点“对比”");
        RefreshValidity();
    }

    void ApplyModeVisibility()
    {
        bool cross = mode == Mode.Cross;
        lblVerA.Text = cross ? "旧版本" : "目标版本";
        lblVerB.Text = "新版本";
        lblUnitA.Text = cross ? "目标单位" : "单位 1";
        lblUnitB.Text = "单位 2";
        lblVerB.Visible = cross;
        cmbVerB.Visible = cross;
        lblUnitB.Visible = !cross;
        cmbUnitB.Visible = !cross;
        btnCross.BackColor = cross ? Endfield.Accent : Endfield.BgLayer1;
        btnSame.BackColor = cross ? Endfield.BgLayer1 : Endfield.Accent;
        btnCross.ForeColor = cross ? Endfield.Ink : Endfield.Txt;
        btnSame.ForeColor = cross ? Endfield.Txt : Endfield.Ink;
        bool gdi = webFallback || webCompare == null;
        if (webCompare != null) webCompare.Visible = !gdi;
        btnCross.Visible = gdi;
        btnSame.Visible = gdi;
        btnBack.Visible = gdi;
        btnCompare.Visible = gdi;
        cmbVerA.Visible = gdi;
        lblVerA.Visible = gdi;
        cmbVerB.Visible = gdi;
        lblVerB.Visible = gdi && cross;
        cmbUnitA.Visible = gdi;
        lblUnitA.Visible = gdi;
        cmbUnitB.Visible = gdi && !cross;
        lblUnitB.Visible = gdi && !cross;
        if (table != null) table.Visible = gdi;
        if (filterPanel != null) filterPanel.Visible = gdi;
        if (!gdi && webCompare != null) webCompare.BringToFront();
    }

    void LayoutControls()
    {
        int w = Math.Max(640, ClientSize.Width);
        int h = Math.Max(400, ClientSize.Height);
        int top = 10, labelY = 42, comboY = 58, tableTop = 118;
        btnCross.SetBounds(16, top, 112, 28);
        btnSame.SetBounds(136, top, 112, 28);
        btnBack.SetBounds(w - 16 - 104, top, 104, 28);
        btnCompare.SetBounds(btnBack.Left - 8 - 80, top, 80, 28);

        int left = 16, gap = 10, avail = w - 32;
        if (mode == Mode.Cross)
        {
            int verW = Math.Max(150, (avail - 2 * gap) / 4);
            int targetW = Math.Max(220, avail - 2 * verW - 2 * gap);
            int x = left;
            lblVerA.SetBounds(x, labelY, verW, 15); cmbVerA.SetBounds(x, comboY, verW, 28); x += verW + gap;
            lblVerB.SetBounds(x, labelY, verW, 15); cmbVerB.SetBounds(x, comboY, verW, 28); x += verW + gap;
            lblUnitA.SetBounds(x, labelY, targetW, 15); cmbUnitA.SetBounds(x, comboY, targetW, 28);
            lblUnitB.SetBounds(left, labelY, 0, 0); cmbUnitB.SetBounds(left, comboY, 0, 28);
        }
        else
        {
            int verW = Math.Max(145, avail / 5);
            int unitW = Math.Max(220, (avail - verW - 2 * gap) / 2);
            int x = left;
            lblVerA.SetBounds(x, labelY, verW, 15); cmbVerA.SetBounds(x, comboY, verW, 28); x += verW + gap;
            lblUnitA.SetBounds(x, labelY, unitW, 15); cmbUnitA.SetBounds(x, comboY, unitW, 28); x += unitW + gap;
            lblUnitB.SetBounds(x, labelY, unitW, 15); cmbUnitB.SetBounds(x, comboY, unitW, 28);
            lblVerB.SetBounds(left, labelY, 0, 15); cmbVerB.SetBounds(left, comboY, 0, 28);
        }

        int tableW = Math.Max(300, w - 16 - 264 - 12);
        int tableH = Math.Max(220, h - tableTop - 10);
        table.SetBounds(16, tableTop, tableW, tableH);
        filterPanel.SetBounds(w - 16 - 252, tableTop, 252, tableH);
        if (webCompare != null) webCompare.Bounds = ClientRectangle;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (fallbackPending) BeginInvoke(new Action(UseGdiFallback));
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (table != null) LayoutControls();
        if (webCompare != null) webCompare.Bounds = ClientRectangle;
    }

    protected override void Draw(Graphics g, Rectangle r)
    {
        // 页面保持主窗口固定水印背景；表格/筛选面板自带底色。
    }

    string SelectedId(ComboBox c)
    {
        if (c == null || c.SelectedItem == null) return null;
        UnitChoice ch = c.SelectedItem as UnitChoice;
        return ch == null ? null : ch.Id;
    }

    void ReloadAll()
    {
        bool oldLoading = loading;
        loading = true;
        verA = cmbVerA.SelectedItem as string;
        verB = mode == Mode.Same ? verA : (cmbVerB.SelectedItem as string);
        bundleA = LoadBundle(verA);
        bundleB = LoadBundle(verB);
        unitsA = Sorted(bundleA);
        unitsB = Sorted(bundleB);

        if (mode == Mode.Cross)
        {
            FillUnits(cmbUnitA, unitsA, targetId);
            FillUnits(cmbUnitB, unitsB, targetId);
        }
        else
        {
            sameVer = verA;
            FillUnits(cmbUnitA, unitsA, sameAId);
            FillUnits(cmbUnitB, unitsB, sameBId);
        }
        unitAPending = false;
        unitBPending = false;
        loading = oldLoading;
        RefreshValidity();
    }

    SnapshotBundle LoadBundle(string ver)
    {
        if (string.IsNullOrEmpty(ver)) return null;
        try { return SnapshotService.LoadCache(ver); }
        catch { return null; }
    }

    void FillUnits(ComboBox c, List<PatchNotesCore.UnitInfo> list, string pick)
    {
        Dictionary<string, string> tokens = c == cmbUnitB
            ? (bundleB == null ? null : bundleB.Tokens)
            : (bundleA == null ? null : bundleA.Tokens);
        c.BeginUpdate();
        c.Items.Clear();
        foreach (PatchNotesCore.UnitInfo u in list)
        {
            UnitChoice ch = new UnitChoice();
            ch.Id = u.Id;
            ch.Display = u.Display(tokens) + "  [" + (u.Factory ?? "") + "]";
            c.Items.Add(ch);
        }
        c.SelectedIndex = -1;
        c.Text = "";
        if (!string.IsNullOrEmpty(pick))
        {
            for (int i = 0; i < c.Items.Count; i++)
                if (((UnitChoice)c.Items[i]).Id == pick) { c.SelectedIndex = i; break; }
        }
        c.EndUpdate();
    }

    List<PatchNotesCore.UnitInfo> Sorted(SnapshotBundle b)
    {
        List<PatchNotesCore.UnitInfo> list = new List<PatchNotesCore.UnitInfo>();
        if (b == null || b.Data == null) return list;
        foreach (PatchNotesCore.UnitInfo u in b.Data.Units.Values) list.Add(u);
        list.Sort(delegate(PatchNotesCore.UnitInfo x, PatchNotesCore.UnitInfo y)
        { return string.Compare(x.Display(b.Tokens), y.Display(b.Tokens), StringComparison.CurrentCulture); });
        return list;
    }

    void VersionChanged(bool a)
    {
        if (loading) return;
        unitAPending = false;
        unitBPending = false;
        if (mode == Mode.Same && a)
        {
            sameVer = cmbVerA.SelectedItem as string;
            loading = true;
            SelectVersion(cmbVerB, sameVer);
            loading = false;
        }
        // 版本变化不覆盖已确认目标/单位 ID；缺失时保留 ID，切回后按 ID 恢复。
        ReloadAll();
        ClearResult("版本已变化，请重新点“对比”");
        RefreshValidity();
    }

    void UnitChanged(bool a)
    {
        if (loading) return;
        if (a) unitAPending = false; else unitBPending = false;
        if (mode == Mode.Cross)
        {
            targetId = SelectedId(cmbUnitA);
            loading = true;
            FillUnits(cmbUnitB, unitsB, targetId);
            loading = false;
        }
        else
        {
            if (a) sameAId = SelectedId(cmbUnitA);
            else sameBId = SelectedId(cmbUnitB);
        }
        ClearResult("单位已变化，请重新点“对比”");
        RefreshValidity();
    }

    bool TextMatchesSelected(ComboBox c)
    {
        if (c == null) return false;
        UnitChoice ch = c.SelectedItem as UnitChoice;
        return ch != null && string.Equals(c.Text, ch.Display, StringComparison.Ordinal);
    }

    void UnitTextChanged(bool a)
    {
        if (loading) return;
        ComboBox c = a ? cmbUnitA : cmbUnitB;
        bool pending = !TextMatchesSelected(c);
        bool was = a ? unitAPending : unitBPending;
        if (a) unitAPending = pending; else unitBPending = pending;
        if (pending)
        {
            SetCompareButton(false);
            canCompare = false;
            if (!was) ClearResult("单位文本未确认，请从候选列表选择有效单位");
            else table.SetStatus("单位文本未确认，请从候选列表选择有效单位");
            return;
        }
        ClearResult("单位文本与已选单位一致，请点“对比”");
        RefreshValidity();
    }

    PatchNotesCore.UnitInfo Find(List<PatchNotesCore.UnitInfo> list, string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        foreach (PatchNotesCore.UnitInfo u in list) if (u.Id == id) return u;
        return null;
    }

    bool Validate(out PatchNotesCore.UnitInfo a, out PatchNotesCore.UnitInfo b, out string err)
    {
        a = null; b = null; err = null;
        verA = cmbVerA.SelectedItem as string;
        verB = mode == Mode.Same ? verA : (cmbVerB.SelectedItem as string);
        if (string.IsNullOrEmpty(verA)) { err = "请选择版本"; return false; }
        if (mode == Mode.Cross && string.IsNullOrEmpty(verB)) { err = "请选择新版本"; return false; }
        if (bundleA == null || bundleA.Data == null) { err = "快照加载失败：" + verA; return false; }
        if (mode == Mode.Cross && (bundleB == null || bundleB.Data == null)) { err = "快照加载失败：" + verB; return false; }
        if (unitAPending) { err = "目标单位文本未确认，请从候选列表选择有效单位"; return false; }
        if (mode == Mode.Same && unitBPending) { err = "单位 2 文本未确认，请从候选列表选择有效单位"; return false; }
        if (cmbUnitA.SelectedItem != null && !TextMatchesSelected(cmbUnitA)) { err = "目标单位文本与已选单位不一致"; return false; }
        if (mode == Mode.Same && cmbUnitB.SelectedItem != null && !TextMatchesSelected(cmbUnitB)) { err = "单位 2 文本与已选单位不一致"; return false; }
        if (mode == Mode.Cross)
        {
            if (string.IsNullOrEmpty(targetId)) { err = "请选择目标单位"; return false; }
            a = Find(unitsA, targetId);
            b = Find(unitsB, targetId);
            if (a == null) { err = "旧版本 " + verA + " 缺少单位 " + targetId; return false; }
            if (b == null) { err = "新版本 " + verB + " 缺少单位 " + targetId; return false; }
            if (a.Id != b.Id) { err = "跨版本比较必须使用同一单位 ID"; return false; }
            return true;
        }
        if (verA != verB) { err = "同版本模式两侧版本不一致"; return false; }
        if (string.IsNullOrEmpty(sameAId)) { err = "请选择单位 1"; return false; }
        if (string.IsNullOrEmpty(sameBId)) { err = "请选择单位 2"; return false; }
        a = Find(unitsA, sameAId);
        b = Find(unitsB, sameBId);
        if (a == null) { err = "版本 " + verA + " 缺少单位 1：" + sameAId; return false; }
        if (b == null) { err = "版本 " + verB + " 缺少单位 2：" + sameBId; return false; }
        return true;
    }

    void RefreshValidity()
    {
        PatchNotesCore.UnitInfo a, b;
        string err;
        canCompare = Validate(out a, out b, out err);
        SetCompareButton(canCompare);
        if (!canCompare)
        {
            lastKey = null;
            waAll.Clear(); wbAll.Clear();
            selA.Clear(); selB.Clear();
            table.SetStatus(err ?? "请选择有效的版本和单位");
            RebuildRight();
        }
        else if (lastKey == null)
        {
            table.SetStatus("选择有效，点“对比”查看结果");
        }
        Invalidate();
    }

    void SetCompareButton(bool on)
    {
        if (btnCompare == null) return;
        btnCompare.Enabled = on;
        btnCompare.BackColor = on ? Endfield.Accent : Endfield.BgLayer2;
        btnCompare.ForeColor = on ? Endfield.Ink : Endfield.Txt2;
    }

    void ClearResult(string msg)
    {
        lastKey = null;
        waAll.Clear(); wbAll.Clear();
        selA.Clear(); selB.Clear();
        table.SetStatus(string.IsNullOrEmpty(msg) ? "请选择有效单位" : msg);
        canCompare = false;
        SetCompareButton(false);
        RebuildRight();
        Invalidate();
    }

    public void CompareNow()
    {
        PatchNotesCore.UnitInfo a, b;
        string err;
        if (!Validate(out a, out b, out err))
        {
            canCompare = false;
            SetCompareButton(false);
            table.SetStatus(err);
            lastKey = null;
            RebuildRight();
            return;
        }
        canCompare = true;
        SetCompareButton(true);
        string key = mode.ToString() + "|" + verA + "|" + verB + "|" + a.Id + "|" + b.Id;
        if (key != lastKey)
        {
            lastKey = key;
            waAll = Weapons(bundleA, a);
            wbAll = Weapons(bundleB, b);
            selA.Clear(); selB.Clear();
            foreach (PatchNotesCore.WeaponSig w in waAll) selA[w] = true;
            foreach (PatchNotesCore.WeaponSig w in wbAll) selB[w] = true;
            RebuildRight();
        }
        ApplyComparison(false);
    }

    void ApplyComparison(bool preserveScroll)
    {
        PatchNotesCore.UnitInfo a, b;
        string err;
        if (!Validate(out a, out b, out err))
        {
            table.SetStatus(err);
            return;
        }
        List<PatchNotesCore.WeaponSig> sa = Selected(waAll, selA);
        List<PatchNotesCore.WeaponSig> sb = Selected(wbAll, selB);
        table.SetData(a, b, sa, sb,
            bundleA == null ? null : bundleA.Tokens,
            bundleB == null ? null : bundleB.Tokens,
            visible, verA, verB, preserveScroll);
    }

    List<PatchNotesCore.WeaponSig> Weapons(SnapshotBundle b, PatchNotesCore.UnitInfo u)
    {
        List<PatchNotesCore.WeaponSig> ws = null;
        if (b != null && b.Data != null && u != null) b.Data.Weapons.TryGetValue(u.Id, out ws);
        return ws ?? new List<PatchNotesCore.WeaponSig>();
    }

    List<PatchNotesCore.WeaponSig> Selected(List<PatchNotesCore.WeaponSig> all, Dictionary<PatchNotesCore.WeaponSig, bool> sel)
    {
        List<PatchNotesCore.WeaponSig> r = new List<PatchNotesCore.WeaponSig>();
        foreach (PatchNotesCore.WeaponSig w in all) if (!sel.ContainsKey(w) || sel[w]) r.Add(w);
        return r;
    }

    void RebuildRight()
    {
        if (filterPanel == null) return;
        buildingRight = true;
        filterPanel.SuspendLayout();
        filterPanel.Controls.Clear();
        fieldBoxes.Clear();
        groups.Clear();
        int y = 2;
        Label lw = new Label();
        lw.Text = "武器选择"; lw.AutoSize = false; lw.Bounds = new Rectangle(4, y, 230, 18);
        lw.ForeColor = Endfield.Accent; lw.Font = Endfield.FTiny; filterPanel.Controls.Add(lw); y += 22;
        string na = cmbUnitA.SelectedItem == null ? "—" : ((UnitChoice)cmbUnitA.SelectedItem).Display;
        string nb = cmbUnitB.SelectedItem == null ? "—" : ((UnitChoice)cmbUnitB.SelectedItem).Display;
        y = AddWeaponChecks("A  " + na, waAll, selA, y, true);
        y = AddWeaponChecks("B  " + nb, wbAll, selB, y, false);
        y += 4;

        Label ls = new Label();
        ls.Text = "字段选择"; ls.AutoSize = false; ls.Bounds = new Rectangle(4, y, 230, 18);
        ls.ForeColor = Endfield.Accent; ls.Font = Endfield.FTiny; filterPanel.Controls.Add(ls); y += 22;
        Button all = new Button(); all.Text = "全选"; all.Bounds = new Rectangle(4, y, 100, 24);
        Button none = new Button(); none.Text = "全不选"; none.Bounds = new Rectangle(110, y, 100, 24);
        Endfield.StyleButton(all, false); Endfield.StyleButton(none, false);
        all.Click += delegate { SetAllFields(true); };
        none.Click += delegate { SetAllFields(false); };
        filterPanel.Controls.Add(all); filterPanel.Controls.Add(none); y += 30;

        foreach (string group in new string[] { "WEAPON", "MISC", "MOVEMENT", "ARMOR", "OPTICS", "FLYING" })
        {
            List<CheckBox> children = new List<CheckBox>();
            CheckBox g = new CheckBox();
            g.Text = GroupZh.ContainsKey(group) ? GroupZh[group] : group;
            g.Bounds = new Rectangle(4, y, 220, 24);
            g.ForeColor = Endfield.Accent; g.BackColor = Endfield.BgBase;
            g.Font = Endfield.FSmall; g.ThreeState = true;
            filterPanel.Controls.Add(g); y += 26;
            foreach (Def d in defs)
            {
                if (d.Group != group) continue;
                CheckBox c = new CheckBox();
                c.Text = d.Zh; c.Bounds = new Rectangle(24, y, 210, 22);
                c.ForeColor = Endfield.Txt; c.BackColor = Endfield.BgBase;
                c.Font = Endfield.FTiny;
                c.Checked = !visible.ContainsKey(d.Key) || visible[d.Key];
                c.Tag = d.Key;
                c.CheckedChanged += delegate(object s, EventArgs e)
                {
                    if (buildingRight) return;
                    CheckBox cb = (CheckBox)s;
                    visible[(string)cb.Tag] = cb.Checked;
                    UpdateGroupStates();
                    ApplyComparison(true);
                };
                filterPanel.Controls.Add(c); fieldBoxes.Add(c); children.Add(c); y += 22;
            }
            g.CheckState = Aggregate(children);
            groups[g] = children;
            g.CheckStateChanged += delegate(object s, EventArgs e)
            {
                if (buildingRight) return;
                CheckBox gb = (CheckBox)s;
                buildingRight = true;
                CheckState target = gb.CheckState == CheckState.Indeterminate ? CheckState.Checked : gb.CheckState;
                foreach (CheckBox c in children) { c.CheckState = target; visible[(string)c.Tag] = target == CheckState.Checked; }
                buildingRight = false;
                UpdateGroupStates();
                ApplyComparison(true);
            };
            y += 8;
        }
        filterPanel.ResumeLayout();
        filterPanel.AutoScrollMinSize = new Size(240, y + 4);
        buildingRight = false;
    }

    int AddWeaponChecks(string label, List<PatchNotesCore.WeaponSig> ws, Dictionary<PatchNotesCore.WeaponSig, bool> sel, int y, bool a)
    {
        Label l = new Label();
        l.Text = label; l.AutoEllipsis = true; l.Bounds = new Rectangle(12, y, 230, 18);
        l.ForeColor = Endfield.Txt2; l.Font = Endfield.FTiny; filterPanel.Controls.Add(l);
        tip.SetToolTip(l, label);
        y += 20;
        if (ws.Count == 0)
        {
            Label n = new Label(); n.Text = "—"; n.Bounds = new Rectangle(24, y, 60, 18);
            n.ForeColor = Endfield.Txt2; n.Font = Endfield.FTiny; filterPanel.Controls.Add(n); return y + 22;
        }
        foreach (PatchNotesCore.WeaponSig w in ws)
        {
            CheckBox c = new CheckBox();
            c.Text = string.IsNullOrEmpty(w.Ammo) ? "—" : w.Ammo;
            c.Bounds = new Rectangle(24, y, 212, 22);
            c.ForeColor = Endfield.Txt; c.BackColor = Endfield.BgBase;
            c.Font = Endfield.FTiny; c.Checked = !sel.ContainsKey(w) || sel[w];
            c.Tag = new WeaponTag { A = a, W = w };
            tip.SetToolTip(c, c.Text);
            c.CheckedChanged += delegate(object s, EventArgs e)
            {
                if (buildingRight) return;
                CheckBox cb = (CheckBox)s; WeaponTag t = (WeaponTag)cb.Tag;
                if (t.A) selA[t.W] = cb.Checked; else selB[t.W] = cb.Checked;
                ApplyComparison(true);
            };
            filterPanel.Controls.Add(c); y += 22;
        }
        return y + 4;
    }

    CheckState Aggregate(List<CheckBox> children)
    {
        if (children.Count == 0) return CheckState.Unchecked;
        int on = 0;
        foreach (CheckBox c in children) if (c.CheckState == CheckState.Checked) on++;
        if (on == 0) return CheckState.Unchecked;
        if (on == children.Count) return CheckState.Checked;
        return CheckState.Indeterminate;
    }

    void UpdateGroupStates()
    {
        if (buildingRight) return;
        buildingRight = true;
        foreach (KeyValuePair<CheckBox, List<CheckBox>> kv in groups)
            kv.Key.CheckState = Aggregate(kv.Value);
        buildingRight = false;
    }

    void SetAllFields(bool on)
    {
        buildingRight = true;
        foreach (CheckBox c in fieldBoxes)
        {
            c.Checked = on;
            visible[(string)c.Tag] = on;
        }
        foreach (KeyValuePair<CheckBox, List<CheckBox>> kv in groups)
            kv.Key.CheckState = on ? CheckState.Checked : CheckState.Unchecked;
        buildingRight = false;
        UpdateGroupStates();
        ApplyComparison(true);
    }

    static List<Def> BuildDefs()
    {
        List<Def> a = new List<Def>();
        Add(a, "Penetration", "WEAPON", "Penetration", true, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w) { return w == null ? null : w.Penetration; });
        AddW(a, "PhysicalDamages", "WEAPON", "HE Damage", true);
        AddW(a, "SuppressDamages", "WEAPON", "Suppress", true);
        AddW(a, "MaximumRangeGRU", "WEAPON", "Ground Max Range", true);
        AddW(a, "MaximumRangeHelicopterGRU", "WEAPON", "Heli Max Range", true);
        AddW(a, "MaximumRangeAirplaneGRU", "WEAPON", "Plane Max Range", true);
        AddW(a, "Idling", "WEAPON", "Static Accuracy", true);
        AddW(a, "Moving", "WEAPON", "Moving Accuracy", true);
        AddW(a, "ShotsCountPerSalvo", "WEAPON", "Shots per Salvo", true);
        AddW(a, "AimingTime", "WEAPON", "Aiming Time", false);
        AddW(a, "TimeBetweenTwoSalvos", "WEAPON", "Time Between Salvos", false);
        AddW(a, "SupplyCost", "WEAPON", "Supply Cost", false);
        AddW(a, "MinimumRangeGRU", "WEAPON", "Ground Min Range", false);
        AddW(a, "MinimumRangeHelicopterGRU", "WEAPON", "Heli Min Range", false);
        AddW(a, "MinimumRangeAirplaneGRU", "WEAPON", "Plane Min Range", false);

        Add(a, "Price", "MISC", "Command Points", false, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w) { return Num(u.Price); });
        Add(a, "Hp", "MISC", "Max Damage", true, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w) { return Num(u.Hp); });
        Add(a, "Dangerousness", "MISC", "Dangerousness", false, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w) { return Num(u.Dangerousness); });
        Add(a, "Concealment", "MISC", "Stealth", true, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w) { return Num(u.Concealment); });
        Add(a, "SupplyCapacity", "MISC", "Supply", true, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w) { return Num(u.SupplyCapacity); });

        Add(a, "Speed", "MOVEMENT", "Speed", true, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w) { return Num(u.Speed); });
        Add(a, "RoadSpeed", "MOVEMENT", "Road Speed", true, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w) { return Num(u.RoadSpeed); });
        Add(a, "FuelCapacity", "MOVEMENT", "Fuel", true, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w) { return Num(u.FuelCapacity); });
        Add(a, "FuelMoveDuration", "MOVEMENT", "Fuel Move", true, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w) { return Num(u.FuelMoveDuration); });
        Add(a, "DeployTime", "MOVEMENT", "Deploy Time", false, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w) { return Num(u.DeployTime); });
        Add(a, "RotationTime", "MOVEMENT", "Rotation Time", false, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w) { return null; });

        Add(a, "ArmorFront", "ARMOR", "Front Armor", true, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w) { return Arm(u.ArmorFront); });
        Add(a, "ArmorSides", "ARMOR", "Side Armor", true, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w) { return Arm(u.ArmorSides); });
        Add(a, "ArmorRear", "ARMOR", "Rear Armor", true, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w) { return Arm(u.ArmorRear); });
        Add(a, "ArmorTop", "ARMOR", "Top Armor", true, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w) { return Arm(u.ArmorTop); });

        Add(a, "VisionStandard", "OPTICS", "Optics", true, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w) { return Num(u.VisionStandard); });
        Add(a, "VisionHigh", "OPTICS", "Air Optics", true, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w) { return Num(u.VisionHigh); });
        Add(a, "VisionLow", "OPTICS", "Low Alt Optics", true, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w) { return Num(u.VisionLow); });
        Add(a, "OpticStandard", "OPTICS", "Optics Range", true, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w) { return Num(u.OpticStandard); });
        Add(a, "OpticHigh", "OPTICS", "Air Optics Range", true, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w) { return Num(u.OpticHigh); });
        Add(a, "OpticLow", "OPTICS", "Low Alt Optics Range", true, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w) { return Num(u.OpticLow); });

        Add(a, "Ecm", "FLYING", "ECM", false, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w) { return Num(u.Ecm); });
        Add(a, "AgilityGRU", "FLYING", "Agility", false, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w) { return Num(u.AgilityGRU); });
        Add(a, "AltGRU", "FLYING", "Flying Altitude", true, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w) { return First(Num(u.AltGRU), Num(u.FlyAltGRU)); });
        Add(a, "BombTime", "FLYING", "Travel Time", false, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w) { return Num(u.BombTime); });
        foreach (Def d in a) d.Zh = FieldZh(d.Key);
        return a;
    }

    static void Add(List<Def> a, string key, string group, string label, bool higher, Func<PatchNotesCore.UnitInfo, PatchNotesCore.WeaponSig, double?> get)
    {
        Def d = new Def(); d.Key = key; d.Group = group; d.Label = label; d.Zh = label; d.Higher = higher; d.Get = get; a.Add(d);
    }
    static void AddW(List<Def> a, string key, string group, string label, bool higher)
    {
        Add(a, key, group, label, higher, delegate(PatchNotesCore.UnitInfo u, PatchNotesCore.WeaponSig w)
        {
            if (w == null) return null;
            double v; return w.Params.TryGetValue(key, out v) ? (double?)v : null;
        });
    }

    static string FieldZh(string key)
    {
        switch (key)
        {
            case "Penetration": return "穿深";
            case "PhysicalDamages": return "物理伤害";
            case "SuppressDamages": return "压制伤害";
            case "MaximumRangeGRU": return "对地最大射程";
            case "MaximumRangeHelicopterGRU": return "对直升机最大射程";
            case "MaximumRangeAirplaneGRU": return "对空最大射程";
            case "Idling": return "静止精度";
            case "Moving": return "移动精度";
            case "ShotsCountPerSalvo": return "齐射发数";
            case "AimingTime": return "瞄准时间 (s)";
            case "TimeBetweenTwoSalvos": return "齐射间隔 (s)";
            case "SupplyCost": return "补给消耗";
            case "MinimumRangeGRU": return "对地最小射程";
            case "MinimumRangeHelicopterGRU": return "对直升机最小射程";
            case "MinimumRangeAirplaneGRU": return "对空最小射程";
            case "Price": return "价格 CP";
            case "Hp": return "生命值";
            case "Dangerousness": return "威胁度";
            case "Concealment": return "隐蔽加成";
            case "SupplyCapacity": return "补给值";
            case "Speed": return "野地速度";
            case "RoadSpeed": return "公路速度";
            case "FuelCapacity": return "燃料容量";
            case "FuelMoveDuration": return "续航时间";
            case "DeployTime": return "架设时间 (s)";
            case "RotationTime": return "旋转时间";
            case "ArmorFront": return "正面装甲";
            case "ArmorSides": return "侧面装甲";
            case "ArmorRear": return "后部装甲";
            case "ArmorTop": return "顶部装甲";
            case "VisionStandard": return "对地侦测";
            case "VisionHigh": return "对空侦测";
            case "VisionLow": return "低空侦测";
            case "OpticStandard": return "对地观瞄";
            case "OpticHigh": return "对空观瞄";
            case "OpticLow": return "低空观瞄";
            case "Ecm": return "ECM";
            case "AgilityGRU": return "回转半径";
            case "AltGRU": return "飞行高度";
            case "BombTime": return "落弹时间 (s)";
            default: return key;
        }
    }

    static string Pct01(double v)
    {
        double p = Math.Abs(v) * 100;
        return (Math.Abs(p - Math.Round(p)) < 0.05 ? Math.Round(p).ToString("0", CultureInfo.InvariantCulture) : p.ToString("0.#", CultureInfo.InvariantCulture)) + "%";
    }

    static double? Num(string s)
    {
        double d;
        return !string.IsNullOrEmpty(s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? (double?)d : null;
    }
    static double? First(double? a, double? b) { return a.HasValue ? a : b; }
    static double? Arm(string s)
    {
        if (string.IsNullOrEmpty(s)) return null;
        int i = s.LastIndexOf(':');
        double d;
        return i >= 0 && i + 1 < s.Length && double.TryParse(s.Substring(i + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? (double?)d : null;
    }

    static string CountryLabel(string code)
    {
        if (string.IsNullOrEmpty(code)) return "—";
        string v;
        return UnitDetailPanel.CN.TryGetValue(code, out v) && !string.IsNullOrEmpty(v) ? v : code;
    }

    static string FactoryLabel(string code)
    {
        if (string.IsNullOrEmpty(code)) return "—";
        string v;
        return UnitDetailPanel.FAC_CN.TryGetValue(code, out v) && !string.IsNullOrEmpty(v) ? v : code;
    }

    static bool IsAaRadar(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return false;
        s = s.Trim();
        return !(s == "0" || s == "False" || s == "false" || s == "nil" || s == "None" || s == "—");
    }

    static string Fmt(Def d, double? v)
    {
        if (!v.HasValue) return "—";
        double x = v.Value;
        if (d.Key == "Ecm") return Pct01(x);
        if (d.Key == "PhysicalDamages") return x.ToString("0.000", CultureInfo.InvariantCulture);
        if (d.Key == "Idling" || d.Key == "Moving") return Math.Round(x).ToString(CultureInfo.InvariantCulture) + "%";
        if (d.Key == "Speed" || d.Key == "RoadSpeed") return Math.Round(x).ToString(CultureInfo.InvariantCulture) + " km/h";
        if (d.Key.EndsWith("RangeGRU", StringComparison.Ordinal)) return Math.Round(x).ToString(CultureInfo.InvariantCulture) + "m";
        if (d.Key == "AimingTime" || d.Key == "TimeBetweenTwoSalvos" || d.Key == "BombTime") return x.ToString("0.##", CultureInfo.InvariantCulture) + "s";
        if (d.Key == "DeployTime") return x.ToString("0.##", CultureInfo.InvariantCulture) + "s";
        if (d.Key == "AltGRU") return Math.Round(x).ToString(CultureInfo.InvariantCulture) + "m";
        if (Math.Abs(x - Math.Round(x)) < 0.0001) return ((long)Math.Round(x)).ToString(CultureInfo.InvariantCulture);
        return x.ToString("0.###", CultureInfo.InvariantCulture);
    }

    static int[] Classify(double?[] vals, bool higher)
    {
        int[] cls = new int[vals.Length];
        double? mn = null, mx = null;
        foreach (double? v in vals)
        {
            if (!v.HasValue) continue;
            if (!mn.HasValue || v.Value < mn.Value) mn = v;
            if (!mx.HasValue || v.Value > mx.Value) mx = v;
        }
        if (!mn.HasValue || mn.Value == mx.Value) return cls;
        for (int i = 0; i < vals.Length; i++)
        {
            if (!vals[i].HasValue) continue;
            if (vals[i].Value == (higher ? mx.Value : mn.Value)) cls[i] = 1;
            else if (vals[i].Value == (higher ? mn.Value : mx.Value)) cls[i] = -1;
        }
        return cls;
    }

    public void ForceGdiFallbackForTest() { UseGdiFallback(); }

    public void ShutdownWebForTest()
    {
        webFallback = true;
        if (webCompare != null)
        {
            try { Controls.Remove(webCompare); webCompare.Dispose(); } catch { }
            webCompare = null;
        }
    }
    public async System.Threading.Tasks.Task<string> WebEvaluateForShot(string script)
    {
        return webCompare == null ? null : await webCompare.EvaluateAsync(script);
    }

    public async System.Threading.Tasks.Task<string> WebStatusForShot()
    {
        return webCompare == null ? null : await webCompare.EvaluateAsync("document.querySelector('.status-banner') ? document.querySelector('.status-banner').innerText : ''");
    }

    public void WebRequestForTest(string mode, string va, string vb, string ida, string idb)
    {
        CompareRequestArgs a = new CompareRequestArgs();
        a.Mode = mode; a.VerA = va; a.VerB = vb; a.IdA = ida; a.IdB = idb;
        OnWebCompareRequest(a);
    }

    public UnitCompareWebPanel WebCompareForTest { get { return webCompare; } }
    public bool WebReadyForShot { get { return webCompare != null && webCompare.IsReady; } }
    public bool WebFallbackForShot { get { return webFallback; } }
    public async System.Threading.Tasks.Task<byte[]> CaptureWebForShot()
    {
        if (webCompare == null) return null;
        byte[] png = await webCompare.CapturePreviewAsync();
        if (png == null) png = webCompare.CaptureWindowPng();
        return png;
    }
    public Rectangle WebBoundsForShot()
    {
        if (webCompare == null || FindForm() == null) return Rectangle.Empty;
        Point screen = webCompare.PointToScreen(Point.Empty);
        Point form = FindForm().Location;
        return new Rectangle(screen.X - form.X, screen.Y - form.Y, webCompare.Width, webCompare.Height);
    }
    public string WebStateForShot()
    {
        if (webCompare == null) return "-";
        return "ready=" + webCompare.IsReady + " fallback=" + webFallback + " last=" + (webCompare.LastIdA ?? "-") + " mode=" + (webCompare.LastMode ?? "-") + " vetA=" + webCompare.LastVetA + " vetB=" + webCompare.LastVetB + " wA=" + webCompare.LastWeaponA + " wB=" + webCompare.LastWeaponB;
    }

    public string DebugState()
    {
        PatchNotesCore.UnitInfo a, b;
        string err;
        bool valid = Validate(out a, out b, out err);
        return "mode=" + mode + " verA=" + (verA ?? "-") + " verB=" + (verB ?? "-") +
            " target=" + (targetId ?? "-") + " sameA=" + (sameAId ?? "-") + " sameB=" + (sameBId ?? "-") +
            " valid=" + valid + " canCompare=" + canCompare + " pendingA=" + unitAPending + " pendingB=" + unitBPending +
            " textA=" + (cmbUnitA == null ? "" : cmbUnitA.Text) + " textB=" + (cmbUnitB == null ? "" : cmbUnitB.Text) +
            " err=" + (err ?? "-") + " table=" + (table == null ? "null" : table.DebugState);
    }

    public string DebugFieldLabel(string key)
    {
        foreach (Def d in defs) if (d.Key == key) return d.Zh;
        return "?";
    }

    public string DebugToggleField(string key, bool on)
    {
        CheckBox hit = null;
        foreach (CheckBox c in fieldBoxes)
            if ((string)c.Tag == key) { hit = c; break; }
        if (hit == null) return "missing";
        buildingRight = true;
        hit.Checked = on;
        visible[key] = on;
        buildingRight = false;
        UpdateGroupStates();
        ApplyComparison(true);
        System.Text.StringBuilder sb = new System.Text.StringBuilder();
        foreach (KeyValuePair<CheckBox, List<CheckBox>> kv in groups)
            sb.Append(kv.Key.Text).Append('=').Append(kv.Key.CheckState).Append(';');
        return sb.ToString();
    }

    public void DebugBack()
    {
        if (BackRequested != null) BackRequested(this, EventArgs.Empty);
    }

    public string DebugFieldValue(string key)
    {
        string label = DebugFieldLabel(key);
        return table == null ? "null" : table.DebugField(label);
    }

    public string DebugHScroll(int value)
    {
        return table == null ? "null" : table.DebugHScroll(value);
    }

    public string DebugEditUnit(bool a, string text)
    {
        ComboBox c = a ? cmbUnitA : cmbUnitB;
        c.Text = text ?? "";
        return DebugState();
    }

    public string DebugSelectUnit(bool a, string id)
    {
        ComboBox c = a ? cmbUnitA : cmbUnitB;
        loading = true;
        c.SelectedIndex = -1;
        for (int i = 0; i < c.Items.Count; i++)
            if (((UnitChoice)c.Items[i]).Id == id) { c.SelectedIndex = i; break; }
        loading = false;
        UnitChanged(a);
        return DebugState();
    }

    public string DebugChangeVersion(bool a, string ver)
    {
        unitAPending = false;
        unitBPending = false;
        loading = true;
        SelectVersion(a ? cmbVerA : cmbVerB, ver);
        if (mode == Mode.Same && a) SelectVersion(cmbVerB, ver);
        loading = false;
        VersionChanged(a);
        return DebugState();
    }

    public string DebugAa()
    {
        PatchNotesCore.UnitInfo a, b;
        string err;
        if (!Validate(out a, out b, out err)) return "invalid";
        return "A=" + IsAaRadar(a.AaRadar) + " B=" + IsAaRadar(b.AaRadar);
    }

    public void DebugSetCross(string oldVer, string newVer, string id, bool compare)
    {
        loading = true;
        mode = Mode.Cross;
        SelectVersion(cmbVerA, oldVer);
        SelectVersion(cmbVerB, newVer);
        targetId = id;
        loading = false;
        ApplyModeVisibility();
        LayoutControls();
        ReloadAll();
        ClearResult("audit");
        RefreshValidity();
        if (compare && canCompare) CompareNow();
    }

    public void DebugSetSame(string ver, string id1, string id2, bool compare)
    {
        loading = true;
        mode = Mode.Same;
        SelectVersion(cmbVerA, ver);
        SelectVersion(cmbVerB, ver);
        sameVer = ver;
        sameAId = id1;
        sameBId = id2;
        loading = false;
        ApplyModeVisibility();
        LayoutControls();
        ReloadAll();
        ClearResult("audit");
        RefreshValidity();
        if (compare && canCompare) CompareNow();
    }

    public string DebugChangeSameUnit1(string id)
    {
        loading = true;
        for (int i = 0; i < cmbUnitA.Items.Count; i++)
            if (((UnitChoice)cmbUnitA.Items[i]).Id == id) { cmbUnitA.SelectedIndex = i; break; }
        loading = false;
        UnitChanged(true);
        return DebugState();
    }

    class CompareTable : Panel
    {
        PatchNotesCore.UnitInfo a, b;
        List<PatchNotesCore.WeaponSig> wa, wb;
        string nameA, nameB, verA, verB, status;
        Dictionary<string, bool> visible;
        readonly List<Col> cols = new List<Col>();
        readonly List<Row> rows = new List<Row>();
        int scroll, maxScroll;
        int hScroll, hMaxScroll;
        Rectangle hTrack, hThumb;
        bool hDrag;
        int hDragOffset;
        ToolTip tip;
        string tipText;
        bool hasData;
        const int HeaderH = 148, RowH = 30, SectionH = 26, FieldW = 190;

        public CompareTable()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Endfield.BgBase;
            tip = new ToolTip();
            tip.InitialDelay = 400;
            tip.ReshowDelay = 80;
            tip.AutoPopDelay = 6000;
        }

        public void SetStatus(string msg)
        {
            a = null; b = null; wa = null; wb = null;
            cols.Clear(); rows.Clear();
            status = string.IsNullOrEmpty(msg) ? "请选择有效的版本和单位" : msg;
            hasData = false;
            scroll = 0; hScroll = 0; hMaxScroll = 0;
            hTrack = Rectangle.Empty; hThumb = Rectangle.Empty;
            Invalidate();
        }

        public void SetData(PatchNotesCore.UnitInfo ua, PatchNotesCore.UnitInfo ub, List<PatchNotesCore.WeaponSig> a2, List<PatchNotesCore.WeaponSig> b2,
            Dictionary<string, string> ta, Dictionary<string, string> tb, Dictionary<string, bool> vis,
            string va, string vb, bool preserveScroll)
        {
            a = ua; b = ub; wa = a2; wb = b2; visible = vis; verA = va; verB = vb;
            nameA = ua == null ? "A" : ua.Display(ta);
            nameB = ub == null ? "B" : ub.Display(tb);
            if (ua == null || ub == null) { SetStatus("选择有效的版本和单位"); return; }
            hasData = true; status = null;
            cols.Clear();
            bool hasA = false, hasB = false;
            if (wa != null) foreach (PatchNotesCore.WeaponSig w in wa) { cols.Add(new Col { A = true, W = w }); hasA = true; }
            if (!hasA) cols.Add(new Col { A = true, W = null });
            if (wb != null) foreach (PatchNotesCore.WeaponSig w in wb) { cols.Add(new Col { A = false, W = w }); hasB = true; }
            if (!hasB) cols.Add(new Col { A = false, W = null });
            Build();
            int cw = Math.Max(72, (ClientSize.Width - FieldW) / Math.Max(1, cols.Count));
            hMaxScroll = Math.Max(0, FieldW + cols.Count * cw - ClientSize.Width);
            if (!preserveScroll) { scroll = 0; hScroll = 0; }
            if (hScroll > hMaxScroll) hScroll = hMaxScroll;
            hTrack = Rectangle.Empty; hThumb = Rectangle.Empty;
            ClampScrolls();
            Invalidate();
        }

        void Build()
        {
            rows.Clear();
            PatchNotesCore.WeaponSig firstA = wa != null && wa.Count > 0 ? wa[0] : null;
            PatchNotesCore.WeaponSig firstB = wb != null && wb.Count > 0 ? wb[0] : null;
            foreach (string group in new string[] { "WEAPON", "MISC", "MOVEMENT", "ARMOR", "OPTICS", "FLYING" })
            {
                bool any = false;
                List<Row> tmp = new List<Row>();
                foreach (Def d in defs)
                {
                    if (d.Group != group) continue;
                    if (visible != null && visible.ContainsKey(d.Key) && !visible[d.Key]) continue;
                    Row r = new Row();
                    r.Field = d.Zh;
                    r.Values = new string[cols.Count];
                    r.Classes = new int[cols.Count];
                    if (group == "WEAPON")
                    {
                        double?[] vals = new double?[cols.Count];
                        for (int i = 0; i < cols.Count; i++)
                        {
                            PatchNotesCore.UnitInfo u = cols[i].A ? a : b;
                            vals[i] = d.Get(u, cols[i].W);
                            r.Values[i] = Fmt(d, vals[i]);
                        }
                        r.Classes = Classify(vals, d.Higher);
                    }
                    else
                    {
                        r.UnitLevel = true;
                        double? va = d.Get(a, firstA), vb = d.Get(b, firstB);
                        for (int i = 0; i < cols.Count; i++)
                        {
                            r.Values[i] = Fmt(d, cols[i].A ? va : vb);
                            r.Classes[i] = 0;
                        }
                        int cmp = 0;
                        if (va.HasValue && vb.HasValue && va.Value != vb.Value)
                            cmp = (d.Higher ? (va.Value > vb.Value ? 1 : -1) : (va.Value < vb.Value ? 1 : -1));
                        for (int i = 0; i < cols.Count; i++) r.Classes[i] = cols[i].A ? cmp : -cmp;
                    }
                    tmp.Add(r); any = true;
                }
                if (!any) continue;
                rows.Add(new Row { Section = true, Field = GroupZh.ContainsKey(group) ? GroupZh[group] : group });
                rows.AddRange(tmp);
            }
        }

        void ClampScrolls()
        {
            int total = HeaderH;
            foreach (Row r in rows) total += r.Section ? SectionH : RowH;
            int contentBottom = ClientSize.Height - 4 - (hMaxScroll > 0 ? 12 : 0);
            maxScroll = Math.Max(0, total - contentBottom);
            if (scroll < 0) scroll = 0;
            if (scroll > maxScroll) scroll = maxScroll;
            if (hScroll < 0) hScroll = 0;
            if (hScroll > hMaxScroll) hScroll = hMaxScroll;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if ((ModifierKeys & Keys.Shift) != 0 && hMaxScroll > 0)
            {
                hScroll -= (e.Delta / 120) * 80;
                if (hScroll < 0) hScroll = 0;
                if (hScroll > hMaxScroll) hScroll = hMaxScroll;
                ClearTip();
                Invalidate();
                return;
            }
            if (maxScroll > 0)
            {
                scroll -= (e.Delta / 120) * 3 * RowH;
                if (scroll < 0) scroll = 0;
                if (scroll > maxScroll) scroll = maxScroll;
                ClearTip();
                Invalidate();
                return;
            }
            base.OnMouseWheel(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (hThumb.Contains(e.Location))
            {
                hDrag = true; hDragOffset = e.X - hThumb.X; Capture = true; ClearTip();
                return;
            }
            if (hTrack.Contains(e.Location) && hMaxScroll > 0)
            {
                int w = Math.Max(1, hThumb.Width);
                SetHScrollFromThumb(e.X - w / 2);
                hDrag = true; hDragOffset = w / 2; Capture = true; ClearTip();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (hDrag) { hDrag = false; Capture = false; Invalidate(); }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (hDrag)
            {
                SetHScrollFromThumb(e.X - hDragOffset);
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

        void SetHScrollFromThumb(int thumbX)
        {
            if (hTrack.Width <= 0 || hThumb.Width <= 0) return;
            int travel = Math.Max(1, hTrack.Width - hThumb.Width);
            int x = thumbX;
            if (x < hTrack.X) x = hTrack.X;
            if (x > hTrack.Right - hThumb.Width) x = hTrack.Right - hThumb.Width;
            hScroll = (int)Math.Round((double)(x - hTrack.X) * hMaxScroll / travel);
            if (hScroll < 0) hScroll = 0;
            if (hScroll > hMaxScroll) hScroll = hMaxScroll;
        }

        void UpdateTip(Point p)
        {
            if (!hasData || cols.Count == 0 || p.X < FieldW || p.Y > HeaderH)
            {
                ClearTip();
                return;
            }
            int w = ClientSize.Width;
            int colW = Math.Max(72, (w - FieldW) / Math.Max(1, cols.Count));
            // 侧标题长名称提示
            if (p.Y >= 4 && p.Y <= 68)
            {
                int st = 0;
                while (st < cols.Count)
                {
                    bool side = cols[st].A;
                    int en = st;
                    while (en + 1 < cols.Count && cols[en + 1].A == side) en++;
                    int gx = FieldW + st * colW - hScroll;
                    int gw = (en - st + 1) * colW;
                    string unitName = side ? nameA : nameB;
                    if (p.X >= gx && p.X < gx + gw && TextRenderer.MeasureText(unitName, Endfield.FBold).Width > gw - 8)
                    {
                        if (unitName != tipText) { tipText = unitName; tip.SetToolTip(this, unitName); }
                        return;
                    }
                    st = en + 1;
                }
            }
            int i = (p.X - FieldW + hScroll) / Math.Max(1, colW);
            if (i < 0 || i >= cols.Count)
            {
                ClearTip();
                return;
            }
            string nm = cols[i].W == null ? "—" : (cols[i].W.Ammo ?? "—");
            if (TextRenderer.MeasureText(nm, Endfield.FTiny).Width <= colW - 6)
            {
                ClearTip();
                return;
            }
            if (nm != tipText)
            {
                tipText = nm;
                tip.SetToolTip(this, nm);
            }
        }

        void ClearTip()
        {
            if (tip != null && tipText != null) tip.SetToolTip(this, "");
            tipText = null;
        }

        public string DebugField(string label)
        {
            foreach (Row r in rows)
            {
                if (r.Section || r.Field != label) continue;
                if (r.Values == null || r.Values.Length == 0) return "—";
                return r.Values[0] + " / " + r.Values[r.Values.Length - 1];
            }
            return "missing";
        }

        public string DebugState
        {
            get { return "data=" + hasData + " status=" + (status ?? "-") + " rows=" + rows.Count + " cols=" + cols.Count + " scroll=" + scroll + " h=" + hScroll + " hMax=" + hMaxScroll + " hTrack=" + hTrack.Width; }
        }

        public string DebugHScroll(int value)
        {
            hScroll = value;
            if (hScroll < 0) hScroll = 0;
            if (hScroll > hMaxScroll) hScroll = hMaxScroll;
            Invalidate();
            return DebugState;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            try { PaintCore(e); }
            catch (Exception ex)
            {
                try { File.AppendAllText(Path.Combine(Application.StartupPath, "compare-paint.txt"), DateTime.Now + " " + ex + "\r\n"); }
                catch { }
            }
        }

        void PaintCore(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush bg = new SolidBrush(Endfield.BgBase)) g.FillRectangle(bg, ClientRectangle);
            int w = ClientSize.Width;
            if (!hasData || a == null || b == null)
            {
                TextRenderer.DrawText(g, status ?? "请选择有效的版本和单位", Endfield.FBase,
                    new Rectangle(20, 24, Math.Max(100, w - 40), 40), Endfield.Txt2,
                    TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                return;
            }

            int colW = Math.Max(72, (w - FieldW) / Math.Max(1, cols.Count));
            int contentW = cols.Count * colW;
            hMaxScroll = Math.Max(0, FieldW + contentW - w);
            if (hScroll < 0) hScroll = 0;
            if (hScroll > hMaxScroll) hScroll = hMaxScroll;

            TextRenderer.DrawText(g, "字段", Endfield.FSmall, new Rectangle(12, 65, FieldW - 16, 20), Endfield.Txt2,
                TextFormatFlags.Left | TextFormatFlags.NoPrefix);

            GraphicsState hs = g.Save();
            g.SetClip(new Rectangle(FieldW, 0, Math.Max(1, w - FieldW), HeaderH));
            int start = 0;
            while (start < cols.Count)
            {
                bool side = cols[start].A;
                int end = start;
                while (end + 1 < cols.Count && cols[end + 1].A == side) end++;
                DrawGroup(g, FieldW + start * colW - hScroll, (end - start + 1) * colW, side ? a : b, side, start, end, colW);
                start = end + 1;
            }
            g.Restore(hs);

            int contentBottom = ClientSize.Height - 4 - (hMaxScroll > 0 ? 12 : 0);
            int y = HeaderH - scroll;
            int idx = 0;
            foreach (Row r in rows)
            {
                int rh = r.Section ? SectionH : RowH;
                if (y + rh >= HeaderH && y <= contentBottom)
                {
                    if (r.Section)
                    {
                        using (SolidBrush sb = new SolidBrush(Endfield.BgLayer2)) g.FillRectangle(sb, 0, y, w, rh);
                        TextRenderer.DrawText(g, r.Field, Endfield.FSmall, new Rectangle(12, y + 5, w - 24, 16), Endfield.Accent,
                            TextFormatFlags.Left | TextFormatFlags.NoPrefix);
                    }
                    else
                    {
                        if ((idx & 1) == 1)
                            using (SolidBrush sb = new SolidBrush(Endfield.BgLayer2)) g.FillRectangle(sb, 0, y, w, rh);
                        TextRenderer.DrawText(g, r.Field, Endfield.FSmall, new Rectangle(12, y + 6, FieldW - 16, 18), Endfield.Txt,
                            TextFormatFlags.Left | TextFormatFlags.NoPrefix);
                        GraphicsState cs = g.Save();
                        g.SetClip(new Rectangle(FieldW, HeaderH, Math.Max(1, w - FieldW), Math.Max(1, contentBottom - HeaderH)));
                        if (r.UnitLevel)
                        {
                            int s2 = 0;
                            while (s2 < cols.Count)
                            {
                                bool side = cols[s2].A;
                                int e2 = s2;
                                while (e2 + 1 < cols.Count && cols[e2 + 1].A == side) e2++;
                                DrawCell(g, FieldW + s2 * colW - hScroll, (e2 - s2 + 1) * colW, y, r.Values[s2], r.Classes[s2]);
                                s2 = e2 + 1;
                            }
                        }
                        else
                        {
                            for (int i = 0; i < cols.Count; i++)
                                DrawCell(g, FieldW + i * colW - hScroll, colW, y, r.Values[i], r.Classes[i]);
                        }
                        g.Restore(cs);
                    }
                }
                y += rh;
                if (!r.Section) idx++;
            }

            int total = HeaderH;
            foreach (Row r in rows) total += r.Section ? SectionH : RowH;
            maxScroll = Math.Max(0, total - contentBottom);
            if (maxScroll > 0)
            {
                Rectangle sb = new Rectangle(w - 8, HeaderH, 6, Math.Max(1, contentBottom - HeaderH));
                using (SolidBrush bb = new SolidBrush(Endfield.BgLayer2)) g.FillRectangle(bb, sb);
                int th = Math.Max(24, (int)((long)sb.Height * sb.Height / Math.Max(1, total)));
                th = Math.Min(th, sb.Height);
                int sy = sb.Y + (int)((long)(sb.Height - th) * scroll / Math.Max(1, maxScroll));
                using (SolidBrush bb = new SolidBrush(Endfield.Txt2)) g.FillRectangle(bb, sb.X, sy, sb.Width, th);
            }

            hTrack = Rectangle.Empty; hThumb = Rectangle.Empty;
            if (hMaxScroll > 0)
            {
                int trackW = Math.Max(40, w - FieldW - 16);
                int trackY = ClientSize.Height - 10;
                int thumbW = Math.Max(30, (int)((long)trackW * trackW / Math.Max(1, contentW + FieldW)));
                thumbW = Math.Min(thumbW, trackW);
                int thumbX = FieldW + (int)((long)(trackW - thumbW) * hScroll / Math.Max(1, hMaxScroll));
                hTrack = new Rectangle(FieldW, trackY, trackW, 6);
                hThumb = new Rectangle(thumbX, trackY, thumbW, 6);
                using (SolidBrush bb = new SolidBrush(Endfield.BgLayer2)) g.FillRectangle(bb, hTrack);
                using (SolidBrush bb = new SolidBrush(Endfield.Txt2)) g.FillRectangle(bb, hThumb);
            }
        }

        void DrawGroup(Graphics g, int x, int w, PatchNotesCore.UnitInfo u, bool side, int startCol, int endCol, int colW)
        {
            string name = side ? nameA : nameB;
            string version = side ? verA : verB;
            TextFormatFlags f = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping;
            TextRenderer.DrawText(g, (side ? "A  " : "B  ") + (name ?? "—"), Endfield.FBold,
                new Rectangle(x + 4, 6, Math.Max(20, w - 8), 20), Endfield.Txt, f);
            string sub = (string.IsNullOrEmpty(u.Coalition) ? "—" : u.Coalition) + " · " +
                CountryLabel(u.Country) + " · " + FactoryLabel(u.Factory);
            TextRenderer.DrawText(g, sub, Endfield.FTiny, new Rectangle(x + 4, 28, Math.Max(20, w - 8), 16), Endfield.Txt2, f);
            TextRenderer.DrawText(g, "版本 " + (version ?? "—"), Endfield.FTiny,
                new Rectangle(x + 4, 46, Math.Max(20, w - 8), 16), Endfield.Txt2, f);
            if (IsAaRadar(u.AaRadar))
            {
                Rectangle badge = new Rectangle(x + 4, 65, 24, 14);
                using (SolidBrush b = new SolidBrush(Endfield.Accent)) g.FillRectangle(b, badge);
                TextRenderer.DrawText(g, "AA", Endfield.FTiny, badge, Endfield.Ink,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            for (int i = startCol; i <= endCol; i++)
            {
                int cx = FieldW + i * colW - hScroll;
                using (Pen p = new Pen(Endfield.Line1)) g.DrawLine(p, cx + 4, 108, cx + colW - 4, 108);
                string nm = cols[i].W == null ? "—" : (cols[i].W.Ammo ?? "—");
                TextRenderer.DrawText(g, nm, Endfield.FTiny, new Rectangle(cx + 2, 112, Math.Max(10, colW - 4), 18), Endfield.Txt2,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                    TextFormatFlags.PreserveGraphicsClipping);
            }
        }

        void DrawCell(Graphics g, int x, int w, int y, string text, int cls)
        {
            Color fg = Endfield.Txt;
            if (cls > 0) fg = Endfield.Ok;
            else if (cls < 0) fg = Endfield.Err;
            if (cls != 0)
            {
                Color bg = cls > 0 ? Color.FromArgb(30, 58, 42) : Color.FromArgb(64, 32, 32);
                using (SolidBrush b = new SolidBrush(bg)) g.FillRectangle(b, x, y, Math.Max(1, w - 2), RowH - 1);
            }
            string mark = cls > 0 ? "  ✓" : (cls < 0 ? "  ×" : "");
            TextRenderer.DrawText(g, text + mark, Endfield.FSmall, new Rectangle(x + 2, y + 6, Math.Max(10, w - 6), 18), fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis |
                TextFormatFlags.PreserveGraphicsClipping);
        }
    }
}
