using System;
using System.IO;
using System.Drawing;
using System.Runtime.Serialization;

class DisplayTests {
    static void Check(bool ok,string name) {
        if(!ok) throw new Exception(name);
    }
    static void Reject(string raw) {
        try { using(var d=Display.Parse(raw)) {} }
        catch(InvalidDataException) { return; }
        catch(SerializationException) { return; }
        throw new Exception("Accepted "+raw);
    }
    [STAThread] static void Main(string[] args) {
        UpdateTests.Run();
        using(var launcher=PanelWindow.Launcher())
        using(var card=HoverTip.RenderCard(launcher,2,true,720))
        using(var plain=Display.Parse("{\"text\":\"X\",\"tooltip\":{\"text\":\"点击打开菜单\"}}"))
        using(var expected=HoverTip.RenderCard(plain,2,true,720)) {
            Check(launcher.tooltip.text==plain.tooltip.text && launcher.tooltip.title==null &&
                card.Size==expected.Size,"Text-only launcher tooltip");
        }
        var plugins=new[]{new Component{Name="Mouse",Enabled=true},
            new Component{Name="Clock"},new Component{Name="CPU",Enabled=true}};
        Check(String.Join(",",PluginMenu.Moved(plugins,0,2))=="Clock,CPU,Mouse","Drag down");
        Check(String.Join(",",PluginMenu.Moved(plugins,2,0))=="CPU,Mouse,Clock","Drag up");
        Check(String.Join(",",PluginMenu.Moved(plugins,1,1))=="Mouse,Clock,CPU","No change");
        Reject("12:34:56");
        Reject("?");
        Reject("\"Hello\"");
        Reject("[{\"text\":\"A\"}]");
        Reject("{}");
        Reject("{\"text\":\"X\",\"tooltip\":\"old\"}");
        Reject("{\"text\":\"X\",\"tooltip\":{\"title\":\"empty\"}}");
        Reject("{\"text\":\"X\",\"tooltip\":{\"text\":\"ok\",\"iconColor\":\"bad\"}}");
        Reject("{\"text\":\"A\"}{\"text\":\"B\"}");
        Reject("{\"refresh\":0,\"text\":\"X\"}");
        Reject("{\"progress\":101}");
        Reject("{\"text\":\"test\",\"color\":\"invalid\"}");
        Reject("{\"icon\":\"data:image/png;base64,AAAA\"}");
        Reject("{\"icon\":\"<svg><script/></svg>\"}");
        Reject("{\"text\":");
        using(var png=new Bitmap(8,8))
        using(var stream=new MemoryStream()) {
            png.SetPixel(1,1,Color.Red);
            png.Save(stream,System.Drawing.Imaging.ImageFormat.Png);
            using(var d=Display.Parse("{\"icon\":\"data:image/png;base64,"+Convert.ToBase64String(stream.ToArray())+"\"}"))
                Check(d.image.GetPixel(1,1).R==255,"PNG");
        }
        using(var clock=Display.Parse("{\"text\":\"12:34:56\"}"))
        using(var low=Display.Parse(Mouse.Format("20%")))
        using(var normal=Display.Parse(Mouse.Format("21%")))
        using(var missing=Display.Parse(Mouse.Format(null)))
        using(var mixed=Display.Parse("{\"icon\":\"cpu\",\"segments\":[{\"text\":\"CPU \"},{\"text\":\"42%\",\"color\":\"#3998FF\",\"bold\":true}],\"progress\":42}"))
        using(var svg=Display.Parse("{\"icon\":\"<svg viewBox='0 0 24 24'><circle cx='12' cy='12' r='10' fill='#22AA66'/><path d='M6 12 L18 12' stroke='#FFFFFF'/></svg>\",\"text\":\"SVG\"}"))
        using(var font=new Font("Microsoft YaHei UI",19.5f,FontStyle.Regular,GraphicsUnit.Pixel))
        using(var bitmap=new Bitmap(720,84))
        using(var g=Graphics.FromImage(bitmap)) {
            Check(clock.text=="12:34:56" && clock.Interval==0.7,"Minimal JSON output");
            Check(low.Interval==30 && low.tooltip.text.Contains("20%") && low.icon=="mouse","Mouse fields");
            Check(low.tooltip.icon=="battery" && low.tooltip.title=="无线鼠标","Tooltip fields");
            Check(low.tooltip.color==low.color && low.tooltip.darkIconColor==low.darkColor,"Warning colors");
            Check(normal.tooltip.icon=="mouse" && normal.tooltip.iconColor!=missing.tooltip.iconColor,"State colors");
            Check(normal.color==null && missing.text=="?" && missing.color==null,"Mouse fallback");
            Check(svg.image.GetPixel(32,22).G>100,"SVG");
            var items=Array.ConvertAll(new[]{clock,low,normal,missing,mixed,svg},d=>new Component { Value=d });
            for(int i=0;i<2;i++) {
                g.ResetTransform();
                g.TranslateTransform(0,i*42);
                g.FillRectangle(i==0?Brushes.White:Brushes.Black,0,0,720,42);
                int width=PanelWindow.Render(g,items,font,1.5f,i==0,false);
                Check(width==PanelWindow.Render(g,items,font,1.5f,i==0,true),"Width");
                Check(mixed.left>missing.right && mixed.right-mixed.left>100,"Segment layout");
                Check(HoverTip.HitTest(items,(int)low.left+4).Value==low,"Icon tooltip");
                Check(HoverTip.HitTest(items,(int)normal.right-3).Value==normal,"Text tooltip");
                foreach(var sample in new[]{missing,low,normal})
                using(var card=HoverTip.RenderCard(sample,1.5f,i==0,720)) {
                    Check(card.Height>=78 && card.Width<720,"Tooltip size");
                    if(args.Length>0) card.Save(args[0]+i+sample.tooltip.iconColor+".png",System.Drawing.Imaging.ImageFormat.Png);
                }
                Check(HoverTip.HitTest(items,(int)low.right+2)==null,"Separator tooltip");
                bool red=false;
                for(int x=0;x<width;x++) for(int y=0;y<42;y++) {
                    Color pixel=bitmap.GetPixel(x,i*42+y);
                    if(pixel.R-pixel.G>70) {
                        Check(x>low.left+24 && x<low.right,"Warning color leaked");
                        red=true;
                    }
                }
                Check(red,"Missing warning color");
            }
            if(args.Length>0) bitmap.Save(args[0],System.Drawing.Imaging.ImageFormat.Png);
        }
        Console.WriteLine("Display tests passed.");
    }
}
