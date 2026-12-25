using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;

public class Segment {
    public string text, color, darkColor;
    public bool bold;
    internal static Color Ink(string value, Color fallback) {
        if(value==null) return fallback;
        if(!Regex.IsMatch(value,@"\A#[0-9a-fA-F]{6}\z")) throw new InvalidDataException("Expected #RRGGBB");
        return ColorTranslator.FromHtml(value);
    }
    internal Color Resolve(bool light, Color fallback) {
        return Ink(light?color:darkColor??color,fallback);
    }
    internal void Check() {
        Ink(color,Color.Black);
        Ink(darkColor,Color.Black);
        if(text!=null && text.Any(Char.IsControl)) throw new InvalidDataException("Invalid text");
    }
}

public class IconSegment : Segment {
    public string icon;
    internal Bitmap image;
    internal void LoadIcon() {
        if(icon!=null && icon!="mouse" && icon!="battery" && icon!="cpu") {
            image=IconImage.Load(icon);
            icon="custom";
        }
    }
}

public class TooltipContent : IconSegment {
    internal bool hideIcon;
    public string title, iconColor, darkIconColor;
    internal void Validate() {
        Check();
        Ink(iconColor,Color.Black);
        Ink(darkIconColor,Color.Black);
        if(String.IsNullOrWhiteSpace(text) || text.Length>200 ||
            (title!=null && (title.Length>60 || title.Any(Char.IsControl))))
            throw new InvalidDataException("Invalid tooltip");
    }
}

public class Display : IconSegment, IDisposable {
    public TooltipContent tooltip;
    public Segment[] segments;
    public double? progress, refresh;
    internal string source;
    internal float left, right;
    internal double Interval { get { return refresh??0.7; } }
    public void Dispose() {
        if(image!=null) image.Dispose();
        if(tooltip!=null && tooltip.image!=null) tooltip.image.Dispose();
    }

    internal static Display Parse(string s) {
        if(!s.StartsWith("{",StringComparison.Ordinal) || !s.EndsWith("}",StringComparison.Ordinal))
            throw new InvalidDataException("Expected one JSON object");
        Display d;
        using(var stream=new MemoryStream(Encoding.UTF8.GetBytes(s)))
            d=(Display)new DataContractJsonSerializer(typeof(Display)).ReadObject(stream);
        d.source=s;
        d.Check();
        if(d.refresh.HasValue && !(d.refresh>=0.25 && d.refresh<=86400))
            throw new InvalidDataException("Invalid refresh");
        if(d.progress.HasValue && !(d.progress>=0 && d.progress<=100))
            throw new InvalidDataException("Invalid progress");
        if(d.tooltip!=null) d.tooltip.Validate();
        if(d.segments==null) d.segments=new Segment[0];
        if(d.segments.Length>16) throw new InvalidDataException("Too many segments");
        int length=(d.text??"").Length;
        foreach(var part in d.segments) {
            if(part==null || String.IsNullOrEmpty(part.text)) throw new InvalidDataException("Empty segment");
            part.Check();
            length+=part.text.Length;
        }
        if(length>96 || (length==0 && d.icon==null && !d.progress.HasValue))
            throw new InvalidDataException("Invalid display length");
        try {
            d.LoadIcon();
            if(d.tooltip!=null) d.tooltip.LoadIcon();
        } catch { d.Dispose(); throw; }
        return d;
    }
}
