using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace MauveBar;

// A small, reusable, top-down premultiplied-alpha DIB. All GDI resources belong to
// this process and are deterministically freed when size changes or on shutdown.
internal sealed class LayerBuffer : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] private struct Header
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, SizeImage;
        public int XPelsPerMeter, YPelsPerMeter;
        public uint ClrUsed, ClrImportant;
    }
    [StructLayout(LayoutKind.Sequential)] private struct Size { public int Cx, Cy; }
    [StructLayout(LayoutKind.Sequential, Pack=1)] private struct Blend
    { public byte Op, Flags, Alpha, Format; }
    private IntPtr _dc, _dib, _old;
    private Bitmap? _bitmap;
    private Graphics? _graphics;
    public Graphics Graphics => _graphics ?? throw new ObjectDisposedException(nameof(LayerBuffer));
    public int Width { get; }
    public int Height { get; }

    public LayerBuffer(int width, int height)
    {
        Width = width; Height = height;
        try
        {
            _dc = CreateCompatibleDC(IntPtr.Zero);
            if (_dc == IntPtr.Zero) throw new InvalidOperationException("CreateCompatibleDC");
            var header = new Header { Size = (uint)Marshal.SizeOf<Header>(), Width = width,
                Height = -height, Planes = 1, BitCount = 32 };
            _dib = CreateDIBSection(_dc, ref header, 0, out var bits, IntPtr.Zero, 0);
            if (_dib == IntPtr.Zero || bits == IntPtr.Zero) throw new InvalidOperationException("CreateDIBSection");
            _old = SelectObject(_dc, _dib);
            if (_old == IntPtr.Zero || _old == new IntPtr(-1)) throw new InvalidOperationException("SelectObject");
            _bitmap = new Bitmap(width, height, checked(width * 4), PixelFormat.Format32bppPArgb, bits);
            _graphics = System.Drawing.Graphics.FromImage(_bitmap);
        }
        catch { Dispose(); throw; }
    }

    public bool Present(IntPtr hwnd, TaskbarNative.Placement p, byte alpha=255)
    {
        var dst = new TaskbarNative.Point(p.X, p.Y);
        var src = new TaskbarNative.Point(0, 0);
        var size = new Size { Cx = Width, Cy = Height };
        var blend = new Blend { Alpha = alpha, Format = 1 };
        Graphics.Flush(System.Drawing.Drawing2D.FlushIntention.Sync);
        return UpdateLayeredWindow(hwnd, IntPtr.Zero, ref dst, ref size, _dc, ref src, 0, ref blend, 2);
    }

    public void Dispose()
    {
        _graphics?.Dispose(); _graphics = null;
        _bitmap?.Dispose(); _bitmap = null;
        if (_dc != IntPtr.Zero && _old != IntPtr.Zero && _old != new IntPtr(-1)) SelectObject(_dc, _old);
        if (_dib != IntPtr.Zero) DeleteObject(_dib);
        if (_dc != IntPtr.Zero) DeleteDC(_dc);
        _dc = _dib = _old = IntPtr.Zero;
    }

    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref Header info, uint usage, out IntPtr bits, IntPtr mapping, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("user32.dll", SetLastError=true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr dcDst, ref TaskbarNative.Point dst, ref Size size,
        IntPtr dcSrc, ref TaskbarNative.Point src, uint colorKey, ref Blend blend, uint flags);
}
