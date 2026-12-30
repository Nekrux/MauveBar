# MauveBar 0.3.0 — build sperimentale

Widget musicale originale per Windows x64, dedicato a Spotifast, Spotify e Soloist. Non include codice o componenti di FluentFlyout. Non usa rete, telemetria, login, integrazioni nel gioco, iniezioni, driver, modifiche a Explorer o privilegi di amministratore.

## Avvio

1. Chiudi **MauveBar 0.1/0.2** e FluentFlyout dall'area di notifica.
2. Estrai la nuova cartella in una posizione separata.
3. Esegui `build.cmd` (richiede il .NET 10 SDK x64 già usato per le versioni precedenti).
4. Avvia `build/MauveBar/MauveBar.exe`. Lascia insieme i file della cartella pubblicata.
5. Il widget si posiziona a sinistra delle icone centrali. La tray e l'EXE usano la nuova icona MauveBar. Il widget intenzionalmente non occupa un pulsante nella taskbar e non appare in Alt+Tab; la finestra Impostazioni invece ha un'icona e appare normalmente.

Questa distribuzione contiene il sorgente, non un eseguibile precompilato. I test C# e la pubblicazione avvengono sul PC Windows. Il primo restore può richiedere Internet per i pacchetti Microsoft di compilazione/runtime; nessun pacchetto di terze parti è dichiarato. L'eseguibile prodotto localmente non è firmato digitalmente. Non disattivare Defender, SmartScreen, Vanguard o altre protezioni. In caso di errore, copia l'output di build.cmd.

## Cambiamenti rispetto a 0.2

- **Ancoraggio stabile:** individua una sola volta il gruppo centrale mediante UI Automation, su un thread di fondo. Memorizza il suo bordo sinistro e non scansiona periodicamente altri spazi. Ricalibrazione dal menu tray o quando cambia il rettangolo della taskbar. Se il gruppo non è disponibile entro 2,2 secondi si usa una stima fissa al 30% della larghezza (coerente con il layout mostrato negli screenshot). Non salta dall'altra parte. La stima può richiedere aggiustamento manuale. Per spostare il widget, disattiva "Fissa il widget a sinistra delle icone centrali" e regola lato e margine. Non viene riservato uno slot nativo; se lo spazio manca può esserci sovrapposizione.
- **Rendering nativo:** il widget non è più una finestra WPF. Usa un HWND Win32 layered non attivante e un piccolo buffer DIB premoltiplicato riutilizzabile. Nessuno sfondo a opacità 0, nessun blur. Copertina più grande, al massimo dell'altezza utile della taskbar, con anello progressione. I pulsanti hanno un'area cliccabile con alpha 1 e un breve feedback visivo. L'icona originale è incorporata nell'EXE e nell'app.
- **Visibilità:** non usa più la geometria di una finestra "a schermo intero" come unico criterio. Verifica la superficie della taskbar con hit-test Win32 e, se necessario, la sovrapposizione effettiva del foreground. Una copertura stabile per circa 650 ms sospende il widget; quando la taskbar è nuovamente disponibile si mostra senza attivazione. Priorità topmost ripristinata al cambio foreground e ogni 1,2 s. L'opzione di sospensione può essere disattivata per diagnosi. Non garantisce visibilità sopra fullscreen esclusivo, desktop protetti o schermate di sistema. Non supporta pienamente taskbar verticale/secondaria o Explorer modificato.
- **Media:** eventi Windows SMTC per cambi di sessione, riproduzione, metadati e timeline; polling di sicurezza per client che non pubblicano notifiche. Metadati, copertina e comandi lavorano indipendentemente, con una sola richiesta in corso per ciascuna categoria. Il widget legge gli stati circa ogni 50 ms da visibile; il rendering avviene solo quando cambia qualcosa. La diagnostica riporta la durata effettiva della richiesta di comando, stato metadati e rendering. La velocità con cui il player applica i comandi e pubblica i dati resta dipendente dal player; se un comando è già in corso, altri non vengono accodati.
- **Migrazione:** per i file impostazioni precedenti vengono applicati nuovi valori di ancoraggio, 410 px logici di larghezza, sfondo al 0% e sospensione taskbar coperta. Sorgente, route e impostazioni audio restano invariate. Premendo Applica si salva lo schema 3.

## Sorgente e visualizzatore

Scegli Spotifast, Spotify o Soloist dalla tray. Con Spotifast, la route audio Auto preferisce `soloist.exe` se presente; in caso di silenzio seleziona direttamente Spotifast o Soloist. Se l'ID del client non è riconosciuto, copia il suo ID dalla diagnostica nell'unico campo "ID esatto della sessione". Nessun fallback verso browser o mix di sistema.

Titolo/artista/copertina/timeline provengono esclusivamente dalla sessione SMTC selezionata. Se la sorgente non pubblica un'immagine, appare una nota; se non pubblica una timeline valida, appare soltanto un anello neutro. Audio WASAPI process loopback per PID e suo albero, FFT con buffer fissi, 12 barre a massimo 20 Hz. Nessuna registrazione audio, microfono, file audio o audio generato.

Un'unica lettura immagine in corso, una copertina in memoria; il buffer grafico e i GDI object vengono liberati alla variazione di dimensione e a chiusura. Queste scelte riducono attività inutile, ma il consumo reale e l'assenza di memory leak devono essere verificati su Windows.

## Test mirati

- Riproduci musica e video Firefox contemporaneamente; metti il player in pausa e verifica che le barre non reagiscano al video.
- Verifica che il widget si trovi immediatamente prima del gruppo centrale (se compare una stima, apri tray → Ricalibra posizione; se serve usa margine manuale).
- Passa tra Firefox e Valorant e torna al desktop più volte. Se il widget scompare quando la taskbar è visibile, copia la diagnostica prima di riavviare.
- Cambia brano, pausa e riattiva rapidamente. Confronta il tempo riportato in Comando con il ritardo visivo del titolo e dell'icona. La diagnostica mostrerà se il provider non ha ancora aggiornato i metadati.
- Confronta RAM privata, handle e prestazioni in gioco dopo 30–60 minuti.

Impostazioni → Copia diagnostica; contiene ID delle sessioni, PID, stato, RAM, handle e tempo del comando, **non** titoli, credenziali o audio. I dati non vengono mai inviati automaticamente. La sola configurazione scritta dall'app è %LOCALAPPDATA%/MauveBar/settings.json.

## Sorgente e verifica

`src/MauveBar` include tutto il codice; `tests/MauveBar.CoreTests` include controlli di selezione sorgente, PID, FFT, progressione e ancoraggio. Lo script build.cmd esegue questi test prima della pubblicazione. L'ambiente di preparazione Linux non dispone di .NET SDK o Windows, quindi non è stato possibile compilare/eseguire la versione 0.3.0 lì.

API Microsoft: [UpdateLayeredWindow](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-updatelayeredwindow), [SetWindowPos](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-setwindowpos), [Windows SMTC](https://learn.microsoft.com/uwp/api/windows.media.control.globalsystemmediatransportcontrolssession), [UI Automation threading](https://learn.microsoft.com/dotnet/framework/ui-automation/ui-automation-threading-issues), [Process loopback](https://learn.microsoft.com/windows/win32/api/audioclientactivationparams/ns-audioclientactivationparams-audioclient_process_loopback_params).
