using System;
using System.Runtime.InteropServices;
using System.Text;

namespace MauveBar;

internal static class TaskbarNative
{
    internal readonly record struct Placement(int X, int Y, int Width, int Height, double Scale)
    {
        public double WidthDip => Width / Scale;
        public double HeightDip => Height / Scale;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Rect
    {
        public int Left, Top, Right, Bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }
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

    public static IntPtr Foreground => GetForegroundWindow();

    public static bool TryPlacement(Settings s, IntPtr widget, TaskbarLayout.Snapshot? layout,
        out Placement placement, out string status, out IntPtr fullscreen)
    {
        placement = default;
        fullscreen = IntPtr.Zero;
        if (!TryGetBar(out IntPtr taskbar, out Rect bar))
        { status = "Barra delle applicazioni non disponibile"; return false; }
        IntPtr monitor = MonitorFromWindow(taskbar, 2);
        var mi = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref mi))
        { status = "Monitor non disponibile"; return false; }

        Rect screen = mi.Monitor;
        // Don't expose the overlay if an auto-hidden or vertical taskbar is outside the visible work area.
        int top = Math.Max(screen.Top, bar.Top), bottom = Math.Min(screen.Bottom, bar.Bottom);
        int left = Math.Max(screen.Left, bar.Left), right = Math.Min(screen.Right, bar.Right);
        uint dpi = GetDpiForWindow(taskbar);
        double scale = (dpi > 0 ? dpi : 96) / 96.0;
        if (right - left < 200 * scale || bar.Width < bar.Height || bottom - top < 28 * scale)
        { status = "Taskbar nascosta o non orizzontale"; return false; }

        if (s.HideInFullscreen) fullscreen = FullscreenWindow(widget, taskbar, screen);

        int margin = Math.Max(0, (int)Math.Round(s.Offset * scale));
        int width = Math.Min((int)Math.Round(s.Width * scale), right - left - 12);
        int height = Math.Min((int)Math.Round(36 * scale), bottom - top - (int)Math.Round(4 * scale));
        if (width < 180 * scale || height < 24 * scale)
        { status = "Spazio insufficiente"; return false; }
        int x = s.Anchor == BarAnchor.Right ? right - margin - width : left + margin;
        x = Math.Clamp(x, left + 4, right - width - 4);
        status = "Manuale";
        if (s.AutoPosition)
        {
            bool fresh = layout != null && layout.Handle == taskbar && layout.Bounds.Equals(bar)
                && Environment.TickCount64 - layout.Timestamp < 8000;
            if (fresh)
            {
                var occupied = new System.Collections.Generic.List<GapLayout.Span>(layout!.Occupied);
                IntPtr tray = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
                if (tray != IntPtr.Zero && IsWindowVisible(tray) && GetWindowRect(tray, out var trayRect))
                    occupied.Add(new(trayRect.Left, trayRect.Right));
                int pad = Math.Max(2, (int)Math.Round(4 * scale));
                var gap = GapLayout.Find(left + pad, right - pad, occupied, width,
                    (int)Math.Round(240 * scale), pad, s.Anchor == BarAnchor.Right);
                if (gap is { } slot)
                {
                    x = slot.Left; width = slot.Width; status = "Automatico · spazio libero rilevato";
                }
                else status = "Automatico · spazio insufficiente; posizione manuale";
            }
            else status = "Automatico · rilevamento non disponibile; posizione manuale";
        }
        int y = top + (bottom - top - height) / 2;
        placement = new(x, y, width, height, scale);
        
        return true;
    }

    private static IntPtr FullscreenWindow(IntPtr widget, IntPtr taskbar, Rect screen)
    {
        IntPtr foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero || foreground == widget || foreground == taskbar
            || IsIconic(foreground) || IsZoomed(foreground)) return IntPtr.Zero;
        GetWindowThreadProcessId(foreground, out uint foregroundPid);
        GetWindowThreadProcessId(taskbar, out uint shellPid);
        if (foregroundPid == shellPid) return IntPtr.Zero;
        // A regular framed/maximized window is not a fullscreen game.
        if ((GetWindowLongPtr(foreground, -16).ToInt64() & 0x00C00000L) == 0x00C00000L)
            return IntPtr.Zero;
        StringBuilder name = new(100);
        GetClassName(foreground, name, name.Capacity);
        if (name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            or "MultitaskingViewFrame" or "TaskSwitcherWnd" or "XamlExplorerHostIslandWindow"
            or "Windows.UI.Core.CoreWindow" or "ApplicationFrameWindow") return IntPtr.Zero;
        Rect bounds;
        if (DwmGetWindowAttribute(foreground, 9, out bounds, Marshal.SizeOf<Rect>()) != 0
            && !GetWindowRect(foreground, out bounds)) return IntPtr.Zero;
        const int edge = 3;
        if (bounds.Left > screen.Left + edge || bounds.Top > screen.Top + edge ||
            bounds.Right < screen.Right - edge || bounds.Bottom < screen.Bottom - edge) return IntPtr.Zero;
        return foreground;
    }

    public static bool ConfigureWindow(IntPtr hwnd)
    {
        long styles = GetWindowLongPtr(hwnd, -20).ToInt64();
        if (styles == 0 && Marshal.GetLastPInvokeError() != 0) return false;
        // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW; remove WS_EX_APPWINDOW. Not a global hook.
        IntPtr old = SetWindowLongPtr(hwnd, -20, new IntPtr((styles | 0x08000000L | 0x00000080L) & ~0x00040000L));
        return old != IntPtr.Zero || Marshal.GetLastPInvokeError() == 0;
    }

    public static bool PositionWindow(IntPtr hwnd, Placement p, bool force)
    {
        bool same = GetWindowRect(hwnd, out Rect existing)
            && existing.Left == p.X && existing.Top == p.Y && existing.Width == p.Width && existing.Height == p.Height;
        bool shown = IsWindowVisible(hwnd);
        bool topmost = (GetWindowLongPtr(hwnd, -20).ToInt64() & 8L) != 0;
        if (!force && same && shown && topmost) return true;
        // Even when the rectangle is unchanged, restore the z-order and native visibility.
        // Never activate the widget or move the foreground window.
        uint flags = 0x0010 | 0x0200 | 0x0040; // NOACTIVATE | NOOWNERZORDER | SHOWWINDOW
        if (same) flags |= 0x0001 | 0x0002; // NOSIZE | NOMOVE
        return SetWindowPos(hwnd, new IntPtr(-1), p.X, p.Y, p.Width, p.Height, flags);
    }

    [DllImport("user32.dll", EntryPoint = "FindWindowExW", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? name);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    [DllImport("user32.dll", EntryPoint = "FindWindowW", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? windowName);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder className, int count);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, uint attribute, out Rect rect, int size);
}
