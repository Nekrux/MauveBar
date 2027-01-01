using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Control;
using Windows.Media;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Playback = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace MauveBar;

internal sealed record MediaState(
    string SessionId, string Title, string Artist, bool Playing, bool Previous, bool Toggle, bool Next,
    int AudioPid, string ObservedIds, string Status)
{
    public string TrackKey { get; init; } = "";
    public TrackProgress Progress { get; init; }
    public bool SeekEnabled { get; init; }
    public bool RepeatEnabled { get; init; }
    public bool ShuffleEnabled { get; init; }
    public RepeatMode? Repeat { get; init; }
    public bool? Shuffle { get; init; }
    public string PlaybackStatus { get; init; } = "Non disponibile";
    public bool HasSession => SessionId.Length > 0;
    public PlayerSource? SelectedSource { get; init; }
    public AudioRoute? SelectedRoute { get; init; }
    public string ExactId { get; init; } = "";
    public static MediaState Empty => new("", "", "", false, false, false, false, 0, "", "Ricerca della sorgente...");
}

internal sealed class MediaService : IDisposable
{
    private volatile Settings _settings;
    private volatile MediaState _state = MediaState.Empty;
    private sealed record CommandTarget(Session Session, string Id, PlayerSource Source, AudioRoute Route, string ExactId);
    private sealed record TrackData(CommandTarget Target, string Title, string Artist, string Key);
    private volatile CommandTarget? _target;
    private volatile TrackData? _track;
    private volatile string _commandStatus = "Nessun comando";
    private volatile string _metadataStatus = "In attesa";
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _wake = new(0, 1), _metaWake = new(0, 1);
    private int _commandBusy, _sessionDirty = 1, _commandResult;
    private volatile bool _suspended;
    private readonly Task _loop, _metadataLoop;
    private readonly CoverService _cover = new();
    public CoverService.Result Cover => _cover.State;
    public MediaState State
    {
        get
        {
            var state = _state; var target = _target; var track = _track;
            if (target == null || track == null || !ReferenceEquals(track.Target, target)
                || state.SessionId != target.Id || state.SelectedSource != target.Source
                || state.SelectedRoute != target.Route || state.ExactId != target.ExactId) return state;
            return state with { Title = track.Title, Artist = track.Artist, TrackKey = track.Key };
        }
    }
    public string CommandStatus => _commandStatus;
    public bool CommandRejected => Volatile.Read(ref _commandResult) == 3;
    public string MetadataStatus => _metadataStatus;
    public bool Suspended => _suspended;
    public void SetSuspended(bool suspended)
    {
        if (_suspended == suspended) return;
        _suspended = suspended;
        if (!suspended)
        {
            Interlocked.Exchange(ref _sessionDirty, 1);
            Wake(_metaWake);
        }
        Wake(_wake);
    }

    public MediaService(Settings settings)
    {
        _settings = settings;
        _loop = Task.Run(RunAsync);
        _metadataLoop = Task.Run(ReadMetadataAsync);
    }

    public void SetSettings(Settings settings)
    {
        var previous = _settings; _settings = settings;
        if (previous.Source != settings.Source || previous.Route != settings.Route || previous.ExactSessionId != settings.ExactSessionId)
        {
            _target = null; _track = null; _state = MediaState.Empty; _cover.SetTrack("", null);
            Interlocked.Exchange(ref _sessionDirty, 1);
        }
        Wake(_wake);
    }

    private static void Wake(SemaphoreSlim semaphore)
    {
        try { semaphore.Release(); } catch (SemaphoreFullException) { }
    }
    private void SessionsChanged(Manager sender, SessionsChangedEventArgs args)
    { Interlocked.Exchange(ref _sessionDirty, 1); if (!_suspended) Wake(_wake); }
    private void MediaChanged(Session sender, MediaPropertiesChangedEventArgs args)
    { if (!_suspended) Wake(_metaWake); }
    private void PlaybackChanged(Session sender, PlaybackInfoChangedEventArgs args)
    { if (!_suspended) Wake(_wake); }
    private void TimelineChanged(Session sender, TimelinePropertiesChangedEventArgs args)
    { if (!_suspended) Wake(_wake); }

    private void Subscribe(Session session)
    {
        session.MediaPropertiesChanged += MediaChanged;
        session.PlaybackInfoChanged += PlaybackChanged;
        session.TimelinePropertiesChanged += TimelineChanged;
    }
    private void Unsubscribe(Session? session)
    {
        if (session == null) return;
        try { session.MediaPropertiesChanged -= MediaChanged; } catch { }
        try { session.PlaybackInfoChanged -= PlaybackChanged; } catch { }
        try { session.TimelinePropertiesChanged -= TimelineChanged; } catch { }
    }

    private async Task RunAsync()
    {
        Manager? manager = null;
        Session? subscribed = null;
        var token = _stop.Token;
        int previousPid = 0;
        long lastProcessScan = -10000, lastSelection = -10000, lastMetaFallback = -10000;
        PlayerSource previousSource = _settings.Source;
        AudioRoute previousRoute = _settings.Route;
        string ids = "";
        try
        {
            while (!token.IsCancellationRequested)
            {
                if (_suspended) { await _wake.WaitAsync(token); continue; }
                var settings = _settings;
                try
                {
                    long now = Environment.TickCount64;
                    if (previousSource != settings.Source || previousRoute != settings.Route || now - lastProcessScan >= 2500)
                    {
                        previousPid = SourceRules.SelectAudioPid(ProcessSnapshot.Read(), settings.Source, settings.Route);
                        previousSource = settings.Source; previousRoute = settings.Route; lastProcessScan = now;
                    }

                    if (manager == null)
                    {
                        manager = await Manager.RequestAsync();
                        if (token.IsCancellationRequested) break;
                        manager.SessionsChanged += SessionsChanged;
                        Interlocked.Exchange(ref _sessionDirty, 1);
                    }
                    bool changed = Interlocked.Exchange(ref _sessionDirty, 0) != 0;
                    var selected = _target;
                    if (changed || now - lastSelection >= 2500)
                    {
                        lastSelection = now;
                        var sessions = manager.GetSessions();
                        var candidates = new List<(Session Session, string Id, bool Playing)>();
                        var observed = new List<string>();
                        foreach (var session in sessions)
                        {
                            try
                            {
                                string id = session.SourceAppUserModelId ?? "";
                                if (id.Length > 0 && observed.Count < 20) observed.Add(id);
                                if (SourceRules.Matches(id, settings.Source, settings.ExactSessionId))
                                    candidates.Add((session, id, session.GetPlaybackInfo()?.PlaybackStatus == Playback.Playing));
                            }
                            catch { }
                        }
                        ids = string.Join("\n", observed.Distinct(StringComparer.OrdinalIgnoreCase));
                        var choice = candidates.OrderByDescending(c => c.Playing).ThenByDescending(c => c.Id == selected?.Id).FirstOrDefault();
                        // Keep the subscribed session while its ID is still selected; a session-list
                        // change checks the WinRT instance too, permitting a restarted player to replace it.
                        if (choice.Session == null || selected == null || choice.Id != selected.Id
                            || selected.Source != settings.Source || selected.Route != settings.Route
                            || selected.ExactId != settings.ExactSessionId || (changed && !Equals(choice.Session, selected.Session)))
                        {
                            Unsubscribe(subscribed); subscribed = null; selected = null;
                            _track = null; _cover.SetTrack("", null);
                            if (choice.Session != null && ReferenceEquals(settings, _settings))
                            {
                                selected = new(choice.Session, choice.Id, settings.Source, settings.Route, settings.ExactSessionId);
                                subscribed = choice.Session; Subscribe(subscribed);
                            }
                            _target = selected;
                            lastMetaFallback = now;
                            Wake(_metaWake);
                        }
                    }

                    if (selected != null && now - lastMetaFallback >= (_state.Playing ? 1000 : 1800))
                    {
                        lastMetaFallback = now; Wake(_metaWake);
                    }
                    MediaState next;
                    if (selected == null)
                        next = new("", "", "", false, false, false, false, previousPid, ids, "Nessuna sessione musicale compatibile");
                    else
                    {
                        var info = selected.Session.GetPlaybackInfo(); var controls = info?.Controls;
                        bool playing = info?.PlaybackStatus == Playback.Playing;
                        next = new(selected.Id, "", "", playing, controls?.IsPreviousEnabled ?? false,
                            (controls?.IsPlayEnabled ?? false) || (controls?.IsPauseEnabled ?? false) || (controls?.IsPlayPauseToggleEnabled ?? false),
                            controls?.IsNextEnabled ?? false, previousPid, ids, "Sessione musicale attiva")
                            {
                                Progress = ReadProgress(selected.Session, playing),
                                PlaybackStatus = info?.PlaybackStatus.ToString() ?? "Non disponibile",
                                SeekEnabled = controls?.IsPlaybackPositionEnabled == true,
                                RepeatEnabled = controls?.IsRepeatEnabled == true,
                                ShuffleEnabled = controls?.IsShuffleEnabled == true,
                                Repeat = ToRepeat(info?.AutoRepeatMode),
                                Shuffle = info?.IsShuffleActive
                            };
                    }
                    if (ReferenceEquals(settings, _settings) && !token.IsCancellationRequested)
                        _state = next with { SelectedSource = settings.Source, SelectedRoute = settings.Route, ExactId = settings.ExactSessionId };
                }
                catch (Exception ex) when (!token.IsCancellationRequested)
                {
                    Unsubscribe(subscribed); subscribed = null;
                    if (manager != null) { try { manager.SessionsChanged -= SessionsChanged; } catch { } }
                    manager = null; _target = null; _track = null; _cover.SetTrack("", null);
                    if (ReferenceEquals(settings, _settings))
                        _state = MediaState.Empty with { Status = $"Sessione non disponibile (0x{ex.HResult:X8})", AudioPid = previousPid,
                            SelectedSource = settings.Source, SelectedRoute = settings.Route, ExactId = settings.ExactSessionId };
                }
                // Provider events wake immediately. A bounded fallback covers providers that omit events.
                await _wake.WaitAsync(TimeSpan.FromMilliseconds(700), token);
                // Coalesce bursts of provider events without creating a queue.
                await Task.Delay(45, token);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            Unsubscribe(subscribed);
            if (manager != null) { try { manager.SessionsChanged -= SessionsChanged; } catch { } }
            _target = null;
        }
    }

    private async Task ReadMetadataAsync()
    {
        var token = _stop.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                await _metaWake.WaitAsync(token);
                if (_suspended) continue;
                var target = _target;
                if (target == null) { _metadataStatus = "Nessuna sessione"; continue; }
                try
                {
                    _metadataStatus = "Lettura metadati";
                    // Only one async metadata request may be outstanding. It cannot block
                    // transport state or user commands, which use independent workers.
                    var props = await target.Session.TryGetMediaPropertiesAsync();
                    if (_suspended || !ReferenceEquals(target, _target) || token.IsCancellationRequested) continue;
                    if (props == null) { _metadataStatus = "Metadati non forniti"; continue; }
                    string title = props.Title ?? "", artist = props.Artist ?? "";
                    string key = string.Join("\u001f", target.Id, title, artist, props.AlbumTitle ?? "");
                    Windows.Storage.Streams.IRandomAccessStreamReference? thumb = null;
                    try { thumb = props.Thumbnail; } catch { }
                    if (_suspended || !ReferenceEquals(target, _target) || token.IsCancellationRequested) continue;
                    _track = new(target, title, artist, key);
                    _cover.SetTrack(key, thumb);
                    _metadataStatus = "Metadati aggiornati";
                }
                catch (Exception ex) { if (ReferenceEquals(target, _target)) _metadataStatus = $"Metadati non disponibili (0x{ex.HResult:X8})"; }
            }
        }
        catch (OperationCanceledException) { }
    }

    private static TrackProgress ReadProgress(Session session, bool playing)
    {
        try
        {
            var timeline = session.GetTimelineProperties();
            double duration = (timeline.EndTime - timeline.StartTime).TotalSeconds;
            if (duration <= 0 || duration > 86400) return default;
            double position = (timeline.Position - timeline.StartTime).TotalSeconds;
            if (playing && timeline.LastUpdatedTime != default)
            {
                double age = (DateTimeOffset.UtcNow - timeline.LastUpdatedTime).TotalSeconds;
                if (double.IsFinite(age) && age >= 0 && age <= duration) position += age;
            }
            return new(duration, Math.Clamp(position, 0, duration), Environment.TickCount64, playing);
        }
        catch { return default; }
    }

    public bool Command(MediaAction action, double fraction = 0, string trackKey = "")
    {
        var target = _target; var settings = _settings;
        if (_suspended || target == null || target.Source != settings.Source || target.Route != settings.Route || target.ExactId != settings.ExactSessionId
            || _stop.IsCancellationRequested) return false;
        if (Interlocked.CompareExchange(ref _commandBusy, 1, 0) != 0) return false;
        Volatile.Write(ref _commandResult, 1);
        _commandStatus = "Comando in corso";
        _ = Task.Run(async () =>
        {
            long start = Environment.TickCount64;
            try
            {
                if (_stop.IsCancellationRequested || _suspended || !ReferenceEquals(target, _target))
                { Volatile.Write(ref _commandResult, 3); return; }
                bool accepted = action switch
                {
                    MediaAction.Previous => await target.Session.TrySkipPreviousAsync(),
                    MediaAction.Toggle => await ToggleAsync(target.Session),
                    MediaAction.Next => await target.Session.TrySkipNextAsync(),
                    MediaAction.Seek => await SeekAsync(target, fraction, trackKey),
                    MediaAction.Repeat => await RepeatAsync(target.Session),
                    MediaAction.Shuffle => await ShuffleAsync(target.Session),
                    _ => false
                };
                Volatile.Write(ref _commandResult, accepted ? 2 : 3);
                _commandStatus = (accepted ? "Comando accettato" : "Comando non accettato") + $" · {Environment.TickCount64-start} ms";
            }
            catch (Exception ex) { Volatile.Write(ref _commandResult, 3); _commandStatus = $"Comando non riuscito (0x{ex.HResult:X8})"; }
            finally
            {
                Interlocked.Exchange(ref _commandBusy, 0);
                Wake(_wake); Wake(_metaWake);
            }
        });
        return true;
    }

    private static RepeatMode? ToRepeat(MediaPlaybackAutoRepeatMode? mode) => mode switch
    {
        MediaPlaybackAutoRepeatMode.None => RepeatMode.Off,
        MediaPlaybackAutoRepeatMode.List => RepeatMode.List,
        MediaPlaybackAutoRepeatMode.Track => RepeatMode.Track,
        _ => null
    };

    private async Task<bool> SeekAsync(CommandTarget target, double fraction, string trackKey)
    {
        if (!double.IsFinite(fraction) || trackKey.Length == 0 || State.TrackKey != trackKey) return false;
        if (target.Session.GetPlaybackInfo()?.Controls?.IsPlaybackPositionEnabled != true) return false;
        var timeline = target.Session.GetTimelineProperties();
        long start = timeline.StartTime.Ticks, end = timeline.EndTime.Ticks;
        if (end <= start || (double)end - start > TimeSpan.TicksPerDay) return false;
        long pos = start + (long)((end - start) * Math.Clamp(fraction, 0, 1));
        long min = timeline.MinSeekTime.Ticks, max = timeline.MaxSeekTime.Ticks;
        if (max > min) pos = Math.Clamp(pos, min, max);
        if (_suspended || !ReferenceEquals(target, _target) || State.TrackKey != trackKey) return false;
        return await target.Session.TryChangePlaybackPositionAsync(pos);
    }

    private static async Task<bool> RepeatAsync(Session session)
    {
        var info = session.GetPlaybackInfo();
        if (info?.Controls?.IsRepeatEnabled != true || ToRepeat(info.AutoRepeatMode) is not { } current) return false;
        var next = HoverPolicy.NextRepeat(current) switch
        {
            RepeatMode.List => MediaPlaybackAutoRepeatMode.List,
            RepeatMode.Track => MediaPlaybackAutoRepeatMode.Track,
            _ => MediaPlaybackAutoRepeatMode.None
        };
        return await session.TryChangeAutoRepeatModeAsync(next);
    }

    private static async Task<bool> ShuffleAsync(Session session)
    {
        var info = session.GetPlaybackInfo();
        if (info?.Controls?.IsShuffleEnabled != true || info.IsShuffleActive is not bool current) return false;
        return await session.TryChangeShuffleActiveAsync(!current);
    }

    private static async Task<bool> ToggleAsync(Session session)
    {
        var info = session.GetPlaybackInfo();
        if (info?.Controls?.IsPlayPauseToggleEnabled == true) return await session.TryTogglePlayPauseAsync();
        if (info?.PlaybackStatus == Playback.Playing) return await session.TryPauseAsync();
        return await session.TryPlayAsync();
    }

    public void Dispose()
    {
        _stop.Cancel(); _target = null; _cover.Dispose();
    }
}

internal static class ProcessSnapshot
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Entry
    {
        public uint Size, Usage, Pid;
        public UIntPtr DefaultHeap;
        public uint ModuleId, Threads, ParentPid;
        public int Priority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
    }
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32First(IntPtr h, ref Entry e);
    [DllImport("kernel32.dll", EntryPoint = "Process32NextW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32Next(IntPtr h, ref Entry e);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr h);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ProcessIdToSessionId(uint processId, out uint sessionId);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();

    public static bool IsOwnSession(int pid)
        => pid > 0 && ProcessIdToSessionId(GetCurrentProcessId(), out uint self)
            && ProcessIdToSessionId((uint)pid, out uint target) && self == target;

    public static List<SourceRules.ProcessRow> Read()
    {
        List<SourceRules.ProcessRow> result = new();
        IntPtr h = CreateToolhelp32Snapshot(2, 0);
        if (h == new IntPtr(-1)) return result;
        try
        {
            Entry e = new() { Size = (uint)Marshal.SizeOf<Entry>(), Name = "" };
            if (Process32First(h, ref e))
                do
                {
                    bool eligible = SourceRules.IsFastProcess(e.Name) || SourceRules.IsSpotifyProcess(e.Name) || SourceRules.IsSoloProcess(e.Name);
                    string name = eligible && !IsOwnSession((int)e.Pid) ? "" : e.Name;
                    result.Add(new((int)e.Pid, (int)e.ParentPid, name));
                }
                while (Process32Next(h, ref e));
        }
        finally { CloseHandle(h); }
        return result;
    }
}
