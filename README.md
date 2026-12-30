# MauveBar 0.2.0 — seconda build sperimentale

Un widget Windows per **Spotifast / Spotify / Soloist**, scritto da zero in C# e WPF. Non usa, modifica o aggira la licenza di FluentFlyout. Non richiede account Spotify aggiuntivi o API key.

## Cosa fa

- Titolo, artista e copertina forniti dalla sessione musicale Windows. Anello di avanzamento intorno alla copertina quando la sorgente pubblica una timeline valida.
- Precedente, riproduci/pausa, successivo, indirizzati alla sola sessione musicale selezionata tramite Windows SMTC.
- Visualizzatore a 12 barre: WASAPI process loopback della sorgente selezionata, mai il mix audio generale e mai il microfono.
- Widget compatto, sfondo scuro semitrasparente (opacità 35% predefinita) con barre e anello mauve; posizione automatica o manuale, larghezza e sensibilità regolabili.
- Ripristino automatico della sovrapposizione senza attivazione; sospensione opzionale durante fullscreen stabile. Nessun blur.
- Diagnostica locale: ID sessioni Windows, PID audio, stato, RAM e handle. Le informazioni non vengono inviate a nessuno.

## Prima installazione / compilazione

**Questa distribuzione contiene il sorgente, non un eseguibile già compilato.** È una seconda versione da collaudare su Windows: non è stata compilata né eseguita nell'ambiente Linux in cui è stata scritta, perché lì non era presente il .NET SDK.

1. Estrai l'intera cartella da questo archivio.
2. Installa, se non lo hai, il **.NET 10 SDK x64** dal [sito ufficiale Microsoft](https://dotnet.microsoft.com/download/dotnet/10.0). È l'SDK, non soltanto il runtime.
3. Chiudi FluentFlyout **e MauveBar 0.1.0** completamente dai rispettivi menu nell'area di notifica. Estrai la nuova versione in una cartella separata; le impostazioni precedenti vengono lette automaticamente.
4. Fai doppio clic su `build.cmd`. Non occorrono privilegi di amministratore per l'app o per questo script. Il primo restore richiede Internet per scaricare i pacchetti Microsoft di compilazione/runtime da nuget.org. Nessun pacchetto di terze parti è dichiarato nel progetto.
5. Se tutti i test e la compilazione vanno a buon fine, esegui `build/MauveBar/MauveBar.exe`. Lascia i file della cartella insieme; la pubblicazione è self-contained.
6. Apri **Spotifast** e riproduci una canzone. Il widget compare vicino al lato destro della taskbar principale. L'icona di MauveBar accanto all'orologio apre le impostazioni con un doppio clic (o menu destro).

In caso di errore nella compilazione, copia l'output completo di `build.cmd`, senza eseguire istruzioni sconosciute. Non disattivare Defender, SmartScreen, Vanguard o altre protezioni. L'EXE generato localmente non è firmato digitalmente.

## Selezionare esattamente il player

Nelle impostazioni, scegli una sorgente:

- **Spotifast**: riconosce le sessioni Spotifast e Spotifast Soloist, senza selezionare Firefox, YouTube o Spotify ufficiale.
- **Spotify**: riconosce Spotify desktop o la versione Microsoft Store.
- **Soloist / Spotifast Soloist**: cerca la sessione pubblicata da Soloist o dal suo controller Spotifast. L'audio proviene da `soloist.exe`.

Con Spotifast puoi scegliere **Audio → Automatico**, che preferisce `soloist.exe` se presente, oppure scegliere direttamente Spotifast o Soloist. Se Soloist è aperto ma non sta riproducendo, Auto può scegliere un processo silenzioso: seleziona manualmente Spotifast in quel caso.

Se il tuo client usa un ID non previsto (per esempio un AUMID generato dall'installazione), copia il suo ID dalla diagnostica e incollalo in **ID esatto della sessione**. È un singolo legame diretto, non una whitelist/blacklist: quando compilato non viene selezionata nessun'altra sessione. Cambiare player azzera quel campo. L'audio continua a essere ristretto ai processi Spotifast, Spotify o Soloist del tuo utente.

MauveBar non invia comandi a sessioni non riconosciute. La modalità Soloist standalone può mostrare soltanto le barre se il daemon non pubblica una sessione SMTC; titolo e pulsanti richiedono che il controller la pubblichi. Non accede alle credenziali, ai file o alla rete del client.

## Posizionamento

Questa è una piccola finestra senza attivazione sopra la taskbar **orizzontale principale**, non un componente iniettato in Explorer. Non ruba il focus al gioco, non appare in Alt+Tab e non riserva spazio o sposta automaticamente le icone di Windows.

In 0.2.0 la ricerca automatica è attiva per impostazione predefinita: legge i rettangoli degli elementi accessibili della taskbar tramite Windows UI Automation, su un singolo thread in background, circa ogni 3 secondi. Cerca uno spazio libero compatibile con la larghezza richiesta, preferendo il lato scelto. Se non c’è un intervallo abbastanza grande, o se Windows non fornisce informazioni valide, usa la posizione manuale (margine predefinito 260 px logici). In quel caso può coprire icone: disattiva la ricerca automatica e regola il margine. Lo stato è riportato nella diagnostica. Non si tratta di uno slot nativo riservato da Windows: icone, menu e shell modificati possono sovrapporsi o cambiare prima della scansione successiva.

La priorità topmost viene ripristinata al cambio di foreground rilevato e periodicamente, anche quando il rettangolo è invariato. Il controllo avviene ogni 400 ms. La sospensione fullscreen richiede una finestra senza cornice, estesa al monitor, non massimizzata normalmente e rilevata stabilmente per almeno 750 ms; la transizione Alt+Tab non dovrebbe causare una sospensione permanente. Il rilevamento resta euristico e può essere disattivato. La taskbar verticale, secondaria, modificata e auto-nascosta non è pienamente supportata. Un gioco in fullscreen esclusivo, un desktop protetto o altre superfici di sistema possono impedire all'overlay di apparire.

L’opacità regola solo lo sfondo; testo, controlli, copertina e barre restano leggibili. La trasparenza non è un effetto Acrylic e non cattura lo sfondo dello schermo.

## Test consigliato sul tuo PC

Con FluentFlyout chiuso:

1. Riproduci un brano su Spotifast: verifica titolo, artista, copertina, anello, tre pulsanti, barre. Prova cambio brano, pausa e seek dal player. Se la sorgente non fornisce la copertina o una timeline valida, appare rispettivamente una nota o un anello neutro: nessun download alternativo e nessun avanzamento inventato.
2. Riproduci anche un video YouTube; metti Spotifast in pausa. YouTube non deve far muovere le barre. Riapri e riprova dopo avere scelto Audio = Spotifast o Soloist a seconda del backend.
3. Apri Valorant e passa tra gioco e Firefox 20–30 volte. Verifica che il widget riappaia senza clic quando torni a Firefox, anche dopo fullscreen. Controlla se il posizionamento si adatta all’apertura di nuove app sulla taskbar e prova l’opacità. Se scompare, apri la diagnostica e copia lo stato Taskbar.
4. Lascia giocare/riprodurre per 30–60 minuti. Confronta RAM privata e handle nella diagnostica con i valori iniziali; una crescita senza stabilizzazione merita indagine.
5. Testa la sospensione/ripresa, il cambio di brano rapido e il riavvio di Spotifast. Prova anche semplicemente a chiudere MauveBar dalla tray se riappare il lag.

In **Impostazioni → Copia diagnostica** ottieni testo da inviare volontariamente. Non include titolo o artista, password, chiavi o percorsi di dati del client; può contenere gli ID dei programmi che pubblicano sessioni musicali. Puoi leggerlo prima di condividerlo.

## Sicurezza e prestazioni (decisioni di progetto)

- Nessun hook globale per tastiera/mouse, nessun servizio, driver, accesso admin, tecnica di iniezione, AV escluso, avvio automatico o modifica di Explorer.
- Nessun codice di rete, ads, telemetria, login o aggiornamenti automatici. Nessun audio salvato su disco.
- Configurazione locale in `%LOCALAPPDATA%\MauveBar\settings.json`, unico file persistente scritto dall'app. Per rimuoverla, chiudi dall'area di notifica e cancella la cartella della build e quella configurazione.
- L'hook **non** è stato sostituito con una DLL esterna: il widget usa solo un HWND WPF indipendente e API documentate di Windows.
- Una singola attività per lettura metadati con polling a circa 1,5 s; nessuna richiesta sincrona al provider sul thread grafico e nessuna coda di richieste. Se il provider non risponde, l'UI non si blocca in attesa di quel provider, ma i metadati possono restare fermi.
- Un solo thread MTA per audio, loopback per PID e suo albero di processi. FFT con buffer fissi e aggiornamento massimo 20 Hz. Nessuna cattura del mix globale in caso di errore. La cattura viene fermata quando il widget resta nascosto per circa 1,5 secondi, e il rendering si ferma subito.
- Se il sistema non supporta l'acquisizione per processo (Windows 10 build 20348+; Windows 11 consigliato), il visualizzatore non ripiega sul mix generale.
- La copertina viene letta soltanto dalla sessione selezionata: un’unica richiesta in corso, un solo risultato, immagini da massimo 6 MiB decodificate a 96 × 96 px; nessun archivio su disco. La progressione deriva dalla posizione, durata e data di aggiornamento di SMTC e dall’orologio monotono locale tra campionamenti, a velocità normale. Se i metadati sono inesatti, anche la progressione può esserlo.
- UI Automation resta disattivata quando il widget non deve essere visibile; una chiamata già in corso può completarsi. Trasparenza WPF, UI Automation e ripristino z-order aggiungono costi che devono essere misurati sul PC reale.
- Questa versione è per Windows x64. Non dichiariamo assenza di bug, compatibilità certa con Vanguard o memoria/CPU misurate. Queste caratteristiche richiedono collaudo.

## Struttura del progetto

`src/MauveBar` — sorgente completo. `tests/MauveBar.CoreTests` — test senza pacchetti esterni: riconoscimento sessioni, selezione PID, FFT, silenzio, intervalli liberi e progressione. `build.cmd` esegue questi test prima di compilare.

API documentate utilizzate:
- [Windows UI Automation e threading](https://learn.microsoft.com/dotnet/framework/ui-automation/ui-automation-threading-issues)
- [Timeline SMTC](https://learn.microsoft.com/uwp/api/windows.media.control.globalsystemmediatransportcontrolssessiontimelineproperties)
- [Windows SMTC](https://learn.microsoft.com/uwp/api/windows.media.control.globalsystemmediatransportcontrolssessionmanager)
- [Process loopback Windows](https://learn.microsoft.com/windows/win32/api/audioclientactivationparams/ns-audioclientactivationparams-audioclient_process_loopback_params)
- [Esempio Microsoft Application Loopback](https://github.com/microsoft/Windows-classic-samples/tree/main/Samples/ApplicationLoopback)
- [Spotify Soloist](https://developer.spotify.com/personal/documentation/soloist/reference/downloads-and-updates)

Compilazione con SDK .NET 10 e Windows SDK reference pack Microsoft. Sorgente originale; nessun binario Spotify, Soloist, FluentFlyout, SDK o runtime è incluso nell'archivio.
