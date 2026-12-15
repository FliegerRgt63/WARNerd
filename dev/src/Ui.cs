using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

/// <summary>所有区块页的基类：铺满 host、透明底、内容自绘。</summary>
public abstract class Page : Endfield.SurfacePanel
{
    public string PageTitle;
    Control lastFocusedChild;

    internal Control LastFocusedChild { get { return lastFocusedChild; } }

    /// <summary>原焦点已不可用时恢复的默认控件；无则恢复页面本身。</summary>
    public virtual Control PreferredFocus { get { return null; } }

    protected Page(string title)
    {
        PageTitle = title;
        Dock = DockStyle.Fill;
        Bordered = false;
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
    }

    protected override void OnControlAdded(ControlEventArgs e)
    {
        WatchFocus(e.Control);
        base.OnControlAdded(e);
    }

    protected override void OnControlRemoved(ControlEventArgs e)
    {
        UnwatchFocus(e.Control);
        base.OnControlRemoved(e);
    }

    void WatchFocus(Control control)
    {
        control.GotFocus += RememberFocus;
        control.ControlAdded += ChildAdded;
        control.ControlRemoved += ChildRemoved;
        foreach (Control child in control.Controls) WatchFocus(child);
    }

    void UnwatchFocus(Control control)
    {
        control.GotFocus -= RememberFocus;
        control.ControlAdded -= ChildAdded;
        control.ControlRemoved -= ChildRemoved;
        if (lastFocusedChild == control) lastFocusedChild = null;
        foreach (Control child in control.Controls) UnwatchFocus(child);
    }

    void RememberFocus(object sender, EventArgs e) { lastFocusedChild = (Control)sender; }
    void ChildAdded(object sender, ControlEventArgs e) { WatchFocus(e.Control); }
    void ChildRemoved(object sender, ControlEventArgs e) { UnwatchFocus(e.Control); }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Draw(g, ClientRectangle);
    }

    protected abstract void Draw(Graphics g, Rectangle r);

    protected Button Mbtn(string text, int w, EventHandler h)
    {
        Button b = new Button();
        b.Text = text;
        b.Width = w;
        b.Height = 30;
        b.UseMnemonic = false;
        b.Tag = "normal";
        Endfield.StyleButton(b, false);
        if (h != null) b.Click += h;
        Controls.Add(b);
        return b;
    }

    protected Button Pbtn(string text, int w, EventHandler h)
    {
        Button b = Mbtn(text, w, h);
        b.Tag = "primary";
        Endfield.StyleButton(b, true);
        return b;
    }
}

/// <summary>线框绘制小工具（demo 用，正式版会换成真实控件/数据）。</summary>
public static class Wf
{
    public static void Card(Graphics g, Rectangle r, string title)
    {
        using (SolidBrush b = new SolidBrush(Endfield.BgLayer1)) g.FillRectangle(b, r);
        Endfield.StrokeRect(g, r, Endfield.Line1);
        if (!string.IsNullOrEmpty(title))
            TextRenderer.DrawText(g, title, Endfield.FTinyL, new Point(r.X + 12, r.Y + 9),
                Endfield.Accent, TextFormatFlags.NoPrefix);
    }

    /// <summary>半透明卡片：只叠色，不重采样窗体水印，避免滚动后水印错位。</summary>
    public static void FillCard(Graphics g, Rectangle r, Color baseColor, int alpha)
    {
        using (SolidBrush b = new SolidBrush(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B)))
            g.FillRectangle(b, r);
    }

    public static void T(Graphics g, string s, Font f, Color c, int x, int y)
    {
        TextRenderer.DrawText(g, s, f, new Point(x, y), c, TextFormatFlags.NoPrefix);
    }

    public static void T(Graphics g, string s, Font f, Color c, Rectangle r, TextFormatFlags extra)
    {
        TextRenderer.DrawText(g, s, f, r, c, TextFormatFlags.NoPrefix | extra);
    }

    public static void H(Graphics g, int x1, int x2, int y, Color c)
    {
        using (Pen p = new Pen(c)) g.DrawLine(p, x1, y, x2, y);
    }

    public static void Dashed(Graphics g, Rectangle r, Color c)
    {
        using (Pen p = new Pen(c))
        {
            p.DashStyle = DashStyle.Dash;
            g.DrawRectangle(p, r);
        }
    }

    public static void Row(Graphics g, Rectangle r, string left, string right, bool alt, Color? accent)
    {
        if (alt) using (SolidBrush b = new SolidBrush(Endfield.BgLayer2)) g.FillRectangle(b, r);
        T(g, left, Endfield.FSmall, Endfield.Txt, new Rectangle(r.X + 10, r.Y + 5, r.Width - 120, 18),
            TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        Color rc = accent.HasValue ? accent.Value : Endfield.Txt2;
        T(g, right, Endfield.FSmall, rc, new Rectangle(r.Right - 110, r.Y + 5, 100, 18),
            TextFormatFlags.Right | TextFormatFlags.EndEllipsis);
    }

    public static void Meter(Graphics g, Rectangle r, double frac, Color c)
    {
        using (SolidBrush b = new SolidBrush(Endfield.BgLayer2)) g.FillRectangle(b, r);
        int w = (int)Math.Round(r.Width * Math.Max(0.0, Math.Min(1.0, frac)));
        if (w > 0) using (SolidBrush b = new SolidBrush(c)) g.FillRectangle(b, r.X, r.Y, w, r.Height);
        Endfield.StrokeRect(g, r, Endfield.Line1);
    }

    public static void Badge(Graphics g, Rectangle r, string text, Color c)
    {
        using (SolidBrush b = new SolidBrush(c)) g.FillRectangle(b, r);
        T(g, text, Endfield.FTiny, Endfield.Ink, new Rectangle(r.X + 6, r.Y + 3, r.Width - 12, 14),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
    }
}
