using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// The panel remains click-through, so hit-test from the host timer.
sealed class HoverTip : Form {
    [DllImport("user32")] static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr hwnd,uint flags);
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
    string candidate;
    Display shown;
    Bitmap card;
    bool light;
    float scale;
    DateTime since;
    public HoverTip() {
        FormBorderStyle=FormBorderStyle.None;
        ShowInTaskbar=false;
        StartPosition=FormStartPosition.Manual;
        TopMost=true;
        AutoScaleMode=AutoScaleMode.None;
        DoubleBuffered=true;
    }
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams {
        get { var p=base.CreateParams; p.ExStyle|=0x08000080; return p; }
    }
    internal static Bitmap RenderCard(Display d,float scale,bool light,int maxWidth) {
        var tip=d.tooltip;
        IconSegment symbol=tip.icon==null?(IconSegment)d:tip;
        bool hasTitle=!String.IsNullOrWhiteSpace(tip.title);
        int pad=(int)Math.Ceiling(14*scale), vertical=(int)Math.Ceiling(10*scale);
        int badge=tip.hideIcon || symbol.icon==null?0:(int)Math.Round((hasTitle?38:32)*scale);
        int offset=badge==0?0:badge+(int)Math.Round(11*scale);
        int gap=hasTitle?(int)Math.Ceiling(2*scale):0;
        int limit=Math.Max(1,Math.Min((int)(340*scale),maxWidth-2*pad-offset));
        Color accent=Segment.Ink(light?tip.iconColor:tip.darkIconColor??tip.iconColor,
            light?Color.FromArgb(18,90,170):Color.FromArgb(153,205,255));
        Color ink=light?Color.FromArgb(28,32,40):Color.WhiteSmoke;
        using(var font=new Font("Microsoft YaHei UI",16*scale,FontStyle.Regular,GraphicsUnit.Pixel))
        using(var heading=new Font("Microsoft YaHei UI",14*scale,FontStyle.Bold,GraphicsUnit.Pixel))
        using(var format=new StringFormat(StringFormat.GenericTypographic))
        using(var probe=new Bitmap(1,1))
        using(var measure=Graphics.FromImage(probe)) {
            measure.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            var title=hasTitle?Size.Ceiling(measure.MeasureString(tip.title,heading,limit,format)):Size.Empty;
            var body=Size.Ceiling(measure.MeasureString(tip.text,font,limit,format));
            int width=Math.Max(title.Width,body.Width), height=title.Height+gap+body.Height;
            var result=new Bitmap(width+2*pad+offset,Math.Max(height,badge)+2*vertical);
            using(var g=Graphics.FromImage(result)) {
                g.Clear(light?Color.FromArgb(250,251,253):Color.FromArgb(38,40,45));
                if(badge>0) {
                    g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    using(var tint=new SolidBrush(Color.FromArgb(light?26:38,accent)))
                    using(var brush=new SolidBrush(accent)) {
                        g.FillEllipse(tint,pad,(result.Height-badge)/2,badge,badge);
                        float iconScale=scale*(hasTitle?1.3f:1.125f);
                        PanelWindow.DrawIcon(g,symbol,brush,pad+badge/2f-8*iconScale,result.Height/2f,iconScale);
                    }
                }
                g.TextRenderingHint=measure.TextRenderingHint;
                int x=pad+offset, y=(result.Height-height)/2;
                if(hasTitle) using(var brush=new SolidBrush(ink))
                    g.DrawString(tip.title,heading,brush,new RectangleF(x,y,limit,title.Height+1),format);
                using(var brush=new SolidBrush(tip.Resolve(light,ink)))
                    g.DrawString(tip.text,font,brush,new RectangleF(x,y+title.Height+gap,limit,body.Height+1),format);
            }
            return result;
        }
    }
    protected override void OnPaint(PaintEventArgs e) {
        if(card!=null) e.Graphics.DrawImageUnscaled(card,0,0);
    }
    protected override void Dispose(bool disposing) {
        if(disposing && card!=null) card.Dispose();
        base.Dispose(disposing);
    }
    public void ResetTip() {
        candidate=null;
        shown=null;
        if(Visible) Hide();
    }
    public void Track(Layout layout,Rectangle panel,Component[] items,bool darkInk) {
        Point p=Cursor.Position;
        if(!panel.Contains(p) || GetAncestor(WindowFromPoint(p),2)!=layout.Bar) { ResetTip(); return; }
        var item=HitTest(items,p.X-panel.Left);
        if(item==null) { ResetTip(); return; }
        if(candidate!=item.Name) {
            ResetTip();
            candidate=item.Name;
            since=DateTime.UtcNow;
            return;
        }
        if((DateTime.UtcNow-since).TotalMilliseconds<450) return;
        var d=item.Value;
        var area=Screen.FromPoint(p).WorkingArea;
        if(shown!=d || scale!=layout.Scale || light!=darkInk) {
            var next=RenderCard(d,layout.Scale,darkInk,area.Width);
            if(card!=null) card.Dispose();
            card=next;
            shown=d; scale=layout.Scale; light=darkInk;
            Text=(d.tooltip.title+" "+d.tooltip.text).Trim();
            ClientSize=card.Size;
            int round=2, border=ColorTranslator.ToWin32(light?Color.FromArgb(209,216,226):Color.FromArgb(73,78,87));
            DwmSetWindowAttribute(Handle,33,ref round,4);
            DwmSetWindowAttribute(Handle,34,ref border,4);
            Invalidate();
        }
        int center=panel.Left+(int)((d.left+d.right)/2);
        int gap=(int)(8*scale);
        Location=new Point(Math.Max(area.Left,Math.Min(center-Width/2,area.Right-Width)),
            layout.Bounds.T-Height-gap>=area.Top?layout.Bounds.T-Height-gap:layout.Bounds.B+gap);
        if(!Visible) Show();
    }
    internal static Component HitTest(Component[] items,int x) {
        foreach(var item in items) {
            var d=item.Value;
            if(x>=d.left && x<d.right && d.tooltip!=null) return item;
        }
        return null;
    }
}
