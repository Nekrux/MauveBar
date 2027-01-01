using System;
using System.Globalization;
using System.Linq;

namespace MauveBar;

// Do not reorder existing values: settings JSON persists numeric enum values.
internal enum VisualizerStyle { Bars, Spectrum, Dots, Waveform, Mirror, Segments, Pulse, Level }

internal static class VisualizerPolicy
{
    public static bool HasColumns(VisualizerStyle mode) => mode is VisualizerStyle.Bars or VisualizerStyle.Dots or VisualizerStyle.Segments;
    public static bool HasAlignment(VisualizerStyle mode) => mode is VisualizerStyle.Bars or VisualizerStyle.Segments;
    public static bool UsesDetailSpectrum(VisualizerStyle mode) => mode is VisualizerStyle.Spectrum or VisualizerStyle.Mirror;
    public static float CurveLevel(double db, int band, int bands)
    {
        if (!double.IsFinite(db) || db <= -79) return 0;
        // A modest high-frequency compensation and wider dynamic range keep
        // quiet real harmonics visible without inventing motion.
        double tilt = 8.0 * Math.Clamp(band / (double)Math.Max(1,bands-1),0,1);
        return (float)Math.Pow(Math.Clamp((db+76+tilt)/72,0,1),.85);
    }
    public static float WaveGain(float peak, double sensitivity)
        => peak < .002f ? 0 : (float)Math.Clamp(.72/Math.Max(.035,peak)*sensitivity,.15,9);
    public static float EnergyLevel(double rms)
        => !double.IsFinite(rms) || rms < .001 ? 0 : (float)Math.Clamp((20*Math.Log10(rms)+60)/55,0,1);
}

internal sealed record PinnedPlaylist(string Title, string Uri, string Thumbnail, bool Shuffle)
{
    public static string? PlaylistUri(string? raw)
    {
        string value = (raw ?? "").Trim(), id;
        if (value.StartsWith("spotify:playlist:", StringComparison.Ordinal))
            id = value["spotify:playlist:".Length..];
        else if (System.Uri.TryCreate(value, UriKind.Absolute, out var u) &&
            u.Scheme == "https" && u.Host.Equals("open.spotify.com", StringComparison.OrdinalIgnoreCase) &&
            u.IsDefaultPort && u.UserInfo.Length == 0)
        {
            var segments = u.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length != 2 || segments[0] != "playlist") return null;
            id = segments[1];
        }
        else return null;
        return id.Length == 22 && id.All(c => char.IsAsciiLetterOrDigit(c)) ? "spotify:playlist:" + id : null;
    }

    public static PinnedPlaylist[] Normalize(PinnedPlaylist[]? pins)
    {
        if (pins == null) return Array.Empty<PinnedPlaylist>();
        return pins.Where(p => p != null && PlaylistUri(p.Uri) != null)
            .Select(p => new PinnedPlaylist(string.IsNullOrWhiteSpace(p.Title) ? "Playlist" :
                p.Title.Trim()[..Math.Min(p.Title.Trim().Length, 160)], PlaylistUri(p.Uri)!,
                (p.Thumbnail?.Length ?? 0) <= 65536 ? p.Thumbnail ?? "" : "", p.Shuffle))
            .DistinctBy(p => p.Uri).Take(4).ToArray();
    }
}

internal sealed record SpotifastSnapshot(string Title, string Artist, int PositionMs, int DurationMs,
    int Volume, bool Shuffle, RepeatMode Repeat, bool Playing, bool? Saved = null)
{
    public static SpotifastSnapshot? Parse(string? response)
    {
        const string prefix = "spotifast:now ";
        if (response == null || !response.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var p = response[prefix.Length..].Split('\t');
        if (p.Length < 9 || (p[0] != "playing" && p[0] != "paused") || p[1].Length > 1024 ||
            !int.TryParse(p[4], NumberStyles.None, CultureInfo.InvariantCulture, out int position) ||
            !int.TryParse(p[5], NumberStyles.None, CultureInfo.InvariantCulture, out int duration) ||
            !int.TryParse(p[6], NumberStyles.None, CultureInfo.InvariantCulture, out int volume) ||
            duration < 0 || duration > 86400000 || position < 0 || volume < 0 || volume > 100 ||
            (p[7] != "on" && p[7] != "off")) return null;
        RepeatMode? repeat = p[8] switch
        { "off" => RepeatMode.Off, "context" => RepeatMode.List, "track" => RepeatMode.Track, _ => null };
        if (!repeat.HasValue) return null;
        bool? saved=p.Length>10?p[10] switch {"yes"=>true,"no"=>false,_=>(bool?)null}:null;
        return new(p[1],p[2],Math.Min(position,duration),duration,volume,p[7]=="on",repeat.Value,p[0]=="playing",saved);
    }
    public static string RepeatVerb(RepeatMode mode) => "repeat-set " + (mode switch
    { RepeatMode.List => "context", RepeatMode.Track => "track", _ => "off" });
    public static string ShuffleVerb(bool on) => "shuffle-set " + (on ? "on" : "off");
    public static string VolumeVerb(float value) => "volume-set " +
        Math.Round(Math.Clamp(value,0f,1f)*100).ToString(CultureInfo.InvariantCulture);
    public string SeekVerb(double fraction) => "seek-to " +
        Math.Round(Math.Clamp(fraction,0,1)*DurationMs).ToString(CultureInfo.InvariantCulture);
}
