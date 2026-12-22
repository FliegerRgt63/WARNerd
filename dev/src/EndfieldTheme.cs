// UnitInspekteurDerWARNOboo — 终末地工业编辑风主题
// 设计语言取自 dsh-theme-endfield：纸墨中性色 + 单一强调信号色 + 全直角 + 数字等宽
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

/// <summary>
/// 离线 TrueType 字库装载器（第 8 轮）：
/// 同时走 Win32 GDI（AddFontResourceEx / FR_PRIVATE）与 GDI+（PrivateFontCollection）双通道，
/// 否则 TextRenderer / Button / Label 会静默回退 Microsoft Sans Serif。
/// 目录 assets\fonts\ttf 不存在时静默降级，旧工程 UnitInspekteurDerWARNOboo 零影响。
/// </summary>
public static class EndfieldFonts {
    public const string UiFamily   = "IBM Plex Sans SC";
    public const string MonoFamily = "IBM Plex Mono";
    public const string DispFamily = "Space Grotesk";
    public const string TechFamily = "Share Tech Mono";

    const int FR_PRIVATE = 0x10;

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern int AddFontResourceEx(string lpszFilename, uint fl, IntPtr pdv);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool RemoveFontResourceEx(string lpszFilename, uint fl, IntPtr pdv);
    [DllImport("user32.dll")]
    static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")]
    static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")]
    static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);
    [DllImport("gdi32.dll")]
    static extern bool DeleteObject(IntPtr hObject);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    static extern int GetTextFace(IntPtr hdc, int nCount, StringBuilder lpFaceName);

    static readonly object gate = new object();
    static bool loaded;
    static PrivateFontCollection pfc = new PrivateFontCollection();
    static readonly List<string> registered = new List<string>();   // 成功 AddFontResourceEx 的绝对路径
    static readonly List<string> files = new List<string>();
    static readonly List<string> errors = new List<string>();
    static string summary = "not loaded";

    /// <summary>字库目录（外置，永远不进 EXE）。</summary>
    public static string FontDir {
        get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "assets", "fonts", "ttf"); }
    }
    public static bool Available { get { Ensure(); return files.Count > 0; } }
    public static int FileCount { get { Ensure(); return files.Count; } }
    public static string Summary { get { Ensure(); return summary; } }
    public static string Errors {
        get { Ensure(); return errors.Count == 0 ? "-" : string.Join(" | ", errors.ToArray()); }
    }
    public static PrivateFontCollection Collection { get { Ensure(); return pfc; } }

    /// <summary>幂等装载：扫描 *.ttf，每文件同时注册 GDI 私有字体与 GDI+ 私有集合。</summary>
    public static void Ensure() {
        if (loaded) return;
        lock (gate) {
            if (loaded) return;
            loaded = true;
            try {
                if (!Directory.Exists(FontDir)) {
                    summary = "missing dir: " + FontDir;
                    return;
                }
                string[] paths = Directory.GetFiles(FontDir, "*.ttf");
                Array.Sort(paths, StringComparer.OrdinalIgnoreCase);
                foreach (string path in paths) {
                    string name = Path.GetFileName(path);
                    try {
                        int n = AddFontResourceEx(path, FR_PRIVATE, IntPtr.Zero);
                        if (n <= 0) errors.Add(name + ": AddFontResourceEx=0");
                        else { registered.Add(path); files.Add(name); }
                    } catch (Exception ex) { errors.Add(name + ": GDI " + ex.GetType().Name); }
                    try { pfc.AddFontFile(path); }
                    catch (Exception ex) { errors.Add(name + ": GDI+ " + ex.GetType().Name); }
                }
                List<string> fams = new List<string>();
                foreach (FontFamily ff in pfc.Families) { try { fams.Add(ff.Name); } catch { } }
                summary = "dir=" + FontDir + " files=" + files.Count + " gdi=" + registered.Count +
                          " families=[" + string.Join(", ", fams.ToArray()) + "]";
                AppDomain.CurrentDomain.ProcessExit += delegate { Unload(); };
            } catch (Exception ex) {
                summary = "load failed: " + ex.GetType().Name + ": " + ex.Message;
            }
        }
    }

    /// <summary>进程退出时规范清理 GDI 私有字体（GDI+ 集合随进程回收）。</summary>
    public static void Unload() {
        lock (gate) {
            foreach (string path in registered) {
                try { RemoveFontResourceEx(path, FR_PRIVATE, IntPtr.Zero); } catch { }
            }
            registered.Clear();
        }
    }

    /// <summary>按精确家族名取 GDI+ FontFamily；无则 null（绝不静默拿替代家族）。</summary>
    public static FontFamily Resolve(string family) {
        Ensure();
        if (string.IsNullOrEmpty(family)) return null;
        try {
            foreach (FontFamily ff in pfc.Families) {
                string n;
                try { n = ff.Name; } catch { continue; }
                if (string.Equals(n, family, StringComparison.OrdinalIgnoreCase)) return ff;
            }
        } catch { }
        return null;
    }

    /// <summary>GDI 实际选中的字体面名（GetTextFace）。用于证明 TextRenderer 真的用了离线字体。</summary>
    public static string GdiFace(Font font) {
        if (font == null) return "-";
        IntPtr hdc = IntPtr.Zero, hfont = IntPtr.Zero, old = IntPtr.Zero;
        try {
            hdc = GetDC(IntPtr.Zero);
            if (hdc == IntPtr.Zero) return "no-dc";
            hfont = font.ToHfont();
            old = SelectObject(hdc, hfont);
            StringBuilder sb = new StringBuilder(128);
            int n = GetTextFace(hdc, sb.Capacity, sb);
            return n <= 0 ? "?" : sb.ToString();
        } catch (Exception ex) { return "ERR:" + ex.GetType().Name; }
        finally {
            if (hdc != IntPtr.Zero) {
                if (old != IntPtr.Zero) try { SelectObject(hdc, old); } catch { }
                if (hfont != IntPtr.Zero) try { DeleteObject(hfont); } catch { }
                ReleaseDC(IntPtr.Zero, hdc);
            }
        }
    }
}

public static class Endfield {
    // ===== 色板（暗色）=====
    public static readonly Color BgBase    = Color.FromArgb(16, 17, 16);    // 纸底
    public static readonly Color BgLayer1  = Color.FromArgb(24, 26, 24);    // 面板 / 气泡
    public static readonly Color BgLayer2  = Color.FromArgb(30, 32, 29);    // 沉底块
    public static readonly Color BgOverlay = Color.FromArgb(28, 30, 28);    // 浮层
    public static readonly Color Line1     = Color.FromArgb(52, 54, 51);    // 细线
    public static readonly Color Line2     = Color.FromArgb(74, 77, 73);    // 重线
    public static readonly Color Txt       = Color.FromArgb(245, 245, 240); // 正文
    public static readonly Color Txt2      = Color.FromArgb(137, 141, 137);// 次要文字
    // 强调色与墨色可切换（谷地黄 / 武陵青）
    public static Color Accent     = Color.FromArgb(255, 245, 0);  // 谷地黄（信号色，默认）
    public static Color AccentDeep = Color.FromArgb(232, 224, 0);  // 悬停 / 按下
    public static Color Ink        = Color.FromArgb(16, 17, 16);   // 强调底上的墨字
    public static int Radius = 0;                                  // 0=全直角（主题默认）；>0=圆角
    public static bool Wuling = false;                             // 当前配色是否为武陵青
    public static readonly Color Err       = Color.FromArgb(255, 107, 97); // 错误 / 较差
    public static readonly Color Ok        = Color.FromArgb(79, 191, 92);  // 成功 / 优秀
    public static readonly Color Warn      = Color.FromArgb(255, 183, 0);  // 警告
    public static readonly Color Watermark = Color.FromArgb(30, 32, 29);    // 底部 WARNO 水印（低对比装饰）

    // ===== 字体（第 8 轮：离线 .ttf 双通道；缺目录时静默回退原系统字体）=====
    /// <summary>优先使用私有字库家族；目录/家族/字重缺失时回退 fallback，绝不抛异常。</summary>
    public static Font MakeFont(string preferred, float size, FontStyle style, string fallback) {
        return MakeFont(preferred, size, style, fallback, GraphicsUnit.Point);
    }
    public static Font MakeFont(string preferred, float size, FontStyle style, string fallback, GraphicsUnit unit) {
        FontFamily ff = EndfieldFonts.Resolve(preferred);
        if (ff != null) {
            FontStyle use = style;
            try { if (!ff.IsStyleAvailable(use)) use = FontStyle.Regular; } catch { use = FontStyle.Regular; }
            try { return new Font(ff, size, use, unit); } catch { }
        }
        try { return new Font(fallback, size, style, unit); }
        catch {
            try { return new Font(FontFamily.GenericSansSerif, size, style, unit); }
            catch { return new Font(FontFamily.GenericSansSerif, size); }
        }
    }

    public static readonly Font FBase  = MakeFont("IBM Plex Sans SC", 9f, FontStyle.Regular, "Microsoft YaHei UI");
    public static readonly Font FBold  = MakeFont("IBM Plex Sans SC", 9f, FontStyle.Bold, "Microsoft YaHei UI");
    public static readonly Font FSmall = MakeFont("IBM Plex Sans SC", 8.25f, FontStyle.Regular, "Microsoft YaHei UI");
    public static readonly Font FTiny  = MakeFont("IBM Plex Sans SC", 7.5f, FontStyle.Bold, "Microsoft YaHei UI");
    public static readonly Font FTitle = MakeFont("IBM Plex Sans SC", 11f, FontStyle.Bold, "Microsoft YaHei UI");
    public static readonly Font FTitleBig = MakeFont("IBM Plex Sans SC", 13f, FontStyle.Bold, "Microsoft YaHei UI");   // 大项标题（机动/侦测与观瞄…）
    public static readonly Font FGroup = MakeFont("IBM Plex Sans SC", 10f, FontStyle.Bold, "Microsoft YaHei UI");      // 武器分组标题（伤害/射程…）
    public static readonly Font FName  = MakeFont("IBM Plex Sans SC", 17f, FontStyle.Bold, "Microsoft YaHei UI");
    public static readonly Font FBig   = MakeFont("IBM Plex Sans SC", 20f, FontStyle.Bold, "Microsoft YaHei UI");
    public static readonly Font FMono  = MakeFont("IBM Plex Mono", 9f, FontStyle.Regular, "Consolas");
    // 第 1 层（数据读取页）用的较大字体
    public static readonly Font FL1    = MakeFont("IBM Plex Sans SC", 10.5f, FontStyle.Regular, "Microsoft YaHei UI");
    public static readonly Font FL1B   = MakeFont("IBM Plex Sans SC", 10.5f, FontStyle.Bold, "Microsoft YaHei UI");
    public static readonly Font FL1T   = MakeFont("IBM Plex Sans SC", 9.5f, FontStyle.Regular, "Microsoft YaHei UI");
    public static readonly Font FTinyL = MakeFont("IBM Plex Sans SC", 9f, FontStyle.Bold, "Microsoft YaHei UI");   // 分组标题（大）
    public static readonly Font FMonoS = MakeFont("IBM Plex Mono", 8.25f, FontStyle.Regular, "Consolas");
    // 原生顶栏与网页 Archivo / IBM Plex Sans SC 风格统一：拉丁标签用近似的几何无衬线，中文用 Plex 粗体。
    public static readonly Font FTopLatin = MakeFont("Space Grotesk", 8.25f, FontStyle.Bold, "Segoe UI");
    public static readonly Font FTopLatinRegular = MakeFont("Space Grotesk", 8.25f, FontStyle.Regular, "Segoe UI");
    public static readonly Font FTopCjk = MakeFont("IBM Plex Sans SC", 8.25f, FontStyle.Bold, "Microsoft YaHei UI");
    public static readonly Font FTopCjkRegular = MakeFont("IBM Plex Sans SC", 8.25f, FontStyle.Regular, "Microsoft YaHei UI");
    public static readonly Font FTopMeta = MakeFont("IBM Plex Mono", 8.25f, FontStyle.Bold, "Consolas");
    public static readonly Font FTopIcon = MakeFont("Segoe UI Symbol", 10.5f, FontStyle.Regular, "Segoe UI");
    /// <summary>顶栏 WARNerd 品牌字（Space Grotesk Bold）。</summary>
    public static readonly Font FBrand = MakeFont("Space Grotesk", 13.5f, FontStyle.Bold, "Microsoft YaHei UI");


    /// <summary>背景：纯色纸底 + 底部 "W A R N O" 水印（终末地式装饰）；formOffset = 控件在窗体客户区中的位置</summary>
    public static void DrawBackdrop(Graphics g, int w, int h, Point formOffset) {
        var bmp = BackdropBitmap(w, h);           // [UIB] 性能：底色+水印已缓存成位图，不再每帧重排文字
        if (bmp == null) { g.Clear(BgBase); return; }
        g.DrawImageUnscaled(bmp, -formOffset.X, -formOffset.Y);
    }

    // ===== [UIB] 性能：把「底色 + 水印」缓存成一张位图 =====
    // 原来每张卡片铺底都要重画一遍整屏水印，且每次 new Font("Arial Black", …) + DrawString；
    // 一个详情页 5–6 张卡片、滚动时每帧都来一遍。现在只在「尺寸/配色变化」时重建一次。
    static Bitmap bgCache;
    static int bgCacheW, bgCacheH;
    static Color bgCacheAccent;
    static readonly object bgLock = new object();
    /// <summary>取（必要时重建）窗体客户区尺寸下的「底色 + 水印」位图；尺寸/配色变了才重建。</summary>
    public static Bitmap BackdropBitmap(int w, int h) {
        if (w <= 0 || h <= 0) return null;
        lock (bgLock) {
            if (bgCache != null && bgCacheW == w && bgCacheH == h && bgCacheAccent.ToArgb() == Accent.ToArgb())
                return bgCache;
            Bitmap old = bgCache;
            Bitmap bmp = null;
            try {
                bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (var g2 = Graphics.FromImage(bmp)) {
                    // 与详情面板 OnPaint 的文本渲染设置保持一致（水印以前是直接用面板的 Graphics 画的）
                    g2.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                    g2.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g2.Clear(BgBase);
                    DrawWatermarkDirect(g2, w, h, Point.Empty);
                }
            } catch { if (bmp != null) { bmp.Dispose(); bmp = null; } }
            bgCache = bmp; bgCacheW = w; bgCacheH = h; bgCacheAccent = Accent;
            if (old != null) try { old.Dispose(); } catch { }
            return bgCache;
        }
    }
    /// <summary>配色变了 → 位图作废（下次绘制重建）</summary>
    public static void InvalidateBackdrop() { lock (bgLock) { if (bgCache != null) { try { bgCache.Dispose(); } catch { } bgCache = null; } } }

    /// <summary>画面中央的 WARNO 水印：颜色取当前强调色 @20% 不透明，随配色切换自动变化</summary>
    public static void DrawWatermark(Graphics g, int formW, int formH, Point off) {
        var bmp = BackdropBitmap(formW, formH);
        if (bmp == null) return;
        g.DrawImageUnscaled(bmp, -off.X, -off.Y);   // 与原先「把水印画在窗体坐标原点」等价
    }
    /// <summary>实际的水印绘制（只在重建缓存位图时调用一次）</summary>
    static void DrawWatermarkDirect(Graphics g, int formW, int formH, Point off) {
        if (formW <= 40 || formH <= 40) return;
        const int ALPHA = 51;                       // 80% 透明度（即 20% 不透明度）
        float size = Math.Max(36f, Math.Min(formW * 0.145f, 200f));
        using (var f = MakeFont("Space Grotesk", size, FontStyle.Bold, "Arial Black", GraphicsUnit.Pixel))
        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        using (var b = new SolidBrush(Color.FromArgb(ALPHA, Accent.R, Accent.G, Accent.B))) {
            var rect = new RectangleF(-off.X, -off.Y, formW, formH);
            g.DrawString("WARNO", f, b, rect, sf);   // 一次性绘制：避免逐字定位在缩放时错位
        }
    }

    // ===== 线稿图片资源（白色线条 + 透明背景，运行时按当前强调色着色）=====



    /// <summary>诊断：验证「底色+水印」缓存位图确实画出了水印，并且与"直接画"逐像素相同。
    /// 与配色无关：把「只有底色」当参照，凡是与它不同的像素就是水印笔画。返回一行统计文本。</summary>
    public static string ProbeBackdrop(int w, int h) {
        try {
            using (var a = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
            using (var b = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
            using (var z = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb)) {
                using (var gz = Graphics.FromImage(z)) gz.Clear(BgBase);                 // 参照：纯底色
                InvalidateBackdrop();
                using (var ga = Graphics.FromImage(a)) { ga.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit; ga.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; DrawBackdrop(ga, w, h, Point.Empty); }
                using (var gb = Graphics.FromImage(b)) {
                    gb.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                    gb.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    gb.Clear(BgBase);
                    DrawWatermarkDirect(gb, w, h, Point.Empty);
                }
                int stroke = 0, diff = 0, maxDelta = 0;
                for (int y = 0; y < h; y += 2)
                    for (int x = 0; x < w; x += 2) {
                        Color ca = a.GetPixel(x, y), cb = b.GetPixel(x, y), cz = z.GetPixel(x, y);
                        if (ca.ToArgb() != cz.ToArgb()) {
                            stroke++;
                            int d = Math.Abs(ca.R - cz.R) + Math.Abs(ca.G - cz.G) + Math.Abs(ca.B - cz.B);
                            if (d > maxDelta) maxDelta = d;
                        }
                        if (ca.ToArgb() != cb.ToArgb()) diff++;
                    }
                return "backdrop " + w + "x" + h + " accent=" + Accent.R + "," + Accent.G + "," + Accent.B +
                       " watermarkPx=" + stroke + " maxDelta=" + maxDelta +
                       " cached=" + (stroke > 200 ? "ok" : "MISSING") + " diffVsDirect=" + diff;
            }
        } catch (Exception ex) { return "backdrop probe failed: " + ex.GetType().Name + ": " + ex.Message; }
    }

    // ===== 配色 / 圆角切换 =====
    /// <summary>切换强调色：false=谷地黄（默认），true=武陵青</summary>
    public static void SetPalette(bool wuling) {
        Wuling = wuling;
        if (wuling) { Accent = Color.FromArgb(20, 208, 208); AccentDeep = Color.FromArgb(16, 184, 184); }
        else        { Accent = Color.FromArgb(255, 245, 0);  AccentDeep = Color.FromArgb(232, 224, 0); }
        InvalidateBackdrop();                     // [UIB] 水印用了强调色 → 缓存位图作废
    }
    /// <summary>圆角开关（对应主题的 theme-endfield-round）</summary>
    public static void SetRound(bool round) { Radius = round ? 6 : 0; }

    // ===== 矩形绘制（自动遵循圆角设置）=====
    public static GraphicsPath RoundPath(Rectangle r, int rad) {
        var path = new GraphicsPath();
        int d = rad * 2;
        if (d > r.Width) d = r.Width;
        if (d > r.Height) d = r.Height;
        if (d <= 0) { path.AddRectangle(r); return path; }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
    public static GraphicsPath RoundPathF(RectangleF r, float rad) {
        var path = new GraphicsPath();
        float d = rad * 2f;
        if (d > r.Width) d = r.Width;
        if (d > r.Height) d = r.Height;
        if (d <= 0.01f) { path.AddRectangle(r); return path; }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
    public static void StrokeRect(Graphics g, Rectangle r, Color c) {
        var rr = new Rectangle(r.X, r.Y, Math.Max(1, r.Width - 1), Math.Max(1, r.Height - 1));
        if (Radius <= 0) { using (var p = new Pen(c)) g.DrawRectangle(p, rr.X, rr.Y, rr.Width, rr.Height); return; }
        using (var path = RoundPath(rr, Radius)) using (var p = new Pen(c)) g.DrawPath(p, path);
    }

    /// <summary>合成表面：窗体底色 + 水印 + 半透明卡片色（让水印从卡片下隐约透出）</summary>
    public static void FillSurface(Graphics g, Control c, Rectangle rect, Color baseColor, int alpha) {
        var st = g.Save();
        g.SetClip(rect, CombineMode.Replace);
        Form frm = c == null ? null : c.FindForm();
        bool done = false;
        if (frm != null && rect.Width > 0 && rect.Height > 0) {
            // [UIB] 性能：从缓存位图里贴「这张卡片在窗体坐标下的那一块」，
            // 等价于原先的「铺底色 + 平移后重画整屏水印 + 裁切」，但不用每次重排文字。
            Point off = c.PointToClient(c.PointToScreen(rect.Location));
            var bmp = BackdropBitmap(frm.ClientSize.Width, frm.ClientSize.Height);
            if (bmp != null) {
                try {
                    g.DrawImage(bmp, rect, off.X, off.Y, rect.Width, rect.Height, GraphicsUnit.Pixel);
                    done = true;
                } catch { done = false; }
            }
        }
        if (!done) using (var b = new SolidBrush(BgBase)) g.FillRectangle(b, rect);
        using (var b = new SolidBrush(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B)))
            g.FillRectangle(b, rect);
        g.Restore(st);
    }

    // ===== 控件样式 =====
    public static void StyleButton(Button b, bool primary) {
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderSize = 1;
        b.UseVisualStyleBackColor = false;
        if (primary) {
            b.BackColor = Accent;
            b.ForeColor = Ink;
            b.Font = FBold;
            b.FlatAppearance.BorderColor = Accent;
            b.FlatAppearance.MouseOverBackColor = AccentDeep;
            b.FlatAppearance.MouseDownBackColor = AccentDeep;
        } else {
            b.BackColor = BgLayer1;
            b.ForeColor = Txt;
            b.Font = FBase;
            b.FlatAppearance.BorderColor = Line2;
            b.FlatAppearance.MouseOverBackColor = BgLayer2;
            b.FlatAppearance.MouseDownBackColor = BgLayer2;
        }
    }
    static readonly ConditionalWeakTable<Control, object> RoundResizeHooks = new ConditionalWeakTable<Control, object>();
    static readonly object RoundHookMarker = new object();

    /// <summary>给系统控件套圆角裁剪（TextBox/ComboBox 等不支持圆角，用 Region 近似）</summary>
    public static void RoundControl(Control c) {
        if (c == null) return;
        try {
            if (Radius <= 0) {
                if (c.Region != null) {
                    Region old = c.Region;
                    c.Region = null;
                    old.Dispose();
                }
                return;
            }
            if (c.Width <= 0 || c.Height <= 0) return;
            using (var path = RoundPath(new Rectangle(0, 0, c.Width, c.Height), Radius)) {
                Region next = new Region(path);
                Region old = c.Region;
                c.Region = next;
                if (old != null) old.Dispose();
            }
            object marker;
            if (!RoundResizeHooks.TryGetValue(c, out marker)) {
                RoundResizeHooks.Add(c, RoundHookMarker);
                c.Resize += RoundControlOnResize;
            }
        } catch { }
    }

    static void RoundControlOnResize(object sender, EventArgs e) {
        Control c = sender as Control;
        if (c != null && !c.IsDisposed) RoundControl(c);
    }

    /// <summary>筛选 chip：未选中=线框；选中=强调底 + 墨字</summary>
    public static void StyleChip(Button b, bool on) {
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderSize = 1;
        b.UseVisualStyleBackColor = false;
        b.BackColor = on ? Accent : BgLayer1;
        b.ForeColor = on ? Ink : Txt;
        b.Font = on ? FBold : FSmall;
        b.FlatAppearance.BorderColor = on ? Accent : Line1;
        b.FlatAppearance.MouseOverBackColor = on ? AccentDeep : BgLayer2;
        b.FlatAppearance.MouseDownBackColor = on ? AccentDeep : BgLayer2;
    }

    /// <summary>透明容器：先画背景，再画半透明底 —— 让背景图在留白处隐约可见</summary>
    /// <summary>纸底面板：背景透明，让窗体绘制的水印透出；边框自绘</summary>
    public class SurfacePanel : Panel {
        public bool Bordered = true;
        public SurfacePanel() {
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;        // 透出窗体背景（纯色 + 水印）
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw, true);
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            if (Bordered) StrokeRect(e.Graphics, ClientRectangle, Line1);
        }
    }

    /// <summary>线框分组（替代系统 GroupBox：系统控件忽略主题底色，会留下白底）</summary>
    public class FieldSet : SurfacePanel {
        public string Title = "";
        public FieldSet() { Bordered = true; SetStyle(ControlStyles.SupportsTransparentBackColor, true); BackColor = Color.Transparent; }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            if (string.IsNullOrEmpty(Title)) return;
            var g = e.Graphics;
            Size ts = TextRenderer.MeasureText(g, Title, FTinyL);
            using (var b = new SolidBrush(BgBase)) g.FillRectangle(b, 12, 0, ts.Width + 12, ts.Height + 3);
            TextRenderer.DrawText(g, Title, FTinyL, new Point(18, 2), Txt, TextFormatFlags.NoPrefix);
        }
    }


    /// <summary>圆角输入框（系统 TextBox 不支持圆角边框，故外包一层自绘边框）</summary>
    public class InputBox : Panel {
        public TextBox Box;
        public InputBox() {
            BackColor = BgBase;
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw, true);
            Box = new TextBox { BorderStyle = BorderStyle.None, BackColor = BgBase, ForeColor = Txt, Left = 9, Top = 5 };
            Controls.Add(Box);
            Box.Resize += delegate { };
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            StrokeRect(e.Graphics, ClientRectangle, Line2);
        }
        protected override void OnResize(EventArgs e) {
            base.OnResize(e);
            if (Box != null) Box.Width = Math.Max(20, ClientSize.Width - 18);
        }
        /// <summary>转发到内部 TextBox，外部可像普通文本框一样读写</summary>
        public override string Text {
            get { return Box == null ? "" : Box.Text; }
            set { if (Box != null) Box.Text = value; }
        }
    }

    /// <summary>自绘按钮所在父表面的有效底色（供圆角外缘清边，避免脏像素）。</summary>
    public static Color ParentSurfaceColor(Control c) {
        Control p = c == null ? null : c.Parent;
        while (p != null) {
            Color bg = p.BackColor;
            if (bg.A == 255) return bg;
            p = p.Parent;
        }
        return BgBase;
    }

    /// <summary>抗锯齿闭合圆角底板：外缘先以父底色清边，1px 描边内缩 0.5px 保证完整落在控件内；Radius&lt;=0 时绘制锐利直角边框。</summary>
    public static void PaintButtonSurface(Graphics g, Rectangle client, Color parentBg, Color fill, Color border, bool focused, Color focusColor) {
        if (client.Width <= 0 || client.Height <= 0) return;
        GraphicsState state = g.Save();
        try {
            g.Clear(parentBg);
            if (Radius <= 0) {
                g.SmoothingMode = SmoothingMode.None;
                // 直角模式用整数像素对齐绘制锐利 1px 边框（Half/HighQuality 会把整数坐标整体偏移出控件）。
                g.PixelOffsetMode = PixelOffsetMode.None;
                using (SolidBrush b = new SolidBrush(fill)) g.FillRectangle(b, client);
                using (Pen p = new Pen(border, 1f)) g.DrawRectangle(p, client.X, client.Y, client.Width - 1, client.Height - 1);
                if (focused) {
                    using (Pen fp = new Pen(focusColor, 1f)) { fp.DashStyle = DashStyle.Dot; g.DrawRectangle(fp, client.X + 3, client.Y + 3, client.Width - 7, client.Height - 7); }
                }
                return;
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            RectangleF r = new RectangleF(client.X + 0.5f, client.Y + 0.5f, client.Width - 1f, client.Height - 1f);
            float rad = Math.Min((float)Radius, Math.Min(r.Width, r.Height) / 2f);
            using (GraphicsPath path = RoundPathF(r, rad)) {
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, path);
                using (Pen p = new Pen(border, 1f)) { p.LineJoin = LineJoin.Round; g.DrawPath(p, path); }
                if (focused) {
                    RectangleF fr = new RectangleF(client.X + 3f, client.Y + 3f, client.Width - 6f, client.Height - 6f);
                    using (GraphicsPath fp = RoundPathF(fr, Math.Max(1f, rad - 3f)))
                    using (Pen pen = new Pen(focusColor, 1f)) { pen.DashStyle = DashStyle.Dot; g.DrawPath(pen, fp); }
                }
            }
        }
        finally { g.Restore(state); }
    }

    public static void PaintButtonLabel(Graphics g, Rectangle client, string label, Font font, Color color) {
        if (string.IsNullOrEmpty(label) || font == null) return;
        // 窄按钮（如 30px 齿轮 ⚙）与短标签（CN/EN）使用完整客户区且不加 GDI 内边距、不做省略号截断，避免单字符被误判溢出成「⚙...」。
        bool compact = label.Length <= 2 || client.Width <= client.Height + 6;
        Rectangle tr = compact ? client : new Rectangle(client.X + 4, client.Y, Math.Max(1, client.Width - 8), client.Height);
        TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine;
        if (compact) flags |= TextFormatFlags.NoPadding;
        else flags |= TextFormatFlags.EndEllipsis;
        TextRenderer.DrawText(g, label, font, tr, color, flags);
    }

    /// <summary>顶栏原生按钮：GDI+ 自绘抗锯齿圆角/直角闭合边框，保留 normal / hover / pressed / disabled / focused 状态，不再使用 Region 硬裁剪。</summary>
    public class RoundButton : Button {
        public PaintEventHandler OverlayPaint;
        bool hot, down;
        public RoundButton() {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 1;
            UseVisualStyleBackColor = false;
            UseMnemonic = false;
            MouseEnter += delegate { hot = true; Invalidate(); };
            MouseLeave += delegate { hot = false; down = false; Invalidate(); };
            MouseDown += delegate { down = true; Invalidate(); };
            MouseUp += delegate { down = false; Invalidate(); };
            EnabledChanged += delegate { Invalidate(); };
            GotFocus += delegate { Invalidate(); };
            LostFocus += delegate { Invalidate(); };
        }
        protected override void OnPaint(PaintEventArgs e) {
            Graphics g = e.Graphics;
            Color parentBg = ParentSurfaceColor(this);
            bool armed = Enabled;
            Color fill, border, text;
            if (!armed) { fill = BgLayer1; border = Line1; text = Color.FromArgb(108, 112, 108); }
            else if (down) { fill = BgLayer2; border = Accent; text = Txt; }
            else if (hot) { fill = BgLayer2; border = Line2; text = Txt; }
            else { fill = BgLayer1; border = Line2; text = Txt; }
            PaintButtonSurface(g, ClientRectangle, parentBg, fill, border, Focused && armed, Accent);
            PaintButtonLabel(g, ClientRectangle, Text, Font, text);
            PaintEventHandler overlay = OverlayPaint;
            if (overlay != null) overlay(this, e);
        }
    }

    /// <summary>筛选 chip（含顶栏版本/CV/EN 与旧设置面板）：GDI+ 自绘圆角/直角边框；未选中=线框，悬停/按下/选中=强调底+墨字。</summary>
    public class ChipButton : Button {
        public bool On = false;
        bool hot = false, down = false;
        public ChipButton() {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 1;
            UseVisualStyleBackColor = false;
            UseMnemonic = false;          // chip 文本承载国家/栏位等数据，含 & 也不能被当助记符吃掉
            Font = FSmall;
            MouseEnter += delegate { hot = true; Apply(); };
            MouseLeave += delegate { hot = false; down = false; Apply(); };
            MouseDown += delegate { down = true; Invalidate(); };
            MouseUp += delegate { down = false; Invalidate(); };
            EnabledChanged += delegate { Invalidate(); };
            GotFocus += delegate { Invalidate(); };
            LostFocus += delegate { Invalidate(); };
            Apply();
        }
        public void SetOn(bool on) { On = on; Apply(); }
        public void Apply() {
            if (On || hot) {
                BackColor = Accent; ForeColor = Ink; FlatAppearance.BorderColor = Accent;
            } else {
                BackColor = BgLayer1; ForeColor = Txt; FlatAppearance.BorderColor = Line1;
            }
            FlatAppearance.MouseOverBackColor = Accent;
            FlatAppearance.MouseDownBackColor = AccentDeep;
            Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e) {
            Graphics g = e.Graphics;
            Color parentBg = ParentSurfaceColor(this);
            bool armed = Enabled;
            Color fill, border, text;
            if (!armed) { fill = BgLayer1; border = Line1; text = Color.FromArgb(108, 112, 108); }
            else if (down && (On || hot)) { fill = AccentDeep; border = AccentDeep; text = Ink; }
            else if (On || hot) { fill = Accent; border = Accent; text = Ink; }
            else { fill = BgLayer1; border = Line1; text = Txt; }
            PaintButtonSurface(g, ClientRectangle, parentBg, fill, border, Focused && armed, On || hot ? Ink : Accent);
            PaintButtonLabel(g, ClientRectangle, Text, Font, text);
        }
    }

    /// <summary>终末地风格 ListView：直角、纸墨底、悬停/选中为强调底 + 墨字</summary>
    public class TListView : ListView {
        public int hoverIndex = -1;
        public TListView() {
            OwnerDraw = true;
            View = View.Details;
            FullRowSelect = true;
            MultiSelect = false;                 // 单选：避免默认选中项残留导致取错
            HeaderStyle = ColumnHeaderStyle.Clickable;   // 表头可点击排序（unit-inspector.cs 里接 ColumnClick）
            BorderStyle = BorderStyle.None;
            BackColor = BgBase;
            ForeColor = Txt;
            Font = FBase;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        }
        protected override void OnDrawColumnHeader(DrawListViewColumnHeaderEventArgs e) {
            using (var b = new SolidBrush(BgLayer2)) e.Graphics.FillRectangle(b, e.Bounds);
            using (var p = new Pen(Line1)) e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            TextRenderer.DrawText(e.Graphics, e.Header.Text.ToUpperInvariant(), FTiny,   // [UIB] 性能：复用静态字体（原来每列每次 new Font）
                new Rectangle(e.Bounds.X + 4, e.Bounds.Y + (e.Bounds.Height - 14) / 2, e.Bounds.Width - 8, 16),
                Txt2, TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
        protected override void OnDrawItem(DrawListViewItemEventArgs e) {
            bool hot = e.ItemIndex == hoverIndex;
            bool sel = e.Item.Selected;
            Color bg = hot ? Accent : (sel ? Color.FromArgb(38, Accent.R, Accent.G, Accent.B) : (e.ItemIndex % 2 == 0 ? BgBase : BgLayer1));
            using (var b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);
            using (var p = new Pen(Line1)) e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            if (sel && !hot) using (var b = new SolidBrush(Accent)) e.Graphics.FillRectangle(b, e.Bounds.X, e.Bounds.Y, 3, e.Bounds.Height);
            e.DrawDefault = false;
        }
        protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e) {
            bool hot = e.ItemIndex == hoverIndex;
            Color fg;
            if (hot) fg = Ink;
            else if (e.ColumnIndex == 1) fg = Accent;
            else if (e.ColumnIndex == 0) fg = Txt;
            else fg = Txt2;
            var f = (e.ColumnIndex == 0 || e.ColumnIndex == 1) ? FBold : FSmall;
            var r = new Rectangle(e.Bounds.X + 4, e.Bounds.Y + (e.Bounds.Height - 15) / 2, e.Bounds.Width - 8, 16);
            // 表头一律左对齐（见 OnDrawColumnHeader），所以单元格也一律左对齐，
            // 这样「价格/国家/栏位」列的文字左边缘才能与表头文字左边缘齐平（原来非首列是 Right，看起来像居中/靠右）
            var flags = TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.Left;
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, f, r, fg, flags);
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            var it = GetItemAt(e.X, e.Y);
            int idx = it == null ? -1 : it.Index;
            if (idx != hoverIndex) { hoverIndex = idx; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) {
            base.OnMouseLeave(e);
            if (hoverIndex != -1) { hoverIndex = -1; Invalidate(); }
        }
    }
}
