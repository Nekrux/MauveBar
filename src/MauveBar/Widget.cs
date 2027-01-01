using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Diagnostics;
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
        private readonly IntPtr _arrow;
        public Overlay(Widget owner)
        {
            _owner = owner;
            _arrow = TaskbarNative.ArrowCursor();
            CreateHandle(new Forms.CreateParams { Caption = "MauveBar widget", X = -32000, Y = -32000,
                Width = 1, Height = 1, Style = unchecked((int)0x80000000),
                ExStyle = 0x08000000 | 0x00000080 | 0x00080000 | 0x00000008 });
        }
        protected override void WndProc(ref Forms.Message m)
        {
            if (m.Msg == 0x0020 && _arrow != IntPtr.Zero) // WM_SETCURSOR
            {
                TaskbarNative.SetArrowCursor(_arrow);
                m.Result = new IntPtr(1); return; // handled, don't inherit WinForms' class cursor
            }
            if (m.Msg == 0x0021) { m.Result = new IntPtr(3); return; } // MA_NOACTIVATE
            if(m.Msg==0x020A) // WM_MOUSEWHEEL, screen pixels; opt-in, no global hook.
            {
                int packed=unchecked((int)m.LParam.ToInt64());
                int delta=(short)(m.WParam.ToInt64()>>16);
                if(_owner.Wheel((short)(packed&0xFFFF),(short)(packed>>16),delta/120))
                {m.Result=IntPtr.Zero;return;}
            }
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
    private AdvancedPopup? _popup;
    private RectangleF _coverHit, _controlsHit, _visualizerHit;
    private readonly float[] _wave = new float[Spectrum.WavePoints], _energy = new float[Spectrum.EnergyPoints];
    private readonly float[] _detail = new float[Spectrum.Bands], _detailLevels = new float[Spectrum.Bands];
    private readonly PointF[] _mirrorLine=new PointF[Spectrum.Bands], _pulseLine=new PointF[Spectrum.EnergyPoints];
    private float _waveGain;
    private readonly PointF[] _waveLine = new PointF[Spectrum.WavePoints], _spectrumLine = new PointF[Spectrum.Bands];
    private bool _shellTransition, _waveWasActive;
    private TaskbarNative.Rect _screen;
    private bool _shellForeground;
    private int _orderRepairs;
    public string ExtrasStatus => _popup?.Status ?? "Chiuso";
    private LayerBuffer? _buffer;
    private Bitmap? _cover;
    private Color? _coverAccent;
    private Color Accent=>AppearancePolicy.Accent(_settings.Accent,_coverAccent);
    private string _titleKey="",_layoutTitle="";
    private float _titleMeasure,_titleViewport,_titleOffset,_layoutTextWidth;
    private long _titleStarted;
    private int _layoutWidth;
    private double _titleScale;
    private bool _titleMeasured;

    private BitmapSource? _lastImage;
    private MediaState? _lastState;
    private long _nextPlacement, _lastOrderCheck, _foregroundChangedAt, _hiddenSince = -1, _scanDeadline, _audioResumeAfter;
    private readonly PresentationPolicy.Guard _presentation = new();
    private bool _presentationHidden, _manualSuspend;
    private int _frames, _presentedFrames, _failedFrames;
    private readonly PlaybackDisplay _playbackDisplay = new();
    private bool _displayPlaying;
    private float _spectrumPeak;
    private long _coverRetryAt;
    private double _lastFrameMs, _peakFrameMs;
    private long _lastRestoreMs, _desktopDetectedAt = -1, _lastTick, _maxTickGap;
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
    public bool ManuallySuspended => _manualSuspend;
    public string CoverRenderStatus { get; private set; } = "In attesa";
    public string PlaybackRenderStatus => $"Icona: {(_displayPlaying ? "pausa" : "play")} | picco visualizzatore: {_spectrumPeak:F2}";
    public string PerformanceStatus => $"Frame: {_frames} (OK {_presentedFrames}, errori {_failedFrames}) · ultimo {_lastFrameMs:F1} ms · max {_peakFrameMs:F1} ms | ripristino dopo rilevamento desktop: {_lastRestoreMs} ms | max intervallo timer: {_maxTickGap} ms | ripristini ordine: {_orderRepairs} | {_popup?.Performance ?? "Popup non aperto"}";
    public Widget(Settings settings, MediaService media, ProcessAudio audio, Spectrum spectrum)
    {
        _settings = settings; _media = media; _audio = audio; _spectrum = spectrum;
        _window = new Overlay(this);
        _timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(50) };
        _timer.Tick += (_, _) => Tick();
        Tick(); _timer.Start();
    }

    public void ApplySettings(Settings settings)
    {
        bool reanchor = settings.AutoPosition && !_settings.AutoPosition;
        _popup?.Hide(discardReading:true); _popup?.Configure(settings); _settings = settings; _titleMeasured=false;_layoutWidth=0;_titleStarted=Environment.TickCount64; Array.Clear(_detailLevels); Array.Clear(_energy); Array.Clear(_wave); _waveGain=0; _dirty = true; _nextPlacement = 0;
        if (reanchor) RequestAnchor();
        Tick();
    }

    public void SetManualSuspended(bool suspended)
    {
        if (_disposed || _manualSuspend == suspended) return;
        _manualSuspend = suspended;
        _media.SetSuspended(suspended);
        if (suspended)
        {
            _timer.Stop(); SetHidden("Sospeso manualmente", Environment.TickCount64);
            _audio.SetAnalysisEnabled(false); _audio.SetTarget(0);
        }
        else
        {
            _presentation.Reset(); _presentationHidden = false; _nextPlacement = 0; _lastTick = 0;
            _audioResumeAfter = Environment.TickCount64 + 100;
            Tick(); _timer.Start();
        }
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

    private Settings EffectiveSettings(MediaState state)
    {
        if(_settings.LayoutMode==WidgetLayoutMode.Fixed)return _settings;
        string title=state.HasSession&&state.Title.Length>0?state.Title:_settings.Source.ToString();
        if(_layoutWidth==0||_layoutTitle!=title)
        {
            _layoutTitle=title;
            using var bitmap=new Bitmap(1,1);
            using var g=Graphics.FromImage(bitmap);
            using var font=LayerText.Font(13.5f,_settings.SairaFont);
            _layoutTextWidth=LayerText.Measure(g,title,font);
            _layoutWidth=AppearancePolicy.Width(_settings.LayoutMode,_settings.Width,_layoutTextWidth,
                _settings.VisualizerWidth,_settings.CoverSize,_settings.Visualizer);
        }
        return _settings with {Width=_layoutWidth};
    }

    private void UpdatePlacement(long now, MediaState state, IntPtr foreground, bool changedForeground)
    {
        if (!TaskbarNative.TryFrame(out var bar, out var rect, out var scale, out var screen))
        {
            _presentation.Update(true, now, 0); _presentationHidden = true; _desktopDetectedAt = -1;
            SetHidden("Taskbar non disponibile o nascosta", now);
            return;
        }

        _screen = screen;
        // Guard before layout scans, rendering, or reordering. No extra restore delay:
        // returning to a desktop window restores on the first observation.
        var provisional = TaskbarNative.Place(EffectiveSettings(state), rect, scale, _centralLeft);
        bool fullscreen = !_shellForeground && _settings.HideInFullscreen &&
            TaskbarNative.IsFullscreenForeground(foreground, bar, _window.Handle, screen, scale);
        bool covered = !_shellForeground && !fullscreen && _settings.HideInFullscreen &&
            !TaskbarNative.HasVisibleSurface(bar, rect, provisional, foreground);
        if (_presentation.Update(fullscreen || covered, now, 0))
        {
            _presentationHidden = true; _desktopDetectedAt = -1;
            SetHidden(fullscreen ? "Schermo intero: rendering sospeso" : "Taskbar coperta", now);
            return;
        }
        if (_presentationHidden)
        {
            _presentationHidden = false;
            _desktopDetectedAt = now;
            // Do not defer restoration of the window itself. Audio may reconnect a moment later.
            _audioResumeAfter = now + 100;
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
                // Initial startup may wait on the one bounded scan; restoration never does.
                PlacementStatus = "Rilevamento gruppo centrale";
                return;
            }
        }
        _anchorStatus = _settings.AutoPosition
            ? _centralLeft != null ? "Sinistra delle icone centrali (ancora fissa)" : "Sinistra · stima fissa; ricalibra se necessario"
            : "Manuale · posizione fissa";
        var p = TaskbarNative.Place(EffectiveSettings(state), rect, scale, _centralLeft);
        if (_settings.HideWhenNoSource && !state.HasSession && state.AudioPid == 0)
        { SetHidden("Nessuna sorgente", now); return; }
        var previous = _placement;
        _placement = p;
        bool geometryChanged = previous != p;
        if (geometryChanged) { _dirty = true; _popup?.Hide(); }
        bool first = !_visible || !TaskbarNative.NativeVisible(_window.Handle);
        // Explorer can reorder the taskbar a little after Alt+Tab. Check more frequently
        // only during that short transition, never promote when already above the bar.
        long orderInterval = now - _foregroundChangedAt < 1000 ? 100 : 400;
        bool checkOrder = changedForeground || now - _lastOrderCheck >= orderInterval;
        bool wrongOrder = false;
        if (checkOrder)
        {
            _lastOrderCheck = now;
            wrongOrder = !TaskbarNative.IsTopmost(_window.Handle) || TaskbarNative.TaskbarAboveWidget(bar, _window.Handle);
            // Windows can leave a layered HWND logically visible but below the taskbar.
            // Test a guaranteed hit-testable button, never raise against an unrelated app.
            if (!wrongOrder && !first && !geometryChanged && _buttons[1].Width > 0)
            {
                var point = new TaskbarNative.Point(p.X + (int)(_buttons[1].Left+_buttons[1].Width/2),
                    p.Y + (int)(_buttons[1].Top+_buttons[1].Height/2));
                wrongOrder = TaskbarNative.HitWindow(bar, point);
            }
            if (wrongOrder) _orderRepairs++;
        }
        _visible = true; _hiddenSince = -1;
        if (first) _dirty = true;
        if (first || geometryChanged || wrongOrder || _shellTransition)
        {
            // If we already have a surface, show it immediately and refresh in this tick.
            // Only a genuinely new/moved surface needs to be drawn before first show.
            if (_buffer == null || geometryChanged || first || wrongOrder || _shellTransition) Render(state, now, p);
            bool force = first || wrongOrder || _shellTransition;
            _shellTransition = false;
            if (!TaskbarNative.Raise(_window.Handle, p, force))
            {
                _visible = false;
                PlacementStatus = "Riattivazione non riuscita; riprovo"; return;
            }
            if (_desktopDetectedAt >= 0)
            {
                _lastRestoreMs = Environment.TickCount64 - _desktopDetectedAt;
                _desktopDetectedAt = -1;
            }
        }
        PlacementStatus = _anchorStatus + (_shellForeground ? " · shell Windows" : "");
    }

    private void SetHidden(string reason, long now)
    {
        _popup?.Hide();
        PlacementStatus = reason;
        if (_visible || TaskbarNative.NativeVisible(_window.Handle))
        {
            TaskbarNative.Hide(_window.Handle);
            Array.Clear(_levels); Array.Clear(_detailLevels); Array.Clear(_energy); Array.Clear(_wave); _waveGain=0; _spectrumPeak = 0;
            _playbackDisplay.Reset();
        }
        _visible = false;
        if (_hiddenSince < 0) _hiddenSince = now;
    }

    private void Tick()
    {
        if (_disposed || _manualSuspend) return;
        try
        {
            long now = Environment.TickCount64;
            if (_lastTick != 0) _maxTickGap = Math.Max(_maxTickGap, now - _lastTick);
            _lastTick = now;
            var state = _media.State;
            if (state.SelectedSource != _settings.Source || state.SelectedRoute != _settings.Route || state.ExactId != _settings.ExactSessionId)
                state = MediaState.Empty;
            if (_lastState == null || !Equals(_lastState with { Progress = state.Progress }, state)) _dirty = true;
            if (_lastState == null || _lastState.SessionId != state.SessionId || _lastState.AudioPid != state.AudioPid)
                _playbackDisplay.Reset();
            _lastState = state;
            IntPtr foreground = TaskbarNative.Foreground;
            bool changedForeground = foreground != _foreground;
            if (changedForeground)
            {
                _foregroundChangedAt = now;
                bool wasShell = _shellForeground;
                _shellForeground = TaskbarNative.IsShellForeground(foreground);
                _shellTransition = wasShell || _shellForeground;
                _popup?.Hide();
            }
            _foreground = foreground;
            if (changedForeground || now >= _nextPlacement)
            {
                _nextPlacement = now + (_visible ? 100 : 50);
                UpdatePlacement(now, state, foreground, changedForeground);
            }
            // The chosen process is the only source of real samples. Do not shut down
            // capture because an SMTC provider says Paused/Changing while audio is playing.
            bool audioWanted = _settings.Visualizer && state.AudioPid > 0;
            bool grace = _hiddenSince >= 0 && now - _hiddenSince < 1500;
            bool audioReady = _visible && now >= _audioResumeAfter;
            bool keepExisting = (_visible || grace) && _audio.CapturedPid == state.AudioPid;
            _audio.SetAnalysisEnabled(audioWanted && _visible);
            _audio.SetTarget(audioWanted && (audioReady || keepExisting) ? state.AudioPid : 0);
            if (!_visible || _placement is not { } p)
            {
                // A fixed 50ms lightweight foreground check also when hidden, instead of
                // the 250ms delayed timer of 0.3. No graphics calls are made here.
                if (_timer.Interval.TotalMilliseconds != 50) _timer.Interval = TimeSpan.FromMilliseconds(50);
                return;
            }
            var cover = _media.Cover;
            var img = state.HasSession && cover.Key == state.TrackKey ? cover.Image : null;
            if (!ReferenceEquals(img, _lastImage) || (img != null && _cover == null && now >= _coverRetryAt))
            {
                _cover?.Dispose(); _cover = null; _coverAccent=null; _lastImage = img;
                CoverRenderStatus = img == null ? "Nessuna immagine per il brano corrente" : "Conversione copertina";
                if (img != null)
                {
                    try { _cover = ConvertImage(img); _coverAccent=SampleAccent(_cover); CoverRenderStatus = "Immagine pronta per il rendering"; }
                    catch (Exception ex)
                    {
                        CoverRenderStatus = $"Conversione fallita (0x{ex.HResult:X8})";
                        _coverRetryAt = now + 2500;
                    }
                }
                _dirty = true;
            }
            _spectrumPeak = 0;
            if (_settings.Visualizer)
            {
                if (audioWanted && _audio.CapturedPid == state.AudioPid) _spectrum.CopyTo(_read); else Array.Clear(_read);
                for (int i = 0; i < _levels.Length; i++)
                {
                    _spectrumPeak = Math.Max(_spectrumPeak, _read[i]);
                    float target = (float)Math.Clamp(_read[i] * _settings.Sensitivity, 0, 1);
                    float next = _levels[i] + (target - _levels[i]) * (target > _levels[i] ? .8f : .4f);
                    if (next < .025f) next = 0;
                    if (Math.Abs(next - _levels[i]) >= .01f || (next == 0 && _levels[i] != 0))
                    { _levels[i] = next; _dirty = true; }
                }
            }
            if (_settings.Visualizer)
            {
                bool haveSamples=audioWanted&&_audio.CapturedPid==state.AudioPid;
                if(VisualizerPolicy.UsesDetailSpectrum(_settings.VisualizerMode))
                {
                    if(haveSamples)_spectrum.CopyDetailTo(_detail);else Array.Clear(_detail);
                    for(int i=0;i<_detail.Length;i++)
                    {
                        float target=(float)Math.Clamp(_detail[i]*_settings.Sensitivity,0,1);
                        float next=_detailLevels[i]+(target-_detailLevels[i])*(target>_detailLevels[i]?.82f:.36f);
                        if(next<.01f)next=0;
                        if(Math.Abs(next-_detailLevels[i])>.005f||next==0&&_detailLevels[i]!=0)
                        { _detailLevels[i]=next;_dirty=true; }
                    }
                }
                else if(_settings.VisualizerMode==VisualizerStyle.Waveform)
                {
                    if(haveSamples)_spectrum.CopyWaveTo(_wave);else Array.Clear(_wave);
                    float peak=0;foreach(float v in _wave)peak=Math.Max(peak,Math.Abs(v));
                    float gain=VisualizerPolicy.WaveGain(peak,_settings.Sensitivity);
                    _waveGain=gain==0?0:_waveGain==0?gain:_waveGain+(gain-_waveGain)*.35f;
                    if(gain>0||_waveWasActive)_dirty=true;
                    _waveWasActive=gain>0;
                }
                else if(_settings.VisualizerMode is VisualizerStyle.Pulse or VisualizerStyle.Level)
                {
                    if(haveSamples)_spectrum.CopyEnergyTo(_energy);else Array.Clear(_energy);
                    bool active=false;foreach(float v in _energy)if(v>.001f){active=true;break;}
                    if(active||_waveWasActive)_dirty=true;_waveWasActive=active;
                }
            }
            bool playing = _playbackDisplay.Resolve(state.Playing, state.HasSession, _spectrumPeak > .12f,
                _media.CommandRejected, now);
            if (playing != _displayPlaying) { _displayPlaying = playing; _dirty = true; }
            double fraction = state.Progress.Available ? state.Progress.Fraction(now) : -1;
            if (Math.Abs(fraction - _lastFraction) >= .002 || (fraction < 0 && _lastFraction >= 0)) _dirty = true;
            if (_feedbackControl >= 0 && now >= _feedbackUntil) { _feedbackControl = -1; _dirty = true; }
            if(_titleMeasured&&Math.Abs(PlaylistTitlePolicy.Offset(_settings.TrackTitles,
                _titleMeasure/(float)p.Scale,_titleViewport/(float)p.Scale,now-_titleStarted)*(float)p.Scale-_titleOffset)>=.5f)
                _dirty=true;
            bool scrolling=_titleMeasured&&PlaylistTitlePolicy.Animates(_settings.TrackTitles,_titleMeasure,_titleViewport);
            double frameMs=scrolling?33:50;
            if(_timer.Interval.TotalMilliseconds!=frameMs)_timer.Interval=TimeSpan.FromMilliseconds(frameMs);
            if (_dirty) Render(state, now, p);
            UpdateHover(now, state, p);
        }
        catch (Exception ex) { RenderStatus = $"Errore widget (0x{ex.HResult:X8}); riprovo"; _dirty = true; }
    }

    private void UpdateHover(long now, MediaState state, TaskbarNative.Placement p)
    {
        if (!TaskbarNative.TryCursor(out var cursor)) { _popup?.Hide(); return; }
        var hover = AdvancedPopup.Kind.None;
        RectangleF anchor = default;
        float x = cursor.X-p.X, y = cursor.Y-p.Y;
        if (x >= 0 && x < p.Width && y >= 0 && y < p.Height && TaskbarNative.HitWindow(_window.Handle, cursor))
        {
            if (_coverHit.Contains(x,y) && state.HasSession) { hover = AdvancedPopup.Kind.Cover; anchor = _coverHit; }
            else if (_controlsHit.Contains(x,y) && (state.HasSession || state.AudioPid > 0))
            { hover = AdvancedPopup.Kind.Controls; anchor = _controlsHit; }
        }
        if (_popup == null && hover != AdvancedPopup.Kind.None)
        { _popup = new AdvancedPopup(_media); _popup.Configure(_settings); }
        _popup?.Update(now,p,_screen,hover,anchor,_buttons,_visualizerHit,cursor,state,_cover,Accent);
    }

    private static Color SampleAccent(Bitmap image)
    {
        var samples=new Color[64];
        for(int y=0;y<8;y++)for(int x=0;x<8;x++)
            samples[y*8+x]=image.GetPixel((2*x+1)*image.Width/16,(2*y+1)*image.Height/16);
        return AppearancePolicy.FromCover(samples);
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
        long started = Stopwatch.GetTimestamp();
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
        var accent = Accent;
        using var ink = new SolidBrush(white);
        using var sub = new SolidBrush(muted);
        using var mauve = new SolidBrush(accent);
        if (_settings.SurfaceOpacity > 0)
        {
            using var background = new SolidBrush(Color.FromArgb((int)Math.Round(_settings.SurfaceOpacity * 255), 27, 27, 31));
            g.FillRectangle(background, 0, 0, width, height);
        }
        float diameter = (float)PresentationPolicy.CoverDiameter(_settings.CoverSize, height, s);
        var ring = new RectangleF(4*s, (height-diameter)/2, diameter, diameter);
        _coverHit = RectangleF.Inflate(ring, 2*s, 2*s);
        using (var hit = new SolidBrush(Color.FromArgb(1,0,0,0))) g.FillRectangle(hit, _coverHit);
        float inset = 2.2f*s;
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
            using var pen = new Pen(accent, 1.6f*s) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            if (_lastFraction >= .999) g.DrawEllipse(pen, ring);
            else g.DrawArc(pen, ring, -90, (float)(_lastFraction * 360));
        }
        float barsWidth = _settings.Visualizer ? Math.Min(_settings.VisualizerWidth*s,
            Math.Max(55*s,width-(_settings.LayoutMode==WidgetLayoutMode.Compact?212:190)*s)) : 0;
        float buttonWidth = 29*s, buttonHeight = Math.Min(height, 34*s);
        float controlsLeft = width - barsWidth - 3*buttonWidth - 7*s;
        _visualizerHit = _settings.Visualizer ? new RectangleF(width-barsWidth-2*s, (height-buttonHeight)/2, barsWidth, buttonHeight) : RectangleF.Empty;
        _controlsHit = new RectangleF(controlsLeft, (height-buttonHeight)/2, width-controlsLeft, buttonHeight);
        using (var hit = new SolidBrush(Color.FromArgb(1,0,0,0))) g.FillRectangle(hit, _controlsHit);
        float textLeft = ring.Right + 8*s, textWidth = Math.Max(1, controlsLeft - textLeft - 5*s);
        using var titleFont=LayerText.Font(13.5f*s,_settings.SairaFont);
        using var artistFont=LayerText.Font(11.5f*s,_settings.SairaFont);
        string title=state.HasSession&&state.Title.Length>0?state.Title:_settings.Source.ToString();
        string artist=state.HasSession?state.Artist:"In attesa della sorgente";
        var titleBox=LayerText.Pixels(new RectangleF(textLeft/s,height/(2*s)-17,textWidth/s,19),s);
        var artistBox=LayerText.Pixels(new RectangleF(textLeft/s,height/(2*s)+1,textWidth/s,16),s);
        string key=state.TrackKey+"\n"+title;
        if(!_titleMeasured||_titleKey!=key||_titleScale!=s||_titleViewport!=titleBox.Width)
        {
            _titleKey=key;_titleScale=s;_titleViewport=titleBox.Width;
            _titleMeasure=LayerText.Measure(g,title,titleFont);_titleStarted=now;_titleMeasured=true;
        }
        _titleOffset=PlaylistTitlePolicy.Offset(_settings.TrackTitles,_titleMeasure/s,_titleViewport/s,now-_titleStarted)*s;
        LayerText.Draw(g,title,titleFont,ink,titleBox,_settings.TrackTitles,_titleOffset,_titleMeasure,PlaylistTitlePolicy.Gap*s);
        if(_settings.SourceBadge&&artistBox.Width>42*s)
        {
            string label=_settings.Source switch {PlayerSource.Spotifast=>"SF",PlayerSource.Soloist=>"SO",_=>"SP"};
            var badge=new RectangleF(artistBox.Left,artistBox.Top+2*s,20*s,12*s);
            using var badgeBg=new SolidBrush(Color.FromArgb(65,accent));
            g.FillRectangle(badgeBg,badge);
            using var badgeFont=LayerText.Font(9*s,_settings.SairaFont);
            LayerText.Draw(g,label,badgeFont,mauve,badge,center:true);
            artistBox=RectangleF.FromLTRB(badge.Right+4*s,artistBox.Top,artistBox.Right,artistBox.Bottom);
        }
        LayerText.Draw(g,artist,artistFont,sub,artistBox);
        for (int i=0;i<3;i++)
        {
            var r = new RectangleF(controlsLeft + i*buttonWidth, (height-buttonHeight)/2, buttonWidth, buttonHeight);
            _buttons[i] = r;
            bool enabled = i == 0 ? state.Previous : i == 1 ? state.Toggle : state.Next;
            // Alpha 1 makes the full button hit-testable without a visible backdrop.
            using var hit = new SolidBrush(Color.FromArgb(1,0,0,0));
            g.FillRectangle(hit, r);
            using var glyph = new SolidBrush(enabled ? white : Color.FromArgb(85, white));
            float cx=r.Left+r.Width/2,cy=r.Top+r.Height/2,d=6.2f*s;
            float radius=11.4f*s;
            var circle=new RectangleF(cx-radius,cy-radius,radius*2,radius*2);
            if(_feedbackControl==i&&now<_feedbackUntil)
            {using var feedback=new SolidBrush(Color.FromArgb(75,accent));g.FillEllipse(feedback,circle);}
            using(var border=new Pen(Color.FromArgb(enabled?(i==1?160:94):48,i==1?accent:white),1.05f*s))
                g.DrawEllipse(border,circle);
            if (i == 1 && _displayPlaying)
            {
                g.FillRectangle(glyph, cx-4.2f*s, cy-d, 2.8f*s, 2*d);
                g.FillRectangle(glyph, cx+1.4f*s, cy-d, 2.8f*s, 2*d);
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
        if (_settings.Visualizer) DrawVisualizer(g, _visualizerHit, height, s, mauve, accent);
        if (_buffer.Present(_window.Handle,p)) { _dirty = false; _presentedFrames++; RenderStatus = "Layered HWND · frame aggiornato"; }
        else { int err = Marshal.GetLastPInvokeError(); _dirty = true; _failedFrames++; RenderStatus = $"UpdateLayeredWindow: errore {err}"; }
        _lastFrameMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        _peakFrameMs = Math.Max(_peakFrameMs, _lastFrameMs);
        _frames++;
    }

    private void DrawVisualizer(Graphics g, RectangleF area, float height, float s, Brush accent, Color color)
    {
        float maxH=Math.Min(_settings.VisualizerHeight*s,height-6*s),cy=height/2,bottom=cy+maxH/2;
        using var idle=new SolidBrush(Color.FromArgb(85,color));
        using var line=new Pen(color,1.9f*s){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
        void Baseline()
        { if(_settings.ShowBaseline){using var dim=new Pen(Color.FromArgb(85,color),1.2f*s);g.DrawLine(dim,area.Left,cy,area.Right,cy);} }
        if(_settings.VisualizerMode==VisualizerStyle.Waveform)
        {
            if(_waveGain<=0){Baseline();return;}
            for(int i=0;i<_wave.Length;i++)
                _waveLine[i]=new PointF(area.Left+i*area.Width/(_wave.Length-1),cy-Math.Clamp(_wave[i]*_waveGain,-1,1)*maxH/2);
            g.DrawLines(line,_waveLine);return;
        }
        if(VisualizerPolicy.UsesDetailSpectrum(_settings.VisualizerMode))
        {
            bool mirror=_settings.VisualizerMode==VisualizerStyle.Mirror,active=false;
            for(int i=0;i<_detailLevels.Length;i++)
            {
                float v=_detailLevels[i];if(v>.01f)active=true;
                float x=area.Left+i*area.Width/(_detailLevels.Length-1);
                _spectrumLine[i]=new(x,mirror?cy-v*maxH/2:bottom-v*maxH);
                _mirrorLine[i]=new(x,cy+v*maxH/2);
            }
            if(!active){Baseline();return;}
            // Round joins with small bezier-like segments; no overshoot out of taskbar.
            var saved=g.Save();g.SetClip(new RectangleF(area.Left,cy-maxH/2-2*s,area.Width,maxH+4*s));
            g.DrawCurve(line,_spectrumLine,.28f);
            if(mirror)g.DrawCurve(line,_mirrorLine,.28f);
            g.Restore(saved);return;
        }
        if(_settings.VisualizerMode==VisualizerStyle.Pulse)
        {
            bool active=false;
            for(int i=0;i<_energy.Length;i++)
            {
                float v=(float)Math.Clamp(_energy[i]*_settings.Sensitivity,0,1);if(v>.01f)active=true;
                _pulseLine[i]=new(area.Left+i*area.Width/(_energy.Length-1),bottom-v*maxH);
            }
            if(!active){Baseline();return;}
            var saved=g.Save();g.SetClip(new RectangleF(area.Left,cy-maxH/2-2*s,area.Width,maxH+4*s));
            g.DrawCurve(line,_pulseLine,.3f);g.Restore(saved);return;
        }
        if(_settings.VisualizerMode==VisualizerStyle.Level)
        {
            float v=(float)Math.Clamp(_energy[^1]*_settings.Sensitivity,0,1);
            int n=24;float slot=area.Width/n,h=Math.Max(3*s,maxH*.48f);
            for(int i=0;i<n;i++)
            {
                bool on=(i+.5f)/n<=v;if(!on&&!_settings.ShowBaseline)continue;
                g.FillRectangle(on?accent:idle,area.Left+i*slot+1*s,cy-h/2,Math.Max(1,slot-2*s),h);
            }
            return;
        }
        int count=Math.Clamp(_settings.BarCount,8,Spectrum.Bands);float cell=area.Width/count;
        for(int i=0;i<count;i++)
        {
            int first=i*Spectrum.Bands/count,end=(i+1)*Spectrum.Bands/count;float level=0;
            for(int band=first;band<end;band++)level=Math.Max(level,_levels[band]);
            if(level<=.025f&&!_settings.ShowBaseline)continue;
            float cx=area.Left+(i+.5f)*cell;
            if(_settings.VisualizerMode==VisualizerStyle.Dots)
            {
                int dots=(int)Math.Round(level*4);float r=Math.Min(1.7f*s,cell*.28f),gap=maxH/9;
                for(int j=-dots;j<=dots;j++)g.FillEllipse(level>.025f?accent:idle,cx-r,cy+j*gap-r,r*2,r*2);
                continue;
            }
            if(_settings.VisualizerMode==VisualizerStyle.Segments)
            {
                int rows=Math.Clamp((int)(maxH/(3.5f*s)),4,9),lit=Math.Max(1,(int)Math.Round(level*rows));
                float row=maxH/rows, top=_settings.CenterBars?cy-lit*row/2:bottom-lit*row;
                for(int j=0;j<lit;j++)g.FillRectangle(level>.025f?accent:idle,cx-cell*.34f,top+j*row,cell*.68f,Math.Max(1,row-1.1f*s));
                continue;
            }
            float thickness=Math.Max(1.2f*s,cell-2*s),h=Math.Max(thickness,maxH*level),y=_settings.CenterBars?cy-h/2:bottom-h;
            Brush brush=level>.025f?accent:idle;float radius=thickness/2;
            if(h<=thickness+.01f)g.FillEllipse(brush,cx-radius,y,thickness,h);
            else{g.FillRectangle(brush,cx-radius,y+radius,thickness,h-thickness);g.FillEllipse(brush,cx-radius,y,thickness,thickness);g.FillEllipse(brush,cx-radius,y+h-thickness,thickness,thickness);}
        }
    }

    private bool Wheel(int screenX,int screenY,int detents)
    {
        if(!_settings.WheelVolume||!_visible||_placement is not { } p||!_visualizerHit.Contains(screenX-p.X,screenY-p.Y))return false;
        return _popup?.AdjustVolume(detents,Environment.TickCount64)==true;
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
            if (!_media.Command(i==0?MediaAction.Previous:i==1?MediaAction.Toggle:MediaAction.Next)) return;
            long now = Environment.TickCount64;
            _feedbackControl=i; _feedbackUntil=now+180; _dirty=true;
            if (i == 1) _playbackDisplay.ToggleIntent(!_displayPlaying, now);
            Tick(); return;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed=true; _timer.Stop(); _layout.Dispose(); _audio.SetTarget(0);
        _popup?.Dispose(); _window.Dispose(); _buffer?.Dispose(); _cover?.Dispose();
    }
}
