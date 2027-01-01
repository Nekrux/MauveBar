using System;

namespace MauveBar;

// Pure policy used by the shell observer and by the core tests.
internal static class PresentationPolicy
{
    internal readonly record struct Bounds(int Left, int Top, int Right, int Bottom)
    {
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    public static bool CoversMonitor(Bounds window, Bounds monitor, int tolerance)
    {
        if (window.Width <= 0 || window.Height <= 0 || monitor.Width <= 0 || monitor.Height <= 0) return false;
        int t = Math.Clamp(tolerance, 0, 12);
        return window.Left <= monitor.Left + t && window.Top <= monitor.Top + t
            && window.Right >= monitor.Right - t && window.Bottom >= monitor.Bottom - t;
    }

    public static bool IsShellSurface(string name) =>
        name.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)
        || name.Equals("StartMenuExperienceHost.exe", StringComparison.OrdinalIgnoreCase)
        || name.Equals("ShellExperienceHost.exe", StringComparison.OrdinalIgnoreCase)
        || name.Equals("SearchHost.exe", StringComparison.OrdinalIgnoreCase)
        || name.Equals("SearchApp.exe", StringComparison.OrdinalIgnoreCase)
        || name.Equals("TextInputHost.exe", StringComparison.OrdinalIgnoreCase);

    // Hide immediately at the beginning of a presentation. Reappearance waits for
    // a short stable desktop interval, not an arbitrary topmost refresh.
    internal sealed class Guard
    {
        private bool _suppressed;
        private long _clearSince = -1;
        public bool Update(bool blocked, long now, int settleMilliseconds)
        {
            if (blocked) { _suppressed = true; _clearSince = -1; return true; }
            if (!_suppressed) return false;
            if (_clearSince < 0) _clearSince = now;
            if (now - _clearSince < Math.Max(0, settleMilliseconds)) return true;
            _suppressed = false; _clearSince = -1;
            return false;
        }
        public void Reset() { _suppressed = false; _clearSince = -1; }
    }

    public static double CoverDiameter(double desiredDip, double barHeightPixels, double scale)
        => Math.Max(1, Math.Min(Math.Clamp(desiredDip, 22, 38) * scale, barHeightPixels - 4 * scale));
}
