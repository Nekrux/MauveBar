using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using Forms = System.Windows.Forms;

namespace MauveBar;

// A separate non-activating layered surface. Exists only after the first hover;
// no extra animation timer, no focus stealing, no hooks.
internal sealed class AdvancedPopup : Forms.NativeWindow, IDisposable
{
    internal enum Kind { None, Cover, Controls }
    private readonly MediaService _media;
    private readonly PlayerVolume _volume;
    private LayerBuffer? _buffer;
    private TaskbarNative.Placement _place;
    private Kind _kind, _candidate;
    private long _entered, _lastInside, _nextFrame, _nextVolume, _lastDrag;
    private bool _visible, _drag;
    private float? _dragLevel;
    private long _dragUntil;
    private int _dragPid;
    private RectangleF _repeat, _shuffle, _slider, _ring;
    private MediaState _state = MediaState.Empty;
    private readonly IntPtr _arrow;
    private static readonly Color Ink = Color.FromArgb(232, 230, 245), Muted = Color.FromArgb(156, 153, 176),
        Accent = Color.FromArgb(203, 166, 247), Surface = Color.FromArgb(245, 30, 30, 46);
    public string Status => !_visible ? "Chiuso" : _kind == Kind.Cover ? "Copertina / seek" : _volume.State.Status;

    public AdvancedPopup(MediaService media)
    {
        _media = media;
        _volume = new PlayerVolume(() => _media.Suspended ? MediaState.Empty : _media.State);
        _arrow = TaskbarNative.ArrowCursor();
        CreateHandle(new Forms.CreateParams { Caption = "MauveBar controlli", X = -32000, Y = -32000,
            Width = 1, Height = 1, Style = unchecked((int)0x80000000),
            ExStyle = 0x08000000 | 0x00000080 | 0x00080000 | 0x00000008 });
    }

    private static bool Inside(TaskbarNative.Placement p, TaskbarNative.Point pt) =>
        pt.X >= p.X && pt.X < p.X + p.Width && pt.Y >= p.Y && pt.Y < p.Y + p.Height;

    public void Update(long now, TaskbarNative.Placement widget, TaskbarNative.Rect screen,
        Kind hover, RectangleF anchor, TaskbarNative.Point cursor, MediaState state, Bitmap? image)
    {
        if (_visible && (_state.AudioPid != state.AudioPid || _state.SelectedSource != state.SelectedSource
            || _state.SelectedRoute != state.SelectedRoute || _state.SessionId != state.SessionId))
            Hide();
        _state = state;
        // Non-activating Windows can lose mouse capture when dragging outside.
        // Never keep a popup open indefinitely after release.
        if (_drag && (Forms.Control.MouseButtons & Forms.MouseButtons.Left) == 0)
        { _drag = false; TaskbarNative.EndCapture(); }
        if (_visible && hover == _kind) _lastInside = now;
        if (_visible && hover != Kind.None && hover != _kind) Hide();
        if (_visible)
        {
            if (_drag || (Inside(_place, cursor) && TaskbarNative.HitWindow(Handle, cursor))) _lastInside = now;
            if (now - _lastInside > 420) { Hide(); return; }
        }
        else
        {
            if (hover == Kind.None) { _candidate = Kind.None; return; }
            if (_candidate != hover) { _candidate = hover; _entered = now; return; }
            if (now - _entered < 180) return;
            _kind = hover; _lastInside = now; _nextFrame = _nextVolume = 0;
            _dragLevel = null;
            float s = (float)widget.Scale;
            int width = (int)Math.Round((_kind == Kind.Cover ? 144 : 218) * s);
            int height = (int)Math.Round((_kind == Kind.Cover ? 162 : 90) * s);
            int x = widget.X + (int)(anchor.Left + anchor.Width / 2) - width / 2;
            x = Math.Clamp(x, screen.Left, Math.Max(screen.Left, screen.Right - width));
            int gap = Math.Max(2, (int)Math.Round(4*s));
            int y = widget.Y - height - gap;
            if (y < screen.Top) y = widget.Y + widget.Height + gap;
            y = Math.Clamp(y, screen.Top, Math.Max(screen.Top, screen.Bottom - height));
            _place = new(x, y, width, height, s);
            if (_buffer == null || _buffer.Width != width || _buffer.Height != height)
            { _buffer?.Dispose(); _buffer = new LayerBuffer(width, height); }
            _visible = true;
            if (!Draw(now, image) || !TaskbarNative.Raise(Handle, _place, true)) { Hide(); return; }
        }
        if (_kind == Kind.Controls && now >= _nextVolume && !_drag && now >= _dragUntil)
        {
            _nextVolume = now + 800;
            _volume.Request(state);
        }
        if (now >= _nextFrame)
        {
            _nextFrame = now + 100;
            if (!Draw(now, image)) Hide();
        }
    }

    private bool Draw(long now, Bitmap? image)
    {
        if (_buffer == null) return false;
        var g = _buffer.Graphics;
        g.ResetTransform(); g.ResetClip(); g.CompositingMode = CompositingMode.SourceCopy;
        g.Clear(Color.Transparent); g.CompositingMode = CompositingMode.SourceOver;
        g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        float s = (float)_place.Scale;
        g.ScaleTransform(s, s);
        float w = _place.Width/s, h = _place.Height/s;
        using var panel = Rounded(new RectangleF(1,1,w-2,h-2), 11);
        using var background = new SolidBrush(Surface);
        using var border = new Pen(Color.FromArgb(120, 203, 166, 247), 1);
        g.FillPath(background, panel); g.DrawPath(border, panel);
        using var font = new Font("Segoe UI", 11.5f, FontStyle.Regular, GraphicsUnit.Pixel);
        using var small = new Font("Segoe UI", 10.5f, FontStyle.Regular, GraphicsUnit.Pixel);
        using var ink = new SolidBrush(Ink);
        using var muted = new SolidBrush(Muted);
        using var accent = new SolidBrush(Accent);
        using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        if (_kind == Kind.Cover)
        {
            float diameter=104;
            _ring = new RectangleF((w-diameter)/2, 12, diameter, diameter);
            var photo = RectangleF.Inflate(_ring, -8, -8);
            if (image != null)
            {
                using var clip = new GraphicsPath(); clip.AddEllipse(photo);
                var saved = g.Save(); g.SetClip(clip); g.DrawImage(image, photo); g.Restore(saved);
            }
            else
            {
                using var note = new Font("Segoe UI Symbol", 28, FontStyle.Regular, GraphicsUnit.Pixel);
                g.DrawString("♪", note, muted, photo, center);
            }
            using var basePen = new Pen(Color.FromArgb(115, 156,153,176), 5);
            g.DrawEllipse(basePen, _ring);
            var progress = _state.Progress;
            double f = progress.Available ? progress.Fraction(now) : 0;
            double? pointed = null;
            bool canSeek = _state.SeekEnabled && progress.Available && _state.TrackKey.Length > 0;
            if (canSeek && TaskbarNative.TryCursor(out var pt))
                pointed = HoverPolicy.SeekFraction((pt.X-_place.X)/s - (_ring.Left+_ring.Width/2),
                    (pt.Y-_place.Y)/s - (_ring.Top+_ring.Height/2), _ring.Width/2, 10);
            using var progressPen = new Pen(Accent, 5) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            if (f >= .999) g.DrawEllipse(progressPen, _ring);
            else if (f > 0) g.DrawArc(progressPen, _ring, -90, (float)(f*360));
            void Dot(double at, Brush brush, float radius)
            {
                double a = at * 2 * Math.PI;
                float x = _ring.Left + _ring.Width/2 + (float)Math.Sin(a)*_ring.Width/2;
                float y = _ring.Top + _ring.Height/2 - (float)Math.Cos(a)*_ring.Height/2;
                g.FillEllipse(brush, x-radius, y-radius, radius*2,radius*2);
            }
            if (canSeek) Dot(f, accent, 4);
            if (pointed.HasValue) Dot(pointed.Value, ink, 5);
            string time = progress.Available ? $"{Clock((pointed ?? f)*progress.Duration)} / {Clock(progress.Duration)}" : "Timeline non disponibile";
            g.DrawString(time, font, ink, new RectangleF(4,123,w-8,17), center);
            g.DrawString(canSeek ? "Clicca sull’anello" : "Seek non disponibile", small, muted, new RectangleF(4,141,w-8,14), center);
        }
        else
        {
            _repeat = new RectangleF(10,9,(w-26)/2,31);
            _shuffle = new RectangleF(_repeat.Right+6,9,(w-26)/2,31);
            var repeat = _state.Repeat;
            bool repeatEnabled = _state.RepeatEnabled && repeat.HasValue;
            bool shuffleEnabled = _state.ShuffleEnabled && _state.Shuffle.HasValue;
            DrawButton(g,_repeat, repeat switch { RepeatMode.List => "Ripeti tutto", RepeatMode.Track => "Ripeti 1", _ => "Ripeti" },
                repeatEnabled, repeat is RepeatMode.List or RepeatMode.Track, true, font);
            DrawButton(g,_shuffle,"Casuale",shuffleEnabled,_state.Shuffle == true,false,font);
            var volume = _volume.State;
            float? level = volume.Pid == _state.AudioPid ? volume.Level : null;
            if (_dragLevel.HasValue && _dragPid == _state.AudioPid && (_drag || now < _dragUntil)) level = _dragLevel;
            _slider = new RectangleF(54,50,w-94,26);
            using var volumeLabel = new StringFormat { LineAlignment = StringAlignment.Center };
            g.DrawString("Volume",small,level.HasValue?ink:muted,new RectangleF(10,50,45,26), volumeLabel); 
            float sy = _slider.Top+_slider.Height/2;
            using var line = new Pen(Color.FromArgb(95, 156,153,176), 3) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(line,_slider.Left,sy,_slider.Right,sy);
            if (level is float v)
            {
                float px = _slider.Left+_slider.Width*v;
                using var filled = new Pen(Accent,3) { StartCap=LineCap.Round, EndCap=LineCap.Round };
                g.DrawLine(filled,_slider.Left,sy,px,sy);
                g.FillEllipse(accent,px-4,sy-4,8,8);
            }
            g.DrawString(level.HasValue ? $"{Math.Round(level.Value*100)}%" : "—",small,level.HasValue?ink:muted,
                new RectangleF(w-37,50,32,26),center);
        }
        g.ResetTransform();
        return _buffer.Present(Handle, _place);
    }

    private static string Clock(double seconds) => TimeSpan.FromSeconds(Math.Max(0, seconds)).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss");
    private static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var path = new GraphicsPath(); float d = radius*2;
        path.AddArc(r.Left,r.Top,d,d,180,90); path.AddArc(r.Right-d,r.Top,d,d,270,90);
        path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90); path.AddArc(r.Left,r.Bottom-d,d,d,90,90);
        path.CloseFigure(); return path;
    }
    private static void DrawButton(Graphics g, RectangleF r, string label, bool enabled, bool active, bool repeat, Font font)
    {
        using var path = Rounded(r,7);
        using var fill = new SolidBrush(enabled && active ? Color.FromArgb(55,Accent) : Color.FromArgb(30,Muted));
        using var text = new SolidBrush(!enabled ? Color.FromArgb(115,Muted) : active ? Accent : Ink);
        g.FillPath(fill,path);
        // Original small line icons with compact labels.
        float x=r.Left+10, y=r.Top+r.Height/2;
        using var pen = new Pen(text.Color,1.4f) { StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round };
        if (repeat)
        {
            g.DrawLines(pen,new[]{new PointF(x,y-2),new PointF(x,y-5),new PointF(x+11,y-5),new PointF(x+11,y-2)});
            g.DrawLines(pen,new[]{new PointF(x+8,y-3),new PointF(x+11,y),new PointF(x+14,y-3)});
            g.DrawLines(pen,new[]{new PointF(x+11,y+2),new PointF(x+11,y+5),new PointF(x,y+5),new PointF(x,y+2)});
            g.DrawLines(pen,new[]{new PointF(x-3,y+3),new PointF(x,y),new PointF(x+3,y+3)});
        }
        else
        {
            g.DrawLines(pen,new[]{new PointF(x,y-5),new PointF(x+4,y-5),new PointF(x+10,y+5),new PointF(x+14,y+5)});
            g.DrawLines(pen,new[]{new PointF(x,y+5),new PointF(x+4,y+5),new PointF(x+10,y-5),new PointF(x+14,y-5)});
            g.DrawLines(pen,new[]{new PointF(x+11,y-8),new PointF(x+14,y-5),new PointF(x+11,y-2)});
            g.DrawLines(pen,new[]{new PointF(x+11,y+2),new PointF(x+14,y+5),new PointF(x+11,y+8)});
        }
        using var fmt = new StringFormat { Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,
            FormatFlags=StringFormatFlags.NoWrap,Trimming=StringTrimming.EllipsisCharacter };
        g.DrawString(label,font,text,new RectangleF(r.Left+27,r.Top,r.Width-29,r.Height),fmt);
    }

    protected override void WndProc(ref Forms.Message m)
    {
        if (m.Msg == 0x0020 && _arrow != IntPtr.Zero) { TaskbarNative.SetArrowCursor(_arrow); m.Result=new IntPtr(1);return; }
        if (m.Msg == 0x0021) { m.Result=new IntPtr(3);return; }
        if (m.Msg == 0x0215) { _drag=false; } // capture was lost
        if (_visible && (m.Msg == 0x0201 || m.Msg == 0x0202 || m.Msg == 0x0200))
        {
            int packed = unchecked((int)m.LParam.ToInt64());
            float x = (short)(packed & 0xFFFF)/(float)_place.Scale;
            float y = (short)(packed >> 16)/(float)_place.Scale;
            long now = Environment.TickCount64;
            if (m.Msg == 0x0201 && _kind == Kind.Controls && RectangleF.Inflate(_slider,5,0).Contains(x,y)
                && _volume.State.Pid == _state.AudioPid && _volume.State.Level.HasValue)
            {
                _drag=true; TaskbarNative.Capture(Handle); SetVolume(x,now);
            }
            else if (m.Msg == 0x0200 && _drag && now-_lastDrag>=100) SetVolume(x,now);
            else if (m.Msg == 0x0202)
            {
                if (_drag) { SetVolume(x,now); _drag=false; TaskbarNative.EndCapture(); }
                else if (_kind == Kind.Controls)
                {
                    if (_repeat.Contains(x,y) && _state.RepeatEnabled && _state.Repeat.HasValue) _media.Command(MediaAction.Repeat);
                    else if (_shuffle.Contains(x,y) && _state.ShuffleEnabled && _state.Shuffle.HasValue) _media.Command(MediaAction.Shuffle);
                }
                else if (_kind == Kind.Cover && _state.SeekEnabled && _state.Progress.Available &&
                    HoverPolicy.SeekFraction(x-_ring.Left-_ring.Width/2,y-_ring.Top-_ring.Height/2,_ring.Width/2,10) is double fraction)
                    _media.Command(MediaAction.Seek,fraction,_state.TrackKey);
            }
            m.Result=IntPtr.Zero;return;
        }
        base.WndProc(ref m);
    }
    private void SetVolume(float x,long now)
    {
        float value=HoverPolicy.SliderFraction(x,_slider.Left,_slider.Right);
        _dragLevel=value; _dragPid=_state.AudioPid; _dragUntil=now+650; _lastDrag=now;
        _volume.Request(_state,value);
    }
    public void Hide()
    {
        if (_drag) { _drag=false; TaskbarNative.EndCapture(); }
        if (_visible) TaskbarNative.Hide(Handle);
        _visible=false; _kind=_candidate=Kind.None; _volume.ClearPending(); _dragLevel=null;
    }
    public void Dispose() { Hide(); DestroyHandle(); _buffer?.Dispose(); }
}
