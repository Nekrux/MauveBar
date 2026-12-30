using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Control;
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
    private sealed record CommandTarget(Session Session, PlayerSource Source, string ExactId);
    private volatile CommandTarget? _target;
    private volatile string _commandStatus = "Nessun comando";
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _wake = new(0, 1);
    private int _commandBusy;
    private readonly Task _loop;
    private readonly CoverService _cover = new();
    public CoverService.Result Cover => _cover.State;
    public MediaState State => _state;
    public string CommandStatus => _commandStatus;

    public MediaService(Settings settings)
    {
        _settings = settings;
        _loop = Task.Run(RunAsync);
    }

    public void SetSettings(Settings settings)
    {
        Settings previous = _settings;
        _settings = settings;
        if (previous.Source != settings.Source || previous.Route != settings.Route || previous.ExactSessionId != settings.ExactSessionId)
        { _target = null; _state = MediaState.Empty; _cover.SetTrack("", null); }
        Wake();
    }

    private void Wake()
    {
        try { _wake.Release(); }
        catch (SemaphoreFullException) { }
    }

    private async Task RunAsync()
    {
        Manager? manager = null;
        var token = _stop.Token;
        int previousPid = 0;
        long lastProcessScan = -10000;
        PlayerSource previousSource = _settings.Source;
        AudioRoute previousRoute = _settings.Route;
        while (!token.IsCancellationRequested)
        {
            Settings settings = _settings;
            try
            {
                long now = Environment.TickCount64;
                if (previousSource != settings.Source || previousRoute != settings.Route || now - lastProcessScan >= 2500)
                {
                    previousPid = SourceRules.SelectAudioPid(ProcessSnapshot.Read(), settings.Source, settings.Route);
                    previousSource = settings.Source; previousRoute = settings.Route; lastProcessScan = now;
                }

                manager ??= await Manager.RequestAsync();
                if (token.IsCancellationRequested) break;

                var sessions = manager.GetSessions();
                List<(Session Session, string Id, bool Playing)> candidates = new();
                List<string> observed = new();
                foreach (var session in sessions)
                {
                    try
                    {
                        string id = session.SourceAppUserModelId ?? "";
                        if (id.Length > 0 && observed.Count < 20) observed.Add(id);
                        if (!SourceRules.Matches(id, settings.Source, settings.ExactSessionId)) continue;
                        candidates.Add((session, id, session.GetPlaybackInfo()?.PlaybackStatus == Playback.Playing));
                    }
                    catch (Exception) { /* Session disappeared during enumeration. */ }
                }
                var choice = candidates.OrderByDescending(c => c.Playing)
                    .ThenByDescending(c => c.Id == _state.SessionId).FirstOrDefault();


                string ids = string.Join("\n", observed.Distinct(StringComparer.OrdinalIgnoreCase));
                MediaState next;
                CommandTarget? target = null;
                Windows.Storage.Streams.IRandomAccessStreamReference? thumbnail = null;
                if (choice.Session == null)
                {
                    next = new("", "", "", false, false, false, false, previousPid, ids,
                        "Nessuna sessione musicale compatibile");
                }
                else
                {
                    var info = choice.Session.GetPlaybackInfo();
                    var controls = info?.Controls;
                    // Exactly one outstanding metadata request. No synchronous wait on the UI thread;
                    // an unresponsive provider cannot accumulate more requests.
                    var props = await choice.Session.TryGetMediaPropertiesAsync();
                    string title = props?.Title ?? "";
                    string artist = props?.Artist ?? "";
                    bool playing = info?.PlaybackStatus == Playback.Playing;
                    next = new(choice.Id, title, artist, playing,
                        controls?.IsPreviousEnabled ?? false,
                        (controls?.IsPlayEnabled ?? false) || (controls?.IsPauseEnabled ?? false) || (controls?.IsPlayPauseToggleEnabled ?? false),
                        controls?.IsNextEnabled ?? false, previousPid, ids, "Sessione musicale attiva");
                    string key = string.Join("\u001f", choice.Id, title, artist, props?.AlbumTitle ?? "");
                    try { thumbnail = props?.Thumbnail; } catch { }
                    next = next with { TrackKey = key, Progress = ReadProgress(choice.Session, playing) };
                    target = new(choice.Session, settings.Source, settings.ExactSessionId);
                }

                if (ReferenceEquals(settings, _settings) && !token.IsCancellationRequested)
                {
                    _cover.SetTrack(next.TrackKey, thumbnail);
                    _target = target; _state = next with { SelectedSource = settings.Source, SelectedRoute = settings.Route, ExactId = settings.ExactSessionId };
                }
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                manager = null;
                _target = null;
                if (ReferenceEquals(settings, _settings))
                {
                    _cover.SetTrack("", null);
                    _state = MediaState.Empty with { Status = $"Sessione non disponibile (0x{ex.HResult:X8})", AudioPid = previousPid, SelectedSource = settings.Source, SelectedRoute = settings.Route, ExactId = settings.ExactSessionId };
                }
            }
            try { await _wake.WaitAsync(TimeSpan.FromMilliseconds(1500), token); }
            catch (OperationCanceledException) { break; }
        }
        _target = null;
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
                if (double.IsFinite(age) && age >= 0 && age <= duration)
                    position += age;
            }
            return new(duration, Math.Clamp(position, 0, duration), Environment.TickCount64, playing);
        }
        catch { return default; }
    }

    public void Command(MediaAction action)
    {
        var target = _target;
        if (target == null || target.Source != _settings.Source || target.ExactId != _settings.ExactSessionId || _stop.IsCancellationRequested) return;
        if (Interlocked.CompareExchange(ref _commandBusy, 1, 0) != 0) return;

        _ = Task.Run(async () =>
        {
            try
            {
                if (_stop.IsCancellationRequested || target.Source != _settings.Source || target.ExactId != _settings.ExactSessionId || _target == null) return;
                _commandStatus = "Comando in corso";
                bool accepted = action switch
                {
                    MediaAction.Previous => await target.Session.TrySkipPreviousAsync(),
                    MediaAction.Toggle => await ToggleAsync(target.Session),
                    MediaAction.Next => await target.Session.TrySkipNextAsync(),
                    _ => false
                };
                _commandStatus = accepted ? "Comando accettato" : "Comando non accettato dalla sorgente";
            }
            catch (Exception ex) { _commandStatus = $"Comando non riuscito (0x{ex.HResult:X8})"; }
            finally { Interlocked.Exchange(ref _commandBusy, 0); Wake(); }
        });
    }

    private static async Task<bool> ToggleAsync(Session session)
    {
        var info = session.GetPlaybackInfo();
        if (info?.Controls?.IsPlayPauseToggleEnabled == true)
            return await session.TryTogglePlayPauseAsync();
        if (info?.PlaybackStatus == Playback.Playing)
            return await session.TryPauseAsync();
        return await session.TryPlayAsync();
    }

    public void Dispose()
    {
        // Shutdown never waits on an unresponsive external media provider.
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
