using System;
using System.Threading;
using System.Windows.Forms;

/// <summary>自定义弹出下拉/选择器的宿主：非模态显示，点击外部或切走时自动关闭。</summary>
public static class PopupHost
{
    public static DialogResult Show(Form popup, IWin32Window owner)
    {
        bool closing = false;
        popup.FormClosing += delegate { closing = true; };
        popup.Deactivate += delegate
        {
            if (!closing && popup.Visible)
            {
                closing = true;
                popup.Close();
            }
        };
        Control ownerCtl = owner as Control;
        IWin32Window ownerWindow = ownerCtl != null && ownerCtl.FindForm() != null ? ownerCtl.FindForm() : owner;
        popup.Show(ownerWindow);
        popup.Activate();
        while (!popup.IsDisposed && popup.Visible)
        {
            Application.DoEvents();
            Thread.Sleep(10);
        }
        return popup.DialogResult;
    }
}
