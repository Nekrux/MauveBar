using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;

namespace MauveBar;

// GDI+ text in a per-pixel-alpha surface must be rendered at the actual pixel size.
// Measuring inside a short layout rectangle can report a truncated width; always
// measure an unconstrained line, and clip only when drawing it.
internal static class LayerText
{
    private static readonly PrivateFontCollection Fonts = new();
    private static readonly FontFamily? Saira = Load();
    private static FontFamily? Load()
    {
        try
        {
            Fonts.AddFontFile(Path.Combine(AppContext.BaseDirectory,"Assets","Fonts","Saira-Regular.ttf"));
            return Fonts.Families.Length>0?Fonts.Families[0]:null;
        }
        catch { return null; }
    }
    public static bool HasSaira => Saira!=null;
    public static Font Font(float size,bool saira=true) =>
        saira&&Saira!=null ? new Font(Saira,size,FontStyle.Regular,GraphicsUnit.Pixel) :
        new Font("Segoe UI",size,FontStyle.Regular,GraphicsUnit.Pixel);
    private static StringFormat Format()
    {
        var f=StringFormat.GenericTypographic;
        f.FormatFlags|=StringFormatFlags.NoWrap|StringFormatFlags.NoClip|StringFormatFlags.MeasureTrailingSpaces;
        return f;
    }
    private static float Width(Graphics g,string value,Font font,StringFormat format)
        => value.Length==0?0:g.MeasureString(value,font,PointF.Empty,format).Width;
    public static float Measure(Graphics g,string value,Font font)
    {
        var saved=g.Save();
        try { g.ResetTransform();g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;using var f=Format();return Width(g,value,font,f); }
        finally { g.Restore(saved); }
    }
    public static RectangleF Pixels(RectangleF r,float scale) => RectangleF.FromLTRB(
        MathF.Round(r.Left*scale),MathF.Round(r.Top*scale),MathF.Round(r.Right*scale),MathF.Round(r.Bottom*scale));
    public static void Draw(Graphics g,string value,Font font,Brush brush,RectangleF rect,
        PlaylistTitleMotion mode=PlaylistTitleMotion.Static,float offset=0,float measured=-1,float gap=24,bool center=false)
    {
        if(rect.Width<=0||rect.Height<=0||value.Length==0)return;
        var saved=g.Save();
        try
        {
            g.ResetTransform();g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            g.SetClip(rect,CombineMode.Intersect);
            using var f=Format();
            float width=measured>=0?measured:Width(g,value,font,f);
            bool moving=PlaylistTitlePolicy.Animates(mode,width,rect.Width);
            if(!moving&&width>rect.Width)
            {
                const string ellipsis="…";
                int[] chars=StringInfo.ParseCombiningCharacters(value);
                int low=0,high=chars.Length;
                while(low<high)
                {
                    int mid=(low+high+1)/2;
                    string candidate=(mid==chars.Length?value:value[..chars[mid]])+ellipsis;
                    if(Width(g,candidate,font,f)<=rect.Width)low=mid;else high=mid-1;
                }
                value=(low==chars.Length?value:value[..chars[low]])+ellipsis;
                width=Width(g,value,font,f);
            }
            float x=rect.Left+(center&&!moving?Math.Max(0,(rect.Width-width)/2):0);
            float y=MathF.Round(rect.Top+(rect.Height-font.GetHeight(g))/2);
            if(moving)x-=offset;
            g.DrawString(value,font,brush,new PointF(x,y),f);
            if(moving&&mode==PlaylistTitleMotion.Loop)
                g.DrawString(value,font,brush,new PointF(x+width+gap,y),f);
        }
        finally { g.Restore(saved); }
    }
    // Windows smoke test: measure in native pixels with a scaled Graphics, then
    // verify that both directions of scrolling actually change visible pixels.
    public static void Check()
    {
        if(!HasSaira)throw new InvalidOperationException("Bundled Saira font unavailable.");
        using var bitmap=new Bitmap(300,80,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g=Graphics.FromImage(bitmap);
        using var f=Font(17);
        g.ScaleTransform(1.25f,1.25f);
        const string title="A very long playlist with a title that cannot fit";
        float w=Measure(g,title,f);var rect=new RectangleF(4,4,125,32);
        if(w<=rect.Width||PlaylistTitlePolicy.Offset(PlaylistTitleMotion.Bounce,w,rect.Width,1900)<=0)
            throw new InvalidOperationException("Marquee measurement failed.");
        int Rendered(float offset,PlaylistTitleMotion motion)
        {
            g.Clear(Color.Transparent);Draw(g,title,f,Brushes.White,rect,motion,offset,w);g.Flush();
            int hash=17,visible=0;
            for(int y=0;y<40;y++)for(int x=0;x<130;x++)
            {var pixel=bitmap.GetPixel(x,y);hash=unchecked(hash*31+pixel.ToArgb());if(pixel.A>0)visible++;}
            if(visible==0)throw new InvalidOperationException("Marquee did not render text.");
            return hash;
        }
        using var pct=Font(12*1.5f);
        if(Measure(g,"100%",pct)>35*1.5f)throw new InvalidOperationException("Volume label has insufficient room.");
        int first=Rendered(0,PlaylistTitleMotion.Bounce);
        if(first==Rendered(27,PlaylistTitleMotion.Bounce)||first==Rendered(27,PlaylistTitleMotion.Loop))
            throw new InvalidOperationException("Marquee pixels did not move.");
    }
}
