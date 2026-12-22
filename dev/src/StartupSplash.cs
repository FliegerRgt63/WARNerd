using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

static class ThemePreference
{
    static string PathName { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WARNerd", "palette.txt"); } }
    static string RoundPathName { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WARNerd", "round.txt"); } }
    public static void Load()
    {
        bool wuling = false;
        try { wuling = File.Exists(PathName) && File.ReadAllText(PathName).Trim() == "wuling"; }
        catch { wuling = false; }
        Endfield.SetPalette(wuling);
        bool round = false;
        try
        {
            if (File.Exists(RoundPathName))
            {
                string r = (File.ReadAllText(RoundPathName).Trim() ?? "").ToLowerInvariant();
                round = r == "round" || r == "1" || r == "true";
            }
        }
        catch { round = false; }
        Endfield.SetRound(round);
    }
    public static void Save()
    {
        try
        {
            string dir = Path.GetDirectoryName(PathName);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            WriteAtomic(PathName, Endfield.Wuling ? "wuling" : "valley");
            WriteAtomic(RoundPathName, Endfield.Radius > 0 ? "round" : "square");
        }
        catch { }
    }
    static void WriteAtomic(string path, string text)
    {
        string tmp = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(tmp, text, new System.Text.UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
            tmp = null;
        }
        finally { if (tmp != null) { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } } }
    }
}

sealed class StartupSplash : Form
{
    readonly Timer timer = new Timer();
    readonly DateTime started = DateTime.UtcNow;
    Image logo, tank;
    bool ready;
    public StartupSplash()
    {
        Text = "WARNerd"; StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false;
        ClientSize = new Size(740, 460); BackColor = Endfield.BgBase;
        DoubleBuffered = true; TopMost = true;
        logo = LoadImage("splash.logo.png"); tank = LoadImage("thumbnail.tank.png");
        timer.Interval = 33;
        timer.Tick += delegate {
            double elapsed = (DateTime.UtcNow - started).TotalMilliseconds;
            if (ready && elapsed >= 1500) { timer.Stop(); Close(); return; }
            Invalidate();
        };
        timer.Start();
    }
    static Image LoadImage(string name)
    {
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            return s == null ? null : new Bitmap(s);
    }
    public void FinishWhenReady() { ready = true; }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        double t = Math.Min(1, (DateTime.UtcNow - started).TotalMilliseconds / 1000.0);
        Rectangle frame = new Rectangle(32, 32, ClientSize.Width - 64, ClientSize.Height - 64);
        if (t < .18) {
            int w = (int)(frame.Width * t / .18);
            using (Pen p = new Pen(Endfield.Accent, 2)) g.DrawLine(p, (Width-w)/2, Height/2, (Width+w)/2, Height/2);
            return;
        }
        using (Pen p = new Pen(Endfield.Line1)) g.DrawRectangle(p, frame);
        using (Pen p = new Pen(Endfield.Accent, 3)) { g.DrawLine(p, frame.Left, frame.Top, frame.Left+28, frame.Top); g.DrawLine(p, frame.Right-28, frame.Bottom, frame.Right, frame.Bottom); }
        using (Font f = Endfield.MakeFont("IBM Plex Mono", 8f, FontStyle.Regular, "Consolas")) using (Brush b = new SolidBrush(Endfield.Txt2)) g.DrawString("UNIT INTELLIGENCE DATABASE", f, b, 48, 42);
        if (logo != null) DrawLogo(g, new Rectangle(244, 57, 252, 135));
        using (Font f = Endfield.MakeFont("IBM Plex Sans SC", 9f, FontStyle.Regular, "Microsoft YaHei UI")) using (Brush b = new SolidBrush(Endfield.Txt2))
            TextRenderer.DrawText(g, "跨越边境，直至前线", f, new Rectangle(0, 190, Width, 22), Endfield.Txt2, TextFormatFlags.HorizontalCenter);
        if (tank != null && t > .35) {
            int w = (int)(480 * Math.Min(1, (t-.35)/.4));
            GraphicsState s = g.Save(); g.SetClip(new Rectangle(130, 215, w, 115));
            g.DrawImage(tank, new Rectangle(130, 215, 480, 115)); g.Restore(s);
        }
        using (Pen p = new Pen(Endfield.Line2)) g.DrawLine(p, 125, 333, 615, 333);
        using (Font f = Endfield.MakeFont("IBM Plex Sans SC", 8f, FontStyle.Regular, "Microsoft YaHei UI"))
            TextRenderer.DrawText(g, ready ? "资料就绪" : "正在启动…", f, new Rectangle(220, 365, 300, 22), Endfield.Txt2, TextFormatFlags.Left);
        using (Brush b = new SolidBrush(Endfield.Line1)) g.FillRectangle(b, 220, 392, 300, 2);
        using (Brush b = new SolidBrush(Endfield.Accent)) { int x = 220 + (int)((DateTime.UtcNow-started).TotalMilliseconds / 5 % 245); g.FillRectangle(b, x, 392, 55, 2); }
    }
    void DrawLogo(Graphics g, Rectangle dest)
    {
        using (ImageAttributes attr = new ImageAttributes()) {
            attr.SetColorKey(Color.FromArgb(0,0,0), Color.FromArgb(35,35,35));
            int half = logo.Height / 2;
            if (Endfield.Wuling) {
                ColorMatrix m = new ColorMatrix(new float[][] {
                    new float[] { .078f, 0, .816f, 0, 0 }, new float[] { 0, .816f, 0, 0, 0 },
                    new float[] { 0, 0, 0, 0, 0 }, new float[] { 0, 0, 0, 1, 0 }, new float[] { 0, 0, 0, 0, 1 } });
                attr.SetColorMatrix(m);
            }
            g.DrawImage(logo, new Rectangle(dest.X, dest.Y, dest.Width, dest.Height/2), 0, 0, logo.Width, half, GraphicsUnit.Pixel, attr);
            attr.ClearColorMatrix();
            g.DrawImage(logo, new Rectangle(dest.X, dest.Y+dest.Height/2, dest.Width, dest.Height-dest.Height/2), 0, half, logo.Width, logo.Height-half, GraphicsUnit.Pixel, attr);
        }
    }
    protected override void Dispose(bool disposing) { if (disposing) { timer.Dispose(); if (logo != null) logo.Dispose(); if (tank != null) tank.Dispose(); } base.Dispose(disposing); }
}
