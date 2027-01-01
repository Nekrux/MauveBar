<div align="center">
  <img src="docs/logo.png" width="72" alt="MauveBar icon">
  <h1>MauveBar</h1>
  <p>Un piccolo widget musicale per la barra delle applicazioni di Windows.</p>
  <p><a href="https://github.com/Nekrux/MauveBar/releases/latest"><strong>Download</strong></a> · <a href="https://github.com/Nekrux/MauveBar/releases">Releases e changelog</a> · <a href="https://github.com/Nekrux/MauveBar/issues">Segnala un problema</a></p>
  <img src="docs/playlist-concept.png" width="760" alt="Mockup del widget, anello di avanzamento e playlist pinnate">
  <p><em>Concept grafico illustrativo; la resa effettiva dipende dalla configurazione.</em></p>
</div>

## Funzionalità

- Titolo, artista, copertina e anello di avanzamento del brano.
- Controlli circolari discreti: precedente, play/pausa e successivo; titoli dei brani lunghi con scorrimento configurabile.
- Popup allineati ai controlli: repeat, shuffle, volume con mute/ripristino e avanzamento cliccabile sulla copertina.
- Per Spotifast compatibile: volume interno, seek, repeat, shuffle e fino a quattro playlist pinnate e preferiti tramite il suo canale locale ufficiale (cuore solo se lo stato salvato è restituito dal player).
- Playlist configurabili con link Spotify, titolo, miniatura recuperabile da Spotify o locale, pulsanti dedicati play e shuffle e scorrimento configurabile dei titoli lunghi.
- Visualizzatore audio in tempo reale: barre, spettro continuo, dot matrix, forma d’onda, spettro speculare, segmenti LED, impulso e livello.
- Impostazioni a schede e due colonne, con anteprima animata dei visualizzatori, controlli contestuali, font Saira opzionale e colori di accento mauve, neutro o ricavati dalla copertina.
- Posizionamento automatico accanto alle icone centrali, o manuale; larghezza fissa, adattiva o compatta.
- Sospensione del rendering a schermo intero, per non sovrapporsi ai giochi.
- Avvio automatico configurabile, ritardato di 30 secondi per le nuove installazioni.
- Verifica manuale degli aggiornamenti da Sistema, con link alla release GitHub.

MauveBar è dedicato a **Spotifast, Spotify e Soloist**. Metadati e controlli principali provengono dalla sessione multimediale Windows selezionata; l'audio è limitato al processo del player, non al mix di sistema. Il canale locale di Spotifast è usato interagendo con i popup (i comandi già inviati possono completarsi dopo la chiusura); se non disponibile, seek/repeat/shuffle dipendono dal supporto Windows e il volume interno e le playlist restano disabilitati. Per Spotify desktop, il volume riguarda esclusivamente il mixer del player in Windows.

Per pinnare una playlist: **Impostazioni → Playlist**, incolla il link o URI, usa **Recupera da Spotify** per scaricare titolo e copertina pubblici quando disponibili, oppure scegli una miniatura dal disco. Premi **Applica modifiche** per salvare. Nel popup usa il pulsante play per avviare normalmente, o shuffle per la riproduzione casuale. Il clic sul titolo o sulla miniatura usa invece la modalità salvata nelle impostazioni; l’ordine effettivo è deciso dal player. Clicca sul tempo sotto la copertina per alternare tempo trascorso e residuo. Il cuore appare quando Spotifast comunica lo stato dei preferiti e permette di salvarlo o rimuoverlo. Nella stessa scheda scegli come mostrare i titoli lunghi: avanti e indietro, scorrimento continuo o testo fermo. Le immagini pubbliche possono differire da quelle mostrate nel client Spotify; MauveBar privilegia le miniature quadrate e conserva le proporzioni.

## Visualizzatori

<p align="center"><img src="docs/visualizers-concept.png" width="760" alt="Concept degli otto visualizzatori: barre, spettro, dot matrix, forma d’onda, speculare, segmenti, impulso e livello"></p>



*Le immagini sono concept grafici, non screenshot del desktop.*

## Download e installazione

Dalla [release più recente](https://github.com/Nekrux/MauveBar/releases/latest) scegli:

| Pacchetto | Utilizzo |
| --- | --- |
| `*-setup.exe` | Installa per l'utente corrente, senza privilegi amministrativi. |
| `*-portable.zip` | Estrai tutti i file in una cartella e avvia `MauveBar.exe`. |
| `SHA256SUMS.txt` | Verifica l'integrità dei due pacchetti. |

Chiudi MauveBar prima di aggiornare. L'installer attiva l'avvio automatico con 30 secondi di ritardo alla prima installazione, senza chiedere; gli aggiornamenti non sovrascrivono la scelta già esistente. Puoi cambiarlo da **Impostazioni → Sistema**. Per la versione portable, disattivalo prima di eliminare o spostare la cartella, oppure salvalo nuovamente dalla nuova posizione.

## Requisiti

- Windows 10 (build 19041 o successiva) / Windows 11, x64.
- Un player compatibile attivo.
- Nessun SDK necessario per le build scaricabili (runtime .NET incluso).

## Privacy e sicurezza

Niente telemetria, login, API Spotify con autenticazione, driver, servizi residenti, hook di tastiera o iniezioni. Il controllo del player usa il canale di controllo privato di Spotifast sul loopback (127.0.0.1): MauveBar verifica il processo proprietario della porta, non accede alle credenziali Spotify e non registra il token temporaneo d’istanza. Nessun servizio in ascolto. Soltanto su richiesta esplicita, il recupero della miniatura invia il link pubblico della playlist alla pagina pubblica Spotify per leggere i metadati di anteprima o, quando necessario, al servizio [oEmbed di Spotify](https://developer.spotify.com/documentation/embeds/reference/oembed) e scarica la miniatura restituita da un CDN Spotify, senza credenziali o cookie. La miniatura è conservata localmente; le playlist non disponibili possono usare un file locale. La verifica manuale degli aggiornamenti consulta esclusivamente la release più recente di questo repository su GitHub; non scarica o installa automaticamente i binari. L'avvio automatico crea una sola attività visibile per l'utente corrente alla prima installazione, disattivabile in Sistema. Impostazioni e diagnostica rimangono locali; nessun audio viene registrato o salvato.

I binari non sono firmati digitalmente. Il sorgente è disponibile e ogni release passa attraverso la pipeline di compilazione e test di GitHub Actions. Non disattivare le protezioni di Windows. Le verifiche di comportamento su desktop e in gioco rimangono necessarie.

## Compilazione dal sorgente

Installa il [.NET 10 SDK x64](https://dotnet.microsoft.com/download/dotnet/10.0) su Windows, quindi esegui `build.cmd` dalla cartella del repository. Verranno eseguiti i test e pubblicato `build/MauveBar/MauveBar.exe`.

Per generare l'installer è necessario anche Inno Setup 6; il file di configurazione è `installer/MauveBar.iss`. Le build automatiche sono disponibili in [Actions](https://github.com/Nekrux/MauveBar/actions).

---

MauveBar è un progetto indipendente, non affiliato a Spotify, Spotifast o FluentFlyout. Il font [Saira](https://github.com/Omnibus-Type/Saira) è distribuito con [SIL Open Font License 1.1](src/MauveBar/Assets/Fonts/OFL.txt); nessuna installazione di font a livello di sistema.
