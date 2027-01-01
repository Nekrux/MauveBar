using System;
using System.Collections.Generic;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MauveBar;

internal static class PlaylistCoverPolicy
{
    public static Uri? PublicUri(string? playlist)
    {
        var normalized = PinnedPlaylist.PlaylistUri(playlist);
        return normalized == null ? null : new Uri("https://open.spotify.com/playlist/" + normalized["spotify:playlist:".Length..]);
    }
    public static Uri? MetadataUri(string? playlist)
    {
        var page=PublicUri(playlist);
        return page==null?null:new Uri("https://open.spotify.com/oembed?url="+Uri.EscapeDataString(page.AbsoluteUri));
    }
    public static bool IsThumbnail(Uri? u) => u != null && u.IsAbsoluteUri && u.Scheme == "https" &&
        u.IsDefaultPort && u.UserInfo.Length == 0 &&
        (OnDomain(u.Host,"scdn.co") || OnDomain(u.Host,"spotifycdn.com") || OnDomain(u.Host,"spotifycdn.net"));
    private static bool OnDomain(string host,string domain)=>host.Equals(domain,StringComparison.OrdinalIgnoreCase)||host.EndsWith("."+domain,StringComparison.OrdinalIgnoreCase);
    public static bool IsPublicPage(Uri? u,Uri expected) =>
        u != null && u.IsAbsoluteUri && u.Scheme=="https" && u.Host.Equals("open.spotify.com",StringComparison.OrdinalIgnoreCase) &&
        u.IsDefaultPort && u.UserInfo.Length==0 &&
        (u.AbsolutePath==expected.AbsolutePath || Regex.IsMatch(u.AbsolutePath,@"^/intl-[a-zA-Z-]{2,12}"+Regex.Escape(expected.AbsolutePath)+"$"));
    private static Uri? Thumbnail(string? s)=>Uri.TryCreate(s,UriKind.Absolute,out var u)&&IsThumbnail(u)?u:null;
    internal static string Title(string? s)
    {
        s=(s??"").Trim();
        // Strip branding only when Spotify appended a recognisable page suffix.
        if(s.EndsWith(" | Spotify",StringComparison.OrdinalIgnoreCase))
        {
            s=s[..^" | Spotify".Length].Trim();
            s=Regex.Replace(s,@"\s*[-–·]\s*(?:playlist by|playlist di|playlist de)\s+.+$","",RegexOptions.IgnoreCase,TimeSpan.FromMilliseconds(100)).Trim();
        }
        return s[..Math.Min(s.Length,160)];
    }
    public static bool IsSquare(int width,int height)
        => width>0&&height>0&&Math.Abs(width-(double)height)/Math.Max(width,height)<=.05;
    public static (string Title, Uri? Image) Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        string title = r.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? (t.GetString() ?? "").Trim() : "";
        Uri? image = r.TryGetProperty("thumbnail_url", out var i) && i.ValueKind == JsonValueKind.String ? Thumbnail(i.GetString()) : null;
        return (Title(title),image);
    }

    // Only public, link-preview metadata in the head; no JS execution, cookies,
    // undocumented account API, bearer token, or generic image scraping.
    public static (string Title, Uri? Image) ParsePublicMetadata(string html)
    {
        int end=html.IndexOf("</head",StringComparison.OrdinalIgnoreCase);
        if(end>=0)html=html[..end];
        var tags=Regex.Matches(html,@"<meta\b(?:[^>""']|""[^""]*""|'[^']*')*>",RegexOptions.IgnoreCase,TimeSpan.FromMilliseconds(300));
        var vals=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(Match tag in tags)
        {
            var attrs=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(Match attr in Regex.Matches(tag.Value,@"([\w:-]+)\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))",RegexOptions.IgnoreCase,TimeSpan.FromMilliseconds(100)))
            {
                string v=attr.Groups[2].Success?attr.Groups[2].Value:attr.Groups[3].Success?attr.Groups[3].Value:attr.Groups[4].Value;
                attrs.TryAdd(attr.Groups[1].Value,WebUtility.HtmlDecode(v));
            }
            if((attrs.TryGetValue("property",out var key)||attrs.TryGetValue("name",out key)) && attrs.TryGetValue("content",out var content))
                vals.TryAdd(key,content);
        }
        // Avoid presenting generic Spotify/login branding as a playlist cover.
        if(!vals.TryGetValue("og:title",out string? title)||string.IsNullOrWhiteSpace(title)||title.Equals("Spotify",StringComparison.OrdinalIgnoreCase))return ("",null);
        Uri? image=null;
        foreach(var key in new[]{"og:image:secure_url","og:image","twitter:image"})
            if(vals.TryGetValue(key,out var v)&&(image=Thumbnail(v))!=null)break;
        return (Title(title),image);
    }
}
