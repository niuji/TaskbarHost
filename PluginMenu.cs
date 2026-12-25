using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed class PluginMenu : Form {
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
    public Action<string> Switch;
    public Action<string[]> Reorder;
    public Action OpenFolder,Quit;
    public Updates.Channel HostUpdates,PluginUpdates;
    const int W=316, Header=50, Row=46, Footer=102;
    Component[] items=new Component[0];
    int start, rows, hover=-1, pressed=-1, target=-1;
    const int Folder=-2, Exit=-3;
    const int CheckHost=-4,AutoHost=-5,CheckPlugins=-6;
    bool dragging, light;
    float scale=1;
    Rectangle anchor,area;
    Point origin;
    int BottomY { get { return Header+rows*Row; } }

    public PluginMenu() {
        FormBorderStyle=FormBorderStyle.None;
        ShowInTaskbar=false;
        StartPosition=FormStartPosition.Manual;
        AutoScaleMode=AutoScaleMode.None;
        TopMost=true;
        DoubleBuffered=true;
        Text="TaskbarHost";
        Deactivate+=delegate { Hide(); };
        VisibleChanged+=delegate { if(!Visible) CancelDrag(); };
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys key) {
        if(key==Keys.Escape) { Hide(); return true; }
        return base.ProcessCmdKey(ref msg,key);
    }
    public void Toggle(Rectangle bounds,float dpi,bool bright,Component[] plugins) {
        if(Visible) { Hide(); return; }
        anchor=bounds;
        area=Screen.FromRectangle(anchor).WorkingArea;
        light=bright; scale=dpi; start=0; hover=-1;
        Arrange(plugins);
        int round=2, border=ColorTranslator.ToWin32(light?Color.FromArgb(207,211,218):Color.FromArgb(72,76,84));
        DwmSetWindowAttribute(Handle,33,ref round,4);
        DwmSetWindowAttribute(Handle,34,ref border,4);
        Show();
        Activate();
    }
    public void RefreshItems(Component[] plugins) {
        Invalidate();
        if(!items.SequenceEqual(plugins)) {
            CancelDrag();
            Arrange(plugins);
        }
    }
    void Arrange(Component[] plugins) {
        items=plugins;
        int capacity=Math.Max(1,Math.Min(9,((int)(area.Height/scale)-Header-Footer-20)/Row));
        rows=Math.Max(1,Math.Min(capacity,items.Length));
        start=Math.Min(start,Math.Max(0,items.Length-rows));
        ClientSize=new Size((int)Math.Ceiling(W*scale),(int)Math.Ceiling((BottomY+Footer)*scale));
        int gap=(int)(8*scale);
        Location=new Point(Math.Max(area.Left+gap,Math.Min(anchor.Right-Width,area.Right-Width-gap)),
            anchor.Top>=area.Bottom?area.Bottom-Height-gap:area.Top+gap);
        Invalidate();
    }
    int Hit(Point p) {
        if(!ClientRectangle.Contains(p)) return -1;
        float x=p.X/scale,y=p.Y/scale;
        if(y>=10 && y<40 && x>=214 && x<W-12) return CheckPlugins;
        if(y>=BottomY+8 && y<BottomY+44 && x>=112 && x<W-12)
            return x<210?CheckHost:AutoHost;
        if(y>=BottomY+54 && y<BottomY+Footer-8 && x>=12 && x<W-12)
            return x<194?Folder:Exit;
        if(y<Header || y>=BottomY || items.Length==0) return -1;
        return start+(int)((y-Header)/Row);
    }
    internal static string[] Moved(Component[] list,int from,int to) {
        var names=list.Select(c=>c.Name).ToList();
        string name=names[from];
        names.RemoveAt(from);
        names.Insert(to,name);
        return names.ToArray();
    }
    void CancelDrag() {
        pressed=target=-1; dragging=false; Capture=false;
        Invalidate();
    }
    protected override void OnMouseDown(MouseEventArgs e) {
        if(e.Button!=MouseButtons.Left) return;
        pressed=Hit(e.Location); origin=e.Location;
        if(pressed!=-1) Capture=true;
    }
    protected override void OnMouseMove(MouseEventArgs e) {
        hover=Hit(e.Location);
        if(pressed>=0 && origin.X<scale*(W-65) && Math.Abs(e.Y-origin.Y)>4*scale)
            dragging=true;
        if(dragging) target=Math.Min(start+rows-1,Math.Max(start,hover>=0?hover:
            (e.Y<Header*scale?start:start+rows-1)));
        Cursor=dragging?Cursors.SizeNS:hover==-1?Cursors.Default:Cursors.Hand;
        Invalidate();
    }
    protected override void OnMouseLeave(EventArgs e) { hover=-1; Invalidate(); }
    protected override void OnMouseWheel(MouseEventArgs e) {
        start=Math.Max(0,Math.Min(items.Length-rows,start-Math.Sign(e.Delta)));
        OnMouseMove(e);
    }
    protected override void OnMouseUp(MouseEventArgs e) {
        if(e.Button!=MouseButtons.Left) return;
        int from=pressed,to=Hit(e.Location);
        bool move=dragging;
        CancelDrag();
        if(move) {
            if(to>=0 && to!=from) Reorder(Moved(items,from,to));
        } else if(from==to && to!=-1) {
            if(to>=0) {
                if(origin.X>=scale*(W-65) && e.X>=scale*(W-65)) Switch(items[to].Name);
            }
            else if(to<=CheckHost) {
                var channel=to==CheckPlugins?PluginUpdates:HostUpdates;
                try {
                    if(to==CheckHost || to==CheckPlugins) channel.Run();
                    else HostUpdates.Toggle();
                } catch(Exception error) { channel.Fail(error); }
                Invalidate();
            } else {
                Hide();
                if(to==Folder) OpenFolder(); else Quit();
            }
        }
    }
    static void Box(Graphics g,Color color,float x,float y,float w,float h,float r) {
        using(var path=new GraphicsPath())
        using(var fill=new SolidBrush(color)) {
            float d=2*r;
            path.AddArc(x,y,d,d,180,90);
            path.AddArc(x+w-d,y,d,d,270,90);
            path.AddArc(x+w-d,y+h-d,d,d,0,90);
            path.AddArc(x,y+h-d,d,d,90,90);
            path.CloseFigure();
            g.FillPath(fill,path);
        }
    }
    static void Label(Graphics g,string value,Color color,float size,float x,float y,float width,bool bold=false,bool right=false) {
        using(var font=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
        using(var ink=new SolidBrush(color))
        using(var fmt=new StringFormat { LineAlignment=StringAlignment.Center,Alignment=right?StringAlignment.Far:StringAlignment.Near,
            Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap })
            g.DrawString(value,font,ink,new RectangleF(x,y-14,width,28),fmt);
    }
    protected override void OnPaint(PaintEventArgs e) {
        Graphics g=e.Graphics;
        g.ScaleTransform(scale,scale);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        Color ink=light?Color.FromArgb(28,33,42):Color.WhiteSmoke;
        Color muted=light?Color.FromArgb(97,107,123):Color.FromArgb(178,185,198);
        Color accent=light?Color.FromArgb(0,103,192):Color.FromArgb(99,185,255);
        Color danger=light?Color.FromArgb(174,39,49):Color.FromArgb(255,147,149);
        Color over=Color.FromArgb(18,ink);
        g.Clear(light?Color.FromArgb(247,249,252):Color.FromArgb(36,39,44));
        Label(g,"插件管理",ink,17,15,25,152,true);
        Label(g,PluginUpdates.Status,PluginUpdates.Busy?muted:accent,12,214,25,W-229,right:true);
        if(items.Length==0) Label(g,"插件目录为空",muted,14,101,Header+Row/2,188);
        for(int i=start;i<Math.Min(items.Length,start+rows);i++) {
            var c=items[i];
            int y=Header+(i-start)*Row+Row/2;
            Box(g,dragging && pressed==i?Color.FromArgb(32,accent):hover==i?over:
                light?Color.White:Color.FromArgb(48,52,59),10,y-21,W-20,42,8);
            using(var grip=new SolidBrush(muted))
                for(int k=0;k<6;k++) g.FillEllipse(grip,23+k%2*5,y-6+k/2*5,2.3f,2.3f);
            Label(g,c.Name,c.Enabled?ink:muted,14,42,y,196);
            Box(g,c.Enabled?accent:Color.FromArgb(140,muted),W-61,y-10,38,20,10);
            using(var knob=new SolidBrush(c.Enabled && !light?Color.FromArgb(24,38,55):Color.White))
                g.FillEllipse(knob,W-58+(c.Enabled?18:0),y-7,14,14);
            if(dragging && i==target && i!=pressed)
                Box(g,accent,12,y+(i<pressed?-24:22),W-24,2,1);
        }
        if(items.Length>rows)
            Box(g,muted,W-7,Header+start*rows*Row/(float)items.Length,3,rows*rows*Row/(float)items.Length,1);
        {
            var channel=HostUpdates;
            int y=BottomY+26;
            Label(g,"主程序 "+Updates.Current.ToString(3),ink,12,15,y,102);
            if(hover==CheckHost) Box(g,over,114,y-15,92,30,6);
            Label(g,!channel.Busy && hover==CheckHost?"检查更新":channel.Status,channel.Busy?muted:accent,12,123,y,86);
            Label(g,"自动",muted,12,216,y,36);
            Box(g,channel.Enabled?accent:Color.FromArgb(140,muted),W-61,y-10,38,20,10);
            using(var knob=new SolidBrush(channel.Enabled && !light?Color.FromArgb(24,38,55):Color.White))
                g.FillEllipse(knob,W-58+(channel.Enabled?18:0),y-7,14,14);
        }
        int mid=BottomY+74;
        if(hover==Folder) Box(g,over,12,mid-18,179,36,7);
        if(hover==Exit) Box(g,Color.FromArgb(20,danger),195,mid-18,109,36,7);
        using(var pen=new Pen(ink,1.5f)) {
            pen.LineJoin=LineJoin.Round;
            g.DrawPolygon(pen,new[]{new Point(24,mid-6),new Point(30,mid-6),new Point(32,mid-4),
                new Point(40,mid-4),new Point(40,mid+6),new Point(24,mid+6)});
            g.DrawLine(pen,24,mid-1,40,mid-1);
            pen.Color=danger;
            g.DrawArc(pen,212,mid-6,13,13,-57,294);
            g.DrawLine(pen,218.5f,mid-8,218.5f,mid);
        }
        Label(g,"打开插件目录",ink,13,47,mid,139);
        Label(g,"退出程序",danger,13,232,mid,72);
    }
}
