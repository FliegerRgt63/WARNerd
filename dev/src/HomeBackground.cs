using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

/// <summary>主页背景配置、图片缓存和共用的裁剪/遮罩绘制。</summary>
public static class HomeBackgroundStore
{
    public const int DefaultOverlay = 75;
    public static string LastError;
    public static string FileName = "";
    public static int Overlay = DefaultOverlay;
    public static Image Image { get; private set; }
    static bool initialized;

    public static string BackgroundDir { get { return Path.Combine(Application.StartupPath, "background"); } }
    public static string ConfigPath { get { return Path.Combine(Application.StartupPath, @"data\home-background.json"); } }

    public static void Initialize()
    {
        if (initialized) return;
        initialized = true;
        Overlay = DefaultOverlay;
        LoadConfig();
        LoadCurrentImage();
    }

    public static void ReloadForTest()
    {
        Overlay = DefaultOverlay;
        LoadConfig();
        LoadCurrentImage();
    }

    static void LoadConfig()
    {
        FileName = "";
        Overlay = DefaultOverlay;
        try
        {
            if (!File.Exists(ConfigPath)) return;
            string text = File.ReadAllText(ConfigPath, Encoding.UTF8);
            JavaScriptSerializer ser = new JavaScriptSerializer();
            object root = ser.DeserializeObject(text);
            Dictionary<string, object> dict = root as Dictionary<string, object>;
            if (dict == null) { LastError = "配置不是 JSON 对象"; return; }
            object fileObj, overlayObj;
            if (!dict.TryGetValue("file", out fileObj) || !dict.TryGetValue("overlay", out overlayObj))
            {
                LastError = "配置缺少 file/overlay 字段";
                return;
            }
            string file = fileObj as string;
            if (file == null) { LastError = "配置 file 不是字符串"; return; }
            if (!(overlayObj is int)) { LastError = "配置 overlay 不是整数"; return; }
            int overlay = (int)overlayObj;
            if (overlay < 0 || overlay > 100) { LastError = "配置 overlay 越界"; return; }
            if (!string.IsNullOrEmpty(file) && Path.GetFileName(file) != file)
            {
                LastError = "配置 file 不是同级文件名";
                return;
            }
            FileName = file;
            Overlay = overlay;
        }
        catch (Exception ex)
        {
            FileName = "";
            Overlay = DefaultOverlay;
            LastError = "配置解析失败：" + ex.Message;
        }
    }

    static void LoadCurrentImage()
    {
        if (Image != null) { try { Image.Dispose(); } catch { } Image = null; }
        if (string.IsNullOrEmpty(FileName)) return;
        string path = Path.Combine(BackgroundDir, FileName);
        if (!File.Exists(path)) { FileName = ""; return; }
        try
        {
            Image img = LoadImage(path);
            if (img == null) { FileName = ""; return; }
            Image = img;
        }
        catch { FileName = ""; }
    }

    public static List<string> ListFiles()
    {
        var list = new List<string>();
        try
        {
            if (!Directory.Exists(BackgroundDir)) return list;
            foreach (string p in Directory.GetFiles(BackgroundDir))
            {
                string ext = Path.GetExtension(p).ToLowerInvariant();
                if (ext != ".png" && ext != ".jpg" && ext != ".jpeg") continue;
                list.Add(Path.GetFileName(p));
            }
            list.Sort(StringComparer.CurrentCultureIgnoreCase);
        }
        catch { LastError = "无法读取 background 目录"; }
        return list;
    }

    public static Image LoadImage(string path)
    {
        try
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (Image src = Image.FromStream(fs))
            {
                Bitmap b = new Bitmap(src.Width, src.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(b)) g.DrawImage(src, 0, 0, src.Width, src.Height);
                return b;
            }
        }
        catch (Exception ex) { LastError = "图片读取失败：" + ex.Message; return null; }
    }

    public static Image LoadThumb(string path, int w, int h)
    {
        try
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (Image src = Image.FromStream(fs))
            {
                Bitmap b = new Bitmap(Math.Max(1, w), Math.Max(1, h), System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    float scale = Math.Max((float)w / src.Width, (float)h / src.Height);
                    int sw = Math.Max(1, (int)(w / scale)), sh = Math.Max(1, (int)(h / scale));
                    int sx = (src.Width - sw) / 2, sy = (src.Height - sh) / 2;
                    g.DrawImage(src, new Rectangle(0, 0, w, h), sx, sy, sw, sh, GraphicsUnit.Pixel);
                }
                return b;
            }
        }
        catch { return null; }
    }

    public static bool Apply(string file, int overlay, out string error)
    {
        error = null;
        string clean = string.IsNullOrEmpty(file) ? null : Path.GetFileName(file);
        Image candidate = null;
        if (clean != null)
        {
            string path = Path.Combine(BackgroundDir, clean);
            if (!File.Exists(path)) { error = "图片不存在：" + clean; return false; }
            candidate = LoadImage(path);
            if (candidate == null) { error = LastError ?? "图片无法读取"; return false; }
        }

        Image old = Image;
        string oldFile = FileName;
        int oldOverlay = Overlay;
        Image = candidate;
        FileName = clean ?? "";
        Overlay = Clamp(overlay);
        try
        {
            SaveConfig();
        }
        catch (Exception ex)
        {
            Image = old; FileName = oldFile; Overlay = oldOverlay;
            if (candidate != null) candidate.Dispose();
            error = "保存主页背景配置失败：" + ex.Message;
            return false;
        }
        if (old != null) { try { old.Dispose(); } catch { } }
        return true;
    }

    public static void SetTransient(string file, int overlay)
    {
        string clean = string.IsNullOrEmpty(file) ? "" : Path.GetFileName(file);
        Image candidate = null;
        if (!string.IsNullOrEmpty(clean))
        {
            string path = Path.Combine(BackgroundDir, clean);
            if (File.Exists(path)) candidate = LoadImage(path);
        }
        if (Image != null) { try { Image.Dispose(); } catch { } }
        Image = candidate;
        FileName = candidate == null ? "" : clean;
        Overlay = Clamp(overlay);
    }

    static void SaveConfig()
    {
        string dir = Path.GetDirectoryName(ConfigPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
        string json = "{\"file\":\"" + Escape(FileName) + "\",\"overlay\":" + Clamp(Overlay) + "}";
        string tmp = ConfigPath + ".tmp-" + Guid.NewGuid().ToString("N");
        File.WriteAllText(tmp, json, new UTF8Encoding(false));
        if (File.Exists(ConfigPath)) File.Replace(tmp, ConfigPath, null, true);
        else File.Move(tmp, ConfigPath);
    }

    public static void DrawCurrent(Graphics g, Rectangle r) { Draw(g, r, Image, Overlay); }

    public static void Draw(Graphics g, Rectangle r, Image image, int overlay)
    {
        if (image == null) return;
        DrawCover(g, image, r);
        int a = Clamp(overlay) * 255 / 100;
        if (a > 0)
            using (SolidBrush b = new SolidBrush(Color.FromArgb(a, Endfield.BgBase.R, Endfield.BgBase.G, Endfield.BgBase.B)))
                g.FillRectangle(b, r);
    }

    public static void DrawCover(Graphics g, Image image, Rectangle dest)
    {
        if (image == null || dest.Width <= 0 || dest.Height <= 0) return;
        float scale = Math.Max((float)dest.Width / image.Width, (float)dest.Height / image.Height);
        float sw = dest.Width / scale, sh = dest.Height / scale;
        float sx = (image.Width - sw) / 2f, sy = (image.Height - sh) / 2f;
        g.DrawImage(image, dest, sx, sy, sw, sh, GraphicsUnit.Pixel);
    }

    static int Clamp(int v) { return v < 0 ? 0 : (v > 100 ? 100 : v); }
    static string Escape(string s)
    {
        return (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
    }
    static string Unescape(string s)
    {
        return (s ?? "").Replace("\\\"", "\"").Replace("\\\\", "\\");
    }
}

/// <summary>按当前主页内容区尺寸等比缩放预览；背景、默认水印、卡片布局和卡面共用主页实现。</summary>
public class HomePreview : Control
{
    Image image;
    Image[] tileImages;
    Size sceneSize = new Size(1280, 800);
    HomeLayout layout = HomeUiMode.Layout;
    int activeEntry;
    int overlay = HomeBackgroundStore.DefaultOverlay;

    public HomePreview()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        BackColor = Endfield.BgBase;
    }

    public Image PreviewImage
    {
        get { return image; }
        set { image = value; Invalidate(); }
    }

    public int Overlay
    {
        get { return overlay; }
        set { overlay = value < 0 ? 0 : (value > 100 ? 100 : value); Invalidate(); }
    }

    public Size SceneSize
    {
        get { return sceneSize; }
        set
        {
            if (value.Width < 80 || value.Height < 80) return;
            sceneSize = value;
            Invalidate();
        }
    }

    public Image[] TileImages
    {
        get { return tileImages; }
        set { tileImages = value; Invalidate(); }
    }

    public HomeLayout LayoutMode
    {
        get { return layout; }
        set { layout = value; Invalidate(); }
    }

    public int ActiveEntry
    {
        get { return activeEntry; }
        set { activeEntry = value; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Endfield.BgBase);
        Size scene = sceneSize;
        if (scene.Width < 80 || scene.Height < 80) scene = new Size(1280, 800);
        using (Bitmap b = new Bitmap(scene.Width, scene.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
        using (Graphics vg = Graphics.FromImage(b))
        {
            vg.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle bounds = new Rectangle(0, 0, scene.Width, scene.Height);
            HomePage.DrawScene(vg, bounds, image, overlay, layout, activeEntry, tileImages);

            float s = Math.Min((float)Width / scene.Width, (float)Height / scene.Height);
            int dw = Math.Max(1, (int)(scene.Width * s)), dh = Math.Max(1, (int)(scene.Height * s));
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(b, new Rectangle((Width - dw) / 2, (Height - dh) / 2, dw, dh));
        }
    }
}

/// <summary>主页背景选择窗口。Apply 才提交；取消/Esc/关闭丢弃本次调整。</summary>
public class HomeBackgroundForm : Form
{
    sealed class Choice
    {
        public string File;
        public string Label;
        public Image Thumb;
    }

    readonly ListBox list;
    readonly HomePreview preview;
    readonly TrackBar slider;
    readonly Label sliderLabel;
    readonly Label status;
    readonly Button apply;
    readonly Button cancel;
    readonly List<Choice> choices = new List<Choice>();
    readonly Image[] previewTiles = new Image[4];
    readonly bool ownPreviewTiles;
    Image previewImage;

    public HomeBackgroundForm() : this(null) { }

    public HomeBackgroundForm(HomePage source)
    {
        HomeBackgroundStore.Initialize();
        Size scene = new Size(1280, 800);
        if (source != null && source.ClientSize.Width >= 80 && source.ClientSize.Height >= 80) scene = source.ClientSize;
        for (int i = 0; i < 4; i++)
        {
            if (source != null) previewTiles[i] = source.TileImage(i);
            else
            {
                previewTiles[i] = HomePage.LoadTileImage(i);
                ownPreviewTiles = true;
            }
        }
        Text = "主页背景";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(980, 640);
        BackColor = Endfield.BgBase;
        ForeColor = Endfield.Txt;
        Font = Endfield.FBase;

        Label title = new Label();
        title.AutoSize = true;
        title.Text = "主页背景";
        title.Font = Endfield.FName;
        title.ForeColor = Endfield.Txt;
        title.BackColor = Endfield.BgBase;
        title.Location = new Point(24, 18);
        Controls.Add(title);

        Label hint = new Label();
        hint.AutoSize = true;
        hint.Text = "插画仅用于主页；取消、Esc 或关闭窗口不会保存本次调整。";
        hint.Font = Endfield.FSmall;
        hint.ForeColor = Endfield.Txt2;
        hint.BackColor = Endfield.BgBase;
        hint.Location = new Point(24, 56);
        Controls.Add(hint);

        list = new ListBox();
        list.DrawMode = DrawMode.OwnerDrawFixed;
        list.ItemHeight = 58;
        list.IntegralHeight = false;
        list.BorderStyle = BorderStyle.None;
        list.BackColor = Endfield.BgBase;
        list.ForeColor = Endfield.Txt;
        list.Location = new Point(24, 82);
        list.Size = new Size(292, 480);
        list.DrawItem += ListDrawItem;
        list.SelectedIndexChanged += delegate { SelectionChanged(); };
        Controls.Add(list);

        preview = new HomePreview();
        preview.Location = new Point(336, 82);
        preview.Size = new Size(620, 410);
        preview.SceneSize = scene;
        preview.TileImages = previewTiles;
        preview.LayoutMode = source != null ? source.LayoutMode : HomeUiMode.Layout;
        preview.ActiveEntry = source != null ? source.ActiveEntry : 0;
        Controls.Add(preview);

        sliderLabel = new Label();
        sliderLabel.AutoSize = true;
        sliderLabel.Text = "遮罩强度 75%";
        sliderLabel.Font = Endfield.FSmall;
        sliderLabel.ForeColor = Endfield.Txt;
        sliderLabel.BackColor = Endfield.BgBase;
        sliderLabel.Location = new Point(336, 506);
        Controls.Add(sliderLabel);

        slider = new TrackBar();
        slider.Minimum = 0;
        slider.Maximum = 100;
        slider.TickFrequency = 25;
        slider.SmallChange = 1;
        slider.LargeChange = 10;
        slider.AutoSize = false;
        slider.Location = new Point(448, 498);
        slider.Size = new Size(420, 30);
        slider.BackColor = Endfield.BgBase;
        slider.ValueChanged += delegate
        {
            preview.Overlay = slider.Value;
            sliderLabel.Text = "遮罩强度 " + slider.Value + "%";
        };
        Controls.Add(slider);

        status = new Label();
        status.AutoSize = false;
        status.Font = Endfield.FSmall;
        status.ForeColor = Endfield.Txt2;
        status.BackColor = Endfield.BgBase;
        status.Location = new Point(336, 534);
        status.Size = new Size(620, 42);
        Controls.Add(status);

        apply = MakeButton("应用", 92, delegate { ApplyChoice(); });
        cancel = MakeButton("取消", 92, delegate { DialogResult = DialogResult.Cancel; Close(); });
        apply.Location = new Point(ClientSize.Width - 24 - 92, ClientSize.Height - 46);
        cancel.Location = new Point(apply.Left - 104, apply.Top);
        Controls.Add(apply);
        Controls.Add(cancel);
        CancelButton = cancel;
        AcceptButton = apply;
#if DPI_CANDIDATE
        DialogDpi.Attach(this,new Control[]{list,preview},new Control[]{sliderLabel,slider,status,apply,cancel},list,58);
#endif

        LoadChoices();
    }

    Button MakeButton(string text, int w, EventHandler h)
    {
        Button b = new Button();
        b.Text = text;
        b.Width = w;
        b.Height = 30;
        b.UseMnemonic = false;
        b.Tag = text == "应用" ? "primary" : "normal";
        Endfield.StyleButton(b, text == "应用");
        b.Click += h;
        return b;
    }

    void LoadChoices()
    {
        Choice none = new Choice();
        none.File = "";
        none.Label = "无背景";
        choices.Add(none);
        List<string> files = HomeBackgroundStore.ListFiles();
        int ok = 0;
        foreach (string f in files)
        {
            string path = Path.Combine(HomeBackgroundStore.BackgroundDir, f);
            Image thumb = HomeBackgroundStore.LoadThumb(path, 72, 44);
            if (thumb == null) continue;
            Choice c = new Choice();
            c.File = f;
            c.Label = f;
            c.Thumb = thumb;
            choices.Add(c);
            ok++;
        }
        list.BeginUpdate();
        foreach (Choice c in choices) list.Items.Add(c);
        list.EndUpdate();
        int selected = 0;
        for (int i = 0; i < choices.Count; i++)
            if (choices[i].File == HomeBackgroundStore.FileName) { selected = i; break; }
        list.SelectedIndex = selected;
        slider.Value = HomeBackgroundStore.Overlay;
        sliderLabel.Text = "遮罩强度 " + slider.Value + "%";
        status.Text = ok == 0 ? "background 目录没有可读图片；仍可选择无背景。" : "选择图片后预览即时更新；绿色勾选后再应用。";
        SelectionChanged();
    }

    void SelectionChanged()
    {
        Choice c = list.SelectedItem as Choice;
        Image previous = previewImage;
        previewImage = c == null || string.IsNullOrEmpty(c.File)
            ? null
            : HomeBackgroundStore.LoadImage(Path.Combine(HomeBackgroundStore.BackgroundDir, c.File));
        preview.PreviewImage = previewImage;
        preview.Overlay = slider.Value;
        if (previous != null) previous.Dispose();

        if (c == null || string.IsNullOrEmpty(c.File))
        {
            if (c != null) status.Text = "无背景：返回默认主页底色与水印。";
            return;
        }
        status.Text = previewImage == null ? "图片无法读取：" + c.File : "预览：" + c.File;
    }

    void ListDrawItem(object sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= choices.Count) return;
        Choice c = choices[e.Index];
        bool sel = (e.State & DrawItemState.Selected) != 0;
        using (SolidBrush b = new SolidBrush(sel ? Endfield.BgLayer2 : Endfield.BgBase)) e.Graphics.FillRectangle(b, e.Bounds);
        if (sel) using (SolidBrush b = new SolidBrush(Endfield.Accent)) e.Graphics.FillRectangle(b, e.Bounds.X, e.Bounds.Y, 3, e.Bounds.Height);
        int scaleHeight=e.Bounds.Height;
        Rectangle nr = new Rectangle(e.Bounds.X + 10*scaleHeight/58, e.Bounds.Y + 7*scaleHeight/58, 72*scaleHeight/58, 44*scaleHeight/58);
        if (c.Thumb != null) e.Graphics.DrawImage(c.Thumb, nr);
        else
        {
            using (SolidBrush b = new SolidBrush(Endfield.BgLayer1)) e.Graphics.FillRectangle(b, nr);
            Endfield.StrokeRect(e.Graphics, nr, Endfield.Line1);
            TextRenderer.DrawText(e.Graphics, "无", Endfield.FTiny, nr, Endfield.Txt2,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        TextRenderer.DrawText(e.Graphics, c.Label, Endfield.FSmall,
            new Rectangle(nr.Right+10,e.Bounds.Y,Math.Max(1,e.Bounds.Right-nr.Right-16),e.Bounds.Height),
            sel ? Endfield.Txt : Endfield.Txt2, TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }

    public void DebugSelectFile(string file)
    {
        for (int i = 0; i < choices.Count; i++)
            if (choices[i].File == file) { list.SelectedIndex = i; break; }
        slider.Value = 75;
        SelectionChanged();
    }

    public void DebugSetOverlay(int value)
    {
        slider.Value = value < 0 ? 0 : (value > 100 ? 100 : value);
    }

    void ApplyChoice()
    {
        Choice c = list.SelectedItem as Choice;
        string file = c == null ? "" : c.File;
        string err;
        if (!HomeBackgroundStore.Apply(file, slider.Value, out err))
        {
            MessageBox.Show(this, err ?? "应用失败", "主页背景", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override void Dispose(bool disposing)
    {
        // The list can still draw after FormClosed. Keep its images until child controls are disposed.
        base.Dispose(disposing);
        if (!disposing) return;

        if (previewImage != null)
        {
            previewImage.Dispose();
            previewImage = null;
        }
        foreach (Choice c in choices)
            if (c.Thumb != null) c.Thumb.Dispose();
        choices.Clear();
        if (ownPreviewTiles)
            foreach (Image image in previewTiles)
                if (image != null) image.Dispose();
        Array.Clear(previewTiles, 0, previewTiles.Length);
    }
}
