using System;
using System.Drawing;
using System.Windows.Forms;

public class DeckCodeDialog : Form
{
    readonly TextBox box;
    public string Code { get { return box.Text.Trim(); } }

    public DeckCodeDialog(string title)
    {
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(560, 300);
        BackColor = Endfield.BgBase;
        ForeColor = Endfield.Txt;
        Font = Endfield.FBase;
        ShowInTaskbar = false;

        Label l = new Label();
        l.Text = "粘贴 WARNO 卡组代码（base64）：";
        l.AutoSize = true;
        l.ForeColor = Endfield.Txt2;
        l.Location = new Point(14, 12);
        Controls.Add(l);

        box = new TextBox();
        box.Multiline = true;
        box.ScrollBars = ScrollBars.Vertical;
        box.Bounds = new Rectangle(14, 36, 532, 208);
        box.BackColor = Endfield.BgLayer1;
        box.ForeColor = Endfield.Txt;
        box.BorderStyle = BorderStyle.FixedSingle;
        box.Font = Endfield.FSmall;
        Controls.Add(box);

        Button ok = new Button();
        ok.Text = "导入";
        ok.Bounds = new Rectangle(350, 258, 90, 30);
        ok.Click += delegate { if (Code.Length == 0) { MessageBox.Show(this, "代码为空。"); return; } DialogResult = DialogResult.OK; Close(); };
        Endfield.StyleButton(ok, true);
        Controls.Add(ok);

        Button cancel = new Button();
        cancel.Text = "取消";
        cancel.Bounds = new Rectangle(452, 258, 90, 30);
        cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
        Endfield.StyleButton(cancel, false);
        Controls.Add(cancel);
#if DPI_CANDIDATE
        AcceptButton=ok;
        CancelButton=cancel;
        DialogDpi.Attach(this,new Control[]{box},new Control[]{ok,cancel},null,0);
#endif
    }
}
