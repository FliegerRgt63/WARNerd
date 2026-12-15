using System;
using System.Drawing;

public static class DisplayGeometry
{
    public static int Scale(int logical,int dpi)
    {
        if(dpi<1)throw new ArgumentOutOfRangeException("dpi");
        return (int)Math.Round((double)logical*dpi/96,MidpointRounding.AwayFromZero);
    }
    public static int Logical(int pixels,int dpi)
    {
        if(dpi<1)throw new ArgumentOutOfRangeException("dpi");
        return (int)Math.Round((double)pixels*96/dpi,MidpointRounding.AwayFromZero);
    }
    public static Size Minimum(Rectangle work,int dpi)
    {
        return new Size(Math.Min(work.Width,Scale(1120,dpi)),Math.Min(work.Height,Scale(720,dpi)));
    }
    public static Rectangle Fit(Rectangle work,int dpi,Size preferred,Size frame,Point position,bool center,bool keepLocation)
    {
        Size min=Minimum(work,dpi);
        int width=Math.Min(work.Width,Math.Max(min.Width,Scale(preferred.Width,dpi)+frame.Width));
        int height=Math.Min(work.Height,Math.Max(min.Height,Scale(preferred.Height,dpi)+frame.Height));
        int x=center?work.Left+(work.Width-width)/2:position.X;
        int y=center?work.Top+(work.Height-height)/2:position.Y;
        if(!keepLocation){
            x=Math.Max(work.Left,Math.Min(x,work.Right-width));
            y=Math.Max(work.Top,Math.Min(y,work.Bottom-height));
        }
        return new Rectangle(x,y,width,height);
    }
}
