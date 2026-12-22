using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

public enum HomeLayout { Briefing, Hardcore }

/// <summary>主页布局持久化。默认 BRIEFING；HARDCORE 保留四卡工作台。</summary>
public static class HomeUiMode
{
    public static HomeLayout Layout = HomeLayout.Briefing;
    public static string ConfigPath { get { return Path.Combine(Application.StartupPath, @"data\home-ui.json"); } }
    static bool initialized;

    public static void Initialize()
    {
        if (initialized) return;
        initialized = true;
        try
        {
            if (!File.Exists(ConfigPath)) return;
            string text = File.ReadAllText(ConfigPath);
            if (text.IndexOf("\"layout\":\"hardcore\"", StringComparison.OrdinalIgnoreCase) >= 0)
                Layout = HomeLayout.Hardcore;
            else
                Layout = HomeLayout.Briefing;
        }
        catch { Layout = HomeLayout.Briefing; }
    }

    public static void SetLayout(HomeLayout layout)
    {
        Layout = layout;
        try
        {
            string dir = Path.GetDirectoryName(ConfigPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(ConfigPath, "{\"layout\":\"" + (layout == HomeLayout.Hardcore ? "hardcore" : "briefing") + "\"}");
        }
        catch { }
    }
}

public static class HomeUiFonts
{
    // 第 8 轮：全部委托 Endfield.MakeFont（离线 .ttf；缺字库时回退原系统字体）
    public static readonly Font HardBig = Make("Space Grotesk", 28f, FontStyle.Bold, "Bahnschrift");
    public static readonly Font HardTitle = Make("Space Grotesk", 17f, FontStyle.Bold, "Bahnschrift");
    public static readonly Font HardCard = Make("Space Grotesk", 18f, FontStyle.Bold, "Bahnschrift");
    public static readonly Font HardBigCjk = Make("IBM Plex Sans SC", 28f, FontStyle.Bold, "Microsoft YaHei UI");
    public static readonly Font HardCardCjk = Make("IBM Plex Sans SC", 18f, FontStyle.Bold, "Microsoft YaHei UI");
    public static readonly Font HardSmall = Make("IBM Plex Sans SC", 8.5f, FontStyle.Regular, "Microsoft YaHei UI");
    public static readonly Font BriefRow = Make("Space Grotesk", 18f, FontStyle.Bold, "Bahnschrift");
    public static readonly Font BriefRowCjk = Make("IBM Plex Sans SC", 18f, FontStyle.Bold, "Microsoft YaHei UI");
    public static readonly Font BriefDesc = Make("IBM Plex Sans SC", 10f, FontStyle.Regular, "Microsoft YaHei UI");
    public static readonly Font BriefMeta = Make("IBM Plex Mono", 8.5f, FontStyle.Regular, "Consolas");
    public static readonly Font BriefSeries = Make("Space Grotesk", 12f, FontStyle.Bold, "Bahnschrift");
    public static readonly Font BriefBrand = Make("Space Grotesk", 54f, FontStyle.Bold, "Bahnschrift");
    public static readonly Font BriefMotto = Make("IBM Plex Sans SC", 9f, FontStyle.Regular, "Microsoft YaHei UI");
    public static readonly Font BriefActive = Make("IBM Plex Sans SC", 13f, FontStyle.Bold, "Microsoft YaHei UI");
    public static readonly Font BriefLabel = Make("Share Tech Mono", 8f, FontStyle.Bold, "Consolas");
    public static readonly Font BriefLink = Make("Space Grotesk", 11.5f, FontStyle.Bold, "Bahnschrift");
    public static readonly Font BriefLinkCjk = Make("IBM Plex Sans SC", 11.5f, FontStyle.Bold, "Microsoft YaHei UI");

    static Font Make(string name, float size, FontStyle style, string fallback)
    {
        return Endfield.MakeFont(name, size, style, fallback);
    }
}

/// <summary>首页四宫格方块按钮。</summary>
public class Tile : Control
{
    public string Title = "";
    public string Sub = "";
    public int Kind = 0;
    public bool Hardcore;
    public Image BgImage;       // assets\tiles\tileN.png/jpg；缺图时退回线稿图标
    public event EventHandler Activate;
    bool hot;

    public Tile()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { Focus(); base.OnMouseDown(e); }
    protected override void OnEnter(EventArgs e) { Invalidate(); base.OnEnter(e); }
    protected override void OnLeave(EventArgs e) { Invalidate(); base.OnLeave(e); }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left && Activate != null) Activate(this, EventArgs.Empty);
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
        {
            e.Handled = true;
            if (Activate != null) Activate(this, EventArgs.Empty);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        PaintCard(e.Graphics, ClientRectangle, Title, Sub, Kind, BgImage, hot, Hardcore, Focused);
    }

    /// <summary>主页和设置预览共用的卡片绘制。</summary>
    public static void PaintCard(Graphics g, Rectangle bounds, string title, string sub, int kind, Image bgImage, bool hot, bool hardcore, bool focus)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle r = new Rectangle(bounds.X, bounds.Y, Math.Max(1, bounds.Width - 1), Math.Max(1, bounds.Height - 1));

        if (bgImage != null)
        {
            DrawCover(g, bgImage, r);
            using (SolidBrush ov = new SolidBrush(Color.FromArgb(168, Endfield.BgBase))) g.FillRectangle(ov, r);
        }
        else
        {
            using (SolidBrush b = new SolidBrush(hot ? Endfield.BgLayer2 : Endfield.BgLayer1)) g.FillRectangle(b, r);
        }
        Endfield.StrokeRect(g, r, hot ? Endfield.Accent : Endfield.Line1);
        if (hot)
            using (SolidBrush b = new SolidBrush(Endfield.Accent)) g.FillRectangle(b, r.X, r.Y, 3, r.Height);
        if (focus)
            using (Pen p = new Pen(Color.FromArgb(150, Endfield.Accent), 2f)) g.DrawRectangle(p, r.X + 2, r.Y + 2, r.Width - 5, r.Height - 5);

        if (bgImage == null && r.Height >= 190 * g.DpiY / 96) DrawIcon(g, r.X + 24, r.Y + 24, kind, hot);
        Font cardTitle = hardcore
            ? (AppState.DetailEnglish ? HomeUiFonts.HardCard : HomeUiFonts.HardCardCjk)
            : Endfield.FName;
        Font note = hardcore ? HomeUiFonts.HardSmall : Endfield.FSmall;
        int pad = (int)Math.Round(16*g.DpiY/96);
        int subH = TextRenderer.MeasureText(g,"Ag国",note).Height;
        int titleH = TextRenderer.MeasureText(g,title,cardTitle).Height;
        int subY = r.Bottom - pad - subH;
        TextRenderer.DrawText(g, title, cardTitle,
            new Rectangle(r.X+pad,subY-titleH-3,r.Width-2*pad,titleH), Endfield.Txt,
            TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, sub, note, new Rectangle(r.X+pad,subY,r.Width-4*pad,subH),Endfield.Txt2,
            TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, "→", Endfield.FTitle, new Rectangle(r.Right-3*pad,subY-pad/2,3*pad,subH+pad),
            hot ? Endfield.Accent : Endfield.Txt2, TextFormatFlags.NoPrefix|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
        TextRenderer.DrawText(g, "0" + (kind + 1), Endfield.FMonoS, new Point(r.Right - 38, r.Y + 12),
            Endfield.Txt2, TextFormatFlags.NoPrefix);
    }

    static void DrawIcon(Graphics g, int x, int y, int kind, bool hot)
    {
        Color c = hot ? Endfield.Accent : Endfield.Txt2;
        using (Pen p = new Pen(c, 2f))
        {
            if (kind == 0)
            {
                g.DrawRectangle(p, x, y + 6, 14, 30);
                g.DrawRectangle(p, x + 22, y + 6, 30, 30);
                g.DrawLine(p, x + 4, y + 14, x + 10, y + 14);
                g.DrawLine(p, x + 4, y + 21, x + 10, y + 21);
                g.DrawLine(p, x + 4, y + 28, x + 10, y + 28);
                g.DrawLine(p, x + 28, y + 14, x + 46, y + 14);
                g.DrawLine(p, x + 28, y + 21, x + 42, y + 21);
            }
            else if (kind == 1)
            {
                g.DrawRectangle(p, x, y + 10, 24, 30);
                g.DrawRectangle(p, x + 16, y + 2, 24, 30);
                g.DrawLine(p, x + 23, y + 12, x + 33, y + 12);
                g.DrawLine(p, x + 23, y + 19, x + 33, y + 19);
            }
            else if (kind == 2)
            {
                g.DrawLine(p, x + 4, y + 6, x + 4, y + 36);
                g.DrawLine(p, x + 14, y + 14, x + 14, y + 36);
                g.DrawLine(p, x + 24, y + 10, x + 24, y + 36);
                g.DrawLine(p, x + 34, y + 24, x + 46, y + 24);
                g.DrawLine(p, x + 41, y + 18, x + 46, y + 24);
                g.DrawLine(p, x + 41, y + 30, x + 46, y + 24);
            }
            else
            {
                g.DrawRectangle(p, x, y, 14, 14);
                g.DrawRectangle(p, x + 22, y, 14, 14);
                g.DrawRectangle(p, x, y + 22, 14, 14);
                g.DrawRectangle(p, x + 22, y + 22, 14, 14);
            }
        }
    }

    static void DrawCover(Graphics g, Image img, Rectangle dest)
    {
        if (img == null || dest.Width <= 0 || dest.Height <= 0) return;
        float scale = Math.Max((float)dest.Width / img.Width, (float)dest.Height / img.Height);
        float sw = dest.Width / scale, sh = dest.Height / scale;
        float sx = (img.Width - sw) / 2f, sy = (img.Height - sh) / 2f;
        g.DrawImage(img, dest, sx, sy, sw, sh, GraphicsUnit.Pixel);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && BgImage != null)
        {
            try { BgImage.Dispose(); } catch { }
            BgImage = null;
        }
        base.Dispose(disposing);
    }
}

/// <summary>BRIEFING 右侧的一条入口；只画标题、焦点标记和悬停底色。</summary>
public class HomeChapterRow : Control
{
    public string Title = "";
    public int Index;
    public bool Active;
    public event EventHandler Activate;
    bool hot;

    public HomeChapterRow()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable |
                 ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { Focus(); base.OnMouseDown(e); }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left && Activate != null) Activate(this, EventArgs.Empty);
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
        {
            e.Handled = true;
            if (Activate != null) Activate(this, EventArgs.Empty);
        }
    }
    protected override void OnEnter(EventArgs e) { Invalidate(); base.OnEnter(e); }
    protected override void OnLeave(EventArgs e) { Invalidate(); base.OnLeave(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        HomePage.PaintBriefingRow(e.Graphics, ClientRectangle, Title, Index, Active, hot, Focused);
    }
}

/// <summary>BRIEFING 全屏主页的文字链（版本管理/系统设置/退出）。</summary>
public class HomeLink : Control
{
    public string Title = "";
    public event EventHandler Activate;
    bool hot;

    public HomeLink()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable |
                 ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { Focus(); base.OnMouseDown(e); }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left && Activate != null) Activate(this, EventArgs.Empty);
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
        {
            e.Handled = true;
            if (Activate != null) Activate(this, EventArgs.Empty);
        }
    }
    protected override void OnEnter(EventArgs e) { Invalidate(); base.OnEnter(e); }
    protected override void OnLeave(EventArgs e) { Invalidate(); base.OnLeave(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
        if (hot) using (SolidBrush b = new SolidBrush(Color.FromArgb(20, 255, 255, 255))) e.Graphics.FillRectangle(b, r);
        if (Focused) using (Pen p = new Pen(Color.FromArgb(130, Endfield.Accent))) e.Graphics.DrawRectangle(p, 1, 1, r.Width - 2, r.Height - 2);
        HomePage.ShadowText(e.Graphics, Title,
            AppState.DetailEnglish ? HomeUiFonts.BriefLink : HomeUiFonts.BriefLinkCjk,
            new Rectangle(0, 0, Width - 4, Height), hot ? Endfield.Accent : Endfield.Txt,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
}

/// <summary>BRIEFING 右上角语言切换：透明自绘半透明暗磨砂按钮，随 Accent / Radius 全局同步；不使用实心强调色块。</summary>
public class HomeLangButton : Control
{
    public bool On;
    public event EventHandler Activate;
    bool hot, down;

    public HomeLangButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable |
                 ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.PushButton;
    }

    public void SetOn(bool on) { if (On == on) return; On = on; Invalidate(); }
    public void Apply() { Invalidate(); }

    protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hot = false; down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) { Focus(); down = true; Invalidate(); }
        base.OnMouseDown(e);
    }
    protected override void OnMouseUp(MouseEventArgs e) { if (down) { down = false; Invalidate(); } base.OnMouseUp(e); }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left && Activate != null) Activate(this, EventArgs.Empty);
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            if (Activate != null) Activate(this, EventArgs.Empty);
        }
    }
    protected override void OnEnter(EventArgs e) { Invalidate(); base.OnEnter(e); }
    protected override void OnLeave(EventArgs e) { hot = false; down = false; Invalidate(); base.OnLeave(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        PaintLanguageButton(e.Graphics, ClientRectangle, Text, On, hot && Enabled, Focused && Enabled, Font, down && Enabled, !Enabled);
    }

    /// <summary>绘制语言按钮；控制自身透明底，仅叠加半透明磨砂与描边，完整透出主页背景。</summary>
    public static void PaintLanguageButton(Graphics g, Rectangle bounds, string text, bool active, bool hot, bool focus, Font font, bool pressed = false, bool disabled = false)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        GraphicsState state = g.Save();
        try
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            // 未激活：极轻半透明暗磨砂（alpha 48）；悬停：轻提亮磨砂（BgLayer2，alpha 68）+ 微透强调色边线 + 亮字。
            // 激活：去掉实心色块，暗磨砂（alpha 76）+ 极淡 Accent 玻璃层（alpha 22/28）+ 强调色文字 + 1px 强调色闭合描边。
            int baseAlpha = active ? 76 : (hot ? 68 : 48);
            Color baseFill = active ? Endfield.BgBase : (hot ? Endfield.BgLayer2 : Endfield.BgBase);
            Color border = active ? Color.FromArgb(hot ? 255 : 228, Endfield.Accent)
                         : hot ? Color.FromArgb(150, Endfield.Accent)
                         : Color.FromArgb(72, Endfield.Txt);
            Color textColor = disabled ? Color.FromArgb(120, 124, 120)
                            : active ? Endfield.Accent
                            : hot ? Endfield.Txt
                            : Color.FromArgb(222, 225, 219);
            int glassAlpha = hot ? 28 : 22;
            int fillAlpha = pressed ? Math.Min(255, baseAlpha + 18) : baseAlpha;
            RectangleF r = new RectangleF(bounds.X + 0.5f, bounds.Y + 0.5f, bounds.Width - 1f, bounds.Height - 1f);
            if (Endfield.Radius > 0)
            {
                float rad = Math.Min((float)Endfield.Radius, Math.Min(r.Width, r.Height) / 2f);
                using (GraphicsPath path = Endfield.RoundPathF(r, rad))
                {
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(fillAlpha, baseFill))) g.FillPath(b, path);
                    if (active)
                        using (SolidBrush glass = new SolidBrush(Color.FromArgb(glassAlpha, Endfield.Accent))) g.FillPath(glass, path);
                    using (Pen p = new Pen(border, 1f)) { p.LineJoin = LineJoin.Round; g.DrawPath(p, path); }
                    if (focus)
                    {
                        RectangleF fr = new RectangleF(bounds.X + 3f, bounds.Y + 3f, bounds.Width - 6f, bounds.Height - 6f);
                        using (GraphicsPath fp = Endfield.RoundPathF(fr, Math.Max(1f, rad - 2.5f)))
                        using (Pen pen = new Pen(Color.FromArgb(235, active ? Endfield.Txt : Endfield.Accent), 1f))
                        { pen.DashStyle = DashStyle.Dot; g.DrawPath(pen, fp); }
                    }
                }
            }
            else
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(fillAlpha, baseFill))) g.FillRectangle(b, bounds);
                if (active)
                    using (SolidBrush glass = new SolidBrush(Color.FromArgb(glassAlpha, Endfield.Accent))) g.FillRectangle(glass, bounds);
                g.SmoothingMode = SmoothingMode.None;
                g.PixelOffsetMode = PixelOffsetMode.None;
                using (Pen p = new Pen(border, 1f)) g.DrawRectangle(p, bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
                if (focus)
                    using (Pen pen = new Pen(Color.FromArgb(235, active ? Endfield.Txt : Endfield.Accent), 1f))
                    { pen.DashStyle = DashStyle.Dot; g.DrawRectangle(pen, bounds.X + 3, bounds.Y + 3, bounds.Width - 7, bounds.Height - 7); }
            }
            if (!string.IsNullOrEmpty(text))
                HomePage.ShadowText(g, text, font ?? Endfield.FSmall,
                    new Rectangle(bounds.X, bounds.Y, bounds.Width, bounds.Height), textColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }
        finally { g.Restore(state); }
    }
}

public class HomePage : Page
{
    const int BriefingInset = 48;
    const int BriefingMainBottomInset = 100;
    const int BriefingLinkGap = 18;
    const int BriefingLinkHeight = 26;
    const int BriefingLinkPitch = 30;

    readonly AppForm app;
    readonly Tile[] tiles = new Tile[4];
    readonly HomeChapterRow[] rows = new HomeChapterRow[4];
    readonly HomeLangButton btnHomeCN, btnHomeEN;
    readonly HomeLink homeVersions, homeSettings, homeExit;
    int activeEntry;
    public static readonly string[] Titles = { "单位详情", "师团组卡", "版本改动", "其他" };
    public static readonly string[] TitlesEn = { "UNIT COMPENDIUM", "DECK BUILDER", "PATCH DIFFS", "FIELD MANUAL" };
    public static readonly string[] Subs = {
        "浏览单位 · 跨版本对比",
        "组卡 · AP / 老练度校验",
        "两版对比 · 应用内阅读",
        "机制 · 术语 · 工具"
    };
    public static readonly string[] SubsEn = {
        "Browse unit datasheets & cross-build stats",
        "Build battlegroups with AP & veterancy checks",
        "Compare two snapshots field by field",
        "Mechanics, glossary & field tools"
    };
    public static readonly string[] DescZh = {
        "浏览全阵营兵种武器参数、装甲穿透与跨版本数值对比",
        "组建师团卡组，实时校验 AP 点数、槽位与老练度",
        "任选两个历史快照进行字段级对比，应用内直接阅读",
        "游戏底层机制说明、军事缩略语词典与实战计算器"
    };
    public static readonly string[] DescEn = {
        "Browse unit datasheets, armor curves & cross-build stats",
        "Build battlegroups with real-time AP & veterancy validation",
        "Compare any two historical snapshots field by field",
        "Core mechanics, military glossary & combat calculators"
    };

    public HomePage(AppForm a) : base("首页")
    {
        app = a;
        for (int i = 0; i < 4; i++)
        {
            int idx = i;
            Tile t = new Tile();
            t.Kind = i;
            t.BgImage = LoadTileImage(i);
            t.Activate += delegate { OpenEntry(idx); };
            t.Enter += delegate { activeEntry = idx; UpdateActive(); };
            tiles[i] = t;
            Controls.Add(t);

            HomeChapterRow row = new HomeChapterRow();
            row.Index = i;
            row.Activate += delegate { OpenEntry(idx); };
            row.Enter += delegate { activeEntry = idx; UpdateActive(); };
            rows[i] = row;
            Controls.Add(row);
        }

        btnHomeCN = new HomeLangButton();
        btnHomeCN.Text = "CN";
        btnHomeCN.Font = Endfield.FSmall;
        btnHomeCN.Activate += delegate { app.SetLanguagePublic(false); };
        Controls.Add(btnHomeCN);

        btnHomeEN = new HomeLangButton();
        btnHomeEN.Text = "EN";
        btnHomeEN.Font = Endfield.FSmall;
        btnHomeEN.Activate += delegate { app.SetLanguagePublic(true); };
        Controls.Add(btnHomeEN);

        homeVersions = new HomeLink();
        homeVersions.Title = "版本管理";
        homeVersions.Activate += delegate { app.ShowVersions(); };
        Controls.Add(homeVersions);

        homeSettings = new HomeLink();
        homeSettings.Title = "系统设置";
        homeSettings.Activate += delegate { app.ToggleSettings(); };
        Controls.Add(homeSettings);

        homeExit = new HomeLink();
        homeExit.Title = "退出";
        homeExit.Activate += delegate { Form owner = FindForm(); if (owner != null) owner.Close(); else app.Close(); };
        Controls.Add(homeExit);

        ApplyLabels();
        ApplyLayout();
    }

    public HomeLayout LayoutMode { get { return HomeUiMode.Layout; } }
    public int ActiveEntry { get { return activeEntry; } }

    public void SetLayout()
    {
        ApplyLayout();
        UpdateActive();
        Invalidate(true);
    }

    public void RefreshLanguage()
    {
        ApplyLabels();
        Invalidate(true);
    }

    public void RefreshTheme()
    {
        btnHomeCN.Apply();
        btnHomeEN.Apply();
    }

    public void OpenEntry(int index)
    {
        if (index < 0 || index >= 4) return;
        activeEntry = index;
        UpdateActive();
        app.ShowSection(index);
    }

    public void FocusEntry(int index)
    {
        if (index < 0 || index >= 4) index = 0;
        activeEntry = index;
        UpdateActive();
        if (!Visible) return;
        Control c = HomeUiMode.Layout == HomeLayout.Briefing ? (Control)rows[index] : tiles[index];
        if (c != null && c.Visible) c.Focus();
    }

    void ApplyLabels()
    {
        bool en = AppState.DetailEnglish;
        for (int i = 0; i < 4; i++)
        {
            tiles[i].Title = en ? TitlesEn[i] : Titles[i];
            tiles[i].Sub = en ? SubsEn[i] : Subs[i];
            tiles[i].Hardcore = HomeUiMode.Layout == HomeLayout.Hardcore;
            rows[i].Title = en ? TitlesEn[i] : Titles[i];
        }
        if (btnHomeCN != null) { btnHomeCN.SetOn(!en); btnHomeEN.SetOn(en); }
        if (homeVersions != null)
        {
            homeVersions.Title = en ? "SNAPSHOTS" : "版本管理";
            homeSettings.Title = en ? "SETTINGS" : "系统设置";
            homeExit.Title = en ? "Exit" : "退出";
        }
    }

    void ApplyLayout()
    {
        bool brief = HomeUiMode.Layout == HomeLayout.Briefing;
        for (int i = 0; i < 4; i++)
        {
            tiles[i].Visible = !brief;
            tiles[i].Hardcore = !brief;
            rows[i].Visible = brief;
        }
        if (btnHomeCN != null)
        {
            btnHomeCN.Visible = brief;
            btnHomeEN.Visible = brief;
            homeVersions.Visible = brief;
            homeSettings.Visible = brief;
            homeExit.Visible = true;
        }
        LayoutEntries();
    }

    void UpdateActive()
    {
        for (int i = 0; i < rows.Length; i++) rows[i].Active = (i == activeEntry);
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutEntries();
    }

#if DPI_CANDIDATE
    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        LayoutEntries();
        Invalidate(true);
    }
#endif
    int HomeDpi {
        get {
#if DPI_CANDIDATE
            return DeviceDpi;
#else
            return 96;
#endif
        }
    }
    static int H(int px, int dpi) { return (px*dpi+48)/96; }

    void LayoutEntries()
    {
        bool brief = HomeUiMode.Layout == HomeLayout.Briefing;
        Rectangle[] cards = ComputeTileRects(ClientSize, HomeDpi);
        for (int i = 0; i < 4; i++) tiles[i].Bounds = cards[i];
        Rectangle[] rr = ComputeBriefingRowRects(ClientSize, HomeDpi);
        for (int i = 0; i < 4; i++) rows[i].Bounds = rr[i];
        if (brief)
        {
            btnHomeCN.Bounds = BriefingLanguageBounds(ClientSize.Width, false, HomeDpi);
            btnHomeEN.Bounds = BriefingLanguageBounds(ClientSize.Width, true, HomeDpi);
            homeVersions.Bounds = BriefingLinkBounds(rr[3], false, HomeDpi);
            homeSettings.Bounds = BriefingLinkBounds(rr[3], true, HomeDpi);
        }
        else
        {
            // Hidden briefing links must not retain stale bounds above hardcore content (hit testing).
            btnHomeCN.Bounds = Rectangle.Empty;
            btnHomeEN.Bounds = Rectangle.Empty;
            homeVersions.Bounds = Rectangle.Empty;
            homeSettings.Bounds = Rectangle.Empty;
        }
        homeExit.Bounds = brief ? BriefingExitBounds(rr[3], HomeDpi) : HardcoreExitBounds(ClientSize, HomeDpi);
    }

    public static Rectangle[] ComputeTileRects(Size size, int dpi = 96)
    {
        int gap = H(14,dpi), top = H(106,dpi);
        int width = Math.Max(1, Math.Min(H(356,dpi), (size.Width-H(60,dpi)-gap)/2));
        int height = Math.Max(1, Math.Min(H(260,dpi), (size.Height-top-gap-H(14,dpi))/2));
        int x = (size.Width-2*width-gap)/2;
        int y = Math.Max(top,(size.Height-2*height-gap)/2+H(8,dpi));
        Rectangle[] rects = new Rectangle[4];
        for (int i=0; i<4; i++)
            rects[i] = new Rectangle(x+(i%2)*(width+gap), y+(i/2)*(height+gap), width, height);
        return rects;
    }

    public static Rectangle[] ComputeBriefingRowRects(Size size, int dpi = 96)
    {
        int rowW = Math.Min(H(380,dpi), Math.Max(H(324,dpi), (int)(size.Width * 0.27f)));
        int rowH = H(44,dpi), gap = H(6,dpi);
        int total = rowH * 4 + gap * 3;
        int x = Math.Max(H(BriefingInset,dpi), size.Width - rowW - H(BriefingInset,dpi));
        int linkSpace = H(BriefingLinkGap + 2 * BriefingLinkPitch + BriefingLinkHeight,dpi);
        int y = Math.Max(H(54,dpi), size.Height - H(BriefingMainBottomInset,dpi) - linkSpace - total);
        Rectangle[] rects = new Rectangle[4];
        for (int i = 0; i < 4; i++) rects[i] = new Rectangle(x, y + i * (rowH + gap), rowW, rowH);
        return rects;
    }

    static Rectangle BriefingLanguageBounds(int width, bool right, int dpi = 96)
    {
        return new Rectangle(width - H(BriefingInset + (right ? 44 : 92),dpi), H(14,dpi), H(44,dpi), H(30,dpi));
    }

    static Rectangle BriefingLinkBounds(Rectangle lastRow, bool settings, int dpi = 96)
    {
        int y = lastRow.Bottom + H(BriefingLinkGap + (settings ? BriefingLinkPitch : 0),dpi);
        return new Rectangle(lastRow.X, y, lastRow.Width, H(BriefingLinkHeight,dpi));
    }

    static Rectangle BriefingExitBounds(Rectangle lastRow, int dpi = 96)
    {
        int y = lastRow.Bottom + H(BriefingLinkGap + 2 * BriefingLinkPitch, dpi);
        return new Rectangle(lastRow.X, y, lastRow.Width, H(BriefingLinkHeight, dpi));
    }

    static Rectangle HardcoreExitBounds(Size size, int dpi = 96)
    {
        int w = H(160, dpi), h = H(BriefingLinkHeight, dpi);
        return new Rectangle(Math.Max(0, size.Width - H(BriefingInset, dpi) - w), H(22, dpi), w, h);
    }

    public Image TileImage(int index) { return tiles == null || index < 0 || index >= tiles.Length ? null : tiles[index].BgImage; }

    internal static Image LoadTileImage(int i)
    {
        try
        {
            string dir = Path.Combine(Application.StartupPath, @"assets\tiles");
            string[] exts = { ".png", ".jpg", ".jpeg" };
            foreach (string ext in exts)
            {
                string p = Path.Combine(dir, "tile" + i + ext);
                if (File.Exists(p)) return Image.FromFile(p);
            }
        }
        catch { }
        return null;
    }

    protected override void Draw(Graphics g, Rectangle r)
    {
        if (HomeUiMode.Layout == HomeLayout.Briefing)
        {
            DrawBackground(g, r, HomeBackgroundStore.Image, HomeBackgroundStore.Overlay);
            DrawBriefingScrim(g, r);
            DrawBriefingText(g, r, activeEntry, HomeDpi);
        }
        else
        {
            DrawBackground(g, r, HomeBackgroundStore.Image, HomeBackgroundStore.Overlay);
            DrawHardcoreChrome(g, r, HomeDpi);
        }
    }

    public static void DrawBackground(Graphics g, Rectangle r, Image image, int overlay)
    {
        if (image != null) HomeBackgroundStore.Draw(g, r, image, overlay);
        else Endfield.DrawBackdrop(g, r.Width, r.Height, Point.Empty);
    }

    public static void DrawScene(Graphics g, Rectangle r, Image image, int overlay, HomeLayout layout, int active, Image[] tileImages)
    {
        DrawBackground(g, r, image, overlay);
        if (layout == HomeLayout.Briefing)
        {
            DrawBriefingScrim(g, r);
            DrawBriefingText(g, r, active);
            Rectangle[] rr = ComputeBriefingRowRects(r.Size);
            for (int i = 0; i < 4; i++)
                PaintBriefingRow(g, rr[i], (AppState.DetailEnglish ? TitlesEn : Titles)[i], i, i == active, false, false);
            DrawBriefingStaticControls(g, r);
        }
        else
        {
            DrawHardcoreChrome(g, r);
            Rectangle[] cards = ComputeTileRects(r.Size);
            for (int i = 0; i < 4; i++)
            {
                Image ti = tileImages != null && i < tileImages.Length ? tileImages[i] : null;
                Tile.PaintCard(g, cards[i], (AppState.DetailEnglish ? TitlesEn : Titles)[i],
                    (AppState.DetailEnglish ? SubsEn : Subs)[i], i, ti, false, true, false);
            }
            DrawHardcoreExitStatic(g, r);
        }
    }

    static void DrawHardcoreExitStatic(Graphics g, Rectangle r)
    {
        bool en = AppState.DetailEnglish;
        Rectangle exit = HardcoreExitBounds(r.Size);
        ShadowText(g, en ? "Exit" : "退出", en ? HomeUiFonts.BriefLink : HomeUiFonts.BriefLinkCjk,
            exit, Endfield.Txt,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }

    public static void DrawHardcoreChrome(Graphics g, Rectangle r, int dpi = 96)
    {
        bool en = AppState.DetailEnglish;
        ShadowText(g, en ? "SELECT SECTION" : "选择区块", en ? HomeUiFonts.HardBig : HomeUiFonts.HardBigCjk,
            new Rectangle(r.X + H(36,dpi), r.Y + H(6,dpi), r.Width - H(72,dpi), H(62,dpi)), Endfield.Txt, TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        ShadowText(g, en ? "All four sections share the current version; each section can compare its own two versions."
            : "四个区块共用“当前版本”；版本改动可在区块内另选两个版本。", Endfield.FSmall,
            new Rectangle(r.X + H(36,dpi), r.Y + H(68,dpi), r.Width - H(72,dpi), H(26,dpi)), Endfield.Txt2, TextFormatFlags.NoPrefix);
    }

    public static void DrawBriefingText(Graphics g, Rectangle r, int active, int dpi = 96)
    {
        bool en = AppState.DetailEnglish;
        int x = BriefingInset;
        bool hasSnapshots = AppState.CacheCount > 0;
        using (SolidBrush dot = new SolidBrush(hasSnapshots ? Color.FromArgb(74, 222, 128) : Endfield.Txt2))
            g.FillEllipse(dot, x, 22, 7, 7);
        string status = hasSnapshots ? "DATABASE ONLINE" : (en ? "NO SNAPSHOTS" : "暂无快照");
        ShadowText(g, status, HomeUiFonts.BriefMeta, new Rectangle(x + 14, 17, r.Width - H(260,dpi), H(20,dpi)), Endfield.Txt,
            TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        Rectangle[] rowRects = ComputeBriefingRowRects(r.Size,dpi);
        Rectangle lastRow = rowRects[3];
        int summaryBottom = BriefingExitBounds(lastRow, dpi).Bottom;
        int summaryY = summaryBottom - H(58,dpi);
        DrawBriefingBrand(g, x, summaryY - H(16,dpi));

        string activeTitle = (en ? TitlesEn : Titles)[active];
        using (SolidBrush marker = new SolidBrush(Endfield.Accent))
            g.FillRectangle(marker, x, summaryY + 3, 2, summaryBottom - summaryY - 6);
        int descW = Math.Min(H(540,dpi), Math.Max(120, lastRow.Left - x - H(42,dpi)));
        ShadowText(g, "0" + (active + 1) + " // " + activeTitle, HomeUiFonts.BriefActive,
            new Rectangle(x + 14, summaryY, descW, H(26,dpi)), Endfield.Txt, TextFormatFlags.NoPrefix);
        ShadowText(g, (en ? DescEn : DescZh)[active], HomeUiFonts.BriefDesc,
            new Rectangle(x + 14, summaryY + H(26,dpi), descW, H(32,dpi)), Endfield.Txt,
            TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);

        using (Pen divider = new Pen(Color.FromArgb(105, Endfield.Txt2)))
            g.DrawLine(divider, lastRow.Right - 96, lastRow.Bottom + 8, lastRow.Right, lastRow.Bottom + 8);

        DrawBriefingFooter(g, r, en, dpi);
    }

    static void DrawBriefingBrand(Graphics g, int x, int bottom)
    {
        using (StringFormat format = StringFormat.GenericTypographic)
        using (GraphicsPath brand = new GraphicsPath(FillMode.Winding))
        using (GraphicsPath series = new GraphicsPath(FillMode.Winding))
        {
            Font brandFont = HomeUiFonts.BriefBrand;
            Font seriesFont = HomeUiFonts.BriefSeries;
            brand.AddString("WARNERD", brandFont.FontFamily, (int)brandFont.Style, brandFont.SizeInPoints * g.DpiY / 72f,
                PointF.Empty, format);
            series.AddString("COLD WAR RTT TACTICAL ARCHIVE", seriesFont.FontFamily, (int)seriesFont.Style,
                seriesFont.SizeInPoints * g.DpiY / 72f, PointF.Empty, format);
            RectangleF brandInk = brand.GetBounds();
            RectangleF seriesInk = series.GetBounds();
            float brandTop = bottom - brandInk.Height;
            // Align the visible glyph edges and keep a five-pixel gap between the two lines.
            FillBriefingBrandLine(g, brand, brandInk, x, brandTop, brandInk.Width, Endfield.Txt);
            FillBriefingBrandLine(g, series, seriesInk, x, brandTop - seriesInk.Height - 5, brandInk.Width * 0.98f, Endfield.Accent);
        }
    }

    static void FillBriefingBrandLine(Graphics g, GraphicsPath path, RectangleF ink, float x, float y, float width, Color color)
    {
        float scale = width / ink.Width;
        using (Matrix placement = new Matrix(scale, 0, 0, 1, x - ink.Left * scale, y - ink.Top))
            path.Transform(placement);
        GraphicsState state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(1, 1);
        using (SolidBrush shadow = new SolidBrush(Color.FromArgb(205, 0, 0, 0))) g.FillPath(shadow, path);
        g.TranslateTransform(-1, -1);
        using (SolidBrush fill = new SolidBrush(color)) g.FillPath(fill, path);
        g.Restore(state);
    }

    static void DrawBriefingFooter(Graphics g, Rectangle r, bool en, int dpi)
    {
        int x = BriefingInset;
        int footY = r.Height - H(28,dpi);
        int lineY = footY - H(22,dpi);
        string motto = en ? "OVER THE FRONTIER // INTO THE FRONT" : "跨越边境 // 直至前线";
        int mottoW = TextRenderer.MeasureText(g, motto, HomeUiFonts.BriefMotto).Width;
        int mottoX = (r.Width - mottoW) / 2;
        using (Pen p = new Pen(Color.FromArgb(105, Endfield.Txt2)))
        {
            g.DrawLine(p, x, lineY, mottoX - 18, lineY);
            g.DrawLine(p, mottoX + mottoW + 18, lineY, r.Width - x, lineY);
        }
        ShadowText(g, motto, HomeUiFonts.BriefMotto, new Rectangle(mottoX, lineY - H(12,dpi), mottoW, H(24,dpi)),
            Endfield.Txt, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        ShadowText(g, en ? "↑↓ / 1–4 SELECT · ENTER TO OPEN" : "↑↓ / 1–4 切换 · Enter 进入",
            HomeUiFonts.BriefMeta, new Rectangle(x, footY, r.Width/2-x, H(20,dpi)), Endfield.Txt, TextFormatFlags.NoPrefix);
        string build = "BUILD " + (string.IsNullOrEmpty(AppState.CurrentVersion) ? "—" : AppState.CurrentVersion) +
            " · " + AppState.CacheCount + (en ? " SNAPSHOTS" : " 份快照");
        ShadowText(g, build, HomeUiFonts.BriefMeta, new Rectangle(r.Width / 2, footY, r.Width - r.Width / 2 - x, H(20,dpi)),
            Endfield.Txt, TextFormatFlags.Right | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    static void DrawBriefingStaticControls(Graphics g, Rectangle r)
    {
        bool en = AppState.DetailEnglish;
        Rectangle cn = BriefingLanguageBounds(r.Width, false);
        Rectangle e = BriefingLanguageBounds(r.Width, true);
        HomeLangButton.PaintLanguageButton(g, cn, "CN", !en, false, false, Endfield.FSmall);
        HomeLangButton.PaintLanguageButton(g, e, "EN", en, false, false, Endfield.FSmall);

        Rectangle[] rr = ComputeBriefingRowRects(r.Size);
        Rectangle versions = BriefingLinkBounds(rr[3], false);
        Rectangle settings = BriefingLinkBounds(rr[3], true);
        versions.Width -= 4;
        settings.Width -= 4;
        ShadowText(g, en ? "SNAPSHOTS" : "版本管理", en ? HomeUiFonts.BriefLink : HomeUiFonts.BriefLinkCjk,
            versions, Endfield.Txt,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        ShadowText(g, en ? "SETTINGS" : "系统设置", en ? HomeUiFonts.BriefLink : HomeUiFonts.BriefLinkCjk,
            settings, Endfield.Txt,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        Rectangle exit = BriefingExitBounds(rr[3]);
        exit.Width -= 4;
        ShadowText(g, en ? "Exit" : "退出", en ? HomeUiFonts.BriefLink : HomeUiFonts.BriefLinkCjk,
            exit, Endfield.Txt,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }

    public static void DrawBriefingScrim(Graphics g, Rectangle r)
    {
        int leftW = Math.Max(1, (int)(r.Width * 0.38f));
        using (LinearGradientBrush b = new LinearGradientBrush(
            new Rectangle(0, 0, leftW, r.Height), Color.FromArgb(155, Endfield.BgBase), Color.FromArgb(0, Endfield.BgBase),
            LinearGradientMode.Horizontal))
        {
            b.WrapMode = WrapMode.TileFlipX;
            g.FillRectangle(b, 0, 0, leftW, r.Height);
        }
        int bottomH = Math.Max(1, Math.Min(150, r.Height));
        using (LinearGradientBrush b = new LinearGradientBrush(
            new Rectangle(0, r.Height - bottomH, r.Width, bottomH), Color.FromArgb(0, Endfield.BgBase),
            Color.FromArgb(175, Endfield.BgBase), LinearGradientMode.Vertical))
        {
            b.WrapMode = WrapMode.TileFlipY;
            g.FillRectangle(b, 0, r.Height - bottomH, r.Width, bottomH);
        }
        int rightW = Math.Max(1, (int)(r.Width * 0.28f));
        using (LinearGradientBrush b = new LinearGradientBrush(
            new Rectangle(r.Width - rightW, 0, rightW, r.Height), Color.FromArgb(0, Endfield.BgBase),
            Color.FromArgb(145, Endfield.BgBase), LinearGradientMode.Horizontal))
        {
            b.WrapMode = WrapMode.TileFlipX;
            g.FillRectangle(b, r.Width - rightW, 0, rightW, r.Height);
        }
    }

    public static void ShadowText(Graphics g, string text, Font font, Rectangle bounds, Color color, TextFormatFlags flags)
    {
        TextRenderer.DrawText(g, text, font, new Rectangle(bounds.X + 1, bounds.Y + 1, bounds.Width, bounds.Height),
            Color.FromArgb(205, 0, 0, 0), flags);
        TextRenderer.DrawText(g, text, font, bounds, color, flags);
    }

    public static void PaintBriefingRow(Graphics g, Rectangle bounds, string title, int index, bool active, bool hot, bool focus)
    {
        Rectangle r = new Rectangle(bounds.X, bounds.Y, Math.Max(1, bounds.Width - 1), Math.Max(1, bounds.Height - 1));
        if (hot)
            using (SolidBrush b = new SolidBrush(Color.FromArgb(20, 255, 255, 255))) g.FillRectangle(b, r);
        Font titleFont = AppState.DetailEnglish ? HomeUiFonts.BriefRow : HomeUiFonts.BriefRowCjk;
        int available = r.Width - 60;
        Size ts = TextRenderer.MeasureText(title, titleFont);
        int titleW = Math.Min(ts.Width, available);
        int titleX = r.Right - 12 - titleW;
        int numX = Math.Max(r.X + 12, titleX - 25);
        if (active)
        {
            using (SolidBrush marker = new SolidBrush(Endfield.Accent))
            {
                int centerY = r.Y + r.Height / 2;
                g.FillRectangle(marker, numX - 9, centerY - 11, 2, 22);
                g.FillRectangle(marker, r.Right - 7, centerY - 3, 6, 6);
            }
        }
        ShadowText(g, "0" + (index + 1), HomeUiFonts.BriefMeta,
            new Rectangle(numX, r.Y, 30, r.Height), active ? Endfield.Accent : Endfield.Txt2,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        ShadowText(g, title, titleFont,
            new Rectangle(titleX, r.Y, titleW + 2, r.Height),
            active ? Endfield.Accent : Endfield.Txt,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (Visible)
        {
            if (keyData == Keys.D1 || keyData == Keys.NumPad1) { OpenEntry(0); return true; }
            if (keyData == Keys.D2 || keyData == Keys.NumPad2) { OpenEntry(1); return true; }
            if (keyData == Keys.D3 || keyData == Keys.NumPad3) { OpenEntry(2); return true; }
            if (keyData == Keys.D4 || keyData == Keys.NumPad4) { OpenEntry(3); return true; }
            int next = activeEntry;
            if (HomeUiMode.Layout == HomeLayout.Briefing)
            {
                if (keyData == Keys.Down) next = (activeEntry + 1) % 4;
                else if (keyData == Keys.Up) next = (activeEntry + 3) % 4;
                else return base.ProcessCmdKey(ref msg, keyData);
            }
            else
            {
                if (keyData == Keys.Right) next = activeEntry % 2 == 0 ? activeEntry + 1 : activeEntry;
                else if (keyData == Keys.Left) next = activeEntry % 2 == 1 ? activeEntry - 1 : activeEntry;
                else if (keyData == Keys.Down) next = activeEntry < 2 ? activeEntry + 2 : activeEntry;
                else if (keyData == Keys.Up) next = activeEntry >= 2 ? activeEntry - 2 : activeEntry;
                else return base.ProcessCmdKey(ref msg, keyData);
            }
            FocusEntry(next);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
