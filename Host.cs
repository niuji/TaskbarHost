using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Forms;

class Component : IDisposable {
    public string Name, Version, PathName;
    public Display Value=new Display { text="?" };
    public bool Enabled;
    Process process;
    Task<string> output;
    static string ReadOutput(StreamReader reader) {
        char[] buffer=new char[1024];
        var raw=new StringBuilder();
        int n;
        while((n=reader.Read(buffer,0,buffer.Length))>0) {
            if(raw.Length+n>65536) throw new InvalidDataException("Output too long");
            raw.Append(buffer,0,n);
        }
        var s=raw.ToString().Trim();
        if(s.Length==0 || s.Any(Char.IsControl)) throw new InvalidDataException();
        return s;
    }
    DateTime deadline, next;

    public void Toggle() {
        Enabled=!Enabled;
        Stop(); next=DateTime.MinValue; Value.Dispose(); Value=new Display { text="?" };
    }
    public void Stop() {
        if(process==null) return;
        try { if(!process.HasExited) process.Kill(); process.WaitForExit(500); }
        catch(Exception e) { Host.Log(Name+" stop "+e.Message); }
        process.Dispose(); process=null;
    }
    public void Dispose() {
        Stop();
        Value.Dispose();
        try { File.Delete(PathName); } catch(IOException) {}
    }
    public void Tick() {
        if(!Enabled) return;
        DateTime now=DateTime.UtcNow;
        try {
            if(process==null) {
                if(now<next) return;
                var info=new ProcessStartInfo(PathName) {
                    UseShellExecute=false, RedirectStandardOutput=true, CreateNoWindow=true,
                    StandardOutputEncoding=new UTF8Encoding(false,true)
                };
                process=Process.Start(info);
                var reader=process.StandardOutput;
                output=Task.Run(()=>ReadOutput(reader));
                deadline=now.AddSeconds(3);
                return;
            }
            if(!process.HasExited || !output.IsCompleted) {
                if(now<deadline) return;
                throw new TimeoutException();
            }
            if(process.ExitCode!=0) throw new Exception("exit "+process.ExitCode);
            string raw=output.GetAwaiter().GetResult();
            if(raw!=Value.source) {
                Display updated=Display.Parse(raw);
                Value.Dispose();
                Value=updated;
            }
            next=now.AddSeconds(Value.Interval);
            Stop();
        } catch(Exception e) {
            Value.Dispose(); Value=new Display { text=Name+" ?" };
            Host.Log(Name+" "+e.Message);
            next=now.AddSeconds(10);
            Stop();
        }
    }
}

class Host : ApplicationContext {
    static readonly string root=AppDomain.CurrentDomain.BaseDirectory;
    static readonly string folder=Path.Combine(root,"plugins");
    readonly string cache=Path.Combine(Path.GetTempPath(),"TaskbarHost-"+Guid.NewGuid());
    readonly string settings=Path.Combine(root,"disabled.txt");
    readonly HashSet<string> disabled=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly SortedDictionary<string,Component> active=new SortedDictionary<string,Component>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,string> pending=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    readonly string orderFile=Path.Combine(root,"order.txt");
    readonly List<string> order=new List<string>();
    readonly PluginMenu menu=new PluginMenu();
    readonly Timer timer=new Timer { Interval=250 };
    readonly PanelWindow panel=new PanelWindow();
    int ticks;
    Task<Layout> probe;
    DateTime validUntil;
    Layout layout;
    static bool trace;
    public static void Log(string s) {
        try {
            string file=Path.Combine(root,"host.log");
            if(File.Exists(file) && new FileInfo(file).Length>512000) File.Delete(file);
            File.AppendAllText(file,DateTime.Now.ToString("HH:mm:ss.fff")+" "+s+Environment.NewLine);
        } catch(Exception) {}
    }
    void Scan() {
        Directory.CreateDirectory(folder);
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string file in Directory.GetFiles(folder,"*.exe")) {
            if(!Path.GetExtension(file).Equals(".exe",StringComparison.OrdinalIgnoreCase)) continue;
            string name=Path.GetFileNameWithoutExtension(file);
            seen.Add(name);
            try {
                byte[] bytes;
                using(var f=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                    if(f.Length>16777216) throw new InvalidDataException("over 16 MiB");
                    using(var reader=new BinaryReader(f)) bytes=reader.ReadBytes((int)f.Length);
                }
                string hash;
                using(var sha=System.Security.Cryptography.SHA256.Create()) hash=Convert.ToBase64String(sha.ComputeHash(bytes));
                Component old;
                string prev;
                if(active.TryGetValue(name,out old) && old.Version==hash) { pending.Remove(name); continue; }
                if(!pending.TryGetValue(name,out prev) || prev!=hash) { pending[name]=hash; continue; }
                string path=Path.Combine(cache,Guid.NewGuid()+".exe");
                File.WriteAllBytes(path,bytes);
                if(old!=null) old.Dispose();
                active[name]=new Component { Name=name,Version=hash,PathName=path,Enabled=!disabled.Contains(name) };
                pending.Remove(name);
                Log((old==null?"load ":"replace ")+name);
            } catch(Exception e) { pending.Remove(name); Log(name+" scan "+e.Message); }
        }
        foreach(string name in pending.Keys.Where(k=>!seen.Contains(k)).ToArray()) pending.Remove(name);
        foreach(string name in active.Keys.Where(k=>!seen.Contains(k)).ToArray()) {
            active[name].Dispose(); active.Remove(name); Log("remove "+name);
        }
    }
    Component[] Ordered() {
        return active.Values.OrderBy(c=>{
            int index=order.FindIndex(n=>String.Equals(n,c.Name,StringComparison.OrdinalIgnoreCase));
            return index<0?int.MaxValue:index;
        }).ToArray();
    }
    void Save(string path,IEnumerable<string> values) {
        try { File.WriteAllLines(path,values); }
        catch(Exception e) { Log(e.Message); MessageBox.Show("设置仅本次生效，无法写入 "+path,"TaskbarHost"); }
    }
    Host(System.Threading.EventWaitHandle openMenu,bool delayUpdates) {
        Directory.CreateDirectory(cache);
        if(File.Exists(settings)) disabled.UnionWith(File.ReadAllLines(settings));
        if(File.Exists(orderFile)) order.AddRange(File.ReadAllLines(orderFile));
        panel.Clicked=delegate(Rectangle anchor,float scale,bool light) {
            menu.Toggle(anchor,scale,light,Ordered());
        };
        menu.Switch=delegate(string name) {
            Component current;
            if(!active.TryGetValue(name,out current)) return;
            current.Toggle();
            if(current.Enabled) disabled.Remove(name);
            else disabled.Add(name);
            Save(settings,disabled);
        };
        menu.Reorder=delegate(string[] names) {
            order.Clear();
            order.AddRange(names);
            menu.RefreshItems(Ordered());
            Save(orderFile,order);
        };
        menu.OpenFolder=delegate {
            try {
                Directory.CreateDirectory(folder);
                Process.Start("explorer.exe","\""+folder+"\"");
            } catch(Exception e) { MessageBox.Show(e.Message,"TaskbarHost"); }
        };
        menu.Quit=delegate { ExitThread(); };
        menu.HostUpdates=new Updates.Channel(root,false,delayUpdates);
        menu.PluginUpdates=new Updates.Channel(root,true,delayUpdates);
        timer.Tick+=delegate {
            try {
                if(!trace) {
                    var package=menu.HostUpdates.Poll();
                    menu.PluginUpdates.Poll();
                    if(package!=null && !menu.Visible && !menu.PluginUpdates.Busy) {
                        try { Updates.Launch(package); }
                        catch(Exception e) { menu.HostUpdates.Discard(); menu.HostUpdates.Fail(e); return; }
                        ExitThread();
                        return;
                    }
                }
                if(ticks++%4==0) Scan();
                foreach(var c in active.Values) c.Tick();
                if(probe!=null && probe.IsCompleted) {
                    layout=probe.Status==TaskStatus.RanToCompletion ? probe.Result : null;
                    validUntil=DateTime.UtcNow.AddSeconds(1);
                    probe=null;
                }
                if(probe==null) probe=Task.Run(()=>Layout.Read());
                var items=Ordered();
                if(openMenu.WaitOne(0) && !menu.Visible) {
                    var work=Screen.PrimaryScreen.WorkingArea;
                    var anchor=new Rectangle(work.Right,work.Bottom,0,0);
                    float scale=layout==null?1:layout.Scale;
                    menu.Toggle(anchor,scale,PanelWindow.LightTheme(),items);
                }
                if(menu.Visible) menu.RefreshItems(items);
                panel.Update(DateTime.UtcNow<validUntil?layout:null,items.Where(c=>c.Enabled).ToArray(),trace,menu.Visible);
            } catch(Exception e) { panel.Close(); Log(e.Message); }
        };
        timer.Start();
    }
    protected override void ExitThreadCore() {
        timer.Stop(); panel.Shutdown();
        menu.HostUpdates.Discard();
        menu.Dispose();
        foreach(var c in active.Values) c.Dispose();
        try { Directory.Delete(cache); } catch(IOException) {}
        Log("exit"); base.ExitThreadCore();
    }
    [DllImport("user32")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("kernel32")] static extern uint SetErrorMode(uint flags);
    [STAThread] static void Main(string[] args) {
        SetErrorMode(0x8003);
        if(args.Length>0 && args[0]=="--install") {
            try { Updates.Install(args); } catch(Exception e) { Log(e.Message); }
            return;
        }
        Updates.Cleanup(args);
        SetProcessDpiAwarenessContext(new IntPtr(-4));
        bool first;
        using(var openMenu=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset,"Local\\TaskbarHost956.Menu"))
        using(var mutex=new System.Threading.Mutex(true,"Local\\TaskbarHost956",out first)) {
            if(!first) { openMenu.Set(); return; }
            trace=args.Contains("--trace");
            Application.EnableVisualStyles();
            var host=new Host(openMenu,args.Contains("--rollback"));
            Timer stop=new Timer();
            int seconds;
            if(trace && args.Length==2 && int.TryParse(args[1],out seconds)) {
                stop.Interval=seconds*1000; stop.Tick+=delegate { host.ExitThread(); }; stop.Start();
            }
            Application.Run(host);
            GC.KeepAlive(stop);
        }
    }
}

class Layout {
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int L,T,R,B; }
    [DllImport("user32")] public static extern IntPtr FindWindow(string cls,string title);
    [DllImport("user32")] public static extern bool GetWindowRect(IntPtr h,out Rect r);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] static extern uint GetDpiForWindow(IntPtr h);
    public IntPtr Bar;
    public Rect Bounds;
    readonly List<Tuple<int,int>> gaps=new List<Tuple<int,int>>();
    static readonly int ownPid=Process.GetCurrentProcess().Id;
    public bool Place(int width,out int left,out int right) {
        int pad=(int)Math.Ceiling(6*Scale);
        for(int i=gaps.Count-1;i>=0;i--) {
            var gap=gaps[i];
            if(gap.Item2-gap.Item1<width+2*pad) continue;
            left=gap.Item1; right=gap.Item2-pad;
            return true;
        }
        left=right=0;
        return false;
    }
    public float Scale;
    // The host runs one probe at a time. Keep only the taskbar root between probes.
    static AutomationElement taskbar;
    static IntPtr taskbarHandle;
    public static Layout Read() {
        var h=FindWindow("Shell_TrayWnd",null);
        Rect b;
        if(h!=taskbarHandle) taskbar=null;
        if(h==IntPtr.Zero || !IsWindowVisible(h) || !GetWindowRect(h,out b) || b.R-b.L<b.B-b.T) return null;
        if(taskbar==null) {
            taskbar=AutomationElement.FromHandle(h);
            taskbarHandle=h;
        }
        try {
            var result=ReadElements(taskbar,h,b);
            if(result==null) taskbar=null;
            return result;
        } catch {
            // Explorer can invalidate a provider even when the HWND is reused.
            taskbar=null;
            throw;
        }
    }
    static Layout ReadElements(AutomationElement a,IntPtr h,Rect b) {
        var occupied=new List<Tuple<int,int>>();
        bool start=false; int tray=b.R;
        var cache=new CacheRequest { AutomationElementMode=AutomationElementMode.None }; {
            cache.Add(AutomationElement.ProcessIdProperty);
            cache.Add(AutomationElement.ClassNameProperty);
            cache.Add(AutomationElement.AutomationIdProperty);
            cache.Add(AutomationElement.BoundingRectangleProperty);
            using(cache.Activate())
            foreach(AutomationElement el in a.FindAll(TreeScope.Descendants,Condition.TrueCondition)) {
                var c=el.Cached;
                string cls=c.ClassName??"";
                var r=c.BoundingRectangle;
                if(r.IsEmpty || r.Width<=0 || r.Bottom<=b.T || r.Top>=b.B ||
                   cls=="Windows.UI.Input.InputSite.WindowClass" || c.AutomationId=="TaskbarFrame" ||
                   c.ProcessId==ownPid || r.Right<=b.L || r.Left>=b.R) continue;
                if(c.AutomationId=="StartButton") start=true;
                if(cls=="TrayNotifyWnd" || cls.StartsWith("SystemTray.")) tray=Math.Min(tray,(int)Math.Floor(r.Left));
                occupied.Add(Tuple.Create((int)Math.Floor(r.Left),(int)Math.Ceiling(r.Right)));
            }
        }
        if(!start || tray<=b.L || tray>=b.R) return null;
        var result=new Layout { Bar=h,Bounds=b,Scale=GetDpiForWindow(h)/96f };
        int x=b.L;

        foreach(var range in occupied.OrderBy(v=>v.Item1)) {
            int end=Math.Min(tray,range.Item1);
            if(end>x) result.gaps.Add(Tuple.Create(x,end));
            if(end==tray) break;
            x=Math.Max(x,range.Item2);
        }
        return result.Scale>0 ? result : null;
    }
}

class PanelWindow : NativeWindow {
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,int flags);

    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h,IntPtr pid);
    [DllImport("kernel32")] static extern uint GetCurrentThreadId();
    [DllImport("user32")] static extern bool AttachThreadInput(uint from,uint to,bool attach);
    [StructLayout(LayoutKind.Sequential)]
    struct Blend { public byte Op,Flags,Opacity,Format; }
    [DllImport("user32",SetLastError=true)]
    static extern bool UpdateLayeredWindow(IntPtr hwnd,IntPtr dst,IntPtr pos,ref Size size,
        IntPtr src,ref Point origin,uint key,ref Blend blend,uint flags);
    [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32")] static extern bool DeleteDC(IntPtr dc);
    public Action<Rectangle,float,bool> Clicked;
    readonly Component[] fallback={new Component { Name="TaskbarHost",Value=Launcher() }};
    internal static Display Launcher() {
        return new Display {
            icon="launcher", source="launcher", segments=new Segment[0],
            tooltip=new TooltipContent { text="点击打开菜单", hideIcon=true }
        };
    }
    Rectangle anchor;
    float dpiScale;
    protected override void WndProc(ref Message m) {
        if(m.Msg==0x20) { // WM_SETCURSOR: keep the normal pointer over the panel.
            Cursor.Current=Cursors.Arrow;
            m.Result=(IntPtr)1;
            return;
        }
        if(m.Msg==0x21) { m.Result=(IntPtr)3; return; } // MA_NOACTIVATE
        if(m.Msg==0x201) { // WM_LBUTTONDOWN
            tip.ResetTip();
            if(Clicked!=null) Clicked(anchor,dpiScale,light);
            return;
        }
        base.WndProc(ref m);
    }
    IntPtr parent;
    Font font;
    string label,last;
    bool light;

    readonly HoverTip tip=new HoverTip();
    public void Shutdown() {
        Close();
        tip.Dispose();
        if(font!=null) font.Dispose();
    }
    int labelWidth;

    static void DrawMouse(Graphics g, Brush ink, float x, float center, float scale) {
        var state=g.Save();
        g.TranslateTransform(x,center);
        g.ScaleTransform(scale,scale);
        g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using(var pen=new Pen(ink,1.4f))
        using(var path=new System.Drawing.Drawing2D.GraphicsPath()) {
            path.AddArc(1,-8,11,11,180,180);
            path.AddArc(1,-3,11,11,0,180);
            path.CloseFigure();
            g.DrawPath(pen,path);
            pen.StartCap=pen.EndCap=System.Drawing.Drawing2D.LineCap.Round;
            g.DrawLine(pen,6.5f,-4.5f,6.5f,-1.5f);
        }
        g.Restore(state);
    }

    internal static void DrawIcon(Graphics g,IconSegment d,Brush ink,float x,float center,float scale) {
        if(d.icon=="mouse") { DrawMouse(g,ink,x+1.5f*scale,center,scale); return; }
        if(d.image!=null) {
            g.DrawImage(d.image,new RectangleF(x,center-8*scale,16*scale,16*scale));
            return;
        }
        var state=g.Save();
        g.TranslateTransform(x,center);
        g.ScaleTransform(scale,scale);
        g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using(var pen=new Pen(ink,1.3f)) {
            if(d.icon=="launcher") {
                pen.Width=1.45f;
                pen.StartCap=pen.EndCap=System.Drawing.Drawing2D.LineCap.Round;
                pen.LineJoin=System.Drawing.Drawing2D.LineJoin.Round;
                for(int i=0;i<3;i++)
                    g.DrawRectangle(pen,1.5f+i%2*8,-6.5f+i/2*8,5,5);
                g.DrawLine(pen,9.5f,4,14.5f,4);
                g.DrawLine(pen,12,1.5f,12,6.5f);
            } else if(d.icon=="battery") {
                g.DrawRectangle(pen,1,-4,12,8);
                g.FillRectangle(ink,14,-2,2,4);
            } else {
                g.DrawRectangle(pen,3,-5,10,10);
                g.FillRectangle(ink,6,-2,4,4);
                for(int i=-3;i<=3;i+=3) {
                    g.DrawLine(pen,8+i,-7,8+i,-5);
                    g.DrawLine(pen,8+i,5,8+i,7);
                    g.DrawLine(pen,1,i,3,i);
                    g.DrawLine(pen,13,i,15,i);
                }
            }
        }
        g.Restore(state);
    }

    internal static int Render(Graphics g, Component[] items, Font font, float scale, bool light, bool paint) {
        Color ink=light?Color.Black:Color.White;
        float x=3*scale, center=(int)(28*scale)/2f;
        using(var bold=new Font(font,FontStyle.Bold))
        using(var format=new StringFormat(StringFormat.GenericTypographic)) {
            format.LineAlignment=StringAlignment.Center;
            format.FormatFlags|=StringFormatFlags.MeasureTrailingSpaces;
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            Action<string,Color,bool> write=(text,color,strong)=>{
                if(String.IsNullOrEmpty(text)) return;
                Font face=strong?bold:font;
                if(paint) using(var brush=new SolidBrush(color))
                    g.DrawString(text,face,brush,new PointF(x,center),format);
                x+=g.MeasureString(text,face,PointF.Empty,format).Width;
            };
            for(int i=0;i<items.Length;i++) {
                if(i>0) write("   ·   ",ink,false);
                Display d=items[i].Value;
                d.left=x;
                if(d.icon!=null) {
                    if(paint) DrawIcon(g,d,light?Brushes.Black:Brushes.White,x,center,scale);
                    x+=16*scale;
                    if(!String.IsNullOrEmpty(d.text) || d.segments.Length>0) x+=4*scale;
                }
                Color color=d.Resolve(light,ink);
                write(d.text,color,d.bold);
                if(d.segments!=null) foreach(var part in d.segments)
                    write(part.text,part.Resolve(light,color),part.bold);
                if(d.progress.HasValue) {
                    if(x>d.left) x+=4*scale;
                    if(paint) {
                        using(var track=new SolidBrush(Color.FromArgb(60,ink)))
                            g.FillRectangle(track,x,center-2*scale,40*scale,4*scale);
                        using(var fill=new SolidBrush(color))
                            g.FillRectangle(fill,x,center-2*scale,(float)d.progress.Value*0.4f*scale,4*scale);
                    }
                    x+=40*scale;
                }
                d.right=x;
            }
        }
        return (int)Math.Ceiling(x+3*scale);
    }

    void PaintLabel(Component[] items,Size size,float scale,bool darkInk) {
        using(var bitmap=new Bitmap(size.Width,size.Height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb)) {
            using(var g=Graphics.FromImage(bitmap)) {
                // Layered windows pass fully transparent pixels through to Explorer.
                g.Clear(Color.FromArgb(1,0,0,0));
                Render(g,items,font,scale,darkInk,true);
            }
            var dc=CreateCompatibleDC(IntPtr.Zero);
            if(dc==IntPtr.Zero) throw new InvalidOperationException("CreateCompatibleDC");
            IntPtr bits=IntPtr.Zero, old=IntPtr.Zero;
            try {
                bits=bitmap.GetHbitmap(Color.FromArgb(0));
                old=SelectObject(dc,bits);
                var origin=Point.Empty;
                var blend=new Blend {Opacity=255,Format=1}; // AC_SRC_ALPHA
                if(old==IntPtr.Zero || !UpdateLayeredWindow(Handle,IntPtr.Zero,IntPtr.Zero,
                    ref size,dc,ref origin,0,ref blend,2))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            } finally {
                if(old!=IntPtr.Zero) SelectObject(dc,old);
                if(bits!=IntPtr.Zero) DeleteObject(bits);
                DeleteDC(dc);
            }
        }
    }
    public void Close() {
        if(Handle!=IntPtr.Zero) DestroyHandle();
        tip.ResetTip();
        label=last=null;
    }
    internal static bool LightTheme() {
        return Equals(1,Microsoft.Win32.Registry.GetValue(
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","SystemUsesLightTheme",1));
    }
    public void Update(Layout l,Component[] items,bool trace,bool menuOpen) {
        Layout.Rect b;
        if(items.Length==0) items=fallback;
        if(l==null || Layout.FindWindow("Shell_TrayWnd",null)!=l.Bar ||
            !Layout.GetWindowRect(l.Bar,out b) || !b.Equals(l.Bounds)) { Close(); return; }
        float size=13*l.Scale;
        if(font==null || font.Size!=size) {
            if(font!=null) font.Dispose();
            font=new Font("Microsoft YaHei UI",size,FontStyle.Regular,GraphicsUnit.Pixel);
            label=null;
        }
        string s=string.Join("\0",items.Select(c=>c.Name+"\0"+(c.Value.source??c.Value.text)));
        if(label!=s || items.Any(c=>c.Value.right==0)) {
            using(var probe=new Bitmap(1,1))
            using(var g=Graphics.FromImage(probe))
                labelWidth=Render(g,items,font,l.Scale,true,false);
        }
        int w=labelWidth;
        int height=(int)(28*l.Scale);
        int left,right,y=b.T+(b.B-b.T-height)/2;
        if(!l.Place(w,out left,out right)) {
            if(items==fallback) Close();
            else Update(l,fallback,trace,menuOpen);
            return;
        }
        if(y<b.T) { Close(); return; }
        int x=right-w;
        bool darkInk=LightTheme();
        if(parent!=l.Bar) Close();
        if(Handle==IntPtr.Zero) {
            parent=l.Bar;
            CreateHandle(new CreateParams { Parent=parent,Style=0x44000000,ExStyle=0x08080080,Width=w,Height=height });
            AttachThreadInput(GetCurrentThreadId(),GetWindowThreadProcessId(parent,IntPtr.Zero),false);
        }
        if(label!=s || light!=darkInk) {
            PaintLabel(items,new Size(w,height),l.Scale,darkInk);
            label=s; light=darkInk;
        }
        if(!SetWindowPos(Handle,IntPtr.Zero,x-b.L,y-b.T,w,height,0x50)) { Close(); return; }
        anchor=new Rectangle(x,y,w,height);
        dpiScale=l.Scale;
        if(menuOpen) tip.ResetTip();
        else tip.Track(l,anchor,items,darkInk);
        Layout.Rect actual;
        if(trace && Layout.GetWindowRect(Handle,out actual)) {
            var line=String.Format("gap from {0} child [{1},{2},{3},{4}] dpi {5} darkInk {6} {7}",
                left,actual.L,actual.T,actual.R,actual.B,l.Scale*96,darkInk,string.Join(" | ",items.Select(c=>c.Name+"="+c.Value.text)));
            if(line!=last) Host.Log(line);
            last=line;
        }
    }
}
