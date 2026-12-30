using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace MauveBar;

internal sealed class Widget : IDisposable
{
    private sealed class Overlay : Forms.NativeWindow, IDisposable
    {
        private readonly Widget _owner;
        public Overlay(Widget owner)
        {
            _owner = owner;
            CreateHandle(new Forms.CreateParams { Caption = "MauveBar widget", X = -32000, Y = -32000,
                Width = 1, Height = 1, Style = unchecked((int)0x80000000),
                ExStyle = 0x08000000 | 0x00000080 | 0x00080000 | 0x00000008 });
        }
        protected override void WndProc(ref Forms.Message m)
        {
            if (m.Msg == 0x0021) { m.Result = new IntPtr(3); return; } // MA_NOACTIVATE
            if (m.Msg == 0x0202) // WM_LBUTTONUP, local client pixels
            {
                int packed = unchecked((int)m.LParam.ToInt64());
                _owner.Click((short)(packed & 0xFFFF), (short)(packed >> 16));
                m.Result = IntPtr.Zero; return;
            }
            base.WndProc(ref m);
        }
        public void Dispose() => DestroyHandle();
    }

    private readonly MediaService _media;
    private readonly ProcessAudio _audio;
    private readonly Spectrum _spectrum;
    private readonly Overlay _window;
    private readonly TaskbarLayout _layout = new();
    private readonly DispatcherTimer _timer;
    private readonly float[] _read = new float[Spectrum.Bands], _levels = new float[Spectrum.Bands];
    private readonly RectangleF[] _buttons = new RectangleF[3];
    private Settings _settings;
    private LayerBuffer? _buffer;
    private Bitmap? _cover;
    private BitmapSource? _lastImage;
    private MediaState? _lastState;
    private long _nextPlacement, _lastRaise, _occludedSince = -1, _hiddenSince = -1, _scanDeadline;
    private long _feedbackUntil;
    private int _feedbackControl = -1;
    private bool _visible, _dirty = true, _disposed, _scanSettled;
    private IntPtr _bar, _foreground;
    private TaskbarNative.Rect _barRect;
    private TaskbarNative.Placement? _placement;
    private int? _centralLeft;
    private double _lastFraction = -1;
    private string _anchorStatus = "Ricerca della taskbar";
    public string PlacementStatus { get; private set; } = "Ricerca della taskbar";
    public string RenderStatus { get; private set; } = "In attesa";
    public Widget(Settings settings, MediaService media, ProcessAudio audio, Spectrum spectrum)
    {
        _settings = settings; _media = media; _audio = audio; _spectrum = spectrum;
        _window = new Overlay(this);
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
        _timer.Tick += (_, _) => Tick();
        Tick(); _timer.Start();
    }

    public void ApplySettings(Settings settings)
    {
        bool reanchor = settings.AutoPosition && !_settings.AutoPosition;
        _settings = settings; _dirty = true; _nextPlacement = 0;
        if (reanchor) RequestAnchor();
        Tick();
    }

    public void Reanchor()
    {
        if (!_settings.AutoPosition) return;
        RequestAnchor();
        _nextPlacement = 0;
    }

    private void RequestAnchor()
    {
        _scanSettled = false;
        _scanDeadline = Environment.TickCount64 + 2200;
        _layout.Request();
    }

    private void UpdatePlacement(long now, MediaState state)
    {
        if (!TaskbarNative.TryFrame(out var bar, out var rect, out var scale))
        {
            SetHidden("Taskbar non disponibile o nascosta", now);
            return;
        }
        if (bar != _bar || !_barRect.Equals(rect))
        {
            _bar = bar; _barRect = rect; _centralLeft = null;
            if (_settings.AutoPosition) RequestAnchor();
            _dirty = true;
        }
        if (_settings.AutoPosition && !_scanSettled)
        {
            if (!_layout.Pending || now >= _scanDeadline)
            {
                var snapshot = _layout.Latest;
                if (!_layout.Pending && snapshot != null && snapshot.Handle == bar && snapshot.Bounds.Equals(rect))
                    _centralLeft = CenterAnchor.FindLeft(rect.Left, rect.Right, rect.Height, snapshot.Occupied) ?? _centralLeft;
                _scanSettled = true;
            }
            else if (_placement == null)
            {
                PlacementStatus = "Rilevamento gruppo centrale";
                return;
            }
        }
        _anchorStatus = _settings.AutoPosition
            ? _centralLeft != null ? "Sinistra delle icone centrali (ancora fissa)" : "Sinistra · stima fissa; ricalibra se necessario"
            : "Manuale · posizione fissa";
        var p = TaskbarNative.Place(_settings, rect, scale, _centralLeft);
        // Taskbar availability is determined by the actual shell surface, not by whether
        // the foreground window happens to look fullscreen. Restore immediately when it returns.
        if (_settings.HideInFullscreen && !TaskbarNative.HasVisibleSurface(bar, rect, p))
        {
            if (_occludedSince < 0) _occludedSince = now;
            if (now - _occludedSince >= 650) { SetHidden("Taskbar coperta", now); return; }
        }
        else _occludedSince = -1;
        if (_settings.HideWhenNoSource && !state.HasSession && state.AudioPid == 0)
        { SetHidden("Nessuna sorgente", now); return; }
        var previous = _placement;
        _placement = p;
        bool geometryChanged = previous != p;
        if (geometryChanged) _dirty = true;
        bool first = !_visible || !TaskbarNative.NativeVisible(_window.Handle);
        IntPtr foreground = TaskbarNative.Foreground;
        bool raise = first || foreground != _foreground || now - _lastRaise >= 1200;
        _foreground = foreground;
        _visible = true; _hiddenSince = -1;
        if (first) _dirty = true;
        if (raise || geometryChanged)
        {
            // The new content is presented before first native show, avoiding a black frame.
            if (_dirty) Render(state, now, p);
            if (TaskbarNative.Raise(_window.Handle, p, raise)) _lastRaise = now;
            else { PlacementStatus = "Riattivazione non riuscita; riprovo"; return; }
        }
        PlacementStatus = _anchorStatus;
    }

    private void SetHidden(string reason, long now)
    {
        PlacementStatus = reason;
        if (_visible || TaskbarNative.NativeVisible(_window.Handle)) TaskbarNative.Hide(_window.Handle);
        _visible = false;
        if (_hiddenSince < 0) _hiddenSince = now;
    }

    private void Tick()
    {
        if (_disposed) return;
        try
        {
            long now = Environment.TickCount64;
            var state = _media.State;
            if (state.SelectedSource != _settings.Source || state.SelectedRoute != _settings.Route || state.ExactId != _settings.ExactSessionId)
                state = MediaState.Empty;
            if (_lastState == null || !Equals(_lastState with { Progress = state.Progress }, state)) _dirty = true;
            _lastState = state;
            if (now >= _nextPlacement)
            {
                _nextPlacement = now + 250;
                UpdatePlacement(now, state);
            }
            bool audioWanted = _settings.Visualizer && (state.Playing || !state.HasSession) && state.AudioPid > 0;
            bool grace = _hiddenSince >= 0 && now - _hiddenSince < 1200;
            _audio.SetTarget(audioWanted && (_visible || (grace && _audio.CapturedPid == state.AudioPid)) ? state.AudioPid : 0);
            if (!_visible || _placement is not { } p)
            {
                if (_timer.Interval.TotalMilliseconds != 250) _timer.Interval = TimeSpan.FromMilliseconds(250);
                return;
            }
            if (_timer.Interval.TotalMilliseconds != 50) _timer.Interval = TimeSpan.FromMilliseconds(50);
            var cover = _media.Cover;
            var img = state.HasSession && cover.Key == state.TrackKey ? cover.Image : null;
            if (!ReferenceEquals(img, _lastImage))
            {
                _cover?.Dispose(); _cover = null; _lastImage = img;
                if (img != null) { try { _cover = ConvertImage(img); } catch { } }
                _dirty = true;
            }
            if (_settings.Visualizer)
            {
                if (audioWanted) _spectrum.CopyTo(_read); else Array.Clear(_read);
                for (int i = 0; i < _levels.Length; i++)
                {
                    float target = (float)Math.Clamp(_read[i] * _settings.Sensitivity, 0, 1);
                    float next = _levels[i] + (target - _levels[i]) * (target > _levels[i] ? .8f : .4f);
                    if (next < .025f) next = 0;
                    if (Math.Abs(next - _levels[i]) >= .01f || (next == 0 && _levels[i] != 0))
                    { _levels[i] = next; _dirty = true; }
                }
            }
            double fraction = state.Progress.Available ? state.Progress.Fraction(now) : -1;
            if (Math.Abs(fraction - _lastFraction) >= .002 || (fraction < 0 && _lastFraction >= 0)) _dirty = true;
            if (_feedbackControl >= 0 && now >= _feedbackUntil) { _feedbackControl = -1; _dirty = true; }
            if (_dirty) Render(state, now, p);
        }
        catch (Exception ex) { RenderStatus = $"Errore widget (0x{ex.HResult:X8}); riprovo"; _dirty = true; }
    }

    private static Bitmap ConvertImage(BitmapSource source)
    {
        var converted = new FormatConvertedBitmap(source, System.Windows.Media.PixelFormats.Pbgra32, null, 0);
        var bitmap = new Bitmap(converted.PixelWidth, converted.PixelHeight, PixelFormat.Format32bppPArgb);
        try
        {
            var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                int stride = bitmap.Width * 4;
                var bytes = new byte[stride * bitmap.Height];
                converted.CopyPixels(bytes, stride, 0);
                for (int y = 0; y < bitmap.Height; y++)
                    Marshal.Copy(bytes, y * stride, IntPtr.Add(data.Scan0, y * data.Stride), stride);
            }
            finally { bitmap.UnlockBits(data); }
            return bitmap;
        }
        catch { bitmap.Dispose(); throw; }
    }

    private void Render(MediaState state, long now, TaskbarNative.Placement p)
    {
        if (_buffer == null || _buffer.Width != p.Width || _buffer.Height != p.Height)
        {
            _buffer?.Dispose(); _buffer = null; _buffer = new LayerBuffer(p.Width, p.Height);
        }
        var g = _buffer.Graphics;
        g.ResetTransform(); g.ResetClip(); g.CompositingMode = CompositingMode.SourceCopy;
        g.Clear(Color.Transparent); g.CompositingMode = CompositingMode.SourceOver;
        g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        float s = (float)p.Scale;
        float height = p.Height, width = p.Width;
        var white = Color.FromArgb(245, 245, 250);
        var muted = Color.FromArgb(210, 216, 225);
        var accent = Color.FromArgb(203, 166, 247);
        using var ink = new SolidBrush(white);
        using var sub = new SolidBrush(muted);
        using var mauve = new SolidBrush(accent);
        if (_settings.SurfaceOpacity > 0)
        {
            using var background = new SolidBrush(Color.FromArgb((int)Math.Round(_settings.SurfaceOpacity * 255), 27, 27, 31));
            g.FillRectangle(background, 0, 0, width, height);
        }
        float diameter = Math.Min(height - 2*s, 52*s);
        var ring = new RectangleF(2*s, (height-diameter)/2, diameter, diameter);
        float inset = 3.2f*s;
        var photo = RectangleF.Inflate(ring, -inset, -inset);
        if (_cover != null)
        {
            using var clip = new GraphicsPath();
            clip.AddEllipse(photo); var gs = g.Save();
            g.SetClip(clip); g.DrawImage(_cover, photo); g.Restore(gs);
        }
        else
        {
            using var note = new Font("Segoe UI Symbol", 17*s, FontStyle.Regular, GraphicsUnit.Pixel);
            using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("♪", note, sub, photo, center);
        }
        using (var neutral = new Pen(Color.FromArgb(105, 235, 230, 245), 1.4f*s))
            g.DrawEllipse(neutral, ring);
        _lastFraction = state.Progress.Available ? state.Progress.Fraction(now) : -1;
        if (_lastFraction > 0)
        {
            using var pen = new Pen(accent, 2*s) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            if (_lastFraction >= .999) g.DrawEllipse(pen, ring);
            else g.DrawArc(pen, ring, -90, (float)(_lastFraction * 360));
        }
        float barsWidth = _settings.Visualizer ? 61*s : 0;
        float buttonWidth = 29*s, buttonHeight = Math.Min(height, 34*s);
        float controlsLeft = width - barsWidth - 3*buttonWidth - 7*s;
        float textLeft = ring.Right + 8*s, textWidth = Math.Max(1, controlsLeft - textLeft - 5*s);
        using var titleFont = new Font("Segoe UI", 13*s, FontStyle.Regular, GraphicsUnit.Pixel);
        using var artistFont = new Font("Segoe UI", 11.5f*s, FontStyle.Regular, GraphicsUnit.Pixel);
        using var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        string title = state.HasSession && state.Title.Length > 0 ? state.Title : _settings.Source.ToString();
        string artist = state.HasSession ? state.Artist : "In attesa della sorgente";
        g.DrawString(title, titleFont, ink, new RectangleF(textLeft, height/2-16*s, textWidth, 19*s), fmt);
        g.DrawString(artist, artistFont, sub, new RectangleF(textLeft, height/2+1*s, textWidth, 17*s), fmt);
        for (int i=0;i<3;i++)
        {
            var r = new RectangleF(controlsLeft + i*buttonWidth, (height-buttonHeight)/2, buttonWidth, buttonHeight);
            _buttons[i] = r;
            bool enabled = i == 0 ? state.Previous : i == 1 ? state.Toggle : state.Next;
            // Alpha 1 makes the full button hit-testable without a visible backdrop.
            using var hit = new SolidBrush(_feedbackControl == i && now < _feedbackUntil
                ? Color.FromArgb(95, 203, 166, 247) : Color.FromArgb(1, 0, 0, 0));
            g.FillRectangle(hit, r);
            using var glyph = new SolidBrush(enabled ? white : Color.FromArgb(85, white));
            float cx = r.Left+r.Width/2, cy=r.Top+r.Height/2, d=6.5f*s;
            if (i == 1 && state.Playing)
            {
                g.FillRectangle(glyph, cx-4.8f*s, cy-d, 3.2f*s, 2*d);
                g.FillRectangle(glyph, cx+1.6f*s, cy-d, 3.2f*s, 2*d);
            }
            else if (i == 0)
            {
                g.FillPolygon(glyph, new[] { new PointF(cx+d,cy-d),new PointF(cx-d+2*s,cy),new PointF(cx+d,cy+d) });
                g.FillRectangle(glyph,cx-d-1.6f*s,cy-d,2*s,2*d);
            }
            else
            {
                g.FillPolygon(glyph,new[] { new PointF(cx-d,cy-d),new PointF(i==2?cx+d-2*s:cx+d,cy),new PointF(cx-d,cy+d) });
                if (i==2) g.FillRectangle(glyph,cx+d-.4f*s,cy-d,2*s,2*d);
            }
        }
        if (_settings.Visualizer)
        {
            float x0 = width-barsWidth-2*s, slot=barsWidth/Spectrum.Bands, maxH=Math.Min(26*s,height-8*s);
            using var idle = new SolidBrush(Color.FromArgb(85, 203, 166, 247));
            for (int i=0;i<Spectrum.Bands;i++)
            {
                float h = Math.Max(2*s, maxH*_levels[i]);
                g.FillRectangle(_levels[i]>.025f?mauve:idle, x0+i*slot, (height-h)/2, Math.Max(1,slot-2*s), h);
            }
        }
        if (_buffer.Present(_window.Handle,p)) { _dirty = false; RenderStatus = "Layered HWND · alpha per pixel"; }
        else { _dirty = true; RenderStatus = $"UpdateLayeredWindow: errore {Marshal.GetLastPInvokeError()}"; }
    }

    private void Click(int x, int y)
    {
        var state = _lastState;
        if (!_visible || state == null) return;
        for(int i=0;i<_buttons.Length;i++)
        {
            if (!_buttons[i].Contains(x,y)) continue;
            bool enabled=i==0?state.Previous:i==1?state.Toggle:state.Next;
            if (!enabled) return;
            _feedbackControl=i; _feedbackUntil=Environment.TickCount64+180; _dirty=true;
            _media.Command(i==0?MediaAction.Previous:i==1?MediaAction.Toggle:MediaAction.Next);
            Tick(); return;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed=true; _timer.Stop(); _layout.Dispose(); _audio.SetTarget(0);
        _window.Dispose(); _buffer?.Dispose(); _cover?.Dispose();
    }
}
