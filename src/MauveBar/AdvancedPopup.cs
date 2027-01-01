using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using Forms = System.Windows.Forms;

namespace MauveBar;

// One non-activating layered surface shared between the two independent hover regions.
// No extra UI timer, global input hook, or continuously running local-channel poll.
internal sealed class AdvancedPopup : Forms.NativeWindow, IDisposable
{
    internal enum Kind { None, Cover, Controls }
    private readonly MediaService _media;
    private readonly PlayerVolume _volume;
    private readonly SpotifastLocal _direct;
    private LayerBuffer? _buffer;
    private TaskbarNative.Placement _place;
    private Kind _kind, _candidate;
    private long _entered, _lastInside, _nextFrame, _nextRead, _lastDrag;
    private bool _visible, _drag;
    private float? _dragLevel;
    private long _dragUntil;
    private RectangleF _repeat, _shuffle, _slider, _ring, _volumeArea;
    private readonly RectangleF[] _pinHit=new RectangleF[4];
    private PinnedPlaylist[] _pins=Array.Empty<PinnedPlaylist>();
    private Bitmap?[] _art=Array.Empty<Bitmap?>();
    private MediaState _state=MediaState.Empty;
    private readonly IntPtr _arrow;
    private static readonly Color Ink=Color.FromArgb(232,230,245), Muted=Color.FromArgb(153,149,174),
        Accent=Color.FromArgb(203,166,247);
    private Color _surface=Color.FromArgb(242,59,57,84);
    public string Status => !_visible ? "Chiuso" : SpotifastLocal.Eligible(_state) ? _direct.State.Status
        : _kind==Kind.Cover ? "Copertina / SMTC" : _volume.State.Status;

    public AdvancedPopup(MediaService media)
    {
        _media=media;
        _volume=new PlayerVolume(() => _media.Suspended ? MediaState.Empty : _media.State);
        _direct=new SpotifastLocal(() => _media.Suspended ? MediaState.Empty : _media.State);
        _arrow=TaskbarNative.ArrowCursor();
        CreateHandle(new Forms.CreateParams { Caption="MauveBar controlli", X=-32000,Y=-32000,Width=1,Height=1,
            Style=unchecked((int)0x80000000),ExStyle=0x08000000|0x00000080|0x00080000|0x00000008 });
    }
    public void Configure(Settings settings)
    {
        foreach(var bitmap in _art) bitmap?.Dispose();
        _surface=Color.FromArgb((int)Math.Round(settings.OverlayOpacity*255),59,57,84);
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
        Kind hover,RectangleF anchor,RectangleF[] buttons,RectangleF visualizer,TaskbarNative.Point cursor,MediaState state,Bitmap? image)
    {
        if(_visible && (_state.AudioPid!=state.AudioPid || _state.SelectedSource!=state.SelectedSource ||
            _state.SelectedRoute!=state.SelectedRoute || _state.SessionId!=state.SessionId)) Hide();
        if(_state.TrackKey!=state.TrackKey) _nextRead=0;
        _state=state;
        if(_drag && (Forms.Control.MouseButtons & Forms.MouseButtons.Left)==0)
        { _drag=false;TaskbarNative.EndCapture(); }
        if(_visible && hover==_kind) _lastInside=now;
        if(_visible && hover!=Kind.None && hover!=_kind) Hide();
        if(_visible)
        {
            if(_drag || (Inside(_place,cursor)&&TaskbarNative.HitWindow(Handle,cursor))) _lastInside=now;
            if(now-_lastInside>420){Hide();return;}
        }
        else
        {
            if(hover==Kind.None){_candidate=Kind.None;return;}
            if(_candidate!=hover){_candidate=hover;_entered=now;return;}
            if(now-_entered<180)return;
            _kind=hover;_lastInside=now;_nextFrame=_nextRead=0;_dragLevel=null;
            float s=(float)widget.Scale;
            bool cover=_kind==Kind.Cover;
            bool hasPins=cover && _pins.Length>0 && SpotifastLocal.Eligible(state);
            int width=cover?(int)Math.Round((hasPins?326:134)*s):
                (int)Math.Round(anchor.Width+8*s+Math.Max(0,132*s-visualizer.Width));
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
                left=Math.Clamp(left,Math.Max(0,_shuffle.Right+2),Math.Max(_shuffle.Right+2,right-96));
                _volumeArea=new RectangleF(left,3,Math.Max(92,right-left),29);
                _slider=new RectangleF(_volumeArea.Left+25,3,Math.Max(18,_volumeArea.Width-73),29);
            }
            if(_buffer==null||_buffer.Width!=width||_buffer.Height!=height)
            { _buffer?.Dispose();_buffer=new LayerBuffer(width,height); }
            _visible=true;
            if(!Draw(now,image)||!TaskbarNative.Raise(Handle,_place,true)){Hide();return;}
        }
        if(now>=_nextRead && !_drag && now>=_dragUntil)
        {
            _nextRead=now+800;
            if(SpotifastLocal.Eligible(state)) _direct.Request(state);
            else if(_kind==Kind.Controls && state.SelectedSource==PlayerSource.Spotify) _volume.Request(state);
        }
        if(now>=_nextFrame)
        {
            _nextFrame=now+100;
            if(!Draw(now,image))Hide();
        }
    }

    private SpotifastSnapshot? Snapshot(long now)=>_direct.Available(_state,now);
    private float? Volume(long now)
    {
        if(_dragLevel.HasValue&&(_drag||now<_dragUntil)) return _dragLevel;
        if(SpotifastLocal.Eligible(_state)) return Snapshot(now) is { } s ? s.Volume/100f : null;
        var volume=_volume.State;
        return _state.SelectedSource==PlayerSource.Spotify&&volume.Pid==_state.AudioPid?volume.Level:null;
    }

    private bool Draw(long now, Bitmap? image)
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
        using var font=new Font("Segoe UI",12,FontStyle.Regular,GraphicsUnit.Pixel);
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
            string time=progress.Available?$"{Clock((pointed??f)*progress.Duration)} / {Clock(progress.Duration)}":"—";
            g.DrawString(time,font,ink,new RectangleF(5,yCenter+diameter/2+6,124,18),center);
            Array.Clear(_pinHit);
            if(w>200&&_pins.Length>0)
            {
                using var divider=new Pen(Color.FromArgb(80,Muted),.8f);
                g.DrawLine(divider,134,10,134,h-10);
                float rowY=(h-_pins.Length*40)/2;
                using var left=new StringFormat{LineAlignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter,
                    FormatFlags=StringFormatFlags.NoWrap};
                for(int i=0;i<_pins.Length;i++)
                {
                    var r=new RectangleF(141,rowY+i*40,w-147,38);_pinHit[i]=r;
                    bool over=pointer is { } mouse&&r.Contains(mouse);
                    if(over&&snap!=null){using var hover=new SolidBrush(Color.FromArgb(55,Accent));using var p=Rounded(r,5);g.FillPath(hover,p);}
                    var thumb=new RectangleF(r.Left+5,r.Top+4,30,30);
                    if(_art[i]!=null){using var clip=Rounded(thumb,4);var saved=g.Save();g.SetClip(clip);g.DrawImage(_art[i]!,thumb);g.Restore(saved);}
                    else
                    {
                        using var tile=Rounded(thumb,4);using var tileBrush=new SolidBrush(Color.FromArgb(80,Accent));
                        g.FillPath(tileBrush,tile);
                        using var note=new Font("Segoe UI Symbol",17,FontStyle.Regular,GraphicsUnit.Pixel);
                        g.DrawString("♫",note,muted,thumb,center);
                    }
                    g.DrawString(_pins[i].Title,font,snap!=null?ink:muted,new RectangleF(thumb.Right+8,r.Top+1,r.Width-61,21),left);
                    g.DrawString(_pins[i].Shuffle?"Casuale":"Playlist",small,muted,new RectangleF(thumb.Right+8,r.Top+20,r.Width-61,16),left);
                    float cx=r.Right-12,cy=r.Top+r.Height/2;
                    g.FillPolygon(snap!=null?accent:muted,new[]{new PointF(cx-3,cy-5),new PointF(cx+5,cy),new PointF(cx-3,cy+5)});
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
            DrawIcon(g,_volumeArea.Left+11,_volumeArea.Top+_volumeArea.Height/2,2,level.HasValue?Ink:Muted,false,small);
            float sy=_slider.Top+_slider.Height/2;
            using var line=new Pen(Color.FromArgb(112,Muted),3){StartCap=LineCap.Round,EndCap=LineCap.Round};
            g.DrawLine(line,_slider.Left,sy,_slider.Right,sy);
            if(level is float v)
            {
                float px=_slider.Left+_slider.Width*v;
                using var fill=new Pen(Accent,3){StartCap=LineCap.Round,EndCap=LineCap.Round};
                g.DrawLine(fill,_slider.Left,sy,px,sy);g.FillEllipse(accent,px-4,sy-4,8,8);
            }
            g.DrawString(level.HasValue?$"{Math.Round(level.Value*100)}%":"—",small,level.HasValue?ink:muted,
                new RectangleF(_slider.Right+4,3,44,29),center);
        }
        g.ResetTransform();return _buffer.Present(Handle,_place);
    }

    private static string Clock(double seconds)=>TimeSpan.FromSeconds(Math.Max(0,seconds)).ToString(seconds>=3600?@"h\:mm\:ss":@"m\:ss");
    private static GraphicsPath Rounded(RectangleF r,float radius)
    {
        var path=new GraphicsPath();float d=radius*2;
        path.AddArc(r.Left,r.Top,d,d,180,90);path.AddArc(r.Right-d,r.Top,d,d,270,90);
        path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.Left,r.Bottom-d,d,d,90,90);path.CloseFigure();return path;
    }
    private static void DrawIconButton(Graphics g,RectangleF r,bool enabled,bool active,int icon,bool single,PointF? cursor,Font small)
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
            g.DrawLines(pen,new[]{new PointF(-8,-2),new PointF(-8,-5),new PointF(-6,-6),new PointF(7,-6)});
            g.DrawLines(pen,new[]{new PointF(4,-9),new PointF(7,-6),new PointF(4,-3)});
            g.DrawLines(pen,new[]{new PointF(8,2),new PointF(8,5),new PointF(6,6),new PointF(-7,6)});
            g.DrawLines(pen,new[]{new PointF(-4,3),new PointF(-7,6),new PointF(-4,9)});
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
        else
        {
            g.DrawPolygon(pen,new[]{new PointF(-9,-3),new PointF(-6,-3),new PointF(-1,-7),new PointF(-1,7),new PointF(-6,3),new PointF(-9,3)});
            g.DrawArc(pen,-4,-4,12,8,-55,110);g.DrawArc(pen,-5,-8,15,16,-50,100);
        }
        g.Restore(saved);
    }
    private bool VolumeAvailable(long now)=>SpotifastLocal.Eligible(_state)?Snapshot(now)!=null:
        _state.SelectedSource==PlayerSource.Spotify&&_volume.State.Pid==_state.AudioPid&&_volume.State.Level.HasValue;

    protected override void WndProc(ref Forms.Message m)
    {
        if(m.Msg==0x0020&&_arrow!=IntPtr.Zero){TaskbarNative.SetArrowCursor(_arrow);m.Result=new IntPtr(1);return;}
        if(m.Msg==0x0021){m.Result=new IntPtr(3);return;}
        if(m.Msg==0x0215)_drag=false;
        if(_visible&&(m.Msg==0x0201||m.Msg==0x0202||m.Msg==0x0200))
        {
            int packed=unchecked((int)m.LParam.ToInt64());float x=(short)(packed&0xFFFF)/(float)_place.Scale,y=(short)(packed>>16)/(float)_place.Scale;
            long now=Environment.TickCount64;var snap=Snapshot(now);
            if(m.Msg==0x0201&&_kind==Kind.Controls&&RectangleF.Inflate(_slider,5,0).Contains(x,y)&&VolumeAvailable(now))
            {_drag=true;TaskbarNative.Capture(Handle);SetVolume(x,now);}
            else if(m.Msg==0x0200&&_drag&&now-_lastDrag>=120)SetVolume(x,now);
            else if(m.Msg==0x0202)
            {
                if(_drag){SetVolume(x,now);_drag=false;TaskbarNative.EndCapture();}
                else if(_kind==Kind.Controls)
                {
                    if(_repeat.Contains(x,y))
                    { if(snap!=null)_direct.Request(_state,SpotifastLocal.Action.Repeat);else if(_state.RepeatEnabled&&_state.Repeat.HasValue)_media.Command(MediaAction.Repeat); }
                    else if(_shuffle.Contains(x,y))
                    { if(snap!=null)_direct.Request(_state,SpotifastLocal.Action.Shuffle);else if(_state.ShuffleEnabled&&_state.Shuffle.HasValue)_media.Command(MediaAction.Shuffle); }
                }
                else if(_kind==Kind.Cover)
                {
                    if(HoverPolicy.SeekFraction(x-_ring.Left-_ring.Width/2,y-_ring.Top-_ring.Height/2,_ring.Width/2,9) is double f)
                    {
                        if(snap!=null&&snap.DurationMs>0)_direct.Request(_state,SpotifastLocal.Action.Seek,f);
                        else if(_state.SeekEnabled&&_state.Progress.Available)_media.Command(MediaAction.Seek,f,_state.TrackKey);
                    }
                    else if(snap!=null)
                        for(int i=0;i<_pins.Length;i++)
                            if(_pinHit[i].Contains(x,y)){_direct.Request(_state,SpotifastLocal.Action.Playlist,pin:_pins[i]);break;}
                }
            }
            m.Result=IntPtr.Zero;return;
        }
        base.WndProc(ref m);
    }
    private void SetVolume(float x,long now)
    {
        float value=HoverPolicy.SliderFraction(x,_slider.Left,_slider.Right);
        bool sent;
        if(SpotifastLocal.Eligible(_state))sent=_direct.Request(_state,SpotifastLocal.Action.Volume,value);
        else if(_state.SelectedSource==PlayerSource.Spotify){_volume.Request(_state,value);sent=true;}
        else sent=false;
        if(sent){_dragLevel=value;_dragUntil=now+650;_lastDrag=now;}
    }
    public void Hide()
    {
        if(_drag){_drag=false;TaskbarNative.EndCapture();}
        if(_visible){TaskbarNative.Hide(Handle);_volume.ClearPending();_direct.ClearPending();}
        _visible=false;_kind=_candidate=Kind.None;_dragLevel=null;
    }
    public void Dispose(){Hide();DestroyHandle();_buffer?.Dispose();foreach(var bitmap in _art)bitmap?.Dispose();}
}
