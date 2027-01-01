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
        if (args.Length == 1 && args[0] == "--check-settings-ui")
        {
            try
            {
                var smokeApp = new Application();
                var window = new SettingsWindow(new Settings().Normalize(), _ => { }, () => "UI smoke test");
                window.CheckLayout();
                LayerText.Check();
                window.Close();
                smokeApp.Shutdown();
                return 0;
            }
            catch (Exception ex)
            {
                try { System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(),"MauveBar-settings-smoke-error.txt"),ex.ToString()); } catch { }
                Console.Error.WriteLine(ex); return 1;
            }
        }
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
MauveBar 0.9.3 · Windows {Environment.OSVersion.Version}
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

