using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Diagnostics;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace MauveBar;

// One non-activating layered surface shared between the two independent hover regions.
// Frame clock is active only while a popup is visible. No global input hook or idle polling.
internal sealed class AdvancedPopup : Forms.NativeWindow, IDisposable
{
    internal enum Kind { None, Cover, Controls }
    private readonly MediaService _media;
    private readonly PlayerVolume _volume;
    private readonly SpotifastLocal _direct;
    private LayerBuffer? _buffer;
    private TaskbarNative.Placement _place;
    private Kind _kind, _candidate;
    private long _entered, _lastInside, _nextFrame, _nextRead, _lastDrag, _openedAt;
    private readonly DispatcherTimer _frameTimer;
    private Bitmap? _image;
    private bool _frameDirty, _animate;
    private TaskbarNative.Point? _lastPointer;
    private SpotifastLocal.Reading? _lastDirect;
    private PlayerVolume.Reading? _lastVolume;
    private int _frames;
    private double _maxFrameMs;
    public string Performance=>$"Popup: {_frames} frame · max {_maxFrameMs:F1} ms";
    private bool _visible, _drag;
    private float? _dragLevel;
    private long _dragUntil;
    private RectangleF _repeat, _shuffle, _slider, _ring, _volumeArea, _speaker, _timeHit, _heartHit;
    private bool _remainingTime, _sairaFont=true, _showFavorite=true;
    private Color Accent=AppearancePolicy.Mauve;
    private readonly MuteMemory _mute=new();
    private bool _speakerPressed;
    private PlaylistTitleMotion _titleMotion;
    private readonly float[] _titleWidths=new float[4], _titleOffsets=new float[4];
    private float _titleViewport;

    private readonly RectangleF[] _pinHit=new RectangleF[4], _pinShuffleHit=new RectangleF[4], _pinPlayHit=new RectangleF[4];
    private PinnedPlaylist[] _pins=Array.Empty<PinnedPlaylist>();
    private Bitmap?[] _art=Array.Empty<Bitmap?>();
    private MediaState _state=MediaState.Empty;
    private readonly IntPtr _arrow;
    private static readonly Color Ink=Color.FromArgb(232,230,245), Muted=Color.FromArgb(174,172,196);
    private Color _surface=Color.FromArgb(242,59,57,84);
    public string Status => !_visible ? "Chiuso" : SpotifastLocal.Eligible(_state) ? _direct.State.Status
        : _kind==Kind.Cover ? "Copertina / SMTC" : _volume.State.Status;

    public AdvancedPopup(MediaService media)
    {
        _media=media;
        _volume=new PlayerVolume(() => _media.Suspended ? MediaState.Empty : _media.State);
        _direct=new SpotifastLocal(() => _media.Suspended ? MediaState.Empty : _media.State);
        _arrow=TaskbarNative.ArrowCursor();
        _frameTimer=new DispatcherTimer(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(16)};
        _frameTimer.Tick+=(_,_)=>Frame();
        CreateHandle(new Forms.CreateParams { Caption="MauveBar controlli", X=-32000,Y=-32000,Width=1,Height=1,
            Style=unchecked((int)0x80000000),ExStyle=0x08000000|0x00000080|0x00080000|0x00000008 });
    }
    public void Configure(Settings settings)
    {
        foreach(var bitmap in _art) bitmap?.Dispose();
        _surface=Color.FromArgb((int)Math.Round(settings.OverlayOpacity*255),59,57,84);
        _titleMotion=settings.PlaylistTitles; _sairaFont=settings.SairaFont;_showFavorite=settings.ShowFavorite;
        _pins=PinnedPlaylist.Normalize(settings.Playlists); _art=new Bitmap?[_pins.Length];
        for(int i=0;i<_pins.Length;i++)
        {
            if (_pins[i].Thumbnail.Length==0) continue;
            try
            {
                using var input=new MemoryStream(Convert.FromBase64String(_pins[i].Thumbnail));
                using var decoded=Image.FromStream(input,false,true);
                if(decoded.Width<=384 && decoded.Height<=384) _art[i]=new Bitmap(decoded);
            }
            catch { }
        }
    }

    private static bool Inside(TaskbarNative.Placement p, TaskbarNative.Point pt) =>
        pt.X>=p.X && pt.X<p.X+p.Width && pt.Y>=p.Y && pt.Y<p.Y+p.Height;

    public void Update(long now,TaskbarNative.Placement widget,TaskbarNative.Rect screen,
        Kind hover,RectangleF anchor,RectangleF[] buttons,RectangleF visualizer,TaskbarNative.Point cursor,MediaState state,Bitmap? image,Color accent)
    {
        if(_state.AudioPid!=state.AudioPid || _state.SelectedSource!=state.SelectedSource ||
            _state.SelectedRoute!=state.SelectedRoute || _state.SessionId!=state.SessionId) Hide(discardReading:true);
        if(_state.TrackKey!=state.TrackKey) _nextRead=0;
        if(!Equals(_state,state)||!ReferenceEquals(_image,image))_frameDirty=true;
        _state=state;_image=image;
        if(Accent!=accent){Accent=accent;_frameDirty=true;}
        if(_drag && (Forms.Control.MouseButtons & Forms.MouseButtons.Left)==0)
        { _drag=false;TaskbarNative.EndCapture(); }
        if(_visible && hover==_kind) _lastInside=now;
        if(_visible && hover!=Kind.None && hover!=_kind) Hide();
        if(_visible)
        {
            if(_drag || (Inside(_place,cursor)&&TaskbarNative.HitWindow(Handle,cursor))) _lastInside=now;
            if(now-_lastInside>HoverPolicy.CloseGraceMs){Hide();return;}
        }
        else
        {
            if(hover==Kind.None)
            {
                if(_candidate!=Kind.None){_direct.ClearPending();_volume.ClearPending();}
                _candidate=Kind.None;return;
            }
            if(_candidate!=hover)
            {
                _candidate=hover;_entered=now;
                // Start a read at hover entry; no blocking on the UI thread.
                if(SpotifastLocal.Eligible(state))_direct.Request(state);
                else if(hover==Kind.Controls&&state.SelectedSource==PlayerSource.Spotify)_volume.Request(state);
                return;
            }
            if(now-_entered<HoverPolicy.OpenDelayMs)return;
            _kind=hover;_lastInside=now;_nextFrame=0;_nextRead=now+350;_dragLevel=null;
            _openedAt=now;_animate=System.Windows.SystemParameters.ClientAreaAnimation;
            _lastPointer=null;_lastDirect=null;_lastVolume=null;_frameDirty=true;
            Array.Clear(_titleWidths);Array.Clear(_titleOffsets);_titleViewport=0;
            float s=(float)widget.Scale;
            bool cover=_kind==Kind.Cover;
            bool hasPins=cover && _pins.Length>0 && SpotifastLocal.Eligible(state);
            int width=cover?(int)Math.Round((hasPins?372:134)*s):
                (int)Math.Round(anchor.Width+8*s+Math.Max(0,150*s-visualizer.Width));
            int height=(int)Math.Round((cover?Math.Max(135,hasPins?12+_pins.Length*40:135):35)*s);
            int x=cover?widget.X+(int)(anchor.Left+anchor.Width/2-67*s):widget.X+(int)(anchor.Left-4*s);
            x=Math.Clamp(x,screen.Left,Math.Max(screen.Left,screen.Right-width));
            int gap=Math.Max(2,(int)Math.Round(4*s));
            int y=widget.Y-height-gap;
            if(y<screen.Top)y=widget.Y+widget.Height+gap;
            y=Math.Clamp(y,screen.Top,Math.Max(screen.Top,screen.Bottom-height));
            _place=new(x,y,width,height,s);
            if(!cover)
            {
                float LocalX(float px)=>(widget.X+px-x)/s;
                float prev=LocalX(buttons[0].Left+buttons[0].Width/2), next=LocalX(buttons[2].Left+buttons[2].Width/2);
                _repeat=new RectangleF(prev-14,3,28,29); _shuffle=new RectangleF(next-14,3,28,29);
                float left=visualizer.Width>0?LocalX(visualizer.Left):LocalX(buttons[2].Right)+8;
                float right=width/s-5;
                left=Math.Clamp(left,Math.Max(0,_shuffle.Right+2),Math.Max(_shuffle.Right+2,right-145));
                _volumeArea=new RectangleF(left,3,Math.Max(0,right-left),29);
                _slider=new RectangleF(_volumeArea.Left+33,3,Math.Max(18,_volumeArea.Width-73),29);
                _speaker=new RectangleF(_volumeArea.Left,3,24,29);
            }
            if(_buffer==null||_buffer.Width!=width||_buffer.Height!=height)
            { _buffer?.Dispose();_buffer=new LayerBuffer(width,height); }
            _visible=true;
            if(!Draw(now,image,HoverPolicy.FadeAlpha(0,_animate))||!TaskbarNative.Raise(Handle,_place,true)){Hide();return;}
            _frameTimer.Start();
        }
        if(now>=_nextRead && !_drag && now>=_dragUntil)
        {
            _nextRead=now+650;
            if(SpotifastLocal.Eligible(state)) _direct.Request(state);
            else if(_kind==Kind.Controls && state.SelectedSource==PlayerSource.Spotify) _volume.Request(state);
        }
    }

    private void Frame()
    {
        if(!_visible){_frameTimer.Stop();return;}
        try
        {
            long now=Environment.TickCount64;
            bool fading=_animate&&now-_openedAt<=HoverPolicy.FadeMs+16;
            TaskbarNative.Point? pointer=TaskbarNative.TryCursor(out var pt)&&Inside(_place,pt)?pt:null;
            bool moved=pointer.HasValue!=_lastPointer.HasValue ||
                (pointer.HasValue&&_lastPointer.HasValue&&(pointer.Value.X!=_lastPointer.Value.X||pointer.Value.Y!=_lastPointer.Value.Y));
            var direct=_direct.State;var volume=_volume.State;
            bool changed=!ReferenceEquals(_lastDirect,direct)||!ReferenceEquals(_lastVolume,volume);
            bool scrolling=false;
            if(_kind==Kind.Cover&&_titleMotion!=PlaylistTitleMotion.Static)
                for(int i=0;i<_pins.Length;i++)
                {
                    float offset=PlaylistTitlePolicy.Offset(_titleMotion,_titleWidths[i],_titleViewport,now-_openedAt);
                    if(Math.Abs(offset-_titleOffsets[i])>=.32f){scrolling=true;break;}
                }
            if(!HoverPolicy.NeedsFrame(_frameDirty||changed||scrolling,moved,fading,now,_nextFrame))return;
            _lastPointer=pointer;_lastDirect=direct;_lastVolume=volume;_frameDirty=false;
            _nextFrame=now+(_kind==Kind.Cover?100:250);
            long start=Stopwatch.GetTimestamp();
            if(!Draw(now,_image,HoverPolicy.FadeAlpha(now-_openedAt,_animate))){Hide();return;}
            _frames++;_maxFrameMs=Math.Max(_maxFrameMs,Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        catch{Hide();}
    }

    private SpotifastSnapshot? Snapshot(long now)=>_direct.Available(_state,now);
    private float? Volume(long now)
    {
        if(_dragLevel.HasValue&&(_drag||now<_dragUntil)) return _dragLevel;
        if(SpotifastLocal.Eligible(_state)) return Snapshot(now) is { } s ? s.Volume/100f : null;
        var volume=_volume.State;
        return _state.SelectedSource==PlayerSource.Spotify&&volume.Pid==_state.AudioPid?volume.Level:null;
    }

    private bool Draw(long now, Bitmap? image,byte alpha=255)
    {
        if(_buffer==null)return false;
        var g=_buffer.Graphics;
        g.ResetTransform();g.ResetClip();g.CompositingMode=CompositingMode.SourceCopy;
        g.Clear(Color.Transparent);g.CompositingMode=CompositingMode.SourceOver;
        g.SmoothingMode=SmoothingMode.AntiAlias;g.InterpolationMode=InterpolationMode.HighQualityBicubic;
        g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
        float s=(float)_place.Scale;g.ScaleTransform(s,s);
        float w=_place.Width/s,h=_place.Height/s;
        using var panel=Rounded(new RectangleF(1,1,w-2,h-2),8);
        using var background=new SolidBrush(_surface);
        using var border=new Pen(Color.FromArgb(85,167,155,204),.8f);
        g.FillPath(background,panel);g.DrawPath(border,panel);
        using var font=LayerText.Font(13*s,_sairaFont);
        using var titleFont=LayerText.Font(14*s,_sairaFont);
        using var fixedFont=LayerText.Font(12*s,_sairaFont);
        using var small=new Font("Segoe UI",11,FontStyle.Regular,GraphicsUnit.Pixel);
        using var ink=new SolidBrush(Ink);using var muted=new SolidBrush(Muted);using var accent=new SolidBrush(Accent);
        using var center=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,
            Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap};
        var snap=Snapshot(now);
        PointF? pointer=null;
        if(TaskbarNative.TryCursor(out var pt)) pointer=new PointF((pt.X-_place.X)/s,(pt.Y-_place.Y)/s);
        if(_kind==Kind.Cover)
        {
            float diameter=94, photoCenter=67, yCenter=h/2-8;
            _ring=new RectangleF(photoCenter-diameter/2,yCenter-diameter/2,diameter,diameter);
            var photo=RectangleF.Inflate(_ring,-5,-5);
            if(image!=null)
            {
                using var clip=new GraphicsPath();clip.AddEllipse(photo);var saved=g.Save();
                g.SetClip(clip);g.DrawImage(image,photo);g.Restore(saved);
            }
            else
            {
                using var note=new Font("Segoe UI Symbol",26,FontStyle.Regular,GraphicsUnit.Pixel);
                g.DrawString("♪",note,muted,photo,center);
            }
            using var basePen=new Pen(Color.FromArgb(104,156,153,176),2.8f);
            g.DrawEllipse(basePen,_ring);
            var progress=snap!=null&&snap.DurationMs>0
                ? new TrackProgress(snap.DurationMs/1000d,snap.PositionMs/1000d,_direct.State.At,snap.Playing)
                : _state.Progress;
            double f=progress.Available?progress.Fraction(now):0;
            bool canSeek=progress.Available&&(snap!=null||(_state.SeekEnabled&&_state.TrackKey.Length>0));
            double? pointed=canSeek&&pointer is { } pos?
                HoverPolicy.SeekFraction(pos.X-photoCenter,pos.Y-yCenter,_ring.Width/2,9):null;
            using var progressPen=new Pen(Accent,2.8f){StartCap=LineCap.Round,EndCap=LineCap.Round};
            if(f>=.999)g.DrawEllipse(progressPen,_ring);else if(f>0)g.DrawArc(progressPen,_ring,-90,(float)(f*360));
            void Dot(double at,Brush brush,float r)
            {
                double a=at*2*Math.PI;
                float x=photoCenter+(float)Math.Sin(a)*_ring.Width/2,y=yCenter-(float)Math.Cos(a)*_ring.Height/2;
                g.FillEllipse(brush,x-r,y-r,r*2,r*2);
            }
            if(canSeek)Dot(f,accent,3.2f);if(pointed.HasValue)Dot(pointed.Value,ink,4);
            double seconds=(pointed??f)*progress.Duration;
            string time=progress.Available?$"{(_remainingTime?"-"+Clock(progress.Duration-seconds):Clock(seconds))} / {Clock(progress.Duration)}":"—";
            _timeHit=new RectangleF(5,yCenter+diameter/2+5,124,20);
            if(progress.Available&&pointer is { } timeMouse&&_timeHit.Contains(timeMouse))
            { using var bg=new SolidBrush(Color.FromArgb(28,Accent));using var shape=Rounded(_timeHit,5);g.FillPath(bg,shape); }
            LayerText.Draw(g,time,font,ink,LayerText.Pixels(_timeHit,s),center:true);
            _heartHit=RectangleF.Empty;
            if(_showFavorite&&snap?.Saved is bool savedTrack)
            {
                _heartHit=new RectangleF(108,5,21,21);
                DrawIconButton(g,_heartHit,true,savedTrack,5,savedTrack,pointer,small);
            }
            Array.Clear(_pinHit);Array.Clear(_pinShuffleHit);Array.Clear(_pinPlayHit);
            if(w>200&&_pins.Length>0)
            {
                using var divider=new Pen(Color.FromArgb(80,Muted),.8f);
                g.DrawLine(divider,134,10,134,h-10);
                float rowY=(h-_pins.Length*40)/2;
                for(int i=0;i<_pins.Length;i++)
                {
                    var r=new RectangleF(141,rowY+i*40,w-147,38);_pinHit[i]=r;
                    bool over=pointer is { } mouse&&r.Contains(mouse);
                    if(over&&snap!=null){using var hover=new SolidBrush(Color.FromArgb(55,Accent));using var p=Rounded(r,5);g.FillPath(hover,p);}
                    var thumb=new RectangleF(r.Left+5,r.Top+4,30,30);
                    if(_art[i]!=null){using var clip=Rounded(thumb,4);var saved=g.Save();g.SetClip(clip);g.DrawImage(_art[i]!,FitImage(_art[i]!,thumb));g.Restore(saved);}
                    else
                    {
                        using var tile=Rounded(thumb,4);using var tileBrush=new SolidBrush(Color.FromArgb(80,Accent));
                        g.FillPath(tileBrush,tile);
                        using var note=new Font("Segoe UI Symbol",17,FontStyle.Regular,GraphicsUnit.Pixel);
                        g.DrawString("♫",note,muted,thumb,center);
                    }
                    _pinPlayHit[i]=new RectangleF(r.Right-29,r.Top+5,27,28);
                    _pinShuffleHit[i]=new RectangleF(r.Right-60,r.Top+5,27,28);
                    var titleBox=RectangleF.FromLTRB(thumb.Right+8,r.Top+1,_pinShuffleHit[i].Left-7,r.Bottom-1);
                    DrawPlaylistTitle(g,i,titleFont,snap!=null?ink:muted,titleBox,s,now);
                    DrawIconButton(g,_pinShuffleHit[i],snap!=null,false,1,false,pointer,small);
                    DrawIconButton(g,_pinPlayHit[i],snap!=null,false,4,false,pointer,small);
                }
            }
        }
        else
        {
            RepeatMode? repeat=snap?.Repeat??_state.Repeat;bool? shuffle=snap?.Shuffle??_state.Shuffle;
            bool repeatEnabled=snap!=null||(_state.RepeatEnabled&&repeat.HasValue);
            bool shuffleEnabled=snap!=null||(_state.ShuffleEnabled&&shuffle.HasValue);
            DrawIconButton(g,_repeat,repeatEnabled,repeat is RepeatMode.List or RepeatMode.Track,0,repeat==RepeatMode.Track,pointer,small);
            DrawIconButton(g,_shuffle,shuffleEnabled,shuffle==true,1,false,pointer,small);
            float? level=Volume(now);
            _mute.Observe(level);
            bool mutedVolume=level.HasValue&&level.Value<=0;
            DrawIconButton(g,_speaker,VolumeAvailable(now),mutedVolume,mutedVolume?3:2,false,pointer,small);
            float sy=_slider.Top+_slider.Height/2;
            using var line=new Pen(Color.FromArgb(112,Muted),3){StartCap=LineCap.Round,EndCap=LineCap.Round};
            g.DrawLine(line,_slider.Left,sy,_slider.Right,sy);
            if(level is float v)
            {
                float px=_slider.Left+_slider.Width*v;
                using var fill=new Pen(Accent,3){StartCap=LineCap.Round,EndCap=LineCap.Round};
                g.DrawLine(fill,_slider.Left,sy,px,sy);g.FillEllipse(accent,px-4,sy-4,8,8);
            }
            LayerText.Draw(g,level.HasValue?$"{Math.Round(level.Value*100)}%":"—",fixedFont,level.HasValue?ink:muted,
                LayerText.Pixels(new RectangleF(_slider.Right+4,3,35,29),s),center:true);
        }
        g.ResetTransform();return _buffer.Present(Handle,_place,alpha);
    }

    private void DrawPlaylistTitle(Graphics g,int index,Font font,Brush brush,RectangleF rect,float scale,long now)
    {
        string title=_pins[index].Title;
        var pixels=LayerText.Pixels(rect,scale);
        _titleViewport=pixels.Width/scale;
        if(_titleWidths[index]<=0)_titleWidths[index]=LayerText.Measure(g,title,font)/scale;
        float offset=PlaylistTitlePolicy.Offset(_titleMotion,_titleWidths[index],_titleViewport,now-_openedAt);
        _titleOffsets[index]=offset;
        LayerText.Draw(g,title,font,brush,pixels,_titleMotion,offset*scale,_titleWidths[index]*scale,PlaylistTitlePolicy.Gap*scale);
    }
    private static RectangleF FitImage(Image image,RectangleF box)
    {
        float s=Math.Min(box.Width/image.Width,box.Height/image.Height),w=image.Width*s,h=image.Height*s;
        return new RectangleF(box.Left+(box.Width-w)/2,box.Top+(box.Height-h)/2,w,h);
    }

    private static string Clock(double seconds)=>TimeSpan.FromSeconds(Math.Max(0,seconds)).ToString(seconds>=3600?@"h\:mm\:ss":@"m\:ss");
    private static GraphicsPath Rounded(RectangleF r,float radius)
    {
        var path=new GraphicsPath();float d=radius*2;
        path.AddArc(r.Left,r.Top,d,d,180,90);path.AddArc(r.Right-d,r.Top,d,d,270,90);
        path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.Left,r.Bottom-d,d,d,90,90);path.CloseFigure();return path;
    }
    private void DrawIconButton(Graphics g,RectangleF r,bool enabled,bool active,int icon,bool single,PointF? cursor,Font small)
    {
        if(enabled&&cursor is { } pt&&r.Contains(pt))
        { using var bg=new SolidBrush(Color.FromArgb(40,Accent));using var path=Rounded(r,6);g.FillPath(bg,path); }
        DrawIcon(g,r.Left+r.Width/2,r.Top+r.Height/2,icon,!enabled?Color.FromArgb(110,Muted):active?Accent:Ink,single,small);
    }
    // Same 18x18 optical box, stroke and center for repeat, shuffle and speaker.
    private static void DrawIcon(Graphics g,float x,float y,int icon,Color color,bool single,Font small)
    {
        using var pen=new Pen(color,1.55f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
        var saved=g.Save();g.TranslateTransform(x,y);
        if(icon==0)
        {
            g.DrawLines(pen,new[]{new PointF(-8,-2),new PointF(-8,-5),new PointF(-6,-6),new PointF(9,-6)});
            g.DrawLines(pen,new[]{new PointF(4,-10),new PointF(9,-6),new PointF(4,-2)});
            g.DrawLines(pen,new[]{new PointF(8,2),new PointF(8,5),new PointF(6,6),new PointF(-9,6)});
            g.DrawLines(pen,new[]{new PointF(-4,2),new PointF(-9,6),new PointF(-4,10)});
            if(single)
            {
                using var brush=new SolidBrush(color);
                using var format=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center};
                using var one=new Font("Segoe UI",9,FontStyle.Bold,GraphicsUnit.Pixel);
                g.DrawString("1",one,brush,new RectangleF(-5,-6,10,12),format);
            }
        }
        else if(icon==1)
        {
            // The broken lower branch makes the crossing legible at 16–18 px.
            g.DrawLines(pen,new[]{new PointF(-9,-5),new PointF(-6,-5),new PointF(-2,-1)});
            g.DrawLines(pen,new[]{new PointF(2,2),new PointF(5,5),new PointF(9,5)});
            g.DrawLines(pen,new[]{new PointF(6,2),new PointF(9,5),new PointF(6,8)});
            g.DrawLines(pen,new[]{new PointF(-9,5),new PointF(-6,5),new PointF(5,-5),new PointF(9,-5)});
            g.DrawLines(pen,new[]{new PointF(6,-8),new PointF(9,-5),new PointF(6,-2)});
        }
        else if(icon==5)
        {
            using var heart=new GraphicsPath();
            heart.StartFigure();
            heart.AddBezier(0,6,-3,3,-8,0,-7,-4);
            heart.AddBezier(-7,-4,-6,-8,-2,-8,0,-4);
            heart.AddBezier(0,-4,2,-8,6,-8,7,-4);
            heart.AddBezier(7,-4,8,0,3,3,0,6);
            heart.CloseFigure();
            if(single){using var fill=new SolidBrush(color);g.FillPath(fill,heart);}
            else g.DrawPath(pen,heart);
        }
        else if(icon==4)
        {
            using var brush=new SolidBrush(color);
            g.FillPolygon(brush,new[]{new PointF(-4,-6),new PointF(6,0),new PointF(-4,6)});
        }
        else
        {
            g.DrawPolygon(pen,new[]{new PointF(-9,-3),new PointF(-6,-3),new PointF(-1,-7),new PointF(-1,7),new PointF(-6,3),new PointF(-9,3)});
            if(icon==3){g.DrawLine(pen,3,-4,9,4);g.DrawLine(pen,9,-4,3,4);}
            else{g.DrawArc(pen,-4,-4,12,8,-55,110);g.DrawArc(pen,-5,-8,15,16,-50,100);}
        }
        g.Restore(saved);
    }
    private bool VolumeAvailable(long now)=>SpotifastLocal.Eligible(_state)?Snapshot(now)!=null:
        _state.SelectedSource==PlayerSource.Spotify&&_volume.State.Pid==_state.AudioPid&&_volume.State.Level.HasValue;

    protected override void WndProc(ref Forms.Message m)
    {
        if(m.Msg==0x0020&&_arrow!=IntPtr.Zero){TaskbarNative.SetArrowCursor(_arrow);m.Result=new IntPtr(1);return;}
        if(m.Msg==0x0021){m.Result=new IntPtr(3);return;}
        if(m.Msg==0x0215){_drag=false;_speakerPressed=false;}
        if(_visible&&(m.Msg==0x0201||m.Msg==0x0202||m.Msg==0x0200))
        {
            int packed=unchecked((int)m.LParam.ToInt64());float x=(short)(packed&0xFFFF)/(float)_place.Scale,y=(short)(packed>>16)/(float)_place.Scale;
            long now=Environment.TickCount64;var snap=Snapshot(now);
            if(m.Msg==0x0201&&_kind==Kind.Controls&&_speaker.Contains(x,y)&&VolumeAvailable(now))
            {_speakerPressed=true;TaskbarNative.Capture(Handle);}
            else if(m.Msg==0x0201&&_kind==Kind.Controls&&RectangleF.Inflate(_slider,3,0).Contains(x,y)&&VolumeAvailable(now))
            {_drag=true;TaskbarNative.Capture(Handle);SetVolume(x,now);}
            else if(m.Msg==0x0200&&_drag)SetVolume(x,now);
            else if(m.Msg==0x0202)
            {
                if(_drag){SetVolume(x,now,true);_drag=false;TaskbarNative.EndCapture();}
                else if(_kind==Kind.Controls)
                {
                    if(_speakerPressed)
                    {
                        _speakerPressed=false;TaskbarNative.EndCapture();
                        if(_speaker.Contains(x,y))ToggleMute(now);
                    }
                    else if(_repeat.Contains(x,y))
                    { if(snap!=null)_direct.Request(_state,SpotifastLocal.Action.Repeat);else if(_state.RepeatEnabled&&_state.Repeat.HasValue)_media.Command(MediaAction.Repeat); }
                    else if(_shuffle.Contains(x,y))
                    { if(snap!=null)_direct.Request(_state,SpotifastLocal.Action.Shuffle);else if(_state.ShuffleEnabled&&_state.Shuffle.HasValue)_media.Command(MediaAction.Shuffle); }
                }
                else if(_kind==Kind.Cover)
                {
                    if(_heartHit.Contains(x,y)&&snap?.Saved.HasValue==true)
                    { _direct.Request(_state,SpotifastLocal.Action.Favorite); }
                    else if(HoverPolicy.SeekFraction(x-_ring.Left-_ring.Width/2,y-_ring.Top-_ring.Height/2,_ring.Width/2,9) is double f)
                    {
                        if(snap!=null&&snap.DurationMs>0)_direct.Request(_state,SpotifastLocal.Action.Seek,f);
                        else if(_state.SeekEnabled&&_state.Progress.Available)_media.Command(MediaAction.Seek,f,_state.TrackKey);
                    }
                    else if(_timeHit.Contains(x,y))_remainingTime=!_remainingTime;
                    else if(snap!=null)
                        for(int i=0;i<_pins.Length;i++)
                        {
                            if(_pinShuffleHit[i].Contains(x,y))
                            { _direct.Request(_state,SpotifastLocal.Action.Playlist,pin:_pins[i] with {Shuffle=true});break; }
                            if(_pinPlayHit[i].Contains(x,y))
                            { _direct.Request(_state,SpotifastLocal.Action.Playlist,pin:_pins[i] with {Shuffle=false});break; }
                            if(_pinHit[i].Contains(x,y))
                            { _direct.Request(_state,SpotifastLocal.Action.Playlist,pin:_pins[i]);break; }
                        }
                }
            }
            if(m.Msg==0x0202)_speakerPressed=false;
            _frameDirty=true;
            m.Result=IntPtr.Zero;return;
        }
        base.WndProc(ref m);
    }
    private void SetVolume(float x,long now,bool force=false)
    {
        float value=HoverPolicy.SliderFraction(x,_slider.Left,_slider.Right);
        // Local thumb follows each mouse sample; coalesce player writes separately.
        _dragLevel=value;_dragUntil=now+650;_frameDirty=true;
        if(!force&&now-_lastDrag<HoverPolicy.DragCommandMs)return;
        if(TrySendVolume(value,now))_mute.Observe(value);
    }
    private bool TrySendVolume(float value,long now)
    {
        bool sent;
        if(SpotifastLocal.Eligible(_state))sent=_direct.Request(_state,SpotifastLocal.Action.Volume,value);
        else if(_state.SelectedSource==PlayerSource.Spotify&&_state.AudioPid>0){_volume.Request(_state,value);sent=true;}
        else sent=false;
        if(sent)_lastDrag=now;
        return sent;
    }
    public bool AdjustVolume(int detents,long now)
    {
        if(!_visible||_kind!=Kind.Controls||detents==0||!VolumeAvailable(now)||Volume(now) is not float level)return false;
        float target=Math.Clamp(level+detents*.05f,0,1);
        if(!TrySendVolume(target,now))return false;
        _dragLevel=target;_dragUntil=now+650;_frameDirty=true;_mute.Observe(target);return true;
    }
    private void ToggleMute(long now)
    {
        if(!VolumeAvailable(now)||Volume(now) is not float level)return;
        float target=_mute.ToggleTarget(level);
        if(TrySendVolume(target,now))
        {
            _dragLevel=target;_dragUntil=now+650;_frameDirty=true;
            _mute.Observe(target);
        }
    }
    public void Hide(bool discardReading=false)
    {
        _frameTimer.Stop();
        if(discardReading)_mute.Reset();
        if(_drag||_speakerPressed){_drag=false;_speakerPressed=false;TaskbarNative.EndCapture();}
        if(_visible)TaskbarNative.Hide(Handle);
        if(_visible||_candidate!=Kind.None||discardReading){_volume.ClearPending(discardReading);_direct.ClearPending(discardReading);}
        _visible=false;_kind=_candidate=Kind.None;_dragLevel=null;_image=null;_frameDirty=false;
    }
    public void Dispose(){Hide();DestroyHandle();_buffer?.Dispose();foreach(var bitmap in _art)bitmap?.Dispose();}
}
