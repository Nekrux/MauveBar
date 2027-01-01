using System;
using System.Drawing;

namespace MauveBar;

internal enum AccentMode { Mauve, Cover, Neutral }
internal enum WidgetLayoutMode { Fixed, AutoFit, Compact }
internal static class AppearancePolicy
{
    public static readonly Color Mauve=Color.FromArgb(203,166,247);
    public static Color Accent(AccentMode mode,Color? cover) => mode switch
    {
        AccentMode.Neutral=>Color.FromArgb(222,224,237),
        AccentMode.Cover=>cover??Mauve,
        _=>Mauve
    };
    public static Color FromCover(ReadOnlySpan<Color> colors)
    {
        double r=0,g=0,b=0,total=0;
        foreach(var c in colors)
        {
            if(c.A<128)continue;
            double hi=Math.Max(c.R,Math.Max(c.G,c.B)),lo=Math.Min(c.R,Math.Min(c.G,c.B));
            double chroma=(hi-lo)/255.0;
            double weight=chroma*chroma*(.4+hi/255.0);
            if(chroma<.10)continue;
            r+=weight*c.R;g+=weight*c.G;b+=weight*c.B;total+=weight;
        }
        if(total<.15)return Mauve;
        r/=total;g/=total;b/=total;
        double max=Math.Max(r,Math.Max(g,b)),min=Math.Min(r,Math.Min(g,b));
        if(max-min<15)return Mauve;
        // Keep the hue, but lift it into a pale, readable range on dark surfaces.
        int Lift(double v)=>(int)Math.Round(155+90*(v-min)/(max-min));
        return Color.FromArgb(Lift(r),Lift(g),Lift(b));
    }
    public static int Width(WidgetLayoutMode mode,int configured,float textWidth,int visualizerWidth,int coverSize,bool visualizer)
    {
        configured=Math.Clamp(configured,240,560);
        if(mode==WidgetLayoutMode.Fixed)return configured;
        if(mode==WidgetLayoutMode.Compact)return Math.Min(configured,300);
        int fixedWidth=coverSize+116+(visualizer?visualizerWidth:0);
        return Math.Clamp(fixedWidth+(int)Math.Ceiling(Math.Clamp(textWidth,75,240)),240,configured);
    }
}
