using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

/// <summary>可搜索的师团选择器：首行搜索，列表按中/英文名、代号、国家过滤。</summary>
public class DivisionPickerForm : Form
{
    readonly List<DivisionItem> all;
    List<DivisionItem> filtered;
    TextBox txt;
    ListBox list;
    Label lblCount;
    public DivisionItem Selected;

    public void SetQuery(string q)
    {
        if (txt != null) txt.Text = q ?? "";
    }

    public DivisionPickerForm(List<DivisionItem> items, string currentId)
    {
        all = items;
        filtered = new List<DivisionItem>(items);

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(430, 486);
        BackColor = Endfield.BgBase;
        ShowInTaskbar = false;
        KeyPreview = true;
        Font = Endfield.FBase;
        DoubleBuffered = true;
        Paint += delegate(object s, PaintEventArgs e) { Endfield.StrokeRect(e.Graphics, ClientRectangle, Endfield.Line2); };

        Label title = new Label();
        title.AutoSize = true;
        title.Location = new Point(16, 12);
        title.BackColor = Endfield.BgBase;
        title.ForeColor = Endfield.Txt;
        title.Font = Endfield.FTitle;
        title.Text = "选择师团";
        title.UseMnemonic = false;
        Controls.Add(title);

        lblCount = new Label();
        lblCount.AutoSize = false;
        lblCount.Bounds = new Rectangle(190, 14, 224, 18);
        lblCount.BackColor = Endfield.BgBase;
        lblCount.ForeColor = Endfield.Txt2;
        lblCount.Font = Endfield.FSmall;
        lblCount.TextAlign = ContentAlignment.MiddleRight;
        lblCount.Text = "";
        lblCount.UseMnemonic = false;
        Controls.Add(lblCount);

        Label sl = new Label();
        sl.AutoSize = true;
        sl.Location = new Point(16, 42);
        sl.BackColor = Endfield.BgBase;
        sl.ForeColor = Endfield.Txt2;
        sl.Font = Endfield.FSmall;
        sl.Text = "搜索：中/英文名、代号、国家";
        sl.UseMnemonic = false;
        Controls.Add(sl);

        txt = new TextBox();
        txt.Bounds = new Rectangle(16, 62, 398, 26);
        txt.BackColor = Endfield.BgLayer1;
        txt.ForeColor = Endfield.Txt;
        txt.BorderStyle = BorderStyle.FixedSingle;
        txt.Font = Endfield.FBase;
        txt.TextChanged += delegate { ApplyFilter(); };
        txt.KeyDown += TxtKeyDown;
        Controls.Add(txt);

        list = new ListBox();
        list.Bounds = new Rectangle(16, 100, 398, 330);
        list.DrawMode = DrawMode.OwnerDrawFixed;
        list.ItemHeight = 44;
        list.BorderStyle = BorderStyle.None;
        list.BackColor = Endfield.BgBase;
        list.ForeColor = Endfield.Txt;
        list.Font = Endfield.FBase;
        list.IntegralHeight = false;
        list.DrawItem += ListDrawItem;
        list.DoubleClick += delegate { Accept(); };
        list.KeyDown += ListKeyDown;
        Controls.Add(list);

        Label hint = new Label();
        hint.AutoSize = false;
        hint.Bounds = new Rectangle(16, 440, 398, 30);
        hint.BackColor = Endfield.BgBase;
        hint.ForeColor = Endfield.Txt2;
        hint.Font = Endfield.FSmall;
        hint.Text = "仅列出可组卡的师团（AP=50、有成本矩阵）；Esc 关闭。";
        hint.UseMnemonic = false;
        Controls.Add(hint);
#if DPI_CANDIDATE
        DialogDpi.Attach(this,new Control[]{list},new Control[]{hint},list,44);
#endif

        Shown += delegate { txt.Focus(); };
        ApplyFilter();

        // 选中当前师团
        for (int i = 0; i < filtered.Count; i++)
        {
            if (filtered[i].Id == currentId) { list.SelectedIndex = i; break; }
        }
    }

    void TxtKeyDown(object sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Down) { list.Focus(); if (list.Items.Count > 0) list.SelectedIndex = 0; e.Handled = true; }
        else if (e.KeyCode == Keys.Enter) { Accept(); e.Handled = true; }
        else if (e.KeyCode == Keys.Escape) { Close(); }
    }

    void ListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter) { Accept(); e.Handled = true; }
        else if (e.KeyCode == Keys.Escape) { Close(); }
    }

    void ApplyFilter()
    {
        string q = (txt.Text ?? "").Trim().ToLowerInvariant();
        filtered = new List<DivisionItem>();
        foreach (DivisionItem d in all)
        {
            if (q.Length == 0) { filtered.Add(d); continue; }
            string hay = (d.Zh + " " + d.En + " " + d.Id + " " + d.Country).ToLowerInvariant();
            if (hay.IndexOf(q, StringComparison.Ordinal) >= 0) filtered.Add(d);
        }

        list.BeginUpdate();
        list.Items.Clear();
        foreach (DivisionItem d in filtered) list.Items.Add(d);
        list.EndUpdate();
        if (list.Items.Count > 0) list.SelectedIndex = 0;
        lblCount.Text = filtered.Count + " / " + all.Count + " 个可组卡师团";
    }

    void ListDrawItem(object sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= list.Items.Count) return;
        DivisionItem d = (DivisionItem)list.Items[e.Index];
        bool sel = (e.State & DrawItemState.Selected) != 0;
        Color bg = sel ? Endfield.Accent : (e.Index % 2 == 1 ? Endfield.BgLayer1 : Endfield.BgBase);
        Color fg = sel ? Endfield.Ink : Endfield.Txt;
        Color sub = sel ? Endfield.Ink : Endfield.Txt2;
        using (SolidBrush b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);
#if DPI_CANDIDATE
        int inset=DialogDpi.Px(this,10), right=DialogDpi.Px(this,116), half=e.Bounds.Height/2;
        int width=Math.Max(1,e.Bounds.Width-inset-right);
        var flags=TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis;
        TextRenderer.DrawText(e.Graphics,d.Zh,Endfield.FBold,new Rectangle(e.Bounds.Left+inset,e.Bounds.Top,width,half),fg,flags);
        TextRenderer.DrawText(e.Graphics,d.En,Endfield.FSmall,new Rectangle(e.Bounds.Left+inset,e.Bounds.Top+half,width,e.Bounds.Height-half),sub,flags);
        TextRenderer.DrawText(e.Graphics,d.Country+" · "+d.MaxAP+" AP",Endfield.FTiny,
            new Rectangle(e.Bounds.Right-right,e.Bounds.Top,right-inset,e.Bounds.Height),sub,flags|TextFormatFlags.Right);
#else
        TextRenderer.DrawText(e.Graphics, d.Zh, Endfield.FBold,
            new Rectangle(e.Bounds.X + 12, e.Bounds.Y + 5, e.Bounds.Width - 130, 18), fg,
            TextFormatFlags.NoPrefix | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(e.Graphics, d.En, Endfield.FSmall,
            new Rectangle(e.Bounds.X + 12, e.Bounds.Y + 24, e.Bounds.Width - 130, 16), sub,
            TextFormatFlags.NoPrefix | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(e.Graphics, d.Country + " · " + d.MaxAP + " AP", Endfield.FTiny,
            new Rectangle(e.Bounds.Right - 116, e.Bounds.Y + 14, 104, 16), sub,
            TextFormatFlags.NoPrefix | TextFormatFlags.Right);
#endif
    }

    void Accept()
    {
        if (list.SelectedIndex < 0) return;
        Selected = (DivisionItem)list.SelectedItem;
        DialogResult = DialogResult.OK;
        Close();
    }
}
