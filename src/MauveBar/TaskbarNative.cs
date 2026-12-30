using System;
using System.Runtime.InteropServices;

namespace MauveBar;

internal static class TaskbarNative
{
    internal readonly record struct Placement(int X, int Y, int Width, int Height, double Scale);
    [StructLayout(LayoutKind.Sequential)] internal struct Rect
    {
        public int Left, Top, Right, Bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Point { public int X, Y; public Point(int x,int y) { X=x; Y=y; } }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo
    {
        public uint Size;
        public Rect Monitor, Work;
        public uint Flags;
    }

    public static bool TryGetBar(out IntPtr taskbar, out Rect bar)
    {
        taskbar = FindWindow("Shell_TrayWnd", null);
        bar = default;
        return taskbar != IntPtr.Zero && IsWindowVisible(taskbar) && GetWindowRect(taskbar, out bar);
    }

    public static bool TryFrame(out IntPtr taskbar, out Rect bar, out double scale)
    {
        scale = 1;
        if (!TryGetBar(out taskbar, out bar)) return false;
        IntPtr monitor = MonitorFromWindow(taskbar, 2);
        var mi = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref mi)) return false;
        uint dpi = GetDpiForWindow(taskbar);
        scale = (dpi > 0 ? dpi : 96) / 96d;
        bar.Left = Math.Max(bar.Left, mi.Monitor.Left);
        bar.Right = Math.Min(bar.Right, mi.Monitor.Right);
        bar.Top = Math.Max(bar.Top, mi.Monitor.Top);
        bar.Bottom = Math.Min(bar.Bottom, mi.Monitor.Bottom);
        return bar.Width >= 250 * scale && bar.Width > bar.Height && bar.Height >= 26 * scale;
    }

    public static Placement Place(Settings s, Rect bar, double scale, int? centerLeft)
    {
        int pad = Math.Max(3, (int)Math.Round(6 * scale));
        int width = Math.Min((int)Math.Round(s.Width * scale), bar.Width - pad * 2);
        int height = Math.Min((int)Math.Round(56 * scale), bar.Height - 2);
        int x;
        if (s.AutoPosition)
        {
            // Fixed left-of-center fallback, never jump to the opposite side.
            int edge = centerLeft ?? (bar.Left + (int)Math.Round(bar.Width * .30));
            x = CenterAnchor.Position(bar.Left, bar.Right, edge, width, pad);
        }
        else
        {
            int offset = (int)Math.Round(s.Offset * scale);
            x = s.Anchor == BarAnchor.Left ? bar.Left + offset : bar.Right - offset - width;
            x = Math.Clamp(x, bar.Left + pad, bar.Right - width - pad);
        }
        return new(x, bar.Top + (bar.Height-height)/2, width, height, scale);
    }

    // Only inspect hit testing of the shell itself. No inference from fullscreen window size,
    // no hooks or calls to other application processes. Ignore points occupied by our widget.
    public static bool HasVisibleSurface(IntPtr taskbar, Rect bar, Placement widget)
    {
        int y = bar.Top + bar.Height / 2;
        for (int i = 1; i < 10; i++)
        {
            int x = bar.Left + bar.Width * i / 10;
            if (x >= widget.X && x < widget.X + widget.Width) continue;
            var hit = WindowFromPoint(new Point(x, y));
            if (hit == taskbar || (hit != IntPtr.Zero && GetAncestor(hit, 2) == taskbar)) return true;
        }
        // An unfamiliar shell host or flyout must not cause accidental hiding.
        // Require independent evidence: foreground covers the middle of the taskbar.
        var foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero || foreground == taskbar || !GetWindowRect(foreground, out var bounds))
            return true;
        int overlap = Math.Min(bar.Right, bounds.Right) - Math.Max(bar.Left, bounds.Left);
        return !(bounds.Top <= y && bounds.Bottom > y && overlap >= bar.Width / 2);
    }

    public static IntPtr Foreground => GetForegroundWindow();
    public static bool NativeVisible(IntPtr hwnd) => IsWindowVisible(hwnd);
    public static bool Raise(IntPtr hwnd, Placement p, bool force)
    {
        bool same = GetWindowRect(hwnd, out Rect existing) && existing.Left == p.X && existing.Top == p.Y
            && existing.Width == p.Width && existing.Height == p.Height;
        bool shown = IsWindowVisible(hwnd);
        if (!force && same && shown) return true;
        uint flags = 0x0010 | 0x0200 | 0x0040; // NOACTIVATE | NOOWNERZORDER | SHOWWINDOW
        if (same) flags |= 0x0001 | 0x0002;
        return SetWindowPos(hwnd, new IntPtr(-1), p.X, p.Y, p.Width, p.Height, flags);
    }
    public static void Hide(IntPtr hwnd) => ShowWindow(hwnd, 0);

    [DllImport("user32.dll", EntryPoint = "FindWindowW", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? windowName);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hwnd,int cmd);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
}
