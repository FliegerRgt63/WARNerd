using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

public partial class AppForm
{
    int chromeDpi = 96;
    bool dpiReady, updatingWindow, pendingDisplay;
    Rectangle lastWork;
    Size preferredClient = new Size(1280, 800);

    int Px(int logical) { return DisplayGeometry.Scale(logical,chromeDpi); }
    int Dip(int physical) { return DisplayGeometry.Logical(physical,chromeDpi); }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        dpiReady = true;
        bool manual = StartPosition == FormStartPosition.Manual;
        if (manual && ClientSize != preferredClient) preferredClient = ClientSize;
        if (manual || !LoadDisplay()) ApplyMonitor(!manual, manual);
    }

    void ApplyMonitor(bool center, bool keepLocation)
    {
        if (!dpiReady || updatingWindow || IsDisposed || WindowState == FormWindowState.Minimized) return;
        updatingWindow = true;
        try
        {
            chromeDpi = Math.Max(1, DeviceDpi);
            lastWork = Screen.FromHandle(Handle).WorkingArea;
            if (FormBorderStyle != FormBorderStyle.None)
            {
                MinimumSize = DisplayGeometry.Minimum(lastWork,chromeDpi);
                if (WindowState == FormWindowState.Normal)
                    Bounds = DisplayGeometry.Fit(lastWork,chromeDpi,preferredClient,
                        new Size(Width-ClientSize.Width,Height-ClientSize.Height),Location,center,keepLocation);
            }
            else Bounds = Screen.FromHandle(Handle).Bounds;
            // A queued DPI/work-area fit can finish inside the native move loop.
            // Only subsequent user resizing should change the preferred client size.
            beforeDrag = ClientSize;
            LayoutChrome();
            Invalidate(true);
        }
        finally { updatingWindow = false; }
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ScheduleMonitorUpdate();
    }

    void ScheduleMonitorUpdate()
    {
        if (!dpiReady || !IsHandleCreated || pendingDisplay || IsDisposed || Disposing) return;
        pendingDisplay = true;
        BeginInvoke((MethodInvoker)delegate {
            pendingDisplay = false;
            ApplyMonitor(false, false);
        });
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        // Display removal or a work-area change may leave the DPI unchanged.
        if (m.Msg == 0x007e || (m.Msg == 0x001a && m.WParam.ToInt32() == 47))
            ScheduleMonitorUpdate();
    }

    Size beforeDrag;
    protected override void OnResizeBegin(EventArgs e)
    {
        beforeDrag = ClientSize;
        base.OnResizeBegin(e);
    }

    protected override void OnResizeEnd(EventArgs e)
    {
        base.OnResizeEnd(e);
        if (!dpiReady || updatingWindow || WindowState != FormWindowState.Normal || FormBorderStyle == FormBorderStyle.None) return;
        if (Screen.FromHandle(Handle).WorkingArea != lastWork || DeviceDpi != chromeDpi) ScheduleMonitorUpdate();
        else if (!pendingDisplay)
        {
            if (ClientSize.Width != beforeDrag.Width) preferredClient.Width = Math.Max(1120, Math.Min(7680, Dip(ClientSize.Width)));
            if (ClientSize.Height != beforeDrag.Height) preferredClient.Height = Math.Max(720, Math.Min(4320, Dip(ClientSize.Height)));
        }
    }

    void LayoutDpiChrome()
    {
        topbar.Height = Px(58);
        int pad = Px(18), h = Px(30), y = (topbar.Height - h) / 2;
        int right = topbar.ClientSize.Width - pad;
        btnEN.SetBounds(right - Px(40), y, Px(40), h); right -= Px(46);
        btnCN.SetBounds(right - Px(40), y, Px(40), h); right -= Px(48);
        btnGear.SetBounds(right - Px(30), y, Px(30), h); right -= Px(38);
        btnVersions.SetBounds(right - Px(92), y, Px(92), h); right -= Px(102);
        btnBack.SetBounds(pad, y, Px(76), h);
        int bx = btnBack.Visible ? pad + Px(88) : pad;
        lblBrand.Location = new Point(bx, Px(8));
        lblTag.Location = new Point(bx, Px(34));
        lblCrumb.Location = new Point(lblBrand.Right + Px(14), Px(14));
        int left = Math.Max(lblCrumb.Right, lblTag.Right) + Px(10);
        if (btnToggleSidebar.Visible)
        {
            btnToggleSidebar.SetBounds(left, y, Px(30), h);
            left += Px(40);
        }
        int cw = Math.Min(right - left, Math.Min(Px(300), Math.Max(Px(170),
            TextRenderer.MeasureText(chipVersion.Text, chipVersion.Font).Width + Px(26))));
        chipVersion.Visible = cw >= Px(90);
        chipVersion.SetBounds(right - Math.Max(0, cw), y, Math.Max(0, cw), h);
        if (status != null)
        {
            status.Height = Px(26);
            lblStatus.SetBounds(Px(16), Px(4), Math.Max(0, status.ClientSize.Width - Px(280)), Px(18));
            lblRight.SetBounds(status.ClientSize.Width - Px(260), Px(4), Px(244), Px(18));
        }
        if (settings != null)
            settings.Location = new Point(ClientSize.Width - settings.Width - pad, (topbar.Visible ? topbar.Height : 0) + Px(8));
    }

    public bool CheckDpiWindow(string path, string label)
    {
        var work = Screen.FromHandle(Handle).WorkingArea;
        bool valid = work.Contains(Bounds) && chromeDpi == DeviceDpi && topbar.Height == Px(58)
            && topbar.Bottom == host.Top && host.Bottom == status.Top;
        foreach (Control c in topbar.Controls)
        {
            if (!c.Visible) continue;
            if (!topbar.ClientRectangle.Contains(c.Bounds)) valid = false;
            foreach (Control other in topbar.Controls)
                if (other.Visible && c != other && c.Bounds.IntersectsWith(other.Bounds))
                {
                    valid = false;
                    File.AppendAllText(path, "Overlap " + c.Text + " " + c.Bounds + " / " + other.Text + " " + other.Bounds + Environment.NewLine);
                }
        }
        File.AppendAllText(path, label + " dpi=" + chromeDpi + " work=" + work + " outer=" + Bounds
            + " client=" + ClientSize + " top=" + topbar.Height + " host=" + host.Bounds + " valid=" + valid + Environment.NewLine);
        return valid;
    }
}

// These dialogs use explicit client pixels. Rebuild from the original design on each monitor.
internal static class DialogDpi
{
    internal static int Px(Control control,int n){ return (n*control.DeviceDpi+48)/96; }
    internal static void Attach(Form dialog, Control[] stretch, Control[] bottom, ListBox list, int row)
    {
        dialog.AutoScaleMode=AutoScaleMode.None;
        Size design=dialog.ClientSize;
        var rects=new System.Collections.Generic.Dictionary<Control,Rectangle>();
        foreach(Control c in dialog.Controls) rects[c]=c.Bounds;
        bool busy=false;
        Action update=delegate{
            if(busy||dialog.IsDisposed||!dialog.IsHandleCreated)return;
            busy=true;
            dialog.SuspendLayout();
            try{
                Rectangle work=Screen.FromHandle(dialog.Handle).WorkingArea;
                int w=Math.Min(Px(dialog,design.Width),work.Width-(dialog.Width-dialog.ClientSize.Width));
                int h=Math.Min(Px(dialog,design.Height),work.Height-(dialog.Height-dialog.ClientSize.Height));
                int dy=Px(dialog,design.Height)-h;
                dialog.ClientSize=new Size(Math.Max(1,w),Math.Max(1,h));
                foreach(var pair in rects){
                    Control c=pair.Key;
                    Rectangle r=pair.Value;
                    int x=(r.X*w+design.Width/2)/design.Width,y=Px(dialog,r.Y);
                    int cw=(r.Right*w+design.Width/2)/design.Width-x,ch=Px(dialog,r.Bottom)-y;
                    if(Array.IndexOf(bottom,c)>=0)y-=dy;
                    if(Array.IndexOf(stretch,c)>=0)ch-=dy;
                    if(c is Label && c.AutoSize)c.Location=new Point(x,y);
                    else c.SetBounds(x,y,Math.Max(1,Math.Min(cw,w-x)),Math.Max(1,ch));
                }
                if(list!=null)list.ItemHeight=Math.Min(255,Px(dialog,row));
                int left=dialog.Left,top=dialog.Top;
                if(dialog.StartPosition==FormStartPosition.CenterParent&&dialog.Owner!=null&&!dialog.Visible){
                    left=dialog.Owner.Left+(dialog.Owner.Width-dialog.Width)/2;
                    top=dialog.Owner.Top+(dialog.Owner.Height-dialog.Height)/2;
                }
                dialog.Location=new Point(Math.Max(work.Left,Math.Min(left,work.Right-dialog.Width)),
                    Math.Max(work.Top,Math.Min(top,work.Bottom-dialog.Height)));
            }finally{dialog.ResumeLayout(true);busy=false;}
        };
        dialog.Load+=delegate{update();};
        dialog.DpiChanged+=delegate{if(dialog.IsHandleCreated)dialog.BeginInvoke(update);};
    }
}

