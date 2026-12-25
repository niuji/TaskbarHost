using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Bitmap=System.Drawing.Bitmap;

static class IconImage {
    const string Png="data:image/png;base64,";
    const string Svg="data:image/svg+xml;base64,";

    internal static Bitmap Load(string icon) {
        if(icon.StartsWith(Svg,StringComparison.Ordinal))
            return Vector(Encoding.UTF8.GetString(Convert.FromBase64String(icon.Substring(Svg.Length))));
        if(icon.StartsWith("<svg",StringComparison.Ordinal)) return Vector(icon);
        if(!icon.StartsWith(Png,StringComparison.Ordinal)) throw new InvalidDataException("Unknown icon");
        byte[] bytes=Convert.FromBase64String(icon.Substring(Png.Length));
        if(bytes.Length<24 || !bytes.Take(8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}))
            throw new InvalidDataException("Invalid PNG");
        for(int i=16;i<=20;i+=4)
            if(bytes[i]!=0 || bytes[i+1]!=0 || bytes[i+2]*256+bytes[i+3]>512)
                throw new InvalidDataException("PNG too large");
        using(var stream=new MemoryStream(bytes))
        using(var image=new Bitmap(stream)) return new Bitmap(image);
    }

    static Brush Paint(XElement node,string key,string fallback) {
        string value=(string)node.Attribute(key)??fallback;
        if(value=="none") return null;
        var c=Segment.Ink(value,System.Drawing.Color.Black);
        return new SolidColorBrush(Color.FromRgb(c.R,c.G,c.B));
    }

    // Only draw local geometry. No external resources, XAML or script execution.
    static Bitmap Vector(string xml) {
        XElement root;
        using(var reader=XmlReader.Create(new StringReader(xml),new XmlReaderSettings {
            DtdProcessing=DtdProcessing.Prohibit, XmlResolver=null
        })) root=XElement.Load(reader);
        if(root.Name.LocalName!="svg" || !root.HasElements || root.Elements().Count()>64)
            throw new InvalidDataException("Expected SVG shapes");
        Rect box=Rect.Parse((string)root.Attribute("viewBox")??"0 0 24 24");
        if(!(box.Width>0 && box.Height>0)) throw new InvalidDataException("Invalid viewBox");
        var visual=new DrawingVisual();
        double scale=64/Math.Max(box.Width,box.Height);
        using(var dc=visual.RenderOpen()) {
            dc.PushTransform(new MatrixTransform(scale,0,0,scale,
                32-(box.X+box.Width/2)*scale,32-(box.Y+box.Height/2)*scale));
            foreach(var n in root.Elements()) {
                Geometry shape;
                switch(n.Name.LocalName) {
                    case "path": shape=Geometry.Parse((string)n.Attribute("d")); break;
                    case "rect": shape=new RectangleGeometry(new Rect((double?)n.Attribute("x")??0,
                        (double?)n.Attribute("y")??0,(double)n.Attribute("width"),(double)n.Attribute("height")),
                        (double?)n.Attribute("rx")??0,(double?)n.Attribute("ry")??0); break;
                    case "circle":
                        double r=(double)n.Attribute("r");
                        shape=new EllipseGeometry(new Point((double?)n.Attribute("cx")??0,(double?)n.Attribute("cy")??0),r,r);
                        break;
                    default: throw new InvalidDataException("Unsupported SVG element");
                }
                var stroke=Paint(n,"stroke","none");
                dc.DrawGeometry(Paint(n,"fill","#000000"),stroke==null?null:
                    new Pen(stroke,(double?)n.Attribute("stroke-width")??1),shape);
            }
            dc.Pop();
        }
        var target=new RenderTargetBitmap(64,64,96,96,PixelFormats.Pbgra32);
        target.Render(visual);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(target));
        using(var stream=new MemoryStream()) {
            encoder.Save(stream);
            stream.Position=0;
            using(var image=new Bitmap(stream)) return new Bitmap(image);
        }
    }
}
