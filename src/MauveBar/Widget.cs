using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace MauveBar;

internal static class Palette
{
    public static readonly Brush Base = Make("#1E1E2E");
    public static readonly Brush Surface = Make("#313244");
    public static readonly Brush Text = Make("#CDD6F4");
    public static readonly Brush Muted = Make("#A6ADC8");
    public static readonly Brush Accent = Make("#CBA6F7");
    public static readonly Brush Dim = Make("#585B70");
    public static readonly Brush Transparent = Brushes.Transparent;
    private static Brush Make(string color)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        b.Freeze(); return b;
    }
    public static TextBlock TextLine(string text, double size, Brush? brush = null)
        => new() { Text = text, FontSize = size, Foreground = brush ?? Text, TextTrimming = TextTrimming.CharacterEllipsis };
}

internal sealed class SpectrumView : FrameworkElement
{
    private readonly float[] _read = new float[Spectrum.Bands];
    private readonly float[] _display = new float[Spectrum.Bands];
    private readonly Spectrum _spectrum;
    public SpectrumView(Spectrum spectrum)
    {
        _spectrum = spectrum; SnapsToDevicePixels = true; IsHitTestVisible = false;
    }
    public void Refresh(double gain)
    {
        _spectrum.CopyTo(_read);
        bool changed = false;
        for (int i = 0; i < _display.Length; i++)
        {
            float target = (float)Math.Clamp(_read[i] * gain, 0, 1);
            float old = _display[i];
            float next = target > old ? old + (target - old) * .75f : old + (target - old) * .32f;
            if (next < .02f) next = 0;
            if (Math.Abs(next - old) >= .008f || (next == 0 && old != 0))
            { _display[i] = next; changed = true; }
        }
        if (changed) InvalidateVisual();
    }
    public void Clear()
    {
        bool nonzero = false;
        foreach (float f in _display) if (f != 0) { nonzero = true; break; }
        if (!nonzero) return;
        Array.Clear(_display); InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double height = Math.Max(1, ActualHeight - 2);
        double space = ActualWidth / Spectrum.Bands;
        double width = Math.Max(1, space - 1.7);
        for (int i = 0; i < Spectrum.Bands; i++)
        {
            double h = Math.Max(2, height * _display[i]);
            double x = i * space + (space - width) / 2;
            dc.DrawRoundedRectangle(_display[i] > .025f ? Palette.Accent : Palette.Dim, null,
                new Rect(x, (ActualHeight - h) / 2, width, h), 1.2, 1.2);
        }
    }
}

internal sealed class Widget : Window, IDisposable
{
    private readonly MediaService _media;
    private readonly ProcessAudio _audio;
    private readonly SpectrumView _bars;
    private readonly CoverView _cover;
    private readonly Border _surface;
    private readonly TaskbarLayout _taskbarLayout = new();
    private IntPtr _foreground, _fullscreenCandidate;
    private long _fullscreenSince, _lastRaise = -10000;
    private readonly TextBlock _title, _artist;
    private readonly Button _previous, _toggle, _next;
    private readonly Path _toggleIcon;
    private readonly DispatcherTimer _layoutTimer, _renderTimer;
    private Settings _settings;
    private IntPtr _hwnd;
    private long _hiddenSince = -1;
    private MediaState? _lastState;
    private bool _disposed, _windowConfigured, _renderAudio;
    private TaskbarNative.Placement? _lastPlacement;
    public string PlacementStatus { get; private set; } = "Ricerca della taskbar...";

    private static readonly Geometry PrevIcon = Shape("M 2,3 L 4,3 L 4,13 L 2,13 Z M 13,3 L 5,8 L 13,13 Z");
    private static readonly Geometry NextIcon = Shape("M 12,3 L 14,3 L 14,13 L 12,13 Z M 3,3 L 11,8 L 3,13 Z");
    private static readonly Geometry PlayIcon = Shape("M 5,2 L 14,8 L 5,14 Z");
    private static readonly Geometry PauseIcon = Shape("M 4,2 L 7,2 L 7,14 L 4,14 Z M 10,2 L 13,2 L 13,14 L 10,14 Z");
    private static Geometry Shape(string data) { var g = Geometry.Parse(data); g.Freeze(); return g; }

    public Widget(Settings settings, MediaService media, ProcessAudio audio, Spectrum spectrum)
    {
        _settings = settings; _media = media; _audio = audio;
        Title = "MauveBar";
        Width = settings.Width; Height = 36;
        Left = -10000; Top = -10000;
        WindowStartupLocation = WindowStartupLocation.Manual;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false; ShowActivated = false; Topmost = true;
        // Per-pixel alpha, no blur, no backdrop capture.
        AllowsTransparency = true;
        Background = Brushes.Transparent; FontFamily = new FontFamily("Segoe UI");
        UseLayoutRounding = true; SnapsToDevicePixels = true;

        var grid = new Grid { Margin = new Thickness(4, 0, 5, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _cover = new CoverView { Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(_cover, 0); grid.Children.Add(_cover);
        _bars = new SpectrumView(spectrum) { Width = 52, Height = 24, Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(_bars, 3); grid.Children.Add(_bars);
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) };
        _title = Palette.TextLine("Spotifast", 12); _title.FontWeight = FontWeights.SemiBold;
        _artist = Palette.TextLine("In attesa della sorgente", 10, Palette.Muted);
        info.Children.Add(_title); info.Children.Add(_artist);
        Grid.SetColumn(info, 1); grid.Children.Add(info);
        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _previous = ControlButton(PrevIcon, "Brano precedente", MediaAction.Previous, out _);
        _toggle = ControlButton(PlayIcon, "Riproduci / Pausa", MediaAction.Toggle, out _toggleIcon);
        _next = ControlButton(NextIcon, "Brano successivo", MediaAction.Next, out _);
        controls.Children.Add(_previous); controls.Children.Add(_toggle); controls.Children.Add(_next);
        Grid.SetColumn(controls, 2); grid.Children.Add(controls);
        _surface = new Border { CornerRadius = new CornerRadius(7), Child = grid };
        Content = _surface;
        SourceInitialized += (_, _) => { _hwnd = new WindowInteropHelper(this).Handle; _windowConfigured = TaskbarNative.ConfigureWindow(_hwnd); };
        _layoutTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };
        _layoutTimer.Tick += (_, _) => Tick();
        _renderTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
        _renderTimer.Tick += (_, _) =>
        {
            if (_renderAudio) _bars.Refresh(_settings.Sensitivity);
            RefreshCover();
        };
        new WindowInteropHelper(this).EnsureHandle();
        ApplySettings(settings);
        _layoutTimer.Start();
    }

    private Button ControlButton(Geometry geometry, string tooltip, MediaAction action, out Path icon)
    {
        icon = new Path { Data = geometry, Fill = Palette.Text, Width = 14, Height = 14, Stretch = Stretch.Uniform };
        var borderFactory = new FrameworkElementFactory(typeof(Border));
        borderFactory.Name = "surface";
        borderFactory.SetValue(Border.BackgroundProperty, Palette.Transparent);
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        borderFactory.AppendChild(presenter);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = borderFactory };
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, Palette.Surface, "surface"));
        template.Triggers.Add(hover);
        var disabled = new Trigger { Property = IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, .35));
        template.Triggers.Add(disabled);
        var button = new Button
        {
            Content = icon, ToolTip = tooltip, Width = 26, Height = 28, Focusable = false,
            BorderThickness = new Thickness(0), Template = template, IsEnabled = false,
            Padding = new Thickness(0), Background = Palette.Transparent
        };
        System.Windows.Automation.AutomationProperties.SetName(button, tooltip);
        button.Click += (_, _) => _media.Command(action);
        return button;
    }

    public void ApplySettings(Settings settings)
    {
        _settings = settings;
        _taskbarLayout.SetEnabled(settings.AutoPosition);
        var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(settings.SurfaceOpacity * 255), 27, 27, 31));
        brush.Freeze(); _surface.Background = brush;
        _bars.Visibility = settings.Visualizer ? Visibility.Visible : Visibility.Collapsed;
        _lastState = null;
        _lastPlacement = null;
        Tick();
    }

    private void Tick()
    {
        if (_disposed || _hwnd == IntPtr.Zero) return;
        if (!_windowConfigured)
        {
            PlacementStatus = "Impossibile impostare la modalità non attivante";
            _windowConfigured = TaskbarNative.ConfigureWindow(_hwnd);
            if (!_windowConfigured) return;
        }
        var state = _media.State;
        if (state.SelectedSource != _settings.Source || state.SelectedRoute != _settings.Route || state.ExactId != _settings.ExactSessionId) state = MediaState.Empty;
        if (_lastState == null || !Equals(_lastState with { Progress = state.Progress }, state))
        {
            string source = _settings.Source == PlayerSource.Soloist ? "Soloist" : _settings.Source.ToString();
            _title.Text = state.HasSession && state.Title.Length > 0 ? state.Title : source;
            _artist.Text = state.HasSession ? (state.Artist.Length > 0 ? state.Artist : "In attesa di un brano") :
                state.AudioPid > 0 ? "Nessuna sessione media" : "In attesa della sorgente";
            _title.ToolTip = state.HasSession ? state.Title : null;
            _previous.IsEnabled = state.Previous; _toggle.IsEnabled = state.Toggle; _next.IsEnabled = state.Next;
            _toggleIcon.Data = state.Playing ? PauseIcon : PlayIcon;
        }
        _lastState = state;

        long now = Environment.TickCount64;
        bool visible = TaskbarNative.TryPlacement(_settings, _hwnd, _taskbarLayout.Latest,
            out var where, out string placementStatus, out var fullscreen);
        if (fullscreen != _fullscreenCandidate)
        {
            _fullscreenCandidate = fullscreen; _fullscreenSince = now;
        }
        // Alt+Tab UI is transient. Hide only for a stable fullscreen candidate.
        if (visible && fullscreen != IntPtr.Zero && now - _fullscreenSince >= 750)
        {
            visible = false; placementStatus = "Sospeso: schermo intero stabile";
        }
        IntPtr foreground = TaskbarNative.Foreground;
        bool foregroundChanged = foreground != _foreground;
        _foreground = foreground;
        if (_settings.HideWhenNoSource && !state.HasSession && state.AudioPid == 0)
        { visible = false; placementStatus = "Nessuna sorgente"; }
        PlacementStatus = placementStatus;
        // Don't poll taskbar accessibility while a game has hidden the widget.
        _taskbarLayout.SetEnabled(_settings.AutoPosition && visible);
        if (visible)
        {
            _hiddenSince = -1;
            bool firstShow = !IsVisible;
            if (!Equals(_lastPlacement, where))
            {
                Width = where.WidthDip; Height = where.HeightDip;
                _lastPlacement = where;
            }
            if (firstShow)
            {
                // WPF shows the nonactivating window; native positioning follows immediately.
                Show();
                _windowConfigured = TaskbarNative.ConfigureWindow(_hwnd);
                if (!_windowConfigured)
                {
                    Hide(); PlacementStatus = "Impossibile impostare la modalità non attivante";
                    _audio.SetTarget(0); return;
                }
            }
            bool raise = firstShow || foregroundChanged || now - _lastRaise >= 1200;
            if (!TaskbarNative.PositionWindow(_hwnd, where, raise))
            { PlacementStatus = "Posizionamento non riuscito; nuovo tentativo automatico"; }
            else if (raise) _lastRaise = now;
        }
        if (!visible)
        {
            if (IsVisible) Hide();
            if (_hiddenSince == -1) _hiddenSince = Environment.TickCount64;
        }

        bool audioWanted = _settings.Visualizer && (state.Playing || !state.HasSession) && state.AudioPid > 0;
        bool grace = _hiddenSince >= 0 && Environment.TickCount64 - _hiddenSince < 1500;
        // Brief grace period prevents repeatedly tearing down WASAPI on rapid Alt+Tab.
        _audio.SetTarget(audioWanted && (visible || (grace && _audio.CapturedPid == state.AudioPid)) ? state.AudioPid : 0);
        _renderAudio = visible && audioWanted;
        if (!_renderAudio) _bars.Clear();
        if (visible) RefreshCover();
        if (visible && (audioWanted || (state.Playing && state.Progress.Available)))
        {
            if (!_renderTimer.IsEnabled) _renderTimer.Start();
        }
        else _renderTimer.Stop();
    }

    private void RefreshCover()
    {
        var state = _lastState ?? MediaState.Empty;
        var cover = _media.Cover;
        _cover.Update(state.HasSession && cover.Key == state.TrackKey ? cover.Image : null,
            state.Progress.Available, state.Progress.Fraction(Environment.TickCount64));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true; _layoutTimer.Stop(); _renderTimer.Stop(); _taskbarLayout.Dispose(); _audio.SetTarget(0);
        Close();
    }
}
