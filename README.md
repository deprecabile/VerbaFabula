# VerbaFabula

Gioco di ruolo narrativo per Windows, in italiano. Scrivi al Game Master per agire e al Consulente per ragionare a tempo fermo. Nelle **Terre delle Sette Maree** inizi al guado di Veyra, con una corriera già pronta oppure con un protagonista di tua invenzione. Le missioni emergono attraverso gli incontri e le scelte.

## Avvio

Il pacchetto per Windows x64 include il runtime desktop .NET 11. Per giocare, accedi alla CLI che vuoi usare. Per OpenAI Codex esegui `codex login` e verifica con `codex login status`. Per Google Antigravity avvia `agy` e accedi al tuo account Google. Il gioco invia alla CLI selezionata il contesto narrativo del ruolo.

Apri **Impostazioni IA** dal menu o tra due azioni. Scegli la CLI, poi il modello e il livello di ragionamento per Game Master, Consulente e Autore. **Aggiorna modelli** rilegge il catalogo della CLI. Per esempio, se Antigravity elenca Gemini 4 Neon, puoi assegnarlo al Game Master. **Predefinito della CLI** lascia la scelta alla CLI. **Salva** applica le preferenze a tutte le campagne dalla prossima azione. Puoi continuare una partita iniziata con Codex usando Antigravity, e viceversa. Il nuovo GM riparte dal turno salvato con personaggio, trame e scene recenti, e può consultare lo storico e la wiki.

Con il pacchetto compilato, estrai l'intera cartella e avvia **VerbaFabula.exe**. Per avviare dai sorgenti, installa l'SDK .NET 11 ed esegui dalla radice del progetto:

```powershell
dotnet run --project src/VerbaFabula.Desktop
```

Per compilare, eseguire i test offline e creare una release:

```powershell
.\build_release.ps1
```

Lo script genera `release\VerbaFabula.exe` e `release\VerbaFabula-win-x64.zip`, prova l'avvio del pacchetto estratto e stampa l'hash SHA256. Per impostazione predefinita include le ambientazioni presenti sotto `ambientazioni/` che hanno un manifesto, con i soli documenti dichiarati (compresi i retroscena del GM). Per preparare un archivio da condividere con le sole ambientazioni ufficiali, esegui `.\build_release.ps1 --publicOnly`. Le altre opzioni sono `--testOnly`, `--skipTest`, `--skipZip` e `--help`. La release precedente resta disponibile se compilazione o collaudo falliscono.

Scegli **Nuova campagna**, seleziona l'ambientazione e crea il personaggio. Dopo la preparazione, la finestra del Game Master mostra la scena iniziale. Il diario raccoglie la scheda e le scoperte. Puoi chiudere dopo qualsiasi turno e ritrovare la partita con **Carica campagna**. Se una chiamata fallisce dopo un viaggio, **Riprendi preparazione** completa le missioni del nuovo luogo senza ripetere l'azione.

Se avvii VerbaFabula una seconda volta, il gioco riporta in primo piano la finestra già aperta.

## Modificare i prompt di sistema

I prompt sono file Markdown in UTF-8 condivisi da tutte le ambientazioni. Quando avvii il gioco dai sorgenti, modifica la cartella [prompts](prompts/) alla radice del progetto. Nel pacchetto Windows usa la cartella `prompts` accanto a `VerbaFabula.exe`.

| File | Contenuto |
| --- | --- |
| [comuni.md](prompts/comuni.md) | Istruzioni che precedono quelle di ogni ruolo, fonti e stato del turno. |
| [game-master.md](prompts/game-master.md) | Narrazione, tempo, meteo, wiki, apertura e compilazione della risposta JSON. |
| [autore.md](prompts/autore.md) | Preparazione delle trame private e formato della risposta. |
| [consulente.md](prompts/consulente.md) | Ragionamento a tempo fermo e uso delle informazioni pubbliche. |

Il gioco rilegge il file comune e quello del ruolo a ogni richiesta, anche quando riprende la conversazione del GM. Puoi quindi modificare i testi senza ricompilare o riavviare. Se un file manca o è vuoto, il gioco ne indica il percorso e puoi riprovare dopo averlo corretto. Gli schemi JSON e i controlli sui dati restano nel motore.

Per mantenere le modifiche nelle prossime build modifica i file alla radice del progetto. La generazione di una nuova release ricopia questi file nella cartella del pacchetto.

## Note personali

Apri **Note** accanto a **Consulente**. Puoi usare grassetto, corsivo, sottolineato ed elenchi puntati o numerati, anche mentre aspetti una risposta. Il gioco salva le modifiche dopo 3 secondi di inattività, quando esci dall’editor o cambi scheda, quando torni al menu e alla chiusura.

Le note sono locali e non cifrate. Alla prima modifica il gioco crea `note.rtf` nella cartella della campagna, accanto a `storico.json`. Puoi leggerlo con un editor RTF. Il backup dell’intera cartella include anche le note. Le note restano separate dai turni e dalle chat e il gioco le esclude dai messaggi e dai file accessibili a Game Master, Consulente e Autore.

Se il salvataggio fallisce, l’editor segnala l’errore e riprova dopo 10 secondi. All’uscita puoi riprovare, tornare alle note per copiarle o confermare di voler scartare le modifiche. Se il file è illeggibile, puoi continuare a giocare. L’editor resta disabilitato per proteggere l’originale.

## Dove sono i dati

Ogni cartella di campagna contiene `storico.json`. Puoi aprirlo con un editor di testo per rileggere l’avventura offline. Per ogni turno trovi gli scambi nell’ordine in cui sono avvenuti, con il messaggio del giocatore e la risposta del GM o del Consulente. La scena iniziale può contenere solo il messaggio del GM. I chiarimenti e i consigli restano nel turno in corso.

L’intestazione sopra la chat mostra il luogo, la data, l’ora e il meteo esterno locale, anche quando il personaggio è al chiuso. Ogni turno risolto conserva questi dati in `turni[].scene`. I campi `locationId` e `locationName` identificano la zona e il punto preciso. La data e l’ora sono in `day`, `month`, `year` e `time` (formato `HH:mm`). Il meteo è diviso fra temperatura in gradi Celsius (`temperatureC`) e descrizione (`weather`).

Il turno zero e i turni più vecchi possono essere privi di `scene`. In quel caso il gioco mostra il luogo e il tempo già salvati finché il GM non risolve una nuova scena. Il gioco aggiorna lo storico in locale durante il salvataggio, senza chiamate aggiuntive al modello. Quando riapri la campagna, entrambe le chat vengono ricostruite dallo storico. Usa **Cerca nella chat** nel pannello che vuoi consultare.

Il GM riprende la conversazione associata alla campagna anche dopo aver chiuso il gioco. A ogni ripresa riceve la nuova azione e lo stato aggiornato. Se trasferisci la partita su un PC dove manca la conversazione, il GM ne apre una nuova con gli ultimi 16 messaggi di gioco e può ritrovare episodi precedenti consultando la wiki e lo storico delle scene.

- **Ambientazioni** — il menu scansiona le cartelle sotto `ambientazioni/` alla radice del progetto. Nel pacchetto distribuito cerca la stessa cartella accanto all'eseguibile. Il pulsante di aggiornamento rilegge l'elenco.
- **Campagne** — ogni nuova campagna viene salvata in `%LOCALAPPDATA%\VerbaFabula\<id-ambientazione>\campagna_<numero>\`. Ogni salvataggio include una copia del pacchetto, il personaggio, la narrazione, il diario, i colloqui, le trame private e la wiki. Per un backup, a gioco chiuso copia l'intera cartella. Per trasferirla su un altro PC, ripristinala sotto la stessa ambientazione in uno slot libero.
- **Configurazione personale** — le impostazioni IA vengono salvate in `%LOCALAPPDATA%\VerbaFabula\agenti.json`. Ogni profilo indica un solo eseguibile e il timeout. Per ciascun ruolo scegli un modello dal catalogo di quella CLI e il suo livello di ragionamento. Alla prima configurazione il gioco importa le preferenze Codex da `codex.settings.local.json` accanto al file distribuito, oppure da `codex.settings.json`. Il profilo Antigravity usa inizialmente i valori predefiniti della CLI.

### Consultare la wiki di campagna

Per ritrovare una persona, un accordo o un luogo, chiedi al Consulente. Può leggere la wiki pubblica e cercare la scena in cui il protagonista ha appreso un fatto. Puoi anche aprire i Markdown con un editor. In `campagna.json` il campo `folder` indica la revisione corrente. All'interno apri `wiki/pubblica/indice.md` e segui i collegamenti alle pagine di persone e gruppi, luoghi, impegni e questioni aperte.

Il GM organizza gli appunti mentre gioca. Annota il turno di origine dei fatti importanti, conserva gli accordi ancora aperti e può creare pagine dedicate man mano che una vicenda si sviluppa. In `wiki/privata/indice.md` il GM e l'Autore trovano anche retroscena e conseguenze ancora nascoste al protagonista. Questa sezione contiene spoiler.

Il GM lavora su una copia temporanea dei Markdown. Il gioco pubblica la wiki insieme alla scena risolta. Un chiarimento, un annullamento o un errore lasciano a disposizione gli appunti dell'ultimo turno completato. La wiki è disponibile per le campagne create con questo formato. Per giocare con la wiki a partire da un salvataggio del formato precedente occorre iniziare una nuova campagna.

## Creare un'ambientazione

Per esempio, crea `ambientazioni/cyberpunk/` e aggiungi un manifesto `ambientazione.json` con questa struttura:

```json
{
  "title": "Città orbitale",
  "description": "Un porto artificiale sull'orlo dello sciopero.",
  "startLocation": "porto-orbitale",
  "defaultCharacter": "Ada",
  "publicDocuments": ["mondo.md", "regole.md", "partenza.md"],
  "privateDocuments": ["retroscena.md"]
}
```

Crea i documenti elencati usando percorsi relativi al pacchetto. In `partenza.md` descrivi il protagonista pronto, le risorse e la situazione iniziale. Per `startLocation` usa lettere minuscole ASCII e numeri, con eventuali trattini fra parole. Il nome della cartella identifica l'ambientazione nei salvataggi. Il gioco crea la stessa ossatura della wiki per ogni ambientazione e il GM la popola a partire dalla scena iniziale.

Puoi aggiungere al manifesto i campi facoltativi `calendar` e `startYear`. Con `"calendar": "gregorian"` il gioco verifica i nomi italiani dei mesi, le durate, gli anni bisestili e la progressione del tempo. Per calendari diversi descrivi mesi e regole nei documenti pubblici. Con `"startYear": 6541` la prima scena deve svolgersi nel 6541. Nelle Terre delle Sette Maree il GM sceglie il giorno, il mese e l’orario del primo rintocco del mattino a Veyra.

Il Consulente riceve i documenti pubblici e le informazioni apprese dal protagonista. Il GM e l'autore delle missioni ricevono anche i retroscena. Nelle prime scene l'autore prepara un arco generale e alcune opportunità locali. In seguito interviene quando occorre preparare un nuovo luogo importante o sostituire un arco concluso. Scheda, diario e conversazioni sono visibili dall'interfaccia, mentre i file delle trame contengono spoiler.

Le cartelle di ambientazione personali, le configurazioni locali, i file di accesso e le build sono esclusi da Git. Puoi anche installare un mondo dopo la distribuzione copiandone la cartella sotto `ambientazioni/` sul PC di destinazione.

## Verifica

```powershell
dotnet build VerbaFabula.slnx -c Release
dotnet run --project tests/VerbaFabula.Checks
```

Il collaudo predefinito usa partite temporanee e un provider simulato. Copre i cataloghi, la numerazione concorrente, la copia dell'ambientazione, i turni, la scoperta delle missioni e gli errori della CLI. Il comando seguente usa i dati sintetici di una biblioteca immaginaria e l'account Codex autenticato per verificare una partita reale fino al ricaricamento:

```powershell
dotnet run --project tests/VerbaFabula.Checks -- --live
```

Il collaudo offline comprende anche una campagna lunga, ripetuta nel fantasy distribuito e in un quartiere contemporaneo sintetico. Per verificare la wiki con la CLI autenticata, il comando seguente prepara cinquanta turni simulati nel solo quartiere sintetico. Poi interroga il Consulente, apre una sessione GM nuova per un ritorno a casa e la riprende per verificare la scrittura di un impegno nei Markdown.

```powershell
dotnet run --project tests/VerbaFabula.Checks -- --live-wiki
```

Il collaudo facoltativo di Antigravity usa due richieste sintetiche con Gemini 4 Neon per verificare la lettura della vista di campagna, il formato JSON e la ripresa della conversazione.

```powershell
dotnet run --project tests/VerbaFabula.Checks -- --live-antigravity
```

## Licenza

Copyright © 2026 deprecabile.

VerbaFabula è distribuito con la GNU General Public License, versione 3 (`GPL-3.0-only`). Il testo integrale è nel file [LICENSE](LICENSE).
