using System;
using System.Linq;
using MauveBar;
using Row = MauveBar.SourceRules.ProcessRow;

int passed = 0;
void Check(bool ok, string description)
{
    if (!ok) throw new Exception("FAIL: " + description);
    Console.WriteLine("OK: " + description);
    passed++;
}

Check(SourceRules.Matches(@"C:\Music\Spotifast.exe", PlayerSource.Spotifast), "Spotifast desktop path");
Check(SourceRules.Matches("com.crmne.spotifast", PlayerSource.Spotifast), "Spotifast application ID");
Check(SourceRules.Matches("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", PlayerSource.Spotify), "Spotify Store AUMID");
Check(SourceRules.Matches("spotify.exe", PlayerSource.Spotify), "Spotify desktop");
Check(SourceRules.Matches("soloist.exe", PlayerSource.Soloist), "Soloist");
Check(!SourceRules.Matches("firefox.exe", PlayerSource.Spotifast), "Exclude Firefox from Spotifast");
Check(!SourceRules.Matches("firefox.exe", PlayerSource.Spotify), "Exclude Firefox from Spotify");
Check(!SourceRules.Matches("Spotify-helper-other.exe", PlayerSource.Spotify), "No substring match");
Check(!SourceRules.Matches("C:\\Games\\VALORANT.exe", PlayerSource.Soloist), "Exclude Valorant");
Check(!SourceRules.Matches("spotify.exe", PlayerSource.Spotifast), "Spotify and Spotifast are distinct");
Check(SourceRules.Matches("custom-player-id", PlayerSource.Spotifast, "custom-player-id"), "Exact session binding");
Check(!SourceRules.Matches("spotify.exe", PlayerSource.Spotify, "custom-player-id"), "Exact binding does not fall back");

Row[] processes =
{
    new(99, 0, "explorer.exe"),
    new(200, 99, "Spotify.exe"),
    new(201, 200, "Spotify.exe"),
    new(300, 99, "spotifast.exe"),
    new(301, 300, "soloist.exe"),
    new(500, 99, "firefox.exe")
};
Check(SourceRules.SelectAudioPid(processes, PlayerSource.Spotify, AudioRoute.Auto) == 200, "Spotify root includes children");
Check(SourceRules.SelectAudioPid(processes, PlayerSource.Spotifast, AudioRoute.Auto) == 301, "Auto chooses Soloist");
Check(SourceRules.SelectAudioPid(processes, PlayerSource.Spotifast, AudioRoute.Spotifast) == 300, "Explicit Spotifast process");
Check(SourceRules.SelectAudioPid(processes, PlayerSource.Soloist, AudioRoute.Auto) == 301, "Explicit Soloist process");
Check(SourceRules.SelectAudioPid(processes.Where(p => p.Id >= 500).ToArray(), PlayerSource.Spotifast, AudioRoute.Auto) == 0, "No system fallback");

var spectrum = new Spectrum();
float[] bands = new float[Spectrum.Bands];
spectrum.CopyTo(bands);
Check(bands.All(x => x == 0), "Initial spectrum is silent");
for (int i = 0; i < Spectrum.Size; i++) spectrum.Push(0.5 * Math.Sin(2 * Math.PI * 1000 * i / 44100));
spectrum.Calculate(); spectrum.CopyTo(bands);
int peak = Array.IndexOf(bands, bands.Max());
Check(peak >= 8 && peak <= 12 && bands[peak] > .7f, "1000 Hz peak in middle bands");
Check(bands.All(x => float.IsFinite(x) && x >= 0 && x <= 1), "All output levels bounded");
spectrum.Reset();
spectrum.CopyTo(bands);
Check(bands.All(x => x == 0), "Reset clears published frames");
for (int i = 0; i < Spectrum.Size * 2; i++) spectrum.Push(0);
spectrum.Calculate(); spectrum.CopyTo(bands);
Check(bands.All(x => x == 0), "Silence stays silent");
var occupied = new GapLayout.Span[] { new(0, 400), new(550, 850), new(750, 900), new(1500, 1920) };
Check(GapLayout.Find(0, 1920, occupied, 330, 240, 4, true) == new GapLayout.Span(1166, 1496), "Rightmost adequate gap adjacent to tray");
Check(GapLayout.Find(0, 1920, occupied, 330, 240, 4, false) == new GapLayout.Span(904, 1234), "Leftmost adequate gap after merging overlaps");
Check(GapLayout.Find(0, 500, new[] { new GapLayout.Span(0, 230) }, 330, 240, 4, true) == new GapLayout.Span(234, 500), "Shrink when needed");
Check(GapLayout.Find(0, 500, new[] { new GapLayout.Span(0, 280) }, 330, 240, 4, true) == null, "Reject gap below minimum");
Check(GapLayout.Find(-1920, 0, new[] { new GapLayout.Span(-400, 0) }, 330, 240, 4, true) == new GapLayout.Span(-734, -404), "Negative coordinates");
Check(GapLayout.Find(0, 1000, new[] { new GapLayout.Span(0, 150), new GapLayout.Span(600, 700) }, 330, 240, 4, true) == new GapLayout.Span(266, 596), "Prefer full width over narrower rightmost gap");
Check(!default(TrackProgress).Available, "Missing timeline");
Check(Math.Abs(new TrackProgress(200, 30, 1000, true).Fraction(11000) - .2) < 1e-9, "Playing advances");
Check(Math.Abs(new TrackProgress(200, 30, 1000, false).Fraction(11000) - .15) < 1e-9, "Paused does not advance");
Check(new TrackProgress(100, 99, 1000, true).Fraction(3000) == 1, "Progress capped at end");
Check(new TrackProgress(200, -2, 1000, false).Fraction(1000) == 0, "Negative progress clamped");
var centered = new GapLayout.Span[] { new(0, 130), new(606, 646), new(650, 694), new(696, 734), new(740, 778), new(780, 822),
    new(825, 865), new(870, 908), new(910, 950), new(954, 994), new(998, 1038), new(1042, 1082), new(1086, 1126),
    new(1130, 1170), new(1174, 1214), new(1218, 1258), new(1262, 1302), new(1306, 1346), new(1350, 1390), new(1394, 1435), new(1680, 1810), new(1820, 2048) };
Check(CenterAnchor.FindLeft(0, 2048, 48, centered) == 606, "Detect central group and ignore tray and far-left items");
Check(CenterAnchor.Position(0, 2048, 606, 410, 6) == 190, "Dock immediately left of central apps");
Check(CenterAnchor.FindLeft(0, 2048, 48, new[] { new GapLayout.Span(1680, 2048) }) == null, "Reject tray-only scan");
Check(CenterAnchor.FindLeft(0, 2048, 48, new[] { new GapLayout.Span(0, 2048) }) == null, "Reject full-width panel");
Check(CenterAnchor.Position(0, 1920, 180, 410, 6) == 6, "Clamp to left edge, never choose right-side gap");
Check(CenterAnchor.Position(-1920, 0, -1300, 410, 6) == -1716, "Negative display origin");
var monitor = new PresentationPolicy.Bounds(0, 0, 2560, 1440);
Check(PresentationPolicy.CoversMonitor(new(0,0,2560,1440), monitor, 4), "Fullscreen presentation guard");
Check(!PresentationPolicy.CoversMonitor(new(-8,-8,2568,1400), monitor, 4), "Maximized desktop window does not cover monitor");
Check(!PresentationPolicy.CoversMonitor(new(2560,0,5120,1440), monitor, 4), "Game on another monitor does not hide primary widget");
Check(PresentationPolicy.CoversMonitor(new(0,1,2559,1439), monitor, 4), "Physical pixel edge tolerance");
var guard = new PresentationPolicy.Guard();
Check(!guard.Update(false, 0, 0), "Desktop is immediately available");
Check(guard.Update(true, 1, 0), "Hide immediately on presentation");
Check(!guard.Update(false, 51, 0), "Restore on first desktop observation, no timed wait");
Check(guard.Update(true, 52, 0), "Repeated fullscreen transitions");
Check(!guard.Update(false, 53, 0), "Repeated immediate restoration");
Check(PresentationPolicy.CoverDiameter(34, 48, 1) == 34, "Compact cover at standard DPI");
Check(PresentationPolicy.CoverDiameter(34, 28, 1) == 24, "Cover respects small taskbar");
Check(PresentationPolicy.CoverDiameter(34, 60, 1.25) == 42.5, "Cover respects DPI");
var display = new PlaybackDisplay();
Check(display.Resolve(true,true,false,false,0), "SMTC playing is authoritative");
Check(!display.Resolve(false,true,false,false,1), "SMTC paused without audio");
Check(display.Resolve(false,true,true,false,2), "Real selected-process sound can recover stale paused status");
Check(display.Resolve(false,true,false,false,800), "Short silence does not flicker play icon");
Check(!display.Resolve(false,true,false,false,900), "Audio fallback expires at silence");
display.ToggleIntent(true,1000);
Check(display.Resolve(false,true,false,false,1100), "Immediate bounded play button feedback");
Check(!display.Resolve(false,true,false,true,1200), "Rejected toggle clears feedback");
display.ToggleIntent(false,2000);
Check(!display.Resolve(true,true,true,false,2100), "Immediate bounded pause button feedback");
Check(display.Resolve(true,true,false,false,3300), "Pending toggle expires back to reported playback");
Check(!display.Resolve(true,false,true,false,3400), "No matching session resets icon");
Check(StartupPolicy.NormalizeDelay(-1) == 30 && StartupPolicy.NormalizeDelay(0) == 0 &&
    StartupPolicy.NormalizeDelay(120) == 120, "Startup delay is bounded to supported choices");
var startupXml = StartupPolicy.CreateXml("S-1-5-21-123", @"C:\Music & apps\MauveBar.exe", 30);
var startupInfo = StartupPolicy.ReadXml(startupXml);
Check(startupInfo.Owned && startupInfo.Delay == 30 && startupInfo.Path == @"C:\Music & apps\MauveBar.exe",
    "Task definition round-trip, including escaped path");
Check(startupXml.Contains("InteractiveToken") && startupXml.Contains("LeastPrivilege") && startupXml.Contains("IgnoreNew"),
    "Startup task uses the user's interactive session, limited privileges and no duplicate instance");
Check(!StartupPolicy.ReadXml(startupXml.Replace(StartupPolicy.Description, "Other task")).Owned,
    "Refuse to modify an unrelated task");
Check(StartupPolicy.IsMissingTask(new System.IO.FileNotFoundException()), "First startup: missing COM task may be FileNotFoundException");
Check(StartupPolicy.IsMissingTask(new System.Runtime.InteropServices.COMException("Not found", unchecked((int)0x80070002))),
    "First startup: missing COM task may be COMException");
Check(StartupPolicy.IsMissingTask(new System.Reflection.TargetInvocationException(new System.IO.FileNotFoundException())),
    "Wrapped missing-task exception");
Check(!StartupPolicy.IsMissingTask(new UnauthorizedAccessException()), "Access denied must remain an error");
Check(PresentationPolicy.IsShellSurface("StartMenuExperienceHost.exe"), "Start is shell, not game fullscreen");
Check(PresentationPolicy.IsShellSurface("SearchHost.exe"), "Search host is shell");
Check(PresentationPolicy.IsShellSurface("EXPLORER.EXE"), "Shell names case insensitive");
Check(!PresentationPolicy.IsShellSurface("VALORANT.exe"), "Game is not shell");
Check(!PresentationPolicy.IsShellSurface("myexplorer.exe"), "No partial shell name matches");
Check(HoverPolicy.NextRepeat(RepeatMode.Off) == RepeatMode.List, "Repeat off to list");
Check(HoverPolicy.NextRepeat(RepeatMode.List) == RepeatMode.Track, "Repeat list to track");
Check(HoverPolicy.NextRepeat(RepeatMode.Track) == RepeatMode.Off, "Repeat track to off");
Check(HoverPolicy.SeekFraction(0,-50,50,5) == 0, "Seek top is zero");
Check(HoverPolicy.SeekFraction(50,0,50,5) == .25, "Seek right is one quarter");
Check(HoverPolicy.SeekFraction(0,50,50,5) == .5, "Seek bottom is half");
Check(HoverPolicy.SeekFraction(-50,0,50,5) == .75, "Seek left is three quarters");
Check(HoverPolicy.SeekFraction(0,0,50,5) == null, "Cover center is not seek ring");
Check(HoverPolicy.SeekFraction(90,0,50,5) == null, "Outside seek ring ignored");
Check(HoverPolicy.SliderFraction(150,100,200) == .5f && HoverPolicy.SliderFraction(250,100,200) == 1
    && HoverPolicy.SliderFraction(50,100,200) == 0, "Volume slider clamped");
Check(SourceRules.VolumePids(processes,200,PlayerSource.Spotify,AudioRoute.Auto).SetEquals(new[]{200,201}), "Volume limited to Spotify family");
Check(SourceRules.VolumePids(processes,301,PlayerSource.Spotifast,AudioRoute.Auto).SetEquals(new[]{301}), "Volume limited to selected Soloist");
Check(SourceRules.VolumePids(processes,500,PlayerSource.Spotifast,AudioRoute.Auto).Count == 0, "Never adjust Firefox volume");
Check(SourceRules.VolumePids(processes,300,PlayerSource.Spotifast,AudioRoute.Auto).Count == 0, "Stale route cannot adjust volume");
var snap=SpotifastSnapshot.Parse("spotifast:now playing\tSong\tArtist\tAlbum\t60000\t180000\t70\ton\tcontext");
Check(snap is {Volume:70,Shuffle:true,Repeat:RepeatMode.List,DurationMs:180000}, "Local snapshot parser");
Check(snap!.SeekVerb(.5)=="seek-to 90000", "Direct seek milliseconds");
Check(SpotifastSnapshot.RepeatVerb(HoverPolicy.NextRepeat(snap.Repeat))=="repeat-set track","Direct repeat list to track");
Check(SpotifastSnapshot.ShuffleVerb(false)=="shuffle-set off" && SpotifastSnapshot.VolumeVerb(.73f)=="volume-set 73","Direct volume/shuffle verbs");
Check(SpotifastSnapshot.Parse("spotifast:now stopped")==null,"No fake state when stopped");
Check(SpotifastSnapshot.Parse("spotifast:now playing\tSong\tArtist\tAlbum\t60\t180\t101\ton\toff")==null,"Invalid player volume rejected");
Check(SpotifastSnapshot.Parse("other:now playing\tSong\tArtist\tAlbum\t60\t180\t70\ton\toff")==null,"Reject wrong reply prefix");
const string playlistId="0123456789ABCDEFGHIJKL";
Check(PinnedPlaylist.PlaylistUri("https://open.spotify.com/playlist/"+playlistId+"?si=example")=="spotify:playlist:"+playlistId,"Normalize Spotify share link");
Check(PinnedPlaylist.PlaylistUri("spotify:playlist:"+playlistId)=="spotify:playlist:"+playlistId,"Normalize playlist URI");
Check(PinnedPlaylist.PlaylistUri("https://evil.example/playlist/"+playlistId)==null,"Reject unrelated playlist host");
Check(PinnedPlaylist.PlaylistUri("spotify:track:"+playlistId)==null,"Reject track URI in playlist pin");
Check(PinnedPlaylist.PlaylistUri("spotify:playlist:"+playlistId+"\nrepeat")==null,"Reject injected command");
Check(PinnedPlaylist.Normalize(new[]{new PinnedPlaylist(" One ","spotify:playlist:"+playlistId,"",false),
    new PinnedPlaylist("duplicate","spotify:playlist:"+playlistId,"",true)}).Length==1,"Deduplicate pins");
var wave=new float[Spectrum.WavePoints];
spectrum.Reset();
for(int i=0;i<Spectrum.Size;i++) spectrum.Push(Math.Sin(2*Math.PI*440*i/44100));
spectrum.Calculate();spectrum.CopyWaveTo(wave);
Check(wave.Any(x=>x>.5f)&&wave.Any(x=>x<-.5f),"Real signed waveform samples");
spectrum.ClearPublished();spectrum.CopyWaveTo(wave);
Check(wave.All(x=>x==0),"Clear waveform on suspension");
Check(VisualizerPolicy.HasColumns(VisualizerStyle.Bars) && VisualizerPolicy.HasColumns(VisualizerStyle.Dots) && VisualizerPolicy.HasColumns(VisualizerStyle.Segments),"Column count only for column styles");
Check(!VisualizerPolicy.HasColumns(VisualizerStyle.Spectrum)&&!VisualizerPolicy.HasColumns(VisualizerStyle.Waveform)&&!VisualizerPolicy.HasColumns(VisualizerStyle.Mirror)&&!VisualizerPolicy.HasColumns(VisualizerStyle.Pulse)&&!VisualizerPolicy.HasColumns(VisualizerStyle.Level),"No column count for continuous/level styles");
Check(VisualizerPolicy.HasAlignment(VisualizerStyle.Bars)&&VisualizerPolicy.HasAlignment(VisualizerStyle.Segments)&&!VisualizerPolicy.HasAlignment(VisualizerStyle.Dots),"Contextual center alignment");
Check(VisualizerPolicy.CurveLevel(-100,0,20)==0&&VisualizerPolicy.CurveLevel(-55,15,20)>0&&VisualizerPolicy.CurveLevel(0,19,20)<=1,"Detail spectrum range and silence");
Check(VisualizerPolicy.WaveGain(0,1)==0&&VisualizerPolicy.WaveGain(.05f,1)>VisualizerPolicy.WaveGain(.7f,1),"Adaptive waveform gain");
Check(VisualizerPolicy.EnergyLevel(0)==0&&VisualizerPolicy.EnergyLevel(.1)>0&&VisualizerPolicy.EnergyLevel(1)<=1,"Bounded RMS energy");
var detail=new float[Spectrum.Bands]; var energy=new float[Spectrum.EnergyPoints];
spectrum.Reset();
for(int i=0;i<Spectrum.Size;i++) spectrum.Push(Math.Sin(2*Math.PI*440*i/44100)*.15);
spectrum.Calculate(); spectrum.CopyDetailTo(detail); spectrum.CopyEnergyTo(energy);
Check(detail.Any(x=>x>.1f)&&energy[^1]>.1f,"Real detail FFT and RMS data");
spectrum.ClearPublished(); spectrum.CopyDetailTo(detail); spectrum.CopyEnergyTo(energy);
Check(detail.All(x=>x==0)&&energy.All(x=>x==0),"Clear new audio data on suspension");
Check(PlaylistCoverPolicy.MetadataUri("spotify:playlist:"+playlistId)?.Host=="open.spotify.com","Fixed public oEmbed endpoint");
Check(PlaylistCoverPolicy.MetadataUri("https://evil.example/playlist/"+playlistId)==null,"No arbitrary metadata host");
Check(PlaylistCoverPolicy.IsThumbnail(new Uri("https://i.scdn.co/image/sample"))&&PlaylistCoverPolicy.IsThumbnail(new Uri("https://image-cdn-ak.spotifycdn.com/sample")),"Spotify CDN thumbnails");
Check(!PlaylistCoverPolicy.IsThumbnail(new Uri("https://scdn.co.evil.example/a"))&&!PlaylistCoverPolicy.IsThumbnail(new Uri("http://i.scdn.co/a"))&&!PlaylistCoverPolicy.IsThumbnail(new Uri("https://i.scdn.co:444/a")),"Reject spoofed and insecure image locations");
var metadata=PlaylistCoverPolicy.Parse("""{"title":"Test","thumbnail_url":"https://i.scdn.co/image/a"}""");
Check(metadata.Title=="Test"&&metadata.Image!=null,"Parse oEmbed title and thumbnail");
Check(PlaylistCoverPolicy.Parse("""{"title":"Private","thumbnail_url":"https://unrelated.example/a"}""").Image==null,"No thumbnail when host is not supported");
Check(PlaylistCoverPolicy.IsThumbnail(new Uri("https://image-cdn-ak.spotifycdn.net/image/a")),"Alternate Spotify CDN");
var page=PlaylistCoverPolicy.PublicUri("spotify:playlist:"+playlistId)!;
Check(page.Host=="open.spotify.com"&&page.AbsolutePath=="/playlist/"+playlistId,"Canonical public playlist page");
Check(PlaylistCoverPolicy.IsPublicPage(new Uri("https://open.spotify.com/intl-it/playlist/"+playlistId),page),"Allowed localized playlist redirect");
Check(!PlaylistCoverPolicy.IsPublicPage(new Uri("https://open.spotify.com/track/"+playlistId),page)&&!PlaylistCoverPolicy.IsPublicPage(new Uri("https://example.com/playlist/"+playlistId),page),"Reject unrelated page redirects");
var og=PlaylistCoverPolicy.ParsePublicMetadata("""<html><head><meta content="A &amp; B" property="og:title"><meta name='og:image' content='https://mosaic.scdn.co/300/abc'></head><body></body></html>""");
Check(og.Title=="A & B"&&og.Image?.Host=="mosaic.scdn.co","Parse public metadata regardless of attribute order and HTML entities");
Check(PlaylistCoverPolicy.ParsePublicMetadata("""<head><meta property="og:title" content="Spotify"><meta property="og:image" content="https://i.scdn.co/logo"></head>""").Image==null,"Reject generic Spotify branding");
Check(PlaylistCoverPolicy.ParsePublicMetadata("""<head><meta property="og:title" content="Playlist"><meta property="og:image" content="https://i.scdn.co.evil.example/a"></head>""").Image==null,"Reject unrelated image from page metadata");
Check(UpdatePolicy.ParseVersion("v0.9.1")==new Version(0,9,1)&&UpdatePolicy.ParseVersion("v0.9.1-beta")==null&&UpdatePolicy.ParseVersion("v0.9.1.1")==null,"Only stable semantic release tags");
Check(UpdatePolicy.ReadRelease("""{"tag_name":"v0.9.1","draft":false,"prerelease":false}""")==new Version(0,9,1),"Parse current GitHub release");
Check(UpdatePolicy.ReadRelease("""{"tag_name":"v1.0.0","draft":true}""")==null&&UpdatePolicy.ReadRelease("""{"tag_name":"v1.0.0","prerelease":true}""")==null,"Ignore drafts and prereleases");
Check(UpdatePolicy.ReleaseUrl(new Version(0,9,1))=="https://github.com/Nekrux/MauveBar/releases/tag/v0.9.1","Release URL always points to own repository");
Check(HoverPolicy.FadeAlpha(0,true)<HoverPolicy.FadeAlpha(60,true)&&HoverPolicy.FadeAlpha(120,true)==255&&HoverPolicy.FadeAlpha(0,false)==255,"Bounded popup fade and reduced motion");
Check(!HoverPolicy.NeedsFrame(false,false,false,20,100)&&HoverPolicy.NeedsFrame(false,true,false,20,100)&&HoverPolicy.NeedsFrame(true,false,false,20,100)&&HoverPolicy.NeedsFrame(false,false,true,20,100)&&HoverPolicy.NeedsFrame(false,false,false,100,100),"Popup frame scheduling on change and idle deadline");
Check(PlaylistTitlePolicy.Offset(PlaylistTitleMotion.Bounce,200,100,0)==0&&PlaylistTitlePolicy.Offset(PlaylistTitleMotion.Bounce,200,100,500)==0,"Title starts stationary");
Check(PlaylistTitlePolicy.Offset(PlaylistTitleMotion.Bounce,200,100,1900)>27&&PlaylistTitlePolicy.Offset(PlaylistTitleMotion.Bounce,200,100,1900)<29,"Title moves at fixed logical speed");
Check(PlaylistTitlePolicy.Offset(PlaylistTitleMotion.Bounce,200,100,4800)==100,"Bounce pauses at end");
Check(PlaylistTitlePolicy.Offset(PlaylistTitleMotion.Bounce,200,100,6500)<100,"Bounce returns to start");
Check(PlaylistTitlePolicy.Offset(PlaylistTitleMotion.Loop,200,100,8900)==0,"Loop wraps to start after text and gap");
Check(!PlaylistTitlePolicy.Animates(PlaylistTitleMotion.Static,200,100)&&!PlaylistTitlePolicy.Animates(PlaylistTitleMotion.Loop,90,100),"Only long titles animate in chosen motion modes");
var mute=new MuteMemory();
mute.Observe(.68f);
Check(mute.ToggleTarget(.68f)==0&&Math.Abs(mute.ToggleTarget(0)-.68f)<.001f,"Mute restores previous player level");
mute.Observe(0);Check(Math.Abs(mute.ToggleTarget(0)-.68f)<.001f,"Zero does not replace last audible volume");
mute.Reset();Check(mute.ToggleTarget(0)==MuteMemory.DefaultRestore,"New player cannot inherit another player's mute level");
mute.Observe(.33f);Check(mute.ToggleTarget(0)==.33f,"Later audible levels become restore target");
Check(PlaylistCoverPolicy.Title("Therapy - playlist by Playlist Author | Spotify")=="Therapy"&&PlaylistCoverPolicy.Title("A & B")=="A & B","Clean recognised Spotify page branding only");
Check(PlaylistCoverPolicy.Title("Playlist by a friend")=="Playlist by a friend","Preserve genuine title content");
Check(PlaylistCoverPolicy.IsSquare(300,300)&&!PlaylistCoverPolicy.IsSquare(1200,630)&&!PlaylistCoverPolicy.IsSquare(0,0),"Prefer actual square art, never a wide social card");
Check(PinnedPlaylist.Normalize(new[]{new PinnedPlaylist(new string('a',120),"spotify:playlist:"+playlistId,"",false)})[0].Title.Length==120,"Keep long playlist titles");
Check(AppearancePolicy.Width(WidgetLayoutMode.Fixed,410,80,132,34,true)==410,"Fixed layout retains width");
Check(AppearancePolicy.Width(WidgetLayoutMode.Compact,410,250,132,34,true)==300,"Compact layout retains cap");
Check(AppearancePolicy.Width(WidgetLayoutMode.AutoFit,560,80,132,34,true)<AppearancePolicy.Width(WidgetLayoutMode.AutoFit,560,220,132,34,true),"Auto layout fits measured title");
Check(AppearancePolicy.Width(WidgetLayoutMode.AutoFit,240,900,160,38,true)==240,"Auto layout respects configured cap");
var coverAccent=AppearancePolicy.FromCover(new[]{System.Drawing.Color.FromArgb(200,40,55),System.Drawing.Color.FromArgb(180,35,45)});
Check(coverAccent.R>coverAccent.G&&coverAccent.G>=155&&coverAccent.B>=155,"Cover accent preserves hue in readable range");
Check(AppearancePolicy.FromCover(new[]{System.Drawing.Color.Gray,System.Drawing.Color.Black})==AppearancePolicy.Mauve,"Neutral cover uses mauve fallback");
Check(AppearancePolicy.Accent(AccentMode.Mauve,coverAccent)==AppearancePolicy.Mauve&&AppearancePolicy.Accent(AccentMode.Cover,coverAccent)==coverAccent,"Opt-in cover accent");
Check(SpotifastSnapshot.Parse("spotifast:now playing\tTrack\tArtist\tAlbum\t10\t200\t50\toff\toff\t\tyes\tdevice")?.Saved==true,"Read documented saved state");
Check(SpotifastSnapshot.Parse("spotifast:now playing\tTrack\tArtist\tAlbum\t10\t200\t50\toff\toff\t\tno\tdevice")?.Saved==false,"Read documented unsaved state");
Check(SpotifastSnapshot.Parse("spotifast:now playing\tTrack\tArtist\tAlbum\t10\t200\t50\toff\toff\t\tunknown\tdevice")?.Saved==null,"Unknown saved state never guessed");
Check(SpotifastSnapshot.Parse("spotifast:now playing\tTrack\tArtist\tAlbum\t10\t200\t50\toff\toff")?.Saved==null,"Backward compatible older snapshot");
Console.WriteLine($"{passed} checks passed.");
