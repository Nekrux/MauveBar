using System;
using System.IO;
using System.Text.Json;

namespace MauveBar;

internal sealed record Settings
{
    public Settings() { }
    public int SchemaVersion { get; init; } = 0;
    public PlayerSource Source { get; init; } = PlayerSource.Spotifast;
    public AudioRoute Route { get; init; } = AudioRoute.Auto;
    public string ExactSessionId { get; init; } = "";
    public BarAnchor Anchor { get; init; } = BarAnchor.Left;
    public int Offset { get; init; } = 150;
    public int Width { get; init; } = 410;
    public bool AutoPosition { get; init; } = true;
    public double SurfaceOpacity { get; init; } = 0;
    public double OverlayOpacity { get; init; } = .95;
    public int VisualizerWidth { get; init; } = 132;
    public int VisualizerHeight { get; init; } = 32;
    public bool Visualizer { get; init; } = true;
    public VisualizerStyle VisualizerMode { get; init; } = VisualizerStyle.Bars;
    public PlaylistTitleMotion PlaylistTitles { get; init; } = PlaylistTitleMotion.Bounce;
    public PlaylistTitleMotion TrackTitles { get; init; } = PlaylistTitleMotion.Bounce;
    public AccentMode Accent { get; init; } = AccentMode.Mauve;
    public WidgetLayoutMode LayoutMode { get; init; } = WidgetLayoutMode.Fixed;
    public bool SairaFont { get; init; } = true;
    public bool ShowFavorite { get; init; } = true;
    public bool SourceBadge { get; init; } = false;
    public bool WheelVolume { get; init; } = false;
    public PinnedPlaylist[] Playlists { get; init; } = Array.Empty<PinnedPlaylist>();
    public int CoverSize { get; init; } = 34;
    public int BarCount { get; init; } = 20;
    public bool CenterBars { get; init; } = true;
    public bool ShowBaseline { get; init; } = true;
    public bool HideWhenNoSource { get; init; } = false;
    public bool HideInFullscreen { get; init; } = true;
    public double Sensitivity { get; init; } = 1.0;

    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MauveBar");
    private static readonly string FilePath = Path.Combine(Folder, "settings.json");

    public Settings Normalize() => this with
    {
        SchemaVersion = 8,
        PlaylistTitles = Enum.IsDefined(PlaylistTitles) ? PlaylistTitles : PlaylistTitleMotion.Bounce,
        TrackTitles = Enum.IsDefined(TrackTitles) ? TrackTitles : PlaylistTitleMotion.Bounce,
        Accent = Enum.IsDefined(Accent) ? Accent : AccentMode.Mauve,
        LayoutMode = Enum.IsDefined(LayoutMode) ? LayoutMode : WidgetLayoutMode.Fixed,
        OverlayOpacity = double.IsFinite(OverlayOpacity) ? Math.Clamp(OverlayOpacity,.75,1) : .95,
        VisualizerWidth = Math.Clamp(VisualizerWidth,90,160),
        VisualizerHeight = Math.Clamp(VisualizerHeight,16,36),
        VisualizerMode = Enum.IsDefined(VisualizerMode) ? VisualizerMode : VisualizerStyle.Bars,
        Playlists = PinnedPlaylist.Normalize(Playlists),
        Source = Enum.IsDefined(Source) ? Source : PlayerSource.Spotifast,
        Route = Enum.IsDefined(Route) ? Route : AudioRoute.Auto,
        ExactSessionId = (ExactSessionId ?? "").Trim()[..Math.Min((ExactSessionId ?? "").Trim().Length, 512)],
        Anchor = Enum.IsDefined(Anchor) ? Anchor : BarAnchor.Left,
        Offset = Math.Clamp(Offset, 0, 3000),
        Width = Math.Clamp(Width, 240, 560),
        CoverSize = Math.Clamp(CoverSize, 22, 38),
        BarCount = Math.Clamp(BarCount, 8, 20),
        SurfaceOpacity = double.IsFinite(SurfaceOpacity) ? Math.Clamp(SurfaceOpacity, 0, 1) : 0,
        Sensitivity = double.IsFinite(Sensitivity) ? Math.Clamp(Sensitivity, 0.5, 2.0) : 1.0
    };

    public static Settings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new Settings().Normalize();
            var old = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new();
            // The previous positioning and opacity settings were the source of the reported issues.
            // Keep the music source and audio preferences, but migrate the visual defaults once.
            if (old.SchemaVersion < 3)
                old = old with { Anchor = BarAnchor.Left, Offset = 150, Width = 410, AutoPosition = true,
                    SurfaceOpacity = 0, HideInFullscreen = true };
            return old.Normalize();
        }
        catch { return new Settings().Normalize(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        string temporary = FilePath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(Normalize(), new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, FilePath, overwrite: true);
    }
}
