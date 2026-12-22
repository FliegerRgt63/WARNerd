using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

/// <summary>版本管理：左侧快照清单、右侧档案与操作。BRIEFING 的档案风延伸到二级页。</summary>
public class VersionPage : Page
{
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    static extern int SetWindowTheme(IntPtr hWnd, string subAppName, string subIdList);

    static Color SheetInk { get { return Endfield.Wuling ? Color.FromArgb(234, 239, 232) : Color.FromArgb(42, 36, 25); } }
    static Color SheetMuted { get { return Endfield.Wuling ? Color.FromArgb(172, 192, 185) : Color.FromArgb(88, 77, 57); } }
    static Color SheetRule { get { return Color.FromArgb(85, SheetMuted); } }
    static readonly Font StampFont = Endfield.MakeFont("Share Tech Mono", 8f, FontStyle.Bold, "Bahnschrift");
    static readonly Font TitleFont = Endfield.MakeFont("IBM Plex Sans SC", 18f, FontStyle.Bold, "Microsoft YaHei UI");
    static readonly Font SubFont = Endfield.MakeFont("IBM Plex Sans SC", 9.5f, FontStyle.Regular, "Microsoft YaHei UI");

    readonly AppForm app;
    readonly VersionListView list;
    Button btnImport, btnGrab, btnRefresh;
    VersionActionButton btnSet, btnDelete, btnCompare;
    readonly BackgroundWorker worker;
    readonly ToolTip tip;
    readonly ImageList rowImages;
    readonly Dictionary<string, SnapshotStore.SourceRec> sources = new Dictionary<string, SnapshotStore.SourceRec>();
    string footer = "";
    string selectedName = "";
    string selectedPath = "";
    Rectangle rightRect;
    Rectangle pathRect;
    int titleY, subY, toolbarY, listTop;
    bool shortArchive = false;
    bool busy;
    bool updating;
    bool columnLayoutPending;

    public VersionPage(AppForm a) : base("版本管理")
    {
        app = a;
        tip = new ToolTip();
        tip.AutoPopDelay = 12000;
        tip.InitialDelay = 450;
        tip.ReshowDelay = 100;

        list = new VersionListView();
        list.Columns.Add("版本", 210);
        list.Columns.Add("来源", 180);
        list.Columns.Add("大小", 84);
        list.Columns.Add("修改时间", 160);
        list.HideSelection = false;
        list.DoubleClick += delegate { UpdateSelection(); };
        list.SelectedIndexChanged += delegate { if (!updating) UpdateSelection(); };
        list.ClientSizeChanged += delegate { RequestColumnLayout(); };
        rowImages = new ImageList();
        rowImages.ImageSize = new Size(1, 36);
        rowImages.ColorDepth = ColorDepth.Depth32Bit;
        Bitmap rowBitmap = new Bitmap(1, 36);
        rowImages.Images.Add(rowBitmap);
        list.SmallImageList = rowImages;
        list.HandleCreated += delegate
        {
            try { SetWindowTheme(list.Handle, "DarkMode_Explorer", null); } catch { }
            RequestColumnLayout();
        };
        Controls.Add(list);

        btnImport = Mbtn("导入目录…", 100, delegate { ImportDir(); });
        btnGrab = Pbtn("⚡ 抓取 base.zip", 130, delegate { GrabZip(); });
        btnRefresh = Mbtn("刷新", 70, delegate { Reload(); });
        btnSet = new VersionActionButton();
        btnSet.Primary = true;
        btnSet.Text = "设为当前";
        btnSet.Click += delegate { SetCurrent(); };
        Controls.Add(btnSet);
        btnCompare = new VersionActionButton();
        btnCompare.Text = "对比改动";
        btnCompare.Enabled = false;
        btnCompare.Click += delegate { CompareSelected(); };
        Controls.Add(btnCompare);
        btnDelete = new VersionActionButton();
        btnDelete.Danger = true;
        btnDelete.Text = "删除快照";
        btnDelete.Click += delegate { DeleteSelected(); };
        Controls.Add(btnDelete);

        worker = new BackgroundWorker();
        worker.DoWork += delegate(object s, DoWorkEventArgs e)
        {
            string[] arg = (string[])e.Argument;
            if (arg[0] == "dir") e.Result = SnapshotStore.ImportDir(arg[1]);
            else e.Result = SnapshotStore.ImportZip(arg[1], null);
        };
        worker.RunWorkerCompleted += delegate(object s, RunWorkerCompletedEventArgs e)
        {
            busy = false;
            UseWaitCursor = false;
            SetBusy(false);
            if (e.Error != null)
            {
                footer = L("导入失败：", "Import failed: ") + e.Error.Message;
                app.Toast(footer);
                Invalidate();
                return;
            }
            SnapshotImportResult r = e.Result as SnapshotImportResult;
            if (r == null || r.Error != null)
            {
                string msg = r == null ? L("未知错误", "Unknown error") : r.Error;
                footer = L("导入失败：", "Import failed: ") + msg;
                app.Toast(footer);
                Invalidate();
                return;
            }
            Reload();
            SelectName(r.Name);
            string deckNote = !string.IsNullOrEmpty(r.DeckDataStatus) && r.DeckDataStatus.StartsWith("incomplete", StringComparison.OrdinalIgnoreCase)
                ? L("；组卡数据不完整（", "; deck data incomplete (") + r.DeckDataStatus + "）"
                : "";
            app.Toast(L("已导入 ", "Imported ") + r.Name + L("（", " (") + r.Units + L(" 单位）", " units)") + deckNote);
        };
    }

    bool En { get { return AppState.DetailEnglish; } }
    string L(string zh, string en) { return En ? en : zh; }

    public override Control PreferredFocus
    {
        get { return list; }
    }

    public void RefreshLanguage()
    {
        btnImport.Text = L("导入目录…", "Import folder…");
        btnGrab.Text = L("⚡ 抓取 base.zip", "⚡ Grab base.zip");
        btnRefresh.Text = L("刷新", "Refresh");
        btnSet.Text = IsSelectedActive() ? L("已是当前版本", "Already active") : L("设为当前", "Set as active");
        btnCompare.Text = L("对比改动", "Compare");
        btnDelete.Text = L("删除快照", "Delete");
        if (list.Columns.Count >= 4)
        {
            list.Columns[0].Text = L("版本", "VERSION");
            list.Columns[1].Text = L("来源", "SOURCE");
            list.Columns[2].Text = L("大小", "SIZE");
            list.Columns[3].Text = L("修改时间", "MODIFIED");
        }
        list.ActiveText = L("当前", "ACTIVE");
        foreach (ListViewItem row in list.Items)
            if (row.SubItems.Count > 1) row.SubItems[1].Text = SourceLabel(GetSource(row.Text));
        LayoutPage();
        footer = L("快照目录：", "Snapshot directory: ") + SnapshotStore.CacheDir + L(" ｜ 共 ", " | ") + list.Items.Count + L(" 份", " snapshots");
        UpdateActionButtons();
        Invalidate();
    }

    void SetBusy(bool on)
    {
        busy = on;
        list.Enabled = !on;
        btnImport.Enabled = !on;
        btnGrab.Enabled = !on;
        btnRefresh.Enabled = !on;
        UpdateActionButtons();
        Invalidate();
    }

    bool HasSnapshot(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        foreach (ListViewItem it in list.Items)
            if (string.Equals(Convert.ToString(it.Tag), name, StringComparison.Ordinal)) return true;
        return false;
    }

    void UpdateActionButtons()
    {
        bool has = !string.IsNullOrEmpty(selectedName);
        bool active = has && selectedName == AppState.CurrentVersion;
        bool canSet = !busy && has && !active;
        bool canDelete = !busy && has && !active;
        bool canCompare = !busy && has && !active && HasSnapshot(AppState.CurrentVersion);
        btnSet.Enabled = canSet;
        btnDelete.Enabled = canDelete;
        btnCompare.Enabled = canCompare;
        btnSet.TabStop = canSet;
        btnDelete.TabStop = canDelete;
        btnCompare.TabStop = canCompare;
        btnSet.Text = active ? L("已是当前版本", "Already active") : L("设为当前", "Set as active");
        btnCompare.Text = L("对比改动", "Compare");
        btnDelete.Text = L("删除快照", "Delete");
        btnSet.Invalidate();
        btnDelete.Invalidate();
        btnCompare.Invalidate();
    }

    public void Reload()
    {
        string keep = selectedName;
        updating = true;
        list.Items.Clear();
        sources.Clear();
        try
        {
            foreach (KeyValuePair<string, SnapshotStore.SourceRec> kv in SnapshotStore.LoadSources()) sources[kv.Key] = kv.Value;
        }
        catch { }

        if (!Directory.Exists(SnapshotStore.CacheDir))
        {
            footer = L("未找到快照目录：", "Snapshot directory not found: ") + SnapshotStore.CacheDir;
            selectedName = "";
            selectedPath = "";
            AppState.CacheCount = 0;
            app.RefreshMeta();
            updating = false;
            UpdateSelection();
            RequestColumnLayout();
            return;
        }

        string[] files = Directory.GetFiles(SnapshotStore.CacheDir, "*.json");
        Array.Sort(files, delegate(string a, string b)
        {
            return File.GetLastWriteTime(b).CompareTo(File.GetLastWriteTime(a));
        });
        foreach (string f in files)
        {
            string name = Path.GetFileNameWithoutExtension(f);
            if (name.StartsWith("_")) continue;
            ListViewItem it = new ListViewItem(name);
            it.ImageIndex = 0;
            SnapshotStore.SourceRec rec;
            sources.TryGetValue(name, out rec);
            it.SubItems.Add(SourceLabel(rec));
            it.SubItems.Add((new FileInfo(f).Length / 1024.0 / 1024.0).ToString("0.0") + " MB");
            it.SubItems.Add(File.GetLastWriteTime(f).ToString("yyyy-MM-dd HH:mm"));
            it.Tag = name;
            list.Items.Add(it);
        }

        AppState.CacheCount = list.Items.Count;
        list.ActiveId = AppState.CurrentVersion;
        list.ActiveText = L("当前", "ACTIVE");
        string pick = "";
        if (!string.IsNullOrEmpty(keep)) pick = keep;
        if (pick == "" && !string.IsNullOrEmpty(AppState.CurrentVersion)) pick = AppState.CurrentVersion;
        if (pick == "" && list.Items.Count > 0) pick = (string)list.Items[0].Tag;
        updating = false;
        SelectName(pick);
        footer = L("快照目录：", "Snapshot directory: ") + SnapshotStore.CacheDir + L(" ｜ 共 ", " | ") + list.Items.Count + L(" 份", " snapshots");
        RequestColumnLayout();
        app.RefreshMeta();
        Invalidate();
    }

    string SourceLabel(SnapshotStore.SourceRec rec)
    {
        if (rec == null || string.IsNullOrEmpty(rec.Src)) return L("旧缓存", "Legacy cache");
        if (rec.Src == "zip") return L("抓取", "ZIP");
        if (rec.Src == "dir")
        {
            string d = string.IsNullOrEmpty(rec.Dir) ? "" : Path.GetFileName(rec.Dir);
            return L("目录", "FOLDER") + (string.IsNullOrEmpty(d) ? "" : " / " + d);
        }
        return L("旧缓存", "Legacy cache");
    }

    void SelectName(string name)
    {
        updating = true;
        ListViewItem found = null;
        foreach (ListViewItem it in list.Items)
            if ((string)it.Tag == name) { found = it; break; }
        if (found != null)
        {
            found.Selected = true;
            found.Focused = true;
            found.EnsureVisible();
            selectedName = name;
        }
        else
        {
            selectedName = "";
        }
        updating = false;
        UpdateSelection();
    }

    void UpdateSelection()
    {
        if (!updating && list.SelectedItems.Count > 0)
        {
            selectedName = (string)list.SelectedItems[0].Tag;
            list.SelectedItems[0].EnsureVisible();
        }
        else if (list.SelectedItems.Count == 0 && !updating)
            selectedName = "";

        selectedPath = string.IsNullOrEmpty(selectedName) ? "" : Path.Combine(SnapshotStore.CacheDir, selectedName + ".json");
        pathRect = Rectangle.Empty;
        if (!string.IsNullOrEmpty(selectedPath)) tip.SetToolTip(this, selectedPath);
        else tip.SetToolTip(this, "");
        UpdateActionButtons();
        list.Invalidate();
        Invalidate();
    }

    void SetCurrent()
    {
        if (busy || string.IsNullOrEmpty(selectedName)) return;
        if (selectedName == AppState.CurrentVersion) { UpdateActionButtons(); return; }
        if (!app.SetVersion(selectedName)) { UpdateSelection(); return; }
        Reload();
    }

    void CompareSelected()
    {
        if (busy || string.IsNullOrEmpty(selectedName))
        {
            app.Toast(L("请先选择一份快照。", "Select a snapshot first."));
            return;
        }
        if (selectedName == AppState.CurrentVersion)
        {
            app.Toast(L("请选择其他快照以与当前版本对比。", "Select another snapshot to compare with the active version."));
            return;
        }
        if (string.IsNullOrEmpty(AppState.CurrentVersion) || !HasSnapshot(AppState.CurrentVersion))
        {
            app.Toast(L("当前激活版本不可用，请先设为当前版本。", "Active snapshot is unavailable."));
            return;
        }
        if (!app.ShowPatchCompare(selectedName, AppState.CurrentVersion))
            app.Toast(L("无法打开版本改动对比，请刷新快照列表后重试。", "Unable to open Patch Notes comparison."));
    }

    void DeleteSelected()
    {
        if (busy || string.IsNullOrEmpty(selectedName))
        {
            app.Toast(L("请先选择一份快照。", "Select a snapshot first."));
            return;
        }
        if (selectedName == AppState.CurrentVersion)
        {
            app.Toast(L("当前激活版本不能删除，请先切换到其他版本。", "The active snapshot cannot be deleted. Switch first."));
            return;
        }
        string name = selectedName;
        if (MessageBox.Show(this, L("删除快照 \"", "Delete snapshot \"") + name + L("\"？\n只删除 WARNerd\\cache 下的快照，不动旧项目。", "\"?\nOnly the WARNerd\\cache copy is removed."),
            L("删除快照", "Delete snapshot"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        if (!SnapshotStore.Delete(name))
        {
            footer = L("删除失败：", "Delete failed: ") + (SnapshotStore.LastError ?? L("未知错误", "Unknown error"));
            app.Toast(footer);
            Invalidate();
            return;
        }
        Reload();
        app.Toast(L("已删除快照：", "Deleted snapshot: ") + name);
    }

    void StartImport(string kind, string path)
    {
        if (busy) { app.Toast(L("正在导入，请稍候。", "Import in progress.")); return; }
        busy = true;
        UseWaitCursor = true;
        SetBusy(true);
        footer = kind == "zip" ? L("正在读取 base.zip 并写快照…", "Reading base.zip and writing snapshot…")
            : L("正在解析版本目录并写快照…", "Reading version folder and writing snapshot…");
        Invalidate();
        worker.RunWorkerAsync(new string[] { kind, path });
    }

    void ImportDir()
    {
        using (FolderBrowserDialog f = new FolderBrowserDialog())
        {
            f.Description = L("选择 WARNO 版本目录（包含 GameData、base 子目录或 base.zip）", "Select a WARNO version folder (GameData, base\\, or base.zip)");
            f.SelectedPath = SnapshotStore.ResolveModsRoot(Application.StartupPath);
            if (f.ShowDialog(this) != DialogResult.OK) return;
            SnapshotStore.RememberModsRoot(f.SelectedPath);
            StartImport("dir", f.SelectedPath);
        }
    }

    void GrabZip()
    {
        using (OpenFileDialog f = new OpenFileDialog())
        {
            f.Title = L("选择 ModData\\base.zip", "Select ModData\\base.zip");
            f.Filter = "base.zip|base.zip|ZIP|*.zip|" + L("所有文件", "All files") + "|*.*";
            string modsRoot = SnapshotStore.ResolveModsRoot(Application.StartupPath);
            string modData = Path.Combine(modsRoot, "ModData");
            f.InitialDirectory = Directory.Exists(modData) ? modData : modsRoot;
            f.FileName = "base.zip";
            if (f.ShowDialog(this) != DialogResult.OK) return;
            SnapshotStore.RememberModsRoot(Path.GetDirectoryName(f.FileName));
            StartImport("zip", f.FileName);
        }
    }

    bool IsSelectedActive() { return !string.IsNullOrEmpty(selectedName) && selectedName == AppState.CurrentVersion; }

    public string DebugSelect(string name) { SelectName(name); return DebugState(); }
    int ActualRowHeight()
    {
        if (list.Items.Count == 0) return rowImages.ImageSize.Height;
        try { return list.GetItemRect(0).Height; } catch { return rowImages.ImageSize.Height; }
    }
    public string DebugMetrics()
    {
        int listBottom = list.Top + list.Height;
        return "rightW=" + rightRect.Width + " topDiff=" + (rightRect.Top - list.Top) +
            " bottomDiff=" + (rightRect.Bottom - listBottom) +
            " rowH=" + rowImages.ImageSize.Height + " actualRowH=" + ActualRowHeight() +
            " titlePt=" + TitleFont.SizeInPoints.ToString("0.#") + " subPt=" + SubFont.SizeInPoints.ToString("0.#") +
            " listW=" + list.ClientSize.Width + " listH=" + list.Height +
            " cols=" + list.Columns[0].Width + "/" + list.Columns[1].Width + "/" + list.Columns[2].Width + "/" + list.Columns[3].Width +
            " hdr=" + list.Columns[0].Text + "/" + list.Columns[1].Text;
    }
    public string DebugSetCurrent(string name) { SelectName(name); SetCurrent(); return DebugState(); }
    public bool DebugCompareSelected() { CompareSelected(); return app.CurrentPageForTest == app.PatchPageForTest; }
    public string DebugTryDeleteActive()
    {
        string before = AppState.CurrentVersion;
        DeleteSelected();
        return "before=" + before + " after=" + AppState.CurrentVersion + " " + DebugState();
    }
    public string DebugState()
    {
        return "selected=" + selectedName + " active=" + AppState.CurrentVersion +
            " hint=" + (IsSelectedActive() ? "active" : (string.IsNullOrEmpty(selectedName) ? "empty" : "archived")) +
            " items=" + list.Items.Count + " buttons=" + btnSet.Enabled + "/" + btnDelete.Enabled + "/" + btnCompare.Enabled;
    }
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutPage();
    }

    void LayoutPage()
    {
        if (list == null) return;
        int w = ClientSize.Width;
        int pad = 28, gap = 18;
        int titleH = TextRenderer.MeasureText("SNAPSHOT ARCHIVE", TitleFont).Height;
        string sub = L("快照写在 WARNerd\\cache；导入版本目录或 base.zip 不会修改旧项目。", "Snapshots live in WARNerd\\cache; imported folders and base.zip never modify the old project.");
        int subH = TextRenderer.MeasureText(sub, SubFont).Height;
        titleY = 12;
        subY = titleY + titleH - 4;
        toolbarY = subY + subH + 16;
        int buttonHeight = Math.Max(30, TextRenderer.MeasureText("Ag国", btnImport.Font).Height + 12);
        listTop = toolbarY + buttonHeight + 12;
#if DPI_CANDIDATE
        int tinyH = TextRenderer.MeasureText("Ag", Endfield.FTiny).Height;
        int smallH = TextRenderer.MeasureText("Ag", Endfield.FSmall).Height;
        int tabH = Math.Max(24, tinyH + 8);
        int statusH = Math.Max(20, tinyH + 6);
        int nameH = TextRenderer.MeasureText("20261209v1_Stable", Endfield.FName).Height + 4;
        int fieldStep = Math.Max(30, smallH + 8) + 10;
        int pathH = Math.Max(38, Endfield.FMono.Height + 12);
        int btnGapY = Math.Max(26, tinyH + 6);
        int regularArchiveMinH = Math.Max(454, tabH + 14 + statusH + 14 + nameH + 6 + fieldStep * 3 + 4 + (tinyH + 3) + pathH + buttonHeight * 2 + btnGapY + 26);
        shortArchive = ClientSize.Height < listTop + 48 + regularArchiveMinH;
        if (shortArchive) {
            titleY = 2;
            subY = titleY + titleH - 4;
            toolbarY = subY + subH + 2;
            listTop = toolbarY + buttonHeight + 6;
        }
#endif

        int rightW = (w - pad * 2 - gap) / 3;
        if (rightW < 340) rightW = 340;
        int leftW = Math.Max(420, w - pad * 2 - rightW - gap);
        int rightX = pad + leftW + gap;
        int bottom = ClientSize.Height - (shortArchive ? Math.Max(28,Endfield.FSmall.Height+6) : 48);
        list.SetBounds(pad, listTop, leftW, Math.Max(140, bottom - listTop));
        rightRect = new Rectangle(rightX, listTop, rightW, Math.Max(220, bottom - listTop));

        int bw = Math.Max(160, rightW - 32);
        int bx = rightX + 16;
        int rowH = buttonHeight, btnGap = 8;
        int secondY = rightRect.Bottom - (shortArchive ? 6 : 14) - rowH;
        int half = (bw - btnGap) / 2;
        btnCompare.SetBounds(bx, secondY, half, rowH);
        btnDelete.SetBounds(bx + half + btnGap, secondY, half, rowH);
        btnSet.SetBounds(bx, secondY - rowH - Math.Max(26, Endfield.FTiny.Height + 6), bw, rowH);

        int buttonX = pad;
        foreach (Button button in new Button[] { btnImport, btnGrab, btnRefresh })
        {
            int width = TextRenderer.MeasureText(button.Text, button.Font).Width + 26;
            button.SetBounds(buttonX, toolbarY, width, buttonHeight);
            buttonX += width + 8;
        }

        RequestColumnLayout();
        Invalidate();
    }

    // Native ListView finishes updating its scroll range after the resize notification.
    // Coalesce item and size changes, then fit columns using the settled client width.
    void RequestColumnLayout()
    {
        if (columnLayoutPending || !list.IsHandleCreated || list.IsDisposed || list.Disposing) return;
        columnLayoutPending = true;
        list.BeginInvoke((MethodInvoker)delegate
        {
            columnLayoutPending = false;
            if (list.IsDisposed || !list.IsHandleCreated) return;
            int width = list.ClientSize.Width;
            if (width <= 0) return;
            int version = width * 33 / 100;
            int source = width * 27 / 100;
            int size = width * 13 / 100;
            int[] widths = { version, source, size, width - version - source - size };
            for (int i = 0; i < widths.Length; i++)
                if (list.Columns[i].Width != widths[i]) list.Columns[i].Width = widths[i];
        });
    }

    protected override void Draw(Graphics g, Rectangle r)
    {
        bool en = En;
        if (HomeBackgroundStore.Image != null) HomeBackgroundStore.Draw(g, r, HomeBackgroundStore.Image, 85);
        else Endfield.DrawBackdrop(g, r.Width, r.Height, Point.Empty);

        DrawMapOverlay(g, r);
        Wf.T(g, "SNAPSHOT ARCHIVE", TitleFont, Endfield.Accent, 28, titleY);
        Wf.T(g, en ? "Snapshots live in WARNerd\\cache; imported folders and base.zip never modify the old project."
            : "快照写在 WARNerd\\cache；导入版本目录或 base.zip 不会修改旧项目。",
            SubFont, Endfield.Txt2, 28, subY);

        DrawDossier(g);
        Wf.T(g, footer, Endfield.FSmall, Endfield.Txt2,
            new Rectangle(28, list.Bottom+1, ClientSize.Width - 56, Math.Max(1,ClientSize.Height-list.Bottom-2)),
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }

    static void DrawMapOverlay(Graphics g, Rectangle bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        GraphicsState state = g.Save();
        try
        {
            g.ScaleTransform(bounds.Width / 1280f, bounds.Height / 720f);
            Color mapInk = Endfield.Wuling ? Color.FromArgb(156, 196, 188) : Color.FromArgb(222, 211, 176);
            using (Pen grid = new Pen(Color.FromArgb(17, mapInk)))
            {
                for (int x = 0; x < 1280; x += 80) g.DrawLine(grid, x, 0, x, 720);
                for (int y = 0; y < 720; y += 80) g.DrawLine(grid, 0, y, 1280, y);
            }
            using (Pen contour = new Pen(Color.FromArgb(28, mapInk)))
            {
                g.DrawBezier(contour, -40, 72, 270, 10, 500, 148, 780, 82);
                g.DrawBezier(contour, 780, 82, 1000, 30, 1120, 45, 1320, 20);
                contour.DashStyle = DashStyle.Dash;
                g.TranslateTransform(0, 17);
                g.DrawBezier(contour, -40, 72, 270, 10, 500, 148, 780, 82);
                g.DrawBezier(contour, 780, 82, 1000, 30, 1120, 45, 1320, 20);
            }
        }
        finally { g.Restore(state); }
    }

    void DrawDossier(Graphics g)
    {
        Rectangle r = rightRect;
        int tinyH = TextRenderer.MeasureText(g, "Ag", Endfield.FTiny).Height;
        int tabH = Math.Max(24, tinyH + 8);
        if (r.Width < 1 || r.Height <= tabH) return;
        Rectangle sheet = Rectangle.FromLTRB(r.Left, r.Top + tabH, r.Right, r.Bottom);
        Color light = Endfield.Wuling ? Color.FromArgb(43, 57, 57) : Color.FromArgb(232, 224, 201);
        Color shade = Endfield.Wuling ? Color.FromArgb(24, 34, 36) : Color.FromArgb(208, 194, 161);
        using (LinearGradientBrush paper = new LinearGradientBrush(sheet, light, shade, 72f))
            g.FillRectangle(paper, sheet);
        using (Pen binding = new Pen(SheetRule))
            g.DrawRectangle(binding, sheet.X, sheet.Y, sheet.Width - 1, sheet.Height - 1);

        int slant = Math.Max(14, tabH * 7 / 12);
        const string formTitle = "FORM WN-09 // DOSSIER";
        int formW = TextRenderer.MeasureText(g, formTitle, Endfield.FTiny).Width;
        int minFileArea = Math.Min(160, Math.Max(110, r.Width * 36 / 100));
        int maxTabW = Math.Max(150, r.Width - minFileArea);
        int tabW = Math.Min(maxTabW, Math.Max(150, formW + 14 + slant));
        Rectangle tab = new Rectangle(r.X, r.Y, tabW, tabH);
        Point[] edge = { tab.Location, new Point(tab.Right - slant, tab.Top),
            new Point(tab.Right, tab.Bottom), new Point(tab.Left, tab.Bottom) };
        using (SolidBrush stock = new SolidBrush(light)) g.FillPolygon(stock, edge);
        using (Pen outline = new Pen(SheetRule)) g.DrawLines(outline, new[] { edge[3], edge[0], edge[1], edge[2] });
        Rectangle formRect = new Rectangle(tab.X + 10, tab.Y + 1, Math.Max(1, tab.Width - slant - 12), tabH - 2);
        TextRenderer.DrawText(g, formTitle, Endfield.FTiny, formRect, SheetInk,
            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        Rectangle fileRect = new Rectangle(tab.Right + 6, r.Y + 1, Math.Max(1, r.Right - tab.Right - 10), tabH - 2);
        TextRenderer.DrawText(g, string.IsNullOrEmpty(selectedName) ? "FILE #—" : "FILE #" + selectedName,
            Endfield.FTiny, fileRect, Endfield.Txt,
            TextFormatFlags.Right | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        if (string.IsNullOrEmpty(selectedName))
        {
            TextRenderer.DrawText(g, L("未选择快照", "NO SNAPSHOT SELECTED"), Endfield.FName,
                new Rectangle(r.X + 16, sheet.Top + 28, r.Width - 32, 30), SheetMuted,
                TextFormatFlags.Left | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, L("从左侧选择一份快照查看档案。", "Select a snapshot on the left to open its dossier."),
                Endfield.FSmall, new Rectangle(r.X + 16, sheet.Top + 62, r.Width - 32, 40), SheetMuted,
                TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            return;
        }

        bool active = selectedName == AppState.CurrentVersion;
        if (shortArchive) {
            int first = sheet.Top+3;
            int step = (btnSet.Top - first - 4) / 5;
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            var nameRect = new Rectangle(r.Left+12,first,r.Width-24,step);
            TextRenderer.DrawText(g,selectedName,Endfield.FBold,nameRect,SheetInk,flags);
            string[] labels = { L("来源","SOURCE"), L("大小","SIZE"), L("时间","MODIFIED") };
            string[] values = { SourceLabel(GetSource(selectedName)), SelectedSize(), SelectedTime() };
            for(int i=0;i<labels.Length;i++){
                Rectangle line = new Rectangle(nameRect.Left,first+(i+1)*step,nameRect.Width,step);
                int lw = TextRenderer.MeasureText(g,labels[i],Endfield.FTiny).Width + 6;
                TextRenderer.DrawText(g,labels[i],Endfield.FTiny,new Rectangle(line.X,line.Y,lw,step),SheetMuted,flags);
                TextRenderer.DrawText(g,values[i],Endfield.FSmall,new Rectangle(line.X+lw,line.Y,Math.Max(1,line.Width-lw),step),SheetInk,flags|TextFormatFlags.Right);
            }
            pathRect=new Rectangle(nameRect.Left,first+4*step,nameRect.Width,step);
            TextRenderer.DrawText(g,selectedPath,Endfield.FTiny,pathRect,SheetMuted,
                TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.PathEllipsis|TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g,active?L("当前版本不可删除，请先切换。","Switch versions before deleting."):L("已归档","ARCHIVED"),
                Endfield.FTiny,new Rectangle(r.X+12,btnSet.Bottom,r.Width-24,btnDelete.Top-btnSet.Bottom),SheetInk,flags);
            return;
        }
        string statusText = active ? L("当前使用", "ACTIVE") : L("已归档", "ARCHIVED");
        int statusH = Math.Max(20, tinyH + 6);
        int statusW = Math.Max(92, TextRenderer.MeasureText(g, statusText, Endfield.FTiny).Width + 18);
        int statusY = sheet.Top + 14;
        Rectangle status = new Rectangle(r.X + 16, statusY, statusW, statusH);
        Color seal = active ? (Endfield.Wuling ? Endfield.Accent : Color.FromArgb(40, 85, 53)) : SheetMuted;
        using (SolidBrush b = new SolidBrush(Color.FromArgb(24, seal)))
            g.FillRectangle(b, status);
        using (Pen ink = new Pen(seal)) g.DrawRectangle(ink, status.X, status.Y, status.Width - 1, status.Height - 1);
        TextRenderer.DrawText(g, statusText, Endfield.FTiny, status,
            seal, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        int y = status.Bottom + 14;
        Font heading = TextRenderer.MeasureText(g, selectedName, Endfield.FName).Width > r.Width - 32
            ? Endfield.FBold : Endfield.FName;
        int headingHeight = TextRenderer.MeasureText(g, selectedName, heading).Height + 4;
        TextRenderer.DrawText(g, selectedName, heading,
            new Rectangle(r.X + 16, y, r.Width - 32, headingHeight), SheetInk,
            TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        y += headingHeight + 6;
        string lblSrc = L("来源通道", "SOURCE");
        string lblSize = L("归档体积", "SIZE");
        string lblTime = L("记录时间", "MODIFIED");
        int maxLabelW = Math.Max(
            TextRenderer.MeasureText(g, lblSrc, Endfield.FSmall).Width,
            Math.Max(
                TextRenderer.MeasureText(g, lblSize, Endfield.FSmall).Width,
                TextRenderer.MeasureText(g, lblTime, Endfield.FSmall).Width));
        int labelW = Math.Min(Math.Max(110, maxLabelW + 12), Math.Max(110, (r.Width - 40) / 2));
        int smallH = TextRenderer.MeasureText(g, "Ag", Endfield.FSmall).Height;
        int fieldH = Math.Max(30, smallH + 8);
        int fieldStep = fieldH + 10;
        DrawField(g, r.X + 16, y, labelW, fieldH, lblSrc, SourceLabel(GetSource(selectedName)));
        Wf.H(g, r.X + 16, r.Right - 16, y + fieldH, SheetRule); y += fieldStep;
        DrawField(g, r.X + 16, y, labelW, fieldH, lblSize, SelectedSize());
        Wf.H(g, r.X + 16, r.Right - 16, y + fieldH, SheetRule); y += fieldStep;
        DrawField(g, r.X + 16, y, labelW, fieldH, lblTime, SelectedTime());
        Wf.H(g, r.X + 16, r.Right - 16, y + fieldH, SheetRule); y += fieldStep + 4;

        int labelHeight = TextRenderer.MeasureText(g, "SNAPSHOT FILE", Endfield.FTiny).Height + 3;
        TextRenderer.DrawText(g, L("快照文件", "SNAPSHOT FILE"), Endfield.FTiny,
            new Rectangle(r.X + 16, y, r.Width - 32, labelHeight), SheetMuted, TextFormatFlags.Left | TextFormatFlags.NoPrefix);
        pathRect = new Rectangle(r.X + 16, y + labelHeight, r.Width - 32, Math.Max(38, Endfield.FMono.Height + 12));
        using (SolidBrush b = new SolidBrush(Color.FromArgb(22, Color.Black))) g.FillRectangle(b, pathRect);
        using (Pen p = new Pen(SheetRule)) g.DrawRectangle(p, pathRect);
        TextRenderer.DrawText(g, selectedPath, Endfield.FMono,
            new Rectangle(pathRect.X + 6, pathRect.Y + 5, pathRect.Width - 12, pathRect.Height - 10), SheetInk,
            TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.PathEllipsis | TextFormatFlags.NoPrefix);

        if (active)
        {
            int noteY = btnSet.Bottom;
            TextRenderer.DrawText(g, L("当前版本不可删除，请先切换到其他版本。", "Active snapshot cannot be deleted. Switch first."),
                Endfield.FTiny, new Rectangle(r.X + 16, noteY, r.Width - 32, btnDelete.Top - noteY), Endfield.Wuling ? Endfield.Err : Color.FromArgb(125, 42, 34),
                TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        DrawStamp(g, sheet);
    }

    SnapshotStore.SourceRec GetSource(string name)
    {
        SnapshotStore.SourceRec rec;
        sources.TryGetValue(name, out rec);
        return rec;
    }

    string SelectedSize()
    {
        try
        {
            if (string.IsNullOrEmpty(selectedPath) || !File.Exists(selectedPath)) return "—";
            return (new FileInfo(selectedPath).Length / 1024.0 / 1024.0).ToString("0.0") + " MB";
        }
        catch { return "—"; }
    }

    string SelectedTime()
    {
        try
        {
            if (string.IsNullOrEmpty(selectedPath) || !File.Exists(selectedPath)) return "—";
            return File.GetLastWriteTime(selectedPath).ToString("yyyy-MM-dd HH:mm");
        }
        catch { return "—"; }
    }

    void DrawField(Graphics g, int x, int y, int labelW, int fieldH, string label, string value)
    {
        const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
        TextRenderer.DrawText(g, label, Endfield.FSmall, new Rectangle(x, y, labelW, fieldH), SheetMuted, flags);
        int valX = x + labelW + 8;
        int valW = Math.Max(1, rightRect.Right - 16 - valX);
        TextRenderer.DrawText(g, string.IsNullOrEmpty(value) ? "—" : value, Endfield.FSmall,
            new Rectangle(valX, y, valW, fieldH), SheetInk, flags | TextFormatFlags.Right);
    }

    void DrawStamp(Graphics g, Rectangle sheet)
    {
        GraphicsState state = g.Save();
        try
        {
            SizeF sz = g.MeasureString("CLASSIFIED", StampFont);
            float outerW = Math.Max(124f, sz.Width + 24f);
            float outerH = Math.Max(26f, sz.Height + 10f);
            float innerW = outerW - 10f;
            float innerH = outerH - 8f;
            g.TranslateTransform(sheet.Right - outerW * 0.5f - 16f, sheet.Top + outerH * 0.5f + 13f);
            g.RotateTransform(-11f);
            Color ink = Endfield.Wuling ? Color.FromArgb(203, 109, 100) : Color.FromArgb(151, 55, 44);
            using (Pen p = new Pen(Color.FromArgb(180, ink), 1.2f)) g.DrawRectangle(p, -outerW / 2f, -outerH / 2f, outerW, outerH);
            using (Pen p = new Pen(Color.FromArgb(92, ink), 1f)) g.DrawRectangle(p, -innerW / 2f, -innerH / 2f, innerW, innerH);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(213, ink)))
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString("CLASSIFIED", StampFont, b, new RectangleF(-innerW / 2f, -innerH / 2f, innerW, innerH), sf);
        }
        finally { g.Restore(state); }
    }
}

/// <summary>版本页操作按钮：禁用态用自绘保证两套主题下文字仍可读。</summary>
public class VersionActionButton : Button
{
    public bool Primary;
    public bool Danger;

    public VersionActionButton()
    {
        FlatStyle = FlatStyle.Flat;
        UseVisualStyleBackColor = false;
        BackColor = Endfield.BgLayer1;
        ForeColor = Endfield.Txt;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Rectangle r = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
        bool armed = Enabled;
        Color bg = Primary && armed ? Endfield.Accent : Endfield.BgLayer1;
        Color fg = Danger && armed ? Color.FromArgb(196, 60, 48) : Color.FromArgb(armed ? 230 : 170, Endfield.Txt);
        using (SolidBrush b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, r);
        Color line = Danger && armed ? Color.FromArgb(196, 60, 48) : (armed ? Endfield.Accent : Endfield.Line1);
        using (Pen p = new Pen(line)) e.Graphics.DrawRectangle(p, r);
        Color text = Primary && armed ? Endfield.Ink : fg;
        TextRenderer.DrawText(e.Graphics, Text, Endfield.FSmall, r, text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Invalidate();
    }
}

/// <summary>原生单选列表 + 行内 ACTIVE/当前 徽标。选中态由 TListView 绘制，active 不随选择变化。</summary>
public class VersionListView : Endfield.TListView
{
    public string ActiveId;
    public string ActiveText = "ACTIVE";

    protected override void OnDrawColumnHeader(DrawListViewColumnHeaderEventArgs e)
    {
        Rectangle r = e.Bounds;
        if (r.Width <= 0 || r.Height <= 0) return;
        Color top = Endfield.Wuling ? Color.FromArgb(48, 66, 67) : Color.FromArgb(59, 62, 50);
        Color edge = Endfield.Wuling ? Color.FromArgb(99, 141, 138) : Color.FromArgb(157, 140, 90);
        using (LinearGradientBrush metal = new LinearGradientBrush(r, top, Endfield.BgLayer2, 90f))
            e.Graphics.FillRectangle(metal, r);
        Wf.H(e.Graphics, r.Left, r.Right, r.Bottom - 1, edge);
        TextRenderer.DrawText(e.Graphics, e.Header.Text, Endfield.FTiny,
            new Rectangle(r.X + 4, r.Y, r.Width - 8, r.Height), Endfield.Txt,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    protected override void OnDrawItem(DrawListViewItemEventArgs e)
    {
        bool hot = e.ItemIndex == hoverIndex;
        bool sel = e.Item.Selected;
        Color bg = hot ? Endfield.Accent : (sel ? Color.FromArgb(62, Endfield.Accent.R, Endfield.Accent.G, Endfield.Accent.B) : (e.ItemIndex % 2 == 0 ? Endfield.BgBase : Endfield.BgLayer1));
        using (SolidBrush b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);
        using (Pen p = new Pen(Endfield.Line1)) e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        if (sel && !hot) using (SolidBrush b = new SolidBrush(Endfield.Accent)) e.Graphics.FillRectangle(b, e.Bounds.X, e.Bounds.Y, 3, e.Bounds.Height);
        e.DrawDefault = false;
    }

    protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
    {
        if (e.ColumnIndex == 0 && !string.IsNullOrEmpty(ActiveId) &&
            string.Equals(Convert.ToString(e.Item.Tag), ActiveId, StringComparison.Ordinal))
        {
            bool hot = e.ItemIndex == hoverIndex;
            int bw = TextRenderer.MeasureText(ActiveText, Endfield.FTiny).Width + 10;
            int maxName = Math.Max(30, e.Bounds.Width - bw - 18);
            int measured = TextRenderer.MeasureText(e.Item.Text, Endfield.FBold).Width;
            int nameW = Math.Min(maxName, measured);
            TextRenderer.DrawText(e.Graphics, e.Item.Text, Endfield.FBold,
                new Rectangle(e.Bounds.X + 4, e.Bounds.Y, nameW, e.Bounds.Height),
                hot ? Endfield.Ink : Endfield.Txt,
                TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            int badgeH = Math.Min(e.Bounds.Height, TextRenderer.MeasureText(e.Graphics, ActiveText, Endfield.FTiny).Height + 2);
            Rectangle badge = new Rectangle(e.Bounds.X + 12 + nameW, e.Bounds.Y + (e.Bounds.Height - badgeH) / 2, bw, badgeH);
            using (SolidBrush b = new SolidBrush(Endfield.Accent)) e.Graphics.FillRectangle(b, badge);
            TextRenderer.DrawText(e.Graphics, ActiveText, Endfield.FTiny, badge, Endfield.Ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            return;
        }
        // The shared list renderer reserves only 16 pixels for the glyphs.
        Color fg = e.ItemIndex == hoverIndex ? Endfield.Ink : e.ColumnIndex == 1 ? Endfield.Accent :
            e.ColumnIndex == 0 ? Endfield.Txt : Endfield.Txt2;
        TextRenderer.DrawText(e.Graphics, e.SubItem.Text, e.ColumnIndex < 2 ? Endfield.FBold : Endfield.FSmall,
            Rectangle.Inflate(e.Bounds, -4, 0), fg,
            TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
}
