using System;
using System.Text.Json;

namespace MauveBar;

internal static class PlaylistCoverPolicy
{
    public static Uri? MetadataUri(string? playlist)
    {
        var normalized = PinnedPlaylist.PlaylistUri(playlist);
        return normalized == null ? null : new Uri("https://open.spotify.com/oembed?url=" +
            Uri.EscapeDataString("https://open.spotify.com/playlist/" + normalized["spotify:playlist:".Length..]));
    }
    public static bool IsThumbnail(Uri? u) => u != null && u.IsAbsoluteUri && u.Scheme == "https" &&
        u.IsDefaultPort && u.UserInfo.Length == 0 &&
        (u.Host.Equals("scdn.co", StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith(".scdn.co", StringComparison.OrdinalIgnoreCase) ||
         u.Host.Equals("spotifycdn.com", StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith(".spotifycdn.com", StringComparison.OrdinalIgnoreCase));
    public static (string Title, Uri? Image) Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        string title = r.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? (t.GetString() ?? "").Trim() : "";
        Uri? image = r.TryGetProperty("thumbnail_url", out var i) && i.ValueKind == JsonValueKind.String &&
            Uri.TryCreate(i.GetString(), UriKind.Absolute, out var u) && IsThumbnail(u) ? u : null;
        return (title[..Math.Min(title.Length,80)], image);
    }
}
