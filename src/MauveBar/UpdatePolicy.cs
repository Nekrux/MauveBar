using System;
using System.Text.Json;

namespace MauveBar;

internal static class UpdatePolicy
{
    public const string Endpoint="https://api.github.com/repos/Nekrux/MauveBar/releases/latest";
    public static Version? ParseVersion(string? tag)
    {
        if(string.IsNullOrWhiteSpace(tag)||!tag.StartsWith("v",StringComparison.Ordinal)||!Version.TryParse(tag[1..],out var v)||v.Build<0||v.Revision>=0)return null;
        return ("v"+v)==tag?v:null;
    }
    public static Version? ReadRelease(string json)
    {
        using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        if(root.TryGetProperty("draft",out var d)&&d.ValueKind==JsonValueKind.True||root.TryGetProperty("prerelease",out var p)&&p.ValueKind==JsonValueKind.True)return null;
        return root.TryGetProperty("tag_name",out var t)&&t.ValueKind==JsonValueKind.String?ParseVersion(t.GetString()):null;
    }
    public static string ReleaseUrl(Version version)=>"https://github.com/Nekrux/MauveBar/releases/tag/v"+version;
}
