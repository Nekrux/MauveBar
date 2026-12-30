# MauveBar 0.1.0 — prima build sperimentale

Un widget Windows per **Spotifast / Spotify / Soloist**, scritto da zero in C# e WPF. Non usa, modifica o aggira la licenza di FluentFlyout. Non richiede account Spotify aggiuntivi o API key.

## Cosa fa

- Titolo e artista del brano.
- Precedente, riproduci/pausa, successivo, indirizzati alla sola sessione musicale selezionata tramite Windows SMTC.
- Visualizzatore a 12 barre: WASAPI process loopback della sorgente selezionata, mai il mix audio generale e mai il microfono.
- Widget compatto, palette scura mauve; posizione, larghezza e sensibilità regolabili.
- Sospensione del widget quando la finestra in primo piano copre il monitor della taskbar; nessuna animazione e nessun blur.
- Diagnostica locale: ID sessioni Windows, PID audio, stato, RAM e handle. Le informazioni non vengono inviate a nessuno.

## Prima installazione / compilazione

**Questa distribuzione contiene il sorgente, non un eseguibile già compilato.** È una prima versione da collaudare su Windows: non è stata compilata né eseguita nell'ambiente Linux in cui è stata scritta, perché lì non era presente il .NET SDK.

1. Estrai l'intera cartella da questo archivio.
2. Installa, se non lo hai, il **.NET 10 SDK x64** dal [sito ufficiale Microsoft](https://dotnet.microsoft.com/download/dotnet/10.0). È l'SDK, non soltanto il runtime.
3. Chiudi FluentFlyout **completamente** dal suo menu nell'area di notifica, per non alterare il test.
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

Il margine iniziale è 260 px logici dal lato destro. Se copre icone, impostalo dalla tray su una zona libera, oppure scegli il bordo sinistro. Sono supportati il posizionamento a sinistra/destra e il ridimensionamento del widget. La barra verticale, la barra secondaria, gli Explorer modificati e i cambi di monitor/DPI richiedono ulteriori test. Può non essere visibile durante l'auto-hide. La rilevazione di fullscreen usa la geometria della finestra; può avere falsi positivi/negativi su giochi particolari. Si verifica ogni 400 ms.

## Test consigliato sul tuo PC

Con FluentFlyout chiuso:

1. Riproduci un brano su Spotifast: verifica titolo, artista, tre pulsanti, barre.
2. Riproduci anche un video YouTube; metti Spotifast in pausa. YouTube non deve far muovere le barre. Riapri e riprova dopo avere scelto Audio = Spotifast o Soloist a seconda del backend.
3. Apri Valorant e passa tra gioco e Firefox 20–30 volte. Verifica che il widget si nasconda a schermo intero e che riappaia.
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
- La prima versione è per Windows x64. Non dichiariamo assenza di bug, compatibilità certa con Vanguard o memoria/CPU misurate. Queste caratteristiche richiedono collaudo.

## Struttura del progetto

`src/MauveBar` — sorgente completo. `tests/MauveBar.CoreTests` — test senza pacchetti esterni: riconoscimento sessioni, selezione PID, FFT e silenzio. `build.cmd` esegue questi test prima di compilare.

API documentate utilizzate:
- [Windows SMTC](https://learn.microsoft.com/uwp/api/windows.media.control.globalsystemmediatransportcontrolssessionmanager)
- [Process loopback Windows](https://learn.microsoft.com/windows/win32/api/audioclientactivationparams/ns-audioclientactivationparams-audioclient_process_loopback_params)
- [Esempio Microsoft Application Loopback](https://github.com/microsoft/Windows-classic-samples/tree/main/Samples/ApplicationLoopback)
- [Spotify Soloist](https://developer.spotify.com/personal/documentation/soloist/reference/downloads-and-updates)

Compilazione con SDK .NET 10 e Windows SDK reference pack Microsoft. Sorgente originale; nessun binario Spotify, Soloist, FluentFlyout, SDK o runtime è incluso nell'archivio.
