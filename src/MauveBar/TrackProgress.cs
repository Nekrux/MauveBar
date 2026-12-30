using System;

namespace MauveBar;

internal readonly record struct TrackProgress(double Duration, double Position, long SampleTick, bool Playing)
{
    public bool Available => double.IsFinite(Duration) && Duration > 0 && double.IsFinite(Position);
    public double Fraction(long now)
    {
        if (!Available) return 0;
        double elapsed = Playing ? Math.Max(0, now - SampleTick) / 1000d : 0;
        return Math.Clamp((Position + elapsed) / Duration, 0, 1);
    }
}
