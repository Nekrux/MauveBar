using System;

namespace MauveBar;

internal enum RepeatMode { Off, List, Track }
internal static class HoverPolicy
{
    public static RepeatMode NextRepeat(RepeatMode mode) => mode switch
    {
        RepeatMode.Off => RepeatMode.List,
        RepeatMode.List => RepeatMode.Track,
        _ => RepeatMode.Off
    };

    // Clockwise from twelve o'clock, only the annulus is interactive.
    public static double? SeekFraction(double x, double y, double radius, double tolerance)
    {
        double distance = Math.Sqrt(x * x + y * y);
        if (radius <= 0 || Math.Abs(distance - radius) > tolerance || distance <= 0) return null;
        double angle = Math.Atan2(x, -y);
        if (angle < 0) angle += 2 * Math.PI;
        return angle / (2 * Math.PI);
    }

    public static float SliderFraction(float x, float left, float right)
        => right > left ? Math.Clamp((x - left) / (right - left), 0f, 1f) : 0f;
}
