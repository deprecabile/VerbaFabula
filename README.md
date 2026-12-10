# VerbaFabula

Gioco di ruolo narrativo per Windows, in italiano. Scrivi al **Game Master** per agire e al **Consulente** per ragionare a tempo fermo. Nelle **Terre delle Sette Maree** inizi a Veyra, su Oria, nell'anno 6541. Puoi cominciare in qualsiasi giorno e a qualsiasi ora. Scegli la corriera Iria oppure crea un protagonista.

## Avvio

Installa .NET 11 SDK per avviare dai sorgenti.

```powershell
dotnet run --project src/VerbaFabula.Desktop
```

Per giocare, accedi alla CLI selezionata. Con OpenAI Codex usa `codex login` e controlla `codex login status`. Con Google Antigravity avvia `agy` e accedi. In **Impostazioni IA** scegli CLI, modello e livello di ragionamento per Game Master, Consulente, Autore e Curatore. Le preferenze si applicano dalla prossima richiesta. Puoi cambiare CLI anche durante una campagna.

Il Consulente risponde in italiano con testo libero. La chat mostra paragrafi, **grassetto** ed elenchi puntati. Game Master, Autore e Curatore continuano a usare risposte JSON controllate dal gioco.

Seleziona **Nuova campagna**, l'ambientazione e il personaggio. Per crearne uno, descrivi le caratteristiche che desideri. Il Game Master prepara la scheda e può chiederti chiarimenti prima di iniziare. Rispondi nella chat al turno zero. Il gioco salva la scheda completata e i chiarimenti, poi chiede all’Autore un arco principale e due o tre vicende locali. Il GM apre la prima scena dopo il salvataggio delle trame.

Alla prima generazione l’Autore inventa sei premesse originali nella stessa richiesta. Le presenta allo strumento locale `draw_premise`, che ne estrae una da sviluppare. Il gioco non conserva le alternative. Per gli archi successivi l’Autore si basa su quanto è accaduto nel mondo. Le campagne non condividono memoria e l’unicità delle vicende non è garantita.

Con un personaggio personale, il gioco salva il testo iniziale del giocatore in `ambientazione/personaggio.md` nella cartella della partita. Il file conserva spazi, paragrafi e formattazione Markdown. I chiarimenti restano nello storico e la scheda aggiornata è separata. Il nome e il profilo del personaggio predefinito rimangono nel pacchetto originale e vengono copiati nella partita solo se scegli quel personaggio.

In **Diario → Scheda e inventario** puoi consultare la scheda completa o una sezione alla volta. L’indice in `wiki/pubblica/protagonista/indice.md` collega le dieci sezioni. Il GM compila anagrafica, aspetto fisico, biografia, capacità, inventario, finanze e condizioni prima dell’apertura. Personalità, relazioni e obiettivi possono restare alla sola intestazione quando mancano informazioni. La riga `Nome` nell’anagrafica deve corrispondere al nome mostrato nel gioco.

## Wiki di campagna

Alla creazione il gioco copia la wiki dell’ambientazione nella prima revisione e la arricchisce con pagine per impegni, scoperte, relazioni ed eventi. Il pacchetto originale rimane in `ambientazione/`. Ogni partita evolve indipendentemente. Il GM e il Curatore modificano le pagine della revisione corrente e danno precedenza agli sviluppi della partita.

Per leggere la wiki apri `campagna.json` e segui la cartella indicata da `folder`. Inizia da `wiki/pubblica/indice.md` per orientarti fra i luoghi e le conoscenze comuni o acquisite. `wiki/privata/indice.md` e `trame/` contengono spoiler. Il Consulente ha accesso soltanto alla wiki pubblica, alla scheda, al diario e alle conversazioni pubbliche di gioco e consulenza. I documenti vengono consultati tramite indici, collegamenti e ricerche mirate.

Le pagine del protagonista sono parte della wiki pubblica e il gioco ne controlla indice, collegamenti, intestazioni e contenuti obbligatori. La cartella riservata `pubblica/protagonista/` non è ammessa nei pacchetti di ambientazione. Il gioco la crea per ogni partita. Durante una scena il GM consulta e aggiorna solo le pagine pertinenti del protagonista. Il Curatore può correggerle soltanto documentando motivazione e fonti verificabili nella pagina privata `wiki/privata/revisioni/protagonista-turno-{turn}.md`. Il gioco aggiunge automaticamente il collegamento alla revisione nell’indice privato.

I registri `registro.md` delle due sezioni sono separati e gestiti dal gioco. Indicano turno, data, autore della modifica e pagine create, aggiornate o rimosse. Gli indici principali sono obbligatori. Il gioco rifiuta i collegamenti esterni alla wiki o dalla sezione pubblica a quella privata. I collegamenti interrotti e le pagine orfane vengono segnalati al Curatore senza interrompere il gioco.

### Revisione della wiki

Il **Curatore** verifica la continuità documentale, organizza le pagine e corregge incongruenze verificabili. Interviene ai multipli di 25 turni e quando un arco principale si chiude o viene abbandonato. Se le due scadenze coincidono esegue una sola revisione. La scena è già salvata e visibile durante la manutenzione.

Dopo un errore la wiki precedente resta valida e il gioco ritenta alla riapertura o dopo il prossimo turno. A fine arco usa **Riprendi preparazione** per riprovare prima di generare l’arco successivo. Se il Curatore è ancora indisponibile, l’Autore usa l’ultima wiki salvata e la revisione resta in sospeso.

Modifica `gioco.settings.json` alla radice del progetto o accanto all’eseguibile distribuito. L’intervallo viene riletto per ogni scena risolta.

```json
{
  "wikiReviewIntervalTurns": 25
}
```

Usa un intero positivo. Se il file manca il gioco usa 25 turni. Se il file è illeggibile o il valore non è valido mostra anche un avviso.

Le campagne si salvano automaticamente. Dopo errori di rete, CLI o risposta non valida, il gioco conserva i passaggi già completati e mostra una notifica. Correggi il problema e ripeti l'azione o usa **Riprendi preparazione** quando disponibile. Un chiarimento del GM non fa avanzare il turno né modifica la scena. Rispondere completa l'azione in attesa. Chiudi il gioco dopo qualsiasi turno e ritrova la partita con **Carica campagna**.

## Note personali

Apri **Note** accanto a **Consulente**. Puoi usare grassetto, corsivo, sottolineato ed elenchi puntati o numerati, anche mentre aspetti una risposta. Il gioco salva le modifiche dopo 3 secondi di inattività, quando esci dall’editor o cambi scheda, quando torni al menu e alla chiusura.

Le note sono locali e non cifrate. Alla prima modifica il gioco crea `note.rtf` nella cartella della campagna, accanto a `storico.json`. Puoi leggerlo con un editor RTF. Il backup dell’intera cartella include anche le note. Le note restano separate dai turni e dalle chat e il gioco le esclude dai messaggi e dai file accessibili a Game Master, Consulente, Autore e Curatore.

Se il salvataggio fallisce, l’editor segnala l’errore e riprova dopo 10 secondi. All’uscita puoi riprovare, tornare alle note per copiarle o confermare di voler scartare le modifiche. Se il file è illeggibile, puoi continuare a giocare. L’editor resta disabilitato per proteggere l’originale.

## Storico e conversazioni

Ogni cartella di campagna contiene `storico.json`. Puoi aprirlo con un editor di testo per rileggere l’avventura offline. Per ogni turno trovi gli scambi nell’ordine in cui sono avvenuti, con il messaggio del giocatore e la risposta del GM o del Consulente. La scena iniziale può contenere solo il messaggio del GM. I chiarimenti e i consigli restano nel turno in corso.

L’intestazione sopra la chat mostra il luogo, la data, l’ora e il meteo esterno locale, anche quando il personaggio è al chiuso. Ogni turno risolto conserva questi dati in `turni[].scene`. I campi `locationId` e `locationName` identificano la zona e il punto preciso. La data e l’ora sono in `day`, `month`, `year` e `time` (formato `HH:mm`). Il meteo è diviso fra temperatura in gradi Celsius (`temperatureC`) e descrizione (`weather`).

Il gioco dedica una conversazione alla creazione del personaggio, agli eventuali chiarimenti e alla scena iniziale. Se la scheda è incompleta, il GM riceve un’unica richiesta di correzione con l’elenco dei problemi. Se la seconda bozza è ancora incompleta il gioco conserva la fase di preparazione e segnala tutte le pagine da sistemare. L’Autore interviene solo dopo il salvataggio della scheda valida.

Il turno zero resta consultabile nello storico e nella chat. Il registro della wiki annota la creazione senza una data narrativa. La prima azione del giocatore dopo l’apertura avvia una conversazione nuova per la partita, a partire dalla scena narrata e dallo stato salvato. I chiarimenti di creazione e le richieste automatiche restano fuori dal dialogo di gioco inviato al GM. Usa **Cerca nella chat** per consultare le conversazioni.

Il GM riprende la conversazione associata alla campagna anche dopo aver chiuso il gioco. A ogni ripresa riceve la nuova azione e lo stato aggiornato. Se trasferisci la partita su un PC dove manca la conversazione, il GM ne apre una nuova con gli ultimi 16 messaggi di gioco e può ritrovare episodi precedenti consultando la wiki e lo storico delle scene.

## Release

Per compilare, eseguire i controlli offline e creare il pacchetto Windows x64:

```powershell
.\build_release.ps1
```

La release include il runtime desktop .NET 11 e crea `release\VerbaFabula.exe` e `release\VerbaFabula-win-x64.zip`. Per l'archivio con le sole ambientazioni ufficiali usa `--publicOnly`. Sono disponibili anche `--testOnly`, `--skipTest`, `--skipZip` e `--help`. Estrai l'intera cartella prima di avviare l'eseguibile. La release precedente viene mantenuta se compilazione o verifica falliscono.

## Colori dell’interfaccia

Per cambiare i colori dell’intera applicazione, modifica [Palette.xaml](src/VerbaFabula.Desktop/Theme/Palette.xaml) e ricompila. Usa le chiavi delle risorse con `StaticResource` in XAML e `FindResource` in C#. I controlli offline verificano la centralizzazione dei colori e il contrasto.

## Ambientazioni e prompt

Le ambientazioni sono cartelle sotto `ambientazioni/` (nella release, accanto all'eseguibile). Un pacchetto v2 contiene `ambientazione.json`, `personaggio.md` e una wiki Markdown iniziale sotto `wiki/pubblica/` e `wiki/privata/`. Per crearne una, copia una cartella esistente e modifica il manifesto, la scheda predefinita e le pagine wiki. Esempio di manifesto:

```json
{
  "formatVersion": 2,
  "title": "Città orbitale",
  "description": "Un porto artificiale sull'orlo dello sciopero.",
  "startLocation": "porto-orbitale",
  "calendar": "gregorian",
  "startYear": 6541,
  "defaultCharacter": "Ada"
}
```

`startLocation` usa lettere ASCII minuscole, numeri e trattini. `calendar` e `startYear` sono facoltativi. `gregorian` attiva il controllo dei mesi italiani e degli anni bisestili. Per qualsiasi calendario `startYear` determina l'anno della scena iniziale. Scrivi `personaggio.md` come profilo utilizzabile dal Game Master. La wiki deve avere `indice.md` in entrambe le sezioni. Crea pagine e collegamenti Markdown relativi, includendo ogni pagina nel rispettivo indice. Usa soltanto documenti Markdown UTF-8 nelle due sezioni. Riserva `pubblica/registro.md` e `privata/registro.md` al gioco. Un documento con il nome dell’identificatore di luogo, come `geografia/veyra.md` o `veyra/indice.md`, viene segnalato agli agenti quando il protagonista si trova lì. Non mettere segreti nelle pagine pubbliche.

## Modificare i prompt di sistema

I prompt sono file Markdown in UTF-8 condivisi da tutte le ambientazioni. Quando avvii il gioco dai sorgenti, modifica la cartella [prompts](prompts/) alla radice del progetto. Nel pacchetto Windows usa la cartella `prompts` accanto a `VerbaFabula.exe`.

| File | Contenuto |
| --- | --- |
| [comuni.md](prompts/comuni.md) | Istruzioni che precedono quelle di ogni ruolo, fonti e stato del turno. |
| [wiki.md](prompts/wiki.md) | Regole di consultazione, visibilità e scrittura della wiki. |
| [curatore.md](prompts/curatore.md) | Revisione periodica della memoria. |
| [creazione-personaggio.md](prompts/creazione-personaggio.md) | Creazione del protagonista e correzione delle pagine incomplete al turno zero. |
| [game-master.md](prompts/game-master.md) | Narrazione, tempo, meteo, wiki, apertura e compilazione della risposta JSON. |
| [autore.md](prompts/autore.md) | Preparazione delle trame private e formato della risposta. |
| [consulente.md](prompts/consulente.md) | Ragionamento a tempo fermo e uso delle informazioni pubbliche. |

Il gioco rilegge le istruzioni comuni, le convenzioni della wiki e il file del ruolo e della fase a ogni richiesta, anche quando riprende la conversazione del GM. Puoi quindi modificare i testi senza ricompilare o riavviare. Se un file manca o è vuoto, il gioco ne indica il percorso e puoi riprovare dopo averlo corretto. Gli schemi JSON e i controlli sui dati restano nel motore.

Per mantenere le modifiche nelle prossime build modifica i file alla radice del progetto. La generazione di una nuova release ricopia questi file nella cartella del pacchetto.

Le ambientazioni usano il formato 2 e i salvataggi delle campagne il formato 3. I salvataggi di formato diverso non sono compatibili e non vengono migrati. Per giocare crea una nuova campagna con un pacchetto v2. Puoi aggiungere un'ambientazione anche dopo l'installazione copiandola nella cartella `ambientazioni` accanto all'eseguibile.

## Dati e verifiche

Le campagne sono in `%LOCALAPPDATA%\VerbaFabula\<id-ambientazione>\campagna_<numero>\`. Ogni cartella contiene una copia del pacchetto, il salvataggio, lo storico e la wiki. Copia l'intera cartella a gioco chiuso per fare un backup o trasferire la partita. Le preferenze IA sono in `%LOCALAPPDATA%\VerbaFabula\agenti.json`; le note personali, se usate, restano locali nel file `note.rtf` della campagna e non sono inviate agli agenti.

Per compilare ed eseguire i controlli offline:

```powershell
dotnet build VerbaFabula.slnx -c Release
dotnet run --project tests/VerbaFabula.Checks
```

I controlli offline usano campagne temporanee e un provider simulato. I test facoltativi richiedono Codex autenticato e usano solo dati temporanei:

```powershell
dotnet run --project tests/VerbaFabula.Checks -- --live
dotnet run --project tests/VerbaFabula.Checks -- --live-variety
dotnet run --project tests/VerbaFabula.Checks -- --live-wiki
dotnet run --project tests/VerbaFabula.Checks -- --live-character
```

`--live` verifica una partita, la consulenza e il ricaricamento. `--live-variety` crea cinque campagne temporanee con lo stesso protagonista tramite Codex, quindi confronta qualitativamente le trame prodotte per valutarne la varietà. Il confronto non costituisce una garanzia di unicità. `--live-wiki` prepara 100 turni simulati e verifica la consultazione e la scrittura della wiki tramite Codex. `--live-character` usa una partita sintetica con Codex per provare un acquisto e verificarne la registrazione nella scheda con il Consulente.

Il collaudo facoltativo di Antigravity usa due richieste sintetiche con Gemini 4 Neon per verificare la lettura della vista di campagna, il formato JSON e la ripresa della conversazione.

```powershell
dotnet run --project tests/VerbaFabula.Checks -- --live-antigravity
```

Per provare il solo Consulente con la CLI autenticata, scegli uno dei due comandi. La prova verifica che il Consulente legga un avviso dalla wiki temporanea e che il testo formattato resti identico dopo il ricaricamento.

```powershell
dotnet run --project tests/VerbaFabula.Checks -- --live-advisor Codex
dotnet run --project tests/VerbaFabula.Checks -- --live-advisor Antigravity
```

## Licenza

Copyright © 2026 deprecabile.

VerbaFabula è distribuito con la GNU General Public License, versione 3 (`GPL-3.0-only`). Il testo integrale è nel file [LICENSE](LICENSE).
