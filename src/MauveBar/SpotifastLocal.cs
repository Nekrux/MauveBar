using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MauveBar;

// Spotifast's documented per-user instance channel. Never contacts an external
// address or opens a listener. The instance key is NOT a Spotify account token:
// it is read only from the documented instance directory, never persisted/logged.
// Verify the localhost listener belongs to a known Spotifast process before use.
internal sealed class SpotifastLocal
{
    internal enum Action { Read, Volume, Repeat, Shuffle, Seek, Playlist, Favorite }
    internal sealed record Reading(string Session, string Track, SpotifastSnapshot? Snapshot, long At, string Status);
    private sealed record Work(MediaState State, Action Action, double Value, PinnedPlaylist? Pin, int Generation);
    private sealed record Endpoint(int Port, string Token, int Pid);
    private readonly object _gate = new();
    private readonly Func<MediaState> _current;
    private volatile Reading _state = new("", "", null, 0, "In attesa");
    private Work? _pending;
    private bool _busy;
    private int _generation;
    public Reading State => _state;
    public SpotifastLocal(Func<MediaState> current) { _current = current; }

    public static bool Eligible(MediaState state) => state.HasSession &&
        (state.SelectedSource is PlayerSource.Spotifast or PlayerSource.Soloist) &&
        SourceRules.Matches(state.SessionId,state.SelectedSource.Value);

    public SpotifastSnapshot? Available(MediaState state, long now)
    {
        var r = _state;
        return Eligible(state) && r.Session == state.SessionId && r.Track == state.TrackKey &&
            now-r.At <= 3500 ? r.Snapshot : null;
    }

    public bool Request(MediaState state, Action action = Action.Read, double value = 0, PinnedPlaylist? pin = null)
    {
        if (!Eligible(state) || !double.IsFinite(value)) return false;
        lock (_gate)
        {
            var work = new Work(state,action,value,pin,_generation);
            if (_busy)
            {
                if (action == Action.Read) return false;
                if (_pending != null && !(action == Action.Volume && _pending.Action == Action.Volume)) return false;
                _pending = work; return true;
            }
            _busy = true;
            _ = Task.Run(() => RunAsync(work));
            return true;
        }
    }

    public void ClearPending(bool discardReading=false)
    {
        // An explicitly accepted click/drag may finish after hover-out.
        // On actual player/settings changes, invalidate commands and cached readings.
        lock (_gate)
        {
            if(discardReading)
            {
                _pending=null;Interlocked.Increment(ref _generation);
                _state=new("","",null,0,"Chiuso");
            }
            else if(_pending?.Action==Action.Read)_pending=null;
        }
    }

    private bool Current(Work work)
    {
        var state = _current();
        return work.Generation == Volatile.Read(ref _generation) && Eligible(state) &&
            state.SessionId == work.State.SessionId && state.SelectedSource == work.State.SelectedSource &&
            state.SelectedRoute == work.State.SelectedRoute && state.ExactId == work.State.ExactId;
    }

    private async Task RunAsync(Work work)
    {
        while (true)
        {
            try
            {
                if (Current(work))
                {
                    var endpoint = FindEndpoint();
                    if (endpoint == null) Publish(work,null,"Canale locale non disponibile");
                    else
                    {
                        long now=Environment.TickCount64;
                        var r=_state;
                        var snap=work.Action!=Action.Read && now-r.At<=1200 ? Available(work.State,now) : null;
                        bool cached=snap!=null;
                        snap ??= SpotifastSnapshot.Parse(await Exchange(endpoint,"nowplaying"));
                        if (!Current(work)) { /* popup closed or player changed */ }
                        else if (snap == null || (work.State.Title.Length > 0 &&
                            !string.Equals(work.State.Title,snap.Title,StringComparison.OrdinalIgnoreCase)))
                            Publish(work,null,"Snapshot non corrispondente al brano");
                        else
                        {
                            if(!cached)Publish(work,snap,"Spotifast locale");
                            if (work.Action != Action.Read && Current(work))
                            {
                                string? verb = work.Action switch
                                {
                                    Action.Volume => SpotifastSnapshot.VolumeVerb((float)work.Value),
                                    Action.Repeat => SpotifastSnapshot.RepeatVerb(HoverPolicy.NextRepeat(snap.Repeat)),
                                    Action.Shuffle => SpotifastSnapshot.ShuffleVerb(!snap.Shuffle),
                                    Action.Seek when snap.DurationMs > 0 && _current().TrackKey == work.State.TrackKey => snap.SeekVerb(work.Value),
                                    Action.Favorite when snap.Saved.HasValue && _current().TrackKey == work.State.TrackKey => "save-toggle",
                                    _ => null
                                };
                                if (work.Action == Action.Playlist && work.Pin is { } pin && PinnedPlaylist.PlaylistUri(pin.Uri) is { } uri)
                                {
                                    // Set the playback mode first; the provider decides the first track.
                                    bool mode = await Exchange(endpoint,SpotifastSnapshot.ShuffleVerb(pin.Shuffle)) == "spotifast:ok";
                                    if (mode && Current(work)) verb = "play-uri " + uri;
                                }
                                if (verb != null && Current(work) &&
                                    (work.Action!=Action.Favorite || _current().TrackKey==work.State.TrackKey))
                                {
                                    bool ok = await Exchange(endpoint,verb) == "spotifast:ok";
                                    if (!ok) Publish(work,null,"Comando locale rifiutato");
                                    else
                                    {
                                        await Task.Delay(70);
                                        var updated = SpotifastSnapshot.Parse(await Exchange(endpoint,"nowplaying"));
                                        var current = _current();
                                        if (updated != null && (string.IsNullOrEmpty(current.Title) ||
                                            string.Equals(updated.Title,current.Title,StringComparison.OrdinalIgnoreCase)))
                                            Publish(work,updated,"Comando locale accettato",current.TrackKey);
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { Publish(work,null,"Canale locale non disponibile"); }
            lock (_gate)
            {
                if (_pending is not { } next) { _busy = false; return; }
                _pending = null; work = next;
            }
        }
    }

    private void Publish(Work work, SpotifastSnapshot? snap, string status, string? track = null)
    {
        if (Current(work)) _state = new(work.State.SessionId, track ?? work.State.TrackKey, snap, Environment.TickCount64,status);
    }

    private static Endpoint? FindEndpoint()
    {
        var ids = ProcessSnapshot.Read().Where(p => SourceRules.IsFastProcess(p.FileName) && ProcessSnapshot.IsOwnSession(p.Id))
            .Select(p => p.Id).ToHashSet();
        if (ids.Count == 0) return null;
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "paolino","spotifast","data","instance");
        if (!Directory.Exists(folder)) return null;
        var ports = ListeningPorts(ids);
        if (ports.Count == 0) return null;
        var paths = new List<string> { Path.Combine(folder,"instance.key") };
        // Portable instances deliberately have their own slot. Never guess which
        // player to command if two valid instances answer in the same Windows session.
        foreach (var dir in Directory.EnumerateDirectories(folder,"scope-portable-*").Take(32))
            if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) == 0) paths.Add(Path.Combine(dir,"instance.key"));
        Endpoint? found = null;
        foreach (string path in paths)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length is < 65 or > 256 || (info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                using var file = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                byte[] bytes = new byte[257]; int n = file.Read(bytes,0,bytes.Length);
                if (n > 256) continue;
                var lines = Encoding.ASCII.GetString(bytes,0,n).Split('\n',StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length != 2 || !int.TryParse(lines[0].Trim(),out int port) || port is < 1 or > 65535 ||
                    !ports.TryGetValue(port,out int pid)) continue;
                string token = lines[1].Trim();
                if (token.Length != 64 || !token.All(char.IsAsciiHexDigit)) continue;
                if (found != null && (found.Port != port || found.Pid != pid)) return null;
                found = new(port,token,pid);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return found;
    }

    private static async Task<string?> Exchange(Endpoint endpoint, string verb)
    {
        // Commands are assembled exclusively from fixed verbs, safe numeric fields,
        // or a validated Spotify playlist URI; no arbitrary commands or URLs.
        if (verb.IndexOfAny(new[]{'\r','\n'}) >= 0 ||
            !ListeningPorts(new HashSet<int>{ endpoint.Pid }).ContainsKey(endpoint.Port)) return null;
        using var cts = new CancellationTokenSource(650);
        using var tcp = new TcpClient(AddressFamily.InterNetwork);
        await tcp.ConnectAsync(IPAddress.Loopback, endpoint.Port, cts.Token);
        using var stream = tcp.GetStream();
        var request = Encoding.ASCII.GetBytes(endpoint.Token + "\nspotifast:" + verb + "\n");
        await stream.WriteAsync(request,cts.Token);
        var bytes = new byte[16384];
        int total = 0;
        while (total < bytes.Length)
        {
            int read = await stream.ReadAsync(bytes.AsMemory(total),cts.Token);
            if (read == 0) break;
            int newline = Array.IndexOf(bytes,(byte)'\n',total,read);
            total += read;
            if (newline >= 0) return Encoding.UTF8.GetString(bytes,0,newline).TrimEnd('\r');
        }
        return null;
    }

    private static Dictionary<int,int> ListeningPorts(HashSet<int> allowed)
    {
        var found = new Dictionary<int,int>();
        int size = 0;
        GetExtendedTcpTable(IntPtr.Zero,ref size,false,2,3,0);
        if (size < 4 || size > 4*1024*1024) return found;
        IntPtr ptr = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(ptr,ref size,false,2,3,0) != 0) return found;
            int count = Math.Min(Marshal.ReadInt32(ptr), (size-4)/24);
            for (int i=0;i<count;i++)
            {
                var row = IntPtr.Add(ptr,4+i*24);
                int address = Marshal.ReadInt32(row,4), pid=Marshal.ReadInt32(row,20);
                if (address != 0x0100007f || !allowed.Contains(pid)) continue;
                int raw=Marshal.ReadInt32(row,8), port=((raw&255)<<8)|((raw>>8)&255);
                if (port > 0) found[port]=pid;
            }
        }
        finally { Marshal.FreeHGlobal(ptr); }
        return found;
    }
    [DllImport("iphlpapi.dll")] private static extern uint GetExtendedTcpTable(IntPtr table,ref int length,
        [MarshalAs(UnmanagedType.Bool)] bool order,int family,int tableClass,uint reserved);
}
