using System;
using System.Collections.Generic;
using System.Linq;

namespace MauveBar;

internal enum PlayerSource { Spotifast, Spotify, Soloist }
internal enum AudioRoute { Auto, Spotifast, Soloist }
internal enum MediaAction { Previous, Toggle, Next, Seek, Repeat, Shuffle }
internal enum BarAnchor { Right, Left }

internal static class SourceRules
{
    // Match known exact IDs and executable basenames. Never use Windows' focused media session as fallback.
    private static readonly HashSet<string> FastIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "spotifast", "spotifast.exe", "spotifast-soloist", "spotifast-soloist.exe", "spotifast_soloist", "spotifast_soloist.exe",
        "Spotifast Soloist", "Spotifast Soloist.exe", "crmne.spotifast", "com.crmne.spotifast",
        "io.github.crmne.spotifast", "rocks.spotifast", "com.spotifast", "com.spotifast.app",
        "krolebord.spotifast-soloist", "io.github.krolebord.spotifast-soloist"
    };
    public static bool Matches(string? raw, PlayerSource source, string exactId = "")
    {
        if (string.IsNullOrWhiteSpace(raw)) return false;
        if (!string.IsNullOrWhiteSpace(exactId)) return raw.Equals(exactId.Trim(), StringComparison.OrdinalIgnoreCase);
        string id = raw.Trim().Replace('\\', '/');
        string basename = id[(id.LastIndexOf('/') + 1)..];
        if (source == PlayerSource.Spotify)
            return basename.Equals("Spotify.exe", StringComparison.OrdinalIgnoreCase)
                || basename.Equals("Spotify", StringComparison.OrdinalIgnoreCase)
                || id.StartsWith("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!", StringComparison.OrdinalIgnoreCase);
        bool fast = FastIds.Contains(basename);
        bool solo = basename.Equals("soloist.exe", StringComparison.OrdinalIgnoreCase)
            || basename.Equals("soloist", StringComparison.OrdinalIgnoreCase);
        return source == PlayerSource.Spotifast ? fast : solo || fast;
    }
    public static bool IsFastProcess(string name) =>
        name.Equals("spotifast.exe", StringComparison.OrdinalIgnoreCase)
        || name.Equals("spotifast-soloist.exe", StringComparison.OrdinalIgnoreCase)
        || name.Equals("spotifast_soloist.exe", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Spotifast Soloist.exe", StringComparison.OrdinalIgnoreCase);
    public static bool IsSpotifyProcess(string name) => name.Equals("spotify.exe", StringComparison.OrdinalIgnoreCase);
    public static bool IsSoloProcess(string name) => name.Equals("soloist.exe", StringComparison.OrdinalIgnoreCase);

    internal readonly record struct ProcessRow(int Id, int ParentId, string FileName);

    public static HashSet<int> VolumePids(IReadOnlyList<ProcessRow> all, int root, PlayerSource source, AudioRoute route)
    {
        var result = new HashSet<int>();
        if (root <= 0 || SelectAudioPid(all, source, route) != root) return result;
        var ids = all.ToDictionary(p => p.Id);
        if (!ids.TryGetValue(root, out var selected)) return result;
        Func<string, bool> matches = IsSpotifyProcess(selected.FileName) ? IsSpotifyProcess
            : IsSoloProcess(selected.FileName) ? IsSoloProcess : IsFastProcess;
        foreach (var row in all)
        {
            if (!matches(row.FileName)) continue;
            var p = row;
            for (int i = 0; i < 64; i++)
            {
                if (p.Id == root) { result.Add(row.Id); break; }
                if (!ids.TryGetValue(p.ParentId, out p)) break;
            }
        }
        return result;
    }

    public static int SelectAudioPid(IReadOnlyList<ProcessRow> all, PlayerSource source, AudioRoute route)
    {
        var ids = all.ToDictionary(p => p.Id);
        int Depth(ProcessRow p)
        {
            int depth = 0;
            while (p.ParentId != 0 && p.ParentId != p.Id && depth < 64 && ids.TryGetValue(p.ParentId, out var parent))
            { depth++; p = parent; }
            return depth;
        }
        int Root(Func<string, bool> predicate) => all.Where(p => p.Id > 0 && predicate(p.FileName))
            .OrderBy(Depth).ThenBy(p => p.Id).FirstOrDefault().Id;
        if (source == PlayerSource.Spotify) return Root(IsSpotifyProcess);
        if (source == PlayerSource.Soloist || route == AudioRoute.Soloist) return Root(IsSoloProcess);
        if (route == AudioRoute.Spotifast) return Root(IsFastProcess);
        // Soloist may be launched independently of Spotifast. In auto mode prefer the dedicated
        // daemon if it exists; the settings let the user explicitly select Spotifast instead.
        int soloist = Root(IsSoloProcess);
        return soloist != 0 ? soloist : Root(IsFastProcess);
    }
}
