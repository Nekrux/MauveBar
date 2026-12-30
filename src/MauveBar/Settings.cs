using System;
using System.IO;
using System.Text.Json;

namespace MauveBar;

internal sealed record Settings
{
    public Settings() { }
    public PlayerSource Source { get; init; } = PlayerSource.Spotifast;
    public AudioRoute Route { get; init; } = AudioRoute.Auto;
    public string ExactSessionId { get; init; } = "";
    public BarAnchor Anchor { get; init; } = BarAnchor.Right;
    public int Offset { get; init; } = 260;
    public int Width { get; init; } = 360;
    public bool AutoPosition { get; init; } = true;
    public double SurfaceOpacity { get; init; } = .35;
    public bool Visualizer { get; init; } = true;
    public bool HideWhenNoSource { get; init; } = false;
    public bool HideInFullscreen { get; init; } = true;
    public double Sensitivity { get; init; } = 1.0;

    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MauveBar");
    private static readonly string FilePath = Path.Combine(Folder, "settings.json");

    public Settings Normalize() => this with
    {
        Source = Enum.IsDefined(Source) ? Source : PlayerSource.Spotifast,
        Route = Enum.IsDefined(Route) ? Route : AudioRoute.Auto,
        ExactSessionId = (ExactSessionId ?? "").Trim()[..Math.Min((ExactSessionId ?? "").Trim().Length, 512)],
        Anchor = Enum.IsDefined(Anchor) ? Anchor : BarAnchor.Right,
        Offset = Math.Clamp(Offset, 0, 3000),
        Width = Math.Clamp(Width, 240, 560),
        SurfaceOpacity = double.IsFinite(SurfaceOpacity) ? Math.Clamp(SurfaceOpacity, 0, 1) : .35,
        Sensitivity = double.IsFinite(Sensitivity) ? Math.Clamp(Sensitivity, 0.5, 2.0) : 1.0
    };

    public static Settings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new();
            return (JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new()).Normalize();
        }
        catch { return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        string temporary = FilePath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(Normalize(), new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, FilePath, overwrite: true);
    }
}
