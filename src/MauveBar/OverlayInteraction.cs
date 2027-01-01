using System;

namespace MauveBar;

// Zero is the forward/backward animation, so existing settings migrate safely.
internal enum PlaylistTitleMotion { Bounce, Loop, Static }
internal static class PlaylistTitlePolicy
{
    internal const float Gap = 24;
    private const double Speed = 28, Hold = 900;
    public static bool Animates(PlaylistTitleMotion mode,float textWidth,float viewport)
        => mode != PlaylistTitleMotion.Static && float.IsFinite(textWidth) && float.IsFinite(viewport) && viewport>0 && textWidth>viewport+1;
    public static float Offset(PlaylistTitleMotion mode,float textWidth,float viewport,long elapsed)
    {
        if(!Animates(mode,textWidth,viewport))return 0;
        double time=Math.Max(0,elapsed);
        if(mode==PlaylistTitleMotion.Loop)
        {
            double length=textWidth+Gap,travel=length/Speed*1000;
            double phase=time%(Hold+travel);
            return (float)Math.Clamp((phase-Hold)*Speed/1000,0,length);
        }
        double overflow=textWidth-viewport, moving=overflow/Speed*1000;
        double t=time%(2*(Hold+moving));
        if(t<=Hold)return 0;
        t-=Hold;
        if(t<=moving)return (float)(t*Speed/1000);
        t-=moving;
        if(t<=Hold)return (float)overflow;
        return (float)Math.Clamp(overflow-(t-Hold)*Speed/1000,0,overflow);
    }
}

// One selected player's volume memory. Never restore a level from another player.
// If the first observed level is already zero, there is no previous value to recover.
internal sealed class MuteMemory
{
    public const float DefaultRestore = .25f;
    private float _last = DefaultRestore;
    public void Observe(float? level)
    {
        if(level is float v && float.IsFinite(v) && v>0) _last=Math.Clamp(v,0,1);
    }
    public float ToggleTarget(float current)
    {
        if(!float.IsFinite(current))return 0;
        if(current>0){Observe(current);return 0;}
        return _last;
    }
    public void Reset()=>_last=DefaultRestore;
}
