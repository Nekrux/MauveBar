# MauveBar 0.4.1 — build sperimentale

Widget musicale originale per Windows x64, dedicato a Spotifast, Spotify e Soloist. Non include codice o componenti di FluentFlyout. Non usa rete, telemetria, login, integrazioni nel gioco, iniezioni, driver, modifiche a Explorer o privilegi di amministratore.

## Build da GitHub

La [sezione Actions](https://github.com/Nekrux/MauveBar/actions) compila e testa automaticamente la versione corrente su Windows x64. Apri una build riuscita e scarica l'artefatto `MauveBar-win-x64`; estrai tutti i file in una cartella e avvia `MauveBar.exe`. L'eseguibile non è firmato digitalmente. La compilazione automatica non sostituisce i test manuali del widget su Windows e in gioco. Gli artefatti rimangono disponibili per 30 giorni.

## Avvio locale

1. Chiudi **MauveBar 0.1/0.2/0.3/0.4** e FluentFlyout dall'area di notifica.
2. Estrai la nuova cartella in una posizione separata.
3. Esegui `build.cmd` (richiede il .NET 10 SDK x64 già usato per le versioni precedenti).
4. Avvia `build/MauveBar/MauveBar.exe`. Lascia insieme i file della cartella pubblicata.
5. Il widget si posiziona a sinistra delle icone centrali. La tray e l'EXE usano la nuova icona MauveBar. Il widget intenzionalmente non occupa un pulsante nella taskbar e non appare in Alt+Tab; la finestra Impostazioni invece ha un'icona e appare normalmente.

Questa distribuzione contiene il sorgente, non un eseguibile precompilato. I test C# e la pubblicazione avvengono sul PC Windows. Il primo restore può richiedere Internet per i pacchetti Microsoft di compilazione/runtime; nessun pacchetto di terze parti è dichiarato. L'eseguibile prodotto localmente non è firmato digitalmente. Non disattivare Defender, SmartScreen, Vanguard o altre protezioni. In caso di errore, copia l'output di build.cmd.

## Correzione 0.4.1

La 0.4 poteva mostrare un fotogramma fermo (copertina mancante, pulsante immutato): ripristinata la chiamata UpdateLayeredWindow con posizione e dimensione esplicite della 0.3, senza modificare la grafica o l'ancoraggio. La diagnostica della 0.4 mostrava copertina disponibile ma PID acquisito 0. Il visualizzatore ora cattura l'audio del solo PID musicale selezionato quando il widget è visibile, anche in caso di stato SMTC incoerente; non cattura altri processi e durante il silenzio le barre sono inattive. Il pulsante risponde temporaneamente al comando inviato e poi si sincronizza con lo stato SMTC (con fallback al segnale reale del processo selezionato se il player dichiara impropriamente di non essere in riproduzione). Non si inviano comandi aggiuntivi o simulati. La diagnostica distingue stato SMTC, conversione della copertina, PID richiesto/effettivo, FFT, picco, fotogrammi riusciti e falliti.

Non è stata modificata la disposizione grafica, non sono state aggiunte impostazioni e i dati salvati della 0.4 sono compatibili. Il nuovo metodo di aggiornamento visivo è ancora da verificare direttamente su Windows.

## Cambiamenti introdotti nella 0.4

- **Copertina compatta:** diametro predefinito 34 px logici, regolabile tra 22 e 38; ridotto rispetto alla 0.3. Anello di progressione più sottile. Sfondo completamente trasparente per impostazione predefinita. Il widget rimane originale, con accenti mauve.
- **Cursore:** WM_SETCURSOR restituisce esplicitamente la freccia di sistema quando il puntatore si trova sulla finestra del widget, senza modificare il cursore globale o catturare tastiera/mouse.
- **Ripristino dopo Alt+Tab:** controllo del foreground ogni 50 ms anche a widget nascosto (prima: 250 ms). Il controllo anticipa il ripristino su cambio foreground. Rimozione del ritardo di copertura a 650 ms e della promozione topmost periodica indiscriminata: la finestra si ripresenta al primo rilevamento della taskbar disponibile. Se esiste già una superficie valida, la mostra immediatamente e aggiorna i pixel nello stesso tick. Un controllo dell'ordine Z verifica il recupero se Explorer ha spostato la taskbar davanti al widget.
- **Gaming:** rileva tramite normali query Win32 se la finestra in primo piano copre il monitor della taskbar e, come riscontro alternativo, se la taskbar è effettivamente coperta. Non usa hook globali né accesso ai processi del gioco. Non effettua rendering quando è nascosto; smette di analizzare l'audio, mantenendo brevemente la cattura già aperta per evitare riconnessioni ripetute. L'audio può riattivarsi dopo la comparsa del widget, mentre i metadati continuano ad aggiornarsi. Nessun ritardo artificiale alla riapparizione. Il fullscreen esclusivo e i desktop protetti restano sotto il controllo di Windows: non sono supportati overlay sopra il gioco, e il tempo reale di ripristino va verificato sul PC.
- **Rendering nativo:** stesso HWND Win32 trasparente non attivante e buffer DIB riusabili della 0.3, con posizione e dimensione esplicite durante ogni presentazione del frame in 0.4.1. Diagnostica con durata ultimo frame, massimo, intervallo massimo fra tick e durata del ripristino dopo il rilevamento.
- **Visualizzatore:** da 8 a 20 barre reali (FFT a 20 bande), simmetriche o dal basso, linea di base opzionale. Predefiniti: 20 barre, centrate, linea di base. Nessun flyout del prossimo brano.
- **Ancoraggio stabile:** individua una sola volta il gruppo centrale tramite UI Automation, su thread separato. Non effettua una nuova scansione a ogni Alt+Tab. Se non riesce a trovare il gruppo in 2,2 secondi, stima fissa al 30% della larghezza o posizione manuale. Ricalibrazione dal menu tray o quando cambia il rettangolo della taskbar. Non riserva uno slot nativo.
- **Sospensione di prova:** dal menu tray «Sospendi widget (test)» si nasconde il widget, si ferma il timer, la cattura e l'attività periodica dei metadati. «Riprendi widget» riattiva tutto; eventuali richieste già inviate a Windows possono completarsi. Utile per confronto A/B senza chiudere Spotify o il gioco.
- **Migrazione:** i nuovi controlli usano i valori predefiniti. Le preferenze di posizione, sorgente e audio della 0.3 sono conservate. Premendo Applica si salva lo schema 4. Per configurazioni ancora precedenti alla 0.3 restano valide le migrazioni dell'ancoraggio e dello sfondo.

## Sorgente e visualizzatore

Scegli Spotifast, Spotify o Soloist dalla tray. Con Spotifast, la route audio Auto preferisce `soloist.exe` se presente; in caso di silenzio seleziona direttamente Spotifast o Soloist. Se l'ID del client non è riconosciuto, copia il suo ID dalla diagnostica nell'unico campo "ID esatto della sessione". Nessun fallback verso browser o mix di sistema.

Titolo/artista/copertina/timeline provengono esclusivamente dalla sessione SMTC selezionata. Se la sorgente non pubblica un'immagine, appare una nota; se non pubblica una timeline valida, appare soltanto un anello neutro. Audio WASAPI process loopback per PID e suo albero, FFT con buffer fissi, 20 bande, 8–20 barre a massimo 20 Hz. Nessuna registrazione audio, microfono, file audio o audio generato.

Un'unica lettura immagine in corso, una copertina in memoria; il buffer grafico e i GDI object vengono liberati alla variazione di dimensione e a chiusura. Queste scelte riducono attività inutile, ma il consumo reale e l'assenza di memory leak devono essere verificati su Windows.

## Test mirati

- Riproduci musica e video Firefox contemporaneamente; metti il player in pausa e verifica che le barre non reagiscano al video.
- Verifica che il widget si trovi immediatamente prima del gruppo centrale (se compare una stima, apri tray → Ricalibra posizione; se serve usa margine manuale).
- Passa tra Firefox e Valorant e torna al desktop più volte. Se il widget si ripresenta ancora in ritardo quando la taskbar è già visibile, copia la diagnostica prima di riavviare. Controlla che il cursore sia una normale freccia sul widget.
- Cambia brano, pausa e riattiva rapidamente. Confronta il tempo riportato in Comando con il ritardo visivo del titolo e dell'icona. La diagnostica mostrerà se il provider non ha ancora aggiornato i metadati.
- Confronta RAM privata, handle e prestazioni in gioco dopo 30–60 minuti.

Impostazioni → Copia diagnostica; contiene ID delle sessioni, PID, stato, RAM, handle e tempo del comando, **non** titoli, credenziali o audio. I dati non vengono mai inviati automaticamente. La sola configurazione scritta dall'app è %LOCALAPPDATA%/MauveBar/settings.json.

## Sorgente e verifica

`src/MauveBar` include tutto il codice; `tests/MauveBar.CoreTests` include controlli di selezione sorgente, PID, FFT, progressione, ancoraggio, guardia di presentazione e misura della copertina. Lo script build.cmd esegue questi test prima della pubblicazione. L'ambiente di preparazione Linux non dispone di .NET SDK o Windows, quindi non è stato possibile compilare/eseguire la versione 0.4.1 lì.

API Microsoft: [WM_SETCURSOR](https://learn.microsoft.com/windows/win32/menurc/wm-setcursor), [UpdateLayeredWindow](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-updatelayeredwindow), [SetWindowPos](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-setwindowpos), [Windows SMTC](https://learn.microsoft.com/uwp/api/windows.media.control.globalsystemmediatransportcontrolssession), [UI Automation threading](https://learn.microsoft.com/dotnet/framework/ui-automation/ui-automation-threading-issues), [Process loopback](https://learn.microsoft.com/windows/win32/api/audioclientactivationparams/ns-audioclientactivationparams-audioclient_process_loopback_params).
