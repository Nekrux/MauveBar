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

    public static bool TryFrame(out IntPtr taskbar, out Rect bar, out double scale, out Rect screen)
    {
        scale = 1; screen = default;
        if (!TryGetBar(out taskbar, out bar)) return false;
        IntPtr monitor = MonitorFromWindow(taskbar, 2);
        var mi = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref mi)) return false;
        screen = mi.Monitor;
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

    private static PresentationPolicy.Bounds BoundsOf(Rect r) => new(r.Left, r.Top, r.Right, r.Bottom);

    // Check geometry before doing any hit-test. A borderless/fullscreen app must
    // not compete with us for the topmost band, even if Explorer still reports visible.
    // These are normal, read-only HWND queries; no process handles, hooks or injection.
    public static bool IsFullscreenForeground(IntPtr foreground, IntPtr taskbar, IntPtr widget, Rect screen, double scale)
    {
        if (foreground == IntPtr.Zero || foreground == taskbar || foreground == widget
            || foreground == GetShellWindow() || IsIconic(foreground)) return false;
        if (!GetWindowRect(foreground, out var r)) return false;
        int tolerance = Math.Clamp((int)Math.Round(4 * scale), 2, 12);
        if (!PresentationPolicy.CoversMonitor(BoundsOf(r), BoundsOf(screen), tolerance)) return false;
        GetWindowThreadProcessId(taskbar, out uint shellPid);
        GetWindowThreadProcessId(foreground, out uint fgPid);
        if (shellPid != 0 && fgPid == shellPid) return false;
        // A normally maximized desktop window should not be mistaken for a game.
        if (IsZoomed(foreground) && (GetWindowLongPtr(foreground, -16).ToInt64() & 0x00C00000L) == 0x00C00000L)
            return false;
        // The extended frame can exclude invisible resize borders of a maximized desktop window.
        if (DwmGetWindowAttribute(foreground, 9, out var actual, Marshal.SizeOf<Rect>()) == 0
            && actual.Width > 0 && actual.Height > 0)
            return PresentationPolicy.CoversMonitor(BoundsOf(actual), BoundsOf(screen), tolerance);
        return true;
    }

    public static bool HasVisibleSurface(IntPtr taskbar, Rect bar, Placement widget, IntPtr foreground)
    {
        // Most desktop windows don't cross the bar; skip WindowFromPoint entirely.
        if (foreground == IntPtr.Zero || foreground == taskbar || !GetWindowRect(foreground, out var bounds))
            return true;
        int y = bar.Top + bar.Height / 2;
        int overlap = Math.Min(bar.Right, bounds.Right) - Math.Max(bar.Left, bounds.Left);
        if (!(bounds.Top <= y && bounds.Bottom > y && overlap >= bar.Width / 2)) return true;
        for (int i = 1; i < 10; i++)
        {
            int x = bar.Left + bar.Width * i / 10;
            if (x >= widget.X && x < widget.X + widget.Width) continue;
            var hit = WindowFromPoint(new Point(x, y));
            if (hit == taskbar || (hit != IntPtr.Zero && GetAncestor(hit, 2) == taskbar)) return true;
        }
        return false;
    }

    // Check actual ordering only on the ordinary desktop. Do not constantly promote
    // an already correctly placed HWND; never run this while a presentation is blocked.
    public static bool TaskbarAboveWidget(IntPtr taskbar, IntPtr widget)
    {
        IntPtr h = widget;
        for (int i = 0; i < 128; i++)
        {
            var next = GetWindow(h, 3); // GW_HWNDPREV
            if (next == IntPtr.Zero || next == h) return false;
            if (next == taskbar) return true;
            h = next;
        }
        return false;
    }

    public static bool IsShellForeground(IntPtr foreground)
    {
        if (foreground == IntPtr.Zero) return false;
        GetWindowThreadProcessId(foreground, out uint pid);
        if (pid == 0) return false;
        foreach (var row in ProcessSnapshot.Read())
            if (row.Id == (int)pid) return PresentationPolicy.IsShellSurface(row.FileName);
        return false;
    }

    public static bool TryCursor(out Point point) => GetCursorPos(out point);
    public static bool HitWindow(IntPtr hwnd, Point point)
    {
        var hit = WindowFromPoint(point);
        return hit == hwnd || (hit != IntPtr.Zero && GetAncestor(hit, 2) == hwnd);
    }
    public static void Capture(IntPtr hwnd) => SetCapture(hwnd);
    public static void EndCapture() => ReleaseCapture();

    public static bool IsTopmost(IntPtr hwnd) => (GetWindowLongPtr(hwnd, -20).ToInt64() & 8L) != 0;
    public static IntPtr ArrowCursor() => LoadCursor(IntPtr.Zero, new IntPtr(32512)); // IDC_ARROW
    public static void SetArrowCursor(IntPtr cursor) { if (cursor != IntPtr.Zero) SetCursor(cursor); }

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
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("user32.dll", EntryPoint="GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint="LoadCursorW")] private static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);
    [DllImport("user32.dll")] private static extern IntPtr SetCursor(IntPtr cursor);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, uint attribute, out Rect rect, int size);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern IntPtr SetCapture(IntPtr hwnd);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hwnd,int cmd);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
}
