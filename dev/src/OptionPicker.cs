using System;
using System.Drawing;
using System.Windows.Forms;

/// <summary>轻量下拉选择器：无边框、点外部关闭、Enter 确认、Esc 取消。</summary>
public static class OptionPicker
{
    public static int Pick(IWin32Window owner, Point screenPoint, string title, string[] items, int current)
    {
        if (items == null || items.Length == 0) return -1;
        using (OptionPickerForm f = new OptionPickerForm(title, items, current))
        {
            Rectangle wa = Screen.FromPoint(screenPoint).WorkingArea;
            int x = screenPoint.X;
            int y = screenPoint.Y;
            if (x + f.Width > wa.Right) x = wa.Right - f.Width;
            if (y + f.Height > wa.Bottom) y = screenPoint.Y - f.Height;
            if (x < wa.Left) x = wa.Left;
            if (y < wa.Top) y = wa.Top;
            f.Location = new Point(x, y);
            if (PopupHost.Show(f, owner) == DialogResult.OK) return f.Selected;
        }
        return -1;
    }
}

public class OptionPickerForm : Form
{
    public int Selected = -1;
    readonly ListBox list;

    public OptionPickerForm(string title, string[] items, int current)
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(300, Math.Min(380, 64 + items.Length * 26));
        BackColor = Endfield.BgBase;
        ShowInTaskbar = false;
        KeyPreview = true;
        Font = Endfield.FBase;
        Paint += delegate(object s, PaintEventArgs e) { Endfield.StrokeRect(e.Graphics, ClientRectangle, Endfield.Line2); };

        Label lbl = new Label();
        lbl.AutoSize = true;
        lbl.Location = new Point(12, 10);
        lbl.BackColor = Endfield.BgBase;
        lbl.ForeColor = Endfield.Accent;
        lbl.Font = Endfield.FSmall;
        lbl.Text = title;
        lbl.UseMnemonic = false;
        Controls.Add(lbl);

        list = new ListBox();
        list.Bounds = new Rectangle(10, 34, 280, ClientSize.Height - 44);
        list.BackColor = Endfield.BgLayer1;
        list.ForeColor = Endfield.Txt;
        list.BorderStyle = BorderStyle.None;
        list.Font = Endfield.FBase;
        list.IntegralHeight = false;
        list.DrawMode = DrawMode.OwnerDrawFixed;
        list.ItemHeight = 26;
        list.DrawItem += delegate(object s, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            bool sel = (e.State & DrawItemState.Selected) != 0;
            using (SolidBrush b = new SolidBrush(sel ? Endfield.Accent : Endfield.BgLayer1))
                e.Graphics.FillRectangle(b, e.Bounds);
            TextRenderer.DrawText(e.Graphics, list.Items[e.Index].ToString(), Endfield.FBase,
                new Rectangle(e.Bounds.X + 8, e.Bounds.Y + 5, e.Bounds.Width - 16, 16),
                sel ? Endfield.Ink : Endfield.Txt,
                TextFormatFlags.NoPrefix | TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        };
        list.Items.AddRange(items);
        if (current >= 0 && current < items.Length) list.SelectedIndex = current;
        list.DoubleClick += delegate { Accept(); };
        list.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter) { Accept(); e.Handled = true; }
            else if (e.KeyCode == Keys.Escape) { Close(); }
        };
        Controls.Add(list);

        Shown += delegate { list.Focus(); };
    }

    void Accept()
    {
        if (list.SelectedIndex < 0) return;
        Selected = list.SelectedIndex;
        DialogResult = DialogResult.OK;
        Close();
    }
}
