using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace MauveBar;

internal sealed class SettingsWindow : Window
{
    private readonly Action<Settings> _apply;
    private readonly Func<string> _diagnostic;
    private readonly CancellationTokenSource _closing = new();
    private readonly ComboBox _source, _route, _anchor, _mode, _playlistTitles, _trackTitles, _accent, _layoutMode;
    private readonly TextBox _offset, _width, _exactId, _diagnostics;
    private readonly CheckBox _spectrum, _hideIdle, _hideFullscreen, _autoPosition, _centerBars, _showBaseline, _sairaFont, _sourceBadge, _wheelVolume, _showFavorite;
    private readonly Slider _sensitivity, _opacity, _popupOpacity, _coverSize, _barCount, _vizWidth, _vizHeight;
    private readonly TextBlock _feedback, _countLabel;
    private readonly StackPanel _columnsOptions, _alignOptions, _vizOptions;
    private readonly Border _styleCard;
    private readonly VizPreview _preview;
    private readonly TextBlock _styleDescription;
    private readonly TextBox[] _pinTitles = new TextBox[4], _pinLinks = new TextBox[4];
    private readonly CheckBox[] _pinShuffle = new CheckBox[4];
    private readonly Image[] _pinImages = new Image[4];
    private readonly TextBlock[] _pinStatus = new TextBlock[4];
    private readonly Button[] _pinFetch = new Button[4];
    private readonly string[] _pinArt = new string[4];
    private readonly int[] _pinRevision = new int[4];
    private readonly DispatcherTimer _timer, _previewTimer;
    private bool _windowShown;
    private readonly Grid _host = new();
    private readonly FrameworkElement[] _pages = new FrameworkElement[4];
    private readonly Button[] _nav = new Button[4];
    private int _selectedPage = -1;
    private static readonly Brush CardColor = MakeBrush("#28283B"), Outline = MakeBrush("#38394F");
    private static readonly string[] Styles = { "Barre", "Spettro continuo", "Dot matrix", "Forma d’onda", "Spettro speculare", "Segmenti LED", "Impulso", "Livello" };
    private static readonly string[] Descriptions = {
        "Frequenze in colonne arrotondate.", "Profilo continuo delle frequenze, con maggiore dettaglio.",
        "Frequenze rappresentate da punti.", "Oscillazione reale del segnale audio, con guadagno adattivo.",
        "Spettro riflesso su entrambi i lati dell’asse.", "Colonne di piccoli segmenti luminosi.",
        "Andamento dell’energia audio nel tempo.", "Indicatore compatto dell’intensità del segnale."
    };

    public SettingsWindow(Settings settings, Action<Settings> apply, Func<string> diagnostic)
    {
        _apply=apply; _diagnostic=diagnostic;
        Title="MauveBar — Impostazioni";
        var area=SystemParameters.WorkArea;
        MinWidth=Math.Min(810,area.Width);MinHeight=Math.Min(520,area.Height);
        var size=ReadWindowSize();
        Width=Math.Clamp(size.width??1120,MinWidth,Math.Max(MinWidth,area.Width-24));
        Height=Math.Clamp(size.height??810,MinHeight,Math.Max(MinHeight,area.Height-24));
        WindowStartupLocation=WindowStartupLocation.CenterScreen; Background=Palette.Base; Foreground=Palette.Text;
        FontFamily=new FontFamily("Segoe UI"); FontSize=13;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source=new Uri("/MauveBar;component/SettingsTheme.xaml",UriKind.RelativeOrAbsolute) });
        var root=new Grid { Margin=new Thickness(25,20,25,18) };
        root.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height=new GridLength(1,GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
        var header=new DockPanel { Margin=new Thickness(0,0,0,18) };
        var version=Label("0.9.3",12,Palette.Muted); DockPanel.SetDock(version,Dock.Right); header.Children.Add(version);
        var title=Label("MauveBar",26); title.FontWeight=FontWeights.SemiBold; header.Children.Add(title);
        root.Children.Add(header);
        var nav=new System.Windows.Controls.Primitives.UniformGrid { Rows=1, Columns=4, Margin=new Thickness(0,0,0,18) };
        string[] tabs={"Widget","Visualizzatore","Playlist","Sistema"};
        for(int i=0;i<4;i++){int index=i; _nav[i]=Button(tabs[i],()=>SelectPage(index),new Thickness(0,0,8,0)); nav.Children.Add(_nav[i]); }
        Grid.SetRow(nav,1); root.Children.Add(nav);
        Grid.SetRow(_host,2); root.Children.Add(_host);
        var footer=new DockPanel { Margin=new Thickness(0,14,0,0), LastChildFill=true };
        var save=Button("Applica modifiche",ApplySettings); save.Background=Palette.Accent; save.Foreground=Palette.Base;
        save.MinWidth=152; DockPanel.SetDock(save,Dock.Right); footer.Children.Add(save);
        _feedback=Label("",12,Palette.Accent); _feedback.VerticalAlignment=VerticalAlignment.Center; footer.Children.Add(_feedback);
        Grid.SetRow(footer,3); root.Children.Add(footer);

        // Widget
        var (widget,wl,wr)=Page();
        var player=Card(wl,"Player");
        _source=Combo(player,"Sorgente musicale",new[]{"Spotifast","Spotify","Soloist / Spotifast Soloist"},(int)settings.Source);
        _route=Combo(player,"Processo audio",new[]{"Automatico · preferisci Soloist","Spotifast","Soloist"},(int)settings.Route);
        _exactId=Field(player,"ID sessione (opzionale)",settings.ExactSessionId); _exactId.MaxLength=512;
        _source.SelectionChanged+=(_,_)=>{_route.IsEnabled=_source.SelectedIndex==(int)PlayerSource.Spotifast; _exactId.Text="";};
        _route.IsEnabled=_source.SelectedIndex==(int)PlayerSource.Spotifast;
        var appearance=Card(wl,"Aspetto");
        _opacity=Range(appearance,"Sfondo del widget",0,1,.05,settings.SurfaceOpacity,v=>v.ToString("P0"));
        _popupOpacity=Range(appearance,"Opacità degli overlay",.75,1,.01,settings.OverlayOpacity,v=>v.ToString("P0"));
        _coverSize=Range(appearance,"Diametro copertina",22,38,1,settings.CoverSize,v=>$"{v:F0} px");
        _accent=Combo(appearance,"Colore di accento",new[]{"Mauve · lavanda","Dalla copertina","Neutro"},(int)settings.Accent);
        _sairaFont=Check(appearance,"Font Saira per widget e overlay",settings.SairaFont);
        _trackTitles=Combo(appearance,"Titoli lunghi dei brani",new[]{"Avanti e indietro","Scorrimento continuo","Fermi con puntini"},(int)settings.TrackTitles);
        _sourceBadge=Check(appearance,"Mostra sigla del player",settings.SourceBadge);
        _showFavorite=Check(appearance,"Cuore nel popup copertina (Spotifast compatibile)",settings.ShowFavorite);
        var location=Card(wr,"Posizione");
        _autoPosition=Check(location,"Aggancia a sinistra delle icone centrali",settings.AutoPosition);
        _anchor=Combo(location,"Lato (posizione manuale)",new[]{"Da destra","Da sinistra"},(int)settings.Anchor);
        _offset=Field(location,"Margine manuale · px",settings.Offset.ToString());
        _layoutMode=Combo(location,"Dimensioni",new[]{"Larghezza fissa","Adatta al titolo","Compatta"},(int)settings.LayoutMode);
        _width=Field(location,"Larghezza fissa o massima · px",settings.Width.ToString());
        void UpdateAnchor(){_anchor.IsEnabled=_offset.IsEnabled=_autoPosition.IsChecked!=true;}
        _autoPosition.Checked+=(_,_)=>UpdateAnchor(); _autoPosition.Unchecked+=(_,_)=>UpdateAnchor(); UpdateAnchor();
        var behavior=Card(wr,"Comportamento");
        _hideIdle=Check(behavior,"Nascondi senza sorgente musicale",settings.HideWhenNoSource);
        _hideFullscreen=Check(behavior,"Sospendi rendering a schermo intero",settings.HideInFullscreen);
        _wheelVolume=Check(behavior,"Rotellina sul visualizzatore · volume",settings.WheelVolume);
        behavior.Children.Add(Label("La rotellina è opzionale: richiede un controllo volume disponibile nel popup.",12,Palette.Muted));
        _pages[0]=widget;

        // Visualizzatore
        var (viz,vl,vr)=Page();
        var enable=Card(vl,"Visualizzatore");
        _spectrum=Check(enable,"Visualizzatore audio attivo",settings.Visualizer);
        _styleCard=CardBorder(vl,out var style,"Stile");
        _mode=Combo(style,"Tipo di visualizzazione",Styles,(int)settings.VisualizerMode);
        Caption(style,"Anteprima animata · simulazione");
        _preview=new VizPreview { Height=108, Margin=new Thickness(0,12,0,5) };
        style.Children.Add(new Border { Background=Palette.Base, CornerRadius=new CornerRadius(8), Child=_preview });
        _styleDescription=Label("",12,Palette.Muted); _styleDescription.Margin=new Thickness(0,7,0,0); style.Children.Add(_styleDescription);
        _vizOptions=Card(vr,"Dimensioni e risposta");
        _vizWidth=Range(_vizOptions,"Larghezza",90,160,1,settings.VisualizerWidth,v=>$"{v:F0} px");
        _vizHeight=Range(_vizOptions,"Altezza",16,36,1,settings.VisualizerHeight,v=>$"{v:F0} px");
        _sensitivity=Range(_vizOptions,"Sensibilità",.5,2,.1,settings.Sensitivity,v=>$"{v:F1}×");
        _showBaseline=Check(_vizOptions,"Linea di base durante il silenzio",settings.ShowBaseline);
        _columnsOptions=new StackPanel(); _vizOptions.Children.Add(_columnsOptions);
        _barCount=Range(_columnsOptions,"Numero colonne",8,20,1,settings.BarCount,v=>$"{v:F0}",out _countLabel);
        _alignOptions=new StackPanel(); _vizOptions.Children.Add(_alignOptions);
        _centerBars=Check(_alignOptions,"Simmetria verticale dal centro",settings.CenterBars);
        _mode.SelectionChanged+=(_,_)=>{
            UpdateViz();
            if(SystemParameters.ClientAreaAnimation)_preview.BeginAnimation(OpacityProperty,new DoubleAnimation(.35,1,TimeSpan.FromMilliseconds(180)){FillBehavior=FillBehavior.Stop});
        };
        _spectrum.Checked+=(_,_)=>UpdateViz(); _spectrum.Unchecked+=(_,_)=>UpdateViz();
        _barCount.ValueChanged+=(_,_)=>UpdateViz(); _centerBars.Checked+=(_,_)=>UpdateViz(); _centerBars.Unchecked+=(_,_)=>UpdateViz();
        _vizHeight.ValueChanged+=(_,_)=>UpdateViz(); _vizWidth.ValueChanged+=(_,_)=>UpdateViz();
        UpdateViz(); _pages[1]=viz;

        // Four playlist slots, always preserved when switching tabs.
        var (playlist,pl,pr)=Page();
        var motion=Card(pl,"Titoli nel popup");motion.MinHeight=110;
        _playlistTitles=Combo(motion,"Titoli lunghi",new[]{"Avanti e indietro","Scorrimento continuo","Fermi con puntini"},(int)settings.PlaylistTitles);
        var pinHelp=Card(pr,"Playlist pinnate");pinHelp.MinHeight=110;
        pinHelp.Children.Add(Label("Recupera da Spotify aggiorna titolo e miniatura pubblici. Puoi poi rinominare la playlist o scegliere un file. Fino a quattro playlist.",12,Palette.Muted));
        for(int i=0;i<4;i++) BuildPin(i,i%2==0?pl:pr,i<settings.Playlists.Length?settings.Playlists[i]:null);
        _pages[2]=playlist;

        // System
        var (system,sl,sr)=Page();
        var startupCard=Card(sl,"Avvio automatico");
        var startup=StartupTask.Inspect();
        var enabled=Check(startupCard,"Avvia all’accesso a Windows",startup.Enabled);
        var delay=Combo(startupCard,"Ritardo",new[]{"Subito","15 secondi","30 secondi","60 secondi","120 secondi"},Array.IndexOf(StartupPolicy.Delays,StartupPolicy.NormalizeDelay(startup.Delay)));
        delay.IsEnabled=enabled.IsChecked==true; enabled.Checked+=(_,_)=>delay.IsEnabled=true; enabled.Unchecked+=(_,_)=>delay.IsEnabled=false;
        var startupText=Label(StartupDescription(startup),12,Palette.Muted);
        startupCard.Children.Add(Button("Salva avvio automatico",()=>{
            try { StartupTask.Configure(enabled.IsChecked==true,StartupPolicy.Delays[Math.Max(0,delay.SelectedIndex)]); startupText.Text=StartupDescription(StartupTask.Inspect()); }
            catch(Exception ex){startupText.Text=$"Avvio automatico non modificato: {ex.Message}";}
        },new Thickness(0,12,0,7))); startupCard.Children.Add(startupText);
        var updates=Card(sl,"Aggiornamenti");
        var updateVersion=Label("Versione installata · "+UpdateService.Current,12,Palette.Muted);
        updates.Children.Add(updateVersion);
        var updateText=Label("Verifica manualmente le nuove release su GitHub.",12,Palette.Muted);
        var updateCheck=new Button{Content="Verifica aggiornamenti",Margin=new Thickness(0,10,0,8)};
        var updateOpen=new Button{Content="Apri la release",Visibility=Visibility.Collapsed,Margin=new Thickness(0,8,0,0)};
        Version? available=null;
        updateCheck.Click+=async (_,_)=>{
            updateCheck.IsEnabled=false; updateOpen.Visibility=Visibility.Collapsed; updateText.Text="Verifica in corso…";
            try {
                available=await UpdateService.CheckAsync(_closing.Token);
                if(_closing.IsCancellationRequested)return;
                bool newer=available.CompareTo(UpdateService.Current)>0;
                updateText.Text=newer?$"Disponibile la versione {available}.":"MauveBar è aggiornato.";
                updateOpen.Visibility=newer?Visibility.Visible:Visibility.Collapsed;
            }
            catch(Exception ex){if(!_closing.IsCancellationRequested)updateText.Text=ex is System.Net.Http.HttpRequestException h&&h.StatusCode.HasValue?$"Verifica non riuscita (HTTP {(int)h.StatusCode.Value}).":"Verifica non riuscita. Riprova più tardi.";}
            finally{if(!_closing.IsCancellationRequested)updateCheck.IsEnabled=true;}
        };
        updateOpen.Click+=(_,_)=>{
            if(available==null)return;
            try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(UpdatePolicy.ReleaseUrl(available)){UseShellExecute=true});}
            catch{updateText.Text="Impossibile aprire il browser.";}
        };
        updates.Children.Add(updateCheck);updates.Children.Add(updateText);updates.Children.Add(updateOpen);
        var about=Card(sl,"Informazioni");
        about.Children.Add(Label("MauveBar · Nekrux",14));
        about.Children.Add(Button("Apri repository GitHub",()=>{
            try {System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://github.com/Nekrux/MauveBar"){UseShellExecute=true});}
            catch {_feedback.Text="Impossibile aprire il browser.";}
        },new Thickness(0,10,0,0)));
        var diagnostics=Card(sr,"Diagnostica locale");
        _diagnostics=new TextBox { IsReadOnly=true, AcceptsReturn=true, TextWrapping=TextWrapping.Wrap, Height=330, VerticalScrollBarVisibility=ScrollBarVisibility.Auto, FontSize=12 };
        diagnostics.Children.Add(_diagnostics);
        diagnostics.Children.Add(Button("Copia diagnostica",()=>{
            try {Clipboard.SetText(_diagnostic()); _feedback.Text="Diagnostica copiata.";} catch {_feedback.Text="Appunti non disponibili. Riprova.";}
        },new Thickness(0,10,0,0)));
        _pages[3]=system;
        _timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromSeconds(2)};
        _timer.Tick+=(_,_)=>RefreshDiagnostic();
        _previewTimer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(40)};
        _previewTimer.Tick+=(_,_)=>{
            if(IsVisible&&_selectedPage==1&&_spectrum.IsChecked==true&&SystemParameters.ClientAreaAnimation)
            { _preview.Phase=(Environment.TickCount64%20000)/1000d;_preview.InvalidateVisual(); }
        };
        for(int i=0;i<4;i++) _host.Children.Add(_pages[i]);
        Content=root;
        Loaded+=(_,_)=>_windowShown=true;
        Closing+=(_,_)=>{if(_windowShown)SaveWindowSize();};
        Closed+=(_,_)=>{_timer.Stop();_previewTimer.Stop();_closing.Cancel();};
        SelectPage(0);
    }

    internal void CheckLayout()
    {
        if (Content is not FrameworkElement root) throw new InvalidOperationException();
        for (int i=0;i<4;i++)
        {
            SelectPage(i);
            root.Measure(new Size(950,670));
            root.Arrange(new Rect(0,0,950,670));
            root.UpdateLayout();
        }
    }

    private void SelectPage(int selected)
    {
        if(_selectedPage==selected)return;
        int previous=_selectedPage;_selectedPage=selected;
        for(int i=0;i<4;i++)
        {
            _pages[i].Visibility=i==selected?Visibility.Visible:Visibility.Collapsed;
            _nav[i].Background=i==selected?Palette.Accent:Palette.Surface;
            _nav[i].Foreground=i==selected?Palette.Base:Palette.Text;
        }
        var target=_pages[selected]; var duration=TimeSpan.FromMilliseconds(220);
        var transform=new TranslateTransform(); target.RenderTransform=transform;
        var ease=new CubicEase{EasingMode=EasingMode.EaseOut};
        if(SystemParameters.ClientAreaAnimation&&previous>=0)
        {
            target.BeginAnimation(OpacityProperty,new DoubleAnimation(.32,1,duration){FillBehavior=FillBehavior.Stop,EasingFunction=ease});
            transform.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(selected>previous?16:-16,0,duration){FillBehavior=FillBehavior.Stop,EasingFunction=ease});
        }
        _timer.Stop(); if(selected==3){RefreshDiagnostic(); _timer.Start();}
        _previewTimer.Stop(); if(selected==1&&SystemParameters.ClientAreaAnimation)_previewTimer.Start();
    }

    private void UpdateViz()
    {
        var mode=(VisualizerStyle)Math.Max(0,_mode.SelectedIndex);
        _styleCard.IsEnabled=_vizOptions.IsEnabled=_spectrum.IsChecked==true;
        _columnsOptions.Visibility=VisualizerPolicy.HasColumns(mode)?Visibility.Visible:Visibility.Collapsed;
        _alignOptions.Visibility=VisualizerPolicy.HasAlignment(mode)?Visibility.Visible:Visibility.Collapsed;
        _countLabel.Text=CountName(mode)+$" · {_barCount.Value:F0}";
        _styleDescription.Text=Descriptions[(int)mode];
        _preview.Mode=mode; _preview.Count=(int)_barCount.Value; _preview.Centered=_centerBars.IsChecked==true;
        _preview.WidthRatio=(_vizWidth.Value-90)/70; _preview.HeightRatio=(_vizHeight.Value-16)/20; _preview.InvalidateVisual();
    }
    private static string CountName(VisualizerStyle mode)=>mode==VisualizerStyle.Bars?"Numero barre":"Numero colonne";

    private void BuildPin(int i,Panel panel,PinnedPlaylist? pin)
    {
        var card=Card(panel,$"Playlist {i+1}");
        var row=new DockPanel { Margin=new Thickness(0,0,0,6) };
        _pinImages[i]=new Image { Width=56,Height=56,Stretch=Stretch.Uniform };
        var art=new Border { Width=56,Height=56,CornerRadius=new CornerRadius(7), Background=Palette.Dim, Child=_pinImages[i], ClipToBounds=true,Margin=new Thickness(0,0,12,0) };
        DockPanel.SetDock(art,Dock.Left); row.Children.Add(art);
        var text=new StackPanel(); row.Children.Add(text);
        _pinTitles[i]=Field(text,"Titolo",pin?.Title??""); _pinTitles[i].MaxLength=160;
        card.Children.Add(row);
        _pinLinks[i]=Field(card,"Link Spotify o URI playlist",pin?.Uri??""); _pinLinks[i].MaxLength=300;
        _pinArt[i]=pin?.Thumbnail??""; UpdatePinImage(i);
        _pinLinks[i].TextChanged+=(_,_)=>{_pinRevision[i]++;};
        _pinShuffle[i]=Check(card,"Riproduzione casuale",pin?.Shuffle??false);
        var actions=new WrapPanel { Margin=new Thickness(0,10,0,0) };
        _pinFetch[i]=Button("Recupera da Spotify",()=>FetchPin(i),new Thickness(0,0,6,6));
        actions.Children.Add(_pinFetch[i]);
        actions.Children.Add(Button("Scegli file",()=>ChoosePin(i),new Thickness(0,0,6,6)));
        actions.Children.Add(Button("Rimuovi immagine",()=>{_pinRevision[i]++; _pinArt[i]="";UpdatePinImage(i);},new Thickness(0,0,6,6)));
        card.Children.Add(actions);
        var order=new WrapPanel();
        order.Children.Add(Button("↑",()=>SwapPins(i,i-1),new Thickness(0,0,6,0),i>0));
        order.Children.Add(Button("↓",()=>SwapPins(i,i+1),new Thickness(0,0,6,0),i<3));
        order.Children.Add(Button("Svuota",()=>{_pinRevision[i]++;_pinTitles[i].Text=_pinLinks[i].Text=_pinArt[i]=""; _pinShuffle[i].IsChecked=false;UpdatePinImage(i); _pinStatus[i].Text="";}));
        card.Children.Add(order);
        _pinStatus[i]=Label("",11,Palette.Muted); _pinStatus[i].Margin=new Thickness(0,6,0,0); card.Children.Add(_pinStatus[i]);
    }

    private async void FetchPin(int i)
    {
        if(PinnedPlaylist.PlaylistUri(_pinLinks[i].Text)==null){_pinStatus[i].Text="Inserisci un link playlist valido.";return;}
        string link=_pinLinks[i].Text, title=_pinTitles[i].Text; int revision=++_pinRevision[i];
        _pinFetch[i].IsEnabled=false; _pinStatus[i].Text="Recupero in corso…";
        try
        {
            var result=await PlaylistCoverService.FetchAsync(link,_closing.Token);
            if(_closing.IsCancellationRequested || revision!=_pinRevision[i])return;
            if(_pinTitles[i].Text==title && result.Title.Length>0) _pinTitles[i].Text=result.Title;
            if(result.Art!=null){_pinArt[i]=result.Art;UpdatePinImage(i);_pinStatus[i].Text=result.Status+" Premi Applica.";}
            else _pinStatus[i].Text=result.Status;
        }
        catch(Exception ex){if(!_closing.IsCancellationRequested&&revision==_pinRevision[i]) _pinStatus[i].Text=ex is OperationCanceledException?"Tempo esaurito. Riprova o scegli un file.":"Miniatura non disponibile. Controlla il link o scegli un file.";}
        finally{if(!_closing.IsCancellationRequested){_pinFetch[i].IsEnabled=true;if(revision!=_pinRevision[i])_pinStatus[i].Text="";}}
    }

    private void ChoosePin(int i)
    {
        var dialog=new Microsoft.Win32.OpenFileDialog{Filter="Immagini|*.png;*.jpg;*.jpeg;*.bmp;*.webp",Multiselect=false};
        if(dialog.ShowDialog(this)!=true)return;
        try{
            if(new FileInfo(dialog.FileName).Length>10*1024*1024)throw new InvalidOperationException();
            using var file=File.OpenRead(dialog.FileName);
            _pinArt[i]=PlaylistCoverService.EncodeThumbnail(file);_pinRevision[i]++;UpdatePinImage(i);_pinStatus[i].Text="Miniatura pronta. Premi Applica.";
        }catch{_pinStatus[i].Text="Immagine non valida o non supportata (max 10 MB).";}
    }
    private void UpdatePinImage(int i)
    {
        try{
            if(string.IsNullOrEmpty(_pinArt[i])){_pinImages[i].Source=null;return;}
            using var stream=new MemoryStream(Convert.FromBase64String(_pinArt[i]));
            var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=stream;image.EndInit();image.Freeze();
            _pinImages[i].Source=image;
        }catch{_pinImages[i].Source=null;}
    }
    private void SwapPins(int a,int b)
    {
        if(a<0||b<0||a>=4||b>=4)return;
        _pinRevision[a]++;_pinRevision[b]++;
        (_pinTitles[a].Text,_pinTitles[b].Text)=(_pinTitles[b].Text,_pinTitles[a].Text);
        (_pinLinks[a].Text,_pinLinks[b].Text)=(_pinLinks[b].Text,_pinLinks[a].Text);
        (_pinShuffle[a].IsChecked,_pinShuffle[b].IsChecked)=(_pinShuffle[b].IsChecked,_pinShuffle[a].IsChecked);
        (_pinArt[a],_pinArt[b])=(_pinArt[b],_pinArt[a]);UpdatePinImage(a);UpdatePinImage(b);
        _pinStatus[a].Text=_pinStatus[b].Text=""; _feedback.Text="Ordine aggiornato. Premi Applica.";
    }
    private void RefreshDiagnostic()
    {
        if(!_diagnostics.IsKeyboardFocusWithin){try{_diagnostics.Text=_diagnostic();}catch{_diagnostics.Text="Diagnostica non disponibile.";}}
    }
    private void ApplySettings()
    {
        if(!int.TryParse(_offset.Text,out int offset)||offset<0||offset>3000||!int.TryParse(_width.Text,out int width)||width<240||width>560)
        {_feedback.Text="Margine 0–3000; larghezza 240–560.";SelectPage(0);return;}
        var pins=new List<PinnedPlaylist>();
        for(int i=0;i<4;i++){
            if(string.IsNullOrWhiteSpace(_pinLinks[i].Text))continue;
            var uri=PinnedPlaylist.PlaylistUri(_pinLinks[i].Text);
            if(uri==null){_feedback.Text=$"Link playlist {i+1} non valido.";SelectPage(2);return;}
            pins.Add(new PinnedPlaylist(_pinTitles[i].Text,uri,_pinArt[i],_pinShuffle[i].IsChecked==true));
        }
        try{
            _apply(new Settings{
                Source=(PlayerSource)_source.SelectedIndex, Route=(AudioRoute)_route.SelectedIndex, ExactSessionId=_exactId.Text,
                Anchor=(BarAnchor)_anchor.SelectedIndex, Offset=offset, Width=width, AutoPosition=_autoPosition.IsChecked==true,
                SurfaceOpacity=_opacity.Value, OverlayOpacity=_popupOpacity.Value, CoverSize=(int)_coverSize.Value,
                Accent=(AccentMode)_accent.SelectedIndex, LayoutMode=(WidgetLayoutMode)_layoutMode.SelectedIndex,
                SairaFont=_sairaFont.IsChecked==true,SourceBadge=_sourceBadge.IsChecked==true,WheelVolume=_wheelVolume.IsChecked==true,ShowFavorite=_showFavorite.IsChecked==true,
                TrackTitles=(PlaylistTitleMotion)_trackTitles.SelectedIndex,
                Visualizer=_spectrum.IsChecked==true, VisualizerMode=(VisualizerStyle)_mode.SelectedIndex, PlaylistTitles=(PlaylistTitleMotion)_playlistTitles.SelectedIndex, Playlists=pins.ToArray(),
                HideWhenNoSource=_hideIdle.IsChecked==true,HideInFullscreen=_hideFullscreen.IsChecked==true,
                Sensitivity=_sensitivity.Value,BarCount=(int)_barCount.Value,CenterBars=_centerBars.IsChecked==true,
                ShowBaseline=_showBaseline.IsChecked==true,VisualizerWidth=(int)_vizWidth.Value,VisualizerHeight=(int)_vizHeight.Value
            });
            _feedback.Text="Impostazioni applicate.";
            if(SystemParameters.ClientAreaAnimation)_feedback.BeginAnimation(OpacityProperty,new DoubleAnimation(.25,1,TimeSpan.FromMilliseconds(200)){FillBehavior=FillBehavior.Stop});
        }catch(Exception ex){_feedback.Text=$"Impossibile salvare: {ex.Message}";}
    }
    private static string WindowSizePath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MauveBar","window-size.json");
    private static (double? width,double? height) ReadWindowSize()
    {
        try
        {
            var a=System.Text.Json.JsonSerializer.Deserialize<double[]>(File.ReadAllText(WindowSizePath));
            if(a is {Length:2}&&double.IsFinite(a[0])&&double.IsFinite(a[1])&&a[0]>0&&a[1]>0)return(a[0],a[1]);
        }
        catch{}
        return(null,null);
    }
    private void SaveWindowSize()
    {
        try
        {
            var r=RestoreBounds;
            double w=r.IsEmpty?Width:r.Width,h=r.IsEmpty?Height:r.Height;
            if(!(w>0&&h>0&&double.IsFinite(w)&&double.IsFinite(h)))return;
            Directory.CreateDirectory(Path.GetDirectoryName(WindowSizePath)!);
            File.WriteAllText(WindowSizePath,System.Text.Json.JsonSerializer.Serialize(new[]{w,h}));
        }
        catch{}
    }
    private static string StartupDescription(StartupTask.Status status)
    {
        if(status.Error!=null)return "Non disponibile: "+status.Error;
        if(!status.Exists||!status.Enabled)return "Disattivato.";
        if(!status.CurrentCopy)return "Attivo per un’altra copia. Salva per usare questa.";
        return status.Delay==0?"Attivo all’accesso.":$"Attivo, ritardo {status.Delay} s.";
    }
    private static (ScrollViewer,StackPanel,StackPanel) Page()
    {
        var grid=new Grid();grid.ColumnDefinitions.Add(new ColumnDefinition());grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(14)});grid.ColumnDefinitions.Add(new ColumnDefinition());
        var left=new StackPanel();var right=new StackPanel();Grid.SetColumn(right,2);grid.Children.Add(left);grid.Children.Add(right);
        return (new ScrollViewer{Content=grid,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled},left,right);
    }
    private static Border CardBorder(Panel panel,out StackPanel inner,string title)
    {
        inner=new StackPanel();var head=Label(title,16);head.FontWeight=FontWeights.SemiBold;head.Margin=new Thickness(0,0,0,13);inner.Children.Add(head);
        var border=new Border{Child=inner,Background=CardColor,BorderBrush=Outline,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12),Padding=new Thickness(17),Margin=new Thickness(0,0,0,12)};
        panel.Children.Add(border);return border;
    }
    private static StackPanel Card(Panel parent,string title){CardBorder(parent,out var inner,title);return inner;}
    private static TextBlock Label(string text,double size,Brush? color=null)=>new(){Text=text,FontSize=size,Foreground=color??Palette.Text,TextWrapping=TextWrapping.Wrap};
    private static TextBlock Hint(string text){var t=Label(text,12,Palette.Muted);t.Margin=new Thickness(3,0,3,12);t.MinHeight=36;return t;}
    private static void Caption(Panel panel,string label){var t=Label(label,12,Palette.Muted);t.Margin=new Thickness(0,4,0,5);panel.Children.Add(t);}
    private static TextBox Field(Panel panel,string label,string value){Caption(panel,label);var c=new TextBox{Text=value,Margin=new Thickness(0,0,0,9)};panel.Children.Add(c);return c;}
    private static ComboBox Combo(Panel panel,string label,string[] items,int selected){Caption(panel,label);var c=new ComboBox{ItemsSource=items,SelectedIndex=Math.Max(0,selected),Margin=new Thickness(0,0,0,9)};panel.Children.Add(c);return c;}
    private static CheckBox Check(Panel panel,string label,bool value){var c=new CheckBox{Content=Label(label,13),IsChecked=value,Margin=new Thickness(0,4,0,9),MinHeight=25};panel.Children.Add(c);return c;}
    private static Button Button(string label,Action click,Thickness margin=default,bool enabled=true){var b=new Button{Content=label,Margin=margin,IsEnabled=enabled};b.Click+=(_,_)=>click();return b;}
    private static Slider Range(Panel panel,string label,double min,double max,double step,double value,Func<double,string> display)=>Range(panel,label,min,max,step,value,display,out _);
    private static Slider Range(Panel panel,string label,double min,double max,double step,double value,Func<double,string> display,out TextBlock caption)
    {
        var t=Label(label+" · "+display(value),12,Palette.Muted);t.Margin=new Thickness(0,3,0,1);panel.Children.Add(t);caption=t;
        var slider=new Slider{Minimum=min,Maximum=max,TickFrequency=step,IsSnapToTickEnabled=true,Value=value,Margin=new Thickness(0,0,0,8)};
        slider.ValueChanged+=(_,_)=>t.Text=label+" · "+display(slider.Value);panel.Children.Add(slider);return slider;
    }
    private static Brush MakeBrush(string hex){var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));b.Freeze();return b;}
}

internal sealed class VizPreview : FrameworkElement
{
    public VisualizerStyle Mode; public int Count=20;public bool Centered=true;public double WidthRatio=.6,HeightRatio=.8,Phase=0;
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double width=ActualWidth*(.52+.30*WidthRatio),height=ActualHeight*(.42+.30*HeightRatio), x=(ActualWidth-width)/2, y=ActualHeight/2;
        var brush=Palette.Accent;var pen=new Pen(brush,2.5){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
        double Value(double u)=>Math.Clamp(.14+.72*Math.Exp(-2.2*u)*Math.Abs(Math.Sin(u*13+1.1+Phase*3)),.08,1);
        if(Mode is VisualizerStyle.Bars or VisualizerStyle.Dots or VisualizerStyle.Segments)
        {
            for(int i=0;i<Count;i++){double v=Value(i/(double)Math.Max(1,Count-1)),cx=x+(i+.5)*width/Count, h=height*v, w=Math.Max(2,width/Count*.48), top=Centered?y-h/2:y+height/2-h;
                if(Mode==VisualizerStyle.Bars)dc.DrawRoundedRectangle(brush,null,new Rect(cx-w/2,top,w,h),w/2,w/2);
                else{int n=Math.Max(1,(int)Math.Round(v*7));for(int j=0;j<n;j++){double cy=(Mode==VisualizerStyle.Dots||Centered?y-(n-1)*height/14:y+height/2-(n-1)*height/7)+j*height/7;
                    if(Mode==VisualizerStyle.Dots)dc.DrawEllipse(brush,null,new Point(cx,cy),w*.42,w*.42);
                    else dc.DrawRoundedRectangle(brush,null,new Rect(cx-w/2,cy-2,w,4),1,1);}}
            }
        }
        else if(Mode==VisualizerStyle.Level){
            for(int i=0;i<19;i++){double w=width/19-3;dc.DrawRoundedRectangle(i<Math.Round(11+5*Math.Sin(Phase*2))?brush:Palette.Dim,null,new Rect(x+i*width/19,y-6,Math.Max(1,w),12),2,2);}
        }
        else{
            var geom=new StreamGeometry();using(var ctx=geom.Open()){for(int i=0;i<=64;i++){double u=i/64.0;double v=Mode==VisualizerStyle.Waveform?Math.Sin(u*35+Phase*4)*(.55+.35*Math.Cos(u*8+Phase*1.6)):Mode==VisualizerStyle.Pulse?.35*Math.Sin(u*13+Phase*3)+.18*Math.Cos(u*34+Phase*5):Value(u);double py=Mode is VisualizerStyle.Spectrum?y+height/2-v*height: y-v*height/2;var p=new Point(x+u*width,py);if(i==0)ctx.BeginFigure(p,false,false);else ctx.LineTo(p,true,false);}}dc.DrawGeometry(null,pen,geom);
            if(Mode==VisualizerStyle.Mirror){dc.PushTransform(new ScaleTransform(1,-1,0,y));dc.DrawGeometry(null,pen,geom);dc.Pop();}
        }
    }
}
