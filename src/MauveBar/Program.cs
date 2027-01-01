using System;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace MauveBar;

internal sealed class Program : Application
{
    private Settings _settings = Settings.Load();
    private Spectrum? _spectrum;
    private ProcessAudio? _audio;
    private MediaService? _media;
    private Widget? _widget;
    private SettingsWindow? _settingsWindow;
    private Forms.NotifyIcon? _tray;
    private System.Drawing.Icon? _appIcon, _trayIcon;
    private Forms.ContextMenuStrip? _menu;
    private bool _shuttingDown;

    [STAThread]
    public static int Main(string[] args)
    {
        // Installer commands do not start WPF, the audio capture or the widget.
        if (args.Length == 1 && (args[0] == "--enable-startup" || args[0] == "--remove-startup"))
        {
            try
            {
                if (args[0] == "--enable-startup") StartupTask.EnableFromInstaller();
                else StartupTask.Configure(false, StartupPolicy.DefaultDelay, onlyCurrentCopy: true);
                return 0;
            }
            catch (Exception ex)
            {
                // Do not display a modal window inside Setup or Uninstall.
                // The caller handles the exit code; the Settings UI reports details.
                Console.Error.WriteLine($"Startup: {ex.GetType().Name} (0x{ex.HResult:X8}): {ex.Message}");
                return 1;
            }
        }
        bool scheduled = args.Length == 1 && args[0] == "--startup";
        using var mutex = new Mutex(true, @"Local\MauveBar_0_1", out bool firstInstance);
        if (!firstInstance)
        {
            if (!scheduled) MessageBox.Show("MauveBar è già in esecuzione. Controlla l'icona accanto all'orologio.");
            return 0;
        }
        var app = new Program { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try { app.Run(); }
        catch (Exception ex) { MessageBox.Show($"Avvio non riuscito: {ex.Message}", "MauveBar", MessageBoxButton.OK, MessageBoxImage.Error); }
        finally { app.Cleanup(); }
        return 0;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _spectrum = new Spectrum();
        _media = new MediaService(_settings);
        _audio = new ProcessAudio(_spectrum);
        _widget = new Widget(_settings, _media, _audio, _spectrum);

        _menu = new Forms.ContextMenuStrip();
        _menu.Items.Add("Impostazioni", null, (_, _) => Dispatcher.BeginInvoke(new Action(ShowSettings)));
        _menu.Items.Add("Ricalibra posizione", null, (_, _) => Dispatcher.BeginInvoke(new Action(() => _widget?.Reanchor())));
        var pause = new Forms.ToolStripMenuItem("Sospendi widget (test)");
        pause.Click += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_widget == null) return;
            _widget.SetManualSuspended(!_widget.ManuallySuspended);
            pause.Text = _widget.ManuallySuspended ? "Riprendi widget" : "Sospendi widget (test)";
        }));
        _menu.Items.Add(pause);
        _menu.Items.Add("Esci", null, (_, _) => Dispatcher.BeginInvoke(new Action(ShutdownSafely)));
        try
        {
            using var stream = typeof(Program).Assembly.GetManifestResourceStream("MauveBar.AppIcon");
            if (stream != null)
            {
                using var icon = new System.Drawing.Icon(stream);
                _appIcon = (System.Drawing.Icon)icon.Clone();
            }
        }
        catch { }
        try
        {
            using var stream = typeof(Program).Assembly.GetManifestResourceStream("MauveBar.TrayIcon");
            if (stream != null)
            {
                using var icon = new System.Drawing.Icon(stream, new System.Drawing.Size(
                    Forms.SystemInformation.SmallIconSize.Width, Forms.SystemInformation.SmallIconSize.Height));
                _trayIcon = (System.Drawing.Icon)icon.Clone();
            }
        }
        catch { }
        _tray = new Forms.NotifyIcon
        {
            Icon = _trayIcon ?? _appIcon ?? System.Drawing.SystemIcons.Application,
            Text = "MauveBar · widget musicale", ContextMenuStrip = _menu, Visible = true
        };
        _tray.DoubleClick += (_, _) => Dispatcher.BeginInvoke(new Action(ShowSettings));

        // First-run settings can be opened from the tray; don't steal foreground by default.
    }

    private void ShowSettings()
    {
        if (_shuttingDown) return;
        if (_settingsWindow != null) { _settingsWindow.Activate(); return; }
        _settingsWindow = new SettingsWindow(_settings, Apply, Diagnostic);
        if (_appIcon != null)
        {
            try
            {
                _settingsWindow.Icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
                    _appIcon.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
            }
            catch { }
        }
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void Apply(Settings settings)
    {
        settings = settings.Normalize();
        // Saving settings is local, with no background services or registry changes.
        settings.Save();
        _settings = settings;
        _media?.SetSettings(settings);
        _widget?.ApplySettings(settings);
    }

    private string Diagnostic()
    {
        var state = _media?.State ?? MediaState.Empty;
        using var self = Process.GetCurrentProcess();
        double memory = self.WorkingSet64 / (1024d * 1024);
        double privateMemory = self.PrivateMemorySize64 / (1024d * 1024);
        return $"""
MauveBar 0.8.0 · Windows {Environment.OSVersion.Version}
Sorgente: {_settings.Source} / audio: {_settings.Route}
Sessione: {(state.HasSession ? state.SessionId : "nessuna")}
Media: {state.Status}
Stato riproduzione SMTC: {state.PlaybackStatus} ({(state.Playing ? "in riproduzione" : "non in riproduzione")})
Metadati: {_media?.MetadataStatus}
Copertina: {_media?.Cover.Status}
Rendering copertina: {_widget?.CoverRenderStatus}
Timeline: {(state.Progress.Available ? $"{state.Progress.Fraction(Environment.TickCount64):P0} / {state.Progress.Duration:F0}s" : "Non fornita dalla sorgente")}
Comando: {_media?.CommandStatus}
Seek supportato: {state.SeekEnabled}
Repeat supportato: {state.RepeatEnabled} | stato: {state.Repeat?.ToString() ?? "non fornito"}
Shuffle supportato: {state.ShuffleEnabled} | stato: {state.Shuffle?.ToString() ?? "non fornito"}
Popup: {_widget?.ExtrasStatus}
Visualizzatore: {_settings.VisualizerMode} | Playlist pinnate: {_settings.Playlists.Length}
PID richiesto: {state.AudioPid}
PID chiesto al catturatore: {_audio?.DesiredPid}
PID acquisito: {_audio?.CapturedPid}
FFT attiva: {_audio?.AnalysisEnabled}
Audio: {_audio?.Status}
Taskbar: {_widget?.PlacementStatus}
Rendering: {_widget?.RenderStatus}
Stato visivo: {_widget?.PlaybackRenderStatus}
Prestazioni: {_widget?.PerformanceStatus}
Media sospesi manualmente: {_media?.Suspended}
RAM residente: {memory:F1} MiB | privata: {privateMemory:F1} MiB
Handle: {self.HandleCount}
ID delle sessioni Windows (nessun titolo/brano):
{(state.ObservedIds.Length == 0 ? "(nessuna)" : state.ObservedIds)}
""";
    }

    private void ShutdownSafely()
    {
        Cleanup(); Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Cleanup(); base.OnExit(e);
    }

    private void Cleanup()
    {
        if (_shuttingDown) return;
        _shuttingDown = true;
        try { if (_tray != null) { _tray.Visible = false; _tray.Dispose(); } } catch { }
        try { _menu?.Dispose(); } catch { }
        try { _trayIcon?.Dispose(); _appIcon?.Dispose(); } catch { }
        try { _settingsWindow?.Close(); } catch { }
        try { _widget?.Dispose(); } catch { }
        try { _audio?.Dispose(); } catch { }
        try { _media?.Dispose(); } catch { }
    }
}

internal sealed class SettingsWindow : Window
{
    private readonly ComboBox _source, _route, _anchor, _visualizerMode;
    private readonly TextBox[] _pinTitles = new TextBox[4], _pinLinks = new TextBox[4];
    private readonly CheckBox[] _pinShuffle = new CheckBox[4];
    private readonly string[] _pinArt = new string[4];
    private readonly TextBox _offset, _width, _exactId;
    private readonly CheckBox _spectrum, _hideIdle, _hideFullscreen, _autoPosition, _centerBars, _showBaseline;
    private readonly Slider _sensitivity, _opacity, _coverSize, _barCount;
    private readonly TextBlock _gainLabel, _feedback;
    private readonly TextBox _diagnostics;
    private readonly DispatcherTimer _timer;
    private readonly Action<Settings> _apply;
    private readonly Func<string> _diagnostic;

    public SettingsWindow(Settings settings, Action<Settings> apply, Func<string> diagnostic)
    {
        _apply = apply; _diagnostic = diagnostic;
        Title = "MauveBar — Impostazioni";
        Width = 440; Height = 670; MinWidth = 370; MinHeight = 450;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Palette.Base; Foreground = Palette.Text; FontFamily = new FontFamily("Segoe UI");
        var root = new StackPanel { Margin = new Thickness(22) };
        var top = Palette.TextLine("MauveBar", 23); top.FontWeight = FontWeights.SemiBold; root.Children.Add(top);
        root.Children.Add(new TextBlock
        {
            Text = "Il tuo player, sulla barra delle applicazioni.",
            Foreground = Palette.Muted, FontSize = 12, Margin = new Thickness(0, 3, 0, 16)
        });
        Section(root, "Avvio automatico");
        var startup = StartupTask.Inspect();
        var startupEnabled = Check(root, "Avvia MauveBar all'accesso a Windows", startup.Enabled);
        var delayChoices = new[] { "Subito", "15 secondi", "30 secondi", "60 secondi", "120 secondi" };
        var startupDelay = Combo(root, "Ritardo dopo l'accesso", delayChoices,
            Array.IndexOf(StartupPolicy.Delays, StartupPolicy.NormalizeDelay(startup.Delay)));
        startupDelay.IsEnabled = startupEnabled.IsChecked == true;
        startupEnabled.Checked += (_, _) => startupDelay.IsEnabled = true;
        startupEnabled.Unchecked += (_, _) => startupDelay.IsEnabled = false;
        var startupFeedback = Palette.TextLine(StartupDescription(startup), 11, Palette.Muted);
        startupFeedback.TextWrapping = TextWrapping.Wrap;
        var startupSave = new Button { Content = "Salva avvio automatico", Padding = new Thickness(10, 5, 10, 5),
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 7, 0, 4) };
        startupSave.Click += (_, _) =>
        {
            try
            {
                StartupTask.Configure(startupEnabled.IsChecked == true,
                    StartupPolicy.Delays[Math.Max(0, startupDelay.SelectedIndex)]);
                startupFeedback.Text = StartupDescription(StartupTask.Inspect());
            }
            catch (Exception ex) { startupFeedback.Text = $"Avvio automatico non modificato: {ex.Message}"; }
        };
        root.Children.Add(startupSave);
        root.Children.Add(startupFeedback);
        Section(root, "Player");
        _source = Combo(root, "Sorgente musicale", new[] { "Spotifast", "Spotify", "Soloist / Spotifast Soloist" }, (int)settings.Source);
        _route = Combo(root, "Processo audio (solo con Spotifast)", new[] { "Automatico · preferisci Soloist se avviato", "Spotifast", "Soloist" }, (int)settings.Route);
        _exactId = Field(root, "ID esatto della sessione (opzionale; lascia vuoto per auto)", settings.ExactSessionId);
        _exactId.MaxLength = 512;
        _source.SelectionChanged += (_, _) =>
        {
            _route.IsEnabled = _source.SelectedIndex == (int)PlayerSource.Spotifast;
            _exactId.Text = "";
        };
        _route.IsEnabled = _source.SelectedIndex == (int)PlayerSource.Spotifast;
        Section(root, "Taskbar");
        _autoPosition = Check(root, "Fissa il widget a sinistra delle icone centrali", settings.AutoPosition);
        _anchor = Combo(root, "Lato (solo posizione manuale)", new[] { "Da destra", "Da sinistra" }, (int)settings.Anchor);
        var dimensions = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        dimensions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        dimensions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var left = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        var right = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
        dimensions.Children.Add(left); Grid.SetColumn(right, 1); dimensions.Children.Add(right);
        _offset = Field(left, "Margine manuale (px logici)", settings.Offset.ToString());
        _width = Field(right, "Larghezza (px logici)", settings.Width.ToString());
        root.Children.Add(dimensions);
        var opacityLabel = Palette.TextLine($"Opacità sfondo: {settings.SurfaceOpacity:P0}", 12, Palette.Muted);
        opacityLabel.Margin = new Thickness(0, 8, 0, 0);
        root.Children.Add(opacityLabel);
        _opacity = new Slider { Minimum = 0, Maximum = 1, Value = settings.SurfaceOpacity, TickFrequency = .05, IsSnapToTickEnabled = true, Margin = new Thickness(0, 3, 0, 6) };
        _opacity.ValueChanged += (_, _) => opacityLabel.Text = $"Opacità sfondo: {_opacity.Value:P0}";
        root.Children.Add(_opacity);
        var coverLabel = Palette.TextLine($"Diametro copertina: {settings.CoverSize} px logici", 12, Palette.Muted);
        coverLabel.Margin = new Thickness(0, 8, 0, 0);
        root.Children.Add(coverLabel);
        _coverSize = new Slider { Minimum = 22, Maximum = 38, Value = settings.CoverSize, TickFrequency = 1,
            IsSnapToTickEnabled = true, Margin = new Thickness(0, 3, 0, 6) };
        _coverSize.ValueChanged += (_, _) => coverLabel.Text = $"Diametro copertina: {_coverSize.Value:F0} px logici";
        root.Children.Add(_coverSize);
        _hideIdle = Check(root, "Nascondi se nessuna sorgente è disponibile", settings.HideWhenNoSource);
        _hideFullscreen = Check(root, "Sospendi il rendering quando un'app è a schermo intero", settings.HideInFullscreen);
        Section(root, "Visualizzatore");
        _spectrum = Check(root, "Visualizzatore audio", settings.Visualizer);
        _visualizerMode = Combo(root, "Stile visualizzatore", new[] { "Barre", "Spettro continuo", "Dot matrix", "Forma d’onda" }, (int)settings.VisualizerMode);
        var countLabel = Palette.TextLine($"Numero di barre: {settings.BarCount}", 12, Palette.Muted);
        countLabel.Margin = new Thickness(0, 8, 0, 0);
        root.Children.Add(countLabel);
        _barCount = new Slider { Minimum = 8, Maximum = 20, Value = settings.BarCount, TickFrequency = 1,
            IsSnapToTickEnabled = true, Margin = new Thickness(0, 3, 0, 6) };
        _barCount.ValueChanged += (_, _) => countLabel.Text = $"Numero di barre: {_barCount.Value:F0}";
        root.Children.Add(_barCount);
        _centerBars = Check(root, "Barre simmetriche dal centro", settings.CenterBars);
        _showBaseline = Check(root, "Mostra linea di base quando in silenzio", settings.ShowBaseline);
        _gainLabel = Palette.TextLine($"Sensibilità delle barre: {settings.Sensitivity:F1}×", 12, Palette.Muted);
        _gainLabel.Margin = new Thickness(0, 8, 0, 0); root.Children.Add(_gainLabel);
        _sensitivity = new Slider { Minimum = .5, Maximum = 2, Value = settings.Sensitivity, TickFrequency = .1, IsSnapToTickEnabled = true, Margin = new Thickness(0, 3, 0, 6) };
        _sensitivity.ValueChanged += (_, _) => _gainLabel.Text = $"Sensibilità delle barre: {_sensitivity.Value:F1}×";
        root.Children.Add(_sensitivity);
        Section(root, "Playlist pinnate");
        var hint = Palette.TextLine("Fino a quattro playlist Spotifast, nell’ordine qui sotto. Titolo e immagine sono locali; nessun login aggiuntivo.", 11, Palette.Muted);
        hint.TextWrapping = TextWrapping.Wrap; root.Children.Add(hint);
        for (int i=0;i<4;i++)
        {
            int index=i;
            var pin = i<settings.Playlists.Length ? settings.Playlists[i] : null;
            var expander = new Expander { Header = $"Playlist {i+1}",
                Foreground=Palette.Text, Margin=new Thickness(0,5,0,4), IsExpanded=false };
            var fields = new StackPanel { Margin=new Thickness(8,5,0,5) };
            _pinTitles[i]=Field(fields,"Titolo",pin?.Title ?? ""); _pinTitles[i].MaxLength=80;
            _pinLinks[i]=Field(fields,"Link Spotify o URI playlist",pin?.Uri ?? ""); _pinLinks[i].MaxLength=300;
            _pinShuffle[i]=Check(fields,"Riproduzione casuale",pin?.Shuffle ?? false);
            _pinArt[i]=pin?.Thumbnail ?? "";
            var buttons = new StackPanel { Orientation=Orientation.Horizontal, Margin=new Thickness(0,6,0,4) };
            var art = new Button { Content = "Scegli / cambia miniatura", Padding=new Thickness(8,4,8,4) };
            var clear=new Button { Content="Rimuovi", Padding=new Thickness(8,4,8,4), Margin=new Thickness(5,0,0,0) };
            art.Click += (_,_) =>
            {
                var dialog=new Microsoft.Win32.OpenFileDialog { Filter="Immagini|*.png;*.jpg;*.jpeg;*.bmp;*.webp", Multiselect=false };
                if (dialog.ShowDialog(this)!=true) return;
                try
                {
                    _pinArt[index]=ReadThumbnail(dialog.FileName);
                    art.Content="Scegli / cambia miniatura";
                    _feedback.Text="Miniatura pronta. Premi Applica.";
                }
                catch { _feedback.Text="Immagine non valida o non supportata (max 10 MB)."; }
            };
            clear.Click += (_,_) => { _pinArt[index]=""; art.Content="Scegli / cambia miniatura"; };
            buttons.Children.Add(art); buttons.Children.Add(clear); fields.Children.Add(buttons);
            var order=new StackPanel { Orientation=Orientation.Horizontal, Margin=new Thickness(0,0,0,4) };
            var up=new Button { Content="↑ Sposta", IsEnabled=i>0, Padding=new Thickness(8,4,8,4) };
            var down=new Button { Content="↓ Sposta", IsEnabled=i<3, Padding=new Thickness(8,4,8,4), Margin=new Thickness(5,0,0,0) };
            up.Click+=(_,_)=>SwapPins(index,index-1);
            down.Click+=(_,_)=>SwapPins(index,index+1);
            order.Children.Add(up); order.Children.Add(down); fields.Children.Add(order);
            var remove=new Button { Content="Svuota playlist", HorizontalAlignment=HorizontalAlignment.Left, Padding=new Thickness(8,4,8,4) };
            remove.Click += (_,_) => { _pinTitles[index].Text=""; _pinLinks[index].Text=""; _pinArt[index]=""; _pinShuffle[index].IsChecked=false; art.Content="Scegli / cambia miniatura"; };
            fields.Children.Add(remove); expander.Content=fields; root.Children.Add(expander);
        }
        var applyButton = new Button { Content = "Applica", Padding = new Thickness(14, 7, 14, 7), Background = Palette.Accent, Foreground = Palette.Base, BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 10, 0, 4) };
        applyButton.Click += (_, _) => ApplySettings(); root.Children.Add(applyButton);
        _feedback = Palette.TextLine("", 11, Palette.Accent); root.Children.Add(_feedback);
        Section(root, "Diagnostica locale");
        _diagnostics = new TextBox
        {
            IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, Height = 112,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Background = Palette.Surface,
            Foreground = Palette.Text, BorderThickness = new Thickness(0), Padding = new Thickness(8)
        };
        root.Children.Add(_diagnostics);
        var copy = new Button { Content = "Copia diagnostica", Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(10, 5, 10, 5), HorizontalAlignment = HorizontalAlignment.Left };
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(_diagnostic()); _feedback.Text = "Diagnostica copiata."; }
            catch { _feedback.Text = "Appunti non disponibili. Riprova."; }
        };
        root.Children.Add(copy);
        var scroll = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Content = scroll;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += (_, _) => RefreshDiagnostic();
        Closed += (_, _) => _timer.Stop();
        RefreshDiagnostic(); _timer.Start();
    }

    private void RefreshDiagnostic()
    {
        if (!_diagnostics.IsKeyboardFocusWithin)
        {
            try { _diagnostics.Text = _diagnostic(); } catch { _diagnostics.Text = "Diagnostica non disponibile."; }
        }
    }

    private void ApplySettings()
    {
        if (!int.TryParse(_offset.Text, out int offset) || offset < 0 || offset > 3000 ||
            !int.TryParse(_width.Text, out int width) || width < 240 || width > 560)
        {
            _feedback.Text = "Distanza 0–3000; larghezza 240–560.";
            return;
        }
        var pins = new System.Collections.Generic.List<PinnedPlaylist>();
        for (int i=0;i<4;i++)
        {
            if (string.IsNullOrWhiteSpace(_pinLinks[i].Text)) continue;
            var uri=PinnedPlaylist.PlaylistUri(_pinLinks[i].Text);
            if (uri == null) { _feedback.Text=$"Link playlist {i+1} non valido."; return; }
            pins.Add(new PinnedPlaylist(_pinTitles[i].Text,uri,_pinArt[i],_pinShuffle[i].IsChecked==true));
        }
        try
        {
            _apply(new Settings
            {
                Source = (PlayerSource)_source.SelectedIndex, Route = (AudioRoute)_route.SelectedIndex, ExactSessionId = _exactId.Text,
                Anchor = (BarAnchor)_anchor.SelectedIndex, Offset = offset, Width = width,
                AutoPosition = _autoPosition.IsChecked == true, SurfaceOpacity = _opacity.Value,
                Visualizer = _spectrum.IsChecked == true, VisualizerMode=(VisualizerStyle)_visualizerMode.SelectedIndex, Playlists=pins.ToArray(), HideWhenNoSource = _hideIdle.IsChecked == true,
                HideInFullscreen = _hideFullscreen.IsChecked == true, Sensitivity = _sensitivity.Value,
                CoverSize = (int)Math.Round(_coverSize.Value), BarCount = (int)Math.Round(_barCount.Value),
                CenterBars = _centerBars.IsChecked == true, ShowBaseline = _showBaseline.IsChecked == true
            });
            _feedback.Text = "Impostazioni applicate.";
        }
        catch (Exception ex) { _feedback.Text = $"Impossibile salvare: {ex.Message}"; }
    }

    private void SwapPins(int a,int b)
    {
        if(a<0||b<0||a>=4||b>=4)return;
        (_pinTitles[a].Text,_pinTitles[b].Text)=(_pinTitles[b].Text,_pinTitles[a].Text);
        (_pinLinks[a].Text,_pinLinks[b].Text)=(_pinLinks[b].Text,_pinLinks[a].Text);
        (_pinShuffle[a].IsChecked,_pinShuffle[b].IsChecked)=(_pinShuffle[b].IsChecked,_pinShuffle[a].IsChecked);
        (_pinArt[a],_pinArt[b])=(_pinArt[b],_pinArt[a]);
        _feedback.Text="Ordine aggiornato. Premi Applica.";
    }

    private static string ReadThumbnail(string path)
    {
        if (new System.IO.FileInfo(path).Length > 10*1024*1024) throw new InvalidOperationException();
        using var file = System.IO.File.OpenRead(path);
        var image = new System.Windows.Media.Imaging.BitmapImage();
        image.BeginInit(); image.CacheOption=System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        image.DecodePixelWidth=96; image.StreamSource=file; image.EndInit(); image.Freeze();
        if (image.PixelHeight > 384 || image.PixelWidth > 96) throw new InvalidOperationException();
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
        using var output=new System.IO.MemoryStream(); encoder.Save(output);
        if (output.Length>49152) throw new InvalidOperationException();
        return Convert.ToBase64String(output.ToArray());
    }

    private static string StartupDescription(StartupTask.Status status)
    {
        if (status.Error != null) return "Non disponibile: " + status.Error;
        if (!status.Exists || !status.Enabled) return "Disattivato.";
        if (!status.CurrentCopy) return "Attivo per un'altra copia di MauveBar. Salva per usare questa.";
        return status.Delay == 0 ? "Attivo all'accesso." : $"Attivo, ritardo {status.Delay} s.";
    }

    private static void Section(Panel panel, string title)
    {
        var t = Palette.TextLine(title, 14, Palette.Accent);
        t.FontWeight = FontWeights.SemiBold; t.Margin = new Thickness(0, 12, 0, 4); panel.Children.Add(t);
    }

    private static ComboBox Combo(Panel panel, string label, string[] items, int selected)
    {
        panel.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = Palette.Muted, Margin = new Thickness(0, 5, 0, 3), TextWrapping = TextWrapping.Wrap });
        var combo = new ComboBox { ItemsSource = items, SelectedIndex = selected, MinHeight = 28, Padding = new Thickness(5, 2, 5, 2) };
        panel.Children.Add(combo); return combo;
    }

    private static TextBox Field(Panel panel, string label, string initial)
    {
        panel.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = Palette.Muted, TextWrapping = TextWrapping.Wrap });
        var box = new TextBox { Text = initial, MinHeight = 28, Margin = new Thickness(0, 3, 0, 4), Padding = new Thickness(4) };
        panel.Children.Add(box); return box;
    }

    private static CheckBox Check(Panel panel, string label, bool initial)
    {
        var box = new CheckBox { Content = label, IsChecked = initial, Foreground = Palette.Text, Margin = new Thickness(0, 7, 0, 0) };
        panel.Children.Add(box); return box;
    }
}
