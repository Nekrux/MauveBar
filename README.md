<div align="center">
  <img src="docs/logo.png" width="72" alt="MauveBar icon">
  <h1>MauveBar</h1>
  <p>Un piccolo widget musicale per la barra delle applicazioni di Windows.</p>
  <p><a href="https://github.com/Nekrux/MauveBar/releases/latest"><strong>Download</strong></a> · <a href="https://github.com/Nekrux/MauveBar/releases">Releases e changelog</a> · <a href="https://github.com/Nekrux/MauveBar/issues">Segnala un problema</a></p>
  <img src="docs/widget.webp" alt="MauveBar in riproduzione sulla taskbar">
</div>

## Funzionalità

- Titolo, artista, copertina e anello di avanzamento del brano.
- Controlli precedente, play/pausa e successivo.
- Popup al passaggio del mouse: volume del player (mixer Windows), repeat, shuffle e avanzamento cliccabile sulla copertina. Seek, repeat e shuffle dipendono dalle capacità esposte dalla sessione multimediale.
- Visualizzatore audio in tempo reale con barre configurabili.
- Posizionamento automatico accanto alle icone centrali, o manuale.
- Sospensione del rendering a schermo intero, per non sovrapporsi ai giochi.
- Avvio automatico opzionale, anche ritardato.

MauveBar è dedicato a **Spotifast, Spotify e Soloist**. Metadati e comandi provengono dalla sessione multimediale Windows selezionata; l'audio è limitato al processo del player, non al mix di sistema.

## Download e installazione

Dalla [release più recente](https://github.com/Nekrux/MauveBar/releases/latest) scegli:

| Pacchetto | Utilizzo |
| --- | --- |
| `*-setup.exe` | Installa per l'utente corrente, senza privilegi amministrativi. |
| `*-portable.zip` | Estrai tutti i file in una cartella e avvia `MauveBar.exe`. |
| `SHA256SUMS.txt` | Verifica l'integrità dei due pacchetti. |

Chiudi MauveBar prima di aggiornare. L'installer offre l'avvio automatico come scelta facoltativa; puoi cambiarlo anche da **Impostazioni → Avvio automatico**. Per la versione portable, disattivalo prima di eliminare o spostare la cartella, oppure salvalo nuovamente dalla nuova posizione.

## Requisiti

- Windows 10 (build 19041 o successiva) / Windows 11, x64.
- Un player compatibile attivo.
- Nessun SDK necessario per le build scaricabili (runtime .NET incluso).

## Privacy e sicurezza

Niente telemetria, login, API Spotify, driver, servizi residenti, hook di tastiera o iniezioni. L'avvio automatico crea una sola attività visibile per l'utente corrente, solo su richiesta. Impostazioni e diagnostica rimangono locali; nessun audio viene registrato o salvato.

I binari non sono firmati digitalmente. Il sorgente è disponibile e ogni release passa attraverso la pipeline di compilazione e test di GitHub Actions. Non disattivare le protezioni di Windows. Le verifiche di comportamento su desktop e in gioco rimangono necessarie.

## Compilazione dal sorgente

Installa il [.NET 10 SDK x64](https://dotnet.microsoft.com/download/dotnet/10.0) su Windows, quindi esegui `build.cmd` dalla cartella del repository. Verranno eseguiti i test e pubblicato `build/MauveBar/MauveBar.exe`.

Per generare l'installer è necessario anche Inno Setup 6; il file di configurazione è `installer/MauveBar.iss`. Le build automatiche sono disponibili in [Actions](https://github.com/Nekrux/MauveBar/actions).

---

MauveBar è un progetto indipendente, non affiliato a Spotify, Spotifast o FluentFlyout.
