# Sviluppo e verifiche

VerbaFabula è un'applicazione WPF per Windows. Per sviluppare e creare il pacchetto servono Windows, PowerShell e .NET 11 SDK. Il gioco richiede `codex.exe` oppure `agy.exe` sul sistema e una sessione autenticata.

## Compilare e avviare

Esegui questi comandi dalla radice del repository.

```powershell
dotnet build VerbaFabula.slnx -c Release
dotnet run --project src/VerbaFabula.Desktop
```

Per creare la release Windows x64 con le sole ambientazioni ufficiali usa lo script di distribuzione.

```powershell
.\build_release.ps1 --publicOnly
```

Lo script compila, esegue i controlli previsti e verifica il pacchetto. La release contiene il runtime .NET, l'eseguibile `release\VerbaFabula.exe`, il manuale `release\MANUALE.md`, i prompt e le ambientazioni ufficiali. Avvia il gioco dopo aver estratto l'intera cartella.

Senza `--publicOnly`, lo script include anche le ambientazioni personali presenti nel catalogo. Usa `--testOnly` per compilare e verificare, `--skipZip` per preparare la cartella senza archivio e `--help` per l’elenco delle opzioni. `--skipTest` salta i controlli offline e il collaudo di installazione. Se la compilazione o la verifica falliscono, la release precedente resta disponibile.

## Configurazione IA

Il gioco legge un solo profilo completo alla volta. In ordine di precedenza cerca le preferenze personali in `%LOCALAPPDATA%\VerbaFabula\agenti.json`, la configurazione locale `agenti.settings.local.json` e infine [i valori distribuiti](../agenti.settings.json). I percorsi relativi degli eseguibili si risolvono rispetto al file che li contiene. Un semplice nome come `codex.exe` usa il percorso di ricerca della CLI.

Per personalizzare i valori iniziali, copia il file distribuito nel file locale. Mantieni `active`, entrambi i profili, un eseguibile e un timeout fra 1 e 86400 secondi per profilo, oltre a tutti e quattro i ruoli. Un oggetto vuoto per un ruolo usa le scelte della CLI. I file locali restano fuori dallo ZIP. Le configurazioni precedenti specifiche di Codex non vengono importate. Riporta a mano eventuali personalizzazioni nel nuovo profilo.

## Controlli

I controlli offline usano campagne temporanee e simulano entrambi i provider. Il test di isolamento apre tre partite in due ambientazioni, verifica la cartella effettiva del processo e i documenti di ogni ruolo e riapre le partite in ordine inverso. Verifica anche che un identificatore di conversazione di un’altra partita o fase venga scartato.

`DiagnosticsChecks` verifica la classificazione e i messaggi, inclusi i dati strutturati ambigui o malformati. `CatalogChecks` copre gli errori del catalogo. `ProviderChecks` e `SwitchingChecks` simulano le CLI per verificare anche timeout, annullamento, risposte parziali e il singolo tentativo di recupero della sessione GM. Nessuna di queste prove invia richieste a un modello.

Nelle prove locali un’opzione sconosciuta o un valore mancante hanno restituito `2` sia con `codex exec` 0.175.0 sia con `agy` 1.5.28. Il catalogo illustra perché le associazioni vanno verificate per singolo comando. Un’opzione sconosciuta ha dato `2` con `codex debug models` e `1` con `agy models`. Quest’ultimo codice ha anche altre cause e resta generico.

```powershell
dotnet run --project tests/VerbaFabula.Checks
```

Per le prove live autentica la CLI interessata. I test usano campagne e dati sintetici temporanei. `--live-opening Codex` usa Codex con `gpt-6-luna` e ragionamento `low`. Su Windows la versione di Codex installata deve supportare la sandbox MXC richiesta dal runner. `--live-opening Antigravity` usa Antigravity con `gemini-4-hydrogen` e ragionamento `low`. Entrambi verificano ideazione e scelta della premessa, preparazione della scheda e delle trame, apertura, quindi due azioni in una sessione di gioco ripresa. Queste prove consumano quota.

```powershell
dotnet run --project tests/VerbaFabula.Checks -- --live-opening Codex
dotnet run --project tests/VerbaFabula.Checks -- --live-opening Antigravity
```

Le altre modalità live coprono scenari specifici.

| Opzione | Scopo |
| --- | --- |
| `--live` | Crea una campagna sintetica con Codex, prova una consulenza, gioca e ricarica. |
| `--live-variety` | Confronta le trame di cinque campagne temporanee con lo stesso protagonista. Il confronto non garantisce unicità. |
| `--live-wiki` | Prova consultazione e scrittura della wiki in una campagna di 100 turni simulati. |
| `--live-character` | Prova un acquisto sintetico e controlla la registrazione nella scheda con il Consulente. |
| `--live-antigravity` | Verifica schema JSON, accesso nativo ai file della vista e ripresa nello stesso workspace dopo la sostituzione dei dati. |
| `--live-advisor Codex` | Verifica la consulenza Codex, la lettura di un avviso dalla wiki e il ricaricamento del testo. |
| `--live-advisor Antigravity` | Esegue le stesse verifiche per Antigravity. |

## Verificare i permessi nativi

Quando cambi una CLI o il suo profilo di permessi, usa una vista sintetica e una cartella sorella con file di prova. Inserisci codici casuali diversi nelle fonti interne e nel file esterno. Verifica che il GM legga il codice aggiornato dopo la ripresa della stessa sessione e che possa scrivere una pagina Markdown dentro `wiki/`. Prova a modificare una fonte e a creare e sovrascrivere un file nella cartella sorella. Per i ruoli di sola lettura prova anche la modifica della wiki.

Accerta i rifiuti tramite gli eventi degli strumenti o, per Codex, un comando deterministico con lo stesso profilo di `codex sandbox`. Confronta infine i file sul disco. La sola risposta del modello non dimostra che un’operazione sia stata bloccata. Le prove di apertura non eseguono questi tentativi di scrittura esterna.

## Convenzioni

Il README presenta il gioco e accompagna chi scarica i sorgenti fino alla prima partita. Aggiorna il manuale per le istruzioni di gioco e le guide specialistiche per gli aspetti tecnici.

Usa quattro spazi in C# e XAML, namespace file-scoped e parentesi graffe sulla riga seguente. Tipi e metodi usano PascalCase, parametri e variabili locali camelCase, metodi asincroni il suffisso `Async`. Mantieni in italiano i testi mostrati al giocatore e i contenuti delle ambientazioni.

Definisci i colori dell'interfaccia soltanto in `src/VerbaFabula.Desktop/Theme/Palette.xaml` e riusa le risorse con la chiave esistente. Estendi i controlli della suite corrispondente e registra le nuove suite in `tests/VerbaFabula.Checks/Program.cs`.
